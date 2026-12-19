//=======================================================================
// NavMotor.Finalization.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <content>Finalizes accepted movement and updates traversal state.</content>
public partial class NavMotor
{
    #region Finalize

    /// <summary>
    /// Reconciles accepted host motion and traversal state for the fixed frame that opened traversal.
    /// </summary>
    /// <remarks>
    /// Pass authoritative positions after host movement and collision resolution, not requested or rendered positions.
    /// Frame velocity starts from accepted displacement divided by the context's fixed timestep;
    /// an uninterrupted fall retains its integrated speed on full acceptance. Platform transfer
    /// and ceiling adjustments may also change the motor's working velocity.
    /// A rejected breach retains at most the accepted unassisted ascent, plus reported host travel.
    /// Report Gas on an airborne departure. Start notifications follow accepted motion.
    /// Notifications run after the traversal closes and platform attachment is complete.
    /// If an observer throws, the step stays committed. Calling this method again cannot replay it.
    /// </remarks>
    /// <param name="newPosition">The accepted world position at the end of this fixed step.</param>
    /// <param name="lastPosition">The authoritative world position at the start of the same fixed step.</param>
    /// <param name="newRotation">The accepted world rotation, without presentation interpolation.</param>
    /// <param name="conditonRefresh">The host's refreshed traversal and contact snapshot.</param>
    /// <param name="newFootPosition">The accepted foot position for platform tracking, or newPosition when omitted.</param>
    /// <param name="acceptedExternalDisplacement">Accepted displacement from the carrier or other host motion
    /// included in the positions. Excluded from the jump test. If the entire target was accepted,
    /// omitting this argument infers the returned carrier travel. Report clipped carry explicitly, including zero.</param>
    /// <exception cref="System.InvalidOperationException">The pending frame is stale or a traversal callback is still executing.</exception>
    public void FinalizeTraversal(
        Vector3d newPosition,
        Vector3d lastPosition,
        FixedQuaternion newRotation,
        TrekCondition conditonRefresh,
        Vector3d? newFootPosition = null,
        Vector3d? acceptedExternalDisplacement = null)
    {
        RequireStandalone();
        CommitTraversal(newPosition, lastPosition, newRotation, conditonRefresh,
            newFootPosition, acceptedExternalDisplacement, out var notifications);
        Dispatch(notifications);
    }

    internal void CommitTraversal(
        Vector3d newPosition,
        Vector3d lastPosition,
        FixedQuaternion newRotation,
        in TrekCondition conditonRefresh,
        Vector3d? newFootPosition,
        Vector3d? acceptedExternalDisplacement,
        out MotorNotifications notifications)
    {
        notifications = default;
        if (!ShouldFinalizeTraversal())
            return;

        ValidatePendingTraversalFrame();
        _executingTraversal = true;
        try
        {
            Vector3d displacement = newPosition - lastPosition;
            // A descending deck and an upward jump can cancel. Respect an explicit zero
            // even if the final position happens to match the complete target.
            var external = acceptedExternalDisplacement ?? (displacement == _requestedTravel ? _carry : default);
            bool wasFlying = _events != null && IsFlying;
            // Facing already uses the proposed swim mode during preparation.
            bool wasSwimming = _previousSwim == true;
            bool wasClimbing = _events != null && IsClimbing;
            bool wasMantling = wasClimbing && ClimbModule!.IsMantling;
            Launch launch = CommitJump(ref displacement, external, conditonRefresh.Medium);
            RefreshTraversalState(newPosition, displacement, conditonRefresh, external, launch);
            HandleTraversalTransitions(newPosition, ref notifications);
            // Flight or a mantle may have ended on this support. Slide and Fall must agree on it.
            bool steep = HasUncontrolledSlope;
            UpdateSlideState(steep);
            HandleFallState(newPosition, IsInGas || steep, ref notifications);
            FinalizePlatformMovement(newFootPosition ?? newPosition, newRotation);

            if (_events != null)
            {
                notifications.TrackControl(wasFlying, IsFlying, wasSwimming, WaterModule?.IsSwimming == true);
                if (wasClimbing || HasPendingClimb)
                    notifications.TrackClimb(wasClimbing, IsClimbing, _pendingMantle && !wasMantling, _slip);
                if (launch != Launch.None)
                    TrackLaunch(launch, ref notifications);
            }
            ClearTraversalFrame();
        }
        finally
        {
            _executingTraversal = false;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ShouldFinalizeTraversal()
    {
        return IsInitialized && TraversalInProgress;
    }

    internal void ValidatePendingTraversalFrame()
    {
        RequireOutsideTraversalCallback();
        ChronicleGuard.ThrowIfTrue(
            FrameCount != _pendingTraversalFrame
                || !ReferenceEquals(_pendingTraversalLifetime, RequireContext().ClockLifetime),
            message: $"NavMotor traversal opened on frame {_pendingTraversalFrame} cannot be finalized on frame {FrameCount} after a clock change or contact publication. Reset the owning Navigator or call AbortTraversalFrame() on a standalone motor.");
    }

    private void RefreshTraversalState(
        Vector3d newPosition,
        Vector3d displacement,
        in TrekCondition conditonRefresh,
        Vector3d external, Launch launch)
    {
        Vector3d velocity = displacement * InvDeltaTime;
        // Preserve a fully accepted fall even if displacement rounded to zero. A host push,
        // new support or medium change supplies its own authoritative velocity.
        if (_applyingFall && _forceOutput.Y < Fixed64.Zero && velocity.Y <= Fixed64.Zero
            && conditonRefresh.Medium == TraversalMedium.Gas && external.Y == Fixed64.Zero)
        {
            velocity.Y = FallSpeed.Accept(_forceOutput.Y, velocity.Y, displacement.Y == _requestedVerticalTravel);
            if (velocity.Y == Fixed64.Zero)
                Handler.Fall.IsControlledDescending = false;
        }
        if (Handler.JumpCount > 0 && conditonRefresh.Medium == TraversalMedium.Gas && (!HasPendingClimb || launch != Launch.None))
            CommitAirborneJump(velocity.Y);
        // A reconciliation error after contact publication must not let the host consume it twice.
        _previousSwim = null;
        _pendingTraversalLifetime = null;
        CurrentState.Advance(conditonRefresh);
        Handler.IsInControl = _preparedControl;
        CommitFlight();
        if (HasPendingClimb || IsClimbing)
            CommitClimb(newPosition, launch);
        var platform = PlatformModule;
        if (platform.HasMotion || platform.HoldPlatform.HasValue || conditonRefresh.GroundState?.Platform.SupportsKinematicMotion == true)
        {
            // A shelf under a held grip cannot carry the actor or lend velocity to a detach.
            if (IsClimbing)
                platform.ClearState();
            else
                CommitPlatformMotion(displacement, external, launch, ref velocity);
        }
        Handler.Move.FrameVelocity = velocity;

        // Ceiling check runs last so platform inertia inherited this frame cannot bypass the clamp.
        CheckJumpStatus(newPosition);
    }

    private void HandleRegainedContact(ref MotorNotifications notifications)
    {
        // A ceiling can end the hold before the actor lands with spent jumps.
        if (IsJumping || Handler.JumpCount > 0)
        {
            // Landing replenishes the jump count without clearing an active cooldown.
            Handler.ResetJumpCounter();

            notifications.Signals |= IsInLiquid ? MotorSignal.StopWaterBreach : MotorSignal.StopJump;

            return;
        }

        // A steep surface can signal contact while the fall continues. Unknown proves neither.
        if (WasInGas && IsOnSolid)
            notifications.Signals |= MotorSignal.LandedFall;
    }

    private void FinalizePlatformMovement(Vector3d position, FixedQuaternion rotation)
    {
        PlatformLocomotion platformModule = PlatformModule;
        if (!platformModule.IsActive || (!IsOnSolid && !platformModule.IsLockedToPlatform))
            return;

        platformModule.HandlePlatformMovement(position, rotation);
    }

    private void CheckJumpStatus(Vector3d position)
    {
        // Make sure we aren't hitting the ceiling
        if (Handler.Move.FrameVelocity.Y <= Fixed64.Zero || CurrentState.CeilingLevel == Fixed64.MaxValue)
            return;

        if (position.Y <= CurrentState.CeilingLevel) return;

        Handler.Move.FrameVelocity = new(
            Handler.Move.FrameVelocity.X,
            Fixed64.Zero,
            Handler.Move.FrameVelocity.Z);

        if (JumpModule != null)
        {
            JumpModule.IsJumping = false;
            JumpModule.IsHoldingJump = false;
        }
    }

    private void CommitPlatformMotion(Vector3d travel, Vector3d external, Launch launch, ref Vector3d velocity)
    {
        var platform = PlatformModule;
        Vector3d next = default;
        if (_drift != Vector3d.Zero)
        {
            Vector3d accepted = travel - external;
            next.X = ResolveDrift(_drift.X, _requestedTravel.X, accepted.X, travel.X, ref velocity.X);
            next.Z = ResolveDrift(_drift.Z, _requestedTravel.Z, accepted.Z, travel.Z, ref velocity.Z);
            if (IsInGas)
            {
                // Detached drift has no live contact to refresh between airborne steps.
                platform.FramePlatformVelocity = launch == Launch.None ? next : default;
                return;
            }
            next = default;
        }
        else if (platform.IsActive)
        {
            // Advance attachment history only on commit. An aborted proposal can be tried again.
            platform.CommitSample();
            next = ResolveAttachedMotion(platform, travel, external, ref velocity);
        }

        // Navigator may retain the last surface as launch evidence after physical contact ends.
        platform.HandlePlatformChange(IsInGas && !platform.IsLockedToPlatform ? null : PlatformContact);
        platform.FramePlatformVelocity = next;
        HandlePlatformTransitions(ref velocity);
    }

    private static Fixed64 AcceptedCarry(Fixed64 carry, Fixed64 external) =>
        FixedMath.Clamp(external, FixedMath.Min(Fixed64.Zero, carry), FixedMath.Max(Fixed64.Zero, carry));

    private Fixed64 ResolveDrift(Fixed64 speed, Fixed64 target, Fixed64 accepted, Fixed64 world, ref Fixed64 move)
    {
        if (speed == Fixed64.Zero)
            return default;
        // Subtract travel before converting to speed. A short step may round to zero travel.
        var inherited = MotionAcceptance.Component(speed * DeltaTime, target, accepted);
        move = (world - inherited) * InvDeltaTime;
        return MotionAcceptance.Component(speed, target, accepted);
    }

    private Vector3d ResolveAttachedMotion(PlatformLocomotion platform, Vector3d travel, Vector3d external, ref Vector3d velocity)
    {
        bool depart = WasOnSolid && IsInGas && platform.InertiaApplied && !IsClimbing && !IsFlying;
        Vector3d carried = default;
        if (_carry != Vector3d.Zero)
        {
            // Leave unrelated pushes in Move. On departure the accepted lift already contributes
            // to vertical speed, including when a ceiling clipped part of the lift.
            carried = external == _carry ? _carry : new Vector3d(
                AcceptedCarry(_carry.X, external.X),
                AcceptedCarry(_carry.Y, external.Y),
                AcceptedCarry(_carry.Z, external.Z));
            if (depart)
                carried.Y = Fixed64.Zero;
            velocity = (travel - carried) * InvDeltaTime;
        }
        if (!depart)
            return default;

        // Clipped axes cannot establish the full horizontal speed of the anchor.
        Vector3d accepted = travel - external;
        Vector3d requested = _requestedTravel - _carry;
        Vector3d sampled = new(
            carried.X == _carry.X && accepted.X == requested.X ? platform.PlatformVelocity.X : Fixed64.Zero,
            Fixed64.Zero,
            carried.Z == _carry.Z && accepted.Z == requested.Z ? platform.PlatformVelocity.Z : Fixed64.Zero);
        if (platform.MovementTransfer == MotionTransfer.PermaTransfer)
            return sampled;

        velocity += sampled;
        return default;
    }

    private void HandlePlatformTransitions(ref Vector3d velocity)
    {
        // Don't process platform state when in water
        PlatformLocomotion platformModule = PlatformModule;
        if (!platformModule.IsEnabled || IsInLiquid)
            return;

        bool isReleasing = false;
        if (platformModule.IsHoldingPlatform)
            isReleasing = platformModule.TickHoldOnPlatform();

        if (isReleasing)
        {
            velocity -= platformModule.PlatformVelocity;
            return;
        }

        if (WasInGas && IsOnSolid && platformModule.InertiaApplied)
        {
            if (platformModule.IsNewPlatform)
                // If object landed on a new platform, we have to wait for two frames
                // before we know the new velocity of the platform under the object
                platformModule.SetHoldPlatform(platformModule.ActivePlatform);
            else
                // If the platform isn’t new, we assume the object landed back on the same platform
                // and subtract platform velocity to prevent doubling the effect.
                velocity -= platformModule.PlatformVelocity;
        }
    }

    private void EnterWater()
    {
        // Move keeps accepted speed. Landing resets Jump separately to preserve cooldown.
        Handler.Fall.ClearState();
        PlatformModule.ClearState();
    }

    private void HandleTraversalTransitions(Vector3d position, ref MotorNotifications notifications)
    {
        if (IsInLiquid)
        {
            if (!WasInLiquid)
                EnterWater();

            if (WaterModule is { IsEnabled: true } water)
            {
                water.IsSwimming = water.CanSwim && water.RequestedSwimThisTraversal;
                water.IsDiving = CurrentState.IsSubmerged(position.Y);
                water.UpdateDiveTime();
            }
        }
        else if (WasInLiquid)
            WaterModule?.ClearState();

        // A steep ramp can continue the fall, but only Gas permits airborne braking.
        if (WasInGas && !IsInGas)
            Handler.Fall.IsControlledDescending = false;
        if (RegainedContact(CurrentState.PreviousMedium) && !IsClimbing && !_pendingMantle)
            HandleRegainedContact(ref notifications);

        if (IsInLiquid && WaterModule is { IsDrowning: true } drowning)
        {
            notifications.Signals |= MotorSignal.Drowning;
            notifications.UnderwaterTimer = drowning.UnderwaterTimer;
        }
    }

    private void CommitFlight()
    {
        if (FlyModule is not { } fly)
            return;

        // A clipped step can still be a hover. Support or immersion ends flight.
        fly.IsFlying = HasPendingFlight && IsInGas;
        if (!fly.IsFlying)
            return;

        if (IsFalling)
            Handler.Fall.ClearState();
        if (JumpModule is { } jump)
        {
            // Taking control ends the hold, but does not refund a spent jump.
            jump.IsJumping = false;
            jump.IsHoldingJump = false;
        }
    }

    private void HandleFallState(Vector3d position, bool canFall, ref MotorNotifications notifications)
    {
        if (!Handler.Fall.IsEnabled) return;

        if (ShouldClearActiveFallState())
        {
            System.Diagnostics.Debug.Assert(
                !IsFalling,
                "Swim, flight, and climb transitions own fall-state cleanup before fall finalization.");
            return;
        }

        if (IsFalling)
        {
            UpdateActiveFallState(position, canFall, ref notifications);
            return;
        }

        // Gas uses the reconciled velocity, including host corrections and sub-step gravity.
        // On steep contact the surface can arrest vertical travel while gravity still pulls.
        if (canFall && (IsInGas ? Handler.Move.FrameVelocity.Y : _forceOutput.Y) < Fixed64.Zero)
        {
            Handler.Fall.IsFalling = true;
            Handler.Fall.FallStart = position.Y;
            notifications.Signals |= MotorSignal.StartFall;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ShouldClearActiveFallState() => IsInLiquid || IsFlying || IsClimbing;

    private void UpdateActiveFallState(Vector3d position, bool canFall, ref MotorNotifications notifications)
    {
        var fall = Handler.Fall;
        if (position.Y > fall.FallStart)
            fall.FallStart = position.Y;

        // Losing the host sample ends tracking without inventing an impact.
        if (canFall || IsOnSolid)
            notifications.TrackFall(fall.FallStart, position.Y, fall.MaxFallHeight, !canFall);
        if (!canFall)
            fall.ClearState();
    }

    #endregion
}
