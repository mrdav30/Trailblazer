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
    private bool AdmitsVolume(TraversalMedium medium, bool? canFly) =>
        _motor == null ? RequireSteering().AdmitsVolume(medium, canFly == true)
        : medium == TraversalMedium.Liquid
            ? _motor.HasFreshWater && _motor.Handler.Water is { IsEnabled: true, CanSwim: true }
            : canFly == true && _motor.Handler.Fly is { IsEnabled: true } && !(_motor.HasFreshWater && _motor.Handler.Water is { IsEnabled: true });

    private Vector2d PrepareVolumeFrame(in TrekRequest2D input)
    {
        RequireSteering().AdvanceAcquisition();
        if (RequireSteering().TrySampleVolume(AdmitsVolume(CurrentMedium, input.FlightGranted), out var step, out var delta, out var length))
        {
            var speed = RequestedSpeed(input);
            if (_selectGuidedSpeed != null)
                speed = GuidedSpeed.Select(_selectGuidedSpeed, delta, speed, MotionFrame.Epoch, _context);
            var target = _motor!.PrepareVolumeTarget(input, speed,
                delta, length, CurrentMedium == TraversalMedium.Liquid);
            if (RequireSteering().TryProveVolume(step, delta, target))
                return target;
            _motor.DiscardVolumeTarget();
        }

        // A waiting actor still experiences water or gravity. Only an admitted flyer can brake in place.
        var idle = default(TrekRequest2D).WithFlight(default, CurrentMedium == TraversalMedium.Gas && input.FlightGranted == true);
        return _motor!.TryPrepareManualMotion(idle, out var passive)
            ? passive : PrepareMotorTarget(Pose.Center, input, carrierSampled: false);
    }
}
