//=======================================================================
// WaterLocomotion2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>Controls active swimming, passive liquid motion and breath timing for one planar actor.</summary>
/// <remarks>Host contact determines immersion independently of the route medium. Only side-view uses buoyancy and breach.</remarks>
public sealed class WaterLocomotion2D : Locomotion2D
{
    /// <summary>Creates a fresh module using the spatial swimming and breath defaults.</summary>
    public static WaterLocomotion2D Default => new(WaterLocomotion.DefaultMaxSwimSpeed, WaterLocomotion.DefaultMaxSwimAcceleration);

    /// <summary>Sets a maximum swim speed and positive acceleration. Omitted settings use the spatial defaults.</summary>
    public WaterLocomotion2D(Fixed64 maxSwimSpeed, Fixed64 maxSwimAcceleration, Fixed64? waterDragFactor = null,
        Fixed64? buoyancyFactor = null, Fixed64? breachJumpMultiplier = null, Fixed64? holdBreathTime = null,
        Fixed64? breathRegenerateIncrement = null, bool canSwim = true, bool canBreachWater = true, bool canDrown = true)
        : this(TrekSpeeds.FromMaximum(maxSwimSpeed), maxSwimAcceleration, waterDragFactor, buoyancyFactor,
            breachJumpMultiplier, holdBreathTime, breathRegenerateIncrement,
            canSwim, canBreachWater, canDrown) { }

    /// <summary>Creates a module with explicit Slow, Moderate and Fast presets.</summary>
    public static WaterLocomotion2D WithSpeeds(TrekSpeeds speeds, Fixed64 maxSwimAcceleration, Fixed64? waterDragFactor = null,
        Fixed64? buoyancyFactor = null, Fixed64? breachJumpMultiplier = null, Fixed64? holdBreathTime = null,
        Fixed64? breathRegenerateIncrement = null, bool canSwim = true, bool canBreachWater = true, bool canDrown = true) =>
        new(speeds, maxSwimAcceleration, waterDragFactor, buoyancyFactor,
            breachJumpMultiplier, holdBreathTime, breathRegenerateIncrement,
            canSwim, canBreachWater, canDrown);

    private WaterLocomotion2D(TrekSpeeds speeds, Fixed64 maxSwimAcceleration, Fixed64? waterDragFactor,
        Fixed64? buoyancyFactor, Fixed64? breachJumpMultiplier, Fixed64? holdBreathTime,
        Fixed64? breathRegenerateIncrement, bool canSwim, bool canBreachWater, bool canDrown)
    {
        Speeds = speeds;
        MaxSwimAcceleration = maxSwimAcceleration;
        WaterDragFactor = waterDragFactor ?? WaterLocomotion.DefaultWaterDragFactor;
        BuoyancyFactor = buoyancyFactor ?? WaterLocomotion.DefaultBuoyancyFactor;
        BreachJumpMultiplier = breachJumpMultiplier ?? WaterLocomotion.DefaultBreachJumpMultiplier;
        HoldBreathTime = holdBreathTime ?? WaterLocomotion.DefaultHoldBreathTime;
        BreathRegenerateIncrement = breathRegenerateIncrement ?? WaterLocomotion.DefaultBreathRegenerateIncrement;
        CanSwim = canSwim;
        CanBreachWater = canBreachWater;
        CanDrown = canDrown;
        ChronicleGuard.ThrowIfArgument(MaxSwimAcceleration <= Fixed64.Zero, nameof(maxSwimAcceleration));
        ChronicleGuard.ThrowIfArgument(WaterDragFactor < Fixed64.Zero || WaterDragFactor > Fixed64.One, nameof(waterDragFactor));
        ChronicleGuard.ThrowIfArgument(BuoyancyFactor < Fixed64.Zero, nameof(buoyancyFactor));
        ChronicleGuard.ThrowIfArgument(BreachJumpMultiplier <= Fixed64.Zero, nameof(breachJumpMultiplier));
        ChronicleGuard.ThrowIfArgument(HoldBreathTime <= Fixed64.Zero, nameof(holdBreathTime));
        ChronicleGuard.ThrowIfArgument(BreathRegenerateIncrement < Fixed64.Zero, nameof(breathRegenerateIncrement));
    }

    /// <summary>Gets the base speeds before directional limits and actor effects.</summary>
    public TrekSpeeds Speeds { get; }

    /// <summary>Gets the acceleration limit in units per second squared.</summary>
    public Fixed64 MaxSwimAcceleration { get; }

    /// <summary>Gets the fraction of requested swim speed removed by drag, from zero to one.</summary>
    public Fixed64 WaterDragFactor { get; }

    /// <summary>Gets the fraction of gravity offset by buoyancy. Values above one lift the actor.</summary>
    public Fixed64 BuoyancyFactor { get; }

    /// <summary>Gets the multiplier applied to jump speed when leaving the surface.</summary>
    public Fixed64 BreachJumpMultiplier { get; }

    /// <summary>Gets how many seconds of exposure trigger drowning.</summary>
    public Fixed64 HoldBreathTime { get; }

    /// <summary>Gets the seconds of exposure recovered per second at the surface.</summary>
    public Fixed64 BreathRegenerateIncrement { get; }

    /// <summary>Gets whether this module permits active swimming. Passive motion and breath timing remain independent.</summary>
    public bool CanSwim { get; }

    /// <summary>Gets whether side-view jump input may breach the surface.</summary>
    public bool CanBreachWater { get; }

    /// <summary>Gets whether exhausting the breath allowance can signal drowning.</summary>
    public bool CanDrown { get; }

    internal WaterState2D State;

    /// <summary>Gets whether the module retains liquid motion, including passive motion.</summary>
    public bool IsInLiquid => State.InLiquid;

    /// <summary>Gets whether active swim control is engaged.</summary>
    public bool IsSwimming => State.Swimming;

    /// <summary>Gets whether the actor is submerged.</summary>
    public bool IsDiving => State.Diving;

    /// <summary>Gets whether liquid exposure has exhausted the actor's breath allowance.</summary>
    public bool IsDrowning => IsInLiquid && CanDrown && UnderwaterTimer >= HoldBreathTime;

    /// <summary>Gets the accepted velocity retained for the next liquid step.</summary>
    public Vector2d FrameVelocity => State.Velocity;

    /// <summary>Gets accumulated underwater exposure in seconds after recovery.</summary>
    public Fixed64 UnderwaterTimer => State.Timer;

    [Transient]
    internal WaterState2D Continuation
    {
        get => State;
        private set
        {
            RequireMutable();
            RequireCompatible(value, IsEnabled);
            if (Motor != null && value.InLiquid)
                Motor.ValidateWater(value, Motor.Handler.Profile, Motor.Handler.VerticalVelocity, Motor.Handler.JumpCount,
                    Motor.IsGrounded | Motor.CurrentState.CaptureCarrier().HasValue);
            State = value;
        }
    }

    internal override void ClearState() => State = default;

    internal WaterLocomotion2D CreateForActor() => new(Speeds, MaxSwimAcceleration, WaterDragFactor,
        BuoyancyFactor, BreachJumpMultiplier, HoldBreathTime, BreathRegenerateIncrement, CanSwim, CanBreachWater, CanDrown)
    { IsEnabled = IsEnabled };

    internal void Retune(WaterLocomotion2D? previous)
    {
        State = IsEnabled ? previous?.State ?? default : default;
        State.Swimming &= CanSwim;
    }

    internal void Restore(WaterLocomotion2D loaded)
    {
        RestoreEnablement(loaded);
        State = loaded.State;
    }

    private void RequireCompatible(in WaterState2D state, bool enabled)
    {
        // Missing evidence can suspend a positive timer, but cannot sustain motion or a dive.
        ChronicleGuard.ThrowIfTrue(state.Timer < Fixed64.Zero | (!enabled & (state.InLiquid | state.Timer != Fixed64.Zero))
            | (!state.InLiquid & (state.Swimming | state.Diving | state.Velocity != Vector2d.Zero))
            | (state.Swimming & !CanSwim) | !state.Velocity.TryGetMagnitudeCeiling(out _),
            message: "Water continuation conflicts with the module or its liquid state.");
    }

    private protected override void RecordState(IChronicler chronicler, bool enabled)
    {
        RecordTuning(chronicler);
        var state = State;
        bool? liquid = state.InLiquid, swimming = state.Swimming, diving = state.Diving;
        RecordValues.Look(chronicler, ref liquid, "IsInLiquid", null);
        RecordValues.Look(chronicler, ref swimming, "IsSwimming", null);
        RecordValues.Look(chronicler, ref diving, "IsDiving", null);
        RecordValues.Look(chronicler, ref state.Timer, "UnderwaterTimer", -Fixed64.One);
        RecordValues.Look(chronicler, ref state.Velocity, "FrameVelocity", new Vector2d(Fixed64.MaxValue, Fixed64.MaxValue));
        ChronicleGuard.ThrowIfTrue(!liquid.HasValue | !swimming.HasValue | !diving.HasValue,
            message: "Missing planar Water continuation.");
        state.InLiquid = liquid.GetValueOrDefault();
        state.Swimming = swimming.GetValueOrDefault();
        state.Diving = diving.GetValueOrDefault();
        RequireCompatible(state, enabled);
        if (chronicler.Mode == SerializationMode.Loading)
            State = state;
    }

    private void RecordTuning(IChronicler chronicler)
    {
        var expected = (Speeds, MaxSwimAcceleration, WaterDragFactor, BuoyancyFactor, BreachJumpMultiplier,
            HoldBreathTime, BreathRegenerateIncrement);
        var (speed, acceleration, drag, buoyancy, breach, hold, recovery) = expected;
        bool? swim = CanSwim, jump = CanBreachWater, drown = CanDrown;
        speed = Speeds.Record(chronicler);
        RecordValues.Look(chronicler, ref acceleration, "MaxSwimAcceleration", Fixed64.Zero);
        RecordValues.Look(chronicler, ref drag, "WaterDragFactor", -Fixed64.One);
        RecordValues.Look(chronicler, ref buoyancy, "BuoyancyFactor", -Fixed64.One);
        RecordValues.Look(chronicler, ref breach, "BreachJumpMultiplier", Fixed64.Zero);
        RecordValues.Look(chronicler, ref hold, "HoldBreathTime", Fixed64.Zero);
        RecordValues.Look(chronicler, ref recovery, "BreathRegenerateIncrement", -Fixed64.One);
        RecordValues.Look(chronicler, ref swim, "CanSwim", null);
        RecordValues.Look(chronicler, ref jump, "CanBreachWater", null);
        RecordValues.Look(chronicler, ref drown, "CanDrown", null);
        ChronicleGuard.ThrowIfTrue(!expected.Equals((speed, acceleration, drag, buoyancy, breach, hold, recovery))
            | swim != CanSwim | jump != CanBreachWater | drown != CanDrown,
            message: "Serialized planar Water tuning must match the installed profile.");
    }
}
