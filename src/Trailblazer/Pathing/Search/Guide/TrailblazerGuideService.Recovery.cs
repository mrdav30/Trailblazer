//=======================================================================
// TrailblazerGuideService.Recovery.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;

namespace Trailblazer.Pathing;

/// <content>Checks temporary A* approaches without changing a route or its cursor.</content>
public sealed partial class TrailblazerGuideService
{
    internal static Vector3d ProjectOnLeg(Vector3d foot, Vector3d source, Vector3d destination)
    {
        // Axial clamping preserves the along-leg coordinate even at sub-epsilon
        // clearances. A rounded normalized parameter can put it inside a post.
        var start = source.ToVector2d();
        var end = destination.ToVector2d();
        var current = foot.ToVector2d();
        var closest = start.X == end.X || start.Y == end.Y
            ? FixedBoundArea.FromMinMax(start, end).ClampPoint(current)
            : Vector2d.ClosestPointOnLineSegment(current, start, end);
        return closest.ToVector3d(foot.Y);
    }

    // A nearby sideways correction to the final straight leg keeps the
    // same proved continuation. Check each actual stride as usual. Changing
    // the cursor or failing this correction requires the full search.
    internal static bool TryLocalReturn(Vector3d foot, in NavigationAStarGuidePoint from,
        in NavigationAStarGuidePoint to, Fixed64 radius, out Vector3d target)
    {
        target = default;
        if (!CanJoin(from, to, foot) || (from.Position.X != to.Position.X && from.Position.Z != to.Position.Z))
            return false;
        target = ProjectOnLeg(foot, from.Position, to.Position);
        if (target == to.Position || target == from.Position)
            return false;
        // An interior axial projection moves along one axis. Overlap the
        // radius intervals so neither the distance nor the diameter can overflow.
        return foot.X == target.X
            ? Overlaps(foot.Z, target.Z, radius)
            : Overlaps(foot.X, target.X, radius);
    }

    private static bool Overlaps(Fixed64 a, Fixed64 b, Fixed64 radius) =>
        FixedMath.Max(a, b) - radius <= FixedMath.Min(a, b) + radius;

    // A short step can leave the foot just behind a leg's start. Stay near
    // that corner and keep the perpendicular approach for a body flush with the wall.
    internal static bool TryAlignBeforeLeg(Vector3d foot, in NavigationAStarGuidePoint from,
        in NavigationAStarGuidePoint to, Fixed64 radius, out Vector3d target)
    {
        target = default;
        var start = from.Position;
        var end = to.Position;
        if (!CanJoin(from, to, foot) || start == end
            || !Overlaps(start.X, foot.X, radius) || !Overlaps(start.Z, foot.Z, radius))
            return false;
        if (start.X == end.X)
            target = new Vector3d(start.X, foot.Y, foot.Z);
        else if (start.Z == end.Z)
            target = new Vector3d(foot.X, foot.Y, start.Z);
        else
            return false;
        return target != foot && ProjectOnLeg(foot, start, end) == start;
    }

    internal static bool TryApproachCorner(Vector3d foot, Vector3d start, out Vector3d approach)
    {
        // Turn toward the start without committing to its cell seam. A quarter
        // keeps most of the distance for the onward turn. Ties can round
        // onto either endpoint, so require an interior point on both axes.
        approach = Vector3d.Midpoint(foot, Vector3d.Midpoint(foot, start));
        return approach.X != foot.X && approach.Z != foot.Z
            && approach.X != start.X && approach.Z != start.Z;
    }

    private static bool CanJoin(in NavigationAStarGuidePoint from, in NavigationAStarGuidePoint to, Vector3d foot) =>
        !from.HasTransition && from.Medium == TraversalMedium.Solid && to.Medium == TraversalMedium.Solid
        && from.Address.MapId == to.Address.MapId && from.Position.Y == foot.Y && to.Position.Y == foot.Y;

    // The cursor stays with the caller. Preview at most two contiguous ordinary
    // legs using one pinned graph and one query allowance for all candidates.
    internal NavigationGuideStatus FindAStarReturn(in PathQuery query, NavigationGuideLease guide,
        Vector3d foot, out Vector3d target, out bool pastBend)
    {
        target = default;
        pastBend = false;
        var status = guide.GetCurrentStage(out var source, out var bend);
        if (status != NavigationGuideStatus.Success)
            return status;
        guide.TryGetNextOrdinaryPoint(out var next);
        return FindSurfaceReturn(query, source, bend, next, foot, out target, out pastBend);
    }

    internal NavigationGuideStatus FindSurfaceReturn(in PathQuery query, in NavigationAStarGuidePoint source,
        in NavigationAStarGuidePoint bend, in NavigationAStarGuidePoint next, Vector3d foot,
        out Vector3d target, out bool pastBend)
    {
        target = default;
        pastBend = false;
        var pathing = _context.Pathing;
        var store = pathing.NavigationGraphStore;
        var workspace = pathing.ImmediateRayWorkspace;
        lock (workspace.SyncRoot)
        {
            using var snapshot = store.TryAcquire();
            if (snapshot == null)
                return NavigationGuideStatus.CapacityExceeded;
            var graph = snapshot.Graph;
            if (!graph.AreaCatalog.TryGet(query.AreaPolicy, out var policy))
                return NavigationGuideStatus.Stale;
            workspace.WorkMeter.Reset(query.Budget);
            var search = new ReturnSearch(workspace, new NavigationRayRequest(_context.World, store, graph,
                query.Agent, policy, bend.Medium, foot, bend.Position, NavigationRayEndpointAllowance.Motion));
            // Steering checks its captured graph and world sequence after the
            // entire attempt, including the interval between the two proofs.
            return search.Find(source, bend, next, out target, out pastBend);
        }
    }

    // Equal coordinates can be different surfaces on either side of a seam.
    internal static NavigationRayStatus ResolveJoin(in NavigationRayResult approach, in NavigationRayResult onward,
        NavigationCellAddress endpoint) =>
        approach.EndAddress == onward.StartAddress && approach.StartAddress.MapId == endpoint.MapId
        && approach.EndAddress.MapId == endpoint.MapId ? NavigationRayStatus.Success : NavigationRayStatus.Blocked;

    private readonly struct ReturnSearch
    {
        private readonly NavigationImmediateRayWorkspace _workspace;
        private readonly NavigationRayRequest _leg;

        internal ReturnSearch(NavigationImmediateRayWorkspace workspace, NavigationRayRequest leg)
        {
            _workspace = workspace;
            _leg = leg;
        }

        internal NavigationGuideStatus Find(in NavigationAStarGuidePoint source, in NavigationAStarGuidePoint bend,
            in NavigationAStarGuidePoint next, out Vector3d target, out bool pastBend)
        {
            // A projection behind the old bend can send a pushed walker back
            // through the obstruction. Prefer the successor only beyond the bend.
            pastBend = CanJoin(bend, next, _leg.Start) && Vector3d.CompareProjection(_leg.Start, bend.Position,
                next.Position - bend.Position) > 0;
            var status = pastBend ? Segment(bend, next, out target) : Segment(source, bend, out target);
            if (status == NavigationRayStatus.Blocked && pastBend)
            {
                // Try the successor's exact endpoint before turning back.
                target = next.Position;
                status = Trace(_leg.Start, target, NavigationRayChainConstraint.FinishAt(next.Address), out _);
                if (status == NavigationRayStatus.Blocked)
                {
                    pastBend = false;
                    status = Segment(source, bend, out target);
                }
            }
            if (status == NavigationRayStatus.Blocked)
            {
                // The old waypoint can be the only legal way around a post.
                target = bend.Position;
                status = Trace(_leg.Start, target, NavigationRayChainConstraint.FinishAt(bend.Address), out _);
            }
            if (status == NavigationRayStatus.Blocked
                && TryAlignBeforeLeg(_leg.Start, source, bend, _leg.Profile.Shape.Radius, out var alignment))
            {
                if (TryApproachCorner(_leg.Start, source.Position, out target))
                    status = CheckJoin(target, bend);
                if (status == NavigationRayStatus.Blocked)
                {
                    target = alignment;
                    status = CheckJoin(target, bend);
                }
            }
            if (status == NavigationRayStatus.Blocked)
            {
                // Don't abandon a good route because physics put the body off the
                // floor. A new request from the same invalid origin cannot help.
                status = Trace(_leg.Start, _leg.Start, default, out _);
                if (status == NavigationRayStatus.Blocked)
                    return NavigationGuideStatus.InvalidStart;
                if (status == NavigationRayStatus.Success)
                    return NavigationGuideStatus.LocalRecoveryRequired;
            }
            return status == NavigationRayStatus.Success ? NavigationGuideStatus.Success
                : NavigationGuideStatusMapper.ToPublic(status);
        }

        private NavigationRayStatus Segment(in NavigationAStarGuidePoint from, in NavigationAStarGuidePoint to,
            out Vector3d target)
        {
            target = default;
            if (!CanJoin(from, to, _leg.Start))
                return NavigationRayStatus.Blocked;
            var end = to.Position;
            target = ProjectOnLeg(_leg.Start, from.Position, end);
            if (target == from.Position || target == end)
                return NavigationRayStatus.Blocked;
            var status = CheckJoin(target, to);
            if (status != NavigationRayStatus.Blocked)
                return status;

            // Try one body radius farther along the leg before returning to
            // a waypoint. Never search backward for a closer projection.
            var delta = end - target;
            delta.NormalizeInPlace(out var distance);
            if (distance <= _leg.Profile.Shape.Radius)
                return status;
            // A point body or a rounded offset must leave the remaining
            // allowance available for the exact waypoint.
            var ahead = target + delta * _leg.Profile.Shape.Radius;
            if (ahead == target)
                return status;
            target = ahead;
            return CheckJoin(target, to);
        }

        private NavigationRayStatus CheckJoin(Vector3d join, in NavigationAStarGuidePoint end)
        {
            var status = Trace(_leg.Start, join, default, out var approach);
            if (status != NavigationRayStatus.Success)
                return status;
            status = Trace(join, end.Position, NavigationRayChainConstraint.FinishAt(end.Address), out var onward);
            return status == NavigationRayStatus.Success ? ResolveJoin(approach, onward, end.Address) : status;
        }

        private NavigationRayStatus Trace(Vector3d start, Vector3d finish, NavigationRayChainConstraint constraint,
            out NavigationRayResult result)
        {
            var ray = _workspace.RayWork;
            ray.Begin(new NavigationRayRequest(_leg.World, _leg.Store, _leg.ExpectedGraph, _leg.Profile, _leg.AreaPolicy,
                _leg.Medium, start, finish, _leg.EndpointAllowance, constraint));
            try
            {
                NavigationRayStatus outcome;
                do { outcome = ray.Advance(_workspace.WorkMeter); } while (outcome == NavigationRayStatus.Pending);
                result = ray.Result;
                return outcome == NavigationRayStatus.Success && !result.IsSemanticCostNeutral
                    ? NavigationRayStatus.Blocked : outcome;
            }
            finally
            {
                ray.Reset();
            }
        }
    }
}
