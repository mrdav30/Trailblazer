//=======================================================================
// WaterControl.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Applies the same liquid response and exposure clock in both dimensions.</summary>
internal static class WaterControl
{
    internal static Fixed64 RetainedSpeed(Fixed64 drag) => FixedMath.Clamp01(Fixed64.One - drag);

    internal static Fixed64 BuoyancyStep(Fixed64 gravityStep, Fixed64 factor) =>
        gravityStep * (factor - Fixed64.One);

    // Use matching units on both sides: travel for spatial, velocity for side-view.
    internal static Fixed64 RejectedBreach(Fixed64 accepted, Fixed64 unassisted) =>
        FixedMath.Min(accepted, FixedMath.Max(Fixed64.Zero, unassisted));

    internal static Fixed64 AdvanceTimer(Fixed64 elapsed, bool submerged, TrailblazerWorldContext? context, Fixed64 recovery)
    {
        // At the surface with a full breath, neither motor needs to read its clock.
        if (!submerged && elapsed == Fixed64.Zero)
            return elapsed;

        if (context == null)
            throw new InvalidOperationException("WaterLocomotion requires an explicit TrailblazerWorldContext.");

        var delta = context.DeltaTime;
        return submerged ? elapsed + delta : FixedMath.Max(Fixed64.Zero, elapsed - delta * recovery);
    }
}
