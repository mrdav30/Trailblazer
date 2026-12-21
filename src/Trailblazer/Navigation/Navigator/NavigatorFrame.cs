//=======================================================================
// NavigatorFrame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation;

/// <summary>Identifies one motion step and the world that can still accept its result.</summary>
internal readonly struct NavigatorFrame
{
    internal readonly long Frame;
    internal readonly object Clock;
    internal readonly long Spawn;
    internal readonly ulong WorldReset;

    private NavigatorFrame(TrailblazerWorldContext context)
    {
        context.CaptureClock(out Frame, out Clock);
        Spawn = context.World.SpawnToken;
        WorldReset = context.WorldResetCount;
    }

    internal static NavigatorFrame Capture(TrailblazerWorldContext context) => new(context);

    internal bool SameStep(in NavigatorFrame other) =>
        ReferenceEquals(Clock, other.Clock) && Frame == other.Frame;

    internal bool IsCurrent(TrailblazerWorldContext context) =>
        !context.IsDisposed && Spawn == context.World.SpawnToken && context.MatchesMotionFrame(Frame, Clock, WorldReset);

    internal void Validate(TrailblazerWorldContext context) =>
        ChronicleGuard.ThrowIfTrue(!IsCurrent(context), message: "The prepared motion belongs to a different frame or lifetime.");
}
