//=======================================================================
// MoveLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Immutable acceleration and braking limits for gradual planar movement.</summary>
/// <remarks>Rates are in world units per second squared. Top-down movement uses the ground rates.</remarks>
public sealed class MoveLocomotion2D
{
    /// <summary>Uses the spatial Move acceleration defaults for both acceleration and braking.</summary>
    public static MoveLocomotion2D Default { get; } = new(
        MoveLocomotion.DefaultMaxGroundAcceleration, MoveLocomotion.DefaultMaxAirAcceleration);

    /// <summary>Sets positive movement rates. Omitted braking rates match the corresponding acceleration.</summary>
    /// <param name="maxGroundAcceleration">Velocity change rate on a walkable surface or in top-down play.</param>
    /// <param name="maxAirAcceleration">Velocity change rate while unsupported in side-view.</param>
    /// <param name="maxGroundBraking">Ground braking rate on release or reversal.</param>
    /// <param name="maxAirBraking">Air braking rate on release or reversal.</param>
    /// <param name="maxAirSpeed">Optional nonnegative airborne speed cap in addition to the profile's move speed.</param>
    public MoveLocomotion2D(Fixed64 maxGroundAcceleration, Fixed64 maxAirAcceleration,
        Fixed64? maxGroundBraking = null, Fixed64? maxAirBraking = null, Fixed64? maxAirSpeed = null)
    {
        MaxGroundAcceleration = maxGroundAcceleration;
        MaxAirAcceleration = maxAirAcceleration;
        MaxGroundBraking = maxGroundBraking ?? maxGroundAcceleration;
        MaxAirBraking = maxAirBraking ?? maxAirAcceleration;
        MaxAirSpeed = maxAirSpeed;
        ChronicleGuard.ThrowIfArgument(MaxGroundAcceleration <= Fixed64.Zero, nameof(maxGroundAcceleration));
        ChronicleGuard.ThrowIfArgument(MaxAirAcceleration <= Fixed64.Zero, nameof(maxAirAcceleration));
        ChronicleGuard.ThrowIfArgument(MaxGroundBraking <= Fixed64.Zero, nameof(maxGroundBraking));
        ChronicleGuard.ThrowIfArgument(MaxAirBraking <= Fixed64.Zero, nameof(maxAirBraking));
        ChronicleGuard.ThrowIfArgument(maxAirSpeed.GetValueOrDefault() < Fixed64.Zero, nameof(maxAirSpeed));
    }

    /// <summary>Gets the ground acceleration limit.</summary>
    public Fixed64 MaxGroundAcceleration { get; }
    /// <summary>Gets the airborne acceleration limit.</summary>
    public Fixed64 MaxAirAcceleration { get; }
    /// <summary>Gets the ground braking limit.</summary>
    public Fixed64 MaxGroundBraking { get; }
    /// <summary>Gets the airborne braking limit.</summary>
    public Fixed64 MaxAirBraking { get; }
    /// <summary>Gets the optional additional airborne speed cap.</summary>
    public Fixed64? MaxAirSpeed { get; }
}
