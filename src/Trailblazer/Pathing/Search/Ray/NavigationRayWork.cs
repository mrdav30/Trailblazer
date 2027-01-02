//=======================================================================
// NavigationRayWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;
using GridForge.Grids;
using GridForge.Grids.Topology;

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

    // A short step can start and end astride open faces. Follow its center through
    // the directed surface chain and certify the entire footprint on every leg.
    // TraversalEvaluator always sees the real profile, including authored clearances.
    private Fixed64 SurfaceTraceRadius => _request.EndpointAllowance == NavigationRayEndpointAllowance.Motion
        ? Fixed64.Zero : _request.Profile.Shape.Radius;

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

    internal bool CoversInterior(NavigationWorkMeter meter, string? preferredMapId, NavigationRayMappingMemo memo,
        ulong worldSequence)
    {
        var evaluator = new NavigationVolumeAnchorEvaluator(_request.World, _request.ExpectedGraph, _request.Profile,
            _request.AreaPolicy, _workspace);
        var graph = _request.ExpectedGraph;
        bool reuse = graph.MapCount == 1 && ReferenceEquals(graph, _request.Store.Current) && memo.TryPrepare(_request);
        if (evaluator.CoversInterior(_request.Start, _request.End, meter, preferredMapId, reuse ? memo : null, worldSequence))
            return true;

        // This attempt precedes all ray work. Keep its charges, but leave the
        // exact trace its full page capacity if a box corner failed the proof.
        _workspace.Dependencies.Reset();
        return false;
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
        // Collect a conservative membership filter during the existing seed pass.
        // A missing bit rules out the node. A collision still goes through FindTarget.
        ulong traceNodeMask = 0;
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            GridTraceInterval interval = _workspace.TraceIntervals[ordinal];
            ref NavigationRayChainRecord record = ref records[ordinal];
            traceNodeMask |= TraceNodeBit(record.Node);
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
                    traceNodeMask,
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

    private static ulong TraceNodeBit(NavigationNodeRef node) => 1UL << (node.GetHashCode() & 63);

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
    {
        var start = _request.Start;
        var end = _request.End;
        if (end.X != start.X)
            return end.X > start.X ? first.X.CompareTo(second.X) : second.X.CompareTo(first.X);
        if (end.Z != start.Z)
            return end.Z > start.Z ? first.Z.CompareTo(second.Z) : second.Z.CompareTo(first.Z);
        return end.Y > start.Y ? first.Y.CompareTo(second.Y) : second.Y.CompareTo(first.Y);
    }

    internal static int FindMapped(
        NavigationRayWorkspace workspace,
        NavigationNodeRef target,
        Fixed64 parameter,
        int first = 0)
    {
        for (int ordinal = first; ordinal < workspace.TraceIntervals.Count; ordinal++)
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
        bool unequalPortal = false, NavigationRayOpening opening = default)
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
        target.Opening = opening;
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
            // The first actual segment includes its starting footprint, even
            // when the whole step stays in this cell. Avoid tracing it twice.
            if (_request.EndpointAllowance == NavigationRayEndpointAllowance.Motion)
                return true;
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
        // The first segment (even a stationary one) must prove the whole footprint.
        // Only the center needs to select the starting prism for direct travel.
        var radius = _request.EndpointAllowance == NavigationRayEndpointAllowance.DirectStart
            ? Fixed64.Zero : SurfaceTraceRadius;
        return TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter)
            && GridCellGeometry.IsNavigationBodyAnchorValid(prism, _request.Start, radius, _request.Profile.Shape.Height, default);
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
        if (!useGuideMeter
            && Medium is TraversalMedium.Gas or TraversalMedium.Liquid)
        {
            var arrival = Vector3d.Lerp(_request.Start, _request.End, record.ArrivalParameter);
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
        if (!TryGetIncomingPortal(ordinal, queryMeter, ref guideMeter, useGuideMeter, out var incomingPortal))
            return false;
        var start = SurfacePoint(record.ArrivalParameter, incomingPortal, record.Opening);
        bool valid = CheckSurfacePrism(prism, start, _request.End, incomingPortal, default,
            allowance, queryMeter, ref guideMeter, useGuideMeter, out bool sweep, record.Opening);
        // The directed edge allowance already certifies the clipped in-prism portion and
        // explicitly permits the exterior footprint. The preceding portal was checked on entry.
        if (valid && allowance == GridNavigationBodySegmentEndpointAllowance.None)
        {
            bool unequalPortal = record.EnteredThroughUnequalPortal;
            var body = CertifySurfaceLeg(record.Node, record.Node, start, Fixed64.One, queryMeter, ref guideMeter, useGuideMeter,
                default, ref unequalPortal, sweep);
            if (body == NavigationRayStatus.Blocked)
                return false;
            terminalStatus = body;
            return body == NavigationRayStatus.Success;
        }
        return valid;
    }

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
}
