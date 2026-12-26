//=======================================================================
// NavigationVolumeAnchorEvaluator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using GridForge.Utility;

namespace Trailblazer.Pathing;

/// <summary>Certifies one centered volume-body placement through GridForge's prism union.</summary>
internal readonly partial struct NavigationVolumeAnchorEvaluator
{
    private readonly GridWorld _world;
    private readonly NavigationWorldGraph _graph;
    private readonly NavigationAgentProfile _profile;
    private readonly NavigationAreaPolicy? _areaPolicy;
    private readonly NavigationRayWorkspace _workspace;

    internal NavigationVolumeAnchorEvaluator(
        GridWorld world,
        NavigationWorldGraph graph,
        NavigationAgentProfile profile,
        NavigationAreaPolicy? areaPolicy,
        NavigationRayWorkspace workspace)
    {
        _world = world;
        _graph = graph;
        _profile = profile;
        _areaPolicy = areaPolicy;
        _workspace = workspace;
    }

    internal NavigationVolumeAnchorStatus Evaluate(
        NavigationNodeRef node,
        TraversalMedia requestedMedia,
        NavigationWorkMeter meter,
        NavigationDependencyWorkspace dependencies,
        out Vector3d footAnchor,
        out TraversalMedia qualifyingMedia)
    {
        footAnchor = default;
        qualifyingMedia = TraversalMedia.None;
        bool hasAddress = _graph.TryGetNodeAddress(
            node,
            out NavigationCellAddress address);
        bool hasState = _graph.TryGetRawNodeState(node, out NavigationNodeState state);
        System.Diagnostics.Debug.Assert(hasAddress && hasState,
            "Volume anchor evaluation receives a node owned by its immutable graph.");
        if (!state.TryGetCenteredVolumeFootAnchor(
                _profile.Shape.Height,
                out footAnchor))
        {
            return NavigationVolumeAnchorStatus.CostOverflow;
        }

        return Trace(
            address,
            address,
            footAnchor,
            footAnchor,
            requestedMedia,
            meter,
            dependencies,
            out qualifyingMedia);
    }

    internal NavigationVolumeAnchorStatus EvaluateSegment(
        NavigationMediumStateRef source,
        NavigationMediumStateRef target,
        Vector3d sourceFootAnchor,
        Vector3d targetFootAnchor,
        NavigationWorkMeter meter,
        NavigationDependencyWorkspace dependencies,
        bool motion = false)
    {
        bool hasSourceAddress = _graph.TryGetNodeAddress(
            source.Node,
            out NavigationCellAddress sourceAddress);
        bool hasTargetAddress = _graph.TryGetNodeAddress(
            target.Node,
            out NavigationCellAddress targetAddress);
        System.Diagnostics.Debug.Assert(
            source.Medium == target.Medium && hasSourceAddress && hasTargetAddress);

        return Trace(
            sourceAddress,
            targetAddress,
            sourceFootAnchor,
            targetFootAnchor,
            NavigationCell.ToMedia(source.Medium),
            meter,
            dependencies,
            out _, motion);
    }

    internal static bool TryGetBodyCenter(Vector3d foot, Fixed64 bodyHeight, out Vector3d center)
    {
        bool representable = Fixed64.TryAdd(foot.Y, bodyHeight * Fixed64.Half, out Fixed64 centerY);
        center = new Vector3d(foot.X, centerY, foot.Z);
        return representable;
    }

    internal static bool MayOverlapSurfaceBody(GridWorld world, NavigationAgentProfile profile, Vector3d start, Vector3d end)
    {
        if (!world.MayHaveOverlappingRegistrations)
            return false;
        Fixed64 radius = profile.Shape.Radius;
        Vector3d min = Vector3d.Min(start, end) - new Vector3d(radius, Fixed64.Zero, radius);
        Vector3d max = Vector3d.Max(start, end) + new Vector3d(radius, profile.Shape.Height, radius);
        return world.MayHaveOverlapInBounds(min, max);
    }

    internal NavigationVolumeAnchorStatus EvaluatePlacement(NavigationCellAddress address, Vector3d foot,
        TraversalMedium medium, NavigationWorkMeter meter)
    {
        return Trace(address, address, foot, foot, NavigationCell.ToMedia(medium), meter, _workspace.Dependencies, out _);
    }

    internal bool CanCertifyRectangularPortal(in TraversalEdgeEvidence evidence, bool previousUnequal,
        out bool unequal)
    {
        _graph.TryGetMap(evidence.SourceAddress.MapId, out var source);
        _graph.TryGetMap(evidence.TargetAddress.MapId, out var target);
        unequal = source.Map.GridBinding.Key.TopologyMetrics != target.Map.GridBinding.Key.TopologyMetrics;
        return CanCertifyRectangularPortal(unequal || previousUnequal, evidence.Portal.FaceKind,
            evidence.SourcePrism, evidence.TargetPrism, _profile.Shape.Radius);
    }

    internal static bool CanCertifyRectangularPortal(bool heterogeneous, VoxelContactFaceKind face,
        in GridCellPrism source, in GridCellPrism target, Fixed64 radius) =>
        heterogeneous && face == VoxelContactFaceKind.Vertical
        && source.TopologyKind == GridTopologyKind.RectangularPrism
        && target.TopologyKind == GridTopologyKind.RectangularPrism
        && radius <= FixedMath.Min(source.PlanarInradius, target.PlanarInradius);

    internal NavigationVolumeAnchorStatus EvaluatePortalVisibility(in TraversalEdgeEvidence evidence, NavigationWorkMeter meter) =>
        EvaluatePortalVisibility(evidence.SourceAddress, evidence.TargetAddress, meter);

    private NavigationVolumeAnchorStatus EvaluatePortalVisibility(NavigationCellAddress from, NavigationCellAddress to,
        NavigationWorkMeter meter)
    {
        // Per-prism clearance constrains the body at every nonportal wall and over the
        // exact opening height. A rectangular neighbor at least a diameter deep covers
        // the portion beyond that face. Whole-cell visibility preserves that certificate
        // even when unequal metrics cannot form a shared GridForge body-trace lattice.
        var source = EvaluateSurfaceVisibility(from, meter);
        return source == NavigationVolumeAnchorStatus.Success ? EvaluateSurfaceVisibility(to, meter) : source;
    }

    internal NavigationVolumeAnchorStatus EvaluateSurfaceVisibility(NavigationCellAddress address, NavigationWorkMeter meter)
    {
        _graph.TryGetMap(address.MapId, out var map);
        return EvaluateSurfaceVisibility(map, address.Index, meter);
    }

    private NavigationVolumeAnchorStatus EvaluateSurfaceVisibility(NavigationMapInstance map, VoxelIndex index,
        NavigationWorkMeter meter)
    {
        var visibility = _world.GetCellVisibility(NavigationPlanarWork.Pin(map, index), meter.RemainingLookupProbes,
            out int probes, out ulong gridStamp);
        bool charged = meter.TryConsumeLookupProbes(probes);
        System.Diagnostics.Debug.Assert(charged, "GridForge obeys the supplied lookup ceiling.");
        return visibility switch
        {
            GridCellVisibility.Visible => gridStamp == map.GridLastChangeSequence
                ? NavigationVolumeAnchorStatus.Success : NavigationVolumeAnchorStatus.Stale,
            GridCellVisibility.Stale => NavigationVolumeAnchorStatus.Stale,
            GridCellVisibility.ProbeLimitReached => NavigationVolumeAnchorStatus.BudgetExceeded,
            _ => NavigationVolumeAnchorStatus.Unavailable
        };
    }

    internal NavigationVolumeAnchorStatus EvaluateSurfaceSegment(NavigationNodeRef source, NavigationNodeRef target,
        Vector3d startFoot, Vector3d endFoot, NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies)
    {
        _graph.TryGetNodeAddress(source, out NavigationCellAddress sourceAddress);
        _graph.TryGetNodeAddress(target, out NavigationCellAddress targetAddress);
        return EvaluateSurfaceSegment(sourceAddress, targetAddress, startFoot, endFoot, meter, dependencies);
    }

    internal NavigationVolumeAnchorStatus EvaluateSurfaceSegment(NavigationCellAddress sourceAddress, NavigationCellAddress targetAddress,
        Vector3d startFoot, Vector3d endFoot, NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies)
    {
        if (!MayOverlapSurfaceBody(_world, _profile, startFoot, endFoot))
            return NavigationVolumeAnchorStatus.Success;
        return Trace(sourceAddress, targetAddress, startFoot, endFoot, TraversalMedia.Solid, meter, dependencies, out _);
    }

    private NavigationVolumeAnchorStatus Trace(
        NavigationCellAddress sourceAddress,
        NavigationCellAddress targetAddress,
        Vector3d sourceFootAnchor,
        Vector3d targetFootAnchor,
        TraversalMedia requestedMedia,
        NavigationWorkMeter meter,
        NavigationDependencyWorkspace dependencies,
        out TraversalMedia qualifyingMedia,
        bool motion = false)
    {
        qualifyingMedia = TraversalMedia.None;
        ulong before = _world.ChangeSequence;
        _graph.TryGetMap(sourceAddress.MapId, out NavigationMapInstance? sourceInstance);
        _graph.TryGetMap(targetAddress.MapId, out NavigationMapInstance? targetInstance);
        System.Diagnostics.Debug.Assert(sourceInstance != null && targetInstance != null);

        NavigationGridGenerationIdentity sourceIdentity = sourceInstance!.GridIdentity;
        NavigationGridGenerationIdentity targetIdentity = targetInstance!.GridIdentity;
        var sourceCell = new WorldVoxelIndex(
            sourceIdentity.WorldSpawnToken,
            sourceIdentity.GridIndex,
            sourceIdentity.GridSpawnToken,
            sourceAddress.Index);
        var targetCell = new WorldVoxelIndex(
            targetIdentity.WorldSpawnToken,
            targetIdentity.GridIndex,
            targetIdentity.GridSpawnToken,
            targetAddress.Index);
        int gridLimit = Math.Min(_workspace.MapCapacity, meter.RemainingLookupProbes);
        int addressLimit = Math.Min(
            _workspace.CoveredAddressCapacity,
            meter.RemainingCoveredVoxelIntervals);
        long candidateWorkLimit = meter.RemainingGridCandidateWork;
        meter.RecordVolumeUnionCheck();
        bool composed = MayOverlapSurfaceBody(_world, _profile, sourceFootAnchor, targetFootAnchor);
        var exclusions = composed ? null : _workspace.GetVolumeExclusions(_graph);
        var excludedCandidates = exclusions != null ? _workspace.ExcludedVolumeCandidates : null;
        GridNavigationBodyTraceReport report =
            composed ? GridTracer.TraceEffectiveNavigationBodyInto(_world, sourceCell, targetCell, sourceFootAnchor,
                targetFootAnchor, _profile.Shape.Radius, _profile.Shape.Height, _workspace.BodyTraceCells,
                _workspace.BodyTraceScratch, gridLimit, addressLimit, _workspace.CoveredAddressCapacity, candidateWorkLimit) :
            GridTracer.TraceNavigationBodyInto(
            _world,
            sourceCell,
            targetCell,
            sourceFootAnchor,
            targetFootAnchor,
            _profile.Shape.Radius,
            _profile.Shape.Height,
            _workspace.BodyTraceCells,
            _workspace.BodyTraceScratch,
            gridLimit,
            addressLimit,
            _workspace.CoveredAddressCapacity,
            candidateWorkLimit,
            exclusions,
            excludedCandidates);
        bool consumedLookups = meter.TryConsumeLookupProbes(report.GridCandidateCount);
        bool consumedAddresses =
            meter.TryConsumeCoveredVoxelIntervals(report.AddressCandidateCount);
        System.Diagnostics.Debug.Assert(consumedLookups && consumedAddresses);
        System.Diagnostics.Debug.Assert(
            report.Status != GridNavigationBodyTraceStatus.OutputLimitExceeded,
            "the address ceiling never exceeds the shared body-trace output capacity");
        NavigationVolumeAnchorStatus traceStatus = ResolveTraceStatus(
            before,
            _world.ChangeSequence,
            report.Status,
            gridLimit,
            _workspace.MapCapacity,
            addressLimit,
            _workspace.CoveredAddressCapacity);
        if (traceStatus is not NavigationVolumeAnchorStatus.Success
            and not NavigationVolumeAnchorStatus.Unavailable)
        {
            return traceStatus;
        }

        if (excludedCandidates is { Count: > 0 })
        {
            // GridForge returns excluded candidates in geometry order. Two named planar
            // registrations may both lie in the expanded discovery region outside the body.
            GridConfigurationKey? previous = null;
            foreach (GridConfigurationKey geometry in excludedCandidates)
            {
                if (previous == geometry)
                    continue;
                previous = geometry;
                _graph.GetMapBindingRange(geometry, out int start, out int end);
                if (!meter.TryConsumeLookupProbes(end - start))
                    return NavigationVolumeAnchorStatus.BudgetExceeded;
                for (int i = start; i < end; i++)
                {
                    if (_graph.TryGetCoveredAddressGeneration(i, out string excludedMap, out var generation)
                        && exclusions!.Contains(generation.GridSpawnToken)
                        && !dependencies.TryRecordPage(excludedMap, 0))
                        return NavigationVolumeAnchorStatus.CapacityExceeded;
                }
            }
        }

        TraversalMedia passableMedia = requestedMedia;
        for (int i = 0; i < _workspace.BodyTraceCells.Count; i++)
        {
            GridNavigationBodyTraceCell traceCell = _workspace.BodyTraceCells[i];
            if (!_graph.TryGetMapId(traceCell.ConfigurationKey, traceCell.Cell.GridIndex, traceCell.Cell.GridSpawnToken, out string mapId))
                return composed ? NavigationVolumeAnchorStatus.Unavailable : NavigationVolumeAnchorStatus.Stale;
            bool hasTraceInstance = _graph.TryGetMap(
                mapId,
                out NavigationMapInstance traceInstance);
            System.Diagnostics.Debug.Assert(
                hasTraceInstance,
                "the immutable configuration index and map directory are built and replaced together");
            if (!traceInstance.Map.IsSpatial)
                return NavigationVolumeAnchorStatus.Unavailable;
            if (!IsTraceGenerationCurrent(
                    traceInstance.GridIdentity.Matches(
                        traceCell.Cell.WorldSpawnToken,
                        traceCell.Cell.GridIndex,
                        traceCell.Cell.GridSpawnToken),
                    traceInstance.GridLastChangeSequence,
                    traceCell.GridLastChangeSequence))
            {
                return NavigationVolumeAnchorStatus.Stale;
            }

            var traceAddress = new NavigationCellAddress(mapId, traceCell.Cell.VoxelIndex);
            int pageIndex;
            if (_graph.TryGetNodeRef(traceAddress, out NavigationNodeRef traceNode))
                pageIndex = traceNode.CellSlot / NavigationSemanticPage.SlotCount;
            else
            {
                // Acquisition can require a fresh publication. A voluntary bend onto
                // unauthored ground in the current generation is simply obstructed.
                if (traceCell.IsPhysicallyPresent)
                    return composed || motion ? NavigationVolumeAnchorStatus.Unavailable : NavigationVolumeAnchorStatus.Stale;
                pageIndex = GraphPageDependencyAddress.UnslottedCoveragePage;
            }
            if (!dependencies.TryRecordPage(mapId, pageIndex))
            {
                return NavigationVolumeAnchorStatus.CapacityExceeded;
            }
            if (!traceCell.IsPhysicallyPresent)
            {
                // The resident trace can also report absent alternatives when its required
                // prism is missing. Their pages count toward the same negative proof.
                passableMedia = TraversalMedia.None;
                continue;
            }

            passableMedia = FilterPassableMedia(traceNode, passableMedia);
        }
        NavigationVolumeAnchorStatus result = traceStatus == NavigationVolumeAnchorStatus.Unavailable
            || passableMedia == TraversalMedia.None
            ? NavigationVolumeAnchorStatus.Unavailable
            : NavigationVolumeAnchorStatus.Success;
        result = ResolveFinalStatus(before, _world.ChangeSequence, result);
        if (result == NavigationVolumeAnchorStatus.Success)
            qualifyingMedia = passableMedia;
        return result;
    }

    internal static bool IsTraceGenerationCurrent(
        bool identityMatches,
        ulong instanceLastChangeSequence,
        ulong traceLastChangeSequence) =>
        identityMatches && instanceLastChangeSequence == traceLastChangeSequence;

    internal static NavigationVolumeAnchorStatus ResolveTraceStatus(
        ulong worldSequenceBefore,
        ulong worldSequenceAfter,
        GridNavigationBodyTraceStatus status,
        int gridLimit,
        int mapCapacity,
        int addressLimit,
        int coveredAddressCapacity) => worldSequenceBefore != worldSequenceAfter
        ? NavigationVolumeAnchorStatus.Stale
        : ClassifyTraceStatus(status, gridLimit, mapCapacity, addressLimit, coveredAddressCapacity);

    internal static NavigationVolumeAnchorStatus ClassifyTraceStatus(GridNavigationBodyTraceStatus status,
        int gridLimit, int mapCapacity, int addressLimit, int coveredAddressCapacity) =>
        status switch
        {
            GridNavigationBodyTraceStatus.Complete =>
                NavigationVolumeAnchorStatus.Success,
            GridNavigationBodyTraceStatus.IncompletePhysicalCoverage =>
                NavigationVolumeAnchorStatus.Unavailable,
            GridNavigationBodyTraceStatus.InvalidOrUnrepresentableGeometry =>
                NavigationVolumeAnchorStatus.Unavailable,
            GridNavigationBodyTraceStatus.ArithmeticOverflow =>
                NavigationVolumeAnchorStatus.CostOverflow,
            GridNavigationBodyTraceStatus.GridCandidateLimitExceeded =>
                gridLimit < mapCapacity
                    ? NavigationVolumeAnchorStatus.BudgetExceeded
                    : NavigationVolumeAnchorStatus.CapacityExceeded,
            GridNavigationBodyTraceStatus.AddressLimitExceeded =>
                addressLimit < coveredAddressCapacity
                    ? NavigationVolumeAnchorStatus.BudgetExceeded
                    : NavigationVolumeAnchorStatus.CapacityExceeded,
            _ => NavigationVolumeAnchorStatus.BudgetExceeded
        };

    internal static NavigationVolumeAnchorStatus ResolveFinalStatus(
        ulong worldSequenceBefore,
        ulong worldSequenceAfter,
        NavigationVolumeAnchorStatus result) =>
        worldSequenceBefore == worldSequenceAfter
            ? result
            : NavigationVolumeAnchorStatus.Stale;

    private TraversalMedia FilterPassableMedia(
        NavigationNodeRef node,
        TraversalMedia media)
    {
        if ((media & TraversalMedia.Solid) != 0 && !IsPassable(node, TraversalMedium.Solid))
            media &= ~TraversalMedia.Solid;
        if ((media & TraversalMedia.Gas) != 0 && !IsPassable(node, TraversalMedium.Gas))
            media &= ~TraversalMedia.Gas;
        if ((media & TraversalMedia.Liquid) != 0 && !IsPassable(node, TraversalMedium.Liquid))
            media &= ~TraversalMedia.Liquid;
        return media;
    }

    private bool IsPassable(NavigationNodeRef node, TraversalMedium medium)
        => IsPassable(node, medium, out _);

    private bool IsPassable(NavigationNodeRef node, TraversalMedium medium, out GridCellPrism prism)
    {
        TraversalMedia flag = NavigationCell.ToMedia(medium);
        return _graph.TryGetNodeState(node, medium, out NavigationNodeState state, out prism)
            && state.IsPresent && !state.IsBlocked && IsPassable(state.Cell, flag);
    }

    private bool IsPassable(in NavigationCell cell, TraversalMedia flag) =>
        (_profile.AllowedMedia & flag) != 0 && _profile.Shape.Height <= cell.HeightClearance
        && TraversalEvaluator.IsCellPassable(cell, flag, _profile.Capabilities, _profile.Shape.Radius, _areaPolicy, out _);
}
