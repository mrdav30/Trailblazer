//=======================================================================
// WorldForces.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using Chronicler;
using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Sets gravity and ordinary fall speed for one Trailblazer world.</summary>
/// <remarks>Reads return the published values. Writes take effect together when the context
/// next calls <see cref="TrailblazerWorldContext.Simulate"/>. Save and restore between frames.</remarks>
public sealed class WorldForces : IRecordable
{
    /// <summary>Default downward acceleration in world units per second squared.</summary>
    public static readonly Fixed64 DefaultGravityForce = Fixed64.FromRaw(0x9CCCCCCCDL);

    /// <summary>Default downward speed limit in world units per second.</summary>
    public static readonly Fixed64 DefaultTerminalVelocity = (Fixed64)53;

    private readonly TrailblazerWorldContext _context;
    private (Fixed64 Gravity, Fixed64? Limit) _current, _next;

    internal WorldForces(TrailblazerWorldContext context)
    {
        _context = context;
        Reset();
    }

    /// <summary>Gets the current downward acceleration or queues a nonnegative magnitude.</summary>
    public Fixed64 GravityForce
    {
        get { _context.ThrowIfDisposed(); return _current.Gravity; }
        set
        {
            _context.ThrowIfDisposed();
            ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero, nameof(value));
            _next.Gravity = value;
        }
    }

    /// <summary>Gets or queues the ordinary downward speed limit. Null removes the limit. Zero stops descent.</summary>
    public Fixed64? TerminalVelocity
    {
        get { _context.ThrowIfDisposed(); return _current.Limit; }
        set
        {
            _context.ThrowIfDisposed();
            ChronicleGuard.ThrowIfArgument(value < Fixed64.Zero, nameof(value));
            _next.Limit = value;
        }
    }

    // Motor preparation already validated its context. Share the published pair without
    // rechecking world lifetime for every gravity and limit read in that same step.
    internal ref readonly (Fixed64 Gravity, Fixed64? Limit) Current => ref _current;

    internal void EnsureAvailable() => _context.ThrowIfDisposed();

    internal void Publish() => _current = _next;

    internal void Reset() => _current = _next = (DefaultGravityForce, DefaultTerminalVelocity);

    /// <summary>Records both published and queued values so the next frame resumes the same environment.</summary>
    public void RecordData(IChronicler chronicler)
    {
        _context.ThrowIfDisposed();
        ChronicleGuard.ThrowIfTrue(_context.IsFixedFrameOpen, message: "Record world forces between fixed frames.");
        var current = _current;
        var next = _next;
        RecordPair(chronicler, ref current, "GravityForce", "TerminalVelocity", "Uncapped");
        RecordPair(chronicler, ref next, "NextGravityForce", "NextTerminalVelocity", "NextUncapped");
        if (chronicler.Mode == SerializationMode.Loading)
        {
            _current = current;
            _next = next;
        }
    }

    // An explicit flag distinguishes uncapped from a real zero limit. Require even zero-valued fields.
    internal static void RecordPair(IChronicler chronicler, ref (Fixed64 Gravity, Fixed64? Limit) pair,
        string gravityKey, string limitKey, string uncappedKey)
    {
        Fixed64 limit = pair.Limit.GetValueOrDefault();
        bool? uncapped = !pair.Limit.HasValue;
        RecordValues.Look(chronicler, ref pair.Gravity, gravityKey, -Fixed64.One);
        RecordValues.Look(chronicler, ref limit, limitKey, -Fixed64.One);
        RecordValues.Look(chronicler, ref uncapped, uncappedKey, null);
        ChronicleGuard.ThrowIfTrue(pair.Gravity < Fixed64.Zero | limit < Fixed64.Zero | !uncapped.HasValue
            | (uncapped.GetValueOrDefault() & limit != Fixed64.Zero), message: "Invalid environmental forces.");
        pair.Limit = uncapped.GetValueOrDefault() ? null : limit;
    }
}
