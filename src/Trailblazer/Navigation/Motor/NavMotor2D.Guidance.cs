//=======================================================================
// NavMotor2D.Guidance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <content>Uses the same acceleration, buoyancy and steering for manual and guided swim and flight.</content>
public sealed partial class NavMotor2D
{
    internal NavigationPose2D PrepareVolumeTarget(in NavigationInput2D input, Vector2d waypoint, bool swimming)
    {
        var delta = waypoint - Pose.Center;
        var direction = delta == Vector2d.Zero ? default : ScaleVelocity(delta, Fixed64.One);
        _preparedWater = _swimRequested = swimming;
        var target = swimming
            ? PrepareWater(input.WithSwim(direction), Locomotion.Water!, Locomotion.WaterContact!.Value)
            : PrepareFlight(input, direction, Locomotion.Fly!);

        // Hold a reached anchor for acceptance. En route cap only overshoot toward
        // the target, leaving transverse momentum, gravity and buoyancy to the sweep.
        var travel = target.Center - Pose.Center;
        var bounded = delta == Vector2d.Zero ? Vector2d.Zero
            : new Vector2d(CapTravel(travel.X, delta.X), CapTravel(travel.Y, delta.Y));
        var center = Pose.Center + bounded;
        _preparedMove = AcceptedMove(target.Center, center);
        return new NavigationPose2D(center, target.RotationRadians);
    }

    private static Fixed64 CapTravel(Fixed64 travel, Fixed64 delta) =>
        delta == Fixed64.Zero ? travel :
        delta > Fixed64.Zero ? FixedMath.Min(travel, delta) : FixedMath.Max(travel, delta);

    internal void DiscardVolumeTarget() => BeginMotorStep(_context.InvDeltaTime);
}
