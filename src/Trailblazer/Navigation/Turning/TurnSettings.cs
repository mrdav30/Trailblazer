//=======================================================================
// TurnSettings.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <summary>Immutable turning policy shared by top-down and spatial actors. The default value is immediate.</summary>
public readonly partial struct TurnSettings
{
    // Filter new requests independently from snapping the end of an interpolation.
    internal static readonly Fixed64 MinimumTurnDegrees = Fixed64.FromRaw(0x9520000L);
    internal static readonly Fixed64 ArrivalDegrees = Fixed64.FromRaw(0x68DB9L);
    internal static readonly Fixed64 ArrivalRadians = FixedMath.DegToRad(ArrivalDegrees);

    private TurnSettings(TurnMode mode, Fixed64 rate)
    {
        ChronicleGuard.ThrowIfArgument(rate < Fixed64.Zero, nameof(rate));
        Mode = mode;
        Rate = rate;
    }

    /// <summary>How the next enabled step uses <see cref="Rate"/>.</summary>
    public TurnMode Mode { get; }

    /// <summary>Fraction per second for interpolation, radians per second for angular speed, or zero for immediate.</summary>
    public Fixed64 Rate { get; }

    /// <summary>Propose the target this step. The host must still accept it.</summary>
    public static TurnSettings Immediate => default;

    /// <summary>Scale the remaining angle by a nonnegative rate times the fixed timestep, capped at one.</summary>
    public static TurnSettings Interpolated(Fixed64 ratePerSecond) => new(TurnMode.Interpolated, ratePerSecond);

    /// <summary>Limit travel to a nonnegative speed in radians per second. Zero holds orientation.</summary>
    public static TurnSettings AngularSpeed(Fixed64 radiansPerSecond) => new(TurnMode.AngularSpeed, radiansPerSecond);

    // A paused rate must not install a stale heading or spend a waiting request.
    // Persistent requests may still supply their own positive speed override.
    internal bool AcceptsFrameAim => Mode == TurnMode.Immediate || Rate > Fixed64.Zero;

    internal static Fixed64 OverrideRate(Fixed64? rate)
    {
        ChronicleGuard.ThrowIfArgument(rate <= Fixed64.Zero, nameof(rate),
            "Supply a positive override or omit it to follow Settings.");
        return rate.GetValueOrDefault();
    }

    internal Fixed64 Fraction(Fixed64 deltaTime) =>
        Mode == TurnMode.Immediate ? Fixed64.One : FixedMath.Min(Fixed64.One, Rate * deltaTime);
}
