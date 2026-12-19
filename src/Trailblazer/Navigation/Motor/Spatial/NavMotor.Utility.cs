//=======================================================================
// NavMotor.Utility.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <content>Provides shared motion and environment helpers for the motor.</content>
public partial class NavMotor
{
    #region Utility

    /// <summary>
    /// Computes the vertical jump speed required to reach the desired jump height (apex).
    /// </summary>
    /// <returns>The initial vertical velocity needed for the jump.</returns>
    public Fixed64 GetVerticalJumpSpeed() => JumpModule == null
        ? Fixed64.Zero
        : JumpModule.LaunchSpeed(Handler.Forces.GravityForce);

    /// <summary>
    /// Determines whether the current surface is too steep for normal movement.
    /// </summary>
    /// <remarks>A zero angle stays flat even with a zero slope limit. Inclines at the limit count as steep.</remarks>
    public bool IsTooSteep(Fixed64 angle)
    {
        if (!IsOnSolid || angle == Fixed64.Zero) return false;

        Fixed64 absAngle = FixedMath.Abs(angle); // Handle both positive (uphill) and negative (downhill) slopes
        return absAngle > Handler.Move.SlopeLimit - Fixed64.Epsilon;
    }

    /// <summary>Gets whether the actor is using walkable solid support under the active Move slope limit.</summary>
    /// <remarks>A floor beneath water or a held grip can supply ground evidence without grounding the actor.</remarks>
    public bool IsGrounded => !IsClimbing && HasWalkableSupport;

    internal bool HasWalkableSupport =>
        IsOnSolid && CurrentState.SurfaceNormal.Y > Fixed64.Zero && !IsTooSteep(CurrentState.SlopeAngle);

    /// <summary>
    /// Checks if the object is on a sloped surface that is not considered too steep.
    /// </summary>
    /// <returns>True if the object is on a valid slope; otherwise, false.</returns>
    public bool IsOnSlope(Fixed64 angle)
    {
        if (!IsOnSolid) return false;

        Fixed64 absAngle = FixedMath.Abs(angle); // Account for downhill slopes too
        return absAngle > Fixed64.One && absAngle <= Handler.Move.SlopeLimit + Fixed64.Epsilon;
    }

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
    /// <exception cref="System.InvalidOperationException">A traversal is open. Supply its result to <see cref="FinalizeTraversal"/> instead.</exception>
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

    /// <summary>
    /// Clears the current traversal-finalization requirement without reconciling frame results.
    /// </summary>
    /// <remarks>
    /// This is an explicit recovery escape hatch for hosts that must discard an in-progress traversal.
    /// Before acceptance, discards proposed flight, grip, swim intent, launch, input release and cooldown changes. Other locomotion changes
    /// already made during preparation are not rolled back.
    /// </remarks>
    /// <exception cref="System.InvalidOperationException">A traversal callback is still executing.</exception>
    public void AbortTraversalFrame()
    {
        RequireStandalone();
        DiscardTraversal();
    }

    internal void DiscardTraversal()
    {
        RequireOutsideTraversalCallback();
        if (_previousSwim.HasValue)
            WaterModule!.IsSwimming = _previousSwim.Value;
        ClearTraversalFrame();
    }

    internal void RequireOutsideTraversalCallback()
    {
        ChronicleGuard.ThrowIfTrue(_executingTraversal || IsDispatching,
            message: "Cannot change traversal or actor identity from a traversal callback.");
    }

    private void ClearTraversalFrame()
    {
        TraversalInProgress = false;
        _pendingTraversalFrame = -1;
        _pendingTraversalLifetime = null;
        FrameSlopeAngle = Fixed64.Zero;
        _forceOutput = Vector3d.Zero;
        HasPendingFlight = false;
        HasPendingClimb = _pendingMantle = _slip = _detach = false;
        _releaseHold = false;
        _launch = Launch.None;
        _nextCooldown = null;
        _previousSwim = null;
        if (WaterModule != null)
            WaterModule.RequestedSwimThisTraversal = false;
        _drift = _carry = default;
    }

    #endregion
}
