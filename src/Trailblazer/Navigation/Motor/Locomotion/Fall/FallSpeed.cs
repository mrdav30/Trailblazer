//=======================================================================
// FallSpeed.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Limits the downward component of the next ordinary airborne velocity.</summary>
internal static class FallSpeed
{
    // Each motor integrates gravity with its own rounding rule before applying the common limit.
    internal static Fixed64 Clamp(Fixed64 nextVelocity, Fixed64? terminalSpeed) =>
        terminalSpeed.HasValue ? FixedMath.Max(nextVelocity, -terminalSpeed.GetValueOrDefault()) : nextVelocity;

    // A full step can round to zero displacement. Keep its integrated speed so gravity accumulates.
    // Clipping can remove downward motion, but an extra host correction cannot accelerate the fall.
    internal static Fixed64 Accept(Fixed64 requested, Fixed64 accepted, bool fullStep) =>
        fullStep ? requested : FixedMath.Clamp(accepted, requested, Fixed64.Zero);
}
