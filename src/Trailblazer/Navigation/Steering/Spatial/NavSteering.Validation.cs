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
    // Standalone steering learns the restored foot from its first host sample.
    // Once anchored, any movement while waiting requires ordinary connector handling.
    private enum LegResume : byte { None, AwaitingFoot, Anchored }
    private LegResume _legResume;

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
        // A subclass can request a replacement while the old lease is still current.
        // Retire it before admission so it cannot consume a reader or cancel the new validation turn.
        if (_shouldRequestPathThisFrame && HasNavigationGuidance)
            ReleaseNavigationGuidance();
        if (_legResume != LegResume.None)
        {
            if (_legResume == LegResume.AwaitingFoot)
            {
                SetQueryOrigin(origin);
                _legResume = LegResume.Anchored;
            }
            else if (origin != _currentQuery!.Value.Start.Position)
                _legResume = LegResume.None;
        }
        if (_acquisitionMode == NavigationAcquisitionMode.Scheduled)
            return ValidateScheduledMovementPath(origin);
        if (_hasLineOfSightPath)
            return true;
        if (_currentQuery!.Value.Algorithm == PathAlgorithm.FlowField)
            return ValidateGraphFlowMovementPath(origin);

        if (_navigationGuideLease?.Status is NavigationGuideStatus.Stale or NavigationGuideStatus.CapacityExceeded)
            RetryInterruptedGuide(origin);

        if (!_shouldRequestPathThisFrame)
            return true;

        _shouldRequestPathThisFrame = false;
        PathQuery query = SetQueryOrigin(origin);
        if (TryHandleInitialGraphDirectTravel(query, origin))
            return true;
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
                PreparePathRetry(_legResume);
                return true;
            }

            return false;
        }

        AdoptAStarGuide(lease!.Value);
        return true;
    }

    // Connectors still owe index zero. Flow samples the field at the current foot.
    private bool CanResumeSolidLeg => _navigationGuideLease?.CurrentStepIndex > 0
        && !PendingTransition.HasValue && _currentQuery!.Value.Traversal.StartMedium == TraversalMedium.Solid;

    private void RetryInterruptedGuide(Vector3d origin)
    {
        // Snapshot pressure can hide an edit. Remember only that the walker
        // passed the source. The replacement lease must prove the whole leg.
        PreparePathRetry(CanResumeSolidLeg ? LegResume.Anchored : LegResume.None);
        if (_legResume == LegResume.Anchored)
            SetQueryOrigin(origin);
    }

    // A deferred heading can record the accepted foot before admission gets a turn.
    private PathQuery SetQueryOrigin(Vector3d origin)
    {
        PathQuery query = _currentQuery!.Value;
        if (query.Start.Position != origin)
        {
            query = query.WithStartState(origin, query.Traversal.StartMedium);
            _currentQuery = query;
        }
        return query;
    }

    private void AdoptAStarGuide(NavigationGuideLease guide)
    {
        if (_legResume == LegResume.Anchored)
        {
            _legResume = LegResume.None;
            guide.TryResumeSpatialLeg();
        }
        _navigationGuideLease = guide;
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
        PathQuery query = SetQueryOrigin(origin);
        if (TryHandleInitialGraphDirectTravel(query, origin))
            return true;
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
            query, origin, _destination, out _destination, out _);
        if (status == NavigationRayStatus.Success)
        {
            AcceptDirectPath(completesRequest: true);
            return true;
        }

        ArmNextPhasedPathRecheck();
        _hasLineOfSightPath = false;
        if (status != NavigationRayStatus.Stale)
            return false;
        PreparePathRetry(_legResume);
        return true;
    }

    private bool TryPrepareMovementPathForHeading(Vector3d position, Vector3d preferredTarget)
    {
        EnsurePathClockLifetime();

        // Reprove existing connectors before sampling. Adoption inside this heading
        // already spent its turn proving this origin and cannot grant a later read.
        if (HasNavigationConnector && !ValidateConnectorHeading(position))
            return false;

        if ((CanPathfind || _acquisitionMode == NavigationAcquisitionMode.Scheduled) && !ValidateMovementPath(position))
        {
            HandleInvalidPath("Invalid path detected!");
            return false;
        }

        // A hook may stop the trek. It cannot populate or replace the query while sampling.
        if (!ShouldMove || IsAwaitingGuidance)
        {
            _targetDirection = Vector3d.Zero;
            return false;
        }

        RefreshLineOfSightState(position, preferredTarget);
        if (_movementGroupSession.Member is { } member)
            member.ResumeDirect = false;
        return ShouldMove;
    }

    private void RefreshLineOfSightState(Vector3d position, Vector3d preferredTarget)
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
        var active = wasDirect ? _destination : _requestedDestination;
        if (preferredTarget != active && (wasDirect || HasNavigationGuidance)
            && PreferActiveEndpoint(position, active, preferredTarget, query.Agent.Shape.Radius, wasDirect))
            preferredTarget = active;

        // A shortcut is optional while a guide is working. Wait for the body
        // to clear the face before giving up its next waypoint in a crowd.
        NavigationRayStatus status = ResolveContext().Guides.TryGetDirectHeading(
            query, position, preferredTarget, out _destination, out _, replacingGuide: HasNavigationGuidance);
        if (status == NavigationRayStatus.Success)
        {
            _currentQuery = query;
            // For Immediate direct-only travel this ray also fulfills the pending request.
            AcceptDirectPath(_shouldRequestPathThisFrame);
            return;
        }
        if (status == NavigationRayStatus.CapacityExceeded && !CanPathfind && !HasNavigationGuidance)
        {
            LastAcquisitionStatus = NavigationGuideStatus.CapacityExceeded;
            HandleInvalidPath("The direct route exceeds the ray workspace.");
            return;
        }
        if (status == NavigationRayStatus.Stale || wasDirect)
        {
            _hasLineOfSightPath = false;
            PreparePathRetry();
        }
        ScheduleNextPeriodicPathRecheck();
    }

    private bool PreferActiveEndpoint(Vector3d foot, Vector3d active, Vector3d proposed, Fixed64 radius, bool direct)
    {
        // A guide leads to the common goal. Only an existing direct leg
        // has a known straight approach to compare outside the finish radius.
        if (Vector3d.CompareDistanceSquared(foot, active, Vector3d.Zero, new Vector3d(radius, default, default)) <= 0)
            return true;
        return direct && IsFormationDetour(foot, active, proposed, active != _requestedDestination);
    }

    internal static bool IsFormationDetour(Vector3d foot, Vector3d active, Vector3d proposed, bool returningToGoal)
    {
        // Unrepresentable comparisons leave the usual goal-first proof in charge.
        if (!Vector3d.TrySubtract(active, foot, out var remaining)
            || Vector3d.CompareProjection(proposed, foot, remaining) > 0)
            return false;

        // A slot is optional. Don't turn back for a longer trip to it.
        // Give the requested goal priority on the way back unless that
        // reversal would more than double the distance left to the slot.
        if (returningToGoal && !Vector3d.TryAdd(remaining, remaining, out remaining))
            return false;
        return Vector3d.CompareDistanceSquared(foot, proposed, Vector3d.Zero, remaining) > 0;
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

    private void EnsurePathClockLifetime()
    {
        // Direct visibility belongs to the world that proved it, even without a recheck phase.
        // The context owns this stamp and its getter checks disposal.
        if (_pathRecheckClockLifetime == null || ReferenceEquals(_pathRecheckClockLifetime, _context!.ClockLifetime))
            return;

        _hasLineOfSightPath = false;
        PreparePathRetry();
        ClearPhasedPathRecheckSchedule();
        _pathCheckCooldown = 0;
    }

    private void ScheduleNextPeriodicPathRecheck()
    {
        _pathCheckCooldown = PathRecheckCooldownFrames;
        ArmNextPhasedPathRecheck();
    }

    private void ArmNextPhasedPathRecheck()
    {
        TrailblazerWorldContext context = ResolveContext();
        _pathRecheckClockLifetime = context.ClockLifetime;
        if (_pathRecheckPhase is not int phase)
        {
            // Even an every-heading recheck must not repeat admission or retry stale
            // evidence in this sample. FinalizeHeadingFrame spends this count.
            _pathCheckCooldown = System.Math.Max(1, _pathCheckCooldown);
            return;
        }

        long frameIndex = context.FrameCount;
        int delay = NavigationFramePhase.NextDelay(frameIndex, _pathRecheckCooldownFrames, phase);

        _pathRecheckArmedFrameIndex = frameIndex;
        _pathRecheckDelayFrames = delay;
        _pathCheckCooldown = 1;
    }

    private void ClearPhasedPathRecheckSchedule()
    {
        _pathRecheckArmedFrameIndex = 0;
        _pathRecheckDelayFrames = 0;
        _pathRecheckClockLifetime = null;
    }
}
