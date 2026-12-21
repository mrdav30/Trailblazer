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

    internal Vector2d PrepareSolid<T>(T travel, bool carried) where T : struct, IPlanarTravel
    {
        var guide = _guide!.Value;
        if (_binding.Mode == NavigationMode2D.TopDown)
            return PrepareGuidedCenter(new NavigationTopDownGuideLease(guide), travel, out _mayAdvance);

        if (carried)
        {
            RejectPlanarStage(NavigationGuideStatus.InvalidStart);
            return Pose.Center;
        }
        _sideViewStagePrepared = TryPrepareSideViewStage(guide, travel, out var target);
        return target;
    }

    private Vector2d PrepareGuidedCenter<T>(NavigationTopDownGuideLease guide, T travel, out bool mayAdvance)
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
        if (!TryGetStepTarget(waypoint, travel, out Vector2d target, out _, out var heading))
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
                _policy, _medium, NavigationProfile.Capabilities, _budget, (CurrentMapId, address.MapId));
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
        if (_arrivalRadius.HasValue
            && guide.CurrentStepIndex == guide.StepCount - (visible ? 2 : 1))
            _preparedRegionalMap = address.MapId;
        return target;
    }

    private bool TryGetStepTarget<T>(Vector2d waypoint, T travel, out Vector2d target,
        out Fixed64 distance, out Vector2d delta) where T : struct, IPlanarTravel
    {
        target = Pose.Center;
        distance = default;
        if (!Vector2d.TrySubtract(waypoint, Pose.Center, out delta)
            || !delta.TryGetMagnitudeCeiling(out Fixed64 length))
            return false;
        distance = travel.GetDistance(delta, length);
        target = Pose.Center + PlanarMotion.LimitStep(delta, length, distance);
        return true;
    }

    private void CommitGuidance(bool acceptedRequestedTarget, Vector2d previousCenter, Vector2d requestedCenter,
        string? acceptedMapId, bool? acceptedGuidedSegment, bool canSwim)
    {
        if (_guide is not NavigationGuideLease route)
            return;
        if (_medium != TraversalMedium.Solid)
        {
            CommitVolumeStep(route, acceptedRequestedTarget, acceptedMapId, acceptedGuidedSegment, canSwim);
            return;
        }
        if (_binding.Mode == NavigationMode2D.SideView)
        {
            CommitSideViewStage(route, acceptedRequestedTarget, previousCenter, requestedCenter, acceptedMapId,
                acceptedGuidedSegment);
            return;
        }
        var guide = new NavigationTopDownGuideLease(route);
        bool reachedTarget = _mayAdvance && acceptedRequestedTarget;
        if (!CommitVisibleLeg(guide, acceptedRequestedTarget, previousCenter, acceptedGuidedSegment.GetValueOrDefault(),
            ref reachedTarget))
            return;
        reachedTarget = reachedTarget || IsAcceptedRegionalArrival(route, acceptedMapId, acceptedGuidedSegment);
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
        if (_allowTransitions && HoldActionIfPresent(route))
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

    private bool IsAcceptedRegionalArrival(NavigationGuideLease route, string? acceptedMapId, bool? acceptedRegionalSegment) =>
        acceptedRegionalSegment == true && _arrivalRadius is Fixed64 radius && !_requiresConnector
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
        HasArrived = false;
        GuidanceStatus = null;
        GuideCost = default;
    }
}
