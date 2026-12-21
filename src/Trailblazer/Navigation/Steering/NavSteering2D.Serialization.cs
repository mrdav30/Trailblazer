//=======================================================================
// NavSteering2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Stages one accepted actor snapshot and its durable route before releasing live guidance.</content>
public sealed partial class NavSteering2D : IRecordable
{
    /// <summary>Saves or restores a standalone session between steps on a matching actor and world.</summary>
    /// <remarks>Record installed steering through Navigator2D. Refresh physical contact after loading.
    /// Active routes reacquire from the accepted pose. Tickets, leases and pending actions are transient.</remarks>
    public void RecordData(IChronicler chronicler)
    {
        EnsureIdle();
        bool loading = chronicler.Mode == SerializationMode.Loading;
        var epoch = (_context.FrameCount, _context.ClockLifetime, _context.WorldResetCount);
        RecordShell(chronicler, loading, "Trailblazer.NavSteering2D", 1);
        var center = Pose.Center;
        var angle = Pose.RotationRadians;
        RecordValues.Look(chronicler, ref center, "Center", Vector2d.Zero);
        RecordValues.Look(chronicler, ref angle, "RotationRadians", Fixed64.Zero);
        var frame = loading ? default : CaptureRecord(null);
        RecordValues.Look(chronicler, ref frame.Medium, "Medium", TraversalMedium.Unknown);
        frame.LookOptions(chronicler);
        if (!loading)
            return;

        var pose = new NavigationPose2D(center, angle);
        ChronicleGuard.ThrowIfTrue(pose.RotationRadians != angle
            | (_binding.Mode == NavigationMode2D.SideView & angle != Fixed64.Zero),
            message: "The recorded rotation must be canonical and side-view actors must be upright.");
        ValidateRecord(frame);
        ChronicleGuard.ThrowIfTrue(!_context.MatchesMotionFrame(epoch.FrameCount, epoch.ClockLifetime, epoch.WorldResetCount),
            message: "The world changed during steering population.");
        ResolveRecord(frame, pose, out _, out _, out _, out var resolvedMap);
        Reset();
        RestoreRecord(frame, pose, resolvedMap);
    }

    internal void RecordShell(IChronicler chronicler, bool loading, string expectedKind, int version)
    {
        string? kind = loading ? null : expectedKind;
        int schema = loading ? 0 : version;
        RecordValues.Look(chronicler, ref kind, "Kind", null);
        RecordValues.Look(chronicler, ref schema, "SchemaVersion", 0);
        ChronicleGuard.ThrowIfTrue(loading && (kind != expectedKind | schema != version),
            message: "Serialized planar actor kind or schema is unsupported.");

        Guid id = GlobalId;
        string? map = _mapId;
        int layer = _binding.LayerIndex;
        Fixed64 embedding = _binding.EmbeddingY;
        var profile = NavigationProfile;
        var (mode, radius, axis, step, drop, normal, media, capabilities) = (profile.Mode, profile.Radius,
            profile.AxisLength, profile.MaxStepUp, profile.MaxDropDown, profile.MinimumSupportNormalDot,
            profile.AllowedMedia, profile.Capabilities);
        RecordValues.Look(chronicler, ref id, "GlobalId", Guid.Empty);
        RecordValues.Look(chronicler, ref map, "InitialMap", null);
        RecordValues.Look(chronicler, ref layer, "Layer", -1);
        RecordValues.Look(chronicler, ref embedding, "EmbeddingY", Fixed64.Zero);
        RecordValues.Look(chronicler, ref mode, "Mode", default);
        RecordValues.Look(chronicler, ref radius, "Radius", Fixed64.Zero);
        RecordValues.Look(chronicler, ref axis, "AxisLength", Fixed64.Zero);
        RecordValues.Look(chronicler, ref step, "MaxStepUp", Fixed64.Zero);
        RecordValues.Look(chronicler, ref drop, "MaxDropDown", Fixed64.Zero);
        RecordValues.Look(chronicler, ref normal, "MinimumSupportNormalDot", Fixed64.Zero);
        RecordValues.Look(chronicler, ref media, "AllowedMedia", TraversalMedia.None);
        RecordValues.Look(chronicler, ref capabilities, "Capabilities", TraversalCapability.None);

        if (!loading)
            return;
        ChronicleGuard.ThrowIfTrue(id != GlobalId | map != _mapId | layer != _binding.LayerIndex
            | embedding != _binding.EmbeddingY
            | !(mode, radius, axis, step, drop, normal, media, capabilities).Equals((profile.Mode, profile.Radius,
                profile.AxisLength, profile.MaxStepUp, profile.MaxDropDown, profile.MinimumSupportNormalDot,
                profile.AllowedMedia, profile.Capabilities)),
            message: "Serialized planar actor must exactly match the configured identity and domain.");
    }

    internal PlanarSteeringRecord CaptureRecord(NavigationCommittedCellState? cell) => new()
    {
        Medium = _medium,
        AcceptedMap = _acceptedMapId,
        AcquisitionMode = AcquisitionMode,
        VisibilityInterval = _visibilityInterval,
        VisibilityPhase = _visibilityPhase,
        Trek = CaptureTrek(cell)
    };

    internal void ValidateRecord(in PlanarSteeringRecord frame)
    {
        bool sideView = _binding.Mode == NavigationMode2D.SideView;
        ChronicleGuard.ThrowIfTrue((NavigationProfile.AllowedMedia & NavigationCell.ToMedia(frame.Medium)) == 0,
            message: "Serialized Navigator2D medium is outside its configured profile.");
        ChronicleGuard.ThrowIfTrue(frame.AcquisitionMode != NavigationAcquisitionMode.Immediate
            & frame.AcquisitionMode != NavigationAcquisitionMode.Scheduled, message: "Serialized Navigator2D acquisition mode is invalid.");
        NavigationFramePhase.ValidateConfiguration(frame.VisibilityInterval, frame.VisibilityPhase);
        if (frame.Trek is PlanarTrek trek)
        {
            // A completed route cannot still owe a medium handoff.
            ChronicleGuard.ThrowIfTrue(!CanRequestMedium(NavigationProfile, frame.Medium, trek.DestinationMedium,
                trek.AllowTransitions && !trek.Arrived),
                message: "Serialized Navigator2D trek media are incompatible with the route or profile.");
            ChronicleGuard.ThrowIfTrue((trek.Algorithm != PathAlgorithm.AStar & trek.Algorithm != PathAlgorithm.FlowField)
                | trek.MovementGroupId < -1 | ((sideView | trek.Arrived) & trek.MovementGroupId >= 0)
                | trek.ArrivalRadius < Fixed64.Zero
                | (sideView != (trek.Source.MapId != null)), message: "Serialized Navigator2D trek options are invalid.");
        }
    }

    internal void ResolveRecord(in PlanarSteeringRecord frame, NavigationPose2D pose, out VoxelGrid? grid,
        out Voxel? voxel, out NavigationCommittedCellState? cell, out string? resolvedMap)
    {
        var pathing = _context.Pathing;
        var world = _context.World;
        var epoch = (world.SpawnToken, world.Version, world.ChangeSequence, _context.ClockLifetime, _context.FrameCount);
        NavigationWorldGraph graph;
        using (var snapshot = pathing.TryAcquireNavigationGraph())
        {
            if (snapshot == null)
                throw new InvalidOperationException("The Navigator2D publication is unavailable during population.");
            graph = snapshot.Graph;
            string acceptedMap = frame.AcceptedMap ?? _mapId;
            ChronicleGuard.ThrowIfTrue(!graph.TryGetMap(acceptedMap, out var map)
                || !NavigationPlanarWork.TryGetControllerLayer(map, _binding, out var layer)
                || (acceptedMap == _mapId & layer != _binding),
                message: "Serialized Navigator2D accepted map is outside its published domain.");
            if (frame.Trek is PlanarTrek trek)
            {
                ChronicleGuard.ThrowIfTrue(!IsPublishedTrek(graph, trek.Source, trek.Destination, trek.Policy),
                    message: "Serialized Navigator2D trek requires published addresses and an exact area policy.");
            }
        }

        var status = pathing.ResolvePlanarCommittedCell(_mapId, _binding, pose.Center, frame.Medium,
            frame.Trek?.Policy, _context.FrameCount, out grid, out voxel, out cell, out resolvedMap,
            frame.AcceptedMap ?? _mapId, frame.AcceptedMap ?? _mapId);
        ChronicleGuard.ThrowIfTrue(status == NavigationCommittedCellResolveStatus.Unavailable
            | !ReferenceEquals(graph, pathing.NavigationGraphStore.Current)
            | !epoch.Equals((world.SpawnToken, world.Version, world.ChangeSequence, _context.ClockLifetime, _context.FrameCount)),
            message: "The Navigator2D world changed during population.");
    }
}
