//=======================================================================
// LocomotionForces.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Holds the gravity and terminal velocity forces applied to a object, with support for per-instance overrides and global defaults.
/// </summary>
public sealed class LocomotionForces : IRecordable
{
    /// <summary>
    /// Simulation-wide gravity defaults applied to all <see cref="MoveLocomotion"/> instances
    /// that do not carry a per-instance override.
    /// </summary>
    /// <remarks>
    /// Assign fields on this instance to shift gravity for every unoverridden object at once.
    /// Call <see cref="GlobalEnvironmentForces.Reset"/> to restore the defaults.
    /// </remarks>
    public static readonly GlobalEnvironmentForces GlobalForces = new();

    #region Configurable Parameters

    /// <summary>
    /// The gravity force applied to this object.
    /// Returns the per-instance override when one is set;
    /// otherwise delegates to <see cref="GlobalEnvironmentForces"/> so a single global change takes effect for all unoverridden navigators simultaneously.
    /// Assigning this property sets the per-instance override.
    /// Call <see cref="ClearGravityForceOverride"/> to remove the override and restore global tracking.
    /// </summary>
    public Fixed64 GravityForce
    {
        get => _gravityForceOverride ?? GlobalForces.GravityForce;
        set => _gravityForceOverride = value;
    }

    private Fixed64? _gravityForceOverride;

    /// <summary>
    /// Returns true when this instance carries a per-instance gravity override.
    /// When false, <see cref="GravityForce"/> follows <see cref="GlobalEnvironmentForces"/>.
    /// </summary>
    public bool HasGravityForceOverride => _gravityForceOverride.HasValue;


    /// <summary>
    /// Maximum ordinary downward speed in world units per second for this spatial motor.
    /// Nonpositive values limit downward speed to zero. Controlled descent has its own speed limit.
    /// Returns the per-instance override when one is set; otherwise delegates to
    /// <see cref="GlobalEnvironmentForces"/>.
    /// Assigning this property sets the per-instance override.
    /// Call <see cref="ClearTerminalVelocityOverride"/> to remove the override and restore global tracking.
    /// </summary>
    public Fixed64 TerminalVelocity
    {
        get => _terminalVelocityOverride ?? GlobalForces.TerminalVelocity;
        set => _terminalVelocityOverride = value;
    }

    private Fixed64? _terminalVelocityOverride;

    /// <summary>
    /// Returns true when this instance carries a per-instance terminal velocity override.
    /// When false, <see cref="TerminalVelocity"/> follows <see cref="GlobalEnvironmentForces"/>.
    /// </summary>
    public bool HasTerminalVelocityOverride => _terminalVelocityOverride.HasValue;

    #endregion

    #region Overrides

    /// <summary>
    /// Removes the per-instance gravity override so this object tracks
    /// <see cref="GlobalEnvironmentForces"/>.
    /// </summary>
    public void ClearGravityForceOverride() => _gravityForceOverride = null;

    /// <summary>
    /// Removes the per-instance terminal velocity override so this object tracks
    /// <see cref="GlobalEnvironmentForces"/>.
    /// </summary>
    public void ClearTerminalVelocityOverride() => _terminalVelocityOverride = null;

    #endregion

    #region Serialization

    /// <inheritdoc />
    public void RecordData(IChronicler chronicler)
    {
        // Gravity and terminal velocity are stored as per-instance overrides.
        // Serialize the presence flag first so loading knows whether to restore an override or clear it.
        bool hasGravityOverride = _gravityForceOverride.HasValue;
        Fixed64 gravityForce = _gravityForceOverride ?? GlobalForces.GravityForce;
        RecordValues.Look(chronicler, ref hasGravityOverride, "HasGravityOverride", false);
        RecordValues.Look(chronicler, ref gravityForce, "GravityForce", GlobalForces.GravityForce);

        bool hasTerminalVelocityOverride = _terminalVelocityOverride.HasValue;
        Fixed64 terminalVelocity = _terminalVelocityOverride ?? GlobalForces.TerminalVelocity;
        RecordValues.Look(chronicler, ref hasTerminalVelocityOverride, "HasTerminalVelocityOverride", false);
        RecordValues.Look(chronicler, ref terminalVelocity, "TerminalVelocity", GlobalForces.TerminalVelocity);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            _gravityForceOverride = hasGravityOverride ? gravityForce : null;
            _terminalVelocityOverride = hasTerminalVelocityOverride ? terminalVelocity : null;
        }
    }

    #endregion
}
