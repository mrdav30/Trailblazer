//=======================================================================
// TrekSpeed.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>A named pace or an absolute request in world units per second. The default is stationary.</summary>
public readonly record struct TrekSpeed
{
    private readonly Fixed64 _unitsPerSecond;

    private TrekSpeed(TrekRate rate, Fixed64 unitsPerSecond = default)
    {
        Rate = rate;
        _unitsPerSecond = unitsPerSecond;
    }

    internal TrekRate Rate { get; }

    /// <summary>Requests no voluntary propulsion.</summary>
    public static TrekSpeed Stationary => default;

    /// <summary>Requests the active set's Slow speed.</summary>
    public static TrekSpeed Slow => new(TrekRate.Slow);

    /// <summary>Requests the active set's Moderate speed.</summary>
    public static TrekSpeed Moderate => new(TrekRate.Moderate);

    /// <summary>Requests the active set's Fast speed.</summary>
    public static TrekSpeed Fast => new(TrekRate.Fast);

    /// <summary>Gets the requested speed before capping, zero for Stationary or null for a moving preset.</summary>
    public Fixed64? UnitsPerSecond => Rate == TrekRate.Stationary ? _unitsPerSecond : null;

    /// <summary>Requests a nonnegative speed. Zero is equivalent to Stationary.</summary>
    public static TrekSpeed FromUnitsPerSecond(Fixed64 unitsPerSecond)
    {
        ChronicleGuard.ThrowIfArgument(unitsPerSecond < Fixed64.Zero, nameof(unitsPerSecond));
        return new(TrekRate.Stationary, unitsPerSecond);
    }
}
