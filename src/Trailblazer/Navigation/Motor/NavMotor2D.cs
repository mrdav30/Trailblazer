//=======================================================================
// NavMotor2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <summary>Prepares native planar locomotion and commits host-accepted motion.</summary>
/// <remarks>
/// Use one motor per actor. The host resolves collisions and supplies fresh physical evidence.
/// When owned by a Navigator2D, inspect modules through <see cref="Handler"/> and use the controller
/// for frame operations, support refresh, profile replacement and restore.
/// </remarks>
public sealed partial class NavMotor2D
{
    private Fixed64 _preparedInvDelta;
    private Fixed64 _preparedVertical;
    private Fixed64 _preparedTransfer;
    private Vector2d _preparedFacing;
    private bool _preparedJump;
    private bool _preparedControlled;
    private bool _preparedSlide;

    internal Vector2d PreparedCarry { get; set; }

    private void BeginMotorStep(Fixed64 invDeltaTime)
    {
        _preparedInvDelta = invDeltaTime;
        _preparedFacing = Handler.Facing;
        PreparedCarry = Vector2d.Zero;
        _preparedTransfer = default;
        _preparedVertical = Handler.VerticalVelocity;
        _preparedJump = false;
        _preparedControlled = false;
        _preparedSlide = false;
        _preparedFlight = false;
        _preparedWater = false;
        _gripPrepared = false;
        _pendingMantle = false;
        _lostGrip = false;
        _horizontalDetach = false;
        _swimRequested = false;
        _preparedMove = default;
        // Cooldown advances before admission, even on certified steps and authored actions.
        _jump = default;
        if (Handler.Jump?.State.Cooldown is Fixed64 elapsed)
            _jump.Cooldown = JumpTiming.AdvanceCooldown(elapsed, _context.DeltaTime, Handler.Jump.CooldownTime);
    }

    private Fixed64 MoveDistance(Fixed64 deltaTime, TrekRate rate, bool controlled = false)
    {
        var profile = Handler.Profile;
        Fixed64 speed = TrekSpeed.Scale(profile.Settings.MoveSpeed, rate);
        if (controlled)
            speed *= profile.ControlledDescentControlMultiplier;
        return Multiply(speed, deltaTime);
    }

    private static Vector2d FacingIntent(in TrekRequest2D input, Vector2d target, Vector2d origin) =>
        input.Facing ?? input.Move ?? (target - origin);

    private NavigationPose2D PrepareTopDownTarget(Vector2d center, Vector2d intent, Fixed64 deltaTime)
    {
        Fixed64 rotation = Pose.RotationRadians;
        Fixed64 turnRate = Handler.Profile.Settings.TurnRateRadians;
        if (intent != Vector2d.Zero && turnRate > Fixed64.Zero)
        {
            Fixed64 angle = FixedMath.Atan2(intent.Y, intent.X);
            Fixed64 difference = new NavigationPose2D(default, angle - rotation).RotationRadians;
            Fixed64 limit = Multiply(turnRate, deltaTime);
            rotation += FixedMath.Clamp(difference, -limit, limit);
        }
        return new NavigationPose2D(center, rotation);
    }

    internal bool HasSlideSupport => CurrentState.Support is NavigationSupport2D support
        && Handler.VerticalVelocity <= Fixed64.Zero && support.Normal.Y > Fixed64.Zero
        && support.Normal.Y < _minimumSupportNormalDot && support.Normal.X != Fixed64.Zero;

    private NavigationPose2D PrepareSlide(in TrekRequest2D input, SlideLocomotion2D slide)
    {
        PrepareSideViewFacing(FacingIntent(input, Pose.Center, Pose.Center));
        var support = CurrentState.Support!.Value;
        var normal = support.Normal;
        Fixed64 direction = (Fixed64)normal.X.Sign();
        Fixed64 inputX = Handler.Move.IsEnabled && input.Rate != TrekRate.Stationary ? input.Move.GetValueOrDefault().X : Fixed64.Zero;
        Fixed64 speed = SlideSpeed.Downhill(slide.SlidingSpeed, slide.SpeedControl, direction * inputX, support.Friction);

        // A guide may have computed acceleration before its stage failed validation.
        _preparedMove = default;
        _preparedSlide = true;
        _preparedVertical = Multiply(speed, -normal.X.Abs());
        Fixed64 distance = Multiply(speed, _context.DeltaTime);
        var step = new Vector2d(direction * normal.Y, -normal.X.Abs()) * distance;
        return new NavigationPose2D(Add(Pose.Center, LimitVelocity(step, distance)), Fixed64.Zero);
    }

    private void PrepareSideViewFacing(Vector2d intent)
    {
        if (intent.X != Fixed64.Zero)
            _preparedFacing = intent.X < Fixed64.Zero ? -Vector2d.Right : Vector2d.Right;
    }

    private Vector2d PrepareSideViewCenter(Vector2d center, in TrekRequest2D input,
        Fixed64 deltaTime, bool guidedStagePrepared, bool controlled)
    {
        Vector2d previousCenter = Pose.Center;
        PrepareSideViewFacing(FacingIntent(input, center, Pose.Center));
        if (guidedStagePrepared)
        {
            _preparedVertical = Fixed64.Zero;
            return center;
        }

        _preparedJump = CanStartJump(input) && TryStageLaunch(deltaTime);
        if (!IsGrounded || _preparedJump)
            return PrepareAirborneCenter(center, input, controlled, deltaTime);

        NavigationSupport2D support = CurrentState.Support!.Value;
        // A flat floor already has the requested tangent, including on the step out of water.
        if (support.Normal == Vector2d.Forward)
            return new Vector2d(center.X, previousCenter.Y);

        // Preserve speed along the walkable tangent rather than adding energy on slopes.
        Fixed64 travel = center.X - previousCenter.X;
        return Add(previousCenter, new Vector2d(Multiply(travel, support.Normal.Y), Multiply(travel, -support.Normal.X)));
    }

    private Vector2d PrepareAirborneCenter(Vector2d center, in TrekRequest2D input, bool controlled, Fixed64 deltaTime)
    {
        // Air input and the jump impulse have their own caps and continuation.
        _preparedTransfer = Handler.Platform!.FramePlatformVelocity;
        if (_preparedTransfer != Fixed64.Zero)
            center = Add(center, new Vector2d(Multiply(_preparedTransfer, deltaTime), Fixed64.Zero));
        if (Handler.Jump is { UsesImpulse: true, IsEnabled: true } tuning)
            return PrepareImpulse(center, input, tuning, controlled, deltaTime);

        if (!_preparedJump)
        {
            var limit = Handler.Forces.Limit;
            _preparedVertical = StepVertical(controlled, Handler.Forces.Gravity, deltaTime, limit);
            if (!controlled)
                _preparedVertical = FallSpeed.Clamp(_preparedVertical, limit);
        }
        return Add(center, new Vector2d(Fixed64.Zero, Multiply(_preparedVertical, deltaTime)));
    }

    private Fixed64 StepVertical(bool controlled, Fixed64 gravity, Fixed64 deltaTime, Fixed64? limit)
    {
        if (controlled)
        {
            var profile = Handler.Profile;
            return ControlledDescent.Step(_preparedVertical, profile.ControlledDescentTerminalSpeed,
                profile.ControlledDescentDeceleration, deltaTime, gravity * deltaTime);
        }

        // A configured floor bounds even an unrepresentable downward result. Preserve fused rounding.
        if (limit.HasValue)
            return Fixed64.MultiplyAdd(-gravity, deltaTime, _preparedVertical);
        if (!Fixed64.TryMultiplyAdd(-gravity, deltaTime, _preparedVertical, out Fixed64 velocity))
            throw new OverflowException("The vertical motor speed is outside the representable plane.");
        return velocity;
    }

    internal Vector2d ApplyPreparedCarry(Vector2d center)
    {
        if (PreparedCarry == Vector2d.Zero)
            return center;

        // As in spatial Platform, use the sampled anchor and the prepared inverse step.
        // Check representability before submission. Carry already covers this frame.
        if (_preparedJump && Handler.Platform!.TransferOnJump)
            _preparedTransfer = Multiply(PreparedCarry.X, _preparedInvDelta);
        return Add(center, PreparedCarry);
    }

    private Fixed64 AcceptedTransfer(Fixed64 target, Fixed64 accepted, bool launched)
    {
        if (_preparedTransfer == Fixed64.Zero)
            return Fixed64.Zero;

        // A clipped launch cannot establish the anchor's full speed. A later jump
        // has no grounded anchor and ends the old contribution once accepted.
        if (IsGrounded)
            return launched && accepted == target ? _preparedTransfer : Fixed64.Zero;
        return launched ? Fixed64.Zero
            : MotionAcceptance.Component(_preparedTransfer, target - Pose.Center.X, accepted - Pose.Center.X);
    }

    private Fixed64 ResolveVertical(Fixed64 acceptedVerticalDisplacement, Fixed64 acceptedSpeed, bool actionFrame, bool acceptedTargetY)
    {
        if (Handler.Mode == NavigationMode2D.TopDown || actionFrame || _preparedFlight || _preparedWater)
            return Fixed64.Zero;

        // Without vertical carry the checked world speed is also the motor speed.
        if (PreparedCarry.Y != Fixed64.Zero)
        {
            if (!Fixed64.TrySubtract(acceptedVerticalDisplacement, PreparedCarry.Y, out Fixed64 voluntary))
                throw new OverflowException("The accepted motor displacement is outside the representable plane.");
            acceptedSpeed = Multiply(voluntary, _preparedInvDelta);
        }

        // On leaving a ramp, gravity resumes from only the accepted downhill component.
        if (_preparedSlide)
            return FixedMath.Clamp(acceptedSpeed, _preparedVertical, Fixed64.Zero);
        // A clipped ceiling must stop ascent; host slope corrections must not become jump energy.
        if (_preparedVertical > Fixed64.Zero)
            return FixedMath.Clamp(acceptedSpeed, Fixed64.Zero, _preparedVertical);
        return FallSpeed.Accept(_preparedVertical, acceptedSpeed, acceptedTargetY);
    }

    internal static Vector2d GetCarrierDisplacement(in NavigationCarrier2D carrier, in NavigationPose2D current)
    {
        if (current.Center == carrier.Pose.Center && current.RotationRadians == carrier.Pose.RotationRadians)
            return Vector2d.Zero;
        if (!Vector2d.TryGetRelativeOffset(current.Center, carrier.LocalAnchor, current.RotationRadians,
            carrier.Pose.Center, carrier.LocalAnchor, carrier.Pose.RotationRadians, out var carry))
            throw new OverflowException("The carrier displacement is outside the representable plane.");
        return carry;
    }

    private Vector2d Reconcile(Vector2d previousCenter, Vector2d acceptedCenter, bool actionFrame, bool acceptedTargetY,
        out Fixed64 motorVertical)
    {
        if (!Vector2d.TrySubtract(acceptedCenter, previousCenter, out Vector2d displacement)
            || !Fixed64.TryMultiplyAdd(displacement.X, _preparedInvDelta, Fixed64.Zero, out Fixed64 x)
            || !Fixed64.TryMultiplyAdd(displacement.Y, _preparedInvDelta, Fixed64.Zero, out Fixed64 y))
            throw new OverflowException("The accepted displacement or velocity is outside the representable plane.");

        motorVertical = ResolveVertical(displacement.Y, y, actionFrame, acceptedTargetY);
        return new Vector2d(x, y);
    }

    private static Vector2d LimitRoundedStep(Vector2d step, Fixed64 distance)
    {
        if (Vector2d.CompareMagnitudeSquared(step, new Vector2d(distance, Fixed64.Zero)) > 0)
        {
            // One final rounding can enlarge each component by at most half a raw unit.
            step -= Vector2d.Sign(step) * Fixed64.MinIncrement;
        }
        return step;
    }

    private static Fixed64 Multiply(Fixed64 value, Fixed64 factor)
    {
        if (!Fixed64.TryMultiplyAdd(value, factor, Fixed64.Zero, out Fixed64 result))
            throw new OverflowException("The motor target is outside the representable plane.");
        return result;
    }

    private static Vector2d Add(Vector2d left, Vector2d right)
    {
        if (!Vector2d.TryAdd(left, right, out Vector2d result))
            throw new OverflowException("The motor target is outside the representable plane.");
        return result;
    }
}
