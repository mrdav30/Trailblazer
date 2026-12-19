//=======================================================================
// NavMotor2D.Frame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <content>Stages a fixed frame, reconciles the accepted displacement and publishes committed motion.</content>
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

    internal (object Clock, long Frame, long Spawn, ulong WorldReset) CaptureFrame() =>
        (_context.ClockLifetime, _context.FrameCount, _context.World.SpawnToken, _context.WorldResetCount);

    internal bool IsCurrentFrame((object? Clock, long Frame, long Spawn, ulong WorldReset) epoch) =>
        !_context.IsDisposed && epoch.Spawn == _context.World.SpawnToken && ReferenceEquals(epoch.Clock, _context.ClockLifetime)
        && epoch.Frame == _context.FrameCount && epoch.WorldReset == _context.WorldResetCount;

    internal void BeginFrame() => BeginFrame(CaptureUnpreparedFrame());

    private (object Clock, long Frame, long Spawn, ulong WorldReset) CaptureUnpreparedFrame()
    {
        var epoch = CaptureFrame();
        ChronicleGuard.ThrowIfTrue(epoch.Frame == 0
            || (ReferenceEquals(_preparedEpoch.Clock, epoch.Clock) && _preparedEpoch.Frame == epoch.Frame),
            message: "Prepare once after advancing the context frame.");
        ResetIfLifetimeChanged((epoch.Clock, epoch.Spawn, epoch.WorldReset));
        return epoch;
    }

    private void BeginFrame((object Clock, long Frame, long Spawn, ulong WorldReset) epoch)
    {
        _preparedEpoch = epoch;
        BeginMotorStep(_context.InvDeltaTime);
    }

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

    internal void ValidatePreparedFrame() =>
        ChronicleGuard.ThrowIfTrue(!IsCurrentFrame(_preparedEpoch),
            message: "The prepared motion belongs to a different frame or lifetime.");

    internal NavigationMotionRequest2D CreateRequest(NavigationPose2D target)
    {
        ValidatePreparedFrame();
        return new NavigationMotionRequest2D(_preparedEpoch.Frame, target);
    }

    internal void MarkSubmitted(in NavigationMotionRequest2D request)
    {
        ValidatePreparedFrame();
        _pending = request;
    }

    internal NavigationMotionRequest2D ConsumeRequest()
    {
        if (_pending is not NavigationMotionRequest2D request)
            throw new InvalidOperationException("No motion is prepared for commit.");
        _pending = null;
        return request;
    }

    internal NavigationPose2D PrepareTarget(Vector2d center, in TrekRequest2D input,
        bool guidedStagePrepared = false, bool hasGuidance = false)
    {
        if (!guidedStagePrepared && Handler.Slide is { IsEnabled: true } slide && HasSlideSupport)
            return PrepareSlide(input, slide);

        // Grounding clears vertical velocity. Only a committed fall can affect either axis this frame.
        bool controlled = input.ControlledDescentRequested && Handler.VerticalVelocity < Fixed64.Zero
            && Handler.Profile.ControlledDescentEnabled;
        _preparedControlled = controlled;
        Fixed64 deltaTime = _context.DeltaTime;
        var tuning = Handler.Move;
        if (!tuning.IsEnabled)
            center = Pose.Center;
        else if (tuning.IsGradual)
            center = PrepareMove(center, input, controlled, hasGuidance, tuning, deltaTime);
        else if (input.Move is Vector2d move)
        {
            Fixed64 distance = MoveDistance(deltaTime, input.Rate, controlled);
            center = Add(Pose.Center, LimitRoundedStep(move * distance, distance));
        }

        return Mode == NavigationMode2D.TopDown
            ? PrepareTopDownTarget(center, FacingIntent(input, center, Pose.Center), deltaTime)
            : new NavigationPose2D(PrepareSideViewCenter(center, input, deltaTime, guidedStagePrepared, controlled), Fixed64.Zero);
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

    internal Vector2d Reconcile(in NavigationMotionResult2D result, Fixed64 targetY, bool actionFrame, out Fixed64 motorVertical)
    {
        ValidateMotionResult(result, Mode);
        return Reconcile(Pose.Center, result.Accepted.Center, actionFrame, result.Accepted.Center.Y == targetY, out motorVertical);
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

    internal void PublishMotion(Vector2d target, in NavigationMotionResult2D result, Vector2d velocity,
        Fixed64 motorVertical, out MotorNotifications notifications)
    {
        var active = _events == null ? MotorSignal.None : Handler.ActiveControl;
        bool wasMantling = _events != null && Handler.Climb?.IsMantling == true;
        bool hadJump = Handler.JumpCount > 0;
        var fallStart = Handler.Fall?.Start;
        bool steering = _preparedFlight || _preparedWater;
        var retained = steering ? AcceptedMove(target, result.Accepted.Center) : velocity;
        if (_preparedWater && _preparedJump)
            ReconcileBreach(result, ref retained);
        SampleWater(result, _preparedWater ? retained : velocity, advance: true);
        if (Handler.Climb is { } climb)
            CommitClimb(climb, target, result, motorVertical);
        if (Handler.Fly is { } fly)
            fly.Velocity = _preparedFlight ? retained : null;
        if (Handler.Move.IsGradual)
            Handler.Move.Velocity = steering ? default : AcceptedMove(target, result.Accepted.Center);
        if (steering && Mode == NavigationMode2D.SideView)
            motorVertical = retained.Y;
        if (_preparedJump && !_horizontalDetach && !_preparedWater)
            _preparedJump = JumpAllowance.AcceptsAscent(result.Accepted.Center.Y - Pose.Center.Y - PreparedCarry.Y,
                _launch.BaseTravel);
        if (Handler.Jump is { UsesImpulse: true, IsEnabled: true })
            CommitImpulse(target, result.Accepted.Center, motorVertical);
        bool launched = _preparedJump && (motorVertical > Fixed64.Zero || _horizontalDetach);
        if (Mode == NavigationMode2D.SideView)
        {
            Handler.Fall!.Controlled = _preparedControlled && motorVertical < Fixed64.Zero;
            Handler.Platform!.Velocity = AcceptedTransfer(target.X, result.Accepted.Center.X, launched);
        }
        Pose = result.Accepted;
        Velocity = velocity;
        _waterFrame = _preparedEpoch.Frame;
        bool grounded = Handler.Commit(motorVertical, CanGround(result, motorVertical), _preparedFacing, launched);
        CurrentState.Advance(result, grounded);
        notifications = default;
        if (_events != null)
            CollectNotifications(active, wasMantling, hadJump, fallStart, launched, ref notifications);
    }

    internal void ValidateInput(in TrekRequest2D input)
    {
        ChronicleGuard.ThrowIfArgument(input.Move is Vector2d move && OutsideUnitDisk(move), nameof(input));
        if (input.FlightDirection is Vector2d flight)
            ValidateSteeringDirection(flight);
        if (input.SwimDirection is Vector2d swim)
            ValidateSteeringDirection(swim);
        ChronicleGuard.ThrowIfArgument(input.Facing == Vector2d.Zero, nameof(input));
        if (Mode == NavigationMode2D.SideView)
            ChronicleGuard.ThrowIfArgument(input.Move is Vector2d direction && direction.Y != Fixed64.Zero
                || input.Facing is Vector2d facing && facing.Y != Fixed64.Zero, nameof(input));
    }

    private static void ValidateMotionResult(in NavigationMotionResult2D result, NavigationMode2D mode)
    {
        ChronicleGuard.ThrowIfArgument(mode == NavigationMode2D.TopDown
            ? result.Condition.SupportStatus != NavigationSupportStatus.NotApplicable
            : result.Condition.SupportStatus == NavigationSupportStatus.NotApplicable || result.Accepted.RotationRadians != Fixed64.Zero,
            nameof(result));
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
