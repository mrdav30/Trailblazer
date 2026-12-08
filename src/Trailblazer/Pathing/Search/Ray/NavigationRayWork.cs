//=======================================================================
// NavigationRayWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using FixedMathSharp.Geometry;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Utility;

namespace Trailblazer.Pathing;

/// <summary>Evaluates one bounded straight segment through the immutable navigation graph.</summary>
internal sealed partial class NavigationRayWork
{
    private readonly NavigationRayWorkspace _workspace;
    private readonly NavigationWorkMeter _bodySampleMeter = new(default);
    private Fixed64 _maskedSpatialLimit;
    private NavigationRayRequest _request;
    private TraversalEvaluator _evaluator;
    private ulong _worldChangeSequence;
    private bool _meterBlocked;
    private bool _begun;
    private NavigationRayMappingMemo? _activeMappingMemo;

    internal NavigationRayWork(NavigationRayWorkspace workspace)
    {
        ChronicleGuard.ThrowIfNull(workspace, nameof(workspace));
        _workspace = workspace;
        Status = NavigationRayStatus.Pending;
    }

    internal NavigationRayWorkspace Workspace => _workspace;
    internal NavigationRayStatus Status { get; private set; }

    internal NavigationRayResult Result { get; private set; }

    // Valid only until Reset, while the owning immediate workspace is exclusively held.
    internal bool TryGetSuccessfulDependencies(out NavigationDependencyWorkspace dependencies, out ulong worldSequence)
    {
        dependencies = _workspace.Dependencies;
        worldSequence = _worldChangeSequence;
        return Status == NavigationRayStatus.Success;
    }

    private TraversalMedium Medium => _request.Medium;

    internal void Begin(in NavigationRayRequest request)
    {
        Reset();
        _request = request;
        _maskedSpatialLimit = request.EndpointAllowance == NavigationRayEndpointAllowance.StartPrefix
            ? Fixed64.MaxValue : Fixed64.MinValue;
        _evaluator = new TraversalEvaluator(
            request.ExpectedGraph,
            request.Profile,
            request.AreaPolicy,
            request.Medium);
        Result = default;
        Status = NavigationRayStatus.Pending;
        _worldChangeSequence = 0;
        _meterBlocked = false;
        _begun = true;
    }

    internal void Reset()
    {
        ReleaseExplicitConnectionReferences();
        _workspace.Reset();
        _request = default;
        _evaluator = default;
        Result = default;
        Status = NavigationRayStatus.Pending;
        _worldChangeSequence = 0;
        _meterBlocked = false;
        _begun = false;
        _activeMappingMemo = null;
    }

    internal NavigationRayStatus Advance(NavigationWorkMeter meter)
    {
        ChronicleGuard.ThrowIfNull(meter, nameof(meter));
        GuideSampleWorkMeter unused = default;
        return AdvanceCore(meter, ref unused, useGuideMeter: false);
    }

    internal NavigationRayStatus Advance(ref GuideSampleWorkMeter meter) =>
        AdvanceCore(null, ref meter, useGuideMeter: true);

    private NavigationRayStatus AdvanceCore(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        if (!_begun || Status != NavigationRayStatus.Pending)
            return Status;
        if (useGuideMeter
            && Medium is TraversalMedium.Gas or TraversalMedium.Liquid)
        {
            return Finish(NavigationRayStatus.Blocked);
        }

        NavigationRayStatus traceStatus = Trace(
            queryMeter,
            ref guideMeter,
            useGuideMeter);
        if (traceStatus != NavigationRayStatus.Pending)
            return Finish(traceStatus);
        NavigationRayStatus mapStatus = MapIntervals(
            queryMeter,
            ref guideMeter,
            useGuideMeter);
        if (mapStatus != NavigationRayStatus.Pending)
            return Finish(mapStatus);
        return EvaluateChain(queryMeter, ref guideMeter, useGuideMeter);
    }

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
        for (int ordinal = 0; ordinal < intervals.Length; ordinal++)
        {
            NavigationRayStatus status = MapOne(ordinal, intervals[ordinal],
                queryMeter, ref guideMeter, useGuideMeter);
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
        bool useGuideMeter)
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
                if (_request.EndpointAllowance != NavigationRayEndpointAllowance.None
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
        if (!graph.TryGetMapId(grid!, out string mapId))
            return NavigationRayStatus.Pending;
        bool hasInstance = graph.TryGetMap(
            mapId,
            out NavigationMapInstance instance);
        System.Diagnostics.Debug.Assert(
            hasInstance,
            "the immutable configuration index and map directory are built and replaced together");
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

        NavigationRayMappingSnapshot snapshot = default;
        bool cached = _activeMappingMemo != null
            && _activeMappingMemo.TryGet(interval.Cell.VoxelIndex, out snapshot);
        NavigationNodeRef node = snapshot.Node;
        NavigationCellAddress address = default;
        if (!cached)
        {
            address = new NavigationCellAddress(mapId, interval.Cell.VoxelIndex);
            if (!graph.TryGetNodeRef(address, out node))
                return NavigationRayStatus.Pending;
        }
        if (!_workspace.Dependencies.TryRecordPage(
                mapId,
                node.CellSlot / NavigationSemanticPage.SlotCount))
        {
            return NavigationRayStatus.CapacityExceeded;
        }
        NavigationSurfaceComponentKey component = snapshot.Component;
        if (!cached && !graph.TryGetSurfaceComponent(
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
            if (_activeMappingMemo != null)
            {
                _activeMappingMemo.GetSlot(interval.Cell.VoxelIndex) = new NavigationRayMappingSnapshot
                {
                    Index = interval.Cell.VoxelIndex,
                    Node = node,
                    Component = component,
                    ObstacleCount = obstacleCount,
                    IsValid = true
                };
            }
        }
        // Positive immutable facts never cache this request's passability decision.
        if (obstacleCount != 0 || !_evaluator.IsCellPassable(cell, out _))
            return NavigationRayStatus.Pending;

        record.Node = node;
        record.State = NavigationRayChainRecordState.Unreached;
        record.IsSemanticCostNeutral = true;
        return NavigationRayStatus.Pending;
    }

    internal NavigationRayStatus EvaluateChain(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        NavigationRayChainRecord[] records = _workspace.ChainRecords;
        int count = _workspace.TraceIntervals.Count;
        NavigationSurfaceComponentKey finishComponent = default;
        if (_request.ChainConstraint.Kind
                == NavigationRayChainConstraintKind.FinishAddress
            && !_request.ExpectedGraph.TryGetSurfaceComponent(
                _request.ChainConstraint.TargetAddress,
                Medium,
                out finishComponent,
                out _))
        {
            return Finish(NavigationRayStatus.Stale);
        }
        bool permitsStartPrefix = _request.EndpointAllowance
            == NavigationRayEndpointAllowance.StartPrefix;
        bool permitsDestinationSuffix = _request.EndpointAllowance
            == NavigationRayEndpointAllowance.DestinationSuffix;
        Fixed64 firstSeedParameter = Fixed64.MaxValue;
        if (permitsStartPrefix)
        {
            for (int ordinal = 0; ordinal < count; ordinal++)
            {
                if (records[ordinal].State == NavigationRayChainRecordState.Unreached
                    && MatchesSeedConstraint(ordinal, finishComponent)
                    && _workspace.TraceIntervals[ordinal].TEnter < firstSeedParameter)
                {
                    firstSeedParameter = _workspace.TraceIntervals[ordinal].TEnter;
                }
            }
            NavigationRayChainConstraintKind constraintKind =
                _request.ChainConstraint.Kind;
            if (_maskedSpatialLimit < firstSeedParameter)
                return FinishBlocked();
            if (constraintKind is NavigationRayChainConstraintKind.SourceAddress
                    or NavigationRayChainConstraintKind.SelectedEdge)
            {
                for (int ordinal = 0; ordinal < count; ordinal++)
                {
                    if (records[ordinal].State == NavigationRayChainRecordState.Unreached
                        && _workspace.TraceIntervals[ordinal].TEnter < firstSeedParameter)
                    {
                        return FinishBlocked();
                    }
                }
            }
        }
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            GridTraceInterval interval = _workspace.TraceIntervals[ordinal];
            ref NavigationRayChainRecord record = ref records[ordinal];
            NavigationRayStatus seedStatus = NavigationRayStatus.Pending;
            if (record.State != NavigationRayChainRecordState.Unreached
                || (permitsStartPrefix
                    ? interval.TEnter != firstSeedParameter
                    : interval.TEnter > Fixed64.Zero || interval.TExit < Fixed64.Zero)
                || !CanSeed(
                    ordinal,
                    finishComponent,
                    queryMeter,
                    ref guideMeter,
                    useGuideMeter,
                    out seedStatus))
            {
                if (_meterBlocked)
                    return Finish(NavigationRayStatus.BudgetExceeded);
                if (seedStatus != NavigationRayStatus.Pending)
                    return Finish(seedStatus);
                continue;
            }
            record.RootOrdinal = ordinal;
            record.ArrivalParameter = Fixed64.Zero;
            record.TraversalCost = Fixed64.Zero;
            record.IsSemanticCostNeutral = true;
            record.State = NavigationRayChainRecordState.Ready;
        }

        bool progressed;
        do
        {
            progressed = false;
            for (int ordinal = 0; ordinal < count; ordinal++)
            {
                ref NavigationRayChainRecord record = ref records[ordinal];
                if (record.State != NavigationRayChainRecordState.Ready)
                    continue;
                NavigationRayStatus finishStatus = NavigationRayStatus.Pending;
                if (!permitsDestinationSuffix
                    && CanFinish(
                        ordinal,
                        queryMeter,
                        ref guideMeter,
                        useGuideMeter,
                        out finishStatus))
                    return FinishSuccess(ordinal);
                if (_meterBlocked)
                    return Finish(NavigationRayStatus.BudgetExceeded);
                if (finishStatus != NavigationRayStatus.Pending)
                    return Finish(finishStatus);

                record.State = NavigationRayChainRecordState.Expanded;
                progressed = true;
                NavigationRayChainConstraintKind constraintKind =
                    _request.ChainConstraint.Kind;
                if (constraintKind == NavigationRayChainConstraintKind.SourceAddress
                    || (constraintKind == NavigationRayChainConstraintKind.SelectedEdge
                        && record.PredecessorOrdinal >= 0))
                {
                    continue;
                }

                NavigationRayStatus expansion = Expand(
                    ordinal,
                    queryMeter,
                    ref guideMeter,
                    useGuideMeter);
                if (expansion != NavigationRayStatus.Pending)
                    return Finish(expansion);
            }
        }
        while (progressed);

        if (permitsDestinationSuffix)
            return FinishDestinationSuffix(queryMeter, ref guideMeter, useGuideMeter);
        return FinishBlocked();
    }

    private NavigationRayStatus FinishDestinationSuffix(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        Fixed64 farthestExit = Fixed64.MinValue;
        NavigationRayChainRecord[] records = _workspace.ChainRecords;
        int count = _workspace.TraceIntervals.Count;
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            if (ShouldAdvanceFarthestExit(
                    records[ordinal].State,
                    _workspace.TraceIntervals[ordinal].TExit,
                    farthestExit))
            {
                farthestExit = _workspace.TraceIntervals[ordinal].TExit;
            }
        }
        if (_maskedSpatialLimit > farthestExit)
            return FinishBlocked();
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            if (records[ordinal].State != NavigationRayChainRecordState.Expanded
                || _workspace.TraceIntervals[ordinal].TExit != farthestExit)
            {
                continue;
            }
            if (CanFinish(
                    ordinal,
                    queryMeter,
                    ref guideMeter,
                    useGuideMeter,
                    out NavigationRayStatus finishStatus))
                return FinishSuccess(ordinal);
            if (_meterBlocked)
                return Finish(NavigationRayStatus.BudgetExceeded);
            if (finishStatus != NavigationRayStatus.Pending)
                return Finish(finishStatus);
        }
        return FinishBlocked();
    }

    private NavigationRayStatus Expand(
        int sourceOrdinal,
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        if (!useGuideMeter
            && Medium is TraversalMedium.Gas or TraversalMedium.Liquid)
        {
            return ExpandVolume(sourceOrdinal, queryMeter!);
        }

        NavigationWorldGraph graph = _request.ExpectedGraph;
        NavigationRayChainRecord[] records = _workspace.ChainRecords;
        ref NavigationRayChainRecord sourceRecord = ref records[sourceOrdinal];
        if (!TryGetIncomingPortal(
                sourceOrdinal,
                queryMeter,
                ref guideMeter,
                useGuideMeter,
                out GridNavigationPortal incomingPortal))
        {
            return NavigationRayStatus.BudgetExceeded;
        }
        graph.TryGetNodeAddress(
            sourceRecord.Node,
            out NavigationCellAddress sourceAddress);
        // A retained selected-edge ordinal includes dormant authored neighbors.
        NavigationSurfaceEdgeEnumerator edges =
            _request.ChainConstraint.Kind == NavigationRayChainConstraintKind.SelectedEdge
                ? graph.EnumerateStructuralSurfaceEdges(sourceRecord.Node)
                : graph.EnumerateSurfaceEdges(sourceRecord.Node);
        int edgeSteps = int.MaxValue;
        NavigationSurfaceEdgeAdvanceStatus advance;
        while ((advance = useGuideMeter
                ? edges.AdvanceOne(ref guideMeter, ref edgeSteps)
                : edges.AdvanceOne(queryMeter, ref edgeSteps))
            is NavigationSurfaceEdgeAdvanceStatus.Pending or NavigationSurfaceEdgeAdvanceStatus.Edge)
        {
            if (advance == NavigationSurfaceEdgeAdvanceStatus.Pending)
                continue;

            NavigationGraphEdge edge = edges.Current;
            int edgeOrdinal = edges.CurrentOrdinal;
            if (!AllowsEdge(sourceAddress, edge.Target, edgeOrdinal))
                continue;
            Fixed64 edgeCost;
            int targetOrdinal;
            Fixed64 targetParameter;
            NavigationExplicitConnectionRecord incomingExplicit = null!;
            NavigationRayStatus legStatus = NavigationRayStatus.Success;
            bool unequalPortal = sourceRecord.EnteredThroughUnequalPortal;
            if (edge.Kind == NavigationGraphEdgeKind.Explicit)
            {
                legStatus = EvaluateExplicitEdge(
                    sourceOrdinal,
                    sourceRecord.Node,
                    edge,
                    incomingPortal,
                    queryMeter,
                    ref guideMeter,
                    useGuideMeter,
                    ref unequalPortal,
                    out edgeCost,
                    out targetOrdinal,
                    out targetParameter);
                incomingExplicit = edge.ExplicitConnection;
            }
            else
            {
                TraversalEvaluationStatus evaluation = _evaluator.EvaluateEdge(
                    sourceRecord.Node,
                    edge,
                    out TraversalEdgeEvidence evidence);
                edgeCost = evidence.Cost;
                if (evaluation == TraversalEvaluationStatus.CostOverflow)
                    return NavigationRayStatus.CostOverflow;
                if (evaluation != TraversalEvaluationStatus.Passable)
                    continue;
                if (!TryConsumePortal(queryMeter, ref guideMeter, useGuideMeter)
                    || !GridCellGeometry.TryGetNavigationPortalTraversalParameters(
                        evidence.SourcePrism,
                        evidence.TargetPrism,
                        evidence.Portal,
                        _request.Start,
                        _request.End,
                        _request.Profile.Shape.Radius,
                        _request.Profile.Shape.Height,
                        out Fixed64 sourceParameter,
                        out targetParameter))
                {
                    if (_meterBlocked)
                        return NavigationRayStatus.BudgetExceeded;
                    continue;
                }
                GridTraceInterval sourceInterval = _workspace.TraceIntervals[sourceOrdinal];
                targetOrdinal = ResolvePortalTargetOrdinal(
                    sourceParameter,
                    sourceRecord.ArrivalParameter,
                    sourceInterval.TEnter,
                    sourceInterval.TExit,
                    FindTarget(edge.Target, targetParameter));
                if (targetOrdinal < 0)
                    continue;
                Vector3d sourcePoint = Vector3d.Lerp(
                    _request.Start,
                    _request.End,
                    sourceRecord.ArrivalParameter);
                Vector3d portalPoint = Vector3d.Lerp(
                    _request.Start,
                    _request.End,
                    sourceParameter);
                System.Diagnostics.Debug.Assert(
                    sourceRecord.IncomingExplicitConnection == null
                    || new FixedSegment(sourcePoint, portalPoint).Contains(
                        sourceRecord.IncomingExplicitConnection.Definition.ExitAnchor),
                    "a successful explicit exit lies on the traced ray inside the convex source prism and therefore on its following ordinary portal leg");
                var allowance = GetEndpointAllowance(sourceOrdinal, sourceRecord, isFinalSegment: false);
                if (!TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter)
                    || !GridCellGeometry.IsNavigationBodySegmentValid(
                        evidence.SourcePrism,
                        sourcePoint,
                        portalPoint,
                        _request.Profile.Shape.Radius,
                        _request.Profile.Shape.Height,
                        incomingPortal,
                        evidence.Portal,
                        allowance))
                {
                    if (_meterBlocked)
                        return NavigationRayStatus.BudgetExceeded;
                    continue;
                }
                legStatus = CertifySurfaceLeg(sourceRecord.Node, edge.Target, allowance == GridNavigationBodySegmentEndpointAllowance.None
                    ? sourcePoint : portalPoint, targetParameter, queryMeter, ref guideMeter, useGuideMeter, evidence, ref unequalPortal);
            }
            if (legStatus != NavigationRayStatus.Success)
            {
                if (legStatus == NavigationRayStatus.Blocked)
                    continue;
                return legStatus;
            }
            if (!Fixed64.TryAdd(
                    sourceRecord.TraversalCost,
                    edgeCost,
                    out Fixed64 traversalCost))
            {
                return NavigationRayStatus.CostOverflow;
            }

            ref NavigationRayChainRecord targetRecord = ref records[targetOrdinal];
            bool isEarlierContinuation = IsEarlierContinuation(
                    targetRecord,
                    targetParameter,
                    incomingExplicit);
            ApplyContinuation(
                ref targetRecord,
                candidatePassable: true,
                isEarlierContinuation,
                sourceOrdinal,
                sourceRecord.RootOrdinal,
                targetParameter,
                traversalCost,
                incomingExplicit,
                sourceRecord.IsSemanticCostNeutral && IsSemanticCostNeutral(edge), unequalPortal);
        }
        return advance == NavigationSurfaceEdgeAdvanceStatus.Blocked
            ? NavigationRayStatus.BudgetExceeded
            : NavigationRayStatus.Pending;
    }

    private NavigationRayStatus ExpandVolume(
        int sourceOrdinal,
        NavigationWorkMeter meter)
    {
        NavigationWorldGraph graph = _request.ExpectedGraph;
        NavigationRayChainRecord[] records = _workspace.ChainRecords;
        ref NavigationRayChainRecord sourceRecord = ref records[sourceOrdinal];
        var source = new NavigationMediumStateRef(sourceRecord.Node, Medium);
        var edges = new NavigationTraversalEdgeEnumerator(
            _request.World,
            graph,
            source,
            _request.Profile,
            _request.AreaPolicy,
            _workspace,
            allowTransitions: false,
            emittedSurfaceOrdinal: -1);
        var segmentEvaluator = new NavigationVolumeEdgeEvaluator(
            _request.World,
            graph,
            _request.Profile,
            _request.AreaPolicy,
            Medium,
            _workspace);
        int edgeSteps = int.MaxValue;
        int connectionSteps = int.MaxValue;
        NavigationTraversalEdgeAdvanceStatus advance;
        while ((advance = edges.AdvanceOne(
                meter,
                _workspace.Dependencies,
                ref edgeSteps,
                ref connectionSteps)) == NavigationTraversalEdgeAdvanceStatus.Edge)
        {
            System.Diagnostics.Debug.Assert(
                edges.CurrentKind == NavigationTraversalEdgeKind.Volume
                && edges.CurrentTarget.Medium == Medium,
                "a transition-disabled volume enumerator emits only same-medium volume edges");
            if (!AllowsEdge(
                    GetAddress(sourceRecord.Node),
                    edges.CurrentTarget.Node,
                    edges.CurrentOrdinal))
            {
                continue;
            }

            int targetOrdinal = FindVolumeTarget(
                sourceOrdinal,
                edges.CurrentTarget.Node,
                edges.CurrentVolumeIsShortcut,
                out Fixed64 targetParameter);
            if (targetOrdinal < 0)
                continue;
            Vector3d sourcePoint = Vector3d.Lerp(
                _request.Start,
                _request.End,
                sourceRecord.ArrivalParameter);
            Vector3d targetPoint = Vector3d.Lerp(
                _request.Start,
                _request.End,
                targetParameter);
            NavigationTraversalEvaluationStatus segmentStatus =
                segmentEvaluator.CertifyRaySegment(
                    source,
                    edges.CurrentTarget,
                    sourcePoint,
                    targetPoint,
                    meter,
                    _workspace.Dependencies);
            NavigationRayStatus terminalStatus = ResolveVolumeTraversalStatus(
                segmentStatus,
                sourceRecord.TraversalCost,
                edges.CurrentCost,
                out Fixed64 traversalCost);
            if (terminalStatus != NavigationRayStatus.Pending)
                return terminalStatus;

            ref NavigationRayChainRecord targetRecord = ref records[targetOrdinal];
            bool isEarlierContinuation = IsEarlierContinuation(
                targetRecord,
                targetParameter,
                null!);
            ApplyContinuation(
                ref targetRecord,
                segmentStatus == NavigationTraversalEvaluationStatus.Passable,
                isEarlierContinuation,
                sourceOrdinal,
                sourceRecord.RootOrdinal,
                targetParameter,
                traversalCost,
                null!,
                sourceRecord.IsSemanticCostNeutral
                    && IsSemanticCostNeutral(edges.CurrentTarget.Node));
        }
        System.Diagnostics.Debug.Assert(
            advance != NavigationTraversalEdgeAdvanceStatus.Blocked,
            "volume-ray enumeration uses an unbounded local edge-step allowance");
        return MapTraversalAdvanceStatus(advance);
    }

    private int FindVolumeTarget(
        int sourceOrdinal,
        NavigationNodeRef target,
        bool isShortcut,
        out Fixed64 targetParameter)
    {
        NavigationWorldGraph graph = _request.ExpectedGraph;
        NavigationRayChainRecord sourceRecord = _workspace.ChainRecords[sourceOrdinal];
        if (!isShortcut)
        {
            graph.TryGetNodeAddress(
                sourceRecord.Node,
                out NavigationCellAddress sourceAddress);
            graph.TryGetNodeAddress(target, out NavigationCellAddress targetAddress);
            graph.TryGetSeamPrism(sourceAddress, out GridCellPrism sourcePrism);
            graph.TryGetSeamPrism(targetAddress, out GridCellPrism targetPrism);
            GridCellGeometry.TryCreateNavigationPortal(
                sourcePrism,
                targetPrism,
                out GridNavigationPortal portal);
            if (GridCellGeometry.TryGetNavigationPortalTraversalParameters(
                    sourcePrism,
                    targetPrism,
                    portal,
                    _request.Start,
                    _request.End,
                    _request.Profile.Shape.Radius,
                    _request.Profile.Shape.Height,
                    out Fixed64 sourceParameter,
                    out targetParameter))
            {
                GridTraceInterval sourceInterval =
                    _workspace.TraceIntervals[sourceOrdinal];
                return ResolvePortalTargetOrdinal(
                    sourceParameter,
                    sourceRecord.ArrivalParameter,
                    sourceInterval.TEnter,
                    sourceInterval.TExit,
                    FindTarget(target, targetParameter));
            }
        }
        for (int ordinal = 0; ordinal < _workspace.TraceIntervals.Count; ordinal++)
        {
            ref NavigationRayChainRecord targetRecord =
                ref _workspace.ChainRecords[ordinal];
            if (targetRecord.State == NavigationRayChainRecordState.Unavailable
                || !targetRecord.Node.Equals(target))
            {
                continue;
            }
            GridTraceInterval interval = _workspace.TraceIntervals[ordinal];
            targetParameter = interval.TEnter < sourceRecord.ArrivalParameter
                ? sourceRecord.ArrivalParameter
                : interval.TEnter;
            if (targetParameter <= interval.TExit)
                return ordinal;
        }
        targetParameter = default;
        return -1;
    }

    private NavigationRayStatus EvaluateExplicitEdge(
        int sourceOrdinal,
        NavigationNodeRef source,
        in NavigationGraphEdge edge,
        in GridNavigationPortal incomingPortal,
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter,
        ref bool unequalPortal,
        out Fixed64 cost,
        out int targetOrdinal,
        out Fixed64 targetParameter)
    {
        cost = Fixed64.Zero;
        targetOrdinal = -1;
        targetParameter = default;
        TraversalExplicitEdgeStatus status = _evaluator.BeginExplicitEdge(
            source,
            edge,
            out TraversalExplicitEdgeWork work);
        if (status != TraversalExplicitEdgeStatus.Pending)
            return MapExplicitStatus(status);

        NavigationExplicitConnectionRecord record = edge.ExplicitConnection;
        NavigationConnection connection = record.Definition;
        var path = new FixedSegment(_request.Start, _request.End);
        bool geometryPassable = path.Contains(connection.EntryAnchor)
            && path.Contains(connection.ExitAnchor);
        int currentOrdinal = sourceOrdinal;
        Fixed64 currentParameter =
            _workspace.ChainRecords[sourceOrdinal].ArrivalParameter;
        GridNavigationPortal currentIncoming = incomingPortal;
        int portalOrdinal = 0;
        while (status == TraversalExplicitEdgeStatus.Pending)
        {
            if (!TryConsumeConnectionLeg(
                    queryMeter,
                    ref guideMeter,
                    useGuideMeter))
                return NavigationRayStatus.BudgetExceeded;
            status = _evaluator.AdvanceExplicitEdge(
                ref work,
                out TraversalEdgeEvidence evidence);
            if (status == TraversalExplicitEdgeStatus.CostOverflow)
                return MapExplicitStatus(status);
            System.Diagnostics.Debug.Assert(
                evidence.DependencyNode.IsValid,
                "every advanced explicit corridor leg identifies its immutable dependency node");
            if (!TryRecordDependencyNode(evidence.DependencyNode))
                return NavigationRayStatus.CapacityExceeded;
            if (status == TraversalExplicitEdgeStatus.Impassable)
                return NavigationRayStatus.Blocked;

            cost = evidence.Cost;
            if (!geometryPassable)
                continue;
            if (!TryConsumePortal(queryMeter, ref guideMeter, useGuideMeter))
            {
                geometryPassable = false;
                continue;
            }
            bool hasPortalParameters =
                GridCellGeometry.TryGetNavigationPortalTraversalParameters(
                    evidence.SourcePrism,
                    evidence.TargetPrism,
                    evidence.Portal,
                    _request.Start,
                    _request.End,
                    _request.Profile.Shape.Radius,
                    _request.Profile.Shape.Height,
                    out Fixed64 sourceParameter,
                    out Fixed64 nextParameter);
            GridTraceInterval currentInterval =
                _workspace.TraceIntervals[currentOrdinal];
            if (!IsExplicitPortalProgressValid(
                    hasPortalParameters,
                    sourceParameter,
                    currentParameter,
                    currentInterval.TEnter,
                    currentInterval.TExit))
            {
                geometryPassable = false;
                continue;
            }
            int nextOrdinal = FindMapped(
                _workspace,
                evidence.DependencyNode,
                nextParameter);
            if (nextOrdinal < 0)
            {
                geometryPassable = false;
                continue;
            }
            Vector3d currentPoint = Vector3d.Lerp(
                _request.Start,
                _request.End,
                currentParameter);
            Vector3d outgoingPoint = Vector3d.Lerp(
                _request.Start,
                _request.End,
                sourceParameter);
            if (portalOrdinal == 0)
            {
                var firstLeg = new FixedSegment(currentPoint, outgoingPoint);
                NavigationExplicitConnectionRecord prior =
                    _workspace.ChainRecords[sourceOrdinal].IncomingExplicitConnection;
                if (!IsExplicitFirstLegValid(
                        firstLeg,
                        connection.EntryAnchor,
                        prior,
                        _request.Start,
                        _request.End))
                {
                    geometryPassable = false;
                    continue;
                }
            }
            if (!TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter))
            {
                geometryPassable = false;
                continue;
            }
            var allowance = portalOrdinal == 0
                ? GetEndpointAllowance(sourceOrdinal, _workspace.ChainRecords[sourceOrdinal], isFinalSegment: false)
                : GridNavigationBodySegmentEndpointAllowance.None;
            if (!GridCellGeometry.IsNavigationBodySegmentValid(
                    evidence.SourcePrism,
                    currentPoint,
                    outgoingPoint,
                    _request.Profile.Shape.Radius,
                    _request.Profile.Shape.Height,
                    currentIncoming,
                    evidence.Portal,
                    allowance))
            {
                geometryPassable = false;
                continue;
            }

            NavigationRayStatus legStatus = CertifySurfaceLeg(_workspace.ChainRecords[currentOrdinal].Node,
                evidence.DependencyNode, allowance == GridNavigationBodySegmentEndpointAllowance.None ? currentPoint : outgoingPoint,
                nextParameter, queryMeter, ref guideMeter, useGuideMeter, evidence, ref unequalPortal);
            if (legStatus != NavigationRayStatus.Success)
                return legStatus;
            currentOrdinal = nextOrdinal;
            currentParameter = nextParameter;
            currentIncoming = evidence.Portal;
            portalOrdinal++;
        }

        if (_meterBlocked)
            return NavigationRayStatus.BudgetExceeded;
        if (!geometryPassable)
            return NavigationRayStatus.Blocked;
        System.Diagnostics.Debug.Assert(
            _workspace.ChainRecords[currentOrdinal].Node.Equals(edge.Target)
            && _workspace.ChainRecords[currentOrdinal].State
                != NavigationRayChainRecordState.Unavailable,
            "a successful explicit replay ends on the final passable dependency node mapped by FindMapped");
        targetOrdinal = currentOrdinal;
        targetParameter = currentParameter;
        return NavigationRayStatus.Success;
    }

    private static NavigationRayStatus MapExplicitStatus(
        TraversalExplicitEdgeStatus status) =>
        status == TraversalExplicitEdgeStatus.CostOverflow
            ? NavigationRayStatus.CostOverflow
            : NavigationRayStatus.Blocked;

    internal static bool IsExplicitFirstLegValid(
        in FixedSegment firstLeg,
        Vector3d entryAnchor,
        NavigationExplicitConnectionRecord prior,
        Vector3d rayStart,
        Vector3d rayEnd)
    {
        if (!firstLeg.Contains(entryAnchor))
            return false;
        if (prior == null)
            return true;
        Vector3d priorExit = prior.Definition.ExitAnchor;
        return firstLeg.Contains(priorExit)
            && CompareAlongRay(rayStart, rayEnd, priorExit, entryAnchor) <= 0;
    }

    private bool IsEarlierContinuation(
        in NavigationRayChainRecord current,
        Fixed64 candidateArrivalParameter,
        NavigationExplicitConnectionRecord candidateExplicit)
    {
        Vector3d candidate = candidateExplicit != null
            ? candidateExplicit.Definition.ExitAnchor
            : Vector3d.Lerp(
                _request.Start,
                _request.End,
                candidateArrivalParameter);
        Vector3d prior = current.IncomingExplicitConnection != null
            ? current.IncomingExplicitConnection.Definition.ExitAnchor
            : Vector3d.Lerp(
                _request.Start,
                _request.End,
                current.ArrivalParameter);
        return CompareAlongRay(candidate, prior) < 0;
    }

    private int CompareAlongRay(Vector3d first, Vector3d second)
        => CompareAlongRay(_request.Start, _request.End, first, second);

    private static int CompareAlongRay(
        Vector3d rayStart,
        Vector3d rayEnd,
        Vector3d first,
        Vector3d second)
    {
        if (rayEnd.X != rayStart.X)
        {
            return rayEnd.X > rayStart.X
                ? first.X.CompareTo(second.X)
                : second.X.CompareTo(first.X);
        }
        return rayEnd.Z > rayStart.Z
            ? first.Z.CompareTo(second.Z)
            : second.Z.CompareTo(first.Z);
    }

    internal static int FindMapped(
        NavigationRayWorkspace workspace,
        NavigationNodeRef target,
        Fixed64 parameter)
    {
        for (int ordinal = 0; ordinal < workspace.TraceIntervals.Count; ordinal++)
        {
            GridTraceInterval interval = workspace.TraceIntervals[ordinal];
            if (interval.TEnter > parameter)
                break;
            ref NavigationRayChainRecord record = ref workspace.ChainRecords[ordinal];
            if (record.State != NavigationRayChainRecordState.Unavailable
                && record.Node.Equals(target)
                && interval.TExit >= parameter)
            {
                return ordinal;
            }
        }
        return -1;
    }

    internal static bool ContainsParameter(
        Fixed64 enter,
        Fixed64 exit,
        Fixed64 parameter) => enter <= parameter && exit >= parameter;

    internal static int ResolvePortalTargetOrdinal(
        Fixed64 sourceParameter,
        Fixed64 arrivalParameter,
        Fixed64 intervalEnter,
        Fixed64 intervalExit,
        int targetOrdinal) =>
        sourceParameter >= arrivalParameter
        && ContainsParameter(intervalEnter, intervalExit, sourceParameter)
            ? targetOrdinal
            : -1;

    internal static bool IsExplicitPortalProgressValid(
        bool hasPortalParameters,
        Fixed64 sourceParameter,
        Fixed64 currentParameter,
        Fixed64 intervalEnter,
        Fixed64 intervalExit) =>
        hasPortalParameters
        && sourceParameter >= currentParameter
        && ContainsParameter(intervalEnter, intervalExit, sourceParameter);

    internal static bool ShouldAcceptContinuation(
        NavigationRayChainRecordState currentState,
        bool candidateIsEarlier) =>
        currentState == NavigationRayChainRecordState.Unreached
        || candidateIsEarlier;

    internal static void ApplyContinuation(
        ref NavigationRayChainRecord target,
        bool candidatePassable,
        bool candidateIsEarlier,
        int predecessorOrdinal,
        int rootOrdinal,
        Fixed64 arrivalParameter,
        Fixed64 traversalCost,
        NavigationExplicitConnectionRecord incomingExplicitConnection,
        bool isSemanticCostNeutral,
        bool unequalPortal = false)
    {
        if (!candidatePassable
            || !ShouldAcceptContinuation(target.State, candidateIsEarlier))
        {
            return;
        }
        target.PredecessorOrdinal = predecessorOrdinal;
        target.RootOrdinal = rootOrdinal;
        target.ArrivalParameter = arrivalParameter;
        target.TraversalCost = traversalCost;
        target.IncomingExplicitConnection = incomingExplicitConnection;
        target.IsSemanticCostNeutral = isSemanticCostNeutral;
        target.EnteredThroughUnequalPortal = unequalPortal;
        target.State = NavigationRayChainRecordState.Ready;
    }

    private int FindTarget(NavigationNodeRef target, Fixed64 parameter) =>
        FindMapped(_workspace, target, parameter);

    private bool CanSeed(
        int ordinal,
        NavigationSurfaceComponentKey finishComponent,
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter,
        out NavigationRayStatus terminalStatus)
    {
        terminalStatus = NavigationRayStatus.Pending;
        NavigationNodeRef node = _workspace.ChainRecords[ordinal].Node;
        NavigationRayChainConstraint constraint = _request.ChainConstraint;
        NavigationCellAddress address;
        if (constraint.Kind == NavigationRayChainConstraintKind.FinishAddress
            && !MatchesSeedConstraint(ordinal, finishComponent))
        {
            return false;
        }
        if (constraint.Kind is NavigationRayChainConstraintKind.Unrestricted
            or NavigationRayChainConstraintKind.FinishAddress)
        {
            if (_request.EndpointAllowance == NavigationRayEndpointAllowance.StartPrefix)
                return true;
            _request.ExpectedGraph.TryGetNodeAddress(node, out address);
        }
        else
        {
            _request.ExpectedGraph.TryGetNodeAddress(node, out address);
            if (address != constraint.SourceAddress)
            {
                return false;
            }
            if (_request.EndpointAllowance == NavigationRayEndpointAllowance.StartPrefix)
                return true;
        }
        if (!useGuideMeter
            && Medium is TraversalMedium.Gas or TraversalMedium.Liquid)
        {
            var state = new NavigationMediumStateRef(node, Medium);
            return CertifyVolumeSegment(
                state,
                state,
                _request.Start,
                _request.Start,
                queryMeter!,
                out terminalStatus);
        }
        _request.ExpectedGraph.TryGetSeamPrism(address, out GridCellPrism prism);
        return TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter)
            && GridCellGeometry.IsNavigationBodySegmentValid(
                prism,
                _request.Start,
                _request.Start,
                _request.Profile.Shape.Radius,
                _request.Profile.Shape.Height,
                default,
                default,
                GridNavigationBodySegmentEndpointAllowance.None);
    }

    private bool MatchesSeedConstraint(
        int ordinal,
        NavigationSurfaceComponentKey finishComponent)
    {
        NavigationRayChainConstraint constraint = _request.ChainConstraint;
        if (constraint.Kind == NavigationRayChainConstraintKind.Unrestricted)
            return true;
        if (constraint.Kind == NavigationRayChainConstraintKind.FinishAddress)
        {
            _request.ExpectedGraph.TryGetNodeAddress(
                _workspace.ChainRecords[ordinal].Node,
                out NavigationCellAddress seedAddress);
            _request.ExpectedGraph.TryGetSurfaceComponent(
                seedAddress,
                Medium,
                out NavigationSurfaceComponentKey actual,
                out _);
            return actual.Equals(finishComponent);
        }
        _request.ExpectedGraph.TryGetNodeAddress(
            _workspace.ChainRecords[ordinal].Node,
            out NavigationCellAddress address);
        return address == constraint.SourceAddress;
    }

    private bool AllowsEdge(
        NavigationCellAddress source,
        NavigationNodeRef targetNode,
        int edgeOrdinal)
    {
        NavigationRayChainConstraint constraint = _request.ChainConstraint;
        if (constraint.Kind is NavigationRayChainConstraintKind.Unrestricted
            or NavigationRayChainConstraintKind.SeedAddress
            or NavigationRayChainConstraintKind.FinishAddress)
            return true;
        return constraint.Kind == NavigationRayChainConstraintKind.SelectedEdge
            && source == constraint.SourceAddress
            && edgeOrdinal == constraint.EdgeOrdinal
            && GetAddress(targetNode) == constraint.TargetAddress;
    }

    private bool CanFinish(
        int ordinal,
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter,
        out NavigationRayStatus terminalStatus)
    {
        terminalStatus = NavigationRayStatus.Pending;
        GridTraceInterval interval = _workspace.TraceIntervals[ordinal];
        ref NavigationRayChainRecord record = ref _workspace.ChainRecords[ordinal];
        bool permitsDestinationSuffix = _request.EndpointAllowance
            == NavigationRayEndpointAllowance.DestinationSuffix;
        _request.ExpectedGraph.TryGetNodeAddress(
            record.Node,
            out NavigationCellAddress address);
        if (!IsPermittedFinalTarget(
                permitsDestinationSuffix,
                interval.TEnter,
                interval.TExit,
                _request.ChainConstraint.Kind,
                address,
                _request.ChainConstraint.TargetAddress,
                record.PredecessorOrdinal))
        {
            return false;
        }
        Vector3d arrival = Vector3d.Lerp(
            _request.Start,
            _request.End,
            record.ArrivalParameter);
        // EvaluateExplicitEdge certifies this exact arrival-to-end suffix before
        // publishing an incoming explicit continuation into a chain record.
        if (!useGuideMeter
            && Medium is TraversalMedium.Gas or TraversalMedium.Liquid)
        {
            _request.ExpectedGraph.TryGetSeamPrism(
                address,
                out GridCellPrism targetPrism);
            if (record.PredecessorOrdinal >= 0
                && TryGetIncomingPortal(
                    ordinal,
                    queryMeter,
                    ref guideMeter,
                    useGuideMeter,
                    out GridNavigationPortal volumeIncoming)
                && GridCellGeometry.IsNavigationBodySegmentValid(
                    targetPrism,
                    arrival,
                    _request.End,
                    _request.Profile.Shape.Radius,
                    _request.Profile.Shape.Height,
                    volumeIncoming,
                    default,
                    GetEndpointAllowance(ordinal, record, isFinalSegment: true)))
            {
                return true;
            }
            var state = new NavigationMediumStateRef(record.Node, Medium);
            return CertifyVolumeSegment(
                state,
                state,
                arrival,
                _request.End,
                queryMeter!,
                out terminalStatus);
        }
        _request.ExpectedGraph.TryGetSeamPrism(address, out GridCellPrism prism);
        var allowance = GetEndpointAllowance(ordinal, record, isFinalSegment: true);
        bool valid = TryGetIncomingPortal(
                ordinal,
                queryMeter,
                ref guideMeter,
                useGuideMeter,
                out GridNavigationPortal incomingPortal)
            && TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter)
            && GridCellGeometry.IsNavigationBodySegmentValid(
                prism,
                arrival,
                _request.End,
                _request.Profile.Shape.Radius,
                _request.Profile.Shape.Height,
                incomingPortal,
                default,
                allowance);
        // The directed edge allowance already certifies the clipped in-prism portion and
        // explicitly permits the exterior footprint. The preceding portal was checked on entry.
        if (valid && allowance == GridNavigationBodySegmentEndpointAllowance.None)
        {
            bool unequalPortal = record.EnteredThroughUnequalPortal;
            var body = CertifySurfaceLeg(record.Node, record.Node, arrival, Fixed64.One, queryMeter, ref guideMeter, useGuideMeter,
                default, ref unequalPortal);
            if (body == NavigationRayStatus.Blocked)
                return false;
            terminalStatus = body;
            return body == NavigationRayStatus.Success;
        }
        return valid;
    }

    private bool CertifyVolumeSegment(
        NavigationMediumStateRef source,
        NavigationMediumStateRef target,
        Vector3d sourceFoot,
        Vector3d targetFoot,
        NavigationWorkMeter meter,
        out NavigationRayStatus terminalStatus)
    {
        var evaluator = new NavigationVolumeEdgeEvaluator(
            _request.World,
            _request.ExpectedGraph,
            _request.Profile,
            _request.AreaPolicy,
            Medium,
            _workspace);
        NavigationTraversalEvaluationStatus status = evaluator.CertifyRaySegment(
            source,
            target,
            sourceFoot,
            targetFoot,
            meter,
            _workspace.Dependencies);
        terminalStatus = MapVolumeStatus(status);
        return status == NavigationTraversalEvaluationStatus.Passable;
    }

    internal static NavigationRayStatus MapVolumeStatus(
        NavigationTraversalEvaluationStatus status) => status switch
        {
            NavigationTraversalEvaluationStatus.BudgetExceeded =>
                NavigationRayStatus.BudgetExceeded,
            NavigationTraversalEvaluationStatus.CapacityExceeded =>
                NavigationRayStatus.CapacityExceeded,
            NavigationTraversalEvaluationStatus.CostOverflow =>
                NavigationRayStatus.CostOverflow,
            NavigationTraversalEvaluationStatus.Stale => NavigationRayStatus.Stale,
            _ => NavigationRayStatus.Pending
        };

    internal static bool IsTraceIntervalCurrent(
        bool identityMatches,
        bool configurationMatches,
        bool sequenceMatches) =>
        identityMatches
        && configurationMatches
        && sequenceMatches;

    internal static bool ShouldAdvanceFarthestExit(
        NavigationRayChainRecordState state,
        Fixed64 candidateExit,
        Fixed64 farthestExit) =>
        state == NavigationRayChainRecordState.Expanded
        && candidateExit > farthestExit;

    internal static bool IsPermittedFinalTarget(
        bool permitsDestinationSuffix,
        Fixed64 intervalEnter,
        Fixed64 intervalExit,
        NavigationRayChainConstraintKind constraintKind,
        NavigationCellAddress actualAddress,
        NavigationCellAddress targetAddress,
        int predecessorOrdinal)
    {
        System.Diagnostics.Debug.Assert(
            intervalEnter <= Fixed64.One,
            "trace intervals are normalized to the closed segment parameter range");
        if (!permitsDestinationSuffix && intervalExit < Fixed64.One)
        {
            return false;
        }
        if (constraintKind == NavigationRayChainConstraintKind.FinishAddress
            && actualAddress != targetAddress)
        {
            return false;
        }
        if (constraintKind == NavigationRayChainConstraintKind.SelectedEdge
            && (predecessorOrdinal < 0 || actualAddress != targetAddress))
        {
            return false;
        }
        return true;
    }

    internal static bool IsPageDependencyCurrent(
        bool found,
        GraphPageDependency expected,
        GraphPageDependency current) =>
        found && expected.Equals(current);

    internal static NavigationRayStatus ResolveVolumeTraversalStatus(
        NavigationTraversalEvaluationStatus segmentStatus,
        Fixed64 sourceTraversalCost,
        Fixed64 edgeCost,
        out Fixed64 traversalCost)
    {
        traversalCost = default;
        NavigationRayStatus status = MapVolumeStatus(segmentStatus);
        if (status != NavigationRayStatus.Pending
            || segmentStatus != NavigationTraversalEvaluationStatus.Passable)
        {
            return status;
        }
        return Fixed64.TryAdd(sourceTraversalCost, edgeCost, out traversalCost)
            ? NavigationRayStatus.Pending
            : NavigationRayStatus.CostOverflow;
    }

    internal static NavigationRayStatus MapTraversalAdvanceStatus(
        NavigationTraversalEdgeAdvanceStatus status) => status switch
        {
            NavigationTraversalEdgeAdvanceStatus.Blocked => NavigationRayStatus.Blocked,
            NavigationTraversalEdgeAdvanceStatus.BudgetExceeded =>
                NavigationRayStatus.BudgetExceeded,
            NavigationTraversalEdgeAdvanceStatus.CapacityExceeded =>
                NavigationRayStatus.CapacityExceeded,
            NavigationTraversalEdgeAdvanceStatus.CostOverflow =>
                NavigationRayStatus.CostOverflow,
            NavigationTraversalEdgeAdvanceStatus.Stale => NavigationRayStatus.Stale,
            _ => NavigationRayStatus.Pending
        };

    private GridNavigationBodySegmentEndpointAllowance GetEndpointAllowance(
        int ordinal,
        in NavigationRayChainRecord record,
        bool isFinalSegment)
    {
        if (record.PredecessorOrdinal < 0
            && _request.EndpointAllowance == NavigationRayEndpointAllowance.StartPrefix
            && _workspace.TraceIntervals[ordinal].TEnter > Fixed64.Zero)
        {
            return GridNavigationBodySegmentEndpointAllowance.StartFootprintEdge;
        }
        return isFinalSegment
            && _request.EndpointAllowance
                == NavigationRayEndpointAllowance.DestinationSuffix
            && _workspace.TraceIntervals[ordinal].TExit < Fixed64.One
            ? GridNavigationBodySegmentEndpointAllowance.EndFootprintEdge
            : GridNavigationBodySegmentEndpointAllowance.None;
    }

    private bool TryGetIncomingPortal(
        int ordinal,
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter,
        out GridNavigationPortal portal)
    {
        ref NavigationRayChainRecord record = ref _workspace.ChainRecords[ordinal];
        if (record.PredecessorOrdinal < 0)
        {
            portal = default;
            return true;
        }
        if (record.IncomingExplicitConnection != null)
        {
            if (!TryConsumePortal(queryMeter, ref guideMeter, useGuideMeter))
            {
                portal = default;
                return false;
            }
            var portals = record.IncomingExplicitConnection.NavigationPortals;
            portal = portals[portals.Count - 1];
            return true;
        }
        NavigationRayChainRecord predecessor =
            _workspace.ChainRecords[record.PredecessorOrdinal];
        NavigationWorldGraph graph = _request.ExpectedGraph;
        if (!TryConsumePortal(queryMeter, ref guideMeter, useGuideMeter))
        {
            portal = default;
            return false;
        }
        graph.TryGetNodeAddress(predecessor.Node, out NavigationCellAddress source);
        graph.TryGetNodeAddress(record.Node, out NavigationCellAddress target);
        graph.TryGetSeamPrism(source, out GridCellPrism sourcePrism);
        graph.TryGetSeamPrism(target, out GridCellPrism targetPrism);
        GridCellGeometry.TryCreateNavigationPortal(sourcePrism, targetPrism, out portal);
        return true;
    }

    private bool IsSemanticCostNeutral(in NavigationGraphEdge edge)
    {
        return IsSemanticCostNeutral(edge.Target)
            && (edge.Kind != NavigationGraphEdgeKind.Explicit
                || edge.ExplicitConnection.Definition.AdditionalCost == Fixed64.Zero);
    }

    private NavigationCellAddress GetAddress(NavigationNodeRef node)
    {
        _request.ExpectedGraph.TryGetNodeAddress(node, out NavigationCellAddress address);
        return address;
    }

    private bool IsSemanticCostNeutral(NavigationNodeRef target)
    {
        bool found = _request.ExpectedGraph.GetInstance(target.MapOrdinal)
            .TryGetEffectiveCell(target.CellSlot, out NavigationCell cell);
        System.Diagnostics.Debug.Assert(found,
            "semantic cost inspection receives a passable node mapped by this ray");
        _request.AreaPolicy.TryGetRule(cell.Area, out NavigationAreaRule rule);
        return cell.EnterCost == Fixed64.Zero
            && rule.AdditionalEnterCost == Fixed64.Zero;
    }

    private bool TryRecordDependencyNode(NavigationNodeRef node)
    {
        NavigationWorldGraph graph = _request.ExpectedGraph;
        graph.TryGetNodeAddress(node, out NavigationCellAddress address);
        if (!_workspace.Dependencies.TryRecordPage(
                address.MapId,
                node.CellSlot / NavigationSemanticPage.SlotCount))
        {
            return false;
        }
        graph.TryGetSurfaceComponent(
            address,
            Medium,
            out NavigationSurfaceComponentKey component,
            out _);
        return _workspace.Dependencies.TryRecordComponent(component);
    }

    // The provider certifies one local leg at a time. Both ordinary portals and authored
    // witness chains supply the actual next prism and the arrival parameter on this ray.
    private NavigationRayStatus CertifySurfaceLeg(NavigationNodeRef source, NavigationNodeRef target,
        Vector3d start, Fixed64 endParameter, NavigationWorkMeter? queryMeter, ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter, in TraversalEdgeEvidence portal, ref bool unequalPortal)
    {
        if (!_request.World.MayHaveOverlappingRegistrations)
            return NavigationRayStatus.Success;
        if (useGuideMeter)
            _bodySampleMeter.ResetForGuideSample(guideMeter.GetCurrentNodeLookupAllowance(), 0, 0, 0, 0);
        NavigationWorkMeter meter = useGuideMeter ? _bodySampleMeter : queryMeter!;
        var evaluator = new NavigationVolumeAnchorEvaluator(_request.World, _request.ExpectedGraph,
            _request.Profile, _request.AreaPolicy, _workspace);
        NavigationVolumeAnchorStatus coverage;
        bool contained = unequalPortal;
        if (portal.Portal.IsValid)
        {
            contained = evaluator.CanCertifyRectangularPortal(portal, unequalPortal, out bool unequal);
            unequalPortal = contained && unequal;
        }
        if (!contained)
        {
            coverage = evaluator.EvaluateSurfaceSegment(source, target, start, Vector3d.Lerp(_request.Start, _request.End, endParameter),
                meter, _workspace.Dependencies);
        }
        else if (portal.Portal.IsValid)
        {
            coverage = evaluator.EvaluatePortalVisibility(portal, meter);
        }
        else
        {
            // The preceding crossing certified the incoming neighbor. CanFinish checked the
            // actual suffix against its receiving prism and the previously selected opening.
            _request.ExpectedGraph.TryGetNodeAddress(target, out NavigationCellAddress address);
            coverage = evaluator.EvaluateSurfaceVisibility(address, meter);
        }
        if (useGuideMeter)
            guideMeter.TryConsumeCurrentNodeLookupProbes(checked(meter.LookupProbes + meter.CoveredVoxelIntervals));
        if (coverage != NavigationVolumeAnchorStatus.Success)
            return coverage == NavigationVolumeAnchorStatus.Unavailable ? NavigationRayStatus.Blocked
                : MapVolumeStatus((NavigationTraversalEvaluationStatus)coverage);
        return NavigationRayStatus.Success;
    }

    private NavigationRayStatus FinishSuccess(int ordinal)
    {
        NavigationRayChainRecord record = _workspace.ChainRecords[ordinal];
        NavigationRayChainRecord root = _workspace.ChainRecords[record.RootOrdinal];
        _request.ExpectedGraph.TryGetNodeAddress(
            root.Node,
            out NavigationCellAddress start);
        _request.ExpectedGraph.TryGetNodeAddress(
            record.Node,
            out NavigationCellAddress end);
        if (!AreDependenciesCurrent())
        {
            return Finish(NavigationRayStatus.Stale);
        }
        Result = new NavigationRayResult(
            NavigationRayStatus.Success,
            start,
            end,
            record.TraversalCost,
            record.IsSemanticCostNeutral);
        return Finish(NavigationRayStatus.Success, preserveResult: true);
    }

    private NavigationRayStatus FinishBlocked() =>
        AreDependenciesCurrent()
            ? Finish(NavigationRayStatus.Blocked)
            : Finish(NavigationRayStatus.Stale);

    private bool AreDependenciesCurrent()
    {
        if (_request.World.ChangeSequence != _worldChangeSequence)
            return false;
        NavigationWorldGraph expected = _request.ExpectedGraph;
        NavigationWorldGraph current = _request.Store.Current;
        if (!current.AreaCatalog.TryGet(
                _request.AreaPolicy.Key,
                out NavigationAreaPolicy currentPolicy)
            || !currentPolicy.ContentEquals(_request.AreaPolicy))
        {
            return false;
        }
        NavigationDependencyWorkspace dependencies = _workspace.Dependencies;
        for (int i = 0; i < dependencies.ComponentCount; i++)
        {
            NavigationSurfaceComponentKey key = dependencies.Components[i];
            expected.TryGetComponentDependency(key, out GraphComponentDependency prior);
            if (!current.TryGetComponentDependency(key, out GraphComponentDependency next)
                || !prior.Equals(next))
            {
                return false;
            }
        }
        for (int i = 0; i < dependencies.PageCount; i++)
        {
            GraphPageDependencyAddress address = dependencies.Pages[i];
            expected.TryGetPageDependency(address, out GraphPageDependency prior);
            bool found = current.TryGetPageDependency(
                address,
                out GraphPageDependency next);
            if (!IsPageDependencyCurrent(found, prior, next))
            {
                return false;
            }
        }
        return _request.World.ChangeSequence == _worldChangeSequence;
    }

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

    private bool TryConsumeConnectionLeg(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        bool consumed = useGuideMeter
            ? guideMeter.TryConsumeCursorLegScans(1)
            : queryMeter!.TryConsumeConnectionLegs(1);
        _meterBlocked |= !consumed;
        return consumed;
    }

    private bool TryConsumePortal(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        bool consumed = useGuideMeter
            ? guideMeter.TryConsumePortalChecks(1)
            : queryMeter == null
                || !queryMeter.IsGuideSampleBridge
                || queryMeter.TryConsumeGuidePortalChecks(1);
        _meterBlocked |= !consumed;
        return consumed;
    }

    private bool TryConsumePrism(
        NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter)
    {
        bool consumed = useGuideMeter
            ? guideMeter.TryConsumePrismChecks(1)
            : queryMeter == null
                || !queryMeter.IsGuideSampleBridge
                || queryMeter.TryConsumeGuidePrismChecks(1);
        _meterBlocked |= !consumed;
        return consumed;
    }

    private NavigationRayStatus Finish(
        NavigationRayStatus status,
        bool preserveResult = false)
    {
        Status = status;
        if (!preserveResult)
            Result = new NavigationRayResult(status, default, default, default, false);
        ReleaseExplicitConnectionReferences();
        _request = default;
        _evaluator = default;
        _begun = false;
        return status;
    }

    private void ReleaseExplicitConnectionReferences()
    {
        NavigationRayChainRecord[] records = _workspace.ChainRecords;
        for (int ordinal = 0; ordinal < _workspace.TraceIntervals.Count; ordinal++)
        {
            if (records[ordinal].IncomingExplicitConnection != null)
                records[ordinal].IncomingExplicitConnection = null!;
        }
    }
}
