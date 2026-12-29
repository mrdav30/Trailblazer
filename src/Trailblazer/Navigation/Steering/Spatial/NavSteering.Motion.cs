//=======================================================================
// NavSteering.Motion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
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
    private enum LegReturn : byte { None, Project, Search }
    private LegReturn _returnToLeg;

    /// <summary>Latest guide sample failure or bounded movement result. Null until either occurs.</summary>
    /// <remarks>Success includes a safe straight retry. A failed check holds voluntary travel only.
    /// Within one body radius of a direct visibility check, a Solid dodge also checks the turn
    /// back toward the goal for up to one diameter, sharing the stride's sample budget.
    /// If the straight step needs local recovery on a direct leg, the next eligible sample
    /// requests fresh guidance from the accepted foot. A walker blocked on an ordinary
    /// A* leg can line up just before it or aim for a temporary point on
    /// that segment or the next one.
    /// Check <see cref="IsAwaitingGuidance"/> while waiting for a Scheduled
    /// validation turn. A proposed return alone never advances the guide.</remarks>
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
            else if (retry == default && _currentQuery!.Value.Traversal.StartMedium == TraversalMedium.Solid)
                ScheduleLegReturn();
        }
        _straightHeading = default;
        _targetDirection = retry;
        return false;
    }

    private void ScheduleLegReturn()
    {
        // A moved-origin connector must still prove its original anchor.
        if (HasNavigationConnector)
            return;

        _returnToLeg = _sampledLeg switch
        {
            AStarLeg.Goal => LegReturn.Project,
            AStarLeg.Waypoint => LegReturn.Search,
            _ => _returnToLeg == LegReturn.Project ? LegReturn.Search : LegReturn.None
        };
        if (_returnToLeg == LegReturn.None || AcquisitionMode != NavigationAcquisitionMode.Scheduled)
            return;

        // Reserve a turn on refusal if this pose already needs a search.
        // The next sample still decides from the actual accepted foot.
        if (_returnToLeg == LegReturn.Search || !TryProjectReturn(_navigationGuideLease!.Value, out _))
            RegisterReturn();
    }

    private bool TryProjectReturn(NavigationGuideLease guide, out Vector3d target)
    {
        guide.GetCurrentStage(out var from, out var to);
        return TrailblazerGuideService.TryLocalReturn(_sampleFoot, from, to,
            _currentQuery!.Value.Agent.Shape.Radius, out target);
    }

    private NavigationValidationInterest RegisterReturn()
    {
        var interest = _acquisitionState!.ValidationInterest ??= new NavigationValidationInterest();
        ResolveContext().Guides.Scheduler.RegisterValidation(interest);
        return interest;
    }

    private bool TryRecoverLeg(NavigationGuideLease guide, Vector3d foot, out Vector3d target, out bool passed)
    {
        target = default;
        passed = false;
        if (_returnToLeg == LegReturn.Project)
        {
            if (TryProjectReturn(guide, out target))
                return true;
            _returnToLeg = LegReturn.Search;
        }
        var context = ResolveContext();
        if (AcquisitionMode == NavigationAcquisitionMode.Scheduled
            && !context.Guides.Scheduler.TryConsumeValidationTurn(RegisterReturn()))
        {
            _acquisitionState!.ValidationWaiting = true;
            return false;
        }

        // An override may ask for a heading from another origin. Only the
        // accepted foot captured for this frame can justify passing a bend.
        var status = context.Guides.FindAStarReturn(_currentQuery!.Value, guide, _sampleFoot, out target, out passed);
        if (foot != _sampleFoot || !IsMotionCurrent(context))
            status = NavigationGuideStatus.Stale;
        if (status == NavigationGuideStatus.Success)
            return true;

        if (status == NavigationGuideStatus.InvalidStart)
        {
            _returnToLeg = LegReturn.None;
            LastMovementStatus = NavigationGuideStatus.LocalRecoveryRequired;
            return false;
        }
        if (status is NavigationGuideStatus.LocalRecoveryRequired or NavigationGuideStatus.BudgetExceeded)
            PreparePathRetry();
        LastMovementStatus = status;
        return false;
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
        if (status != NavigationGuideStatus.Success || !bend || !NeedsTurnCheck(query))
            return status;

        // A single slow stride can miss a post. Check until the two footprints
        // separate, without tracing all the way to a distant waypoint or goal.
        var toward = SpatialMotion.LimitVelocity(target - end, query.Agent.Shape.Radius * 2);
        return context.Guides.CheckMotion(query, end, end + toward, null, ref meter);
    }

    private bool NeedsTurnCheck(in PathQuery query)
    {
        if (query.Traversal.StartMedium != TraversalMedium.Solid)
            return false;

        // A* protects each waypoint. Flow already checks its selected passage.
        // Protect a direct departure while the body still covers the point
        // that proved visibility. Later steps keep their own sweep and retry.
        if (!HasLineOfSightPath)
            return _navigationGuideLease.HasValue;

        var radius = new Vector3d(query.Agent.Shape.Radius, default, default);
        return Vector3d.CompareDistanceSquared(_sampleFoot, query.Start.Position, Vector3d.Zero, radius) <= 0;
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
