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
        if (!TryGetStepTarget(waypoint, travel, out Vector2d target, out _, out var heading, velocity))
        {
            GuidanceStatus = NavigationGuideStatus.CostOverflow;
            return Pose.Center;
        }
        if (visible && target == Pose.Center)
        {
            PreparedHeading = heading;
            mayAdvance = true;
            _preparedDestinationMap = currentWaypointMap;
            return target;
        }
        if (!_requiresConnector || target != waypoint)
        {
            status = _context.Pathing.ValidatePlanarMotion(_mapId, _binding, Pose.Center, target, NavigationProfile.Radius,
                _trek.Policy, _actor.Medium, NavigationProfile.Capabilities, _trek.Budget, (CurrentMapId, address.MapId));
        }
        if (status == NavigationGuideStatus.Success)
            status = guide.Status;
        ApplyGuideStatus(status);
        if (status != NavigationGuideStatus.Success)
            return Pose.Center;
        PreparedHeading = heading;
        if (visible)
            _preparedVisibleAnchor = waypoint;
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

    private bool TryGetStepTarget<T>(Vector2d waypoint, T travel, out Vector2d target,
        out Fixed64 distance, out Vector2d delta, Vector2d velocity = default) where T : struct, IPlanarTravel
    {
        target = Pose.Center;
        distance = default;
        if (!TryMeasureLeg(waypoint, out delta, out Fixed64 length))
            return false;
        var original = delta;
        if (!_requiresConnector && velocity != Vector2d.Zero
            && (BehaviorWeights.Avoidance != Fixed64.Zero || BehaviorWeights.HasGroupForces))
            delta = AdjustLeg(delta, length, velocity);
        distance = travel.GetDistance(delta, length, original);
        var step = PlanarMotion.LimitStep(delta, length, distance);
        if (delta != original)
        {
            // A positive projection alone can still increase the distance on a short leg.
            if (distance < length && PlanarMotion.TryAdvance(Pose.Center, original, step, out target))
                return true;

            delta = original;
            distance = travel.GetDistance(delta, length, original);
            step = PlanarMotion.LimitStep(delta, length, distance);
        }
        target = Pose.Center + step;
        return true;
    }

    private void CommitGuidance(Vector2d previousCenter, string? acceptedMapId, bool canSwim)
    {
        if (_guide is not NavigationGuideLease route)
            return;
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

    private void ApplyGuideStatus(NavigationGuideStatus status)
    {
        GuidanceStatus = status;
        if (status == NavigationGuideStatus.Stale)
            ReleaseGuide();
    }

    private void ReleaseGuide()
    {
        _guide?.Dispose();
        _guide = null;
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
