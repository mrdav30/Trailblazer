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
    /// If a start observer throws, the launch is committed and the traversal is closed.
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
        if (!ShouldFinalizeTraversal())
            return;

        ValidatePendingTraversalFrame();
        bool committed = false;
        _executingTraversal = true;
        try
        {
            Vector3d displacement = newPosition - lastPosition;
            // A descending deck and an upward jump can cancel. Respect an explicit zero
            // even if the final position happens to match the complete target.
            var external = acceptedExternalDisplacement ?? (displacement == _requestedTravel ? _carry : default);
            Launch launch = CommitJump(ref displacement, external, conditonRefresh.Medium);
            RefreshTraversalState(newPosition, displacement, conditonRefresh, external, launch);
            HandleTraversalTransitions(newPosition);
            // Flight or a mantle may have ended on this support. Slide and Fall must agree on it.
            bool steep = HasUncontrolledSlope;
            UpdateSlideState(steep);
            HandleFallState(newPosition, IsInGas || steep);
            FinalizePlatformMovement(newFootPosition ?? newPosition, newRotation);

            // Keep the traversal guard through notification. A failing observer cannot reopen a committed launch.
            committed = true;
            if (launch != Launch.None)
                NotifyLaunch(launch);
        }
        finally
        {
            _executingTraversal = false;
            if (committed)
                ClearTraversalFrame();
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
            message: $"NavMotor traversal opened on frame {_pendingTraversalFrame} cannot be finalized on frame {FrameCount} or in another clock lifetime. Call AbortTraversalFrame() to discard stale traversal state before starting a new frame.");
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
            _forceOutput.Y = velocity.Y;
            if (velocity.Y == Fixed64.Zero)
                Handler.Fall.IsControlledDescending = false;
        }
        if (Handler.JumpCount > 0 && conditonRefresh.Medium == TraversalMedium.Gas)
            CommitAirborneJump(velocity.Y);
        // Recovery after a later callback failure must not restore the old swim mode.
        _previousSwim = null;
        CurrentState.Advance(conditonRefresh);
        Handler.IsInControl = _preparedControl;
        CommitFlight();
        var platform = PlatformModule;
        if (platform.HasMotion || platform.HoldPlatform.HasValue || conditonRefresh.GroundState?.Platform.SupportsKinematicMotion == true)
            CommitPlatformMotion(displacement, external, launch, ref velocity);
        Handler.Move.FrameVelocity = velocity;

        // Ceiling check runs last so platform inertia inherited this frame cannot bypass the clamp.
        CheckJumpStatus(newPosition);
    }

    private void HandleClimbState(Vector3d position)
    {
        ClimbLocomotion? climbModule = ClimbModule;
        if (climbModule?.IsEnabled != true)
            return;

        if (climbModule.IsMantling)
        {
            if (IsInLiquid || CurrentState.Medium == TraversalMedium.Unknown)
            {
                StopClimb(wasForced: true);
                return;
            }

            if (IsOnSolid)
            {
                CompleteMantle();
                return;
            }

            if (!CanContinueActiveMantle())
            {
                StopClimb(wasForced: true);
                return;
            }

            if (HasReachedMantleTarget(position))
                CompleteMantle();

            return;
        }

        if ((IsInLiquid || CurrentState.Medium == TraversalMedium.Unknown) && climbModule.IsClimbing)
            StopClimb(wasForced: false);
    }

    private void HandleGasExitTransition()
    {
        // A ceiling can end the hold before the actor lands with spent jumps.
        if (IsJumping || Handler.JumpCount > 0)
        {
            // Landing replenishes the jump count without clearing an active cooldown.
            Handler.ResetJumpCounter();

            if (IsInLiquid)
                Events.OnStopWaterBreach?.Invoke();
            else
                Events.OnStopJump?.Invoke();

            return;
        }

        if (!IsInLiquid)
            Events.OnLandedFall?.Invoke();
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
        platform.HandlePlatformChange(IsInGas && !platform.IsLockedToPlatform ? null : CurrentState.GroundState);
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

    private void HandleTraversalTransitions(Vector3d position)
    {
        // Publish the wet state before the jump-stop observer can throw. A later
        // wet frame will no longer see an entry and cannot repair a stale fall.
        if (IsInLiquid)
        {
            if (!WasInLiquid)
                EnterWater();

            if (WaterModule is { IsEnabled: true } water)
            {
                water.IsSwimming = water.CanSwim && water.RequestedSwimThisTraversal;
                water.IsDiving = position.Y < CurrentState.SurfaceLevel;
                water.UpdateDiveTime();
            }
        }
        else if (WasInLiquid)
            WaterModule?.ClearState();

        if (WasInGas && !IsInGas)
        {
            // A steep ramp can continue the fall, but only Gas permits airborne braking.
            Handler.Fall.IsControlledDescending = false;
            try
            {
                HandleGasExitTransition();
            }
            catch
            {
                // The contact is accepted. A failed observer skips the ordinary fall
                // finalizer, but must not block the next jump on stable support.
                if (!HasUncontrolledSlope)
                    Handler.Fall.ClearState();
                throw;
            }
        }

        HandleClimbState(position);
        if (IsInLiquid && WaterModule is { IsDrowning: true } drowning)
            Events.OnDrowning?.Invoke(drowning.UnderwaterTimer);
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

    private void HandleFallState(Vector3d position, bool canFall)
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
            UpdateActiveFallState(position, canFall);
            return;
        }

        if (canFall && _forceOutput.Y < Fixed64.Zero)
            StartFall(position);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ShouldClearActiveFallState() => IsInLiquid || IsFlying || IsClimbing;

    private void UpdateActiveFallState(Vector3d position, bool canFall)
    {
        if (position.Y > Handler.Fall.FallStart)
            Handler.Fall.FallStart = position.Y;

        if (!canFall)
        {
            Handler.Fall.IsFalling = false;
            Handler.Fall.FallEnd = position.Y;

            try
            {
                if (Handler.Fall.FallHeight > Fixed64.Zero)
                    Events.OnStopFall?.Invoke(Handler.Fall.FallHeight);
            }
            finally
            {
                // Observers can read both endpoints until the callback returns or throws.
                Handler.Fall.ClearState();
            }
            return;
        }

        Fixed64 currentFallHeight = (Handler.Fall.FallStart - position.Y).Abs();
        if (currentFallHeight > Handler.Fall.MaxFallHeight)
            Events.OnMaxFallHeightReached?.Invoke();
    }

    private void StartFall(Vector3d position)
    {
        Handler.Fall.IsFalling = true;
        Handler.Fall.FallStart = position.Y;

        Events.OnStartFall?.Invoke();
    }

    private Fixed64 GetScaledFlightSpeedMultiplier(TrekRate rate, Fixed64 maxFastSpeed) => rate switch
    {
        TrekRate.Slow => Handler.Move.MaxSlowSpeed / maxFastSpeed,
        TrekRate.Moderate => Handler.Move.MaxModerateSpeed / maxFastSpeed,
        // Fast never reaches this helper because GetFlightSpeedMultiplier(...) short-circuits it to one.
        _ => Fixed64.Zero
    };

    private void StopClimb(bool wasForced)
    {
        Handler.ClearTransientState<ClimbLocomotion>();

        if (wasForced)
            Events.OnClimbSlip?.Invoke();

        Events.OnStopClimb?.Invoke();
    }

    private bool CanContinueActiveMantle()
    {
        ClimbLocomotion climbModule = ClimbModule!;
        if (!climbModule.ValidateActiveMantleWithHost)
            return true;

        if (climbModule.ClimbResolver is not IActiveMantleValidator validator)
            return true;

        return validator.TryValidateActiveMantle(
                CurrentState,
                climbModule.CreateActiveMantleState(),
                out MantleValidationSnapshot snapshot)
            && snapshot.CanContinueMantle;
    }

    private bool HasReachedMantleTarget(Vector3d position)
    {
        ClimbLocomotion climbModule = ClimbModule!;
        if (!climbModule.MantleTargetPosition.HasValue)
            return false;

        Fixed64 tolerance = climbModule.ClimbStartTolerance;
        Vector3d mantleTargetPosition = climbModule.MantleTargetPosition.GetValueOrDefault();
        return (mantleTargetPosition - position).MagnitudeSquared <= tolerance * tolerance;
    }

    private void CompleteMantle()
    {
        StopClimb(wasForced: false);
    }

    #endregion
}
