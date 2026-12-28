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
    // Native rectangular neighbors differ along one axis. A straight ray
    // cannot cross against that axis or along the face. Leave other geometry
    // and the exact intersection of every surviving face to GridForge.
    private bool FacesAwayFromRay(NavigationGraphEdgeKind kind, in TraversalEdgeEvidence evidence)
    {
        if (kind != NavigationGraphEdgeKind.Native
            || evidence.SourcePrism.TopologyKind != GridTopologyKind.RectangularPrism)
            return false;

        var source = evidence.SourceAddress.Index;
        var target = evidence.TargetAddress.Index;
        return source.x != target.x
            ? Opposes(target.x > source.x, _request.Start.X, _request.End.X)
            : Opposes(target.z > source.z, _request.Start.Z, _request.End.Z);

        static bool Opposes(bool positive, Fixed64 start, Fixed64 end) => positive ? end <= start : end >= start;
    }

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

        // GridForge tests exact slab order before rounding the trace.
        // The two prisms of a native level face share the same exit time.
        int target = eligible
            ? FindMapped(_workspace, edge.Target, exit, FirstAtEntry(sourceOrdinal, source.TEnter))
            : FindTarget(edge.Target, targetParameter);
        if (target < 0)
            return -1;

        if (eligible)
        {
            System.Diagnostics.Debug.Assert(arrival <= exit && ContainsParameter(sourceParameter, targetParameter, exit));
            if (MeetsVertex(evidence.Portal))
            {
                // Only an exact vertex needs the opposite side. Its incoming
                // crossing already proved the patch for a singleton side.
                opening = NavigationRayOpening.ExactCorner;
                if (source.TEnter != exit)
                {
                    if (!HasOpenCorner(sourceOrdinal, evidence, exit))
                        return -1;
                    opening = NavigationRayOpening.ProvedCorner;
                }
                sourceParameter = targetParameter = exit;
            }
            else
            {
                if (_request.Profile.Shape.Radius > Fixed64.Zero)
                    opening = GetOpening(evidence.Portal);
                // An outward bound can span the entire neighboring interval.
                // Keep both directed crossings even if they round to one time.
                if (sourceParameter <= source.TEnter || targetParameter >= _workspace.TraceIntervals[target].TExit)
                {
                    opening |= NavigationRayOpening.ShortLeg;
                    sourceParameter = targetParameter = exit;
                }
            }
        }

        return ResolvePortalTargetOrdinal(sourceParameter, arrival, source.TEnter, exit, target);
    }

    // A forward crossing on the same lattice cannot enter before the source.
    // Longer intervals sort first on ties, including the diagonal at a vertex.
    private int FirstAtEntry(int ordinal, Fixed64 entry)
    {
        while (ordinal > 0 && _workspace.TraceIntervals[ordinal - 1].TEnter == entry)
            ordinal--;
        return ordinal;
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

    private bool CanReuseCorner(NavigationRayOpening incoming, NavigationRayOpening outgoing,
        Vector3d start, Vector3d end, NavigationWorkMeter meter)
    {
        // For a stationary sweep at the same vertex the only shoulders are
        // the other three cells proved by HasOpenCorner and recorded by MapOne.
        // Fall through for visibility probes or partial lookup charges.
        return incoming == NavigationRayOpening.ProvedCorner
            && (outgoing & NavigationRayOpening.ExactCorner) != 0
            && start == end && !_request.World.MayHaveOverlappingRegistrations
            && meter.TryConsumeLookupProbes(3);
    }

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
        if ((opening & NavigationRayOpening.ShortLeg) != 0)
            return RectangularContact(_request.Start.ToVector2d(), _request.End.ToVector2d(),
                new FixedSegment2d(portal.VerticalFaceSegmentStart, portal.VerticalFaceSegmentEnd)).ToVector3d(_request.Start.Y);

        if ((opening & NavigationRayOpening.ExactCorner) == 0)
            return Vector3d.Lerp(_request.Start, _request.End, parameter);
        var vertex = CornerVertex(portal);
        return new Vector3d(vertex.X, _request.Start.Y, vertex.Y);
    }

    // The directed test already proved a unique crossing on this finite face.
    // Rounding a fraction before scaling by a long ray or wide cell can move
    // the contact onto the wrong vertex. Round the world displacement once,
    // from the same endpoint in both directions for half-unit ties.
    internal static Vector2d RectangularContact(Vector2d start, Vector2d end, FixedSegment2d face)
    {
        if (start.X > end.X)
            (start, end) = (end, start);
        if (!Vector2d.TrySubtract(end, start, out var delta))
        {
            // A full-range span can exceed Fixed64 even when the contact fits.
            return face.GetClosestPoints(new FixedSegment2d(start, end)).ThisPoint;
        }

        bool fixedX = face.Start.X == face.End.X;
        bool fits = fixedX
            ? Fixed64.TryMultiplyDivide(face.Start.X - start.X, delta.Y, delta.X, out var offset)
            : Fixed64.TryMultiplyDivide(face.Start.Y - start.Y, delta.X, delta.Y, out offset);
        System.Diagnostics.Debug.Assert(fits);
        return fixedX
            ? new Vector2d(face.Start.X, start.Y + offset)
            : new Vector2d(start.X + offset, face.Start.Y);
    }
}
