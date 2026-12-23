//=======================================================================
// NavMotor2D.Move.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Limits voluntary movement and reconciles the portion accepted by the host.</content>
public sealed partial class NavMotor2D
{
    private Vector2d _preparedMove;

    private bool UsesGroundRates => Mode == NavigationMode2D.TopDown || IsGrounded;

    private Fixed64 MoveSpeed(TrekSpeed speed, bool controlled = false, Fixed64? airLimit = null)
    {
        var profile = Handler.Profile;
        Fixed64 limit = profile.Settings.Speeds.Resolve(speed);
        if (airLimit.HasValue)
            limit = FixedMath.Min(limit, airLimit.Value);
        if (controlled)
            limit *= profile.ControlledDescentControlMultiplier;
        return TrekSpeeds.ApplyMultiplier(limit, SpeedMultiplier);
    }

    private Vector2d PrepareMove(Vector2d center, in TrekRequest2D input, bool controlled,
        bool hasGuidance, MoveLocomotion2D tuning, Fixed64 deltaTime)
    {
        if (!input.Move.HasValue && (hasGuidance || Handler.MoveVelocity == Vector2d.Zero))
        {
            // A guide already bounded this step. Without guidance, only a moving actor needs to brake.
            if (center == Pose.Center)
                _preparedMove = default;
            return center;
        }

        Fixed64 speed = MoveSpeed(input.Speed, controlled, UsesGroundRates ? null : tuning.MaxAirSpeed);
        Vector2d desired = PlanarMotion.LimitRoundedStep(input.Move.GetValueOrDefault() * speed, speed);
        Vector2d current = Handler.MoveVelocity;
        if (Mode == NavigationMode2D.SideView)
            current.Y = Fixed64.Zero;

        _preparedMove = StepMove(current, desired, speed, tuning, deltaTime);
        return BoundedMoveTarget(speed, deltaTime);
    }

    // Snapshot continuation requires a representable vector length, even when each axis fits.
    private static bool FitsVelocity(Vector2d velocity) =>
        Vector2d.CompareMagnitudeSquared(velocity, new Vector2d(Fixed64.MaxValue, default)) <= 0;

    private Vector2d SteerTopDown(Vector2d current, Vector2d desired, Fixed64 speed,
        Fixed64 acceleration, Fixed64 delta)
    {
        desired = PlanarMotion.LimitRoundedStep(desired, speed);
        _preparedMove = desired;
        if (current != desired)
        {
            // A fast entry or retune can leave a swimmer or flyer above the new target speed.
            // Bound rounding by the incoming speed while acceleration brakes toward the target.
            if (Vector2d.CompareMagnitudeSquared(current, new Vector2d(speed, default)) > 0)
                speed = VelocityLength(current);
            _preparedMove = Accelerate(current, desired, acceleration, delta, speed);
        }
        return BoundedMoveTarget(speed, delta);
    }

    private Vector2d SteerSideView(Fixed64 delta)
    {
        if (!FitsVelocity(_preparedMove))
            throw new OverflowException("The requested velocity is outside the representable plane.");
        var step = new Vector2d(Multiply(_preparedMove.X, delta), Multiply(_preparedMove.Y, delta));
        return Add(Pose.Center, step);
    }

    private Vector2d BoundedMoveTarget(Fixed64 speed, Fixed64 deltaTime)
    {
        var travel = PlanarMotion.LimitRoundedStep(_preparedMove * deltaTime, Multiply(speed, deltaTime));
        return Add(Pose.Center, travel);
    }

    private Vector2d StepMove(Vector2d current, Vector2d desired, Fixed64 speed, MoveLocomotion2D tuning, Fixed64 deltaTime)
    {
        // The target has already been bounded. Steady motion needs no rate selection.
        if (current == desired)
            return desired;

        // A negative projection means the input reverses the current motion.
        bool braking = Vector2d.CompareProjection(current, Vector2d.Zero, desired) < 0
            || Vector2d.CompareMagnitudeSquared(desired, current) < 0;
        Fixed64 rate = UsesGroundRates
            ? braking ? tuning.MaxGroundBraking : tuning.MaxGroundAcceleration
            : braking ? tuning.MaxAirBraking : tuning.MaxAirAcceleration;
        return Accelerate(current, desired, rate, deltaTime, speed);
    }

    private static Vector2d Accelerate(Vector2d current, Vector2d desired, Fixed64 rate, Fixed64 deltaTime,
        Fixed64? speedLimit = null)
    {
        // A positive rate must still accelerate or brake when rate * dt rounds to zero.
        Fixed64 change = FixedMath.Max(Fixed64.MinIncrement, Multiply(rate, deltaTime));
        if (!Vector2d.TrySubtract(desired, current, out var delta))
            throw new OverflowException("The requested velocity change is outside the representable plane.");
        // An admitted target can be used directly, without reconstructing it from the difference.
        if (Vector2d.CompareMagnitudeSquared(delta, new Vector2d(change, default)) <= 0)
            return desired;
        // Only an intermediate step can retain excess speed from the previous profile.
        var intermediate = Add(current, ScaleVelocity(delta, change));
        return speedLimit.HasValue ? LimitVelocity(intermediate, speedLimit.Value) : intermediate;
    }

    internal Fixed64 PrepareGuideDistance(Vector2d delta, Fixed64 length, Fixed64 deltaTime, TrekSpeed speed)
    {
        var tuning = Handler.Move;
        if (!tuning.IsEnabled || length == Fixed64.Zero)
            return Fixed64.Zero;
        var selected = MoveSpeed(speed);
        var distance = Multiply(selected, deltaTime);
        if (!tuning.IsGradual)
            return distance;

        // Certified stages use ground rates even across unsupported step bends. Project only along the leg.
        Fixed64 limit = FixedMath.Min(selected, length * _preparedInvDelta);
        Vector2d desired = PlanarMotion.ScaleStep(delta, length, limit);
        Vector2d current = Handler.MoveVelocity;
        if (Vector2d.CompareProjection(current, Vector2d.Zero, delta) <= 0)
            current = default;

        // Keep the vector between frames. Feeding the rounded projection back into the ramp
        // can erase every increment at low acceleration on diagonal legs.
        _preparedMove = Accelerate(current, desired, tuning.MaxGroundAcceleration, deltaTime, limit);
        Fixed64 forward = Vector2d.Dot(_preparedMove, delta / length);
        return FixedMath.Min(distance, FixedMath.Max(Fixed64.MinIncrement, Multiply(forward, deltaTime)));
    }

    private Vector2d AcceptedMove(Vector2d target, Vector2d accepted)
    {
        // Complete acceptance preserves both components, including sub-step motion.
        if (target == accepted)
            return _preparedMove;

        Vector2d travel = target - PreparedCarry - Pose.Center;
        Vector2d resolved = accepted - Pose.Center - PreparedCarry;
        return new Vector2d(MotionAcceptance.Component(_preparedMove.X, travel.X, resolved.X),
            MotionAcceptance.Component(_preparedMove.Y, travel.Y, resolved.Y));
    }

    // Manual inputs already passed per-axis validation. Guided directions
    // come from ScaleStep. Only combined axes can exceed the unit budget.
    private static Vector2d LimitVolumeInput(Vector2d direction) =>
        direction.X == Fixed64.Zero || direction.Y == Fixed64.Zero
            ? direction : LimitVelocity(direction, Fixed64.One);

    private static Vector2d LimitVelocity(Vector2d velocity, Fixed64 limit)
    {
        // Only a vector that needs rescaling needs a square root.
        if (Vector2d.CompareMagnitudeSquared(velocity, new Vector2d(limit, Fixed64.Zero)) <= 0)
            return velocity;
        return ScaleVelocity(velocity, limit);
    }

    private static Vector2d ScaleVelocity(Vector2d velocity, Fixed64 limit) =>
        PlanarMotion.ScaleStep(velocity, VelocityLength(velocity), limit);

    private static Fixed64 VelocityLength(Vector2d velocity) =>
        velocity.TryGetMagnitudeCeiling(out var length) ? length
            : throw new OverflowException("The velocity magnitude is outside the representable plane.");
}
