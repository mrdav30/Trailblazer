//=======================================================================
// NavSteering.Requests.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Manages requested destinations, commands, and guide request state.</content>
public partial class NavSteering
{
    private Guid _standaloneActorId;
    private bool _sampling;

    /// <summary>The exact action held for this actor until completion, cancellation or invalidation.</summary>
    public NavigationTransitionInstruction? PendingTransition { get; private set; }

    internal void RequireOutsideSampling() =>
        ChronicleGuard.ThrowIfTrue(_sampling, message: "Finish sampling this heading before changing the steering session.");

    internal void RequireIdleSession()
    {
        RequireOutsideSampling();
        _navigator?.RequireIdleGuidance();
    }

    /// <summary>Starts or replaces a standalone trek from the actor's accepted foot and medium.</summary>
    /// <remarks>
    /// Give each actor its own steering instance. Use the same nonempty global ID and exact
    /// profile for every heading and transition. No occupancy registration is required.
    /// A nonnegative group ID opts into coordinated movement. Call <see cref="Simulate"/>
    /// each fixed step with the latest accepted state and <see cref="StopMove"/> before teardown.
    /// A Navigator starts its own treks through its controller API.
    /// </remarks>
    public void ApplyGuidedTrekRequest(PathQuery query, ISteer vessel, TraversalMedium medium, int groupId = -1)
    {
        RequireStandalone();
        ChronicleGuard.ThrowIfNull(vessel, nameof(vessel));
        var profile = vessel.NavigationProfile;
        profile.Validate(nameof(vessel));
        ValidateGuidedQuery(query, profile, FootPosition(vessel, profile.Shape), medium);
        ValidateActor(vessel, profile);
        if (_standaloneActorId == Guid.Empty)
        {
            var id = vessel.GlobalId;
            _context!.Navigation.NavigatorIds.Reserve(id);
            _standaloneActorId = id;
        }
        ApplyPathQuery(query, groupId);
    }

    internal static void ValidateGuidedQuery(in PathQuery query, in NavigationAgentProfile profile,
        Vector3d foot, TraversalMedium medium) =>
        ChronicleGuard.ThrowIfArgument(
            query.Agent != profile || query.Start.Position != foot || query.Traversal.StartMedium != medium,
            nameof(query), "Guided queries must match the actor's profile, current foot and traversal medium.");

    private void RequireStandalone()
    {
        ChronicleGuard.ThrowIfTrue(_navigator != null, message: "Use the owning Navigator for guided treks.");
        RequireIdleSession();
        ResolveContext();
    }

    private void ValidateVessel(ISteer vessel)
    {
        ChronicleGuard.ThrowIfNull(vessel, nameof(vessel));
        ChronicleGuard.ThrowIfArgument(_navigator != null && !ReferenceEquals(_navigator, vessel),
            nameof(vessel), "Only the owning Navigator may supply actor state to an installed session.");
        // A standalone reservation spans exactly one active trek, including replacements.
        if (_standaloneActorId != Guid.Empty)
        {
            ValidateActor(vessel, _currentQuery!.Value.Agent);
            ResolveContext();
        }
    }

    private void ValidateActor(ISteer vessel, in NavigationAgentProfile profile)
    {
        ChronicleGuard.ThrowIfArgument(vessel.GlobalId == Guid.Empty
            || (_standaloneActorId != Guid.Empty && _standaloneActorId != vessel.GlobalId),
            nameof(vessel), "Use the same nonempty actor ID throughout a trek.");
        ChronicleGuard.ThrowIfArgument(vessel.NavigationProfile != profile,
            nameof(vessel), "The actor's profile must match its trek.");
    }

    private static Vector3d FootPosition(ISteer vessel, in KinematicBodyShape shape) =>
        vessel.Position + Vector3d.Down * shape.RootToFootOffsetY;

    #region Public Interface

    /// <summary>
    /// Starts or replaces one graph-backed A* or flow-field steering request.
    /// </summary>
    internal virtual void ApplyPathQuery(PathQuery query, int groupId = -1)
    {
        BeginPathSession(
            query.End.Position,
            query.Start.Position,
            groupId,
            query);
    }

    private void BeginPathSession(
        Vector3d destination,
        Vector3d origin,
        int groupId,
        PathQuery query)
    {
        _pendingCommittedAreaPolicy = null;
        _hasLineOfSightPath = false;
        _isAtDestination = false;
        _stoppedFrameCount = 0;
        _isStuck = false;
        _stuckFrameCount = 0;
        _shouldMove = true;
        _requestedDestination = destination;
        _destination = destination;

        ReleaseNavigationGuidance();
        if (_acquisitionState != null)
            _acquisitionState.GraphOnlyRetry = false;
        _currentQuery = query;

        _repathTries = 0;
        _shouldRequestPathThisFrame = true;
        ClearPhasedPathRecheckSchedule();
        // Direct-only requests need a fresh ray. Graph requests retain the periodic
        // countdown if their independent initial admission must retry stale data.
        if (!CanPathfind || _pathRecheckPhase.HasValue)
            _pathCheckCooldown = 0;
        AddToMovementGroup(groupId);
        UpdateMovementGroupState(origin, query.Agent.Shape.Radius, true);
        _events?.OnMoveRequestApplied?.Invoke();
    }

    /// <summary>
    /// Applies a short delay to prevent auto-stopping behavior for a few frames.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PauseAutoStop() => _autoStopFrameCount = AutoPauseStopTimeForContext;

    /// <summary>
    /// Assigns this steering session to a movement group.
    /// </summary>
    /// <param name="groupId">A non-negative group identifier. Negative values remove the current group assignment.</param>
    public void AddToMovementGroup(int groupId)
    {
        RequireIdleSession();
        if (groupId < 0)
        {
            ReleaseGroup();
            return;
        }

        if (MovementGroupID >= 0 && MovementGroupID != groupId)
            ReleaseGroup();

        _movementGroupSession.GroupId = groupId;
    }

    /// <summary>
    /// Removes this steering session from its current movement group.
    /// </summary>
    public void LeaveMovementGroup()
    {
        RequireIdleSession();
        ReleaseGroup();
    }

    private void ReleaseGroup()
    {
        ResetMovementGroupSession();
        if (HasLineOfSightPath && _destination != _requestedDestination)
        {
            _hasLineOfSightPath = false;
            _pathCheckCooldown = 0;
            PreparePathRetry();
        }
        _destination = _requestedDestination;
    }

    /// <summary>
    /// Rebuilds this steering session's shared movement-group membership from the current runtime owner state.
    /// </summary>
    /// <remarks>
    /// After load, prewarm every member in stable order before sampling any of them. Otherwise
    /// <see cref="Simulate"/> rebuilds membership lazily and early callers can miss their peers.
    /// Formation uses accepted feet. Regional orders participate only in local steering.
    /// </remarks>
    /// <param name="vessel">The owning Navigator or the standalone actor whose position, radius and ID seed the coordinator.</param>
    public void PrewarmMovementGroup(ISteer vessel)
    {
        RequireIdleSession();
        ValidateVessel(vessel);

        if (!ShouldMove || !IsInGroup)
            return;

        var shape = vessel.NavigationProfile.Shape;
        var query = _currentQuery.GetValueOrDefault();
        MovementGroups.Prewarm(_movementGroupSession, vessel.GlobalId, _requestedDestination,
            FootPosition(vessel, shape), shape.Radius, query.End.MapId, query.ArrivalRadius.HasValue);
    }

    #endregion
}
