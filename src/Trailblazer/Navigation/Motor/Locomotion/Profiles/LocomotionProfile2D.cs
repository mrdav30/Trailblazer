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
/// <remarks>Modules belong to one actor. Use CreateForActor to reuse tuning for a different motor.</remarks>
public readonly struct LocomotionProfile2D
{
    /// <summary>Creates a profile with native jumping available when the configured jump speed is positive.</summary>
    public LocomotionProfile2D(NavigationMotorSettings2D settings)
        : this(settings, null, null, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero) { }

    private LocomotionProfile2D(NavigationMotorSettings2D settings, MoveLocomotion2D? move, JumpLocomotion2D? jump,
        Fixed64 terminalSpeed, Fixed64 deceleration, Fixed64 controlMultiplier)
    {
        Settings = settings;
        Move = move ?? new MoveLocomotion2D();
        Jump = jump ?? (settings.JumpSpeed > Fixed64.Zero ? new JumpLocomotion2D() : null);
        ControlledDescentTerminalSpeed = terminalSpeed;
        ControlledDescentDeceleration = deceleration;
        ControlledDescentControlMultiplier = controlMultiplier;
    }

    /// <summary>Gets the motor settings. Zero jump speed means no Jump module is installed.</summary>
    public NavigationMotorSettings2D Settings { get; }

    /// <summary>Creates fresh modules with the same tuning and enablement and no actor state.</summary>
    public LocomotionProfile2D CreateForActor()
    {
        ChronicleGuard.ThrowIfNull(Move, nameof(Move));
        return new LocomotionProfile2D(Settings, Move.CreateForActor(), Jump?.CreateForActor(),
            ControlledDescentTerminalSpeed, ControlledDescentDeceleration, ControlledDescentControlMultiplier);
    }

    /// <summary>Gets the installed movement and optional jump kinds.</summary>
    public LocomotionKind InstalledKinds => Jump == null ? LocomotionKind.Move : LocomotionKind.Move | LocomotionKind.Jump;

    /// <summary>Gets the required immediate or gradual movement module.</summary>
    public MoveLocomotion2D Move { get; }

    /// <summary>Enables gradual movement using the spatial acceleration defaults.</summary>
    public LocomotionProfile2D WithMove() => WithMove(MoveLocomotion2D.Default);

    /// <summary>Replaces movement tuning. Pass null to restore immediate response.</summary>
    public LocomotionProfile2D WithMove(MoveLocomotion2D? move) => new(Settings, move, Jump,
        ControlledDescentTerminalSpeed, ControlledDescentDeceleration, ControlledDescentControlMultiplier);

    /// <summary>Gets the jump module, or null when jump speed is zero.</summary>
    public JumpLocomotion2D? Jump { get; }

    /// <summary>Enables directed impulses and held jumps with spatial default tuning.</summary>
    public LocomotionProfile2D WithJump() => WithJump(JumpLocomotion2D.Default);

    /// <summary>Uses tuned impulses with a positive jump speed. Pass null to restore settings-only jumps.</summary>
    public LocomotionProfile2D WithJump(JumpLocomotion2D? jump)
    {
        ChronicleGuard.ThrowIfArgument(jump != null && Jump == null, nameof(jump), "Jump tuning requires a positive jump speed.");
        return new LocomotionProfile2D(Settings, Move, jump, ControlledDescentTerminalSpeed,
            ControlledDescentDeceleration, ControlledDescentControlMultiplier);
    }

    /// <summary>Gets whether the profile enables native jump input. Launches also require the body's jump capability.</summary>
    public bool JumpEnabled => Jump?.IsEnabled == true;

    /// <summary>Gets whether this profile can honor side-view controlled descent requests.</summary>
    public bool ControlledDescentEnabled => ControlledDescentTerminalSpeed > Fixed64.Zero;

    /// <summary>Gets the configured downward speed magnitude in world units per second, or zero when disabled.</summary>
    public Fixed64 ControlledDescentTerminalSpeed { get; }

    /// <summary>Gets the maximum reduction in downward speed per second, or zero when disabled.</summary>
    public Fixed64 ControlledDescentDeceleration { get; }

    /// <summary>Gets the manual speed fraction during controlled descent, or zero when the feature is disabled.</summary>
    public Fixed64 ControlledDescentControlMultiplier { get; }

    /// <summary>Enables side-view descent control with full horizontal steering.</summary>
    public LocomotionProfile2D WithControlledDescent(Fixed64 terminalSpeed, Fixed64 deceleration)
        => WithControlledDescent(terminalSpeed, deceleration, Fixed64.One);

    /// <summary>Enables side-view descent control with adjustable horizontal steering.</summary>
    /// <param name="terminalSpeed">Positive downward speed limit in world units per second.</param>
    /// <param name="deceleration">Positive braking rate in world units per second squared.</param>
    /// <param name="controlMultiplier">Fraction of manual move speed from zero to one, inclusive. Facing is unaffected.</param>
    public LocomotionProfile2D WithControlledDescent(Fixed64 terminalSpeed, Fixed64 deceleration, Fixed64 controlMultiplier)
    {
        ChronicleGuard.ThrowIfArgument(terminalSpeed <= Fixed64.Zero, nameof(terminalSpeed));
        ChronicleGuard.ThrowIfArgument(deceleration <= Fixed64.Zero, nameof(deceleration));
        ChronicleGuard.ThrowIfArgument(controlMultiplier < Fixed64.Zero || controlMultiplier > Fixed64.One,
            nameof(controlMultiplier));
        return new LocomotionProfile2D(Settings, Move, Jump, terminalSpeed, deceleration, controlMultiplier);
    }

    /// <summary>Returns a profile with ordinary fall behavior and the same movement and jump tuning.</summary>
    public LocomotionProfile2D WithoutControlledDescent() => new(Settings, Move, Jump, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero);

    /// <summary>Returns a profile that disables native jump input and keeps all other tuning.</summary>
    public LocomotionProfile2D WithoutJump() => Jump != null
        ? new LocomotionProfile2D(new NavigationMotorSettings2D(
            Settings.MoveSpeed, Settings.TurnRateRadians, Settings.Gravity, Fixed64.Zero, Settings.MaxJumpCount),
            Move, null, ControlledDescentTerminalSpeed, ControlledDescentDeceleration, ControlledDescentControlMultiplier)
        : this;

    internal void Validate(NavigationMode2D mode)
    {
        ChronicleGuard.ThrowIfNull(Move, nameof(Move));
        Settings.Validate(mode);
        ChronicleGuard.ThrowIfArgument((mode == NavigationMode2D.TopDown) & ControlledDescentEnabled,
            nameof(mode), "Controlled descent requires side-view locomotion.");
    }
}
