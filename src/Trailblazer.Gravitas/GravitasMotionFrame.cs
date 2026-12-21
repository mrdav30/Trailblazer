//=======================================================================
// GravitasMotionFrame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler.Diagnostics;
using Chronicler.Timing;
using Gravitas;

namespace Trailblazer.Navigation;

/// <summary>Checks that one collision distribution separates target submission from accepted motion.</summary>
internal readonly struct GravitasMotionFrame
{
    private readonly long _frame;
    private readonly ChronicleTimestamp _time;
    private readonly uint _expectedVersion;

    internal GravitasMotionFrame(TrailblazerWorldContext navigation, GravitasWorldContext physics, uint version)
    {
        // Publication can advance navigation ahead of physics. Compare the step,
        // then track only the physics clock and the body's own collision service.
        ChronicleGuard.ThrowIfTrue((physics.FrameCount == 0) | (physics.DeltaTime != navigation.DeltaTime),
            message: "Advance Gravitas with the same fixed step before preparing motion.");
        _frame = physics.FrameCount;
        _time = physics.ElapsedTime;
        _expectedVersion = unchecked(version + 1u);
    }

    internal void Validate(TrailblazerWorldContext navigation, GravitasWorldContext physics, uint version) =>
        ChronicleGuard.ThrowIfTrue((physics.FrameCount != _frame) | (physics.ElapsedTime != _time)
            | (physics.DeltaTime != navigation.DeltaTime) | (version != _expectedVersion),
            message: "Commit after one Gravitas collision pass in the prepared fixed frame.");
}
