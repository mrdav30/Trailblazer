//=======================================================================
// MotionAcceptance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Reconciles independent velocity contributions against the same accepted travel on one axis.</summary>
internal static class MotionAcceptance
{
    internal static Fixed64 Component(Fixed64 speed, Fixed64 requested, Fixed64 accepted)
    {
        // Full acceptance includes exact cancellation and speeds below one unit of travel.
        // A collision can reduce an existing contribution, never reverse or amplify it.
        if (requested == accepted)
            return speed;
        if (requested == Fixed64.Zero || (requested < Fixed64.Zero) != (accepted < Fixed64.Zero))
            return Fixed64.Zero;
        if (accepted.Abs() >= requested.Abs())
            return speed;
        Fixed64.TryMultiplyDivide(speed, accepted, requested, out var clipped);
        return clipped;
    }
}
