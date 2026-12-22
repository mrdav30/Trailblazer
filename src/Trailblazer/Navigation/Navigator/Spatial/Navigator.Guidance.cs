//=======================================================================
// Navigator.Guidance.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Builds movement requests, applies route constraints and coordinates guided transitions.</content>
public abstract partial class Navigator
{
    private Func<Vector3d, TrekRate, TrekRate>? _selectGuidedRate;

    /// <summary>Chooses this step's motor rate from the world-space steering heading and requested rate.</summary>
    /// <remarks>
    /// Optional host binding for controllers with steering and a motor. Called at most once on a nonzero
    /// guided leg before movement is prepared. Read the accepted pose and return a valid rate without
    /// mutating the simulation. Stationary keeps the heading available for turning. The binding is not saved.
    /// </remarks>
    public Func<Vector3d, TrekRate, TrekRate>? SelectGuidedRate
    {
        get => _selectGuidedRate;
        set
        {
            Steering?.RequireOutsideSampling();
            RequireIdleGuidance();
            GuidedRate.RequireModules(Modules);
            _selectGuidedRate = value;
        }
    }

    private NavMotor RequireMotor() =>
        Motor ?? throw new InvalidOperationException("This Navigator has no motor.");

    private NavSteering RequireSteering() =>
        Steering ?? throw new InvalidOperationException("This Navigator has no steering.");

    private void ValidateInputModules(bool? flight, bool? swim, bool? climb, bool? jump, bool? descent, bool hold,
        Vector3d? facingDirection = null)
    {
        // A refused command must leave any active trek, held action or queued turn intact.
        if (Motor == null && (flight.GetValueOrDefault() | swim.GetValueOrDefault() | climb.GetValueOrDefault()
            | jump.GetValueOrDefault() | descent.GetValueOrDefault() | hold))
            throw new InvalidOperationException("Locomotion commands require a motor.");
        ChronicleGuard.ThrowIfTrue(Turning == null && TrekRequest.HasExplicitFacing(facingDirection),
            message: "Explicit facing requires turning. Apply a host rotation delta instead.");
    }

    /// <summary>
    /// Constructs and applies a traversal request using high-level navigation input values.
    /// </summary>
    /// <param name="direction">Desired direction of travel.</param>
    /// <param name="rate">Rate of travel (walk, run, etc.).</param>
    /// <param name="isRequestingJump">Whether to request a new launch on this frame.</param>
    /// <param name="isRequestingFlight">Whether the agent is requesting to fly or glide.</param>
    /// <param name="isRequestingSwim">Whether the agent is requesting active swim control while in liquid.</param>
    /// <param name="isRequestingClimb">Whether the agent is requesting to climb or maintain climb intent.</param>
    /// <param name="facingDirection">Optional world-space facing direction to use instead of facing along the movement direction.</param>
    /// <param name="canAffordJump">Frame-owned jump affordability answer for this request.</param>
    /// <param name="isRequestingControlledDescent">Whether the agent is requesting fall-preserving controlled descent.</param>
    /// <param name="isHoldingJump">Whether to extend an accepted jump this frame.</param>
    public virtual void ApplyInputTrekRequest(
        Vector3d? direction = null,
        TrekRate? rate = null,
        Vector3d? facingDirection = null,
        bool? isRequestingFlight = null,
        bool? isRequestingSwim = null,
        bool? isRequestingClimb = null,
        bool? isRequestingJump = null,
        bool canAffordJump = true,
        bool? isRequestingControlledDescent = null,
        bool isHoldingJump = false)
    {
        if (!IsActive) return;

        Steering?.RequireOutsideSampling();
        RequireIdleGuidance();
        ValidateInputModules(isRequestingFlight, isRequestingSwim, isRequestingClimb, isRequestingJump,
            isRequestingControlledDescent, isHoldingJump, facingDirection);
        if (!StopForManualInput())
            return;
        _frameRequest.SetRequest(
                direction: direction ?? Vector3d.Zero,
                rate: rate ?? TrekRate.Stationary,
                isRequestingJump: isRequestingJump ?? false,
                isHoldingJump: isHoldingJump,
                isRequestingFlight: isRequestingFlight ?? false,
                isRequestingControlledDescent: isRequestingControlledDescent ?? false,
                isRequestingSwim: isRequestingSwim ?? false,
                isRequestingClimb: isRequestingClimb ?? false,
                facingDirection: facingDirection,
                canAffordJump: canAffordJump
        );
    }

    private bool StopForManualInput()
    {
        var session = Steering;
        session?.StopMove();
        // A stop callback may start a new trek, prepare motion, retire this
        // actor or install different modules. The old input belongs to none of them.
        return !_isGuided && !HasPreparedFrame && IsActive && ReferenceEquals(session, Steering);
    }

    /// <summary>
    /// Applies complete immutable graph-backed A* or flow-field intent.
    /// </summary>
    /// <param name="query">The exact query intent whose start point equals the current derived foot position.</param>
    /// <param name="rate">Desired movement rate.</param>
    /// <param name="isRequestingFlight">Whether the object intends to fly or glide during traversal.</param>
    /// <param name="isRequestingSwim">Whether the object intends to actively swim during traversal.</param>
    /// <param name="isRequestingClimb">Whether the object explicitly intends to climb during traversal.</param>
    /// <param name="isRequestingJump">Whether to request a new launch on the first guided frame.</param>
    /// <param name="canAffordJump">Frame-owned jump affordability answer for this request.</param>
    /// <param name="groupId">Optional shared movement-group identifier.</param>
    /// <param name="isRequestingControlledDescent">Whether the object intends fall-preserving controlled descent during traversal.</param>
    /// <param name="isHoldingJump">Whether to extend an accepted jump on the first guided frame.
    /// Use <see cref="ToggleGuidedJumpHold"/> for subsequent frames.</param>
    /// <exception cref="ArgumentException">Thrown when the query does not match the Navigator's exact navigation profile.</exception>
    public virtual void ApplyGuidedTrekRequest(
        PathQuery query,
        TrekRate? rate = null,
        bool? isRequestingFlight = null,
        bool? isRequestingSwim = null,
        bool? isRequestingClimb = null,
        bool? isRequestingJump = null,
        bool canAffordJump = true,
        int groupId = -1,
        bool? isRequestingControlledDescent = null,
        bool isHoldingJump = false)
    {
        if (!IsActive)
            return;

        RequireSteering().RequireIdleSession();
        ValidateInputModules(isRequestingFlight, isRequestingSwim, isRequestingClimb, isRequestingJump,
            isRequestingControlledDescent, isHoldingJump);
        NavSteering.ValidateGuidedQuery(query, NavigationProfile, FootPosition, _frameCondition.Medium);
        _acceptedTransitionLanding = _actionStarted = false;
        _isGuided = true;
        _frameRequest.SetRequest(
            direction: Vector3d.Zero,
            rate: rate ?? TrekRate.Stationary,
            isRequestingJump: isRequestingJump ?? false,
            isHoldingJump: isHoldingJump,
            isRequestingFlight: isRequestingFlight ?? false,
            isRequestingControlledDescent: isRequestingControlledDescent ?? false,
            isRequestingSwim: isRequestingSwim ?? false,
            isRequestingClimb: isRequestingClimb ?? false,
            facingDirection: null,
            canAffordJump: canAffordJump);

        Steering!.ApplyPathQuery(query, groupId);
    }

    /// <summary>
    /// Sets the frame-owned jump affordability snapshot used by <see cref="NavMotor"/> on the next traversal step.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void SetFrameJumpAffordability(bool canAffordJump)
    {
        RequireMotor();
        _frameRequest.CanAffordJump = canAffordJump;
    }

    /// <summary>Sets the request for a new launch on the next guided frame.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedJump(bool status)
    {
        RequireMotor();
        _frameRequest.IsRequestingJump = status;
    }

    /// <summary>Sets held input for the next guided frame. Repeat each frame to extend an accepted jump.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedJumpHold(bool status)
    {
        RequireMotor();
        _frameRequest.IsHoldingJump = status;
    }

    /// <summary>
    /// Called to toggle controlled flight if supported by the installed locomotion profile.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedFlight(bool status)
    {
        RequireMotor();
        _frameRequest.IsRequestingFlight = status;
    }

    /// <summary>
    /// Called to toggle fall-preserving controlled descent when the required fall locomotion is configured.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedControlledDescent(bool status)
    {
        RequireMotor();
        _frameRequest.IsRequestingControlledDescent = status;
    }

    /// <summary>
    /// Called to toggle active swim control if supported by the installed locomotion profile.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedSwim(bool status)
    {
        RequireMotor();
        _frameRequest.IsRequestingSwim = status;
    }

    /// <summary>
    /// Called to toggle climb intent if supported by the installed locomotion profile.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedClimb(bool status)
    {
        RequireMotor();
        _frameRequest.IsRequestingClimb = status;
    }

    /// <summary>Completes the exact held action after committing its destination foot and medium.</summary>
    /// <remarks>InvalidEnd keeps a live action available for retry. A Solid exit needs walkable support.
    /// Gas and Liquid require the matching profile capability and an enabled, permitted Fly or Water module.
    /// For a motorless actor, use the overload accepting explicit host permission instead.
    /// Completion changes guidance only. Commit host motion and contact first.</remarks>
    public virtual NavigationGuideStatus CompletePendingTransition(
        in NavigationTransitionInstruction instruction) => CompletePendingTransition(instruction, false);

    /// <summary>Completes a held action with explicit landing permission from a motorless host.</summary>
    /// <remarks>Supply true only after confirming walkable support or permission to fly or swim.
    /// An installed motor always supplies its own evidence. The host cannot bypass these checks.</remarks>
    public NavigationGuideStatus CompletePendingTransition(
        in NavigationTransitionInstruction instruction, bool canOccupyExit)
    {
        if (PendingTransition is not NavigationTransitionInstruction held || !held.HasSameCompletion(instruction))
            return NavigationGuideStatus.Stale;

        Motor?.RequireIdleEvents();
        // Keep stale-guide and capacity diagnostics ahead of missing evidence.
        bool accepted = CanConfirmLanding(held.DestinationMedium, canOccupyExit);
        NavigationGuideStatus status = Steering!.CompleteLanding(held, FootPosition, _frameCondition.Medium, accepted);
        if (status != NavigationGuideStatus.Success)
            return status;

        _acceptedTransitionLanding = _actionStarted = false;
        ApplyTransitionLocomotionHints(held.LocomotionHints, pending: false);
        return NavigationGuideStatus.Success;
    }

    private bool CanConfirmLanding(TraversalMedium medium, bool canOccupyExit)
    {
        if (_motionPhase != MotionPhase.Idle || HasPreparedFrame || !_acceptedTransitionLanding)
            return false;
        return AdmitsTransitionMedium(medium, canOccupyExit);
    }

    private bool HasLandingSupport => Motor?.HasWalkableSupport
        ?? (_frameCondition.GroundState.GetValueOrDefault().SurfaceNormal.Y > Fixed64.Zero);

    private bool AdmitsTransitionMedium(TraversalMedium medium, bool hostAllowsMedium)
    {
        var motor = Motor;
        if (motor == null)
            return hostAllowsMedium && (medium != TraversalMedium.Solid || HasLandingSupport);

        if (motor.CurrentState.Medium != medium)
            return false;

        return medium switch
        {
            TraversalMedium.Gas => motor.Handler.Fly is { IsEnabled: true, CanFly: true },
            TraversalMedium.Liquid => motor.Handler.Water is { IsEnabled: true, CanSwim: true },
            _ => motor.HasWalkableSupport && _frameCondition.GroundState.GetValueOrDefault().SurfaceNormal == motor.CurrentState.SurfaceNormal
        };
    }

    internal void NotifySteeringSessionEnded()
    {
        // A discarded guided proposal must not become the next frame's manual input.
        if (_isGuided)
            _frameRequest.Direction = Vector3d.Zero;
        _isGuided = false;
        if (PendingTransition == null)
            return;

        _acceptedTransitionLanding = _actionStarted = false;
        ApplyTransitionLocomotionHints(TraversalTransitionLocomotionHints.None, pending: false);
    }

    /// <summary>
    /// Changes the speed at which the object is currently traveling without altering direction.
    /// </summary>
    /// <param name="rate">New traversal rate to apply (walk, run, etc.).</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void SetGuidedTrekRate(TrekRate rate) => _frameRequest.Rate = rate;

    private void ApplyTransitionLocomotionHints(
        TraversalTransitionLocomotionHints hints,
        bool pending)
    {
        _frameRequest.IsRequestingClimb = pending
            ? (hints & TraversalTransitionLocomotionHints.RequestClimb) != 0
            : (hints & TraversalTransitionLocomotionHints.PreserveClimbAfterCompletion) != 0;
    }

    internal void RequireIdleGuidance(bool sampling = false)
    {
        if (!sampling || _motionPhase != MotionPhase.Sampling)
            RequireOutsideFrame();
        ChronicleGuard.ThrowIfTrue(HasPreparedFrame,
            message: "Commit or abort the prepared motion before changing guidance.");
    }

    private Vector3d PrepareGuidance(in NavigatorFrame frame)
    {
        // Only this call can sample inside Simulate. Host propulsion must
        // not advance a second heading before the first one is resolved.
        _motionPhase = MotionPhase.Sampling;
        var heading = Steering!.Simulate(this, out var transition);
        _motionPhase = MotionPhase.Preparing;
        if (transition is NavigationTransitionInstruction pending)
            ApplyTransitionLocomotionHints(pending.LocomotionHints, pending: true);

        frame.Validate(_context!);
        return heading;
    }

    private void PrepareFrameTurn()
    {
        var turn = Turning!;
        bool explicitFacing = TrekRequest.HasExplicitFacing(_frameRequest.FacingDirection);
        var direction = FrameFacing(explicitFacing);
        if (direction == default && turn.IsIdle)
        {
            turn.PrepareIdle(_rotation);
            return;
        }

        turn.Prepare(_position, _lastPosition, Forward, _rotation, direction, explicitFacing,
            horizontal: turn.HasCollision && !UsesThreeDimensionalFacing());
    }

    private Vector3d FrameFacing(bool explicitFacing)
    {
        // Travel only fills an idle slot. Explicit facing replaces both slots on acceptance.
        bool allowed = explicitFacing ? Turning!.CanTurn : FaceMovement && Turning!.CanStartAutomaticTurn;
        return allowed && TryGetTurnDirection(_frameRequest, out var direction) ? direction : default;
    }

    /// <summary>
    /// Attempts to resolve the direction the object should try to face for the current frame.
    /// </summary>
    protected virtual bool TryGetTurnDirection(TrekRequest request, out Vector3d turnDirection)
    {
        if (TrekRequest.HasExplicitFacing(request.FacingDirection))
        {
            turnDirection = request.FacingDirection.GetValueOrDefault();
            return true;
        }

        // Lock-on strafing/backpedaling keeps the current facing unless the host
        // explicitly supplies a facing override or the request is treated as sprinting.
        if (!IsGuided
            && IsLockedOn
            && request.Rate != TrekRate.Fast)
        {
            turnDirection = Vector3d.Zero;
            return false;
        }

        turnDirection = request.Direction;
        if (!UsesThreeDimensionalFacing())
            turnDirection.Y = Fixed64.Zero;
        return turnDirection != Vector3d.Zero;
    }

    /// <summary>Whether vertical travel can affect the current facing, including prepared flight and climbing.</summary>
    protected bool UsesThreeDimensionalFacing() =>
        Motor == null
            ? _frameCondition.Medium is TraversalMedium.Gas or TraversalMedium.Liquid
            : (Motor.TraversalInProgress
            ? Motor.HasPendingFlight || Motor.HasPendingClimb
            : Motor.IsFlying || Motor.IsClimbing)
        || Motor.Handler.Water?.IsSwimming == true;

    private void MaskUnsupportedNavigationRequests()
    {
        TraversalCapability capabilities = NavigationProfile.Capabilities;
        // Capability gates new launches. A hold can still extend an accepted jump.
        _frameRequest.IsRequestingJump &=
            (capabilities & TraversalCapability.Jump) != 0;
        _frameRequest.IsRequestingFlight &=
            (capabilities & TraversalCapability.Fly) != 0;
        _frameRequest.IsRequestingSwim &=
            (capabilities & TraversalCapability.Swim) != 0;
        _frameRequest.IsRequestingClimb &=
            (capabilities & TraversalCapability.Climb) != 0;
    }
}
