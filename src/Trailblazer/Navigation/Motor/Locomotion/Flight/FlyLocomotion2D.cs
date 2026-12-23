//=======================================================================
// FlyLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Configures controlled flight and retains one actor's accepted flight velocity.</summary>
/// <remarks>Each step needs fresh host admission. Top-down flight uses only in-plane speed and acceleration.</remarks>
public sealed class FlyLocomotion2D : Locomotion2D
{
    /// <summary>Creates a fresh module with the spatial flight defaults.</summary>
    public static FlyLocomotion2D Default => new(FlyLocomotion.DefaultMaxFlySpeed, FlyLocomotion.DefaultMaxFlyAcceleration);

    /// <summary>Sets nonnegative target speeds and an acceleration limit. Omitted side-view settings use spatial defaults.</summary>
    public FlyLocomotion2D(Fixed64 maxFlySpeed, Fixed64 maxFlyAcceleration, Fixed64? maxAscendSpeed = null,
        Fixed64? maxDescendSpeed = null, Fixed64? gravityCompensation = null, Fixed64? maxHorizontalSpeed = null)
        : this(TrekSpeeds.FromMaximum(maxFlySpeed), maxFlyAcceleration, maxAscendSpeed, maxDescendSpeed, gravityCompensation,
            maxHorizontalSpeed) { }

    /// <summary>Creates a module with explicit Slow, Moderate and Fast presets.</summary>
    public static FlyLocomotion2D WithSpeeds(TrekSpeeds speeds, Fixed64 maxFlyAcceleration, Fixed64? maxAscendSpeed = null,
        Fixed64? maxDescendSpeed = null, Fixed64? gravityCompensation = null, Fixed64? maxHorizontalSpeed = null) =>
        new(speeds, maxFlyAcceleration, maxAscendSpeed, maxDescendSpeed, gravityCompensation,
            maxHorizontalSpeed);

    private FlyLocomotion2D(TrekSpeeds speeds, Fixed64 maxFlyAcceleration, Fixed64? maxAscendSpeed,
        Fixed64? maxDescendSpeed, Fixed64? gravityCompensation, Fixed64? maxHorizontalSpeed)
    {
        Speeds = speeds;
        MaxHorizontalSpeed = maxHorizontalSpeed ?? Fixed64.MaxValue;
        ChronicleGuard.ThrowIfArgument(MaxHorizontalSpeed < Fixed64.Zero, nameof(maxHorizontalSpeed));
        MaxFlyAcceleration = maxFlyAcceleration;
        MaxAscendSpeed = maxAscendSpeed ?? FlyLocomotion.DefaultMaxAscendSpeed;
        MaxDescendSpeed = maxDescendSpeed ?? FlyLocomotion.DefaultMaxDescendSpeed;
        GravityCompensation = gravityCompensation ?? FlyLocomotion.DefaultGravityCompensation;
        ChronicleGuard.ThrowIfArgument(MaxFlyAcceleration <= Fixed64.Zero, nameof(maxFlyAcceleration));
        ChronicleGuard.ThrowIfArgument(MaxAscendSpeed < Fixed64.Zero, nameof(maxAscendSpeed));
        ChronicleGuard.ThrowIfArgument(MaxDescendSpeed < Fixed64.Zero, nameof(maxDescendSpeed));
        ChronicleGuard.ThrowIfArgument(GravityCompensation < Fixed64.Zero || GravityCompensation > Fixed64.One,
            nameof(gravityCompensation));
    }

    /// <summary>Gets the base speeds before directional limits and actor effects.</summary>
    public TrekSpeeds Speeds { get; }

    /// <summary>Gets the horizontal limit before effects. Zero permits vertical flight only.</summary>
    public Fixed64 MaxHorizontalSpeed { get; }

    /// <summary>Gets the flight acceleration limit in units per second squared.</summary>
    public Fixed64 MaxFlyAcceleration { get; }

    /// <summary>Gets the side-view ascent target speed at full input in units per second.</summary>
    public Fixed64 MaxAscendSpeed { get; }

    /// <summary>Gets the side-view descent target speed at full input in units per second.</summary>
    public Fixed64 MaxDescendSpeed { get; }

    /// <summary>Gets the fraction of gravity canceled in side-view flight, from zero to one.</summary>
    public Fixed64 GravityCompensation { get; }

    // Hover has a committed zero velocity. Null means flight is inactive.
    internal Vector2d? Velocity;

    /// <summary>Gets whether this module retains active flight.</summary>
    public bool IsFlying => Velocity.HasValue;

    /// <summary>Gets the accepted flight velocity retained for the next admitted step.</summary>
    public Vector2d FrameVelocity => Velocity.GetValueOrDefault();

    [Transient]
    internal Vector2d? Continuation
    {
        get => Velocity;
        private set
        {
            RequireMutable();
            ChronicleGuard.ThrowIfTrue(value.HasValue && !IsEnabled, message: "Disabled Fly cannot retain flight.");
            if (Motor != null && value.HasValue)
                Motor.ValidateFlight(value.Value, Motor.Handler.Profile, Motor.Handler.VerticalVelocity,
                    Motor.IsGrounded | Motor.CurrentState.CaptureCarrier().HasValue);
            Velocity = value;
        }
    }

    internal override void ClearState() => Velocity = null;

    internal FlyLocomotion2D CreateForActor() =>
        new(Speeds, MaxFlyAcceleration, MaxAscendSpeed, MaxDescendSpeed, GravityCompensation, MaxHorizontalSpeed) { IsEnabled = IsEnabled };

    internal void Retune(FlyLocomotion2D? previous) => Velocity = IsEnabled ? previous?.Velocity : null;

    internal void Restore(FlyLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        Velocity = loaded.Velocity;
    }

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        var expected = (Speeds, MaxFlyAcceleration, MaxAscendSpeed, MaxDescendSpeed, GravityCompensation, MaxHorizontalSpeed);
        var (speed, acceleration, ascend, descend, compensation, horizontal) = expected;
        bool? flying = IsFlying;
        var velocity = FrameVelocity;
        speed = Speeds.Record(chronicler);
        RecordValues.Look(chronicler, ref acceleration, "MaxFlyAcceleration", Fixed64.Zero);
        RecordValues.Look(chronicler, ref horizontal, "MaxHorizontalSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref ascend, "MaxAscendSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref descend, "MaxDescendSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref compensation, "GravityCompensation", -Fixed64.One);
        RecordValues.Look(chronicler, ref flying, "IsFlying", null);
        RecordValues.Look(chronicler, ref velocity, "FrameVelocity", new Vector2d(Fixed64.MaxValue, Fixed64.MaxValue));
        ChronicleGuard.ThrowIfTrue(!expected.Equals((speed, acceleration, ascend, descend, compensation, horizontal))
            | !flying.HasValue | (!enabled & flying == true) | (flying == false & velocity != Vector2d.Zero)
            | !velocity.TryGetMagnitudeCeiling(out _), message: "Serialized planar Fly tuning or continuation is invalid.");
        if (chronicler.Mode == SerializationMode.Loading)
            Velocity = flying == true ? velocity : null;
    }
}
