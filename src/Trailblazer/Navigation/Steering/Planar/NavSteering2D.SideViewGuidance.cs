//=======================================================================
// NavSteering2D.SideViewGuidance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Diagnostics;
using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Follows the exact stages of a retained side-view capsule guide.</content>
public sealed partial class NavSteering2D
{
    private Vector2d _sideViewConnectorStart;
    private VoxelIndex? _sideViewPreparedSupport;
    private bool _sideViewStagePrepared;
    private bool _sideViewContinuesStage;

    /// <summary>Replaces guidance from the current support anchor or free cell to the destination.</summary>
    /// <remarks>
    /// Solid starts require the exact supported anchor. Liquid and Gas start in the cell containing the accepted center.
    /// A scheduled guide can return from a moved, grounded center on the source support before advancing.
    /// If publication interrupts a grounded partial step, the same order can resume on the
    /// fresh guide's first ordinary segment or return to a checked support anchor.
    /// A new order still requires an exact start.
    /// A positive arrival radius allows reachable support anchors within the inclusive range on the
    /// destination map. The accepted pose can complete the final proved leg within that range with walkable support.
    /// </remarks>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplySideViewGuidedTrekRequest(NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy, PathAlgorithm algorithm, NavigationWorkBudget budget,
        Fixed64? arrivalRadius = null) =>
        ApplySideViewGuidedTrekRequest(source, destination, policy, algorithm, budget, allowTransitions: false,
            arrivalRadius: arrivalRadius);

    /// <summary>Replaces side-view guidance with optional authored actions held for host execution.</summary>
    /// <remarks>The destination defaults to the current medium. A change requires allowTransitions. Radius applies only at the destination.</remarks>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplySideViewGuidedTrekRequest(NavigationCellAddress source,
        NavigationCellAddress destination, NavigationAreaPolicyKey policy, PathAlgorithm algorithm, NavigationWorkBudget budget,
        bool allowTransitions, Fixed64? arrivalRadius = null, TraversalMedium? destinationMedium = null)
    {
        EnsureIdle();
        return RequestSideView(source, destination, policy, algorithm, budget, allowTransitions, arrivalRadius, destinationMedium);
    }

    internal NavigationGuideStatus RequestSideView(NavigationCellAddress source, NavigationCellAddress destination,
        NavigationAreaPolicyKey policy, PathAlgorithm algorithm, NavigationWorkBudget budget, bool allowTransitions,
        Fixed64? arrivalRadius, TraversalMedium? destinationMedium)
    {
        if (_binding.Mode != NavigationMode2D.SideView || !CanRequestMedium(destinationMedium, allowTransitions))
            return NavigationGuideStatus.InvalidProfile;
        policy.Validate(nameof(policy));
        return BeginTrek(source, destination, policy, algorithm, budget, -1, allowTransitions,
            arrivalRadius, destinationMedium);
    }

    private NavigationGuideStatus ResolveSideViewSource(ref PlanarTrek trek, bool initial, out Vector2d center)
    {
        // A stale guide can be released before the host commits the interrupted frame.
        // Only a retry can use its final, grounded pose to find a fresh support.
        if (!initial && _sideViewContinuesStage)
        {
            _sideViewContinuesStage = false;
            _resumeSideView = IsGrounded && LastStepOutcome != NavigationStepOutcome.Deflected;
        }
        bool resume = !initial && _resumeSideView;
        center = Pose.Center;
        if (_actor.Medium != TraversalMedium.Solid)
        {
            var result = _context.Pathing.ResolvePlanarControllerStart(_mapId, _binding, center, NavigationProfile.Radius,
                trek.Policy, _actor.Medium, NavigationProfile.Capabilities, trek.Budget, out var start, CurrentMapId, NavigationProfile.AxisLength);
            if (result != NavigationGuideStatus.Success)
                return result;
            if (initial && start != trek.Source)
                return NavigationGuideStatus.InvalidStart;
            trek.Source = start;
            return NavigationGuideStatus.Success;
        }
        if (!IsGrounded)
            return resume ? NavigationGuideStatus.Pending : NavigationGuideStatus.InvalidStart;
        if (trek.Source.MapId == null)
            return NavigationGuideStatus.InvalidStart;
        var status = _context.Pathing.ResolveSideViewControllerAnchor(trek.Source, _mapId, _binding, CurrentMapId,
            NavigationProfile, trek.Policy, trek.Budget, out center);
        if (resume && (status != NavigationGuideStatus.Success | center != Pose.Center))
        {
            // The accepted pose can lie beyond the previous anchor's support. The fresh
            // witness identifies its owner, then the connector proves actual motion to the anchor.
            status = _context.Pathing.ResolveSideViewResumeSource(_mapId, _binding, CurrentMapId, _supportPoint,
                Pose.Center, NavigationProfile, trek.Policy, out var restoredSource, out center);
            if (status == NavigationGuideStatus.Success)
                trek.Source = restoredSource;
        }
        if (status != NavigationGuideStatus.Success)
            return status;
        if (center != Pose.Center && !resume)
            return NavigationGuideStatus.InvalidStart;
        return NavigationGuideStatus.Success;
    }

    private NavigationGuideStatus AdoptScheduledSideView(NavigationSideViewGuideRequest request)
    {
        if (!request.TryTakeSideViewGuide(out var guide))
            return FailedScheduledTransfer(request);
        if (_actor.Medium == TraversalMedium.Solid && !IsGrounded)
        {
            guide.Dispose();
            return _resumeSideView ? NavigationGuideStatus.Pending : NavigationGuideStatus.InvalidStart;
        }
        return AdoptPlanarGuide(guide.RouteLease);
    }

    private bool TryPrepareSideViewStage<T>(NavigationGuideLease guide, T travel, out Vector2d center)
        where T : struct, IPlanarTravel
    {
        center = Pose.Center;
        var status = guide.GetCurrentStage(out var source, out var target);
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return false;
        }
        Vector2d start = _requiresConnector ? _sideViewConnectorStart : source.Position.ToVector2d();
        Vector2d end = target.Position.ToVector2d();
        bool requiresSupport = !source.IsSideViewStepBend && (Pose.Center == start || !target.IsSideViewStepBend);
        bool exactOrigin = PlanarMotion.IsOnSegment(start, end, Pose.Center);
        if ((requiresSupport && !IsGrounded) || (!exactOrigin && !_sideViewContinuesStage))
            return RejectPlanarStage(NavigationGuideStatus.InvalidStart);
        if (!TryMeasureLeg(end, out var heading, out var length))
            return RejectPlanarStage(NavigationGuideStatus.CostOverflow);
        var bounded = StraightTarget(ref travel, heading, length, out var distance);
        // A stationary rider still needs a fair proof before aiming back at the source.
        bool stationary = bounded == Pose.Center && bounded != end;
        bool onRemainingSegment = exactOrigin && PlanarMotion.IsOnSegment(Pose.Center, end, bounded);
        bool rounded = !stationary && !onRemainingSegment;
        Vector2d stepTarget = bounded;
        if (rounded && bounded != end)
            bounded = RoundSideViewTarget(start, end, distance);
        if (_requiresConnector || rounded)
        {
            if (_requiresConnector)
            {
                status = NavigationGuideStatus.Pending;
                if (TryConsumeConnectorValidationTurn())
                {
                    bool connectorTargetOnSegment = exactOrigin && bounded == stepTarget
                        ? onRemainingSegment : PlanarMotion.IsOnSegment(Pose.Center, end, bounded);
                    status = _context.Pathing.ValidateSideViewControllerConnector(target.Address, _mapId, _binding, CurrentMapId,
                        start, Pose.Center, end, connectorTargetOnSegment ? null : bounded,
                        NavigationProfile, _trek.Policy, _trek.Budget, allowRoundedOrigin: _resumeSideView);
                }
            }
            else
                status = _context.Pathing.ValidateSideViewControllerMotion(source.Address, target.Address, _mapId, _binding,
                    CurrentMapId, Pose.Center, bounded, NavigationProfile, _trek.Policy, _trek.Budget);
            if (status is not (NavigationGuideStatus.Success or NavigationGuideStatus.Pending))
                return RejectPlanarStage(status);
            if (status == NavigationGuideStatus.Success)
                status = guide.Status;
            if (status != NavigationGuideStatus.Success)
            {
                ApplyGuideStatus(status);
                return false;
            }
        }

        PreparedHeading = heading;
        GuidanceStatus = stationary ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success;
        if (stationary)
            return false;
        center = bounded;
        _mayAdvance = center == end;
        if (_mayAdvance && !target.IsSideViewStepBend)
        {
            _preparedDestinationMap = target.Address.MapId;
            _sideViewPreparedSupport = target.IsSideViewGroundedBend ? null : target.Address.Index;
        }
        // Side-view bends are written before their canonical destination support.
        if (_trek.Range.HasValue && guide.CurrentStepIndex == guide.StepCount - 1)
            _preparedRegionalMap = target.Address.MapId;
        return true;
    }

    private Vector2d RoundSideViewTarget(Vector2d start, Vector2d end, Fixed64 distance)
    {
        // Use the canonical stage, so subsequent rounded origins cannot change its slope.
        Vector2d delta = end - start;
        bool swap = delta.X.Abs() < delta.Y.Abs();
        Vector2d a = OrderSlopeAxes(start, swap);
        Vector2d b = OrderSlopeAxes(end, swap);
        Vector2d current = OrderSlopeAxes(Pose.Center, swap);
        Vector2d span = b - a;
        int direction = span.X > Fixed64.Zero ? 1 : -1;
        int outward = swap && (delta.X > Fixed64.Zero) == (delta.Y > Fixed64.Zero) ? -1 : 1;
        int openSide = direction * outward;

        // Allow for major-coordinate rounding and up to two raw units of minor offset at the origin.
        Fixed64 travel = FixedMath.Max(Fixed64.Zero, distance - Fixed64.FromRaw(4));
        bool lengthFits = span.TryGetMagnitudeCeiling(out Fixed64 length);
        bool progressFits = Fixed64.TryMultiplyDivide(span.X.Abs(), travel, length, out Fixed64 progress);
        Debug.Assert(lengthFits && progressFits);
        Fixed64 remaining = (b.X - current.X).Abs();
        Fixed64 major = current.X + FixedMath.Min(remaining, FixedMath.Max(progress, Fixed64.MinIncrement)) * direction;
        Vector2d rounded = RoundSlopePoint(a, b, major, outward, openSide);

        if (Vector2d.CompareDistanceSquared(current, rounded, Vector2d.Zero, new Vector2d(distance, Fixed64.Zero)) <= 0)
            return OrderSlopeAxes(rounded, swap);

        // With a tiny cap the lattice can require two cardinal moves to reach the same rounded point.
        // This fallback advances one raw unit. If that would leave the strip, adjust the minor coordinate first.
        Vector2d majorOnly = new(major, current.Y);
        Fixed64 offset = (current.Y - rounded.Y) * outward;
        Vector2d candidate = offset >= Fixed64.Zero && offset <= Fixed64.MinIncrement ? majorOnly
            : new Vector2d(current.X, current.Y + (rounded.Y > current.Y ? Fixed64.MinIncrement : -Fixed64.MinIncrement));
        Debug.Assert(Vector2d.CompareDistanceSquared(current, candidate, Vector2d.Zero,
            new Vector2d(distance, Fixed64.Zero)) <= 0);
        return OrderSlopeAxes(candidate, swap);
    }

    private static Vector2d OrderSlopeAxes(Vector2d point, bool swap) => swap ? new Vector2d(point.Y, point.X) : point;

    private static Vector2d RoundSlopePoint(Vector2d a, Vector2d b, Fixed64 major, int outward, int openSide)
    {
        bool minorFits = Fixed64.TryMultiplyDivide(major - a.X, b.Y - a.Y, b.X - a.X, out Fixed64 minorOffset);
        Debug.Assert(minorFits);
        Vector2d rounded = new(major, a.Y + minorOffset);
        if (Vector2d.OrientationSign(a, b, rounded) == -openSide)
            rounded.Y += Fixed64.FromRaw(outward);
        return rounded;
    }

    private void CommitSideViewStage(NavigationGuideLease guide, Vector2d previousCenter, string? acceptedMapId)
    {
        if (!_mayAdvance || LastStepOutcome != NavigationStepOutcome.Accepted)
        {
            // Even the first partial step can go stale between preparation and commit.
            // Record accepted progress before either lease check.
            if (_sideViewStagePrepared)
                _sideViewContinuesStage = LastStepOutcome != NavigationStepOutcome.Deflected;
            else if (Pose.Center != previousCenter)
                _sideViewContinuesStage = false;

            if (_sideViewStagePrepared && IsGrounded && IsAcceptedRegionalArrival(guide, acceptedMapId))
            {
                var arrivalStatus = guide.TryAdvanceStep();
                ApplyGuideStatus(arrivalStatus);
                if (arrivalStatus == NavigationGuideStatus.Success)
                    FinishArrival();
                return;
            }
            var current = guide.Status;
            if (current != NavigationGuideStatus.Success)
                ApplyGuideStatus(current);
            if (current != NavigationGuideStatus.Stale && _sideViewStagePrepared && !_sideViewContinuesStage)
                RejectPlanarStage(NavigationGuideStatus.InvalidStart);
            return;
        }

        string? supportMap = _preparedDestinationMap;
        if (supportMap != null && !IsGrounded)
        {
            RejectPlanarStage(NavigationGuideStatus.InvalidEnd);
            return;
        }
        // Accepted support is a candidate for a fresh proof even if the old route became stale.
        bool reachedCanonicalSupport = supportMap != null && _sideViewPreparedSupport.HasValue;
        // A grounded valley bend still lies between anchors. An airborne bend has no support map.
        _sideViewContinuesStage = supportMap != null && !reachedCanonicalSupport;
        if (reachedCanonicalSupport)
        {
            VoxelIndex support = _sideViewPreparedSupport!.Value;
            _trek.Source = new NavigationCellAddress(supportMap!, support);
        }
        AcceptPlanarAnchor(guide, reachedCanonicalSupport);
    }

    private bool RejectPlanarStage(NavigationGuideStatus status)
    {
        ReleaseGuide();
        GuidanceStatus = status;
        return false;
    }
}
