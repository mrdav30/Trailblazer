//=======================================================================
// FlyLocomotion.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;
using Trailblazer.Support;

namespace Trailblazer.Navigation.Motor;

/// <summary>
/// Handles controlled flight movement while the scout is airborne.
/// </summary>
/// <remarks>
/// Flight is distinct from both jumping and falling.
/// It provides active air control, optional gravity cancellation, and controlled ascent or descent.
/// </remarks>
public class FlyLocomotion : LocomotionModule
{
    #region Constants

    /// <summary>
    /// Default maximum horizontal flight speed.
    /// </summary>
    public static readonly Fixed64 DefaultMaxFlySpeed = Fixed64.FromFraction(3, 2);

    /// <summary>
    /// Default maximum upward flight speed.
    /// </summary>
    public static readonly Fixed64 DefaultMaxAscendSpeed = Fixed64.FromFraction(3, 2);

    /// <summary>
    /// Default maximum downward flight speed while actively descending.
    /// </summary>
    public static readonly Fixed64 DefaultMaxDescendSpeed = Fixed64.FromFraction(3, 2);

    /// <summary>
    /// Default acceleration used while actively flying.
    /// </summary>
    public static readonly Fixed64 DefaultMaxFlyAcceleration = (Fixed64)20;

    /// <summary>
    /// Default amount of gravity canceled while actively flying.
    /// </summary>
    public static readonly Fixed64 DefaultGravityCompensation = Fixed64.One;

    #endregion

    #region Configuration State

    /// <summary>
    /// Allows flight when sampled during preparation. Changing this after preparation affects the next request.
    /// </summary>
    public bool CanFly = true;

    private TrekSpeeds _speeds = TrekSpeeds.FromMaximum(DefaultMaxFlySpeed);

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

    private Fixed64 _maxHorizontalSpeed = Fixed64.MaxValue;
    private Fixed64 _maxAscendSpeed = DefaultMaxAscendSpeed;
    private Fixed64 _maxDescendSpeed = DefaultMaxDescendSpeed;

    /// <summary>Limits horizontal thrust before actor effects. Set zero for vertical-only flight.</summary>
    public Fixed64 MaxHorizontalSpeed
    {
        get => _maxHorizontalSpeed;
        set => SetAxisLimit(ref _maxHorizontalSpeed, value);
    }

    /// <summary>Limits upward thrust before actor effects.</summary>
    public Fixed64 MaxAscendSpeed
    {
        get => _maxAscendSpeed;
        set => SetAxisLimit(ref _maxAscendSpeed, value);
    }

    /// <summary>Limits downward thrust before actor effects.</summary>
    public Fixed64 MaxDescendSpeed
    {
        get => _maxDescendSpeed;
        set => SetAxisLimit(ref _maxDescendSpeed, value);
    }

    /// <summary>
    /// The maximum acceleration applied while steering in flight.
    /// </summary>
    public Fixed64 MaxFlyAcceleration = DefaultMaxFlyAcceleration;

    /// <summary>
    /// The amount of gravity canceled while flying, clamped between 0 and 1 by the motor.
    /// </summary>
    public Fixed64 GravityCompensation = DefaultGravityCompensation;

    #endregion

    #region Transient State

    /// <summary>
    /// Indicates whether the last accepted frame retained flight, including a stationary hover.
    /// Use <see cref="NavMotor.HasPendingFlight"/> for the open step.
    /// </summary>
    [Transient]
    public bool IsFlying { get; set; }

    #endregion

    /// <inheritdoc />
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            BeginModuleLoad();
        var speeds = _speeds.Record(chronicler);
        var isEnabled = _isEnabled;
        RecordValues.Look(chronicler, ref isEnabled, "IsEnabled", true);
        var canFly = CanFly;
        RecordValues.Look(chronicler, ref canFly, "CanFly", true);
        var maxHorizontalSpeed = MaxHorizontalSpeed;
        RecordValues.Look(chronicler, ref maxHorizontalSpeed, "MaxHorizontalSpeed", -Fixed64.One);
        var maxAscendSpeed = MaxAscendSpeed;
        RecordValues.Look(chronicler, ref maxAscendSpeed, "MaxAscendSpeed", DefaultMaxAscendSpeed);
        var maxDescendSpeed = MaxDescendSpeed;
        RecordValues.Look(chronicler, ref maxDescendSpeed, "MaxDescendSpeed", DefaultMaxDescendSpeed);
        var maxFlyAcceleration = MaxFlyAcceleration;
        RecordValues.Look(chronicler, ref maxFlyAcceleration, "MaxFlyAcceleration", DefaultMaxFlyAcceleration);
        var gravityCompensation = GravityCompensation;
        RecordValues.Look(chronicler, ref gravityCompensation, "GravityCompensation", DefaultGravityCompensation);

        bool isFlying = IsFlying;
        RecordValues.Look(chronicler, ref isFlying, "IsFlying", false);

        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(maxHorizontalSpeed < Fixed64.Zero | maxAscendSpeed < Fixed64.Zero | maxDescendSpeed < Fixed64.Zero,
                message: "Invalid Fly speed limits.");
            _speeds = speeds;
            _isEnabled = isEnabled;
            CanFly = canFly;
            _maxHorizontalSpeed = maxHorizontalSpeed;
            _maxAscendSpeed = maxAscendSpeed;
            _maxDescendSpeed = maxDescendSpeed;
            MaxFlyAcceleration = maxFlyAcceleration;
            GravityCompensation = gravityCompensation;
            IsFlying = isFlying;

            if (!_isEnabled)
                this.ClearTransientState();
        }
    }
}
