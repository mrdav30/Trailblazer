//=======================================================================
// NavSteering.Motion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using FixedMathSharp.Geometry;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Bounds a sampled heading without advancing a second guide step.</content>
public partial class NavSteering
{
    private NavigatorFrame _sampleFrame;
    private Vector3d _sampleFoot;
    private Vector3d _straightHeading;
    private long _sampleGraph;
    private ulong _sampleSequence;
    private bool _rejoining;
    private bool _returnToLeg;

    /// <summary>Latest guide sample failure or bounded movement result. Null until either occurs.</summary>
    /// <remarks>Success includes a safe straight retry. A failed check holds voluntary travel only.
    /// If the straight step needs local recovery on a direct leg, the next eligible sample
    /// requests fresh guidance from the accepted foot. A walker blocked on an ordinary
    /// A* leg can instead aim back at that segment on the next sample.</remarks>
    public NavigationGuideStatus? LastMovementStatus { get; private set; }

    private void CaptureMotion(Vector3d foot)
    {
        var context = ResolveContext();
        _sampleFoot = foot;
        _sampleFrame = NavigatorFrame.Capture(context);
        _sampleGraph = context.Pathing.NavigationGraphStore.Current.GraphVersion;
        _sampleSequence = context.World.ChangeSequence;
    }

    private bool IsMotionCurrent(TrailblazerWorldContext context) =>
        _sampleFrame.IsCurrent(context) && _sampleGraph == context.Pathing.NavigationGraphStore.Current.GraphVersion
        && _sampleSequence == context.World.ChangeSequence;

    internal SpatialTravel StandaloneTravel(TrailblazerWorldContext context, Vector3d foot, Vector3d direction)
    {
        RequireStandalone();
        ChronicleGuard.ThrowIfTrue(!ReferenceEquals(context, _context) || !_sampleFrame.IsCurrent(context)
            || _sampleFoot != foot || direction == default || direction != TargetDirection || !ApproachTarget.HasValue,
            message: "Use this frame's ordinary steering heading and the same world and accepted foot.");
        return Travel;
    }

    internal SpatialTravel Travel => ApproachTarget.HasValue
        ? new SpatialTravel(this, _context!.Settings.GuideSampleBudget) : default;

    internal bool CheckStep(Vector3d step, ref GuideSampleWorkMeter meter, out Vector3d retry)
    {
        retry = default;
        var context = ResolveContext();
        if (!ApproachTarget.HasValue)
        {
            LastMovementStatus = NavigationGuideStatus.Stale;
            return false;
        }
        var status = CheckProposal(context, step, ref meter);
        LastMovementStatus = IsMotionCurrent(context) ? status : NavigationGuideStatus.Stale;
        if (LastMovementStatus == NavigationGuideStatus.Success)
            return true;

        // Only a geometric refusal can spend the remaining allowance on the original leg.
        if (LastMovementStatus == NavigationGuideStatus.LocalRecoveryRequired)
        {
            retry = _straightHeading;
            if (retry == default && _hasLineOfSightPath)
            {
                // The direct leg itself failed. Keep this sample's refusal visible and
                // reacquire from the next accepted foot, including direct-only orders.
                _hasLineOfSightPath = false;
                _shouldRequestPathThisFrame = true;
                _pathCheckCooldown = 0;
            }
            else if (retry == default)
            {
                // If the return itself failed, let the next sample try the waypoint again.
                _returnToLeg = _sampledLeg != AStarLeg.None;
            }
        }
        _straightHeading = default;
        _targetDirection = retry;
        return false;
    }

    /// <summary>Finds a temporary horizontal target on the current ordinary A* leg.</summary>
    internal static bool TryReturnToLeg(Vector3d foot, in NavigationAStarGuidePoint from,
        in NavigationAStarGuidePoint to, out Vector3d target)
    {
        // A transition landing has no ordinary segment back to its takeoff.
        target = default;
        if (from.HasTransition || to.Medium != TraversalMedium.Solid)
            return false;

        // Walking steers in XZ. Preserve the along-leg coordinate exactly on
        // axial legs, even when a rounded segment parameter would drift into a post.
        var start = from.Position.ToVector2d();
        var end = to.Position.ToVector2d();
        var current = foot.ToVector2d();
        var closest = start.X == end.X || start.Y == end.Y
            ? FixedBoundArea.FromMinMax(start, end).ClampPoint(current)
            : Vector2d.ClosestPointOnLineSegment(current, start, end);
        target = closest.ToVector3d(foot.Y);
        // Even a sub-epsilon correction can decide clearance at a tight gate.
        return closest != end && closest != current;
    }

    private NavigationGuideStatus CheckProposal(TrailblazerWorldContext context, Vector3d step, ref GuideSampleWorkMeter meter)
    {
        if (step == default)
            return NavigationGuideStatus.Success;
        if (!Vector3d.TryAdd(_sampleFoot, step, out var end))
            throw new System.OverflowException("The proposed foot exceeds the representable volume.");

        // A forward heading can still orbit a short leg. Compare the actual
        // rounded endpoints, as for top-down steering, before spending ray work.
        var target = ApproachTarget!.Value;
        bool bend = _straightHeading != default && end != target;
        if (bend && Vector3d.CompareDistanceSquared(end, target, _sampleFoot, target) >= 0)
            return NavigationGuideStatus.LocalRecoveryRequired;

        var query = _currentQuery!.Value;
        var status = context.Guides.CheckMotion(query, _sampleFoot, end, FlowConstraint(query), ref meter);
        // A dodge can clear a post yet leave the walker unable to turn back toward
        // its A* waypoint. Flow already checks its passage. Direct legs can reacquire.
        if (status == NavigationGuideStatus.Success && bend && _navigationGuideLease.HasValue
            && query.Traversal.StartMedium == TraversalMedium.Solid)
        {
            // Check until the two footprints separate. A single slow stride can miss
            // the corner, while a simplified waypoint can be many cells away.
            var toward = SpatialMotion.LimitVelocity(target - end, query.Agent.Shape.Radius * 2);
            return context.Guides.CheckMotion(query, end, end + toward, null, ref meter);
        }
        return status;
    }

    private NavigationFlowFieldLease? FlowConstraint(in PathQuery query) =>
        !_rejoining && !HasLineOfSightPath && query.Traversal.StartMedium == TraversalMedium.Solid
            ? _navigationFlowFieldLease : null;

    /// <summary>Checks a distance-limited step from this frame's standalone heading and accepted foot.</summary>
    /// <remarks>Read <see cref="LastMovementStatus"/> for a refusal. Resolve physical motion separately.</remarks>
    public Vector3d SuggestDisplacement(Fixed64 maxDistance)
    {
        RequireStandalone();
        return PrepareDisplacement(maxDistance);
    }

    internal Vector3d PrepareDisplacement(Fixed64 maxDistance)
    {
        var travel = Travel;
        var step = SuggestDisplacement(travel.IsGuided ? TargetDirection : default, maxDistance, _sampleFoot, ApproachTarget);
        if (!travel.IsGuided || TargetDirection == default || travel.Allows(step, out var retry))
            return step;
        if (retry == default)
            return default;

        step = SuggestDisplacement(retry, maxDistance, _sampleFoot, ApproachTarget);
        return travel.Allows(step, out _) ? step : default;
    }
}
