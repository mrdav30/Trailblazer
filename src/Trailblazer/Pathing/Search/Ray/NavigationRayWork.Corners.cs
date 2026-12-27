//=======================================================================
// NavigationRayWork.Corners.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Resolves a shared rectangular vertex without introducing diagonal graph edges.</content>
internal sealed partial class NavigationRayWork
{
    private int ResolveSurfacePortal(int sourceOrdinal, in NavigationGraphEdge edge,
        in TraversalEdgeEvidence evidence, out Fixed64 sourceParameter, out Fixed64 targetParameter, out bool corner)
    {
        var source = _workspace.TraceIntervals[sourceOrdinal];
        var arrival = _workspace.ChainRecords[sourceOrdinal].ArrivalParameter;
        var exit = source.TExit;
        corner = CanMeetAtCorner(edge.Kind, evidence, exit);

        // A single face treats the adjoining face as a wall. At a shared vertex
        // prove the directed center crossing and height here, then sweep the
        // full profile over the open cells on both legs.
        if (!GridCellGeometry.TryGetNavigationPortalTraversalParameters(
                evidence.SourcePrism, evidence.TargetPrism, evidence.Portal, _request.Start, _request.End,
                corner ? Fixed64.Zero : SurfaceTraceRadius, _request.Profile.Shape.Height,
                out sourceParameter, out targetParameter))
            return -1;

        if (!corner)
            return ResolvePortalTargetOrdinal(sourceParameter, arrival, source.TEnter, exit,
                FindTarget(edge.Target, targetParameter));

        // The trace contains the exact vertex. The portal enclosure can extend
        // past a singleton side interval on either side of its rounded parameter.
        System.Diagnostics.Debug.Assert(arrival <= exit && ContainsParameter(sourceParameter, targetParameter, exit));
        sourceParameter = targetParameter = exit;
        // An interior singleton cannot seed the chain or receive the ordinary
        // outward-rounded entry. Its incoming corner already proved the patch.
        if (source.TEnter == exit)
            System.Diagnostics.Debug.Assert(_workspace.ChainRecords[sourceOrdinal].EnteredAtCorner);
        else if (!HasOpenCorner(sourceOrdinal, evidence, exit))
            return -1;
        return FindTarget(edge.Target, exit);
    }

    private bool CanMeetAtCorner(NavigationGraphEdgeKind kind, in TraversalEdgeEvidence evidence, Fixed64 exit)
    {
        if (exit == Fixed64.One || exit == Fixed64.Zero
            || kind != NavigationGraphEdgeKind.Native
            || evidence.SourcePrism.TopologyKind != GridTopologyKind.RectangularPrism
            || _request.Start.Y != _request.End.Y
            || _request.Start.X == _request.End.X || _request.Start.Z == _request.End.Z
            || _request.EndpointAllowance is NavigationRayEndpointAllowance.StartPrefix or NavigationRayEndpointAllowance.DestinationSuffix
            || _request.ChainConstraint.Kind == NavigationRayChainConstraintKind.SelectedEdge)
            return false;

        // An almost coincident pair of crossings can round to the same trace
        // parameter. Only a vertex on the exact line qualifies.
        return Vector2d.OrientationSign(_request.Start.ToVector2d(), _request.End.ToVector2d(),
            CornerVertex(evidence.Portal)) == 0;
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

    private Vector3d SurfacePoint(Fixed64 parameter, in GridNavigationPortal portal, bool corner)
    {
        // Interpolating the rounded parameter can leave a zero-length side cell.
        if (!corner)
            return Vector3d.Lerp(_request.Start, _request.End, parameter);
        var vertex = CornerVertex(portal);
        return new Vector3d(vertex.X, _request.Start.Y, vertex.Y);
    }
}
