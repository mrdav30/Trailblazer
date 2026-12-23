//=======================================================================
// TrekSpeed.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>A named pace or an absolute request in world units per second. The default is stationary.</summary>
public readonly record struct TrekSpeed
{
    // All nonnegative raw values, including long.MaxValue, are valid speeds.
    // The three negative tags keep an order to one word in requests and on the wire.
    private readonly long _value;

    private TrekSpeed(long value) => _value = value;

    /// <summary>Requests no voluntary propulsion.</summary>
    public static TrekSpeed Stationary => default;

    /// <summary>Requests the active set's Slow speed.</summary>
    public static TrekSpeed Slow => new(-1);

    /// <summary>Requests the active set's Moderate speed.</summary>
    public static TrekSpeed Moderate => new(-2);

    /// <summary>Requests the active set's Fast speed.</summary>
    public static TrekSpeed Fast => new(-3);

    /// <summary>Gets the requested speed before capping, zero for Stationary or null for a moving preset.</summary>
    public Fixed64? UnitsPerSecond => _value >= 0 ? Fixed64.FromRaw(_value) : null;

    /// <summary>Requests a nonnegative speed. Zero is equivalent to Stationary.</summary>
    public static TrekSpeed FromUnitsPerSecond(Fixed64 unitsPerSecond)
    {
        ChronicleGuard.ThrowIfArgument(unitsPerSecond < Fixed64.Zero, nameof(unitsPerSecond));
        return new(unitsPerSecond.m_rawValue);
    }

    internal Fixed64 Resolve(in TrekSpeeds speeds) =>
        _value == Fast._value ? speeds.Fast :
        _value == Moderate._value ? speeds.Moderate :
        _value == Slow._value ? speeds.Slow : FixedMath.Min(Fixed64.FromRaw(_value), speeds.Fast);

    internal TrekSpeed Record(IChronicler chronicler)
    {
        long value = _value;
        RecordValues.Look(chronicler, ref value, "RequestedSpeed", long.MinValue);
        ChronicleGuard.ThrowIfTrue(value < Fast._value, message: "Missing or invalid speed order.");
        return new(value);
    }
}
