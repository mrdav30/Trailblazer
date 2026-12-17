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

/// <summary>Configures ordinary fall speed and optional controlled descent for one side-view actor.</summary>
/// <remarks>Gravity and the ordinary speed limit still apply when Fall is disabled. Move owns air steering.</remarks>
public sealed class FallLocomotion2D : Locomotion2D
{
    /// <summary>Creates a module with the spatial default terminal speed.</summary>
    public static FallLocomotion2D Default => new(GlobalEnvironmentForces.DefaultTerminalVelocity);

    /// <summary>Creates ordinary fall tuning. Omit the speed for uncapped gravity.</summary>
    public FallLocomotion2D(Fixed64? terminalSpeed = null)
    {
        ChronicleGuard.ThrowIfArgument(terminalSpeed <= Fixed64.Zero, nameof(terminalSpeed));
        TerminalSpeed = terminalSpeed;
    }

    private FallLocomotion2D(Fixed64? limit, Fixed64 speed, Fixed64 deceleration, Fixed64 multiplier)
        : this(limit)
    {
        ControlledDescentTerminalSpeed = speed;
        ControlledDescentDeceleration = deceleration;
        ControlledDescentControlMultiplier = multiplier;
    }

    /// <summary>Gets the maximum ordinary downward speed in units per second, or null for uncapped gravity.</summary>
    public Fixed64? TerminalSpeed { get; }

    /// <summary>Gets whether this module has controlled descent tuning.</summary>
    public bool CanControlDescent => ControlledDescentTerminalSpeed > Fixed64.Zero;

    /// <summary>Gets the target downward speed during controlled descent.</summary>
    public Fixed64 ControlledDescentTerminalSpeed { get; }

    /// <summary>Gets the braking rate toward the controlled descent target.</summary>
    public Fixed64 ControlledDescentDeceleration { get; }

    /// <summary>Gets the fraction of manual air speed available during controlled descent.</summary>
    public Fixed64 ControlledDescentControlMultiplier { get; }

    /// <summary>Gets whether the actor is descending outside flight and liquid motion.</summary>
    public bool IsFalling => IsEnabled && Motor?.Locomotion.VerticalVelocity < Fixed64.Zero
        && Motor.Locomotion.Fly?.IsFlying != true && Motor.Locomotion.Water?.IsInLiquid != true;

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
                ValidateMotion(value, Motor.Locomotion.VerticalVelocity);
            Controlled = value;
        }
    }

    internal override void ClearState() => Controlled = false;

    internal FallLocomotion2D CreateForActor() => WithLimit(TerminalSpeed);

    internal FallLocomotion2D WithLimit(Fixed64? speed) =>
        new(speed, ControlledDescentTerminalSpeed, ControlledDescentDeceleration, ControlledDescentControlMultiplier)
        { IsEnabled = IsEnabled };

    internal FallLocomotion2D WithControl(Fixed64 speed, Fixed64 deceleration, Fixed64 multiplier) =>
        new(TerminalSpeed, speed, deceleration, multiplier) { IsEnabled = IsEnabled };

    internal void Restore(FallLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        Controlled = loaded.Controlled;
    }

    internal static void ValidateMotion(bool controlled, Fixed64 vertical) =>
        ChronicleGuard.ThrowIfTrue(controlled & vertical >= Fixed64.Zero,
            message: "Controlled descent requires a committed fall.");

    private void ValidateControl(bool controlled, bool enabled) =>
        ChronicleGuard.ThrowIfTrue(controlled & (!enabled | !CanControlDescent),
            message: "Controlled descent requires enabled Fall with descent tuning.");

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        // Zero denotes uncapped gravity or absent descent tuning. A missing field must fail in either case.
        var expected = (TerminalSpeed.GetValueOrDefault(), ControlledDescentTerminalSpeed,
            ControlledDescentDeceleration, ControlledDescentControlMultiplier);
        var (limit, speed, braking, multiplier) = expected;
        bool? controlled = Controlled;
        RecordValues.Look(chronicler, ref limit, "TerminalSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref speed, "ControlledDescentTerminalSpeed", -Fixed64.One);
        RecordValues.Look(chronicler, ref braking, "ControlledDescentDeceleration", -Fixed64.One);
        RecordValues.Look(chronicler, ref multiplier, "ControlledDescentControlMultiplier", -Fixed64.One);
        RecordValues.Look(chronicler, ref controlled, "IsControlledDescending", null);
        ChronicleGuard.ThrowIfTrue(!controlled.HasValue | !expected.Equals((limit, speed, braking, multiplier)),
            message: "Serialized planar Fall must match the installed tuning and include its descent state.");
        ValidateControl(controlled.GetValueOrDefault(), enabled);
        if (chronicler.Mode == SerializationMode.Loading)
            Controlled = controlled.GetValueOrDefault();
    }
}
