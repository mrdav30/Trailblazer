//=======================================================================
// FlightControl.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Resolves the vertical flight target and the gravity left after steering in either dimension.</summary>
internal static class FlightControl
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Fixed64 VerticalSpeed(Fixed64 input, Fixed64 ascend, Fixed64 descend) =>
        FixedMath.Clamp(input, -Fixed64.One, Fixed64.One) * (input < Fixed64.Zero ? descend : ascend);

    internal static Fixed64 ResidualGravity(Fixed64 gravityStep, Fixed64 compensation) =>
        gravityStep * (Fixed64.One - FixedMath.Clamp01(compensation));
}
