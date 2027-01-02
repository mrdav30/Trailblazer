//=======================================================================
// NavSteering2D.Steps.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Samples one route leg, validates the bounded step and advances only from accepted motion.</content>
public sealed partial class NavSteering2D
{
    internal bool SideViewStagePrepared => _sideViewStagePrepared;
    internal bool HasIntent => _hasIntent;
    internal bool HasSolidLeg => _guide.HasValue && !_heldTransition.HasValue;

    internal Vector2d PrepareSolid<T>(T travel, bool carried, Vector2d velocity) where T : struct, IPlanarTravel
    {
        var guide = _guide!.Value;
        if (_binding.Mode == NavigationMode2D.TopDown)
            return PrepareGuidedCenter(new NavigationTopDownGuideLease(guide), travel, velocity, out _mayAdvance);

        if (carried)
        {
            RejectPlanarStage(NavigationGuideStatus.InvalidStart);
            return Pose.Center;
        }
        _sideViewStagePrepared = TryPrepareSideViewStage(guide, travel, out var target);
        return target;
    }

    private Vector2d PrepareGuidedCenter<T>(NavigationTopDownGuideLease guide, T travel, Vector2d velocity, out bool mayAdvance)
        where T : struct, IPlanarTravel
    {
        mayAdvance = false;
        var status = guide.TryGetCurrentStep(out var address, out Vector2d waypoint);
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return Pose.Center;
        }
        if (!TryValidateMovedOrigin(waypoint, address.MapId))
            return Pose.Center;
        string currentWaypointMap = address.MapId;
        bool atWaypoint = waypoint == Pose.Center;
        bool visible = false;
        if (atWaypoint)
        {
            GuidanceStatus = NavigationGuideStatus.Success;
            visible = TrySelectVisibleLeg(guide, out var nextAddress, out var nextCenter);
            if (visible)
            {
                address = nextAddress;
                waypoint = nextCenter;
            }
            else
            {
                // The current lease already certifies placement at this exact center.
                mayAdvance = true;
                _preparedDestinationMap = currentWaypointMap;
                return waypoint;
            }
        }
        // A displaced preview is a bend with a different fallback. Measure
        // both directions up front so neither can use a saturated distance.
        bool measured = TryMeasureLeg(waypoint, out var leg, out var length);
        Vector2d fallback = leg;
        Fixed64 fallbackLength = length;
        var proofEnd = waypoint;
        bool resuming = false;
        if (_resumePreview && !atWaypoint && CanResumePreview(guide, address, waypoint, out var next))
        {
            resuming = true;
            proofEnd = next;
            measured &= TryMeasureLeg(next, out leg, out length);
            velocity = default; // Test the forward route itself before allowing another dodge.
        }
        if (!measured)
        {
            GuidanceStatus = NavigationGuideStatus.CostOverflow;
            return Pose.Center;
        }
        var target = GetTopDownTarget(ref travel, leg, length, velocity, out var heading);
        if ((visible || resuming) && target == Pose.Center && target != proofEnd)
        {
            PreparedHeading = heading;
            mayAdvance = atWaypoint;
            _preparedDestinationMap = atWaypoint ? currentWaypointMap : null;
            return target;
        }
        if (!_requiresConnector || target != waypoint)
            status = ProveTopDownTarget(travel, fallback, fallbackLength, proofEnd, address.MapId, ref heading, ref target);
        if (status == NavigationGuideStatus.Success)
            status = guide.Status;
        ApplyGuideStatus(status);
        if (status != NavigationGuideStatus.Success)
            return Pose.Center;
        PreparedHeading = heading;
        // A blocked forward proof restores the original heading and target.
        if (resuming && heading != fallback)
        {
            visible = true;
            waypoint = proofEnd;
        }
        _preparedPreview = visible;
        bool reachedCenter = target == waypoint;
        mayAdvance = reachedCenter && !visible;
        if (reachedCenter)
            _preparedDestinationMap = address.MapId;
        if (_trek.Range.HasValue
            && guide.CurrentStepIndex == guide.StepCount - (visible ? 2 : 1))
            _preparedRegionalMap = address.MapId;
        return target;
    }

    private bool TryMeasureLeg(Vector2d waypoint, out Vector2d delta, out Fixed64 length)
    {
        length = default;
        return Vector2d.TrySubtract(waypoint, Pose.Center, out delta) && delta.TryGetMagnitudeCeiling(out length);
    }

    private Vector2d StraightTarget<T>(ref T travel, Vector2d leg, Fixed64 length, out Fixed64 distance)
        where T : struct, IPlanarTravel
    {
        distance = travel.GetDistance(leg, length, leg);
        return Pose.Center + PlanarMotion.LimitStep(leg, length, distance);
    }

    private Vector2d GetTopDownTarget<T>(ref T travel, Vector2d leg, Fixed64 length, Vector2d velocity, out Vector2d heading)
        where T : struct, IPlanarTravel
    {
        heading = leg;
        if (!_requiresConnector && velocity != Vector2d.Zero
            && (BehaviorWeights.Avoidance != Fixed64.Zero || BehaviorWeights.HasGroupForces))
            heading = AdjustLeg(leg, length, velocity);
        if (heading != leg)
        {
            // A positive projection alone can still increase the distance on a short leg.
            var distance = travel.GetDistance(heading, length, leg);
            var step = PlanarMotion.LimitStep(heading, length, distance);
            if (distance < length && PlanarMotion.TryAdvance(Pose.Center, leg, step, out var target))
                return target;
            heading = leg;
        }
        return StraightTarget(ref travel, leg, length, out _);
    }

    private NavigationGuideStatus ProveTopDownTarget<T>(T travel, Vector2d leg, Fixed64 length,
        Vector2d waypoint, string destinationMap, ref Vector2d heading, ref Vector2d target) where T : struct, IPlanarTravel
    {
        var pathing = _context.Pathing;
        var maps = (CurrentMapId, destinationMap);
        if (heading == leg)
            return pathing.ValidatePlanarMotion(_mapId, _binding, Pose.Center, target, NavigationProfile.Radius,
                _trek.Policy, _actor.Medium, NavigationProfile.Capabilities, _trek.Budget, maps);

        var graph = pathing.NavigationGraphStore.Current;
        var world = _context.World;
        var epoch = (world.SpawnToken, world.Version, world.ChangeSequence);
        var status = pathing.ValidatePlanarBend(_mapId, _binding, Pose.Center, target, waypoint, NavigationProfile.Radius,
            _trek.Policy, _actor.Medium, NavigationProfile.Capabilities, _trek.Budget, maps, out var remaining);
        if (status == NavigationGuideStatus.NoPath)
        {
            // Gradual motion depends on direction. Reuse the selected speed and recompute
            // the actual bounded step before spending the rest of the same allowance.
            heading = leg;
            target = StraightTarget(ref travel, leg, length, out _);
            status = pathing.ValidatePlanarMotion(_mapId, _binding, Pose.Center, target, NavigationProfile.Radius,
                _trek.Policy, _actor.Medium, NavigationProfile.Capabilities, remaining, maps);
        }
        return TrailblazerPathingService.ResolvePlanarSnapshotStatus(status, graph, pathing.NavigationGraphStore.Current,
            epoch, (world.SpawnToken, world.Version, world.ChangeSequence));
    }

    private void CommitGuidance(Vector2d previousCenter, string? acceptedMapId, bool canSwim)
    {
        if (_guide is not NavigationGuideLease route)
        {
            // Movement while waiting must still use the ordinary moved-origin checks.
            if (_trek.ResumeLeg && Pose.Center != previousCenter)
                _trek.ResumeLeg = false;
            return;
        }
        if (_actor.Medium != TraversalMedium.Solid)
        {
            CommitVolumeStep(route, acceptedMapId, canSwim);
            return;
        }
        if (_binding.Mode == NavigationMode2D.SideView)
        {
            CommitSideViewStage(route, previousCenter, acceptedMapId);
            return;
        }
        bool reachedTarget = _mayAdvance && LastStepOutcome == NavigationStepOutcome.Accepted;
        if (!CommitVisibleLeg(route, ref reachedTarget))
            return;
        reachedTarget = reachedTarget || IsAcceptedRegionalArrival(route, acceptedMapId);
        if (reachedTarget)
            AcceptPlanarAnchor(route, canonical: true);
        else
            CheckGuideStatus(route);
    }

    private bool CheckGuideStatus(NavigationGuideLease route)
    {
        var status = route.Status;
        if (status == NavigationGuideStatus.Success)
            return true;
        ApplyGuideStatus(status);
        return false;
    }

    private void AcceptPlanarAnchor(NavigationGuideLease route, bool canonical)
    {
        if (_trek.AllowTransitions && HoldActionIfPresent(route))
        {
            _resumeSideView &= !canonical;
            return;
        }
        _resumePreview = false;
        bool arrived = route.CurrentStepIndex == route.StepCount - 1;
        var status = route.TryAdvanceStep();
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return;
        }
        _resumeSideView &= !canonical;
        ReleaseConnectorValidation();
        if (arrived)
            FinishArrival();
    }

    private bool IsAcceptedRegionalArrival(NavigationGuideLease route, string? acceptedMapId) =>
        LastStepOutcome != NavigationStepOutcome.Deflected && _trek.Range is Fixed64 radius && !_requiresConnector
        && !_heldTransition.HasValue && _preparedRegionalMap is string map && acceptedMapId == map
        && route.IsPlanarArrivalInRange(Pose.Center, map, radius);

    // A new order and a deflection can land inside the same segment as
    // committed progress. Neither has earned a shortcut past the source.
    private bool CanResumeSolidLeg => _actor.Medium == TraversalMedium.Solid && !_heldTransition.HasValue
        && !_requiresConnector && LastStepOutcome != NavigationStepOutcome.Deflected;

    private void ApplyGuideStatus(NavigationGuideStatus status)
    {
        GuidanceStatus = status;
        if (status == NavigationGuideStatus.Stale)
        {
            // Keep eligibility to recheck a partial step or a return connector, never its proof.
            bool interrupted = (_sideViewContinuesStage || _resumeSideView) && IsGrounded;
            // A preview can already have traveled when its source goes stale at commit.
            // An initial approach to the source has no such progress.
            bool rejoin = CanResumeSolidLeg && (_preparedPreview || _guide!.Value.CurrentStepIndex > 0);
            ReleaseGuide();
            _trek.ResumeLeg = rejoin;
            _resumeSideView = false;
            _sideViewContinuesStage = interrupted;
        }
    }

    private void ReleaseGuide()
    {
        _guide?.Dispose();
        _guide = null;
        _trek.ResumeLeg = false;
        _resumePreview = false;
        _sideViewContinuesStage = false;
        ReleaseConnectorValidation();
        ClearHeldAction();
    }

    internal void ResetGuidance()
    {
        ReleaseGuide();
        CancelAcquisition();
        LeaveGroup();
        _trek = default;
        GuidanceStatus = null;
        GuideCost = default;
    }
}
