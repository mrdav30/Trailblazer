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
    private readonly int _frameRate;

    internal GravitasMotionFrame(TrailblazerWorldContext navigation, GravitasWorldContext physics, uint version)
        : this(physics, unchecked(version + 1u))
    {
        // Publication can advance navigation ahead of physics. Compare the step,
        // then track only the physics clock and the body's own collision service.
        ChronicleGuard.ThrowIfTrue((physics.FrameCount == 0) | (physics.DeltaTime != navigation.DeltaTime),
            message: "Advance Gravitas with the same fixed step before preparing motion.");
    }

    // Refresh and carrier lookup must remain on the current distribution, including before step one.
    internal GravitasMotionFrame(GravitasWorldContext physics, uint currentVersion)
    {
        _frame = physics.FrameCount;
        _time = physics.ElapsedTime;
        _expectedVersion = currentVersion;
        // Both clocks could change together after resolution. Accepted velocity
        // must still use the duration that produced the submitted target.
        _frameRate = physics.FrameRate;
    }

    private bool Changed(GravitasWorldContext physics, uint version) =>
        (physics.FrameCount != _frame) | (physics.ElapsedTime != _time)
        | (version != _expectedVersion) | (physics.FrameRate != _frameRate);

    internal void ValidateLookup(GravitasWorldContext physics, uint version) =>
        ChronicleGuard.ThrowIfTrue(Changed(physics, version),
            message: "A contact lookup advanced the physics frame or collision pass.");

    internal void Validate(TrailblazerWorldContext navigation, GravitasWorldContext physics, uint version) =>
        ChronicleGuard.ThrowIfTrue(Changed(physics, version) | (physics.DeltaTime != navigation.DeltaTime),
            message: "Commit after one Gravitas collision pass in the prepared fixed frame.");
}
