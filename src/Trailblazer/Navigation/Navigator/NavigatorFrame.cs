//=======================================================================
// NavigatorFrame.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Navigation;

/// <summary>Identifies one navigation step and its world and clock lifetimes.</summary>
/// <remarks>Capture before a host lookup and check before publishing its result.
/// A reset invalidates the sample even if the new clock reaches the same frame number.
/// Check the fixed step separately when a result depends on its duration.</remarks>
public readonly struct NavigatorFrame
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

    /// <summary>Captures the current navigation step without advancing simulation.</summary>
    /// <param name="context">The live navigation world.</param>
    /// <returns>A transient frame identity for this world.</returns>
    /// <exception cref="System.ArgumentNullException">The context is null.</exception>
    public static NavigatorFrame Capture(TrailblazerWorldContext context)
    {
        ChronicleGuard.ThrowIfNull(context, nameof(context));
        return new(context);
    }

    internal bool SameStep(in NavigatorFrame other) =>
        ReferenceEquals(Clock, other.Clock) && Frame == other.Frame;

    /// <summary>Checks whether the captured step still belongs to the supplied world.</summary>
    /// <param name="context">The navigation world about to accept the result.</param>
    /// <returns>False after frame advancement, reset or disposal.</returns>
    public bool IsCurrent(TrailblazerWorldContext? context) =>
        context != null && !context.IsDisposed && Spawn == context.World.SpawnToken
        && context.MatchesMotionFrame(Frame, Clock, WorldReset);

    internal void Validate(TrailblazerWorldContext context) =>
        ChronicleGuard.ThrowIfTrue(!IsCurrent(context), message: "The prepared motion belongs to a different frame or lifetime.");
}
