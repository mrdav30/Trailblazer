//=======================================================================
// SlideSpeed.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Resolves slide speeds in the support tangent plane before motor-specific acceleration and carry.</summary>
internal static class SlideSpeed
{
    internal static Fixed64 Downhill(Fixed64 speed, Fixed64 control, Fixed64 alignment, Fixed64 friction) =>
        Scale(speed, Fixed64.One + alignment * control, friction);

    internal static Fixed64 Scale(Fixed64 speed, Fixed64 factor, Fixed64 friction)
    {
        // Friction is a coefficient, not a fraction to subtract. Unit friction halves travel.
        if (!Fixed64.TryMultiplyDivide(speed, factor, Fixed64.One + friction, out var result))
            throw new OverflowException("The requested slide speed is outside the representable range.");
        return result;
    }
}
