//=======================================================================
// WaterLocomotion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Handles water traversal mechanics, including active swimming, buoyancy, water resistance, and breath control.
/// </summary>
/// <remarks>
/// This locomotion module owns liquid-medium runtime state. Active swim input is one capability inside
/// that model alongside passive floating, sinking, breach behavior, and dive-time tracking.
/// Change enablement or populate this module only between traversals.
/// </remarks>
public class WaterLocomotion : LocomotionModule
{
    private TrailblazerWorldContext? _context;

    #region Constants

    /// <summary>
    /// The default duration the scout can hold its breath underwater before drowning begins.
    /// </summary>
    public static readonly Fixed64 DefaultHoldBreathTime = (Fixed64)60;

    /// <summary>
    /// The default amount of breath regenerated per tick when resurfacing.
    /// </summary>
    public static readonly Fixed64 DefaultBreathRegenerateIncrement = (Fixed64)10;

    /// <summary>
    /// The default maximum swimming speed.
    /// </summary>
    public static readonly Fixed64 DefaultMaxSwimSpeed = Fixed64.FromFraction(3, 2);

    /// <summary>
    /// The default maximum sideways swimming speed.
    /// </summary>
    public static readonly Fixed64 DefaultMaxSwimSidewaysSpeed = (Fixed64)1d;

    /// <summary>
    /// The default maximum acceleration while swimming.
    /// </summary>
    public static readonly Fixed64 DefaultMaxSwimAcceleration = (Fixed64)5;

    /// <summary>
    /// The default swim acceleration multiplier.
    /// </summary>
    public static readonly Fixed64 DefaultSwimAccelerationModifier = (Fixed64)1;

    /// <summary>
    /// The default buoyancy factor, controlling how strongly the scout floats in water.
    /// </summary>
    public static readonly Fixed64 DefaultBuoyancyFactor = Fixed64.One;

    /// <summary>
    /// Default multiplier applied to jump force when breaching from water into air.
    /// </summary>
    public static readonly Fixed64 DefaultBreachJumpMultiplier = Fixed64.FromFraction(3, 4);

    #endregion

    #region Configuration State

    /// <summary>
    /// Determines whether the scout can actively swim while in water.
    /// </summary>
    public bool CanSwim = true;

    /// <summary>
    /// Permits a jump from liquid when the root is at or above the reported surface.
    /// Only accepted ascent into Gas beyond ordinary swim motion spends a jump.
    /// </summary>
    public bool CanBreachWater = true;

    /// <summary>
    /// Determines whether the scout can drown if underwater for too long.
    /// </summary>
    public bool CanDrown = true;

    private TrekSpeeds _speeds = TrekSpeeds.FromMaximum(DefaultMaxSwimSpeed);

    /// <summary>Gets or replaces the base speeds for this module between traversals.</summary>
    public TrekSpeeds Speeds
    {
        get => _speeds;
        set
        {
            Owner?.RequireIdleActor();
            _speeds = value;
        }
    }

    /// <summary>The fraction of movement lost to water drag by default.</summary>
    public static readonly Fixed64 DefaultWaterDragFactor = Fixed64.FromFraction(1, 16);

    private Fixed64 _waterDragFactor = DefaultWaterDragFactor;

    /// <summary>Fraction of speed lost in liquid, from zero to one.</summary>
    public Fixed64 WaterDragFactor
    {
        get => _waterDragFactor;
        set
        {
            Owner?.RequireIdleActor();
            ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero | value > Fixed64.One, nameof(value));
            _waterDragFactor = value;
        }
    }

    private Fixed64 _maxSwimSidewaysSpeed = DefaultMaxSwimSidewaysSpeed;

    /// <summary>
    /// The maximum sideways swimming speed. Zero disables strafing while preserving forward, backward and vertical input.
    /// </summary>
    public Fixed64 MaxSwimSidewaysSpeed
    {
        get => _maxSwimSidewaysSpeed;
        set => SetAxisLimit(ref _maxSwimSidewaysSpeed, value);
    }

    /// <summary>
    /// The maximum acceleration while actively swimming.
    /// </summary>
    public Fixed64 MaxWaterAcceleration = DefaultMaxSwimAcceleration;

    /// <summary>
    /// The acceleration multiplier applied to active swimming movement.
    /// </summary>
    public Fixed64 SwimAccelerationModifier = DefaultSwimAccelerationModifier;

    /// <summary>
    /// The buoyancy factor determining how strongly the scout floats or sinks in water.
    /// </summary>
    public Fixed64 BuoyancyFactor = DefaultBuoyancyFactor;

    /// <summary>
    /// Multiplier applied to the jump velocity when the scout breaches water.
    /// Controls how forcefully the scout exits the water.
    /// </summary>
    /// <remarks>
    /// A value less than 1 results in a lower jump arc compared to standard ground jumps.
    /// </remarks>
    public Fixed64 BreachJumpMultiplier = DefaultBreachJumpMultiplier;

    /// <summary>
    /// The maximum time the scout can hold its breath underwater before drowning.
    /// </summary>
    public Fixed64 HoldBreathTime = DefaultHoldBreathTime;

    /// <summary>
    /// The amount of breath the scout regenerates per tick when resurfacing.
    /// </summary>
    public Fixed64 BreathRegenerateIncrement = DefaultBreathRegenerateIncrement;

    #endregion

    #region Transient State

    /// <summary>
    /// Indicates whether the scout is currently under active swimming control.
    /// </summary>
    [Transient]
    public bool IsSwimming { get; set; }

    /// <summary>
    /// Indicates whether the scout is currently diving (fully submerged).
    /// </summary>
    [Transient]
    public bool IsDiving { get; set; }

    /// <summary>
    /// The amount of time the scout has been underwater.
    /// </summary>
    [Transient]
    public Fixed64 UnderwaterTimer { get; set; }

    /// <summary>
    /// Stores the authored swim intent for the active traversal so entry into liquid can resolve after state refresh.
    /// </summary>
    [Transient]
    public bool RequestedSwimThisTraversal { get; set; }

    /// <summary>
    /// The effective maximum acceleration while swimming, factoring in the acceleration modifier.
    /// </summary>
    public Fixed64 MaxSwimAcceleration => MaxWaterAcceleration * SwimAccelerationModifier;

    /// <summary>
    /// Determines whether the scout is drowning due to prolonged underwater exposure.
    /// </summary>
    public bool IsDrowning
    {
        get
        {
            if (!_isEnabled || !CanDrown)
                return false;

            return UnderwaterTimer >= HoldBreathTime;
        }
    }

    #endregion

    /// <summary>
    /// Updates the dive timer, tracking underwater duration and regenerating breath when resurfacing.
    /// </summary>
    public void UpdateDiveTime()
    {
        UnderwaterTimer = WaterControl.AdvanceTimer(UnderwaterTimer, IsDiving, _context, BreathRegenerateIncrement);
    }

    internal void Retune(WaterLocomotion previous)
    {
        IsSwimming = previous.IsSwimming && CanSwim;
        IsDiving = previous.IsDiving;
        UnderwaterTimer = previous.UnderwaterTimer;
    }

    internal override void Detach()
    {
        base.Detach();
        _context = null;
    }

    internal void BindContext(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _context = context;
    }

    /// <inheritdoc />
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            BeginModuleLoad();
        var speeds = _speeds.Record(chronicler);
        var isEnabled = _isEnabled;
        RecordValues.Look(chronicler, ref isEnabled, "IsEnabled", true);
        var canSwim = CanSwim;
        RecordValues.Look(chronicler, ref canSwim, "CanSwim", true);
        var canBreachWater = CanBreachWater;
        RecordValues.Look(chronicler, ref canBreachWater, "CanBreachWater", true);
        var canDrown = CanDrown;
        RecordValues.Look(chronicler, ref canDrown, "CanDrown", true);
        var waterDragFactor = WaterDragFactor;
        RecordValues.Look(chronicler, ref waterDragFactor, "WaterDragFactor", -Fixed64.One);
        var maxSwimSidewaysSpeed = MaxSwimSidewaysSpeed;
        RecordValues.Look(chronicler, ref maxSwimSidewaysSpeed, "MaxSwimSidewaysSpeed", DefaultMaxSwimSidewaysSpeed);
        var maxWaterAcceleration = MaxWaterAcceleration;
        RecordValues.Look(chronicler, ref maxWaterAcceleration, "MaxWaterAcceleration", DefaultMaxSwimAcceleration);
        var swimAccelerationModifier = SwimAccelerationModifier;
        RecordValues.Look(chronicler, ref swimAccelerationModifier, "SwimAccelerationModifier", DefaultSwimAccelerationModifier);
        var buoyancyFactor = BuoyancyFactor;
        RecordValues.Look(chronicler, ref buoyancyFactor, "BuoyancyFactor", DefaultBuoyancyFactor);
        var breachJumpMultiplier = BreachJumpMultiplier;
        RecordValues.Look(chronicler, ref breachJumpMultiplier, "BreachJumpMultiplier", DefaultBreachJumpMultiplier);
        var holdBreathTime = HoldBreathTime;
        RecordValues.Look(chronicler, ref holdBreathTime, "HoldBreathTime", DefaultHoldBreathTime);
        var breathRegenerateIncrement = BreathRegenerateIncrement;
        RecordValues.Look(chronicler, ref breathRegenerateIncrement, "BreathRegenerateIncrement", DefaultBreathRegenerateIncrement);

        bool isSwimming = IsSwimming;
        bool isDiving = IsDiving;
        Fixed64 underwaterTimer = UnderwaterTimer;

        RecordValues.Look(chronicler, ref isSwimming, "IsSwimming", false);
        RecordValues.Look(chronicler, ref isDiving, "IsDiving", false);
        RecordValues.Look(chronicler, ref underwaterTimer, "UnderwaterTimer", Fixed64.Zero);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(maxSwimSidewaysSpeed < Fixed64.Zero | waterDragFactor < Fixed64.Zero | waterDragFactor > Fixed64.One,
                message: "Invalid Water speed limits.");
            _speeds = speeds;
            _isEnabled = isEnabled;
            CanSwim = canSwim;
            CanBreachWater = canBreachWater;
            CanDrown = canDrown;
            _waterDragFactor = waterDragFactor;
            _maxSwimSidewaysSpeed = maxSwimSidewaysSpeed;
            MaxWaterAcceleration = maxWaterAcceleration;
            SwimAccelerationModifier = swimAccelerationModifier;
            BuoyancyFactor = buoyancyFactor;
            BreachJumpMultiplier = breachJumpMultiplier;
            HoldBreathTime = holdBreathTime;
            BreathRegenerateIncrement = breathRegenerateIncrement;
            IsSwimming = isSwimming;
            IsDiving = isDiving;
            UnderwaterTimer = underwaterTimer;

            if (!_isEnabled)
                this.ClearTransientState();
        }
    }
}
