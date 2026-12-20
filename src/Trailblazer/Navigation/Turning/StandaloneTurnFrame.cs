//=======================================================================
// StandaloneTurnFrame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Turning;

/// <summary>Guards a host-resolved turn across fixed steps and clock resets.</summary>
internal struct StandaloneTurnFrame
{
    private long _frame;
    private ulong _worldReset;
    private object? _lifetime;

    internal Fixed64 Capture(TrailblazerWorldContext context)
    {
        var delta = context.CaptureClock(out _frame, out var lifetime);
        _worldReset = context.WorldResetCount;
        // The owning module tracks whether a proposal is open. Reuse the
        // clock token until reset rather than clearing it on every commit.
        if (!ReferenceEquals(_lifetime, lifetime))
            _lifetime = lifetime;
        return delta;
    }

    internal void Validate(TrailblazerWorldContext context)
    {
        ChronicleGuard.ThrowIfTrue(!context.MatchesMotionFrame(_frame, _lifetime, _worldReset),
            message: "The prepared turn belongs to a different fixed frame, clock lifetime or world reset.");
    }
}
