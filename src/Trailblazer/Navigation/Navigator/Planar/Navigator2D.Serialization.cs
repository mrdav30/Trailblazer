//=======================================================================
// Navigator2D.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Stages planar navigation records before replacing the live controller state.</content>
public abstract partial class Navigator2D : IRecordable
{
    private const string RecordKind = "Trailblazer.Navigator2D";
    private const int RecordSchemaVersion = 6;

    private bool _resumeSideView;

    /// <summary>Records accepted planar motion, turn intent and durable guidance, or populates a matching existing shell.</summary>
    /// <remarks>
    /// Restore the host body and world before population. Successful population restores the current and
    /// requested media and retires old guidance. Supply fresh physical evidence when resuming motion.
    /// </remarks>
    public virtual void RecordData(IChronicler chronicler)
    {
        bool loading = chronicler.Mode == SerializationMode.Loading;
        if (loading)
            EnsureAvailable();
        else
            EnsureIdle();
        _motor.NavigatorBusy = true;
        try
        {
            var epoch = loading ? _motor.CaptureFrame() : default;
            RecordShell(chronicler, loading);
            var frame = loading ? default : CaptureRecordedFrame();
            NavMotor2D motor;
            NavTurning2D turning;
            try
            {
                frame.Look(chronicler);
                (motor, turning) = RecordModules(chronicler, loading);
                if (loading)
                    ValidateRecordedFrame(frame);
            }
            catch (ArgumentException exception) when (loading)
            {
                throw new InvalidOperationException("Serialized Navigator2D continuation is invalid.", exception);
            }

            if (loading)
            {
                ChronicleGuard.ThrowIfTrue(!_motor.IsCurrentFrame(epoch),
                    message: "The Navigator2D world changed during population.");
                PopulateRecordedFrame(frame, motor, turning);
            }
        }
        finally
        {
            _motor.NavigatorBusy = false;
        }
    }

    private (NavMotor2D, NavTurning2D) RecordModules(IChronicler chronicler, bool loading)
    {
        // A pending frame stays live until both peers and the restored cell validate.
        var motor = loading ? _motor.CreateRecordLoadTarget() : _motor;
        var turning = loading ? new NavTurning2D(_context, _binding.Mode) : Turning;
        RecordDeep.Look(chronicler, ref motor, "Motor");
        RecordDeep.Look(chronicler, ref turning, "Turning");
        ChronicleGuard.ThrowIfTrue(loading && (!motor.HasLoadedRecord || !turning.HasLoadedRecord),
            message: "Serialized Navigator2D requires Motor and Turning records.");
        return (motor, turning);
    }

    private void RecordShell(IChronicler chronicler, bool loading)
    {
        string? kind = loading ? null : RecordKind;
        int schema = loading ? 0 : RecordSchemaVersion;
        RecordValues.Look(chronicler, ref kind, "Kind", null);
        RecordValues.Look(chronicler, ref schema, "SchemaVersion", 0);
        ChronicleGuard.ThrowIfTrue(loading && (kind != RecordKind | schema != RecordSchemaVersion),
            message: "Serialized Navigator2D kind or schema is unsupported.");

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
            message: "Serialized Navigator2D must exactly match the configured identity and domain.");
    }

    private RecordedFrame CaptureRecordedFrame()
    {
        // A support address can differ from the occupied cell. Free travel follows the
        // accepted cell across seams so retiring an earlier sector cannot erase the trek.
        var source = _medium == TraversalMedium.Solid ? _sideViewSource : LastCommittedCell?.Address ?? _sideViewSource;
        return new RecordedFrame
        {
            Medium = _medium,
            FaceMovement = FaceMovement,
            OccupantGroup = OccupantGroupId,
            AcceptedMap = _acceptedMapId,
            AcquisitionMode = AcquisitionMode,
            VisibilityInterval = _visibilityInterval,
            VisibilityPhase = _visibilityPhase,
            Trek = CanRecordTrek(source) ? new Navigator2DTrekRecord
            {
                Source = _binding.Mode == NavigationMode2D.SideView ? source : default,
                Destination = _requestedGoal,
                DestinationMedium = _destinationMedium,
                ArrivalRadius = _arrivalRadius.GetValueOrDefault(),
                Policy = _policy,
                Budget = _budget,
                Algorithm = _algorithm,
                MovementGroupId = MovementGroupId,
                AllowTransitions = _allowTransitions,
                Arrived = HasArrived
            } : null
        };
    }

    private bool CanRecordTrek(NavigationCellAddress source) =>
        (_hasIntent & (_algorithm == PathAlgorithm.AStar | _algorithm == PathAlgorithm.FlowField))
        && IsPublishedTrek(_context.Pathing.NavigationGraphStore.Current, source, _requestedGoal, _policy);

    private void ValidateRecordedFrame(in RecordedFrame frame)
    {
        bool sideView = _binding.Mode == NavigationMode2D.SideView;
        ChronicleGuard.ThrowIfTrue(!frame.FaceMovement.HasValue, message: "Serialized Navigator2D requires FaceMovement.");
        ChronicleGuard.ThrowIfTrue((NavigationProfile.AllowedMedia & NavigationCell.ToMedia(frame.Medium)) == 0,
            message: "Serialized Navigator2D medium is outside its configured profile.");
        ChronicleGuard.ThrowIfTrue(frame.AcquisitionMode != NavigationAcquisitionMode.Immediate
            & frame.AcquisitionMode != NavigationAcquisitionMode.Scheduled, message: "Serialized Navigator2D acquisition mode is invalid.");
        NavigationFramePhase.ValidateConfiguration(frame.VisibilityInterval, frame.VisibilityPhase);
        if (frame.Trek is Navigator2DTrekRecord trek)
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

    private void PopulateRecordedFrame(in RecordedFrame frame, NavMotor2D motor, NavTurning2D turning)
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
            if (frame.Trek is Navigator2DTrekRecord trek)
            {
                ChronicleGuard.ThrowIfTrue(!IsPublishedTrek(graph, trek.Source, trek.Destination, trek.Policy),
                    message: "Serialized Navigator2D trek requires published addresses and an exact area policy.");
            }
        }

        var status = pathing.ResolvePlanarCommittedCell(_mapId, _binding, motor.Pose.Center, frame.Medium,
            frame.Trek?.Policy, _context.FrameCount, out var grid, out var voxel, out var cell, out var resolvedMap,
            frame.AcceptedMap ?? _mapId, frame.AcceptedMap ?? _mapId);
        ChronicleGuard.ThrowIfTrue(status == NavigationCommittedCellResolveStatus.Unavailable | !CanPublishCell(voxel)
            | !ReferenceEquals(graph, pathing.NavigationGraphStore.Current)
            | !epoch.Equals((world.SpawnToken, world.Version, world.ChangeSequence, _context.ClockLifetime, _context.FrameCount)),
            message: "The Navigator2D world changed during population.");

        ResetNavigation(releaseOccupancy: false);
        _motor.RestoreRecordedState(motor);
        Turning.RestoreValidatedTurn(turning);
        FaceMovement = frame.FaceMovement.GetValueOrDefault();
        _medium = frame.Medium;
        OccupantGroupId = frame.OccupantGroup;
        AcquisitionMode = frame.AcquisitionMode;
        _visibilityInterval = frame.VisibilityInterval;
        _visibilityPhase = frame.VisibilityPhase;
        _acceptedMapId = resolvedMap ?? frame.AcceptedMap;
        if (frame.Trek is Navigator2DTrekRecord restored)
        {
            _hasIntent = true;
            _requestedGoal = _routeGoal = restored.Destination;
            _destinationMedium = restored.DestinationMedium;
            _arrivalRadius = restored.ArrivalRadius == Fixed64.Zero ? null : restored.ArrivalRadius;
            _sideViewSource = restored.Source;
            _policy = restored.Policy;
            _budget = restored.Budget;
            _algorithm = restored.Algorithm;
            _allowTransitions = restored.AllowTransitions;
            HasArrived = restored.Arrived;
            _resumeSideView = _binding.Mode == NavigationMode2D.SideView && !restored.Arrived;
            GuidanceStatus = restored.Arrived ? NavigationGuideStatus.Success : NavigationGuideStatus.Pending;
            JoinGroup(restored.MovementGroupId);
        }

        PublishCell(grid, voxel, cell, emitChange: false);
    }

    private bool IsPublishedTrek(NavigationWorldGraph graph, NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy) =>
        graph.AreaCatalog.TryGet(policy, out _) & IsRecordedAddressPublished(graph, destination)
        & (_binding.Mode != NavigationMode2D.SideView | IsRecordedAddressPublished(graph, source));

    private bool IsRecordedAddressPublished(NavigationWorldGraph graph, NavigationCellAddress address) =>
        address.MapId != null && graph.TryGetMap(address.MapId, out var map)
        && NavigationPlanarWork.TryGetControllerLayer(map, _binding, out var layer)
        && (address.Index.y == layer.LayerIndex & map.Map.ContainsGridIndex(address.Index));

    private struct RecordedFrame
    {
        internal TraversalMedium Medium;
        internal bool? FaceMovement;
        internal int VisibilityInterval;
        internal int? VisibilityPhase;
        internal byte OccupantGroup;
        internal string? AcceptedMap;
        internal NavigationAcquisitionMode AcquisitionMode;
        internal Navigator2DTrekRecord? Trek;

        internal void Look(IChronicler chronicler)
        {
            RecordValues.Look(chronicler, ref Medium, "Medium", TraversalMedium.Unknown);
            RecordValues.Look(chronicler, ref FaceMovement, "FaceMovement", null);
            RecordValues.Look(chronicler, ref OccupantGroup, "OccupantGroup", (byte)0);
            RecordValues.Look(chronicler, ref AcceptedMap, "AcceptedMap", null);
            RecordValues.Look(chronicler, ref AcquisitionMode, "AcquisitionMode", NavigationAcquisitionMode.Immediate);
            RecordValues.Look(chronicler, ref VisibilityInterval, "VisibilityInterval", 0);
            RecordValues.Look(chronicler, ref VisibilityPhase, "VisibilityPhase", null);
            RecordNullableDeep.Look(chronicler, ref Trek, "Trek");
        }
    }
}
