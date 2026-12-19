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

/// <content>Owns the planar motor frame transaction and accepted state.</content>
public sealed partial class NavMotor2D
{
    private readonly TrailblazerWorldContext _context;
    private (object? Clock, long Frame, long Spawn, ulong WorldReset) _preparedEpoch;
    private (object Clock, long Spawn, ulong WorldReset) _stateLifetime;
    private NavigationMotionRequest2D? _pending;
    private Fixed64 _minimumSupportNormalDot;
    private TraversalCapability _capabilities;
    private bool _recording;
    internal bool NavigatorOwned { get; set; }
    private bool _navigatorBusy;
    internal bool NavigatorBusy
    {
        get => _navigatorBusy || _events?.IsDispatching == true;
        set => _navigatorBusy = value;
    }

    /// <summary>Creates a context-bound motor at a host-accepted pose.</summary>
    /// <remarks>Top-down uses in-plane rotation and no support. Side-view stays upright and uses the supplied support.</remarks>
    public NavMotor2D(TrailblazerWorldContext context, NavigationMode2D mode, NavigationMotionResult2D initialState,
        LocomotionProfile2D? profile = null, TraversalCapability capabilities = TraversalCapability.Jump,
        Fixed64? minimumSupportNormalDot = null)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        ChronicleGuard.ThrowIfArgument(mode is not NavigationMode2D.TopDown and not NavigationMode2D.SideView, nameof(mode));
        ChronicleGuard.ThrowIfArgument((capabilities & ~NavigationCell.KnownCapabilities) != 0, nameof(capabilities));
        var threshold = minimumSupportNormalDot ?? (mode == NavigationMode2D.SideView ? Fixed64.Half : Fixed64.Zero);
        ChronicleGuard.ThrowIfArgument(mode == NavigationMode2D.SideView
            ? threshold <= Fixed64.Zero || threshold > Fixed64.One : threshold != Fixed64.Zero, nameof(minimumSupportNormalDot));
        var tuning = profile ?? new LocomotionProfile2D(mode == NavigationMode2D.TopDown
            ? NavigationMotorSettings2D.TopDown(Fixed64.One, Fixed64.One)
            : NavigationMotorSettings2D.SideView(Fixed64.One, (Fixed64)4));

        _context = context;
        _capabilities = capabilities;
        _minimumSupportNormalDot = threshold;
        _stateLifetime = CaptureLifetime();
        ValidateMotionResult(initialState, mode);
        Handler = new LocomotionHandler2D(this, mode, tuning, context.Forces);
        Pose = initialState.Accepted;
        SampleWater(initialState, default, advance: false);
        _waterFrame = _context.FrameCount;
        RefreshGrounding(initialState);
    }

    /// <summary>Gets the planar mode selected at construction.</summary>
    public NavigationMode2D Mode => Handler.Mode;

    /// <summary>Gets the most recently accepted pose.</summary>
    public NavigationPose2D Pose { get; private set; }

    /// <summary>Gets velocity derived from accepted displacement and the prepared timestep.</summary>
    public Vector2d Velocity { get; private set; }

    /// <summary>Gets accepted top-down rotation or the committed logical side-view facing.</summary>
    public Vector2d Facing => Mode == NavigationMode2D.SideView ? Handler.Facing
        : Vector2d.Rotate(Vector2d.Right, Pose.RotationRadians);

    /// <summary>Gets this motor's current and previous physical observations, independent of route progress.</summary>
    public TransitState2D CurrentState { get; } = new();

    /// <summary>Gets whether the actor is grounded on usable side-view support.</summary>
    public bool IsGrounded => CurrentState.IsGrounded;

    /// <summary>Gets whether the current and previous physical media are both known and differ.</summary>
    public bool StateChanged => TransitMedium.Changed(CurrentState.Medium, CurrentState.PreviousMedium);

    /// <summary>Gets whether the actor has a support witness outside liquid.</summary>
    public bool IsOnSolid => CurrentState.Medium == TraversalMedium.Solid;

    /// <summary>Gets whether the last accepted step started with a support witness outside liquid.</summary>
    public bool WasOnSolid => CurrentState.PreviousMedium == TraversalMedium.Solid;

    /// <summary>Gets whether the actor has a completed side-view support miss outside liquid.</summary>
    public bool IsInGas => CurrentState.Medium == TraversalMedium.Gas;

    /// <summary>Gets whether the last accepted step started with a completed side-view support miss outside liquid.</summary>
    public bool WasInGas => CurrentState.PreviousMedium == TraversalMedium.Gas;

    /// <summary>Gets whether the actor has wet contact even without Water installed.</summary>
    public bool IsInLiquid => CurrentState.Medium == TraversalMedium.Liquid;

    /// <summary>Gets whether the last accepted step started with wet contact even without Water installed.</summary>
    public bool WasInLiquid => CurrentState.PreviousMedium == TraversalMedium.Liquid;

    /// <summary>Gets this actor's profile and committed locomotion state.</summary>
    public LocomotionHandler2D Handler { get; }

    /// <summary>Gets this actor's committed movement notifications. Subscriptions stay with the live motor.</summary>
    public NavMotorEvents2D Events => _events ??= new();
    private NavMotorEvents2D? _events;

    /// <summary>Gets whether a host motion request is pending.</summary>
    public bool HasPreparedMotion => _pending.HasValue;

    /// <summary>Prepares one absolute motion target in the current advanced fixed frame.</summary>
    /// <remarks>
    /// Omitted Move is neutral. The optional carry is the already-sampled displacement of the attached carrier's
    /// anchor for this frame, in world units. Supply nonzero carry only while grounded on a carrier.
    /// Water control, climbing, admitted flight or disabled Platform ignores carry. Jump transfer uses only the horizontal component on later airborne frames.
    /// </remarks>
    public NavigationMotionRequest2D PrepareFrameMotion(in TrekRequest2D input, Vector2d carrierDisplacement = default)
    {
        RequireStandalone();
        EnsureIdle();
        ValidateInput(input);
        var epoch = CaptureUnpreparedFrame();
        ChronicleGuard.ThrowIfArgument(carrierDisplacement != Vector2d.Zero
            && (!IsGrounded || CurrentState.Support!.Value.Carrier == null), nameof(carrierDisplacement));
        BeginFrame(epoch);
        if (!TryPrepareManualMotion(input, out var target))
        {
            target = PrepareTarget(Pose.Center, input);
            if (Handler.Platform is { IsEnabled: true })
                PreparedCarry = carrierDisplacement;
        }
        var request = CreateRequest(new NavigationPose2D(ApplyPreparedCarry(target.Center), target.RotationRadians));
        _pending = request;
        return request;
    }

    /// <summary>Consumes the prepared request and publishes the host's accepted result for that frame.</summary>
    /// <remarks>
    /// Supply the accepted result for this motor's exact pending request. A rejected result consumes the request.
    /// Ordinary jumps spend an allowance only for accepted ascent beyond the motion remaining after gravity and carry.
    /// Advance the context before preparing another step.
    /// </remarks>
    public void CommitFrameMotion(in NavigationMotionResult2D result)
    {
        RequireStandalone();
        EnsureAvailable();
        var request = ConsumeRequest();
        ValidatePreparedFrame();
        var velocity = Reconcile(result, request.Target.Center.Y, actionFrame: false, out var motorVertical);
        PublishMotion(request.Target.Center, result, velocity, motorVertical, out var notifications);
        Dispatch(notifications);
    }

    /// <summary>Discards pending motion while preserving the last accepted state and the one-prepare-per-frame limit.</summary>
    public void AbortFrameMotion()
    {
        RequireStandalone();
        EnsureNotRecording();
        _pending = null;
    }

    /// <summary>Changes locomotion tuning for future frames after the context's late step.</summary>
    public void SetLocomotionProfile(LocomotionProfile2D profile)
    {
        RequireStandalone();
        ReplaceProfile(profile);
    }

    internal void ReplaceProfile(LocomotionProfile2D profile)
    {
        RequireClosedFrame();
        var active = Handler.ActiveControl;
        Handler.ApplyProfile(profile);
        Dispatch(Handler.LostControl(active));
    }

    internal void RequireIdleActor()
    {
        EnsureIdle();
        LocomotionProfileLifecycle.RequireClosedFrame(NavigatorBusy);
    }

    internal void RequireClosedFrame()
    {
        EnsureAvailable();
        LocomotionProfileLifecycle.RequireClosedFrame(_context.IsFixedFrameOpen || HasPreparedMotion || NavigatorBusy);
    }

    /// <summary>Refreshes support and water contact at the current pose without advancing breath time.</summary>
    public void RefreshSupport(in NavigationMotionResult2D result)
    {
        RequireStandalone();
        RefreshContact(result);
    }

    internal void RefreshContact(in NavigationMotionResult2D result)
    {
        EnsureIdle();
        ValidateMotionResult(result, Mode);
        ChronicleGuard.ThrowIfArgument(result.Accepted.Center != Pose.Center
            || result.Accepted.RotationRadians != Pose.RotationRadians, nameof(result),
            "Support refresh must sample the motor's accepted pose.");
        ResetIfLifetimeChanged(CaptureLifetime());
        SampleWater(result, Velocity, advance: false);
        _waterFrame = _context.FrameCount;
        RefreshGrounding(result);
    }

    private void RefreshGrounding(in NavigationMotionResult2D result)
    {
        bool grounded = CanGround(result, Handler.VerticalVelocity);
        CurrentState.Refresh(result, Handler.RefreshSupport(grounded));
    }

    private bool CanGround(in NavigationMotionResult2D result, Fixed64 verticalVelocity) =>
        result.Condition.HasWalkableSupport(_minimumSupportNormalDot) && verticalVelocity <= Fixed64.Zero;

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

    internal Vector2d Reconcile(in NavigationMotionResult2D result, Fixed64 targetY, bool actionFrame, out Fixed64 motorVertical)
    {
        ValidateMotionResult(result, Mode);
        return Reconcile(Pose.Center, result.Accepted.Center, actionFrame, result.Accepted.Center.Y == targetY, out motorVertical);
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

    internal void ReplaceBodyPolicy(NavigationPose2D pose, TraversalCapability capabilities, Fixed64 minimumSupportNormalDot)
    {
        Pose = pose;
        Handler.Climb?.ClearState();
        if ((capabilities & TraversalCapability.Fly) == 0)
            Handler.Fly?.ClearState();
        if (Handler.Water is { } water)
            water.State = new WaterState2D { Timer = water.UnderwaterTimer };
        _capabilities = capabilities;
        _minimumSupportNormalDot = minimumSupportNormalDot;
    }

    private void RestoreMotion(NavigationPose2D pose, Vector2d velocity, in LocomotionProfile2D modules, Vector2d facing,
        Fixed64 verticalVelocity, int jumpCount,
        (int Id, NavigationPose2D Pose, Vector2d Anchor)? carrier)
    {
        _stateLifetime = CaptureLifetime();
        Pose = pose;
        Velocity = velocity;
        Handler.Move.Restore(modules.Move);
        Handler.Jump?.Restore(modules.Jump!);
        Handler.Fall?.Restore(modules.Fall!);
        Handler.Platform?.Restore(modules.Platform!);
        Handler.Slide?.Restore(modules.Slide!);
        Handler.Fly?.Restore(modules.Fly!);
        Handler.Water?.Restore(modules.Water!);
        Handler.Climb?.Restore(modules.Climb!);
        Handler.RestoreMotion(facing, verticalVelocity, jumpCount);
        CurrentState.Reset(Mode, carrier);
    }

    internal void ResetState()
    {
        _pending = null;
        Velocity = default;
        Handler.ResetMotion();
        CurrentState.Reset(Mode);
    }

    private (object Clock, long Spawn, ulong WorldReset) CaptureLifetime() =>
        (_context.ClockLifetime, _context.World.SpawnToken, _context.WorldResetCount);

    private void ResetIfLifetimeChanged((object Clock, long Spawn, ulong WorldReset) lifetime)
    {
        if (!_stateLifetime.Equals(lifetime))
            ResetState();
        _stateLifetime = lifetime;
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

    private void RequireStandalone() =>
        ChronicleGuard.ThrowIfTrue(NavigatorOwned, message: "Use the owning Navigator2D for this operation.");

    private void EnsureIdle()
    {
        EnsureAvailable();
        ChronicleGuard.ThrowIfTrue(HasPreparedMotion, message: "Commit or abort the prepared motion before starting another operation.");
    }

    private void EnsureAvailable()
    {
        EnsureNotRecording();
        TrailblazerWorldContext.ThrowIfUnusable(_context);
    }

    internal void Dispatch(in MotorNotifications notifications)
    {
        if (notifications.Signals != MotorSignal.None)
            _events?.Dispatch(notifications, Handler.Climb?.Sample ?? default);
    }

    private void EnsureNotRecording()
    {
        _events?.RequireIdle();
        ChronicleGuard.ThrowIfTrue(_recording || _resolvingClimb, message: "The motor is recording, loading or sampling a climb.");
    }
}
