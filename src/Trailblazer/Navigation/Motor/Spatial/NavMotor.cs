//=======================================================================
// NavMotor.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using Chronicler.Timing;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Controls character movement using an acceleration-based approach in a deterministic, lockstep simulation.
/// </summary>
/// <remarks>
/// This controller processes movement requests, applies forces such as gravity and platform adjustments,
/// and finalizes traversal states for consistent movement across frames.
/// When owned by a Navigator, use that controller for frame motion, contact changes and restore.
/// Profiles and modules can still be configured outside traversal.
/// </remarks>
[Serializable]
public partial class NavMotor : IRecordable
{
    #region Fields

    /// <summary>
    /// Manages locomotion states and behaviors.
    /// </summary>
    private LocomotionHandler _handler;

    private bool _isInitialized;

    internal bool NavigatorOwned { get; set; }
    internal bool NavigatorBusy { get; set; }

    private TrailblazerWorldContext? _context;

    /// <summary>Gets this actor's movement observers. A new activation starts without subscriptions.</summary>
    public NavMotorEvents Events => _events ??= new();

    [NonSerialized] private NavMotorEvents? _events;
    internal bool NotifyingCell { get; set; }
    internal bool IsDispatching => NotifyingCell || _events?.IsDispatching == true;

    /// <summary>
    /// Gets this motor's live view of accepted physical contact and its history.
    /// </summary>
    /// <remarks>
    /// This is set on <see cref="OnInitialize"/>, can be explicitly synchronized before traversal
    /// through <see cref="SyncTraversalState(TrekCondition, bool)"/>, and is refreshed at the end of
    /// the frame in <see cref="LateSimulate"/>.
    /// </remarks>
    public TransitState CurrentState { get; } = new();

    /// <summary>
    /// Indicates whether a traversal has started for the current frame and still requires finalization or abort.
    /// </summary>
    public bool TraversalInProgress
    {
        get => _handler.TraversalInProgress;
        private set => _handler.TraversalInProgress = value;
    }

    /// <summary>
    /// Gets a value indicating whether the object has been initialized.
    /// </summary>
    public bool IsInitialized => _isInitialized;

    /// <inheritdoc cref="_handler"/>
    public LocomotionHandler Handler => _handler;

    private Fixed64 _speedMultiplier = Fixed64.One;

    /// <summary>Scales voluntary propulsion for this actor. Set a nonnegative factor between steps.</summary>
    /// <remarks>One restores the authored speed. Passive motion and authored action targets remain independent.</remarks>
    public Fixed64 SpeedMultiplier
    {
        get => _speedMultiplier;
        set
        {
            Handler.RequireIdleActor();
            ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero, nameof(value));
            _speedMultiplier = value;
        }
    }

    /// <inheritdoc cref="PlatformLocomotion"/>
    internal PlatformLocomotion PlatformModule => Handler.Platform;

    /// <inheritdoc cref="JumpLocomotion"/>
    internal JumpLocomotion? JumpModule => Handler.Jump;

    /// <inheritdoc cref="SlideLocomotion"/>
    internal SlideLocomotion? SlideModule => Handler.Slide;

    /// <inheritdoc cref="WaterLocomotion"/>
    internal WaterLocomotion? WaterModule => Handler.Water;

    /// <inheritdoc cref="FlyLocomotion"/>
    internal FlyLocomotion? FlyModule => Handler.Fly;

    /// <inheritdoc cref="ClimbLocomotion"/>
    internal ClimbLocomotion? ClimbModule => Handler.Climb;

    #region Cache

    /// <summary>
    /// Stores the slope angle for the current frame based on <see cref="TrekRequest.Direction"/>.
    /// </summary>
    public Fixed64 FrameSlopeAngle { get; private set; }

    /// <summary>
    /// Accumulates forces applied during the traversal phase before they are committed.
    /// </summary>
    private Vector3d _forceOutput;

    // A host may discard pending motion, but a callback cannot close the frame under its caller.
    private bool _executingTraversal;

    /// <summary>
    /// Records the simulation frame that opened the current traversal so stale traversal usage can be detected.
    /// </summary>
    private NavigatorFrame _pendingTraversal;

    #endregion

    #region State Status

    /// <summary>
    /// Indicates if the traversal medium has changed since the last frame.
    /// </summary>
    public bool StateChanged => TransitMedium.Changed(CurrentState.Medium, CurrentState.PreviousMedium);

    /// <summary>
    /// Determines if the object is currently on the ground.
    /// </summary>
    public bool IsOnSolid => CurrentState.Medium == TraversalMedium.Solid;

    /// <summary>
    /// Determines if the object was on the ground in the previous frame.
    /// </summary>
    public bool WasOnSolid => CurrentState.PreviousMedium == TraversalMedium.Solid;

    /// <summary>
    /// Determines if the object is currently in the air.
    /// </summary>
    public bool IsInGas => CurrentState.Medium == TraversalMedium.Gas;

    /// <summary>
    /// Determines if the object was in the air in the previous frame.
    /// </summary>
    public bool WasInGas => CurrentState.PreviousMedium == TraversalMedium.Gas;

    /// <summary>
    /// Determines if the object is currently in water.
    /// </summary>
    public bool IsInLiquid => CurrentState.Medium == TraversalMedium.Liquid;

    /// <summary>
    /// Determines if the object was in water in the previous frame.
    /// </summary>
    public bool WasInLiquid => CurrentState.PreviousMedium == TraversalMedium.Liquid;

    private Fixed64 MaximumWalkableAngle => MoveLocomotion.GetMaximumWalkableAngle(Handler.Move.SlopeLimit);

    /// <summary>Checks whether the supplied angle exceeds the active Move cutoff on Solid.</summary>
    /// <param name="angle">Inclination in degrees. Uphill and downhill use the same magnitude.</param>
    /// <remarks>Flat ground stays walkable at a zero limit. The cutoff itself is walkable.</remarks>
    public bool IsTooSteep(Fixed64 angle)
    {
        if (!IsOnSolid || angle == Fixed64.Zero) return false;

        return FixedMath.Abs(angle) > MaximumWalkableAngle;
    }

    /// <summary>Gets whether the actor is using walkable solid support under the active Move slope limit.</summary>
    /// <remarks>A floor beneath water or a held grip can supply ground evidence without grounding the actor.</remarks>
    public bool IsGrounded => !IsClimbing && HasWalkableSupport;

    internal bool HasWalkableSupport =>
        IsOnSolid && CurrentState.SurfaceNormal.Y > Fixed64.Zero && !IsTooSteep(CurrentState.SlopeAngle);

    /// <summary>Checks whether the supplied angle is in the walkable slope-speed range on Solid.</summary>
    /// <param name="angle">Inclination in degrees. Uphill and downhill use the same magnitude.</param>
    /// <remarks>The magnitude must exceed one degree and stay at or below
    /// <see cref="MoveLocomotion.GetMaximumWalkableAngle"/> for the active Move limit.
    /// Use <see cref="IsGrounded"/> to check the actor's actual support, including flat ground.</remarks>
    public bool IsOnSlope(Fixed64 angle)
    {
        if (!IsOnSolid) return false;

        var magnitude = FixedMath.Abs(angle);
        return magnitude > Fixed64.One && magnitude <= MaximumWalkableAngle;
    }

    /// <summary>
    /// Reports flight in the last accepted state. Preparing a traversal does not change this value.
    /// </summary>
    public bool IsFlying => FlyModule?.IsFlying == true;

    /// <summary>
    /// Determines if the object is currently in a jump state.
    /// </summary>
    public bool IsJumping => JumpModule?.IsJumping == true;

    /// <summary>
    /// Gets a value indicating whether the object is currently falling.
    /// </summary>
    public bool IsFalling => Handler.Fall.IsFalling;

    /// <summary>
    /// Determines if the object is currently attached to a climb affordance.
    /// </summary>
    public bool IsClimbing => ClimbModule?.IsClimbing == true;

    /// <summary>
    /// Checks if the object is in a state where it is airborne but not actively jumping, flying, or falling.
    /// </summary>
    public bool InLimbo => !IsFlying && !IsClimbing && InLimboWithoutControl;

    private bool InLimboWithoutControl => !IsOnSolid && !IsInGas && !IsInLiquid
        || IsInGas && !IsJumping && !IsFalling
            && !Handler.Jumps.IsAscent(Handler.Move.FrameVelocity.Y);

    private long FrameCount => RequireContext().FrameCount;

    private Fixed64 DeltaTime => RequireContext().DeltaTime;

    private Fixed64 InvDeltaTime => RequireContext().InvDeltaTime;

    private ChronicleTimestamp ElapsedTime => RequireContext().ElapsedTime;

    #endregion

    #endregion

    #region Construct

    /// <summary>
    /// Creates a new context-bound <see cref="NavMotor"/> instance without initializing it.
    /// </summary>
    internal static NavMotor CreateUninitialized(TrailblazerWorldContext context, LocomotionHandler? handler = null)
    {
        var motor = new NavMotor(handler);
        motor.BindContext(context);
        return motor;
    }

    private NavMotor(LocomotionHandler? handler) => _handler = handler ?? new LocomotionHandler();

    /// <summary>
    /// Initializes a new context-bound <see cref="NavMotor"/> instance.
    /// </summary>
    public NavMotor(TrailblazerWorldContext context, TrekCondition condition, LocomotionProfile? profile = null)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _handler = new LocomotionHandler(profile ?? LocomotionProfile.CreateDefault());
        BindContext(context);
        InitializeState(condition);
    }

    /// <summary>
    /// Binds this motor to a world context.
    /// </summary>
    public void BindContext(TrailblazerWorldContext context)
    {
        RequireStandalone();
        BindMotorContext(context);
    }

    internal void BindMotorContext(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _handler.BindContext(context);
        _handler.Motor = this;
        _context = context;
    }

    internal TrailblazerWorldContext RequireContext() => _context!;

    /// <summary>
    /// Prepares the controller by linking it to the given object and setting initial state values.
    /// </summary>
    /// <param name="condition">The initial traversal condition of the object</param>
    /// <param name="profile">Optional locomotion composition profile. When omitted, the default profile is used.</param>
    public void OnInitialize(TrekCondition condition, LocomotionProfile? profile = null)
    {
        RequireStandalone();
        Reinitialize(condition, profile);
    }

    internal void Reinitialize(TrekCondition condition, LocomotionProfile? profile)
    {
        _handler.Reinitialize(profile ?? LocomotionProfile.CreateDefault());
        DiscardTraversal();
        _events = null;
        InitializeState(condition);
    }

    // An underwater floor or a shelf beneath a grip remains observable without carrying the actor.
    private GroundCondition? PlatformContact => IsInLiquid || IsClimbing ? null : CurrentState.GroundState;

    private void InitializeState(TrekCondition condition)
    {
        CurrentState.Restore(condition, null);
        if (PlatformContact is { } support)
            PlatformModule.HandlePlatformChange(support);

        _speedMultiplier = Fixed64.One;
        _isInitialized = true;
    }

    /// <summary>
    /// Replaces the currently installed locomotion profile.
    /// </summary>
    /// <remarks>Lost flight, swimming or grip control is reported after installation.
    /// If an observer throws, the new profile remains installed.</remarks>
    /// <exception cref="InvalidOperationException">Traversal is open or another handler owns an incoming module.</exception>
    public void SetLocomotionProfile(LocomotionProfile profile) => Handler.ApplyProfile(profile);

    internal void RefreshProfileContact()
    {
        if (PlatformContact is { } support && (!IsInGas || PlatformModule.IsLockedToPlatform))
            PlatformModule.HandlePlatformChange(support);
    }

    /// <summary>
    /// Reconfigures the currently installed locomotion profile from the active handler state.
    /// </summary>
    /// <exception cref="InvalidOperationException">Traversal is open. The callback has not run.</exception>
    public void ConfigureLocomotions(Action<LocomotionProfileBuilder> configure)
    {
        ChronicleGuard.ThrowIfNull(configure, nameof(configure));

        // The builder exposes the currently installed modules to the callback.
        Handler.RequireClosedTraversal();
        var builder = LocomotionProfileBuilder.FromHandler(Handler);
        configure(builder);
        SetLocomotionProfile(builder.Build());
    }

    #endregion

    #region Velocity and Contact

    /// <summary>
    /// Overrides the working velocity for the next frame and clears inherited platform drift.
    /// </summary>
    /// <param name="velocity">The new velocity to assign to the object.</param>
    public void SetVelocity(Vector3d velocity)
    {
        RequireStandalone();
        InitializeVelocity(velocity);
    }

    internal void InitializeVelocity(Vector3d velocity)
    {
        Handler.Move.FrameVelocity = velocity;
        PlatformModule.FramePlatformVelocity = default;
    }

    /// <summary>
    /// Pushes a traversal snapshot into the motor before the next traversal phase begins.
    /// </summary>
    /// <remarks>
    /// Refresh replaces the contact at the current pose without advancing history.
    /// Walkable support ends a fall silently. A missing contact sample does not replenish jumps.
    /// Set <paramref name="isInitializing"/> to clear previous contact when seeding a new lifetime.
    /// </remarks>
    /// <exception cref="System.InvalidOperationException">A traversal is open. Supply its result to <see cref="LateSimulate"/> instead.</exception>
    public void SyncTraversalState(TrekCondition newCondition, bool isInitializing = false)
    {
        RequireStandalone();
        SyncCondition(newCondition, isInitializing);
    }

    internal void SyncCondition(TrekCondition newCondition, bool isInitializing = false)
    {
        Handler.RequireClosedTraversal();
        var prior = CurrentState.Medium;
        if (isInitializing)
            CurrentState.Restore(newCondition, null);
        else
            CurrentState.Refresh(newCondition);

        if (!IsInGas)
        {
            PlatformModule.HandlePlatformChange(PlatformContact);
            FlyModule?.ClearState();
            // A steep contact can continue a fall, but only Gas permits airborne braking.
            Handler.Fall.IsControlledDescending = false;
            if (IsFalling && IsGrounded)
                Handler.Fall.ClearState();
        }
        if (RegainedContact(prior))
            Handler.ResetJumpCounter();
        if (IsInLiquid && prior != TraversalMedium.Liquid)
        {
            EnterWater();
            ClimbModule?.ClearState();
        }
        else if (!IsInLiquid && prior == TraversalMedium.Liquid)
            WaterModule?.ClearState();
        UpdateSlideState(HasUncontrolledSlope);
    }

    // A missing sample proves neither a landing nor a fresh launch allowance.
    private bool RegainedContact(TraversalMedium prior) =>
        prior is TraversalMedium.Gas or TraversalMedium.Unknown && (IsOnSolid || IsInLiquid);

    #endregion

    #region Events

    internal void RequireIdleEvents() =>
        ChronicleGuard.ThrowIfTrue(IsDispatching, message: "Cannot change or reenter the actor during notification.");

    internal void RequireStandalone()
    {
        ChronicleGuard.ThrowIfTrue(NavigatorOwned || IsDispatching,
            message: "Use the owning Navigator or drive a standalone motor outside its callbacks.");
    }

    // Keep the native grip snapshot on the motor. The owner publishes after its full commit.
    internal void Dispatch(in MotorNotifications notifications) => _events?.Dispatch(notifications, _grip);

    #endregion

}
