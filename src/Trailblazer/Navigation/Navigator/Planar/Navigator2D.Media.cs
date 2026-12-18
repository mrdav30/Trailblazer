//=======================================================================
// Navigator2D.Media.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Keeps authored route eligibility separate from the host's per-frame physical admission.</content>
public abstract partial class Navigator2D
{
    private bool _volumePrepared;

    private bool CanRequestMedium(TraversalMedium? destination, bool allowTransitions)
        => CanRequestMedium(NavigationProfile, _medium, destination ?? _medium, allowTransitions);

    private static bool CanRequestMedium(in NavigationAgentProfile2D profile, TraversalMedium from,
        TraversalMedium to, bool allowTransitions) =>
        (allowTransitions || from == to) && (GuidedMedia(profile) & NavigationCell.ToMedia(from)) != 0
        && (GuidedMedia(profile) & NavigationCell.ToMedia(to)) != 0;

    // A route can use intermediate volumes even when both endpoints are Solid. Constrain the
    // controller's search up front, leaving direct guide callers free to supply their own motors.
    private static TraversalMedia GuidedMedia(in NavigationAgentProfile2D profile)
    {
        var media = profile.AllowedMedia;
        if ((profile.Capabilities & TraversalCapability.Fly) == 0)
            media &= ~TraversalMedia.Gas;
        if ((profile.Capabilities & TraversalCapability.Swim) == 0)
            media &= ~TraversalMedia.Liquid;
        return media;
    }

    private NavigationAgentProfile2D GuideProfile()
    {
        var p = NavigationProfile;
        return new NavigationAgentProfile2D(p.Mode, p.Radius, p.AxisLength, p.MaxStepUp, p.MaxDropDown,
            p.MinimumSupportNormalDot, GuidedMedia(p), p.Capabilities);
    }

    private bool AdmitsVolume(TraversalMedium medium, bool? canFly) =>
        medium == TraversalMedium.Liquid
            ? _motor.HasFreshWater && _motor.Handler.Water is { IsEnabled: true, CanSwim: true }
            : canFly == true && _motor.Handler.Fly is { IsEnabled: true } && !(_motor.HasFreshWater && _motor.Handler.Water is { IsEnabled: true });

    private bool HasVolumeIntent =>
        _hasIntent && !HasArrived && (_medium != TraversalMedium.Solid || _heldTransition.HasValue);

    private NavigationPose2D PrepareVolumeFrame(in TrekRequest2D input)
    {
        AdvanceAcquisition();
        // Gravity or buoyancy can displace a waiting actor. Re-approach the
        // stamped volume source until the host takes over the trajectory.
        if (_medium != TraversalMedium.Solid && !_actionStarted
            && (!_heldTransition.HasValue || Pose.Center != _heldTransition.Value.SourcePosition)
            && _guide is NavigationGuideLease guide
            && TryPrepareVolumeStep(guide, input, out var target))
            return target;

        // A waiting actor still experiences water or gravity. Only an admitted flyer can brake in place.
        var idle = default(TrekRequest2D).WithFlight(default, _medium == TraversalMedium.Gas && input.FlightGranted == true);
        return _motor.TryPrepareManualMotion(idle, out var passive)
            ? passive : PrepareMotorTarget(Pose.Center, input, carrierSampled: false);
    }

    private bool TryPrepareVolumeStep(NavigationGuideLease guide, in TrekRequest2D input, out NavigationPose2D target)
    {
        target = default;
        var status = guide.TryGetCurrentStep(out var step);
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return false;
        }
        if (!AdmitsVolume(_medium, input.FlightGranted))
        {
            GuidanceStatus = NavigationGuideStatus.Pending;
            return false;
        }
        var waypoint = step.Position.ToVector2d();
        string map = step.Address.MapId;
        if (!TryValidateMovedOrigin(waypoint, map))
            return false;

        target = _motor.PrepareVolumeTarget(input, waypoint, _medium == TraversalMedium.Liquid);
        if (target.Center != Pose.Center && (!_requiresConnector || target.Center != waypoint))
        {
            status = _context.Pathing.ValidatePlanarMotion(_mapId, _binding, Pose.Center, target.Center,
                NavigationProfile.Radius, _policy, _medium, NavigationProfile.Capabilities, _budget,
                (CurrentMapId, map), NavigationProfile.AxisLength);
        }
        ApplyGuideStatus(status);
        if (status != NavigationGuideStatus.Success)
        {
            _motor.DiscardVolumeTarget();
            return false;
        }
        _volumePrepared = true;
        _mayAdvance = target.Center == waypoint;
        if (_mayAdvance)
            _preparedDestinationMap = map;
        if (_arrivalRadius.HasValue && guide.CurrentStepIndex == guide.StepCount - 1)
            _preparedRegionalMap = map;
        return true;
    }

    private void CommitVolumeStep(NavigationGuideLease route, bool acceptedTarget, string? acceptedMap, bool? onSegment)
    {
        if (!CheckGuideStatus(route) || !_volumePrepared)
            return;
        if (onSegment == false)
        {
            RejectPlanarStage(NavigationGuideStatus.InvalidStart);
            return;
        }
        // Flight was granted for this frame. Water can change at the accepted pose.
        if (!AdmitsVolume(_medium, true))
        {
            GuidanceStatus = NavigationGuideStatus.Pending;
            return;
        }
        if (!(_mayAdvance && acceptedTarget) && !IsAcceptedRegionalArrival(route, acceptedMap, onSegment))
            return;
        AcceptPlanarAnchor(route, canonical: true);
    }
}
