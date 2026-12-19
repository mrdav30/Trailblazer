//=======================================================================
// NavigationRayWork.ExplicitEdges.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;
using GridForge.Grids;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <content>Validates explicit connection legs and portal progress and records their dependencies.</content>
internal sealed partial class NavigationRayWork
{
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

    internal static bool IsExplicitPortalProgressValid(
        bool hasPortalParameters,
        Fixed64 sourceParameter,
        Fixed64 currentParameter,
        Fixed64 intervalEnter,
        Fixed64 intervalExit) =>
        hasPortalParameters
        && sourceParameter >= currentParameter
        && ContainsParameter(intervalEnter, intervalExit, sourceParameter);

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
