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
    private object? _lifetime;

    internal Fixed64 Capture(TrailblazerWorldContext context)
    {
        var delta = context.CaptureClock(out _frame, out var lifetime);
        // The owning module tracks whether a proposal is open. Reuse the
        // clock token until reset rather than clearing it on every commit.
        if (!ReferenceEquals(_lifetime, lifetime))
            _lifetime = lifetime;
        return delta;
    }

    internal void Validate(TrailblazerWorldContext context)
    {
        context.CaptureClock(out long frame, out var lifetime);
        ChronicleGuard.ThrowIfTrue(_frame != frame || !ReferenceEquals(_lifetime, lifetime),
            message: "The prepared turn belongs to a different fixed frame or clock lifetime.");
    }
}
