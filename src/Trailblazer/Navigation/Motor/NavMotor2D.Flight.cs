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

    private void ValidateSteeringDirection(Vector2d direction) =>
        ChronicleGuard.ThrowIfArgument(Mode == NavigationMode2D.TopDown
            ? OutsideUnitDisk(direction)
            : direction.X.Abs() > Fixed64.One || direction.Y.Abs() > Fixed64.One, nameof(direction));

    private bool TryPrepareFlight(in TrekRequest2D input, out NavigationPose2D target)
    {
        target = default;
        if (input.FlightDirection is not Vector2d direction || input.FlightGranted != true
            || (_capabilities & TraversalCapability.Fly) == 0 || Handler.Fly is not { IsEnabled: true } fly)
            return false;

        target = PrepareFlight(input, direction, fly);
        return true;
    }

    private NavigationPose2D PrepareFlight(in TrekRequest2D input, Vector2d direction, FlyLocomotion2D fly)
    {
        // Move and Fly are mutually exclusive. Reuse the same clipped-component reconciliation.
        _preparedFlight = true;
        var delta = _context.DeltaTime;
        var facing = input.Facing ?? direction;
        if (input.Rate != TrekRate.Fast)
            direction *= TrekSpeed.Scale(Fixed64.One, input.Rate);
        var current = fly.IsFlying ? fly.FrameVelocity : Velocity;
        if (Mode == NavigationMode2D.TopDown)
            return SteerTopDown(current, direction * fly.MaxFlySpeed, facing, fly.MaxFlySpeed, fly.MaxFlyAcceleration, delta);

        _preparedMove = SideViewFlightVelocity(direction, current, fly, delta);
        return SteerSideView(facing, delta);
    }

    private Vector2d SideViewFlightVelocity(Vector2d direction, Vector2d current, FlyLocomotion2D fly, Fixed64 delta)
    {
        // As in 3D, horizontal and vertical targets share an acceleration budget.
        // A floor correction on the previous step must not become a launch.
        if (Handler.IsGrounded)
            current.Y = Fixed64.Zero;
        var target = new Vector2d(direction.X * fly.MaxFlySpeed,
            FlightControl.VerticalSpeed(direction.Y, fly.MaxAscendSpeed, fly.MaxDescendSpeed));
        var velocity = Accelerate(current, target, fly.MaxFlyAcceleration, delta);
        var gravity = FlightControl.ResidualGravity(Handler.Forces.Gravity * delta, fly.GravityCompensation);
        return Add(velocity, new Vector2d(Fixed64.Zero, -gravity));
    }
}
