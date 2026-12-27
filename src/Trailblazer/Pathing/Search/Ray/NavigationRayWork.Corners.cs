//=======================================================================
// NavigationRayWork.Corners.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Checks rectangular openings without introducing diagonal graph edges.</content>
internal sealed partial class NavigationRayWork
{
    private int ResolveSurfacePortal(int sourceOrdinal, in NavigationGraphEdge edge,
        in TraversalEdgeEvidence evidence, out Fixed64 sourceParameter, out Fixed64 targetParameter,
        out NavigationRayOpening opening)
    {
        var source = _workspace.TraceIntervals[sourceOrdinal];
        var arrival = _workspace.ChainRecords[sourceOrdinal].ArrivalParameter;
        var exit = source.TExit;
        bool eligible = CanShareOpening(edge.Kind, evidence, exit);
        opening = NavigationRayOpening.SingleFace;

        // GridForge checks the directed center and height. A rectangle can
        // share clearance with adjacent cells only after the checks below.
        if (!GridCellGeometry.TryGetNavigationPortalTraversalParameters(
                evidence.SourcePrism, evidence.TargetPrism, evidence.Portal, _request.Start, _request.End,
                eligible ? Fixed64.Zero : SurfaceTraceRadius, _request.Profile.Shape.Height,
                out sourceParameter, out targetParameter))
            return -1;

        if (!eligible || !MeetsVertex(evidence.Portal))
        {
            int target = ResolvePortalTargetOrdinal(sourceParameter, arrival, source.TEnter, exit,
                FindTarget(edge.Target, targetParameter));
            if (target >= 0 && eligible && _request.Profile.Shape.Radius > Fixed64.Zero)
                opening = GetOpening(evidence.Portal);
            return target;
        }

        opening = NavigationRayOpening.ExactCorner;
        // The trace contains the exact vertex. The portal enclosure can extend
        // past a singleton side interval on either side of its rounded parameter.
        System.Diagnostics.Debug.Assert(arrival <= exit && ContainsParameter(sourceParameter, targetParameter, exit));
        sourceParameter = targetParameter = exit;
        // An interior singleton cannot seed the chain or receive the ordinary
        // outward-rounded entry. Its incoming corner already proved the patch.
        if (source.TEnter == exit)
            System.Diagnostics.Debug.Assert(_workspace.ChainRecords[sourceOrdinal].Opening == NavigationRayOpening.ExactCorner);
        else if (!HasOpenCorner(sourceOrdinal, evidence, exit))
            return -1;
        return FindTarget(edge.Target, exit);
    }

    // Only exact collinearity can collapse two crossings. A disc can touch
    // either or both ends of a face while its center crosses strictly inside.
    private bool MeetsVertex(in GridNavigationPortal portal) =>
        Vector2d.OrientationSign(_request.Start.ToVector2d(), _request.End.ToVector2d(), portal.VerticalFaceSegmentStart) == 0
        || Vector2d.OrientationSign(_request.Start.ToVector2d(), _request.End.ToVector2d(), portal.VerticalFaceSegmentEnd) == 0;

    private NavigationRayOpening GetOpening(in GridNavigationPortal portal)
    {
        var path = new FixedSegment2d(_request.Start.ToVector2d(), _request.End.ToVector2d());
        var a = portal.VerticalFaceSegmentStart;
        var b = portal.VerticalFaceSegmentEnd;
        var radius = _request.Profile.Shape.Radius;
        bool clearStart = path.IsDistanceAtLeast(new FixedSegment2d(a, a), radius);
        bool clearEnd = path.IsDistanceAtLeast(new FixedSegment2d(b, b), radius);
        return clearStart
            ? clearEnd ? NavigationRayOpening.SingleFace : NavigationRayOpening.NearEnd
            : clearEnd ? NavigationRayOpening.NearStart : NavigationRayOpening.NearBoth;
    }

    private NavigationVolumeAnchorStatus CheckOpening(Vector3d from, Vector3d to, NavigationRayOpening opening,
        in GridNavigationPortal portal, NavigationNodeRef source, NavigationNodeRef target,
        in NavigationVolumeAnchorEvaluator evaluator, NavigationWorkMeter meter)
    {
        // A rounded leg can miss penetration by one raw unit. A vertex strictly
        // inside the original sweep requires all four incident cells. When both
        // ends are touched, the radius is bounded by the cell inradius, so the
        // strip between them adds only the two cells sharing this face.
        var a = opening == NavigationRayOpening.NearEnd ? portal.VerticalFaceSegmentEnd : portal.VerticalFaceSegmentStart;
        var b = opening == NavigationRayOpening.NearStart ? portal.VerticalFaceSegmentStart : portal.VerticalFaceSegmentEnd;
        var start = new Vector3d(a.X, _request.Start.Y, a.Y);
        var end = new Vector3d(b.X, _request.Start.Y, b.Y);
        return evaluator.EvaluateOpening(source, target, from, to, start, end, meter, _workspace.Dependencies);
    }

    private bool CanShareOpening(NavigationGraphEdgeKind kind, in TraversalEdgeEvidence evidence, Fixed64 exit) =>
        exit != Fixed64.One && exit != Fixed64.Zero
        && kind == NavigationGraphEdgeKind.Native
        && evidence.SourcePrism.TopologyKind == GridTopologyKind.RectangularPrism
        // On narrow columns a wider body can reach a third column when
        // centered on the vertex. Keep its ordinary swept motion proof.
        && _request.Profile.Shape.Radius <= evidence.SourcePrism.PlanarInradius
        && _request.Start.Y == _request.End.Y
        && _request.Start.X != _request.End.X && _request.Start.Z != _request.End.Z
        && _request.EndpointAllowance is not (NavigationRayEndpointAllowance.StartPrefix or NavigationRayEndpointAllowance.DestinationSuffix)
        && _request.ChainConstraint.Kind != NavigationRayChainConstraintKind.SelectedEdge;

    private bool HasOpenCorner(int sourceOrdinal, in TraversalEdgeEvidence evidence, Fixed64 parameter)
    {
        // GridForge orders intervals by entry. The opposite side and the
        // diagonal start at this exit. MapOne already checked each registration,
        // obstacle, policy and dependency. Even point bodies need all four.
        var vertex = CornerVertex(evidence.Portal);
        var a = evidence.SourceAddress.Index;
        var b = evidence.TargetAddress.Index;
        int dx = a.x == b.x ? vertex.X.CompareTo(evidence.SourcePrism.Center.X) : 0;
        int dz = a.z == b.z ? vertex.Y.CompareTo(evidence.SourcePrism.Center.Z) : 0;
        var side = _workspace.TraceIntervals[sourceOrdinal].Cell;
        var diagonal = side;
        side.VoxelIndex = new VoxelIndex(a.x + dx, a.y, a.z + dz);
        diagonal.VoxelIndex = new VoxelIndex(b.x + dx, b.y, b.z + dz);
        bool hasSide = false, hasDiagonal = false;
        for (int i = sourceOrdinal + 1; i < _workspace.TraceIntervals.Count; i++)
        {
            var interval = _workspace.TraceIntervals[i];
            if (interval.TEnter > parameter)
                break;
            if (_workspace.ChainRecords[i].State == NavigationRayChainRecordState.Unavailable)
                continue;
            hasSide |= interval.Cell == side;
            hasDiagonal |= interval.Cell == diagonal;
        }
        return hasSide && hasDiagonal;
    }

    private Vector2d CornerVertex(in GridNavigationPortal portal) =>
        Vector2d.OrientationSign(_request.Start.ToVector2d(), _request.End.ToVector2d(), portal.VerticalFaceSegmentStart) == 0
            ? portal.VerticalFaceSegmentStart : portal.VerticalFaceSegmentEnd;

    private Vector3d SurfacePoint(Fixed64 parameter, in GridNavigationPortal portal, NavigationRayOpening opening)
    {
        // Interpolating the rounded parameter can leave a zero-length side cell.
        if (opening != NavigationRayOpening.ExactCorner)
            return Vector3d.Lerp(_request.Start, _request.End, parameter);
        var vertex = CornerVertex(portal);
        return new Vector3d(vertex.X, _request.Start.Y, vertex.Y);
    }
}
