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
    private readonly TrailblazerWorldContext _context;
    private readonly string _mapId;
    private readonly NavigationPlanarBinding _binding;
    private readonly IDisposable? _resetHook;
    private bool _disposed;
    private NavigationGuideLease? _guide;
    private NavigationAreaPolicyKey _policy;
    private NavigationWorkBudget _budget;
    private TraversalMedium _medium;
    private string? _acceptedMapId;
    private bool _mayAdvance;
    private string? _preparedDestinationMap;
    private string? _preparedRegionalMap;
    private bool _resumeSideView;
    private Vector2d _supportPoint;
    private bool IsGrounded { get; set; }

    /// <summary>Binds a standalone actor to a published planar map. No occupancy is registered.</summary>
    public NavSteering2D(TrailblazerWorldContext context, string initialMapId, Guid globalId,
        in NavigationMotionResult2D initialState, NavigationAgentProfile2D profile,
        TraversalMedium medium = TraversalMedium.Solid)
        : this(context, initialMapId, globalId, initialState.Accepted, profile, medium)
    {
        initialState.Validate(profile.Mode);
        SampleContact(initialState);
        _resetHook = context.RegisterOnReset(ResetOwner, 0, Reset);
        context.World.OnReset += Reset;
    }

    // An installed session shares the controller's reset hook and frame guards.
    internal NavSteering2D(TrailblazerWorldContext context, string initialMapId, Guid globalId,
        NavigationPose2D initialPose, NavigationAgentProfile2D profile, TraversalMedium medium)
    {
        ChronicleGuard.ThrowIfNull(context, nameof(context));
        ChronicleGuard.ThrowIfArgument(string.IsNullOrWhiteSpace(initialMapId), nameof(initialMapId));
        ChronicleGuard.ThrowIfArgument(globalId == Guid.Empty, nameof(globalId));
        profile.Validate(nameof(profile));
        ChronicleGuard.ThrowIfArgument(NavigationCell.ToMedia(medium) == TraversalMedia.None, nameof(medium));
        ChronicleGuard.ThrowIfArgument((profile.AllowedMedia & NavigationCell.ToMedia(medium)) == 0, nameof(medium));
        ChronicleGuard.ThrowIfArgument(!context.Pathing.TryGetPlanarBinding(initialMapId, out _binding)
            || _binding.Mode != profile.Mode, nameof(initialMapId), "The initial map must be a materialized matching planar layer.");
        ChronicleGuard.ThrowIfArgument(profile.Mode == NavigationMode2D.SideView
            && initialPose.RotationRadians != Fixed64.Zero, nameof(initialPose));
        _context = context;
        _mapId = initialMapId;
        NavigationProfile = profile;
        GlobalId = globalId;
        Pose = initialPose;
        _medium = medium;
    }

    /// <summary>Gets the stable actor identity for this session.</summary>
    public Guid GlobalId { get; }

    /// <summary>Gets the geometry and permissions used to acquire and validate the route.</summary>
    public NavigationAgentProfile2D NavigationProfile { get; private set; }

    /// <summary>Gets the last accepted pose, independent of the current proposal.</summary>
    public NavigationPose2D Pose { get; private set; }

    /// <summary>Gets the route medium. Only a completed transition changes it during a trek.</summary>
    public TraversalMedium CurrentMedium => _medium;

    /// <summary>Gets whether accepted motion reached the final center of the current trek.</summary>
    public bool HasArrived { get; private set; }

    /// <summary>Gets the exact selected route cost, excluding the initial approach to its first center.</summary>
    public Fixed64 GuideCost { get; private set; }

    /// <summary>Gets the latest acquisition or movement proof status.</summary>
    public NavigationGuideStatus? GuidanceStatus { get; private set; }

    /// <summary>Gets the desired displacement toward the sampled waypoint before the travel limit.</summary>
    /// <remarks>This is a direction for aiming, not a certified movement target. It can be nonzero at rest.</remarks>
    public Vector2d PreparedHeading { get; private set; }

    // Both entry points reserve the same identity without a second membership table.
    internal string ResetOwner => $"Navigator2D:{GlobalId:N}";

    internal NavigationPlanarBinding Binding => _binding;
    internal string CurrentMapId => _acceptedMapId ?? _mapId;

    /// <summary>Releases the current route and clears arrival and guidance status.</summary>
    public void CancelGuidance()
    {
        EnsureIdle();
        ResetGuidance();
    }

    private void EnsureStandalone()
    {
        if (_disposed || _context.IsDisposed)
            throw new ObjectDisposedException(nameof(NavSteering2D));
        ChronicleGuard.ThrowIfTrue(_resetHook == null, message: "Drive installed steering through its Navigator2D.");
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
        _acceptedMapId = null;
        IsGrounded = false;
        _wet = false;
    }

    /// <summary>Releases owned guides, requests and world hooks. Dispose before the context.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        ChronicleGuard.ThrowIfTrue(_resetHook == null, message: "Dispose the owning Navigator2D.");
        _disposed = true;
        _context.World.OnReset -= Reset;
        _resetHook!.Dispose();
        Reset();
    }
}
