//=======================================================================
// TrekSpeed.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Selects a voluntary speed before applying analog input and acceleration.</summary>
internal static class TrekSpeed
{
    // Planar tuning supplies one maximum. Use the spatial default proportions for the lower rates.
    private static readonly Fixed64 Slow = MoveLocomotion.DefaultMaxSlowSpeed / MoveLocomotion.DefaultMaxFastSpeed;
    private static readonly Fixed64 Moderate = MoveLocomotion.DefaultMaxModerateSpeed / MoveLocomotion.DefaultMaxFastSpeed;

    internal static Fixed64 Select(TrekRate rate, Fixed64 slow, Fixed64 moderate, Fixed64 fast) => rate switch
    {
        TrekRate.Slow => slow,
        TrekRate.Moderate => moderate,
        TrekRate.Fast => fast,
        _ => Fixed64.Zero
    };

    internal static Fixed64 Scale(Fixed64 maximum, TrekRate rate) =>
        rate == TrekRate.Fast ? maximum : ScaleReduced(maximum, rate);

    // Keep the default rate free of fixed-point multiplication and ratio initialization.
    private static Fixed64 ScaleReduced(Fixed64 maximum, TrekRate rate) =>
        maximum * Select(rate, Slow, Moderate, Fixed64.One);
}
