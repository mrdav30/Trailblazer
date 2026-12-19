//=======================================================================
// NavSteering.Validation.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Checks the active path, refreshes line of sight and schedules the next path check.</content>
public partial class NavSteering
{
    /// <summary>
    /// Periodically called to initiate a pathfinding query based on the current position and destination.
    /// Note: This runs once on the next simulation after a guided trek request is applied.
    /// </summary>
    protected virtual bool ValidateMovementPath(Vector3d origin)
        => ValidateGraphMovementPath(origin);

    private bool ValidateGraphMovementPath(Vector3d origin)
    {
        if (_acquisitionState != null && _acquisitionState.DeferAcquisition)
        {
            if (AttemptedThisFrame())
                return true;
            _acquisitionState.DeferAcquisition = false;
        }
        // Connector-owned validation/recovery runs at the charged heading boundary,
        // before this virtual hook. Do not replace it through Immediate admission.
        if (HasNavigationConnector)
            return true;
        if (_acquisitionMode == NavigationAcquisitionMode.Scheduled)
            return ValidateScheduledMovementPath(origin);
        if (_hasLineOfSightPath)
            return true;
        if (_currentQuery!.Value.Algorithm == PathAlgorithm.FlowField)
            return ValidateGraphFlowMovementPath(origin);

        if (_navigationGuideLease?.Status is NavigationGuideStatus.Stale
            or NavigationGuideStatus.CapacityExceeded)
            PreparePathRetry();

        if (!_shouldRequestPathThisFrame)
            return true;

        _shouldRequestPathThisFrame = false;
        PathQuery currentQuery = _currentQuery!.Value;
        PathQuery query = currentQuery.WithStartState(
            origin,
            currentQuery.Traversal.StartMedium);
        _currentQuery = query;
        _requestedDestination = query.End.Position;
        _destination = _requestedDestination;
        if (TryHandleInitialGraphDirectTravel(query, origin))
            return true;
        ReleaseNavigationGuidance();
        _pathCheckCooldown = PathRecheckCooldownFrames;

        NavigationGuideStatus status = ResolveContext().Guides.RequestGuide(
            query,
            out NavigationGuideLease? lease);
        LastAcquisitionStatus = status;
        ArmNextPhasedPathRecheck();
        if (status != NavigationGuideStatus.Success)
        {
            if (status is NavigationGuideStatus.Stale
                or NavigationGuideStatus.CapacityExceeded)
            {
                PreparePathRetry();
                return true;
            }

            return false;
        }

        _navigationGuideLease = lease!.Value;
        return true;
    }

    private bool ValidateGraphFlowMovementPath(Vector3d origin)
    {
        NavigationGuideStatus currentStatus = _navigationFlowFieldLease?.Status
            ?? NavigationGuideStatus.Stale;
        if (_navigationFlowFieldLease != null
            && currentStatus is NavigationGuideStatus.Stale
                or NavigationGuideStatus.CapacityExceeded)
        {
            PreparePathRetry();
        }

        if (!_shouldRequestPathThisFrame)
            return currentStatus == NavigationGuideStatus.Success;

        _shouldRequestPathThisFrame = false;
        PathQuery currentQuery = _currentQuery!.Value;
        PathQuery query = currentQuery.WithStartState(
            origin,
            currentQuery.Traversal.StartMedium);
        _currentQuery = query;
        _requestedDestination = query.End.Position;
        _destination = _requestedDestination;
        if (TryHandleInitialGraphDirectTravel(query, origin))
            return true;
        ReleaseNavigationGuidance();
        _pathCheckCooldown = PathRecheckCooldownFrames;

        NavigationGuideStatus status = ResolveContext().Guides.RequestFlowField(
            query,
            out NavigationFlowFieldLease? lease);
        LastAcquisitionStatus = status;
        ArmNextPhasedPathRecheck();
        if (status != NavigationGuideStatus.Success)
        {
            if (status is NavigationGuideStatus.Stale
                or NavigationGuideStatus.CapacityExceeded)
            {
                PreparePathRetry();
                return true;
            }

            return false;
        }

        _navigationFlowFieldLease = lease!.Value;
        return true;
    }

    private bool TryHandleInitialGraphDirectTravel(PathQuery query, Vector3d origin)
    {
        if (query.ArrivalRadius.HasValue || (query.Traversal.TargetMedia
                & NavigationCell.ToMedia(query.Traversal.StartMedium)) == 0)
        {
            _hasLineOfSightPath = false;
            return false;
        }
        NavigationRayStatus status = ResolveContext().Guides.TryGetDirectHeading(
            query,
            origin,
            out _);
        ArmNextPhasedPathRecheck();
        if (status == NavigationRayStatus.Success)
        {
            LastAcquisitionStatus = NavigationGuideStatus.Success;
            _hasLineOfSightPath = true;
            ReleaseNavigationGuidance();
            _pathCheckCooldown = PathRecheckCooldownFrames;
            return true;
        }

        _hasLineOfSightPath = false;
        if (status != NavigationRayStatus.Stale)
            return false;
        PreparePathRetry();
        return true;
    }

    private bool TryPrepareMovementPathForHeading(Vector3d position)
    {
        EnsurePhasedClockLifetime();

        bool hadConnector = HasNavigationConnector;
        if (hadConnector && !ValidateConnectorHeading(position))
            return false;

        if ((CanPathfind || _acquisitionMode == NavigationAcquisitionMode.Scheduled) && !ValidateMovementPath(position))
        {
            HandleInvalidPath("Invalid path detected!");
            return false;
        }

        if (!ShouldMove || !_currentQuery.HasValue || IsAwaitingGuidance)
        {
            _targetDirection = Vector3d.Zero;
            return false;
        }

        // A guide adopted by the virtual validation hook still needs its first
        // heading gate; an existing connector already consumed this frame's turn.
        if (!hadConnector && _navigationGuideLease.HasValue && !ValidateConnectorHeading(position))
            return false;
        RefreshLineOfSightState(position);
        return true;
    }

    private void RefreshLineOfSightState(Vector3d position)
    {
        if (_currentQuery!.Value.ArrivalRadius.HasValue || !IsPeriodicPathRecheckDue())
            return;

        // The post-validation-hook heading gate established this session's query.
        PathQuery currentQuery = _currentQuery!.Value;
        bool wasDirect = _hasLineOfSightPath;
        PathQuery query = currentQuery.WithStartState(
            position,
            currentQuery.Traversal.StartMedium);
        if ((query.Traversal.TargetMedia
                & NavigationCell.ToMedia(query.Traversal.StartMedium)) == 0)
        {
            _hasLineOfSightPath = false;
            ScheduleNextPeriodicPathRecheck();
            return;
        }
        NavigationRayStatus status = ResolveContext().Guides.TryGetDirectHeading(
            query,
            position,
            out _);
        if (status == NavigationRayStatus.Success)
        {
            _currentQuery = query;
            _hasLineOfSightPath = true;
            ReleaseNavigationGuidance();
        }
        else if (status == NavigationRayStatus.Stale || wasDirect)
        {
            _hasLineOfSightPath = false;
            PreparePathRetry();
        }
        ScheduleNextPeriodicPathRecheck();
    }

    private bool IsPeriodicPathRecheckDue()
    {
        if (_pathCheckCooldown <= 0)
            return true;

        if (!_pathRecheckPhase.HasValue)
            return false;

        TrailblazerWorldContext context = ResolveContext();
        return context.FrameCount - _pathRecheckArmedFrameIndex
            >= _pathRecheckDelayFrames;
    }

    private void EnsurePhasedClockLifetime()
    {
        // Scheduled acquisition tracks its own lifetime before a periodic schedule is armed.
        if (_acquisitionMode == NavigationAcquisitionMode.Scheduled)
            return;
        if (!_pathRecheckPhase.HasValue || !_currentQuery.HasValue)
            return;

        TrailblazerWorldContext context = ResolveContext();
        if (ReferenceEquals(_pathRecheckClockLifetime, context.ClockLifetime))
            return;

        _hasLineOfSightPath = false;
        PreparePathRetry();
        ClearPhasedPathRecheckSchedule();
        _pathCheckCooldown = 0;
    }

    private void ScheduleNextPeriodicPathRecheck()
    {
        if (_pathRecheckPhase.HasValue)
            ArmNextPhasedPathRecheck();
        else
            _pathCheckCooldown = PathRecheckCooldownFrames;
    }

    private void ArmNextPhasedPathRecheck()
    {
        if (_pathRecheckPhase is not int phase)
            return;

        TrailblazerWorldContext context = ResolveContext();
        long frameIndex = context.FrameCount;
        int delay = NavigationFramePhase.NextDelay(frameIndex, _pathRecheckCooldownFrames, phase);

        _pathRecheckArmedFrameIndex = frameIndex;
        _pathRecheckDelayFrames = delay;
        _pathRecheckClockLifetime = context.ClockLifetime;
        _pathCheckCooldown = 1;
    }

    private void ClearPhasedPathRecheckSchedule()
    {
        _pathRecheckArmedFrameIndex = 0;
        _pathRecheckDelayFrames = 0;
        _pathRecheckClockLifetime = null;
    }
}
