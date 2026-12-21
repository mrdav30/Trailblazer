//=======================================================================
// LocomotionProfile.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Describes the installed locomotion modules for one actor's motor.
/// </summary>
/// <remarks>Modules carry live state. Use <see cref="CreateForActor"/> to reuse tuning on another actor.</remarks>
public sealed class LocomotionProfile
{
    /// <summary>
    /// Initializes a new locomotion profile.
    /// </summary>
    public LocomotionProfile(
        MoveLocomotion move,
        FallLocomotion fall,
        PlatformLocomotion? platform = null,
        JumpLocomotion? jump = null,
        SlideLocomotion? slide = null,
        WaterLocomotion? water = null,
        FlyLocomotion? fly = null,
        ClimbLocomotion? climb = null)
    {
        Move = move ?? throw new ArgumentNullException(nameof(move));
        Fall = fall ?? throw new ArgumentNullException(nameof(fall));
        Platform = platform ?? new PlatformLocomotion();
        Jump = jump;
        Slide = slide;
        Water = water;
        Fly = fly;
        Climb = climb;
    }

    /// <summary>
    /// Core movement configuration for the motor.
    /// </summary>
    public MoveLocomotion Move { get; }

    /// <summary>
    /// Fall-state configuration for the motor.
    /// </summary>
    public FallLocomotion Fall { get; }

    /// <summary>
    /// Required moving-platform locomotion.
    /// </summary>
    public PlatformLocomotion Platform { get; }

    /// <summary>
    /// Optional jump locomotion.
    /// </summary>
    public JumpLocomotion? Jump { get; }

    /// <summary>
    /// Optional slide locomotion.
    /// </summary>
    public SlideLocomotion? Slide { get; }

    /// <summary>
    /// Optional water locomotion.
    /// </summary>
    public WaterLocomotion? Water { get; }

    /// <summary>
    /// Optional flight locomotion.
    /// </summary>
    public FlyLocomotion? Fly { get; }

    /// <summary>
    /// Optional climb locomotion.
    /// </summary>
    public ClimbLocomotion? Climb { get; }

    /// <summary>
    /// Gets the installed locomotion flags for this profile.
    /// </summary>
    public LocomotionKind InstalledKinds
    {
        get
        {
            LocomotionKind result = LocomotionKind.Core;

            if (Jump != null)
                result |= LocomotionKind.Jump;

            if (Slide != null)
                result |= LocomotionKind.Slide;

            if (Water != null)
                result |= LocomotionKind.Water;

            if (Fly != null)
                result |= LocomotionKind.Fly;

            if (Climb != null)
                result |= LocomotionKind.Climb;

            return result;
        }
    }

    // Installing an unmodified profile needs the same fresh slots as a
    // fluent builder, without allocating a temporary builder for each actor.
    private LocomotionProfile(bool includeOptional)
    {
        (Move, Fall, Platform, Jump, Slide, Water, Fly, Climb) = CreateModules(includeOptional);
    }

    internal static (MoveLocomotion, FallLocomotion, PlatformLocomotion, JumpLocomotion?,
        SlideLocomotion?, WaterLocomotion?, FlyLocomotion?, ClimbLocomotion?) CreateModules(bool includeOptional)
    {
        var move = new MoveLocomotion();
        var fall = new FallLocomotion();
        var platform = new PlatformLocomotion();
        if (!includeOptional)
            return (move, fall, platform, null, null, null, null, null);
        return (move, fall, platform, new JumpLocomotion(), new SlideLocomotion(),
            new WaterLocomotion(), new FlyLocomotion(), new ClimbLocomotion());
    }

    /// <summary>
    /// Creates the default profile with all built-in locomotions installed.
    /// </summary>
    public static LocomotionProfile CreateDefault()
    {
        return new LocomotionProfile(includeOptional: true);
    }

    /// <summary>
    /// Creates a minimal profile with only required locomotion behavior installed.
    /// </summary>
    public static LocomotionProfile CreateCoreOnly()
    {
        return new LocomotionProfile(includeOptional: false);
    }

    /// <summary>Creates fresh modules with the same built-in tuning, enabled flags and installed kinds.</summary>
    /// <remarks>
    /// Runtime state, world bindings and the host's climb resolver stay with the original actor.
    /// A derived module contributes only its built-in settings. Use a host factory for custom types.
    /// </remarks>
    public LocomotionProfile CreateForActor() => new(
        new MoveLocomotion(Move.SlopeSpeedMultiplier)
        {
            IsEnabled = Move.IsEnabled,
            MaxSlowSpeed = Move.MaxSlowSpeed,
            MaxModerateSpeed = Move.MaxModerateSpeed,
            MaxFastSpeed = Move.MaxFastSpeed,
            MaxSidewaysSpeed = Move.MaxSidewaysSpeed,
            MaxBackwardsSpeed = Move.MaxBackwardsSpeed,
            MaxGroundAcceleration = Move.MaxGroundAcceleration,
            MaxAirAcceleration = Move.MaxAirAcceleration,
            MoveSpeedMultiplier = Move.MoveSpeedMultiplier,
            ModifySpeedOnSlope = Move.ModifySpeedOnSlope,
            SlopeLimit = Move.SlopeLimit,
            WaterDragFactor = Move.WaterDragFactor
        },
        new FallLocomotion
        {
            IsEnabled = Fall.IsEnabled,
            MaxFallHeight = Fall.MaxFallHeight,
            FallControlMultiplier = Fall.FallControlMultiplier,
            CanControlDescent = Fall.CanControlDescent,
            ControlledDescentTerminalSpeed = Fall.ControlledDescentTerminalSpeed,
            ControlledDescentDeceleration = Fall.ControlledDescentDeceleration,
            ControlledDescentControlMultiplier = Fall.ControlledDescentControlMultiplier
        },
        new PlatformLocomotion
        {
            IsEnabled = Platform.IsEnabled,
            HeightAdjust = Platform.HeightAdjust
        },
        Jump == null ? null : new JumpLocomotion
        {
            IsEnabled = Jump.IsEnabled,
            MaxJumpCount = Jump.MaxJumpCount,
            CooldownTime = Jump.CooldownTime,
            AvoidGroundingTimer = Jump.AvoidGroundingTimer,
            BaseJumpHeight = Jump.BaseJumpHeight,
            ExtraJumpHeight = Jump.ExtraJumpHeight,
            JumpControlMultiplier = Jump.JumpControlMultiplier,
            PerpendicularJumpAmount = Jump.PerpendicularJumpAmount,
            SteepPerpendicularJumpAmount = Jump.SteepPerpendicularJumpAmount
        },
        Slide == null ? null : new SlideLocomotion
        {
            IsEnabled = Slide.IsEnabled,
            SlidingSpeed = Slide.SlidingSpeed,
            SidewaysControl = Slide.SidewaysControl,
            SpeedControl = Slide.SpeedControl
        },
        Water == null ? null : new WaterLocomotion
        {
            IsEnabled = Water.IsEnabled,
            CanSwim = Water.CanSwim,
            CanBreachWater = Water.CanBreachWater,
            CanDrown = Water.CanDrown,
            MaxSwimSpeed = Water.MaxSwimSpeed,
            MaxSwimSidewaysSpeed = Water.MaxSwimSidewaysSpeed,
            MaxWaterAcceleration = Water.MaxWaterAcceleration,
            SwimAccelerationModifier = Water.SwimAccelerationModifier,
            BuoyancyFactor = Water.BuoyancyFactor,
            BreachJumpMultiplier = Water.BreachJumpMultiplier,
            HoldBreathTime = Water.HoldBreathTime,
            BreathRegenerateIncrement = Water.BreathRegenerateIncrement
        },
        Fly == null ? null : new FlyLocomotion
        {
            IsEnabled = Fly.IsEnabled,
            CanFly = Fly.CanFly,
            MaxFlySpeed = Fly.MaxFlySpeed,
            MaxAscendSpeed = Fly.MaxAscendSpeed,
            MaxDescendSpeed = Fly.MaxDescendSpeed,
            MaxFlyAcceleration = Fly.MaxFlyAcceleration,
            GravityCompensation = Fly.GravityCompensation
        },
        Climb == null ? null : new ClimbLocomotion
        {
            IsEnabled = Climb.IsEnabled,
            CanClimb = Climb.CanClimb,
            MaxClimbSpeed = Climb.MaxClimbSpeed,
            MaxClimbAcceleration = Climb.MaxClimbAcceleration,
            GravityCompensationWhileClimbing = Climb.GravityCompensationWhileClimbing,
            ClimbStartTolerance = Climb.ClimbStartTolerance,
            AllowLateralTraverse = Climb.AllowLateralTraverse,
            ValidateActiveMantleWithHost = Climb.ValidateActiveMantleWithHost
        });
}
