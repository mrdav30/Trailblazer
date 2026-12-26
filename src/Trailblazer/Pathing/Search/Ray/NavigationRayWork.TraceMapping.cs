//=======================================================================
// NavigationRayWork.TraceMapping.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Utility;

namespace Trailblazer.Pathing;

/// <content>Traces the segment through GridForge and maps each interval to navigation candidates.</content>
internal sealed partial class NavigationRayWork
{
    private NavigationRayStatus Trace(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        if (!_request.TryGetTraceEndpoints(out Vector3d traceStart, out Vector3d traceEnd))
            return NavigationRayStatus.CostOverflow;

        int gridLimit = useGuideMeter
            ? _workspace.MapCapacity
            : Math.Min(_workspace.MapCapacity, queryMeter!.RemainingLookupProbes);
        int addressLimit = useGuideMeter
            ? _workspace.CoveredAddressCapacity
            : Math.Min(
                _workspace.CoveredAddressCapacity,
                queryMeter!.RemainingCoveredVoxelIntervals);
        int outputLimit = Math.Min(
            _workspace.TraceIntervalCapacity,
            useGuideMeter
                ? guideMeter.GetTraceIntervalAllowance()
                : queryMeter!.RemainingTraceIntervals);
        long candidateWorkLimit = useGuideMeter
            ? guideMeter.GetCurrentNodeLookupAllowance()
            : queryMeter!.RemainingGridCandidateWork;
        ulong before = _request.World.ChangeSequence;
        GridTraceIntervalReport report = GridTracer.TraceIntervalsInto(
            _request.World,
            traceStart,
            traceEnd,
            _workspace.TraceIntervals,
            _workspace.TraceScratch,
            gridLimit,
            addressLimit,
            outputLimit,
            candidateWorkLimit);
        ulong after = _request.World.ChangeSequence;

        int traceIntervals = report.Status == GridTraceIntervalStatus.OutputLimitExceeded
            ? outputLimit
            : report.IntervalCount;
        if (useGuideMeter)
        {
            guideMeter.TryConsumeCurrentNodeLookupProbes(
                checked(report.GridCandidateCount + report.AddressCandidateCount));
            guideMeter.TryConsumeTraceIntervals(traceIntervals);
        }
        else
        {
            queryMeter!.TryConsumeLookupProbes(report.GridCandidateCount);
            queryMeter.TryConsumeCoveredVoxelIntervals(report.AddressCandidateCount);
            queryMeter.TryConsumeTraceIntervals(traceIntervals);
        }
        _worldChangeSequence = after;
        return ResolveTraceStatus(
            before,
            after,
            report.Status,
            gridLimit,
            _workspace.MapCapacity,
            addressLimit,
            _workspace.CoveredAddressCapacity,
            outputLimit,
            _workspace.TraceIntervalCapacity);
    }

    internal static NavigationRayStatus ResolveTraceStatus(
        ulong worldSequenceBefore,
        ulong worldSequenceAfter,
        GridTraceIntervalStatus status,
        int gridLimit,
        int mapCapacity,
        int addressLimit,
        int coveredAddressCapacity,
        int outputLimit,
        int traceIntervalCapacity)
    {
        if (worldSequenceBefore != worldSequenceAfter)
            return NavigationRayStatus.Stale;
        return status switch
        {
            GridTraceIntervalStatus.Complete => NavigationRayStatus.Pending,
            GridTraceIntervalStatus.UnrepresentableGeometry => NavigationRayStatus.CostOverflow,
            GridTraceIntervalStatus.GridCandidateLimitExceeded =>
                gridLimit < mapCapacity
                    ? NavigationRayStatus.BudgetExceeded
                    : NavigationRayStatus.CapacityExceeded,
            GridTraceIntervalStatus.AddressCandidateLimitExceeded =>
                addressLimit < coveredAddressCapacity
                    ? NavigationRayStatus.BudgetExceeded
                    : NavigationRayStatus.CapacityExceeded,
            GridTraceIntervalStatus.CandidateWorkLimitExceeded =>
                NavigationRayStatus.BudgetExceeded,
            _ => outputLimit < traceIntervalCapacity
                ? NavigationRayStatus.BudgetExceeded
                : NavigationRayStatus.CapacityExceeded
        };
    }

    private NavigationRayStatus MapIntervals(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        ReadOnlySpan<GridTraceInterval> intervals = _workspace.TraceIntervals.AsReadOnlySpan();
        int mapOrdinal = -1;
        for (int ordinal = 0; ordinal < intervals.Length; ordinal++)
        {
            NavigationRayStatus status = MapOne(ordinal, intervals[ordinal],
                queryMeter, ref guideMeter, useGuideMeter, ref mapOrdinal);
            if (status != NavigationRayStatus.Pending)
                return status;
        }
        return NavigationRayStatus.Pending;
    }

    internal NavigationRayStatus MapOne(
        int ordinal,
        in GridTraceInterval interval,
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter,
        ref int mapOrdinal)
    {
        NavigationWorldGraph graph = _request.ExpectedGraph;
        ref NavigationRayChainRecord record = ref _workspace.ChainRecords[ordinal];
        record = default;
        record.PredecessorOrdinal = -1;
        record.RootOrdinal = -1;
        if (!TryConsumeLookup(
                queryMeter,
                ref guideMeter,
                useGuideMeter,
                1))
            return NavigationRayStatus.BudgetExceeded;
        if (_request.World.MayHaveOverlappingRegistrations)
        {
            int limit = useGuideMeter ? guideMeter.GetCurrentNodeLookupAllowance() : queryMeter!.RemainingLookupProbes;
            var visibility = _request.World.GetCellVisibility(interval.Cell, limit, out int probes);
            TryConsumeLookup(queryMeter, ref guideMeter, useGuideMeter, probes);
            if (visibility == GridCellVisibility.Stale)
                return NavigationRayStatus.Stale;
            if (visibility == GridCellVisibility.ProbeLimitReached)
                return NavigationRayStatus.BudgetExceeded;
            if (visibility == GridCellVisibility.UnsupportedGeometry)
                return NavigationRayStatus.Blocked;
            if (visibility == GridCellVisibility.Masked)
            {
                // Recovery may waive exterior distance at one end. A positive-length
                // interval masking a published spatial grid is still inside that domain.
                if (_request.EndpointAllowance is NavigationRayEndpointAllowance.StartPrefix or NavigationRayEndpointAllowance.DestinationSuffix
                    && interval.TEnter < interval.TExit
                    && graph.TryGetMapId(interval.ConfigurationKey, interval.Cell.GridIndex,
                        interval.Cell.GridSpawnToken, out string maskedMap)
                    && !graph.IsPlanarMap(maskedMap))
                {
                    _maskedSpatialLimit = _request.EndpointAllowance == NavigationRayEndpointAllowance.StartPrefix
                        ? FixedMath.Min(_maskedSpatialLimit, interval.TEnter)
                        : FixedMath.Max(_maskedSpatialLimit, interval.TExit);
                }
                return NavigationRayStatus.Pending;
            }
        }
        // Resolve the physical registration first. An unmapped winner blocks its part of
        // the ray, while a replacement of an existing binding makes the graph stale.
        if (!_request.World.TryGetGrid(interval.Cell, out VoxelGrid? grid))
            return NavigationRayStatus.Stale;
        // The ordinal belongs only to this trace's immutable graph. A seam or
        // replacement must resolve its own binding, even for identical geometry.
        NavigationMapInstance? instance = mapOrdinal < 0 ? null : graph.GetInstance(mapOrdinal);
        if (instance == null || !instance.GridIdentity.Matches(
                interval.Cell.WorldSpawnToken, interval.Cell.GridIndex, interval.Cell.GridSpawnToken))
        {
            if (!graph.TryGetMapId(grid!, out string resolved))
                return NavigationRayStatus.Pending;
            mapOrdinal = graph.FindMapOrdinal(resolved);
            System.Diagnostics.Debug.Assert(mapOrdinal >= 0,
                "the immutable configuration index and map directory are built and replaced together");
            instance = graph.GetInstance(mapOrdinal);
        }
        if (!instance.Map.IsSpatial || !instance.IsMaterialized)
            return NavigationRayStatus.Pending;
        if (!IsTraceIntervalCurrent(
                instance.GridIdentity.Matches(
                    interval.Cell.WorldSpawnToken,
                    interval.Cell.GridIndex,
                    interval.Cell.GridSpawnToken),
                instance.GridIdentity.ConfigurationKey == interval.ConfigurationKey,
                instance.GridLastChangeSequence == interval.GridLastChangeSequence))
        {
            return NavigationRayStatus.Stale;
        }
        if (!interval.IsPhysicallyPresent)
            return NavigationRayStatus.Pending;

        string mapId = instance.MapId;
        NavigationRayMappingSnapshot snapshot = default;
        bool cached = _activeMappingMemo != null
            && _activeMappingMemo.TryGet(interval.Cell.VoxelIndex, out snapshot);
        NavigationNodeRef node = snapshot.Node;
        NavigationCellAddress address = default;
        if (!cached)
        {
            address = new NavigationCellAddress(mapId, interval.Cell.VoxelIndex);
            if (!graph.TryGetNodeRef(mapOrdinal, interval.Cell.VoxelIndex, out node))
                return NavigationRayStatus.Pending;
        }
        if (!_workspace.Dependencies.TryRecordPage(
                mapId,
                node.CellSlot / NavigationSemanticPage.SlotCount))
        {
            return NavigationRayStatus.CapacityExceeded;
        }
        NavigationSurfaceComponentKey component;
        if (cached)
        {
            // Every member of this single-map Solid component shares the mapped address's map ID.
            component = new NavigationSurfaceComponentKey(
                new NavigationCellAddress(mapId, snapshot.Representative), TraversalMedium.Solid);
        }
        else if (!graph.TryGetSurfaceComponent(
                address,
                Medium,
                out component,
                out _))
        {
            return NavigationRayStatus.Pending;
        }
        if (!_workspace.Dependencies.TryRecordComponent(component))
            return NavigationRayStatus.CapacityExceeded;
        // The trace proves representable geometry. Reuse structural lookup facts,
        // but read the effective cell directly rather than retaining a second copy.
        if (!cached && graph.IsSurfaceComponentClosed(component))
            return NavigationRayStatus.Pending;
        bool hasCell = instance.TryGetEffectiveCell(node.CellSlot, out NavigationCell cell);
        System.Diagnostics.Debug.Assert(hasCell,
            "an open structural component contains only effective cells supporting its medium");
        byte obstacleCount = snapshot.ObstacleCount;
        if (!cached)
        {
            bool hasPhysicalState = instance.TryGetPhysicalState(
                node.CellSlot, out bool isPresent, out obstacleCount);
            System.Diagnostics.Debug.Assert(hasPhysicalState && isPresent,
                "a present trace interval with the exact captured grid identity and sequence has published physical state");
            _activeMappingMemo?.Remember(interval.Cell.VoxelIndex, node, component, obstacleCount);
        }
        // Positive immutable facts never cache this request's passability decision.
        if (obstacleCount != 0 || !_evaluator.IsCellPassable(cell, out _))
            return NavigationRayStatus.Pending;

        record.Node = node;
        record.State = NavigationRayChainRecordState.Unreached;
        record.IsSemanticCostNeutral = true;
        return NavigationRayStatus.Pending;
    }

    internal static bool IsTraceIntervalCurrent(
        bool identityMatches,
        bool configurationMatches,
        bool sequenceMatches) =>
        identityMatches
        && configurationMatches
        && sequenceMatches;

    private bool TryConsumeLookup(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter,
        int count)
    {
        bool consumed = useGuideMeter
            ? guideMeter.TryConsumeCurrentNodeLookupProbes(count)
            : queryMeter!.TryConsumeLookupProbes(count);
        _meterBlocked |= !consumed;
        return consumed;
    }
}
