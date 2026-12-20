//=======================================================================
// StandaloneTurnFrame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation.Turning;

/// <summary>Guards a host-resolved turn across fixed steps and clock resets.</summary>
internal readonly struct StandaloneTurnFrame
{
    private readonly long _frame;
    private readonly object? _lifetime;

    internal StandaloneTurnFrame(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        _frame = context.FrameCount;
        _lifetime = context.ClockLifetime;
    }

    internal bool IsPrepared => _lifetime != null;

    internal void Validate(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        ChronicleGuard.ThrowIfTrue(_frame != context.FrameCount || !ReferenceEquals(_lifetime, context.ClockLifetime),
            message: "The prepared turn belongs to a different fixed frame or clock lifetime.");
    }
}
