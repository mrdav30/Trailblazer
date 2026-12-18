//=======================================================================
// FallLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Tracks falling and configures optional controlled descent for one side-view actor.</summary>
/// <remarks>Gravity and the ordinary speed limit still apply when Fall is disabled. Move owns air steering.</remarks>
public sealed class FallLocomotion2D : Locomotion2D
{
    /// <summary>Creates a fresh Fall module without controlled descent.</summary>
    public static FallLocomotion2D Default => new();

    /// <summary>Creates an ordinary fall with no controlled braking.</summary>
    public FallLocomotion2D() { }

    /// <summary>Creates a Fall module with a warning threshold in world units.</summary>
    public FallLocomotion2D(Fixed64 maxFallHeight)
    {
        ChronicleGuard.ThrowIfArgument(maxFallHeight < Fixed64.Zero, nameof(maxFallHeight));
        MaxFallHeight = maxFallHeight;
    }

    /// <summary>Gets the height a continuing fall must exceed to warn the host.</summary>
    public Fixed64 MaxFallHeight { get; } = FallLocomotion.DefaultMaxFallHeight;

    // Retain the accepted drop origin even when a listener attaches after a save.
    internal Fixed64? Start;

    private FallLocomotion2D(Fixed64 speed, Fixed64 deceleration, Fixed64 multiplier, Fixed64 limit) : this(limit)
    {
        ControlledDescentTerminalSpeed = speed;
        ControlledDescentDeceleration = deceleration;
        ControlledDescentControlMultiplier = multiplier;
    }

    /// <summary>Gets whether this module has controlled descent tuning.</summary>
    public bool CanControlDescent => ControlledDescentTerminalSpeed > Fixed64.Zero;

    /// <summary>Gets the target downward speed during controlled descent.</summary>
    public Fixed64 ControlledDescentTerminalSpeed { get; }

    /// <summary>Gets the braking rate toward the controlled descent target.</summary>
    public Fixed64 ControlledDescentDeceleration { get; }

    /// <summary>Gets the fraction of manual air speed available during controlled descent.</summary>
    public Fixed64 ControlledDescentControlMultiplier { get; }

    /// <summary>Gets whether the actor is descending outside flight and liquid motion.</summary>
    public bool IsFalling => IsEnabled && Motor?.Handler.VerticalVelocity < Fixed64.Zero
        && Motor.Handler.Fly?.IsFlying != true && Motor.Handler.Water?.IsInLiquid != true;

    internal bool Controlled;

    /// <summary>Gets whether controlled descent was active on the last committed falling step.</summary>
    [Transient]
    public bool IsControlledDescending
    {
        get => Controlled;
        private set
        {
            RequireMutable(ordinaryMotion: value);
            ValidateControl(value, IsEnabled);
            if (Motor != null)
                ValidateMotion(value, Motor.Handler.VerticalVelocity);
            Controlled = value;
        }
    }

    internal void AcceptHeight(Fixed64 height, Fixed64 vertical, bool powered)
    {
        // Support, immersion and grip already cleared the fall. A fully clipped step
        // without support keeps the original drop until landing or a change of control.
        if (powered)
            Start = null;
        else if (Start.HasValue)
            Start = FixedMath.Max(Start.Value, height);
        else if (vertical < Fixed64.Zero)
            Start = height;
    }

    internal override void ClearState()
    {
        Controlled = false;
        Start = null;
    }

    internal FallLocomotion2D CreateForActor() =>
        WithControl(ControlledDescentTerminalSpeed, ControlledDescentDeceleration, ControlledDescentControlMultiplier);

    internal FallLocomotion2D WithControl(Fixed64 speed, Fixed64 deceleration, Fixed64 multiplier) =>
        new(speed, deceleration, multiplier, MaxFallHeight) { IsEnabled = IsEnabled };

    internal void Restore(FallLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        Controlled = loaded.Controlled;
        Start = loaded.Start;
    }

    internal static void ValidateMotion(bool controlled, Fixed64 vertical) =>
        ChronicleGuard.ThrowIfTrue(controlled & vertical >= Fixed64.Zero,
            message: "Controlled descent requires a committed fall.");

    private void ValidateControl(bool controlled, bool enabled) =>
        ChronicleGuard.ThrowIfTrue(controlled & (!enabled | !CanControlDescent),
            message: "Controlled descent requires enabled Fall with descent tuning.");

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        var expected = (ControlledDescentTerminalSpeed,
            ControlledDescentDeceleration, ControlledDescentControlMultiplier);
        var (speed, braking, multiplier) = expected;
        var limit = MaxFallHeight;
        Fixed64? start = Start;
        RecordValues.Look(chronicler, ref limit, "MaxFallHeight", -Fixed64.One);
        // A clipped step can retain the origin at zero speed. Missing data must not restart a drop.
        bool? tracking = start.HasValue;
        RecordValues.Look(chronicler, ref tracking, "TrackingFall", null);
        RecordValues.Look(chronicler, ref start, "FallStart", null);
        ChronicleGuard.ThrowIfTrue(limit != MaxFallHeight | tracking != start.HasValue | (!enabled & start.HasValue),
            message: "Fall tuning must match and an active drop requires an enabled module and its origin.");
        bool? controlled = Controlled;
        RecordValues.Look(chronicler, ref speed, "ControlledDescentTerminalSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref braking, "ControlledDescentDeceleration", -Fixed64.One);
        RecordValues.Look(chronicler, ref multiplier, "ControlledDescentControlMultiplier", -Fixed64.One);
        RecordValues.Look(chronicler, ref controlled, "IsControlledDescending", null);
        ChronicleGuard.ThrowIfTrue(!controlled.HasValue | !expected.Equals((speed, braking, multiplier)),
            message: "Serialized planar Fall must match the installed tuning and include its descent state.");
        ValidateControl(controlled.GetValueOrDefault(), enabled);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            Controlled = controlled.GetValueOrDefault();
            Start = start;
        }
    }
}
