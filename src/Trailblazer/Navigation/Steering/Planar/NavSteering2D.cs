//=======================================================================
// NavSteering2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <summary>Follows one actor's planar route without moving or registering the body.</summary>
/// <remarks>Use an independent session per actor. Supply the accepted pose and contact on every
/// commit. A Navigator2D drives its own session through the same leg and acceptance rules.</remarks>
public sealed partial class NavSteering2D : IDisposable
{
    private readonly PlanarActorBinding _actor;
    private TrailblazerWorldContext _context => _actor.Context;
    private string _mapId => _actor.MapId;
    private NavigationPlanarBinding _binding => _actor.Layer;
    private readonly IDisposable? _resetHook;
    private bool _disposed;
    private NavigationGuideLease? _guide;
    private PlanarTrek _trek;
    private bool _mayAdvance;
    private string? _preparedDestinationMap;
    private string? _preparedRegionalMap;
    private bool _resumeSideView;
    private Vector2d _supportPoint;
    private bool IsGrounded { get; set; }

    /// <summary>Binds a standalone actor to a published planar map. No occupancy is registered.</summary>
    public NavSteering2D(TrailblazerWorldContext context, string initialMapId, Guid? globalId,
        in NavigationMotionResult2D initialState, NavigationAgentProfile2D profile,
        TraversalMedium medium = TraversalMedium.Solid)
        : this(new PlanarActorBinding(context, initialMapId, globalId, initialState.Accepted, profile, medium),
            initialState.Accepted)
    {
        initialState.Validate(profile.Mode);
        SampleContact(initialState);
        Action reset = Reset;
        _resetHook = _actor.Register(reset);
        context.World.OnReset += reset;
    }

    // An installed session shares the controller's reset hook and frame guards.
    internal NavSteering2D(PlanarActorBinding actor, NavigationPose2D initialPose)
    {
        _actor = actor;
        Pose = initialPose;
    }

    /// <summary>Gets the stable actor identity for this session.</summary>
    public Guid GlobalId => _actor.GlobalId;

    /// <summary>Gets the geometry and permissions used to acquire and validate the route.</summary>
    public NavigationAgentProfile2D NavigationProfile => _actor.Profile;

    /// <summary>Gets the last accepted pose, independent of the current proposal.</summary>
    public NavigationPose2D Pose { get; private set; }

    /// <summary>Gets the route medium. Only a completed transition changes it during a trek.</summary>
    public TraversalMedium CurrentMedium => _actor.Medium;

    /// <summary>Gets whether accepted motion reached the final center of the current trek.</summary>
    public bool HasArrived => _trek.Arrived;

    /// <summary>Gets the exact selected route cost, excluding the initial approach to its first center.</summary>
    public Fixed64 GuideCost { get; private set; }

    /// <summary>Gets whether a live trek is waiting for a guide or a moved-origin connector.</summary>
    /// <remarks>Keep stepping while a reader or active bytes are temporarily unavailable.
    /// A fixed search buffer or single payload limit can end the order with this flag false
    /// and <see cref="GuidanceStatus"/> set to <see cref="NavigationGuideStatus.CapacityExceeded"/>.</remarks>
    public bool IsAwaitingGuidance => _hasIntent && !HasArrived
        && (!_guide.HasValue ? CanRetry(GuidanceStatus.GetValueOrDefault())
            : _requiresConnector && (_waitingForTurn || GuidanceStatus == NavigationGuideStatus.CapacityExceeded));

    /// <summary>Gets the latest acquisition or movement proof status.</summary>
    public NavigationGuideStatus? GuidanceStatus { get; private set; }

    /// <summary>Gets the desired displacement toward the sampled waypoint before the travel limit.</summary>
    /// <remarks>This is a direction for aiming, not a certified movement target. It can be nonzero at rest.</remarks>
    public Vector2d PreparedHeading { get; private set; }

    internal string CurrentMapId => _actor.CurrentMapId;

    /// <summary>Releases the current route and clears arrival and guidance status.</summary>
    public void CancelGuidance()
    {
        EnsureIdle();
        ResetGuidance();
    }

    internal void Retire() => _disposed = true;

    private void EnsureLive()
    {
        if (_disposed || _context.IsDisposed)
            throw new ObjectDisposedException(nameof(NavSteering2D));
    }

    private void EnsureStandalone()
    {
        EnsureLive();
        ChronicleGuard.ThrowIfTrue((_resetHook == null) | SamplingStep,
            message: "Use standalone steering outside controller or guided movement preparation.");
    }

    private void EnsureIdle()
    {
        EnsureStandalone();
        ChronicleGuard.ThrowIfTrue(HasPreparedStep || !_context.World.IsActive,
            message: "Finish the current steering step before changing the session.");
    }

    internal void Reset()
    {
        ResetGuidance();
        ClearStep();
        LastStepOutcome = default;
        _actor.AcceptedMapId = null;
        IsGrounded = false;
        _wet = false;
    }

    /// <summary>Releases owned guides, requests and world hooks. Dispose before the context.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        ChronicleGuard.ThrowIfTrue((_resetHook == null) | SamplingStep,
            message: "Dispose standalone steering outside controller or guided movement preparation.");
        _disposed = true;
        _context.World.OnReset -= Reset;
        _resetHook!.Dispose();
        Reset();
        _context.Navigation.NavigatorIds.Release(GlobalId);
    }
}
