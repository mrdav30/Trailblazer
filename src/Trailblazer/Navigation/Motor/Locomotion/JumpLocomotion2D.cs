//=======================================================================
// JumpLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Configures side-view jump extension, cooldown, and launch direction.</summary>
/// <remarks>The profile's jump speed sets impulse magnitude. Its maximum jump count limits launches per airtime.</remarks>
public sealed class JumpLocomotion2D
{
    /// <summary>Gets the spatial defaults for hold height, cooldown, and walkable surface influence.</summary>
    public static JumpLocomotion2D Default { get; } = new(JumpLocomotion.DefaultExtraJumpHeight,
        JumpLocomotion.DefaultCooldownTime, JumpLocomotion.DefaultPerpendicularJumpAmount);

    /// <summary>Creates immutable side-view jump tuning.</summary>
    /// <param name="extraJumpHeight">Nonnegative extension distance. Dividing by jump speed gives the hold window.</param>
    /// <param name="cooldownTime">Nonnegative cooldown duration in seconds.</param>
    /// <param name="perpendicularJumpAmount">Fraction of the angle from upright to the walkable normal, from zero to one.</param>
    public JumpLocomotion2D(Fixed64 extraJumpHeight, Fixed64 cooldownTime, Fixed64 perpendicularJumpAmount)
    {
        ChronicleGuard.ThrowIfArgument(extraJumpHeight < Fixed64.Zero, nameof(extraJumpHeight));
        ChronicleGuard.ThrowIfArgument(cooldownTime < Fixed64.Zero, nameof(cooldownTime));
        ChronicleGuard.ThrowIfArgument(perpendicularJumpAmount < Fixed64.Zero || perpendicularJumpAmount > Fixed64.One,
            nameof(perpendicularJumpAmount));
        ExtraJumpHeight = extraJumpHeight;
        CooldownTime = cooldownTime;
        PerpendicularJumpAmount = perpendicularJumpAmount;
    }

    /// <summary>Gets the height used to bound the held-input window.</summary>
    public Fixed64 ExtraJumpHeight { get; }

    /// <summary>Gets the cooldown duration in seconds.</summary>
    public Fixed64 CooldownTime { get; }

    /// <summary>Gets the angular influence of the launch surface normal.</summary>
    public Fixed64 PerpendicularJumpAmount { get; }
}
