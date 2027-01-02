//=======================================================================
// NavigationRayWork.Volume.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;
using GridForge.Grids;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <content>Expands gas and liquid rays and checks passage between volume cells.</content>
internal sealed partial class NavigationRayWork
{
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
        int lookupSteps = int.MaxValue;
        bool motion = _request.EndpointAllowance == NavigationRayEndpointAllowance.Motion;
        NavigationTraversalEdgeAdvanceStatus advance;
        while ((advance = edges.AdvanceOne(
                meter,
                _workspace.Dependencies,
                ref edgeSteps,
                ref connectionSteps, ref lookupSteps, motion)) == NavigationTraversalEdgeAdvanceStatus.Edge)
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
}
