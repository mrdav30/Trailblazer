//=======================================================================
// Navigator.Contacts.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;

namespace Trailblazer.Navigation;

/// <content>Updates ground, air and water observations and synchronizes the motor with the current contact.</content>
public abstract partial class Navigator
{
    internal TraversalMedium CurrentMedium => _frameCondition.Medium;

    /// <summary>
    /// Updates the object to a grounded state using a host-provided platform snapshot plus surface settings.
    /// Inert snapshots still describe the contacted surface but opt out of moving-platform carry logic.
    /// </summary>
    /// <param name="surfaceLevel">The world-space height of the contacted surface.</param>
    /// <param name="surfaceNormal">
    /// The sampled world-space support normal. Supply <see cref="Vector3d.Up"/> for flat ground or
    /// <see cref="Vector3d.Zero"/> when no surface normal was sampled.
    /// </param>
    /// <param name="platform">The independently sampled platform identity and transform.</param>
    /// <param name="surfaceFriction">Optional friction stored with the contact.</param>
    /// <param name="motionTransfer">How movement is inherited from an active platform.</param>
    /// <param name="ceilingLevel">The current world-space ceiling height, when known.</param>
    /// <param name="updateMotorState">Whether to update the motor before its next simulation step.</param>
    public virtual void SetGroundContact(
        Fixed64 surfaceLevel,
        Vector3d surfaceNormal,
        PlatformSnapshot platform = default,
        Fixed64? surfaceFriction = null,
        MotionTransfer motionTransfer = MotionTransfer.None,
        Fixed64? ceilingLevel = null,
        bool updateMotorState = false)
    {
        SetTrekCondition(
            medium: TraversalMedium.Solid,
            surfaceLevel: surfaceLevel,
            surfaceCondition: new GroundCondition()
            {
                Platform = platform,
                SurfaceNormal = surfaceNormal,
                SurfaceFriction = surfaceFriction ?? Fixed64.Zero,
                MotionTransferState = motionTransfer
            },
            ceilingLevel: ceilingLevel,
            updateMotorState: updateMotorState);
    }

    /// <summary>
    /// Updates the object to an airborne state while preserving the last known ground condition unless an override is provided.
    /// </summary>
    public virtual void SetAirborne(
        Fixed64? surfaceLevel = null,
        GroundCondition? launchCondition = null,
        Fixed64? ceilingLevel = null,
        bool updateMotorState = false)
    {
        SetTrekCondition(
            medium: TraversalMedium.Gas,
            surfaceLevel: surfaceLevel,
            surfaceCondition: launchCondition,
            replaceGroundContact: launchCondition.HasValue,
            ceilingLevel: ceilingLevel,
            updateMotorState: updateMotorState);
    }

    /// <summary>
    /// Updates the object to a water-contact state and clears any grounded platform contact.
    /// </summary>
    public virtual void SetWaterContact(
        Fixed64 surfaceLevel,
        Fixed64? ceilingLevel = null,
        bool updateMotorState = false)
    {
        SetTrekCondition(
            medium: TraversalMedium.Liquid,
            surfaceLevel: surfaceLevel,
            surfaceCondition: null,
            ceilingLevel: ceilingLevel,
            updateMotorState: updateMotorState);
    }

    /// <summary>
    /// Updates the current traversal medium and surface information.
    /// </summary>
    /// <remarks>
    /// Make sure to update this before the next <see cref="LateSimulate"/> so <see cref="NavMotor.LateSimulate"/> can update its state.
    /// During an open traversal, leave <paramref name="updateMotorState"/> false for commit.
    /// If the motor must see the new snapshot before the next <see cref="Simulate()"/>, either pass
    /// <paramref name="updateMotorState"/> as <c>true</c> or call <see cref="SyncCurrentTrekConditionToMotor"/>.
    /// </remarks>
    /// <param name="medium">The traversal medium (e.g., ground, air, water).</param>
    /// <param name="surfaceLevel">The vertical surface level, if applicable.</param>
    /// <param name="surfaceCondition">The ground state data, if applicable.</param>
    /// <param name="replaceGroundContact">Whether to replace the current ground contact platform.  This should be true when entering water or jumping off a platform, but false when maintaining contact with the same surface across frames.</param>
    /// <param name="ceilingLevel">The vertical ceiling level, if applicable.</param>
    /// <param name="updateMotorState">Flags whether or not to update the motor's internal surface state.  Otherwise, it should be updated at the end of the frame.</param>
    public virtual void SetTrekCondition(
        TraversalMedium? medium = null,
        Fixed64? surfaceLevel = null,
        GroundCondition? surfaceCondition = null,
        bool replaceGroundContact = true,
        Fixed64? ceilingLevel = null,
        bool updateMotorState = false)
    {
        if (!IsActive)
            return;

        if (updateMotorState)
            RequireMotor().Handler.RequireClosedTraversal();
        _frameCondition.Medium = medium ?? _frameCondition.Medium;
        _steering?.ValidateActualMedium(_frameCondition.Medium);
        _frameCondition.SurfaceLevel = surfaceLevel ?? _frameCondition.SurfaceLevel;
        if (replaceGroundContact)
            _frameCondition.GroundState = surfaceCondition;
        _frameCondition.CeilingLevel = ceilingLevel ?? _frameCondition.CeilingLevel;

        if (updateMotorState)
            SyncCurrentTrekConditionToMotor();
    }

    /// <summary>
    /// Pushes the current traversal snapshot into the motor before the next traversal phase begins.
    /// </summary>
    public virtual void SyncCurrentTrekConditionToMotor()
    {
        ChronicleGuard.ThrowIfTrue(
            !IsActive,
            message: "Navigator must be Setup and Initialized before syncing traversal state to the motor.");

        RequireMotor().SyncCondition(_frameCondition);
    }

    /// <summary>
    /// Replaces the current traversal state with the given one.
    /// </summary>
    /// <param name="state">The new traversal condition to apply.</param>
    /// <param name="updateMotorState">Flags whether or not to immediately sync the new traversal snapshot into the motor before the next traversal step.</param>
    /// <exception cref="InvalidOperationException">An immediate update requires an active Navigator with no open traversal.</exception>
    public virtual void ReplaceTrekCondition(TrekCondition state, bool updateMotorState)
    {
        ChronicleGuard.ThrowIfTrue(
            updateMotorState && !IsActive,
            message: "Navigator must be Setup and Initialized before syncing traversal state to the motor.");

        if (updateMotorState)
            RequireMotor().Handler.RequireClosedTraversal();
        _frameCondition = state.Clone();
        _steering?.ValidateActualMedium(_frameCondition.Medium);
        if (updateMotorState)
            SyncCurrentTrekConditionToMotor();
    }

    /// <summary>
    /// Checks and updates the current traversal condition.
    /// </summary>
    public abstract void CheckTrekCondition();
}
