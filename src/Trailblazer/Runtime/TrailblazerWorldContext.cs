//=======================================================================
// TrailblazerWorldContext.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using Chronicler.Timing;
using FixedMathSharp;
using GridForge.Grids;
using SwiftCollections;
using Trailblazer.Heightmaps;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer;

/// <summary>
/// Owns Trailblazer runtime state for one explicit <see cref="GridWorld"/>.
/// </summary>
/// <remarks>
/// This is the context-first host API for multi-world Trailblazer usage. It owns world lifetime,
/// deterministic clock state, pathing state, reachability snapshots, and guide caches.
/// </remarks>
public sealed class TrailblazerWorldContext : IDisposable
{
    private static readonly object _worldOwnershipLock = new();

    private static readonly SwiftHashSet<GridWorld> _ownedWorlds = new();

    private readonly TrailblazerClock _clock = new();

    private readonly TrailblazerLifecycleHooks _hooks = new();

    private readonly bool _ownsWorld;

    private bool _disposed;

    private long _lastCompletedFrame;

    private TrailblazerWorldContext(
        GridWorld world,
        bool ownsWorld,
        TrailblazerWorldContextSettings settings)
    {
        World = world;
        Settings = settings;
        Forces = new WorldForces(this);
        _ownsWorld = ownsWorld;
        Pathing = new TrailblazerPathingService(this);
        Guides = new TrailblazerGuideService(this);
        Navigation = new TrailblazerNavigationService(this);
        Heightmaps = new TrailblazerHeightmapService(this);
        World.OnReset += RecordWorldReset;
    }

    /// <summary>
    /// Gets the explicit GridForge world owned or referenced by this context.
    /// </summary>
    public GridWorld World { get; }

    /// <summary>Gets the immutable finite runtime ceilings for this context.</summary>
    public TrailblazerWorldContextSettings Settings { get; }

    /// <summary>Gets the gravity and ordinary fall speed shared by motors in this world.</summary>
    public WorldForces Forces { get; }

    /// <summary>
    /// Gets this context's world-local pathing service.
    /// </summary>
    public TrailblazerPathingService Pathing { get; }

    /// <summary>
    /// Gets this context's world-local path guide service.
    /// </summary>
    public TrailblazerGuideService Guides { get; }

    internal TrailblazerNavigationService Navigation { get; }

    /// <summary>
    /// Gets this context's world-local heightmap registry and sampling service.
    /// </summary>
    public TrailblazerHeightmapService Heightmaps { get; }

    /// <summary>
    /// Gets whether this context has been disposed.
    /// </summary>
    public bool IsDisposed => _disposed;

    internal bool IsFixedFrameOpen => _lastCompletedFrame != _clock.FrameCount;

    // A raw GridWorld reset keeps the world token and need not advance the Trailblazer clock.
    internal ulong WorldResetCount { get; private set; }

    private void RecordWorldReset() => WorldResetCount = unchecked(WorldResetCount + 1);

    /// <summary>
    /// Gets this context's fixed simulation frame rate.
    /// </summary>
    public int FrameRate
    {
        get
        {
            ThrowIfDisposed();
            return _clock.FrameRate;
        }
    }

    /// <summary>
    /// Gets this context's fixed simulation time step.
    /// </summary>
    public Fixed64 DeltaTime
    {
        get
        {
            ThrowIfDisposed();
            return _clock.DeltaTime;
        }
    }

    /// <summary>
    /// Gets the reciprocal of this context's fixed simulation time step.
    /// </summary>
    public Fixed64 InvDeltaTime
    {
        get
        {
            ThrowIfDisposed();
            return _clock.InvDeltaTime;
        }
    }

    /// <summary>
    /// Gets this context's simulated frame count.
    /// </summary>
    public long FrameCount
    {
        get
        {
            ThrowIfDisposed();
            return _clock.FrameCount;
        }
    }

    // Independent motors and turns each guard the same fixed step. Keep
    // the clock reads together under a single disposal check per module.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Fixed64 CaptureClock(out long frame, out object lifetime)
    {
        ThrowIfDisposed();
        frame = _clock.FrameCount;
        lifetime = _clock.Lifetime;
        return _clock.DeltaTime;
    }

    // A direct GridWorld reset invalidates prepared motion even when frame
    // and clock identity are unchanged. Every resolving peer checks all three.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool MatchesMotionFrame(long frame, object? lifetime, ulong worldReset)
    {
        ThrowIfDisposed();
        return _clock.FrameCount == frame && ReferenceEquals(_clock.Lifetime, lifetime)
            && WorldResetCount == worldReset;
    }

    internal object ClockLifetime
    {
        get
        {
            ThrowIfDisposed();
            return _clock.Lifetime;
        }
    }

    /// <summary>
    /// Gets this context's total simulated time.
    /// </summary>
    public ChronicleTimestamp ElapsedTime
    {
        get
        {
            ThrowIfDisposed();
            return _clock.ElapsedTime;
        }
    }

    /// <summary>
    /// Gets this context's accumulated visualization time.
    /// </summary>
    public Fixed64 AccumulatedTime
    {
        get
        {
            ThrowIfDisposed();
            return _clock.AccumulatedTime;
        }
    }

    /// <summary>
    /// Gets whether this context's visualization accumulation will reset on the next visualize call.
    /// </summary>
    public bool ResetAccumulation
    {
        get
        {
            ThrowIfDisposed();
            return _clock.ResetAccumulation;
        }
    }

    /// <summary>
    /// Gets this context's visualization accumulation expressed in simulation frames.
    /// </summary>
    public Fixed64 ExpectedAccumulation
    {
        get
        {
            ThrowIfDisposed();
            return _clock.ExpectedAccumulation;
        }
    }

    /// <summary>
    /// Attaches a context to a host-owned <see cref="GridWorld"/>.
    /// </summary>
    /// <param name="world">The active world to bind.</param>
    /// <param name="takeOwnership">True when disposing this context should dispose the supplied world.</param>
    /// <param name="settings">Optional immutable context ceilings; defaults to the recommended finite settings.</param>
    /// <returns>A context bound to <paramref name="world"/>.</returns>
    public static TrailblazerWorldContext Attach(
        GridWorld world,
        bool takeOwnership = false,
        TrailblazerWorldContextSettings? settings = null)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfTrue(
            !world.IsActive,
            nameof(TrailblazerWorldContext),
            "TrailblazerWorldContext requires an active GridWorld.");

        return CreateRegistered(world, takeOwnership, settings ?? TrailblazerWorldContextSettings.Default);
    }

    /// <summary>
    /// Creates a context with an owned <see cref="GridWorld"/>.
    /// </summary>
    /// <param name="spatialGridCellSize">Spatial hash cell size for the created world.</param>
    /// <param name="settings">Optional immutable context ceilings; defaults to the recommended finite settings.</param>
    /// <returns>A context that owns its created world.</returns>
    public static TrailblazerWorldContext CreateOwned(
        int spatialGridCellSize = GridWorld.DefaultSpatialGridCellSize,
        TrailblazerWorldContextSettings? settings = null)
    {
        return CreateRegistered(
            new GridWorld(spatialGridCellSize),
            ownsWorld: true,
            settings ?? TrailblazerWorldContextSettings.Default);
    }

    /// <summary>
    /// Advances the deterministic clock, maintains the navigation graph, advances
    /// scheduled guide acquisition within shared frame allowances, and invokes ordered simulate hooks in that order.
    /// </summary>
    /// <exception cref="InvalidOperationException">The frame counter is exhausted or the context is unusable.</exception>
    /// <exception cref="OverflowException">The elapsed timestamp is exhausted.</exception>
    /// <remarks>Timing exhaustion rejects before fixed-frame publication, acquisition or hooks mutate.</remarks>
    public void Simulate()
    {
        if (!World.IsActive)
            Guides.ResetScheduled();
        ThrowIfDisposed();
        _clock.Simulate();
        Forces.Publish();
        Pathing.MaintainNavigationGraph(_clock.FrameCount);
        Guides.AdvanceScheduled();
        _hooks.InvokeSimulate();
    }

    /// <summary>
    /// Runs this context's late-simulation step.
    /// </summary>
    public void LateSimulate()
    {
        ThrowIfDisposed();
        var lifetime = _clock.Lifetime;
        long frame = _clock.FrameCount;
        _clock.LateSimulate();
        _hooks.InvokeLateSimulate();
        // A hook can reset or advance the context. Only complete the frame this call entered.
        if (ReferenceEquals(lifetime, _clock.Lifetime) & frame == _clock.FrameCount)
            _lastCompletedFrame = frame;
    }

    /// <summary>
    /// Runs this context's visualization accumulation step.
    /// </summary>
    public void Visualize()
    {
        ThrowIfDisposed();
        _clock.Visualize();
        _hooks.InvokeVisualize();
    }

    /// <summary>
    /// Resets this context's deterministic clock and context-local lifecycle hooks.
    /// </summary>
    public void Reset()
    {
        ThrowIfDisposed();
        _clock.Reset();
        Forces.Reset();
        _lastCompletedFrame = 0;
        Navigation.Reset();
        Heightmaps.Reset();
        Pathing.Reset();
        _hooks.InvokeReset();
    }

    /// <summary>
    /// Updates this context's fixed simulation frame rate.
    /// </summary>
    /// <param name="frameRate">The new frame rate. Must be greater than zero.</param>
    public void SetFrameRate(int frameRate)
    {
        ThrowIfDisposed();
        _clock.SetFrameRate(frameRate);
        _hooks.InvokeFrameRateChanged();
    }

    /// <summary>
    /// Counts complete steps in a duration using the current fixed step, not historical frame indices.
    /// </summary>
    /// <param name="duration">The nonnegative duration in seconds.</param>
    /// <returns>The number of complete represented steps, rounded down.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The duration is negative.</exception>
    public long GetFrameCountForDuration(Fixed64 duration)
    {
        ThrowIfDisposed();
        return _clock.GetFrameCountForDuration(duration);
    }

    internal IDisposable RegisterOnSimulate(string owner, int order, Action callback)
    {
        ThrowIfDisposed();
        return _hooks.RegisterOnSimulate(owner, order, callback);
    }

    internal IDisposable RegisterOnLateSimulate(string owner, int order, Action callback)
    {
        ThrowIfDisposed();
        return _hooks.RegisterOnLateSimulate(owner, order, callback);
    }

    internal IDisposable RegisterOnVisualize(string owner, int order, Action callback)
    {
        ThrowIfDisposed();
        return _hooks.RegisterOnVisualize(owner, order, callback);
    }

    internal IDisposable RegisterOnReset(string owner, int order, Action callback)
    {
        ThrowIfDisposed();
        return _hooks.RegisterOnReset(owner, order, callback);
    }

    internal IDisposable RegisterOnFrameRateChanged(string owner, int order, Action callback)
    {
        ThrowIfDisposed();
        return _hooks.RegisterOnFrameRateChanged(owner, order, callback);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_worldOwnershipLock)
        {
            if (_disposed)
                return;

            Guides.DisposeScheduled();
            Pathing.Dispose();
            Heightmaps.Dispose();
            World.OnReset -= RecordWorldReset;
            _disposed = true;
            ReleaseWorldOwnership(this);

            if (_ownsWorld && World.IsActive)
                World.Dispose();
        }
    }

    private static TrailblazerWorldContext CreateRegistered(
        GridWorld world,
        bool ownsWorld,
        TrailblazerWorldContextSettings settings)
    {
        lock (_worldOwnershipLock)
        {
            ThrowIfWorldOwned(world);
            TrailblazerWorldContext context = new(world, ownsWorld, settings);
            _ownedWorlds.Add(world);
            return context;
        }
    }

    private static void ThrowIfWorldOwned(GridWorld world)
    {
        ChronicleGuard.ThrowIfTrue(
            _ownedWorlds.Contains(world),
            message: "GridWorld is already attached to an active TrailblazerWorldContext.");
    }

    private static void ReleaseWorldOwnership(TrailblazerWorldContext context) =>
        _ownedWorlds.Remove(context.World);

    internal static void ThrowIfUnusable(TrailblazerWorldContext? context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context), "An explicit TrailblazerWorldContext is required.");
        if (context.IsDisposed)
            throw new ObjectDisposedException(nameof(TrailblazerWorldContext));
        ChronicleGuard.ThrowIfTrue(
            !context.World.IsActive,
            message: "An active TrailblazerWorldContext is required.");
    }

    internal void ThrowIfDisposed()
    {
        ChronicleGuard.ThrowIfDisposed(_disposed, nameof(TrailblazerWorldContext));
        ChronicleGuard.ThrowIfTrue(
            !World.IsActive,
            message: "TrailblazerWorldContext is bound to an inactive GridWorld.");
    }
}
