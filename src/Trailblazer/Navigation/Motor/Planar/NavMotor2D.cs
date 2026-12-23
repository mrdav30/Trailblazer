//=======================================================================
// NavMotor2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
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
    private readonly TrailblazerWorldContext _context;
    internal TrailblazerWorldContext Context => _context;
    internal PlanarMotionFrame MotionFrame;
    private (object Clock, long Spawn, ulong WorldReset) _stateLifetime;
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
            ? NavigationMotorSettings2D.TopDown(Fixed64.One)
            : NavigationMotorSettings2D.SideView(Fixed64.One, (Fixed64)4));

        _context = context;
        _capabilities = capabilities;
        _minimumSupportNormalDot = threshold;
        _stateLifetime = CaptureLifetime();
        initialState.Validate(mode);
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

    private Fixed64 _speedMultiplier = Fixed64.One;

    /// <summary>Scales voluntary propulsion for this actor. Set a nonnegative factor between steps.</summary>
    /// <remarks>One restores the authored speed. Passive motion and authored action targets remain independent.</remarks>
    public Fixed64 SpeedMultiplier
    {
        get => _speedMultiplier;
        set
        {
            RequireIdleActor();
            ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero, nameof(value));
            // A new actor can receive an effect before its first frame.
            ResetIfLifetimeChanged(CaptureLifetime());
            _speedMultiplier = value;
        }
    }

    /// <summary>Voluntary heading before speed limiting, or zero outside a pending motion.</summary>
    /// <remarks>Use this for travel-facing. Passive displacement alone supplies no heading.</remarks>
    public Vector2d PreparedTravelHeading => HasPreparedMotion ? TravelHeading : default;

    /// <summary>Gets the horizontal facing required by a prepared climb or mantle, otherwise null.</summary>
    public Vector2d? PreparedGripFacing
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => HasPreparedMotion && GripPrepared ? PreparedFacing : null;
    }

    /// <summary>Gets this actor's committed movement notifications. Subscriptions stay with the live motor.</summary>
    public NavMotorEvents2D Events => _events ??= new();
    private NavMotorEvents2D? _events;

    /// <summary>Gets whether a host motion request is pending.</summary>
    public bool HasPreparedMotion => MotionFrame.Pending.HasValue;

    /// <summary>Prepares one absolute motion target in the current advanced fixed frame.</summary>
    /// <remarks>
    /// The motor holds its current rotation. The host resolves facing independently, using the
    /// request's facing intent and prepared travel heading if desired. Omitted Move is neutral.
    /// Optional carry is the sampled displacement of the attached carrier's anchor for this frame,
    /// in world units. Supply nonzero carry only while grounded on a carrier.
    /// Water control, climbing, admitted flight or disabled Platform ignores carry. Jump transfer uses only the horizontal component on later airborne frames.
    /// </remarks>
    public NavigationMotionRequest2D Simulate(in TrekRequest2D input, Vector2d carrierDisplacement = default)
    {
        var epoch = CaptureStandaloneFrame(input, carrierDisplacement);
        BeginStandaloneFrame(epoch);
        if (!TryPrepareManualMotion(input, out var target))
        {
            target = PrepareTarget(Pose.Center, input);
            PrepareStandaloneCarry(carrierDisplacement);
        }
        return SubmitStandaloneTarget(target);
    }

    internal void PrepareStandaloneCarry(Vector2d carrierDisplacement)
    {
        if (Handler.Platform is { IsEnabled: true })
            PreparedCarry = carrierDisplacement;
    }

    internal void ValidateBody(in NavigationAgentProfile2D profile, NavigationPose2D pose)
    {
        ChronicleGuard.ThrowIfArgument((Mode != profile.Mode) | (_capabilities != profile.Capabilities)
            | (_minimumSupportNormalDot != profile.MinimumSupportNormalDot), nameof(profile),
            "Use the same mode, capabilities and support policy for steering and movement.");
        ChronicleGuard.ThrowIfArgument((Pose.Center != pose.Center) | (Pose.RotationRadians != pose.RotationRadians),
            nameof(pose), "The motor and steering session must have the same accepted pose.");
    }

    internal NavigatorFrame CaptureStandaloneFrame(in TrekRequest2D input, Vector2d carrierDisplacement)
    {
        RequireStandalone();
        EnsureIdle();
        ValidateInput(input);
        var epoch = MotionFrame.CaptureNext(_context);
        ResetIfLifetimeChanged((epoch.Clock, epoch.Spawn, epoch.WorldReset));
        ChronicleGuard.ThrowIfArgument(carrierDisplacement != Vector2d.Zero
            && (!IsGrounded || CurrentState.Support!.Value.Carrier == null), nameof(carrierDisplacement));
        return epoch;
    }

    internal void BeginStandaloneFrame(in NavigatorFrame epoch)
    {
        MotionFrame.Epoch = epoch;
        BeginMotorStep(_context.InvDeltaTime);
    }

    internal NavigationMotionRequest2D SubmitStandaloneTarget(Vector2d target)
    {
        var request = new NavigationMotionRequest2D(MotionFrame.Epoch.Frame,
            new NavigationPose2D(ApplyPreparedCarry(target), Pose.RotationRadians));
        MotionFrame.Pending = request;
        return request;
    }

    /// <summary>Consumes the prepared request and publishes the host's accepted result for that frame.</summary>
    /// <remarks>
    /// Supply the accepted result for this motor's exact pending request. A rejected result consumes the request.
    /// Ordinary jumps spend an allowance only for accepted ascent beyond the motion remaining after gravity and carry.
    /// Advance the context before preparing another step.
    /// </remarks>
    public void LateSimulate(in NavigationMotionResult2D result)
    {
        RequireStandalone();
        CommitStandalone(result, default);
    }

    private void CommitStandalone(in NavigationMotionResult2D result, Fixed64 facingSign)
    {
        EnsureAvailable();
        var request = MotionFrame.Consume();
        MotionFrame.Epoch.Validate(_context);
        var velocity = Reconcile(result, request.Target.Center.Y, actionFrame: false, out var motorVertical);
        if (facingSign != Fixed64.Zero && !GripPrepared)
            PreparedFacing = new Vector2d(facingSign, Fixed64.Zero);
        PublishMotion(request.Target.Center, result, velocity, motorVertical, out var notifications);
        Dispatch(notifications);
    }

    /// <summary>Commits an upright side-view result with the host's accepted horizontal facing.</summary>
    /// <remarks>Omit facing to retain the prior sign. A prepared grip supplies its own sign.</remarks>
    public void LateSimulate(in NavigationMotionResult2D result, Vector2d acceptedFacing)
    {
        RequireStandalone();
        ChronicleGuard.ThrowIfArgument(Mode != NavigationMode2D.SideView, nameof(acceptedFacing));
        CommitStandalone(result, NavigationPose2D.HorizontalSign(acceptedFacing));
    }

    /// <summary>Discards pending motion while preserving the last accepted state and the one-prepare-per-frame limit.</summary>
    public void AbortFrameMotion()
    {
        RequireStandalone();
        EnsureNotRecording();
        DiscardMotion();
    }

    private void DiscardMotion() => MotionFrame.Pending = null;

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
        result.ValidateRefresh(Mode, Pose);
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
        DiscardMotion();
        Velocity = default;
        _speedMultiplier = Fixed64.One;
        Handler.ResetMotion();
        CurrentState.Reset(Mode);
    }

    private (object Clock, long Spawn, ulong WorldReset) CaptureLifetime() =>
        (_context.ClockLifetime, _context.World.SpawnToken, _context.WorldResetCount);

    private void ResetIfLifetimeChanged((object Clock, long Spawn, ulong WorldReset) lifetime)
    {
        if (ReferenceEquals(_stateLifetime.Clock, lifetime.Clock)
            && _stateLifetime.Spawn == lifetime.Spawn && _stateLifetime.WorldReset == lifetime.WorldReset)
            return;
        ResetState();
        _stateLifetime = lifetime;
    }

    private void RequireStandalone() =>
        ChronicleGuard.ThrowIfTrue(NavigatorOwned | _navigatorBusy,
            message: "Use an idle standalone motor outside controller or guided movement preparation.");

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
