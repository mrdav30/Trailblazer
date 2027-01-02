//=======================================================================
// NavSteering.Session.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Initializes steering and releases the actor, group and guide on arrival or stop.</content>
public partial class NavSteering
{
    /// <summary>
    /// Initializes the object by setting up its defaults, events, traversal state, and movement controller.
    /// </summary>
    protected virtual void OnInitialize()
    {
        ApproachTarget = null;
        LastMovementStatus = null;
        _returnToLeg = LegReturn.None;
        ReleaseGroup();

        _stoppedFrameCount = 0;
        _autoStopFrameCount = 0;

        _shouldRequestPathThisFrame = false;
        _hasLineOfSightPath = false;
        _shouldMove = false;

        _isStuck = false;
        _stuckFrameCount = 0;
        _repathTries = 0;

        _isAtDestination = false;

        ReleaseActor();
        _currentQuery = null;
        _pendingCommittedAreaPolicy = null;
        _navigationGuideLease = null;
        _navigationFlowFieldLease = null;
        _requestedDestination = Vector3d.Zero;
        ClearPhasedPathRecheckSchedule();
    }

    private void ReleaseActor()
    {
        if (_standaloneActorId == Guid.Empty)
            return;
        _context!.Navigation.NavigatorIds.Release(_standaloneActorId);
        _standaloneActorId = Guid.Empty;
    }

    internal void Reset()
    {
        ReleaseNavigationGuidance();
        OnInitialize();
    }

    private TrailblazerWorldContext ResolveContext()
    {
        TrailblazerWorldContext context = _context!;
        TrailblazerWorldContext.ThrowIfUnusable(context);
        return context;
    }

    private MovementGroupCoordinatorState MovementGroups => ResolveContext().Navigation.MovementGroups;

    private void RemoveMovementGroupSession()
    {
        ResolveContext().Navigation.MovementGroups.Remove(_movementGroupSession);
    }

    private void DisposeCurrentNavigationGuidance()
    {
        ReleaseNavigationGuidance();
    }

    /// <summary>
    /// Triggers the arrival event and resets internal movement tracking.
    /// </summary>
    public void Arrive()
    {
        NavigationAreaPolicyKey? areaPolicy = _currentQuery?.AreaPolicy;
        StopMove();
        // An explicit Arrive can start another trek synchronously through OnStopMove.
        if (ShouldMove)
            return;
        _pendingCommittedAreaPolicy = areaPolicy;

        _distanceToTarget = Fixed64.Zero;
        _isAtDestination = true;
        _targetDirection = Vector3d.Zero;

        _events?.OnArrive?.Invoke();
    }

    /// <summary>
    /// Resets the movement and pathfinding logic, halting the agent.
    /// </summary>
    public virtual void StopMove()
    {
        bool wasMoving = _shouldMove;
        _pendingCommittedAreaPolicy = null;
        _navigator?.NotifySteeringSessionEnded();
        ReleaseNavigationGuidance();
        _targetDirection = Vector3d.Zero;
        ReleaseActor();
        // Manual input stops steering every frame. Avoid zeroing an already empty PathQuery.
        if (_currentQuery.HasValue)
            _currentQuery = null;
        _requestedDestination = Vector3d.Zero;
        _destination = Vector3d.Zero;
        _shouldMove = false;
        _shouldRequestPathThisFrame = false;
        if (_acquisitionState != null)
        {
            _acquisitionState.DeferAcquisition = false;
            _acquisitionState.GraphOnlyRetry = false;
        }
        _hasLineOfSightPath = false;
        ClearPhasedPathRecheckSchedule();
        ReleaseGroup();
        if (!wasMoving)
            return;

        _autoStopFrameCount = 0;
        _stuckFrameCount = 0;
        _stoppedFrameCount = 0;

        _events?.OnStopMove?.Invoke();
    }
}
