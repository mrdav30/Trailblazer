//=======================================================================
// MoveLocomotion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Handles the scout's movement, including speed limits, acceleration, and velocity calculations.
/// </summary>
/// <remarks>
/// This locomotion module governs how the scout accelerates, decelerates, and interacts with terrain slopes.
/// It tracks position changes and velocity updates for consistent movement behavior.
/// </remarks>
public class MoveLocomotion : LocomotionModule
{
    #region Constants

    /// <summary>
    /// The minimum velocity threshold below which movement is considered negligible.
    /// </summary>
    public static readonly Fixed64 VelocityEpsilon = Fixed64.FromRaw(0x418938L); //0.001f;

    /// <summary>
    /// Default maximum sideways movement speed.
    /// </summary>
    public static readonly Fixed64 DefaultMaxSidewaysSpeed = Fixed64.FromFraction(3, 20);//2d;

    /// <summary>
    /// Default maximum backward movement speed.
    /// </summary>
    public static readonly Fixed64 DefaultMaxBackwardsSpeed = Fixed64.FromFraction(3, 20);//2d;

    /// <summary>
    /// Default maximum acceleration when moving on the ground.
    /// </summary>
    /// <remarks>
    /// This is timescaled, with a default TimeDelta of `0.03125` this resolves to 1.
    /// </remarks>
    public static readonly Fixed64 DefaultMaxGroundAcceleration = (Fixed64)32;

    /// <summary>
    /// Default maximum acceleration when moving in the air.
    /// </summary>
    /// <remarks>
    /// This is timescaled, with a default TimeDelta of `0.03125` this resolves to `0.625`.
    /// </remarks>
    public static readonly Fixed64 DefaultMaxAirAcceleration = (Fixed64)20;

    /// <summary>
    /// Default slope speed modifier curve, determining speed adjustments based on incline.
    /// </summary>
    /// <remarks>
    /// - Full downward slope (-90°) multiplies speed by 1.5.
    /// - Flat ground (0°) retains full speed.
    /// - Full upward slope (90°) reduces speed to zero.
    /// </remarks>
    public static readonly FixedCurve DefaultSlopeSpeedModifier = CreateDefaultSlopeCurve();

    // Keep the record default independent of the public curve's mutable key array.
    private static readonly FixedCurve RecordSlopeDefault = CreateDefaultSlopeCurve();

    private static FixedCurve CreateDefaultSlopeCurve() => new(FixedCurveMode.Linear,
            new FixedCurveKey((Fixed64)(-90), Fixed64.FromFraction(3, 2)),  // Full downward slope boosts speed 1.5x
            new FixedCurveKey((Fixed64)(-45), Fixed64.FromFraction(6, 5)),  // Moderate downward slope boosts speed 1.2x
            new FixedCurveKey(Fixed64.Zero, Fixed64.One),                  // Flat ground, normal speed
            new FixedCurveKey((Fixed64)45, Fixed64.FromFraction(4, 5)),    // Moderate uphill slows down
            new FixedCurveKey((Fixed64)90, Fixed64.Zero)                   // Full uphill completely stops movement
        );

    /// <summary>
    /// The default maximum slope angle before a surface is considered too steep for normal control.
    /// </summary>
    public static readonly Fixed64 DefaultSlopeLimit = Fixed64.FromRaw(0x2D00000000L); // 45f;

    /// <summary>
    /// The default passive drag factor applied while moving through water.
    /// </summary>
    public static readonly Fixed64 DefaultWaterDragFactor = Fixed64.FromRaw(0x10000000L); // ~0.0625

    #endregion

    #region Configuration State

    /// <summary>Creates a movement module with its own slope curve.</summary>
    public MoveLocomotion() => SlopeSpeedMultiplier = CreateDefaultSlopeCurve();

    internal MoveLocomotion(FixedCurve slope)
    {
        if (slope.Keyframes is not { } keys)
            return;

        // FixedCurve sorts its input in place. Copy the keys afterwards to preserve equal-time ordering.
        SlopeSpeedMultiplier = new FixedCurve(slope.Mode, new FixedCurveKey[keys.Length]);
        keys.CopyTo(SlopeSpeedMultiplier.Keyframes, 0);
    }

    private TrekSpeeds _speeds = TrekSpeeds.Default;

    /// <summary>
    /// Gets or replaces forward speed presets in world units per second.
    /// Retune an installed actor outside traversal and motor callbacks.
    /// </summary>
    public TrekSpeeds Speeds
    {
        get => _speeds;
        set
        {
            Owner?.RequireIdleActor();
            _speeds = value;
        }
    }

    /// <summary>
    /// The maximum sideways speed. Zero disables strafing while preserving forward and backward input.
    /// </summary>
    public Fixed64 MaxSidewaysSpeed = DefaultMaxSidewaysSpeed;

    /// <summary>
    /// The maximum speed when moving backward.
    /// </summary>
    public Fixed64 MaxBackwardsSpeed = DefaultMaxBackwardsSpeed;

    /// <summary>
    /// The maximum acceleration when moving on the ground.
    /// Higher values result in quicker acceleration.
    /// </summary>
    public Fixed64 MaxGroundAcceleration = DefaultMaxGroundAcceleration;

    /// <summary>
    /// The maximum acceleration when moving in the air.
    /// </summary>
    public Fixed64 MaxAirAcceleration = DefaultMaxAirAcceleration;

    /// <summary>
    /// A global multiplier applied to movement speed.
    /// </summary>
    public Fixed64 MoveSpeedMultiplier = Fixed64.One;

    /// <summary>
    /// Determines whether movement speed is adjusted based on the slope of the terrain.
    /// </summary>
    public bool ModifySpeedOnSlope = true;

    /// <summary>
    /// A curve controlling how speed is affected by terrain slope.
    /// </summary>
    public FixedCurve SlopeSpeedMultiplier;

    /// <summary>
    /// The slope angle threshold at which a surface becomes too steep for normal movement control.
    /// </summary>
    public Fixed64 SlopeLimit = DefaultSlopeLimit;

    /// <summary>
    /// Passive drag applied whenever the motor is in water, even if the water locomotion is absent or inactive.
    /// </summary>
    public Fixed64 WaterDragFactor = DefaultWaterDragFactor;

    #endregion

    #region Transient State

    /// <summary>
    /// The motor's working locomotion velocity in world units per second, excluding attached
    /// carry and separately retained <see cref="MotionTransfer.PermaTransfer"/> drift.
    /// </summary>
    /// <remarks>
    /// Finalization derives this from accepted displacement, then applies platform-transfer and ceiling adjustments.
    /// Disabling Move clears its velocity. Later frames can still accumulate gravity or other modules' motion.
    /// It is not an alias for the owning Navigator's committed velocity.
    /// </remarks>
    [Transient]
    public Vector3d FrameVelocity { get; set; }

    #endregion

    #region Serialization

    /// <inheritdoc />
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            BeginModuleLoad();

        // Hosts can restore a standalone Move directly, without a staged handler.
        var speeds = _speeds.Record(chronicler);
        var enabled = _isEnabled;
        var sideways = MaxSidewaysSpeed;
        var backwards = MaxBackwardsSpeed;
        var ground = MaxGroundAcceleration;
        var air = MaxAirAcceleration;
        var multiplier = MoveSpeedMultiplier;
        var modifyOnSlope = ModifySpeedOnSlope;
        var slopeCurve = SlopeSpeedMultiplier;
        var slopeLimit = SlopeLimit;
        var drag = WaterDragFactor;
        RecordValues.Look(chronicler, ref enabled, "IsEnabled", true);
        RecordValues.Look(chronicler, ref sideways, "MaxSidewaysSpeed", DefaultMaxSidewaysSpeed);
        RecordValues.Look(chronicler, ref backwards, "MaxBackwardsSpeed", DefaultMaxBackwardsSpeed);
        RecordValues.Look(chronicler, ref ground, "MaxGroundAcceleration", DefaultMaxGroundAcceleration);
        RecordValues.Look(chronicler, ref air, "MaxAirAcceleration", DefaultMaxAirAcceleration);
        RecordValues.Look(chronicler, ref multiplier, "MoveSpeedMultiplier", Fixed64.One);
        RecordValues.Look(chronicler, ref modifyOnSlope, "ModifySpeedOnSlope", true);
        RecordValues.Look(chronicler, ref slopeCurve, "SlopeSpeedMultiplier",
            chronicler.Mode == SerializationMode.Loading ? CreateDefaultSlopeCurve() : RecordSlopeDefault);
        RecordValues.Look(chronicler, ref slopeLimit, "SlopeLimit", DefaultSlopeLimit);
        RecordValues.Look(chronicler, ref drag, "WaterDragFactor", DefaultWaterDragFactor);

        // Only restore velocity accumulated under the saved enablement. Turning Move off in an
        // enabled record must still clear its old input while a disabled actor's fall can resume.
        Vector3d frameVelocity = FrameVelocity;
        RecordValues.Look(chronicler, ref frameVelocity, enabled ? "FrameVelocity" : "DisabledMoveVelocity", Vector3d.Zero);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(
                sideways < Fixed64.Zero | backwards < Fixed64.Zero | ground < Fixed64.Zero | air < Fixed64.Zero,
                message: "Serialized movement limits must be non-negative.");
            _speeds = speeds;
            _isEnabled = enabled;
            MaxSidewaysSpeed = sideways;
            MaxBackwardsSpeed = backwards;
            MaxGroundAcceleration = ground;
            MaxAirAcceleration = air;
            MoveSpeedMultiplier = multiplier;
            ModifySpeedOnSlope = modifyOnSlope;
            SlopeSpeedMultiplier = slopeCurve;
            SlopeLimit = slopeLimit;
            WaterDragFactor = drag;
            if (!_isEnabled)
                this.ClearTransientState();
            FrameVelocity = frameVelocity;
        }
    }

    #endregion
}
