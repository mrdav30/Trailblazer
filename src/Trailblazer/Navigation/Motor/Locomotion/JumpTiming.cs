//=======================================================================
// JumpTiming.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler.Timing;
using FixedMathSharp;
using FixedMathSharp.Chronicler;

namespace Trailblazer.Navigation.Motor;

/// <summary>Defines the inclusive hold window and cooldown boundary for both motor dimensions.</summary>
internal static class JumpTiming
{
    internal static bool CanExtend(ChronicleTimestamp now, ChronicleTimestamp start, Fixed64 duration)
    {
        // Only the height/speed interval is narrow. Even expired jumps can span a wide clock.
        ChronicleDuration elapsed = now - start;
        return elapsed >= ChronicleDuration.Zero && elapsed <= FixedChronicleTime.FromFixed64(duration);
    }

    internal static Fixed64? AdvanceCooldown(Fixed64 elapsed, Fixed64 step, Fixed64 duration)
    {
        elapsed += step;
        return elapsed >= duration ? null : elapsed;
    }
}
