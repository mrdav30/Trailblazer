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

    private Fixed64 SpeedLimit(MoveLocomotion2D tuning, TrekRate rate)
    {
        Fixed64 speed = TrekSpeed.Scale(Handler.Profile.Settings.MoveSpeed, rate);
        return UsesGroundRates ? speed : FixedMath.Min(speed, tuning.MaxAirSpeed ?? speed);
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

        Fixed64 speed = SpeedLimit(tuning, input.Rate);
        if (controlled)
            speed *= Handler.Profile.ControlledDescentControlMultiplier;
        Vector2d desired = LimitRoundedStep(input.Move.GetValueOrDefault() * speed, speed);
        Vector2d current = Handler.MoveVelocity;
        if (Mode == NavigationMode2D.SideView)
            current.Y = Fixed64.Zero;

        _preparedMove = StepMove(current, desired, speed, tuning, deltaTime);
        return BoundedMoveTarget(speed, deltaTime);
    }

    // Snapshot continuation requires a representable vector length, even when each axis fits.
    private static bool FitsVelocity(Vector2d velocity) =>
        Vector2d.CompareMagnitudeSquared(velocity, new Vector2d(Fixed64.MaxValue, default)) <= 0;

    private NavigationPose2D SteerTopDown(Vector2d current, Vector2d desired, Vector2d facing, Fixed64 speed,
        Fixed64 acceleration, Fixed64 delta)
    {
        desired = LimitRoundedStep(desired, speed);
        _preparedMove = desired;
        if (current != desired)
        {
            // A fast entry or retune can leave a swimmer above the new target speed.
            // Bound rounding by the incoming speed while acceleration brakes toward the target.
            if (_preparedWater && Vector2d.CompareMagnitudeSquared(current, new Vector2d(speed, default)) > 0)
                speed = VelocityLength(current);
            _preparedMove = Accelerate(current, desired, acceleration, delta, speed);
        }
        return PrepareTopDownTarget(BoundedMoveTarget(speed, delta), facing, delta);
    }

    private NavigationPose2D SteerSideView(Vector2d facing, Fixed64 delta)
    {
        if (!FitsVelocity(_preparedMove))
            throw new OverflowException("The requested velocity is outside the representable plane.");
        var step = new Vector2d(Multiply(_preparedMove.X, delta), Multiply(_preparedMove.Y, delta));
        PrepareSideViewFacing(facing);
        return new NavigationPose2D(Add(Pose.Center, step), Fixed64.Zero);
    }

    private Vector2d BoundedMoveTarget(Fixed64 speed, Fixed64 deltaTime)
    {
        var travel = LimitRoundedStep(_preparedMove * deltaTime, Multiply(speed, deltaTime));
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

    internal Fixed64 PrepareGuideDistance(Vector2d delta, Fixed64 length, Fixed64 deltaTime, TrekRate rate)
    {
        var tuning = Handler.Move;
        if (!tuning.IsEnabled)
            return Fixed64.Zero;
        var speed = TrekSpeed.Scale(Handler.Profile.Settings.MoveSpeed, rate);
        var distance = Multiply(speed, deltaTime);
        if (!tuning.IsGradual)
            return distance;

        // Certified stages use ground rates even across unsupported step bends. Project only along the leg.
        if (length == Fixed64.Zero)
            return Fixed64.Zero;
        Fixed64 limit = FixedMath.Min(speed, length * _preparedInvDelta);
        Vector2d desired = ScaleStep(delta, length, limit);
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

    private static Vector2d LimitVelocity(Vector2d velocity, Fixed64 limit)
    {
        // Only a vector that needs rescaling needs a square root.
        if (Vector2d.CompareMagnitudeSquared(velocity, new Vector2d(limit, Fixed64.Zero)) <= 0)
            return velocity;
        return ScaleVelocity(velocity, limit);
    }

    private static Vector2d ScaleVelocity(Vector2d velocity, Fixed64 limit) =>
        ScaleStep(velocity, VelocityLength(velocity), limit);

    private static Fixed64 VelocityLength(Vector2d velocity) =>
        velocity.TryGetMagnitudeCeiling(out var length) ? length
            : throw new OverflowException("The velocity magnitude is outside the representable plane.");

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
