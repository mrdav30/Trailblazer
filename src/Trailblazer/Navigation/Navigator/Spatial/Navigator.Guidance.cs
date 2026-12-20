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
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Builds movement requests, applies route constraints and coordinates guided transitions.</content>
public abstract partial class Navigator
{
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

        Steering!.StopMove();
        _isGuided = false;
        _pendingTransition = null;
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

        ValidateGuidedSurfaceQuery(query);
        _pendingTransition = null;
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
    public virtual void SetFrameJumpAffordability(bool canAffordJump) => _frameRequest.CanAffordJump = canAffordJump;

    /// <summary>Sets the request for a new launch on the next guided frame.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedJump(bool status) => _frameRequest.IsRequestingJump = status;

    /// <summary>Sets held input for the next guided frame. Repeat each frame to extend an accepted jump.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedJumpHold(bool status) => _frameRequest.IsHoldingJump = status;

    /// <summary>
    /// Called to toggle controlled flight if supported by the installed locomotion profile.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedFlight(bool status) => _frameRequest.IsRequestingFlight = status;

    /// <summary>
    /// Called to toggle fall-preserving controlled descent when the required fall locomotion is configured.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedControlledDescent(bool status)
        => _frameRequest.IsRequestingControlledDescent = status;

    /// <summary>
    /// Called to toggle active swim control if supported by the installed locomotion profile.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedSwim(bool status) => _frameRequest.IsRequestingSwim = status;

    /// <summary>
    /// Called to toggle climb intent if supported by the installed locomotion profile.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ToggleGuidedClimb(bool status)
        => _frameRequest.IsRequestingClimb = status;

    /// <summary>Completes the exact held action after committing its destination foot and medium.</summary>
    /// <remarks>InvalidEnd keeps a live action available for retry. A Solid exit needs walkable support.
    /// Gas and Liquid require the matching profile capability and an enabled, permitted Fly or Water module.
    /// Completion changes guidance only. Commit host motion and contact first.</remarks>
    public virtual NavigationGuideStatus CompletePendingTransition(
        in NavigationTransitionInstruction instruction)
    {
        if (_pendingTransition is not NavigationTransitionInstruction held || !held.HasSameCompletion(instruction))
            return NavigationGuideStatus.Stale;

        // An invalidated lease must not look retryable. Successful completions validate inside the lease.
        Motor!.RequireIdleEvents();
        if (!_acceptedTransitionLanding || Motor.TraversalInProgress || FootPosition != held.DestinationPosition
            || !AdmitsTransitionExit(held.DestinationMedium))
        {
            var current = Steering!.PendingTransitionGuideStatus;
            return current == NavigationGuideStatus.Success ? NavigationGuideStatus.InvalidEnd : current;
        }

        NavigationGuideStatus status = Steering!.CompletePendingTransition(held);
        if (status != NavigationGuideStatus.Success)
            return status;

        _pendingTransition = null;
        ApplyTransitionLocomotionHints(held.LocomotionHints, pending: false);
        return NavigationGuideStatus.Success;
    }

    private bool AdmitsTransitionExit(TraversalMedium medium)
    {
        var motor = Motor!;
        if (_frameCondition.Medium != medium || motor.CurrentState.Medium != medium)
            return false;

        var capabilities = NavigationProfile.Capabilities;
        return medium switch
        {
            TraversalMedium.Gas => (capabilities & TraversalCapability.Fly) != 0
                && motor.Handler.Fly is { IsEnabled: true, CanFly: true },
            TraversalMedium.Liquid => (capabilities & TraversalCapability.Swim) != 0
                && motor.Handler.Water is { IsEnabled: true, CanSwim: true },
            _ => motor.HasWalkableSupport && _frameCondition.GroundState.GetValueOrDefault().SurfaceNormal == motor.CurrentState.SurfaceNormal
        };
    }

    internal void NotifySteeringSessionEnded()
    {
        _isGuided = false;
        if (_pendingTransition == null)
            return;

        _pendingTransition = null;
        ApplyTransitionLocomotionHints(TraversalTransitionLocomotionHints.None, pending: false);
    }

    /// <summary>
    /// Changes the speed at which the object is currently traveling without altering direction.
    /// </summary>
    /// <param name="rate">New traversal rate to apply (walk, run, etc.).</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void SetGuidedTrekRate(TrekRate rate) => _frameRequest.Rate = rate;

    private void ValidateGuidedSurfaceQuery(PathQuery query)
    {
        ChronicleGuard.ThrowIfArgument(
            query.Agent != NavigationProfile
            || query.Start.Position != FootPosition
            || query.Traversal.StartMedium != _frameCondition.Medium,
            paramName: nameof(query),
            message: "Guided queries must use the Navigator profile, current foot position, and current traversal medium.");
    }

    private void ApplyTransitionLocomotionHints(
        TraversalTransitionLocomotionHints hints,
        bool pending)
    {
        _frameRequest.IsRequestingClimb = pending
            ? (hints & TraversalTransitionLocomotionHints.RequestClimb) != 0
            : (hints & TraversalTransitionLocomotionHints.PreserveClimbAfterCompletion) != 0;
    }

    private Vector3d PrepareGuidance()
    {
        // Steering can call the host before the motor captures its frame.
        var context = RequireContext();
        var stamp = (context.FrameCount, context.ClockLifetime);
        Vector3d heading = default;
        if (_pendingTransition is NavigationTransitionInstruction pending)
        {
            if (Steering!.PendingTransitionGuideStatus == NavigationGuideStatus.Stale)
                Steering.StopMove();
            else
                ApplyTransitionLocomotionHints(pending.LocomotionHints, pending: true);
        }
        else
        {
            heading = Steering!.GetHeading(this, out NavigationTransitionInstruction? transition);
            if (transition.HasValue)
            {
                _pendingTransition = transition;
                _acceptedTransitionLanding = false;
                ApplyTransitionLocomotionHints(transition.Value.LocomotionHints, pending: true);
                heading = default;
            }
        }

        ChronicleGuard.ThrowIfTrue(!stamp.Equals((context.FrameCount, context.ClockLifetime)),
            message: "The fixed frame changed while preparing guidance.");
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

        // Account for carry without changing accepted history if this frame is aborted.
        var last = _lastPosition;
        if (turn.HasCollision)
        {
            last += _positionDelta;
            if (!UsesThreeDimensionalFacing())
                last.Y = _position.Y;
        }
        turn.Prepare(_position, last, Forward, _rotation, direction, explicitFacing);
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

    private bool UsesThreeDimensionalFacing() =>
        Motor == null
        || (Motor.TraversalInProgress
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
