//=======================================================================
// NavigationRayWork.Surface.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;
using GridForge.Grids;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <content>Expands a ray across surface portals and certifies each leg against the body footprint.</content>
internal sealed partial class NavigationRayWork
{
    private NavigationRayStatus Expand(
        int sourceOrdinal,
        ulong traceNodeMask,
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
            var opening = NavigationRayOpening.SingleFace;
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
                // Preserve overflow and budget outcomes even for an off-ray neighbor.
                if (!TryConsumePortal(queryMeter, ref guideMeter, useGuideMeter))
                    return NavigationRayStatus.BudgetExceeded;
                if ((traceNodeMask & TraceNodeBit(edge.Target)) == 0 || FacesAwayFromRay(edge.Kind, evidence))
                    continue;
                targetOrdinal = ResolveSurfacePortal(sourceOrdinal, edge, evidence,
                    out Fixed64 sourceParameter, out targetParameter, out opening);
                if (targetOrdinal < 0)
                    continue;
                Vector3d sourcePoint = SurfacePoint(sourceRecord.ArrivalParameter, incomingPortal, sourceRecord.Opening);
                Vector3d portalPoint = SurfacePoint(sourceParameter, evidence.Portal, opening);
                System.Diagnostics.Debug.Assert(
                    sourceRecord.IncomingExplicitConnection == null
                    || evidence.SourcePrism.Contains(sourceRecord.IncomingExplicitConnection.Definition.ExitAnchor),
                    "the preceding authored exit belongs to this prism on the original ray");
                var allowance = GetEndpointAllowance(sourceOrdinal, sourceRecord, isFinalSegment: false);
                var legOpening = opening == NavigationRayOpening.SingleFace ? sourceRecord.Opening : opening;
                if (!CheckSurfacePrism(evidence.SourcePrism, sourcePoint, portalPoint, incomingPortal, evidence.Portal,
                        allowance, queryMeter, ref guideMeter, useGuideMeter, out bool sweep, legOpening))
                {
                    if (_meterBlocked)
                        return NavigationRayStatus.BudgetExceeded;
                    continue;
                }
                // Two bare ShortLeg flags mean the original segment clears all
                // vertices on both faces. The closest approach to either unused
                // wall is at a crossing. MapOne proved all three cells visible.
                // Sweeping between rounded contacts here can invent a collision.
                if (opening != NavigationRayOpening.ShortLeg || sourceRecord.Opening != NavigationRayOpening.ShortLeg)
                    legStatus = CertifySurfaceLeg(sourceRecord.Node, edge.Target, allowance == GridNavigationBodySegmentEndpointAllowance.None
                        ? sourcePoint : portalPoint, targetParameter, queryMeter, ref guideMeter, useGuideMeter, evidence,
                        ref unequalPortal, sweep, opening, sourceRecord.Opening);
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
                sourceRecord.IsSemanticCostNeutral && IsSemanticCostNeutral(edge), unequalPortal, opening);
        }
        return advance == NavigationSurfaceEdgeAdvanceStatus.Blocked
            ? NavigationRayStatus.BudgetExceeded
            : NavigationRayStatus.Pending;
    }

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

    private bool CheckSurfacePrism(in GridCellPrism prism, Vector3d start, Vector3d end,
        in GridNavigationPortal incoming, in GridNavigationPortal outgoing,
        GridNavigationBodySegmentEndpointAllowance allowance, NavigationWorkMeter? queryMeter,
        ref GuideSampleWorkMeter guideMeter, bool useGuideMeter, out bool sweep, NavigationRayOpening opening = default)
    {
        sweep = false;
        if (!TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter))
            return false;
        var shape = _request.Profile.Shape;
        if (opening != NavigationRayOpening.SingleFace)
        {
            // The directed faces certify the center. Prove the full body over the
            // joint opening. A distinct crossing can still finish astride
            // its incoming face. A singleton corner cannot grant that allowance.
            sweep = shape.Radius > Fixed64.Zero;
            if (!outgoing.IsValid && _request.EndpointAllowance != NavigationRayEndpointAllowance.Motion
                && (!GridCellGeometry.IsNavigationBodyAnchorValid(prism, end, shape.Radius, shape.Height,
                        (opening & NavigationRayOpening.ExactCorner) != 0 ? default : incoming)
                    || !TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter)))
                return false;
            return GridCellGeometry.IsNavigationBodySegmentValid(prism, start, end, Fixed64.Zero, shape.Height,
                incoming, outgoing, allowance);
        }
        if (GridCellGeometry.IsNavigationBodySegmentValid(prism, start, end, shape.Radius, shape.Height,
                incoming, outgoing, allowance))
            return true;

        // Motion can straddle open faces throughout a step. Direct travel needs the
        // same proof only for an overhanging origin, never to widen a destination.
        sweep = shape.Radius > Fixed64.Zero
            && (_request.EndpointAllowance == NavigationRayEndpointAllowance.Motion
                || (_request.EndpointAllowance == NavigationRayEndpointAllowance.DirectStart
                    && !incoming.IsValid && (outgoing.IsValid || KeepsStartFaces(prism, start, end, shape.Radius))));
        return sweep && TryConsumePrism(queryMeter, ref guideMeter, useGuideMeter)
            && GridCellGeometry.IsNavigationBodySegmentValid(prism, start, end, Fixed64.Zero, shape.Height,
                incoming, outgoing, allowance);
    }

    private static bool KeepsStartFaces(in GridCellPrism prism, Vector3d start, Vector3d end, Fixed64 radius)
    {
        // On a single-prism ray there is no selected portal. An existing overlap
        // can persist, but a new one would disappear on recheck from the interior.
        var from = new FixedSegment2d(start.ToVector2d(), start.ToVector2d());
        var to = new FixedSegment2d(end.ToVector2d(), end.ToVector2d());
        for (int i = 0; i < prism.FootprintVertexCount; i++)
        {
            var edge = new FixedSegment2d(prism.GetFootprintVertex(i),
                prism.GetFootprintVertex((i + 1) % prism.FootprintVertexCount));
            if (!to.IsDistanceAtLeast(edge, radius) && from.IsDistanceAtLeast(edge, radius))
                return false;
        }
        return true;
    }

    // The provider certifies one local leg at a time. Both ordinary portals and authored
    // witness chains supply the actual next prism and the arrival parameter on this ray.
    private NavigationRayStatus CertifySurfaceLeg(NavigationNodeRef source, NavigationNodeRef target,
        Vector3d start, Fixed64 endParameter, NavigationWorkMeter? queryMeter, ref GuideSampleWorkMeter guideMeter,
        bool useGuideMeter, in TraversalEdgeEvidence portal, ref bool unequalPortal, bool sweep,
        NavigationRayOpening opening = default, NavigationRayOpening incoming = default)
    {
        if (!sweep && !_request.World.MayHaveOverlappingRegistrations)
            return NavigationRayStatus.Success;
        if (useGuideMeter)
            _bodySampleMeter.ResetForGuideSample(guideMeter.GetCurrentNodeLookupAllowance(), 0,
                guideMeter.GetPortalCheckAllowance(), guideMeter.GetPrismCheckAllowance(), 0);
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
        if (sweep || !contained)
        {
            // MapOne already verified the centerline. Even a leg that fits its
            // portals needs visible shoulders when registrations overlap.
            var end = SurfacePoint(endParameter, portal.Portal, opening);
            opening &= ~NavigationRayOpening.ShortLeg;
            if (opening is NavigationRayOpening.NearStart or NavigationRayOpening.NearEnd or NavigationRayOpening.NearBoth)
                coverage = CheckOpening(start, end, opening, portal.Portal, source, target, evaluator, meter);
            else if (CanReuseCorner(incoming, opening, start, end, meter))
                coverage = NavigationVolumeAnchorStatus.Success;
            else if (_request.EndpointAllowance == NavigationRayEndpointAllowance.Motion
                && _request.World.MayHaveOverlappingRegistrations
                && evaluator.CheckMappedLeg(source, target, start, end, meter, _workspace.Dependencies)
                    == NavigationVolumeAnchorStatus.Success)
                coverage = NavigationVolumeAnchorStatus.Success;
            else
                coverage = sweep
                    ? evaluator.EvaluateMotion(source, target, start, end, meter, _workspace.Dependencies)
                    : evaluator.EvaluateSurfaceSegment(source, target, start, end, meter, _workspace.Dependencies);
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
        {
            guideMeter.TryConsumeCurrentNodeLookupProbes(checked(meter.LookupProbes + meter.CoveredVoxelIntervals));
            guideMeter.TryConsumePortalChecks(meter.GuidePortalChecks);
            guideMeter.TryConsumePrismChecks(meter.GuidePrismChecks);
        }
        if (coverage != NavigationVolumeAnchorStatus.Success)
            return coverage == NavigationVolumeAnchorStatus.Unavailable ? NavigationRayStatus.Blocked
                : MapVolumeStatus((NavigationTraversalEvaluationStatus)coverage);
        return NavigationRayStatus.Success;
    }
}
