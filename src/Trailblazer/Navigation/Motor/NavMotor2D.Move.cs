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

    private bool UsesGroundRates => Mode == NavigationMode2D.TopDown || Locomotion.IsGrounded;

    private Fixed64 SpeedLimit(MoveLocomotion2D tuning)
    {
        Fixed64 speed = Locomotion.Profile.Settings.MoveSpeed;
        return UsesGroundRates ? speed : FixedMath.Min(speed, tuning.MaxAirSpeed ?? speed);
    }

    private Vector2d PrepareMove(Vector2d center, in NavigationInput2D input, bool controlled,
        bool hasGuidance, MoveLocomotion2D tuning, Fixed64 deltaTime)
    {
        if (hasGuidance && !input.Move.HasValue)
        {
            // The guide already bounded and proved this displacement. Waiting and arrival stay still.
            if (center == Pose.Center)
                _preparedMove = default;
            return center;
        }

        Fixed64 speed = SpeedLimit(tuning);
        if (controlled)
            speed *= Locomotion.Profile.ControlledDescentControlMultiplier;
        Vector2d desired = LimitRoundedStep(input.Move.GetValueOrDefault() * speed, speed);
        Vector2d current = Locomotion.MoveVelocity;
        if (Mode == NavigationMode2D.SideView)
            current.Y = Fixed64.Zero;

        _preparedMove = StepMove(current, desired, speed, tuning, deltaTime);
        return BoundedMoveTarget(speed, deltaTime);
    }

    private Vector2d BoundedMoveTarget(Fixed64 speed, Fixed64 deltaTime)
    {
        var travel = LimitRoundedStep(_preparedMove * deltaTime, Multiply(speed, deltaTime));
        return Add(Pose.Center, travel);
    }

    private Vector2d StepMove(Vector2d current, Vector2d desired, Fixed64 speed, MoveLocomotion2D tuning, Fixed64 deltaTime)
    {
        // Compare exact distances for the dot-product sign. A reversal can cross zero within one step.
        bool braking = Vector2d.CompareDistanceSquared(current, desired, current, -desired) > 0
            || Vector2d.CompareMagnitudeSquared(desired, current) < 0;
        Fixed64 rate = UsesGroundRates
            ? braking ? tuning.MaxGroundBraking : tuning.MaxGroundAcceleration
            : braking ? tuning.MaxAirBraking : tuning.MaxAirAcceleration;
        return ApproachVelocity(current, desired, speed, rate, deltaTime);
    }

    private static Vector2d ApproachVelocity(Vector2d current, Vector2d desired, Fixed64 speed, Fixed64 rate, Fixed64 deltaTime)
    {
        return LimitVelocity(Accelerate(current, desired, rate, deltaTime), speed);
    }

    private static Vector2d Accelerate(Vector2d current, Vector2d desired, Fixed64 rate, Fixed64 deltaTime)
    {
        // A positive rate must still accelerate or brake when rate * dt rounds to zero.
        Fixed64 change = FixedMath.Max(Fixed64.MinIncrement, Multiply(rate, deltaTime));
        if (!Vector2d.TrySubtract(desired, current, out var delta))
            throw new OverflowException("The requested velocity change is outside the representable plane.");
        return Add(current, LimitVelocity(delta, change));
    }

    internal Fixed64 PrepareGuideDistance(Vector2d delta, Fixed64 length, Fixed64 deltaTime)
    {
        var tuning = Locomotion.Move;
        if (!tuning.IsEnabled)
            return Fixed64.Zero;
        if (!tuning.IsGradual)
            return MoveDistance(deltaTime);

        // Certified stages use ground rates even across unsupported step bends. Project only along the leg.
        if (length == Fixed64.Zero)
            return Fixed64.Zero;
        Fixed64 limit = FixedMath.Min(Locomotion.Profile.Settings.MoveSpeed, length * _preparedInvDelta);
        Vector2d desired = ScaleStep(delta, length, limit);
        Vector2d current = Locomotion.MoveVelocity;
        if (Vector2d.CompareProjection(current, Vector2d.Zero, delta) <= 0)
            current = default;

        // Keep the vector between frames. Feeding the rounded projection back into the ramp
        // can erase every increment at low acceleration on diagonal legs.
        _preparedMove = ApproachVelocity(current, desired, limit, tuning.MaxGroundAcceleration, deltaTime);
        Fixed64 forward = Vector2d.Dot(_preparedMove, delta / length);
        return FixedMath.Min(MoveDistance(deltaTime), FixedMath.Max(Fixed64.MinIncrement, Multiply(forward, deltaTime)));
    }

    private Vector2d AcceptedMove(Vector2d target, Vector2d accepted)
    {
        // Complete acceptance preserves both components, including sub-step motion.
        if (target == accepted)
            return _preparedMove;

        Vector2d travel = target - PreparedCarry - Pose.Center;
        Vector2d resolved = accepted - Pose.Center - PreparedCarry;
        return new Vector2d(AcceptedComponent(_preparedMove.X, travel.X, resolved.X),
            AcceptedComponent(_preparedMove.Y, travel.Y, resolved.Y));
    }

    private static Fixed64 AcceptedComponent(Fixed64 speed, Fixed64 requested, Fixed64 accepted)
    {
        // Preserve velocity below one unit of representable travel. A clipped slope scales tangent speed
        // by accepted X, so vertical host corrections cannot become horizontal momentum.
        if (requested == accepted)
            return speed;
        if (requested == Fixed64.Zero || (requested < Fixed64.Zero) != (accepted < Fixed64.Zero))
            return Fixed64.Zero;
        if (accepted.Abs() >= requested.Abs())
            return speed;
        Fixed64.TryMultiplyDivide(speed, accepted, requested, out var clipped);
        return clipped;
    }

    private static Vector2d LimitVelocity(Vector2d velocity, Fixed64 limit)
    {
        // Only a vector that needs rescaling needs a square root.
        if (Vector2d.CompareMagnitudeSquared(velocity, new Vector2d(limit, Fixed64.Zero)) <= 0)
            return velocity;
        if (!velocity.TryGetMagnitudeCeiling(out var length))
            throw new OverflowException("The velocity magnitude is outside the representable plane.");
        return ScaleStep(velocity, length, limit);
    }

    internal static Vector2d LimitStep(Vector2d delta, Fixed64 length, Fixed64 distance) =>
        length <= distance ? delta : ScaleStep(delta, length, distance);

    private static Vector2d ScaleStep(Vector2d delta, Fixed64 length, Fixed64 distance)
    {
        // Length bounds both component magnitudes, so both scaled values fit.
        Fixed64.TryMultiplyDivide(delta.X, distance, length, out Fixed64 x);
        Fixed64.TryMultiplyDivide(delta.Y, distance, length, out Fixed64 y);
        Vector2d step = LimitRoundedStep(new Vector2d(x, y), distance);
        if (step == Vector2d.Zero && distance > Fixed64.Zero)
        {
            // A positive cap always admits one raw unit along the dominant component.
            Vector2d signs = Vector2d.Sign(delta);
            step = delta.X.Abs() >= delta.Y.Abs()
                ? new Vector2d(signs.X * Fixed64.MinIncrement, Fixed64.Zero)
                : new Vector2d(Fixed64.Zero, signs.Y * Fixed64.MinIncrement);
        }
        return step;
    }
}
