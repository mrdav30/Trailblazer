//=======================================================================
// NavMotor2D.Flight.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Prepares host-admitted planar flight without publishing a mode change before commit.</content>
public sealed partial class NavMotor2D
{
    private bool _preparedFlight;

    private static bool OutsideUnitDisk(Vector2d direction) =>
        Vector2d.CompareMagnitudeSquared(direction, Vector2d.Right) > 0;

    private static void ValidateSteeringDirection(Vector2d direction) =>
        ChronicleGuard.ThrowIfArgument(direction.X.Abs() > Fixed64.One || direction.Y.Abs() > Fixed64.One, nameof(direction));

    private bool TryPrepareFlight(in TrekRequest2D input, out Vector2d target)
    {
        target = default;
        if (input.FlightDirection is not Vector2d direction || input.FlightGranted != true
            || (_capabilities & TraversalCapability.Fly) == 0 || Handler.Fly is not { IsEnabled: true } fly)
            return false;

        target = PrepareFlight(input.Speed, direction, fly);
        return true;
    }

    private Vector2d PrepareFlight(TrekSpeed order, Vector2d direction, FlyLocomotion2D fly)
    {
        // Move and Fly are mutually exclusive. Reuse the same clipped-component reconciliation.
        _preparedFlight = true;
        var delta = _context.DeltaTime;
        TravelHeading = direction;
        // Allocate one speed budget across both axes before clipping either component.
        var speed = direction == Vector2d.Zero ? Fixed64.Zero : fly.Speeds.Resolve(order);
        var desired = LimitVolumeInput(direction) * speed;
        var current = fly.IsFlying ? fly.FrameVelocity : Velocity;
        if (Mode == NavigationMode2D.TopDown)
        {
            if (speed > fly.MaxHorizontalSpeed)
            {
                speed = fly.MaxHorizontalSpeed;
                desired = LimitVelocity(desired, speed);
            }
            var limit = TrekSpeeds.ApplyMultiplier(speed, SpeedMultiplier);
            if (SpeedMultiplier != Fixed64.One)
                desired *= SpeedMultiplier;
            return SteerTopDown(current, desired, limit, fly.MaxFlyAcceleration, delta);
        }

        _preparedMove = SideViewFlightVelocity(desired, current, fly, delta);
        return SteerSideView(delta);
    }

    private Vector2d SideViewFlightVelocity(Vector2d desired, Vector2d current, FlyLocomotion2D fly, Fixed64 delta)
    {
        // As in 3D, horizontal and vertical targets share an acceleration budget.
        // A floor correction on the previous step must not become a launch.
        if (IsGrounded)
            current.Y = Fixed64.Zero;
        var target = new Vector2d(
            FixedMath.Clamp(desired.X, -fly.MaxHorizontalSpeed, fly.MaxHorizontalSpeed),
            FlightControl.VerticalSpeed(desired.Y, fly.MaxAscendSpeed, fly.MaxDescendSpeed));
        if (SpeedMultiplier != Fixed64.One)
            target = new Vector2d(Multiply(target.X, SpeedMultiplier), Multiply(target.Y, SpeedMultiplier));
        var velocity = Accelerate(current, target, fly.MaxFlyAcceleration, delta);
        var gravity = FlightControl.ResidualGravity(Handler.Forces.Gravity * delta, fly.GravityCompensation);
        return Add(velocity, new Vector2d(Fixed64.Zero, -gravity));
    }
}
