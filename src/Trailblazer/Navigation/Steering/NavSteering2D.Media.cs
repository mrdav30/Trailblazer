//=======================================================================
// NavSteering2D.Media.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Keeps authored route eligibility separate from the host's per-frame physical admission.</content>
public sealed partial class NavSteering2D
{
    private bool _volumePrepared;

    private bool CanRequestMedium(TraversalMedium? destination, bool allowTransitions)
        => CanRequestMedium(NavigationProfile, _medium, destination ?? _medium, allowTransitions);

    internal static bool CanRequestMedium(in NavigationAgentProfile2D profile, TraversalMedium from,
        TraversalMedium to, bool allowTransitions) =>
        (allowTransitions || from == to) && (GuidedMedia.For(profile.AllowedMedia, profile.Capabilities) & NavigationCell.ToMedia(from)) != 0
        && (GuidedMedia.For(profile.AllowedMedia, profile.Capabilities) & NavigationCell.ToMedia(to)) != 0;

    private NavigationAgentProfile2D GuideProfile()
    {
        var p = NavigationProfile;
        return new NavigationAgentProfile2D(p.Mode, p.Radius, p.AxisLength, p.MaxStepUp, p.MaxDropDown,
            p.MinimumSupportNormalDot, GuidedMedia.For(p.AllowedMedia, p.Capabilities), p.Capabilities);
    }

    private bool _wet;
    private long _waterFrame;
    private bool HasFreshWater => NavigationWaterContact2D.IsFresh(_wet, _waterFrame, _context.FrameCount);

    private bool AdmitsVolume(TraversalMedium medium, bool canFly) =>
        medium == TraversalMedium.Liquid ? HasFreshWater : canFly && !HasFreshWater;

    internal bool HasVolumeIntent =>
        _hasIntent && !HasArrived && (_medium != TraversalMedium.Solid || _heldTransition.HasValue);

    internal bool TrySampleVolume(bool allowed, out NavigationGuideStep step)
    {
        step = default;
        // Re-approach a volume source displaced by gravity until the action starts.
        if (_medium == TraversalMedium.Solid || _actionStarted
            || (_heldTransition.HasValue && Pose.Center == _heldTransition.Value.SourcePosition)
            || _guide is not NavigationGuideLease guide)
            return false;
        var status = guide.TryGetCurrentStep(out step);
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return false;
        }
        if (!allowed)
        {
            GuidanceStatus = NavigationGuideStatus.Pending;
            return false;
        }
        return TryValidateMovedOrigin(step.Position.ToVector2d(), step.Address.MapId);
    }

    internal bool TryProveVolume(in NavigationGuideStep step, Vector2d target)
    {
        var status = NavigationGuideStatus.Success;
        var waypoint = step.Position.ToVector2d();
        string map = step.Address.MapId;
        if (target != Pose.Center && (!_requiresConnector || target != waypoint))
        {
            status = _context.Pathing.ValidatePlanarMotion(_mapId, _binding, Pose.Center, target,
                NavigationProfile.Radius, _policy, _medium, NavigationProfile.Capabilities, _budget,
                (CurrentMapId, map), NavigationProfile.AxisLength);
        }
        ApplyGuideStatus(status);
        if (status != NavigationGuideStatus.Success)
            return false;
        PreparedHeading = waypoint - Pose.Center;
        _volumePrepared = true;
        _mayAdvance = target == waypoint;
        if (_mayAdvance)
            _preparedDestinationMap = map;
        if (_arrivalRadius.HasValue && _guide!.Value.CurrentStepIndex == _guide.Value.StepCount - 1)
            _preparedRegionalMap = map;
        return true;
    }

    private void CommitVolumeStep(NavigationGuideLease route, bool acceptedTarget, string? acceptedMap, bool? onSegment, bool canSwim)
    {
        if (!CheckGuideStatus(route) || !_volumePrepared)
            return;
        if (onSegment == false)
        {
            RejectPlanarStage(NavigationGuideStatus.InvalidStart);
            return;
        }
        // Flight was granted for this frame. Water can change at the accepted pose.
        if (!canSwim && _medium == TraversalMedium.Liquid)
        {
            GuidanceStatus = NavigationGuideStatus.Pending;
            return;
        }
        if (!(_mayAdvance && acceptedTarget) && !IsAcceptedRegionalArrival(route, acceptedMap, onSegment))
            return;
        AcceptPlanarAnchor(route, canonical: true);
    }
}
