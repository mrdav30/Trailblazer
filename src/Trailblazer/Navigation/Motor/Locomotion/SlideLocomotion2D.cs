//=======================================================================
// SlideLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Drives side-view motion down a steep, upward-facing support tangent.</summary>
public sealed class SlideLocomotion2D : Locomotion2D
{
    /// <summary>Creates a fresh module with the spatial slide speed and speed control defaults.</summary>
    public static SlideLocomotion2D Default => new(SlideLocomotion.DefaultSlidingSpeed);

    /// <summary>Configures a positive downhill speed and an optional input influence from zero to one.</summary>
    public SlideLocomotion2D(Fixed64 slidingSpeed, Fixed64? speedControl = null)
    {
        SlidingSpeed = slidingSpeed;
        SpeedControl = speedControl ?? SlideLocomotion.DefaultSpeedControl;
        ChronicleGuard.ThrowIfArgument(slidingSpeed <= Fixed64.Zero, nameof(slidingSpeed));
        ChronicleGuard.ThrowIfArgument(SpeedControl < Fixed64.Zero || SpeedControl > Fixed64.One, nameof(speedControl));
    }

    /// <summary>Gets the neutral tangent speed in world units per second before material friction.</summary>
    public Fixed64 SlidingSpeed { get; }

    /// <summary>Gets the fraction of speed added by downhill input or removed by uphill input.</summary>
    public Fixed64 SpeedControl { get; }

    /// <summary>Gets whether the latest committed support selects Slide for free motion.</summary>
    /// <remarks>Requires a fresh steep witness after loading. Water, flight, climbing, certified steps and authored actions take priority.</remarks>
    public bool IsSliding => IsEnabled && Motor?.HasSlideSupport == true && Motor.Locomotion.Fly?.IsFlying != true
        && Motor.Locomotion.Water?.IsInLiquid != true && Motor.Locomotion.Climb?.IsClimbing != true;

    internal SlideLocomotion2D CreateForActor() => new(SlidingSpeed, SpeedControl) { IsEnabled = IsEnabled };

    internal void Restore(SlideLocomotion2D loaded) => RestoreEnablement(loaded);

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        // The witness is host evidence. Only tuning and module enablement survive a load.
        var speed = SlidingSpeed;
        var control = SpeedControl;
        RecordValues.Look(chronicler, ref speed, "SlidingSpeed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref control, "SpeedControl", -Fixed64.One);
        ChronicleGuard.ThrowIfTrue(speed != SlidingSpeed | control != SpeedControl,
            message: "Serialized planar Slide tuning must match the installed profile.");
    }
}
