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
        : this(settings, null, null, null, null, null, null, null, null) { }

    private LocomotionProfile2D(NavigationMotorSettings2D settings, MoveLocomotion2D? move, JumpLocomotion2D? jump,
        FallLocomotion2D? fall, PlatformLocomotion2D? platform, SlideLocomotion2D? slide, FlyLocomotion2D? fly,
        WaterLocomotion2D? water, ClimbLocomotion2D? climb)
    {
        Settings = settings;
        Move = move ?? new MoveLocomotion2D();
        Jump = jump ?? (settings.JumpSpeed > Fixed64.Zero ? new JumpLocomotion2D() : null);
        if (settings.Mode == NavigationMode2D.SideView)
        {
            platform ??= new PlatformLocomotion2D(transferOnJump: false);
            fall ??= new FallLocomotion2D();
        }
        Platform = platform;
        Fall = fall;
        Slide = slide;
        Fly = fly;
        Water = water;
        Climb = climb;
    }

    /// <summary>Gets the motor settings. Zero jump speed means no Jump module is installed.</summary>
    public NavigationMotorSettings2D Settings { get; }

    /// <summary>Creates fresh modules with the same tuning and enablement and no actor state.</summary>
    public LocomotionProfile2D CreateForActor()
    {
        ChronicleGuard.ThrowIfNull(Move, nameof(Move));
        return new LocomotionProfile2D(Settings, Move.CreateForActor(), Jump?.CreateForActor(), Fall?.CreateForActor(),
            Platform?.CreateForActor(), Slide?.CreateForActor(), Fly?.CreateForActor(), Water?.CreateForActor(), Climb?.CreateForActor());
    }

    /// <summary>Gets the installed locomotion kinds.</summary>
    public LocomotionKind InstalledKinds => LocomotionKind.Move
        | (Platform == null ? LocomotionKind.None : LocomotionKind.Platform)
        | (Jump == null ? LocomotionKind.None : LocomotionKind.Jump)
        | (Fall == null ? LocomotionKind.None : LocomotionKind.Fall)
        | (Slide == null ? LocomotionKind.None : LocomotionKind.Slide)
        | (Water == null ? LocomotionKind.None : LocomotionKind.Water)
        | (Fly == null ? LocomotionKind.None : LocomotionKind.Fly)
        | (Climb == null ? LocomotionKind.None : LocomotionKind.Climb);

    /// <summary>Gets the required immediate or gradual movement module.</summary>
    public MoveLocomotion2D Move { get; }

    /// <summary>Enables gradual movement using the spatial acceleration defaults.</summary>
    public LocomotionProfile2D WithMove() => WithMove(MoveLocomotion2D.Default);

    /// <summary>Replaces movement tuning. Pass null to restore immediate response.</summary>
    public LocomotionProfile2D WithMove(MoveLocomotion2D? move) => new(Settings, move, Jump, Fall, Platform, Slide, Fly, Water, Climb);

    /// <summary>Gets the side-view carrier module. By default it applies carry only.</summary>
    public PlatformLocomotion2D? Platform { get; }

    /// <summary>Enables horizontal carrier velocity transfer on accepted side-view jumps.</summary>
    public LocomotionProfile2D WithPlatform() => WithPlatform(new PlatformLocomotion2D());

    /// <summary>Replaces carrier tuning. Pass null to restore carry without jump transfer.</summary>
    public LocomotionProfile2D WithPlatform(PlatformLocomotion2D? platform) => new(Settings, Move, Jump, Fall, platform, Slide, Fly, Water, Climb);

    /// <summary>Gets the jump module, or null when jump speed is zero.</summary>
    public JumpLocomotion2D? Jump { get; }

    /// <summary>Enables directed impulses and held jumps with spatial default tuning.</summary>
    public LocomotionProfile2D WithJump() => WithJump(JumpLocomotion2D.Default);

    /// <summary>Uses tuned impulses with a positive jump speed. Pass null to restore settings-only jumps.</summary>
    public LocomotionProfile2D WithJump(JumpLocomotion2D? jump)
    {
        ChronicleGuard.ThrowIfArgument(jump != null && Jump == null, nameof(jump), "Jump tuning requires a positive jump speed.");
        return new LocomotionProfile2D(Settings, Move, jump, Fall, Platform, Slide, Fly, Water, Climb);
    }

    /// <summary>Gets whether the profile enables native jump input. Launches also require the body's jump capability.</summary>
    public bool JumpEnabled => Jump?.IsEnabled == true;

    /// <summary>Gets the required side-view Fall module, or null for top-down motion.</summary>
    public FallLocomotion2D? Fall { get; }

    /// <summary>Installs a fresh Fall module with the current controlled descent tuning.</summary>
    public LocomotionProfile2D WithFall() => WithFall(Fall?.CreateForActor() ?? FallLocomotion2D.Default);

    /// <summary>Replaces Fall tuning. Pass null to restore ordinary descent without control.</summary>
    public LocomotionProfile2D WithFall(FallLocomotion2D? fall) => new(Settings, Move, Jump, fall, Platform, Slide, Fly, Water, Climb);

    /// <summary>Gets optional steep-slope locomotion for side-view actors.</summary>
    public SlideLocomotion2D? Slide { get; }

    /// <summary>Installs side-view Slide with custom tuning or fresh spatial defaults.</summary>
    public LocomotionProfile2D WithSlide(SlideLocomotion2D? slide = null) =>
        new(Settings, Move, Jump, Fall, Platform, slide ?? SlideLocomotion2D.Default, Fly, Water, Climb);

    /// <summary>Removes Slide and restores ordinary airborne motion over steep surfaces.</summary>
    public LocomotionProfile2D WithoutSlide() => new(Settings, Move, Jump, Fall, Platform, null, Fly, Water, Climb);

    /// <summary>Gets the optional swimming, buoyancy and breath module for either mode.</summary>
    public WaterLocomotion2D? Water { get; }

    /// <summary>Installs Water with custom tuning or fresh spatial defaults.</summary>
    public LocomotionProfile2D WithWater(WaterLocomotion2D? water = null) =>
        new(Settings, Move, Jump, Fall, Platform, Slide, Fly, water ?? WaterLocomotion2D.Default, Climb);

    /// <summary>Installs Water with explicit base speeds and the remaining defaults.</summary>
    public LocomotionProfile2D WithWater(TrekSpeeds speeds) =>
        WithWater(WaterLocomotion2D.WithSpeeds(speeds, WaterLocomotion.DefaultMaxSwimAcceleration));

    /// <summary>Removes Water without changing the actor's other modules.</summary>
    public LocomotionProfile2D WithoutWater() => new(Settings, Move, Jump, Fall, Platform, Slide, Fly, null, Climb);

    /// <summary>Gets optional controlled flight for top-down and side-view actors.</summary>
    public FlyLocomotion2D? Fly { get; }

    /// <summary>Installs Fly with custom tuning or fresh spatial defaults. The host admits each flight step.</summary>
    public LocomotionProfile2D WithFly(FlyLocomotion2D? fly = null) =>
        new(Settings, Move, Jump, Fall, Platform, Slide, fly ?? FlyLocomotion2D.Default, Water, Climb);

    /// <summary>Installs Fly with explicit base speeds and the remaining defaults.</summary>
    public LocomotionProfile2D WithFly(TrekSpeeds speeds) =>
        WithFly(FlyLocomotion2D.WithSpeeds(speeds, FlyLocomotion.DefaultMaxFlyAcceleration));

    /// <summary>Removes controlled flight without changing the actor's other modules.</summary>
    public LocomotionProfile2D WithoutFly() => new(Settings, Move, Jump, Fall, Platform, Slide, null, Water, Climb);

    /// <summary>Gets the optional side-view attachment and mantle module.</summary>
    public ClimbLocomotion2D? Climb { get; }

    /// <summary>Installs Climb with custom tuning or fresh spatial defaults.</summary>
    public LocomotionProfile2D WithClimb(ClimbLocomotion2D? climb = null) =>
        new(Settings, Move, Jump, Fall, Platform, Slide, Fly, Water, climb ?? ClimbLocomotion2D.Default);

    /// <summary>Installs Climb with explicit base speeds and the remaining defaults.</summary>
    public LocomotionProfile2D WithClimb(TrekSpeeds speeds) =>
        WithClimb(ClimbLocomotion2D.WithSpeeds(speeds, ClimbLocomotion.DefaultMaxClimbAcceleration));

    /// <summary>Removes Climb without changing the actor's other modules.</summary>
    public LocomotionProfile2D WithoutClimb() => new(Settings, Move, Jump, Fall, Platform, Slide, Fly, Water, null);

    /// <summary>Gets whether this profile can honor side-view controlled descent requests.</summary>
    public bool ControlledDescentEnabled => Fall is { IsEnabled: true, CanControlDescent: true };

    /// <summary>Gets the configured downward speed magnitude in world units per second, or zero when unconfigured.</summary>
    public Fixed64 ControlledDescentTerminalSpeed => Fall?.ControlledDescentTerminalSpeed ?? Fixed64.Zero;

    /// <summary>Gets the maximum reduction in downward speed per second, or zero when unconfigured.</summary>
    public Fixed64 ControlledDescentDeceleration => Fall?.ControlledDescentDeceleration ?? Fixed64.Zero;

    /// <summary>Gets the manual speed fraction during controlled descent, or zero when unconfigured.</summary>
    public Fixed64 ControlledDescentControlMultiplier => Fall?.ControlledDescentControlMultiplier ?? Fixed64.Zero;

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
        return WithFall((Fall ?? new FallLocomotion2D()).WithControl(terminalSpeed, deceleration, controlMultiplier));
    }

    /// <summary>Returns a profile with ordinary fall behavior and the same movement and jump tuning.</summary>
    public LocomotionProfile2D WithoutControlledDescent() =>
        WithFall(Settings.Mode == NavigationMode2D.TopDown
            ? null : Fall!.WithControl(Fixed64.Zero, Fixed64.Zero, Fixed64.Zero));

    /// <summary>Returns a profile that disables native jump input and keeps all other tuning.</summary>
    public LocomotionProfile2D WithoutJump() => Jump != null
        ? new LocomotionProfile2D(NavigationMotorSettings2D.SideViewWithSpeeds(Settings.Speeds, maxJumpCount: Settings.MaxJumpCount),
            Move, null, Fall, Platform, Slide, Fly, Water, Climb)
        : this;

    internal void Validate(NavigationMode2D mode)
    {
        ChronicleGuard.ThrowIfNull(Move, nameof(Move));
        ChronicleGuard.ThrowIfArgument(Settings.Mode != mode, nameof(mode));
        ChronicleGuard.ThrowIfArgument((mode == NavigationMode2D.TopDown) & (Fall != null | Platform != null | Slide != null | Climb != null),
            nameof(mode), "Fall, Platform, Slide and Climb require side-view locomotion.");
    }
}
