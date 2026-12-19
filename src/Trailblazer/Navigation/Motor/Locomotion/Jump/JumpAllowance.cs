//=======================================================================
// JumpAllowance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Accounts for launches between jump resets in either dimension.</summary>
internal struct JumpAllowance
{
    // Compare travel after fixed-step rounding. Gravity or an existing ascent can explain part of the step.
    internal static bool AcceptsAscent(Fixed64 acceptedTravel, Fixed64 baseTravel) =>
        acceptedTravel > FixedMath.Max(Fixed64.Zero, baseTravel);

    internal int Count { get; set; }

    internal readonly bool IsAscent(Fixed64 vertical) => Count > 0 && vertical > Fixed64.Zero;

    internal readonly bool StartsFall(Fixed64 previous, Fixed64 accepted) =>
        previous >= Fixed64.Zero && accepted < Fixed64.Zero && Count > 0;

    internal readonly bool HasRemaining(int maximum) => Count < maximum;

    /// <summary>Spends a launch and reports whether it exhausted this airtime's allowance.</summary>
    internal bool RegisterLaunch(int maximum)
    {
        Count++;
        return !HasRemaining(maximum);
    }

    internal void Reset() => Count = 0;
}
