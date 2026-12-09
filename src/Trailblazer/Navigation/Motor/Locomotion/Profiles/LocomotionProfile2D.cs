//=======================================================================
// LocomotionProfile2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Configures native planar locomotion at setup or between fixed frames.</summary>
/// <remarks>Profiles are immutable and can be reused across actors with independent runtime state.</remarks>
public readonly struct LocomotionProfile2D
{
    /// <summary>Creates a profile with native jumping available when the configured jump speed is positive.</summary>
    public LocomotionProfile2D(NavigationMotorSettings2D settings) => Settings = settings;

    /// <summary>Gets the effective tuning, with zero jump speed when native jumping is disabled.</summary>
    public NavigationMotorSettings2D Settings { get; }

    /// <summary>Gets whether the profile enables native jump input. Launches also require the body's jump capability.</summary>
    public bool JumpEnabled => Settings.JumpSpeed > Fixed64.Zero;

    /// <summary>Returns a profile that disables native jump input and keeps all other tuning.</summary>
    public LocomotionProfile2D WithoutJump() => JumpEnabled
        ? new LocomotionProfile2D(new NavigationMotorSettings2D(
            Settings.MoveSpeed, Settings.TurnRateRadians, Settings.Gravity, Fixed64.Zero, Settings.MaxJumpCount))
        : this;
}
