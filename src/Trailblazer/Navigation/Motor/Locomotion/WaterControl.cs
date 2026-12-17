//=======================================================================
// WaterControl.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Applies the same liquid response and exposure clock in both dimensions.</summary>
internal static class WaterControl
{
    internal static Fixed64 RetainedSpeed(Fixed64 drag) => FixedMath.Clamp01(Fixed64.One - drag);

    internal static Fixed64 BuoyancyStep(Fixed64 gravityStep, Fixed64 factor) =>
        gravityStep * (factor - Fixed64.One);

    internal static Fixed64 AdvanceTimer(Fixed64 elapsed, bool submerged, Fixed64 delta, Fixed64 recovery) =>
        submerged ? elapsed + delta
            : FixedMath.Max(Fixed64.Zero, elapsed - delta * recovery);
}
