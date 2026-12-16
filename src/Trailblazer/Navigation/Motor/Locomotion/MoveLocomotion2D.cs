//=======================================================================
// MoveLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Controls voluntary movement and retains the accepted speed for one planar actor.</summary>
/// <remarks>Rates are in world units per second squared. Top-down movement uses the ground rates.</remarks>
public sealed class MoveLocomotion2D : Locomotion2D
{
    /// <summary>Uses the spatial Move acceleration defaults for both acceleration and braking.</summary>
    public static MoveLocomotion2D Default => new(
        MoveLocomotion.DefaultMaxGroundAcceleration, MoveLocomotion.DefaultMaxAirAcceleration);

    internal MoveLocomotion2D() { }

    /// <summary>Gets whether acceleration and braking rates limit changes in velocity.</summary>
    public bool IsGradual => MaxGroundAcceleration > Fixed64.Zero;

    internal Vector2d Velocity;

    /// <summary>Gets the accepted voluntary velocity used by the next gradual step.</summary>
    [Transient]
    public Vector2d FrameVelocity
    {
        get => Velocity;
        private set
        {
            RequireMutable(conflictsWithFlight: value != Vector2d.Zero);
            ChronicleGuard.ThrowIfTrue((!IsEnabled | !IsGradual) & value != default,
                message: "Only enabled gradual movement retains velocity.");
            Velocity = value;
        }
    }

    internal void Retune(MoveLocomotion2D? previous) =>
        Velocity = IsEnabled && IsGradual ? previous?.Velocity ?? default : default;

    internal void Restore(MoveLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        Velocity = loaded.Velocity;
    }

    internal override void ClearState() => Velocity = default;

    internal MoveLocomotion2D CreateForActor() => IsGradual
        ? new MoveLocomotion2D(MaxGroundAcceleration, MaxAirAcceleration, MaxGroundBraking, MaxAirBraking, MaxAirSpeed)
            { IsEnabled = IsEnabled }
        : new MoveLocomotion2D { IsEnabled = IsEnabled };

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

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        var expected = (MaxGroundAcceleration, MaxAirAcceleration, MaxGroundBraking, MaxAirBraking,
            MaxAirSpeed ?? -Fixed64.One);
        var (ground, air, groundBrake, airBrake, airSpeed) = expected;
        Vector2d velocity = Velocity;
        // Zero rates denote instant response. An absent air cap and a zero air cap are distinct.
        RecordValues.Look(chronicler, ref ground, "MaxGroundAcceleration", -Fixed64.One);
        RecordValues.Look(chronicler, ref air, "MaxAirAcceleration", -Fixed64.One);
        RecordValues.Look(chronicler, ref groundBrake, "MaxGroundBraking", -Fixed64.One);
        RecordValues.Look(chronicler, ref airBrake, "MaxAirBraking", -Fixed64.One);
        RecordValues.Look(chronicler, ref airSpeed, "MaxAirSpeed", -Fixed64.Two);
        RecordValues.Look(chronicler, ref velocity, "MoveVelocity", new Vector2d(Fixed64.MaxValue, Fixed64.MaxValue));
        ChronicleGuard.ThrowIfTrue(!expected.Equals((ground, air, groundBrake, airBrake, airSpeed))
            | ((!enabled | !IsGradual) & velocity != Vector2d.Zero) | !velocity.TryGetMagnitudeCeiling(out _),
            message: "Serialized planar Move tuning or continuation is invalid.");
        if (chronicler.Mode == SerializationMode.Loading)
            Velocity = velocity;
    }
}
