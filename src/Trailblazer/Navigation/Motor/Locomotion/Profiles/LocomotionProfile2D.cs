//=======================================================================
// LocomotionProfile2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Motor;

/// <summary>Configures native planar locomotion at setup or between fixed frames.</summary>
/// <remarks>Profiles are immutable and can be reused across actors with independent runtime state.</remarks>
public readonly struct LocomotionProfile2D
{
    /// <summary>Creates a profile with native jumping available when the configured jump speed is positive.</summary>
    public LocomotionProfile2D(NavigationMotorSettings2D settings)
        : this(settings, Fixed64.Zero, Fixed64.Zero) { }

    private LocomotionProfile2D(NavigationMotorSettings2D settings, Fixed64 terminalSpeed, Fixed64 deceleration)
    {
        Settings = settings;
        ControlledDescentTerminalSpeed = terminalSpeed;
        ControlledDescentDeceleration = deceleration;
    }

    /// <summary>Gets the effective tuning, with zero jump speed when native jumping is disabled.</summary>
    public NavigationMotorSettings2D Settings { get; }

    /// <summary>Gets whether the profile enables native jump input. Launches also require the body's jump capability.</summary>
    public bool JumpEnabled => Settings.JumpSpeed > Fixed64.Zero;

    /// <summary>Gets whether this profile can honor side-view controlled descent requests.</summary>
    public bool ControlledDescentEnabled => ControlledDescentTerminalSpeed > Fixed64.Zero;

    /// <summary>Gets the configured downward speed magnitude in world units per second, or zero when disabled.</summary>
    public Fixed64 ControlledDescentTerminalSpeed { get; }

    /// <summary>Gets the maximum reduction in downward speed per second, or zero when disabled.</summary>
    public Fixed64 ControlledDescentDeceleration { get; }

    /// <summary>Returns a profile that permits side-view descent control with positive speed and deceleration.</summary>
    public LocomotionProfile2D WithControlledDescent(Fixed64 terminalSpeed, Fixed64 deceleration)
    {
        ChronicleGuard.ThrowIfArgument(terminalSpeed <= Fixed64.Zero, nameof(terminalSpeed));
        ChronicleGuard.ThrowIfArgument(deceleration <= Fixed64.Zero, nameof(deceleration));
        return new LocomotionProfile2D(Settings, terminalSpeed, deceleration);
    }

    /// <summary>Returns a profile with ordinary fall behavior and the same movement and jump tuning.</summary>
    public LocomotionProfile2D WithoutControlledDescent() => new(Settings);

    /// <summary>Returns a profile that disables native jump input and keeps all other tuning.</summary>
    public LocomotionProfile2D WithoutJump() => JumpEnabled
        ? new LocomotionProfile2D(new NavigationMotorSettings2D(
            Settings.MoveSpeed, Settings.TurnRateRadians, Settings.Gravity, Fixed64.Zero, Settings.MaxJumpCount),
            ControlledDescentTerminalSpeed, ControlledDescentDeceleration)
        : this;

    internal void Validate(NavigationMode2D mode)
    {
        Settings.Validate(mode);
        ChronicleGuard.ThrowIfArgument((mode == NavigationMode2D.TopDown) & ControlledDescentEnabled,
            nameof(mode), "Controlled descent requires side-view locomotion.");
    }
}
