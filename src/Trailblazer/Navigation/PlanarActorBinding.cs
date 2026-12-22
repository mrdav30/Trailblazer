//=======================================================================
// PlanarActorBinding.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Binds an actor to one published plane independently of the modules driving it.</summary>
internal sealed class PlanarActorBinding
{
    internal readonly TrailblazerWorldContext Context;
    internal readonly string MapId;
    internal readonly Guid GlobalId;
    internal readonly NavigationPlanarBinding Layer;

    // One binding per actor. Installed steering and its controller must see the
    // same body, current medium and accepted map after replacement or restore.
    internal NavigationAgentProfile2D Profile;
    internal TraversalMedium Medium;
    internal string? AcceptedMapId;
    internal string CurrentMapId => AcceptedMapId ?? MapId;

    internal PlanarActorBinding(TrailblazerWorldContext context, string initialMapId, Guid? globalId,
        NavigationPose2D initialPose, in NavigationAgentProfile2D profile, TraversalMedium medium)
    {
        ChronicleGuard.ThrowIfNull(context, nameof(context));
        ChronicleGuard.ThrowIfArgument(string.IsNullOrWhiteSpace(initialMapId), nameof(initialMapId));
        ChronicleGuard.ThrowIfArgument(globalId == Guid.Empty, nameof(globalId));
        profile.Validate(nameof(profile));
        ChronicleGuard.ThrowIfArgument(NavigationCell.ToMedia(medium) == TraversalMedia.None, nameof(medium));
        ChronicleGuard.ThrowIfArgument((profile.AllowedMedia & NavigationCell.ToMedia(medium)) == 0, nameof(medium));
        ChronicleGuard.ThrowIfArgument(!context.Pathing.TryGetPlanarBinding(initialMapId, out Layer)
            || Layer.Mode != profile.Mode, nameof(initialMapId), "The initial map must be a materialized matching planar layer.");
        ChronicleGuard.ThrowIfArgument(profile.Mode == NavigationMode2D.SideView
            && initialPose.RotationRadians != Fixed64.Zero, nameof(initialPose));
        Profile = profile;
        Medium = medium;
        Context = context;
        MapId = initialMapId;
        GlobalId = globalId ?? context.Navigation.CreateNavigatorId();
    }

    internal IDisposable Register(Action reset)
    {
        var ids = Context.Navigation.NavigatorIds;
        ids.Reserve(GlobalId);
        try
        {
            return Context.RegisterOnReset($"Navigator2D:{GlobalId:N}", 0, reset);
        }
        catch
        {
            ids.Release(GlobalId);
            throw;
        }
    }

    internal void RecordShell(IChronicler chronicler, bool loading, string expectedKind, int version)
    {
        var profile = Profile;
        string? kind = loading ? null : expectedKind;
        int schema = loading ? 0 : version;
        RecordValues.Look(chronicler, ref kind, "Kind", null);
        RecordValues.Look(chronicler, ref schema, "SchemaVersion", 0);
        ChronicleGuard.ThrowIfTrue(loading && (kind != expectedKind | schema != version),
            message: "Serialized planar actor kind or schema is unsupported.");

        Guid id = GlobalId;
        string? map = MapId;
        int layer = Layer.LayerIndex;
        Fixed64 embedding = Layer.EmbeddingY;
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
        ChronicleGuard.ThrowIfTrue(id != GlobalId | map != MapId | layer != Layer.LayerIndex
            | embedding != Layer.EmbeddingY
            | !(mode, radius, axis, step, drop, normal, media, capabilities).Equals((profile.Mode, profile.Radius,
                profile.AxisLength, profile.MaxStepUp, profile.MaxDropDown, profile.MinimumSupportNormalDot,
                profile.AllowedMedia, profile.Capabilities)),
            message: "Serialized planar actor must exactly match the configured identity and domain.");
    }

    internal void Restore(in PlanarSteeringRecord frame, string? resolvedMap)
    {
        Medium = frame.Medium;
        AcceptedMapId = resolvedMap ?? frame.AcceptedMap;
    }

    internal void ResolveRecord(in PlanarSteeringRecord frame, NavigationPose2D pose, out VoxelGrid? grid,
        out Voxel? voxel, out NavigationCommittedCellState? cell, out string? resolvedMap)
    {
        var pathing = Context.Pathing;
        var world = Context.World;
        var epoch = (world.SpawnToken, world.Version, world.ChangeSequence, Context.ClockLifetime, Context.FrameCount);
        NavigationWorldGraph graph;
        using (var snapshot = pathing.TryAcquireNavigationGraph())
        {
            if (snapshot == null)
                throw new InvalidOperationException("The Navigator2D publication is unavailable during population.");
            graph = snapshot.Graph;
            string acceptedMap = frame.AcceptedMap ?? MapId;
            ChronicleGuard.ThrowIfTrue(!graph.TryGetMap(acceptedMap, out var map)
                || !NavigationPlanarWork.TryGetControllerLayer(map, Layer, out var layer)
                || (acceptedMap == MapId & layer != Layer),
                message: "Serialized Navigator2D accepted map is outside its published domain.");
            if (frame.Trek is PlanarTrek trek)
            {
                ChronicleGuard.ThrowIfTrue(!IsPublishedTrek(graph, trek.Source, trek.Destination, trek.Policy),
                    message: "Serialized Navigator2D trek requires published addresses and an exact area policy.");
            }
        }

        var status = pathing.ResolvePlanarCommittedCell(MapId, Layer, pose.Center, frame.Medium,
            frame.Trek?.Policy, Context.FrameCount, out grid, out voxel, out cell, out resolvedMap,
            frame.AcceptedMap ?? MapId, frame.AcceptedMap ?? MapId);
        ChronicleGuard.ThrowIfTrue(status == NavigationCommittedCellResolveStatus.Unavailable
            | !ReferenceEquals(graph, pathing.NavigationGraphStore.Current)
            | !epoch.Equals((world.SpawnToken, world.Version, world.ChangeSequence, Context.ClockLifetime, Context.FrameCount)),
            message: "The Navigator2D world changed during population.");
    }

    internal bool IsPublishedTrek(NavigationWorldGraph graph, NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy) =>
        graph.AreaCatalog.TryGet(policy, out _) & IsRecordedAddressPublished(graph, destination)
        & (Layer.Mode != NavigationMode2D.SideView | IsRecordedAddressPublished(graph, source));

    private bool IsRecordedAddressPublished(NavigationWorldGraph graph, NavigationCellAddress address) =>
        address.MapId != null && graph.TryGetMap(address.MapId, out var map)
        && NavigationPlanarWork.TryGetControllerLayer(map, Layer, out var layer)
        && (address.Index.y == layer.LayerIndex & map.Map.ContainsGridIndex(address.Index));
}
