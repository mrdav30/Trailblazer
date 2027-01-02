//=======================================================================
// NavSteering.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Records and restores durable steering configuration.</content>
public partial class NavSteering
{
    #region Serialization

    private const int StandaloneSchemaVersion = 3;

    /// <summary>Records steering state and, for standalone actors, the bound actor ID and active trek.</summary>
    /// <remarks>
    /// Restore an installed session through its Navigator. For standalone steering restore the
    /// matching actor pose, profile and medium before the next heading. Loading discards live
    /// acquisition work and reacquires from the next accepted foot. Frozen group offsets survive,
    /// but group membership and clearance must be rebuilt. A walker past its source may rejoin
    /// a freshly checked first leg. Movement during a pending retry cancels that opportunity.
    /// Never load during sampling.
    /// </remarks>
    public virtual void RecordData(IChronicler chronicler)
    {
        bool loading = chronicler.Mode == SerializationMode.Loading;
        // A Navigator stages its own detached child and supplies the query from PathSession.
        if (loading && _context != null)
        {
            LoadStandalone(chronicler);
            return;
        }
        RecordFields(chronicler);
        if (!loading && _navigator == null)
            RecordStandaloneTrek(chronicler);
    }

    private void LoadStandalone(IChronicler chronicler)
    {
        RequireStandalone();
        var staged = CreateSerializationValidationShell();
        staged.RecordFields(chronicler);
        staged.RecordStandaloneTrek(chronicler);
        staged.ValidateRestoredTrek(staged._currentQuery);
        if (_currentQuery.HasValue && staged._currentQuery.HasValue)
            ChronicleGuard.ThrowIfTrue(_standaloneActorId != staged._standaloneActorId
                || _currentQuery.Value.Agent != staged._currentQuery.Value.Agent,
                message: "An active steering session requires the same actor and profile.");
        if (!staged._currentQuery.HasValue)
            ReleaseActor();
        else if (!_currentQuery.HasValue)
            _context!.Navigation.NavigatorIds.Reserve(staged._standaloneActorId);
        RestoreValidatedSteering(staged, staged._currentQuery);
    }

    private void RecordStandaloneTrek(IChronicler chronicler)
    {
        bool loading = chronicler.Mode == SerializationMode.Loading;
        int version = loading ? 0 : StandaloneSchemaVersion;
        RecordValues.Look(chronicler, ref version, "StandaloneSchemaVersion", 0);
        ChronicleGuard.ThrowIfTrue(version != StandaloneSchemaVersion,
            message: "Missing or unsupported standalone steering schema.");
        bool active = _currentQuery.HasValue;
        Guid actorId = active ? _standaloneActorId : Guid.Empty;
        RecordValues.Look(chronicler, ref active, "HasQuery", false);
        RecordValues.Look(chronicler, ref actorId, "ActorId", Guid.Empty);
        ChronicleGuard.ThrowIfTrue(active != (actorId != Guid.Empty),
            message: "Only an active standalone trek carries an actor ID.");
        if (!active)
            return;

        var record = loading ? new PathQueryRecord() : new PathQueryRecord(_currentQuery!.Value);
        RecordDeep.Look(chronicler, ref record, "Query");
        ChronicleGuard.ThrowIfTrue(!record.Query.HasValue, message: "The recorded standalone trek is missing.");
        if (loading)
        {
            _standaloneActorId = actorId;
            _currentQuery = record.Query;
        }
    }

    private void RecordFields(IChronicler chronicler)
    {
        RecordValues.Look(chronicler, ref _pathRecheckCooldownFrames, "PathRecheckCooldownFrames", DefaultPathRecheckCooldown);
        RecordValues.Look(chronicler, ref _pathRecheckPhase, "PathRecheckPhase", null);
        RecordValues.Look(chronicler, ref _acquisitionMode, "AcquisitionMode", NavigationAcquisitionMode.Immediate);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            NavigationFramePhase.ValidateConfiguration(_pathRecheckCooldownFrames, _pathRecheckPhase);
            ValidateAcquisitionMode(_acquisitionMode);
        }

        RecordValues.Look(chronicler, ref CanPathfind, "CanPathfind", true);
        RecordValues.Look(chronicler, ref _targetDirection, "TargetDirection", Vector3d.Zero);
        RecordValues.Look(chronicler, ref _lastTargetDirection, "LastTargetDirection", Vector3d.Zero);
        RecordValues.Look(chronicler, ref _isStuck, "IsStuck", false);
        RecordValues.Look(chronicler, ref _distanceToTarget, "DistanceToTarget", Fixed64.Zero);
        RecordValues.Look(chronicler, ref _isAtDestination, "IsAtDestination", false);
        RecordValues.Look(chronicler, ref CanMove, "CanMove", false);
        RecordValues.Look(chronicler, ref _stoppedFrameCount, "StoppedFrameCount", 0);
        RecordValues.Look(chronicler, ref _autoStopFrameCount, "AutoStopFrameCount", 0);
        RecordValues.Look(chronicler, ref _repathTries, "RepathTries", 0);
        RecordValues.Look(chronicler, ref _stuckFrameCount, "StuckFrameCount", 0);
        RecordValues.Look(chronicler, ref _waypointTolerance, "WaypointTolerance", DefaultWaypointTolerance);
        RecordValues.Look(chronicler, ref _groupFactor, "GroupFactor", DefaultGroupFactor);
        RecordValues.Look(chronicler, ref _avoidFactor, "AvoidFactor", DefaultAvoidFactor);
        RecordValues.Look(chronicler, ref BehaviorWeights, "BehaviorWeights", DefaultBehaviorWeights);
        RecordValues.Look(chronicler, ref BrakingPower, "BrakingPower", DefaultBrakingPower);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(
                _groupFactor < Fixed64.Zero || _avoidFactor < Fixed64.Zero,
                message: "Serialized steering range factors must be non-negative.");
            ChronicleGuard.ThrowIfTrue(BrakingPower < Fixed64.Zero || WaypointTolerance < Fixed64.Zero,
                message: "Serialized steering limits must be non-negative.");
        }
        var resume = (byte)CaptureLegResume();
        RecordValues.Look(chronicler, ref resume, "ResumeLeg", (byte)LegResume.None);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            ChronicleGuard.ThrowIfTrue(resume > (byte)LegResume.Anchored, message: "Invalid leg resume state.");
            _legResume = (LegResume)resume;
        }
        RecordMovementGroup(chronicler);
    }

    private LegResume CaptureLegResume()
    {
        // An Immediate order can outlive a change of medium. The controller
        // restores the actual contact, even if its old query still says Solid.
        if (_navigator is { CurrentMedium: not TraversalMedium.Solid })
            return LegResume.None;

        // Standalone retries retain their original query start. A Navigator
        // rebuilds it at the saved foot, so detect a push before losing that start.
        if (_legResume == LegResume.Anchored && _navigator != null)
            return _navigator.FootPosition == _currentQuery!.Value.Start.Position ? LegResume.Anchored : LegResume.None;
        if (!CanResumeSolidLeg)
            return _legResume;
        return _navigator == null ? LegResume.AwaitingFoot : LegResume.Anchored;
    }

    private void RecordMovementGroup(IChronicler chronicler)
    {
        // Group zero is a valid ID. A negative one explicitly means no membership.
        RecordValues.Look(chronicler, ref _movementGroupSession.GroupId, "MovementGroupId", 0);
        Vector3d? offset = _movementGroupSession.Member is { HasFormationOffset: true } member
            ? member.FormationOffset : null;
        RecordValues.Look(chronicler, ref offset, "FormationOffset", null);
        if (!offset.HasValue)
            return;

        bool? useOffset = null;
        if (HasLineOfSightPath)
            useOffset = _destination != _requestedDestination;
        else if (_movementGroupSession.Member is { ResumeDirect: true } saved)
            useOffset = saved.UseOffset;
        RecordValues.Look(chronicler, ref useOffset, "UseFormationOffset", null);
        if (chronicler.Mode == SerializationMode.Loading)
        {
            _movementGroupSession.Member = new MovementGroupMember
            {
                FormationOffset = offset.Value,
                HasFormationOffset = true,
                ResumeDirect = useOffset.HasValue,
                UseOffset = useOffset.GetValueOrDefault()
            };
        }
    }

    internal void ValidateRestoredTrek(PathQuery? query)
    {
        ChronicleGuard.ThrowIfTrue((_legResume == LegResume.AwaitingFoot) & (_standaloneActorId == Guid.Empty),
            message: "Only standalone steering can await a restored foot sample.");
        ChronicleGuard.ThrowIfTrue(_legResume != LegResume.None
            && query is not { Algorithm: PathAlgorithm.AStar, Traversal.StartMedium: TraversalMedium.Solid },
            message: "Only a walking A* trek can resume a saved leg.");
        ChronicleGuard.ThrowIfTrue(_isAtDestination && query.HasValue,
            message: "A completed steering session cannot still own an active query.");
        ChronicleGuard.ThrowIfTrue(MovementGroupID < -1, message: "Invalid steering group ID.");
        if (_movementGroupSession.Member != null)
            ChronicleGuard.ThrowIfTrue(MovementGroupID < 0 || query is not { ArrivalRadius: null },
                message: "A formation offset requires an active exact group trek.");
    }

    internal void RestoreValidatedSteering(NavSteering staged, PathQuery? query)
    {
        // Release the old actor's live ownership once, only after all nested reads succeed.
        ReleaseNavigationGuidance();
        ResetMovementGroupSession();
        _acquisitionState = null;
        LastAcquisitionStatus = null;
        _pendingCommittedAreaPolicy = null;
        _standaloneActorId = staged._standaloneActorId;
        _currentQuery = query;
        _legResume = staged._legResume;
        CopyTuning(staged);
        ClearPhasedPathRecheckSchedule();
        _pathCheckCooldown = 0;
        _hasLineOfSightPath = false;
        _shouldRequestPathThisFrame = query.HasValue;
        _shouldMove = query.HasValue;
        _movementGroupSession.GroupId = staged.MovementGroupID;
        _requestedDestination = query?.End.Position ?? Vector3d.Zero;
        _destination = _requestedDestination;
        // Restore intent only. A fresh sample publishes the foot and proves the leg again.
        if (staged._movementGroupSession.Member is { } member)
        {
            member.RequestedDestination = _requestedDestination;
            member.DestinationMapId = query.GetValueOrDefault().End.MapId;
            _movementGroupSession.Member = member;
        }
        _targetDirection = staged._targetDirection;
        _lastTargetDirection = staged._lastTargetDirection;
        _isStuck = staged._isStuck;
        _distanceToTarget = staged._distanceToTarget;
        _isAtDestination = staged._isAtDestination;
        _stoppedFrameCount = staged._stoppedFrameCount;
        _autoStopFrameCount = staged._autoStopFrameCount;
        _repathTries = staged._repathTries;
        _stuckFrameCount = staged._stuckFrameCount;
    }

    // Steering is optional in partial controller records. If omitted, keep only shell tuning.
    internal void CopyTuning(NavSteering staged)
    {
        _acquisitionMode = staged._acquisitionMode;
        _pathRecheckCooldownFrames = staged._pathRecheckCooldownFrames;
        _pathRecheckPhase = staged._pathRecheckPhase;
        _waypointTolerance = staged._waypointTolerance;
        _groupFactor = staged._groupFactor;
        _avoidFactor = staged._avoidFactor;
        CanPathfind = staged.CanPathfind;
        CanMove = staged.CanMove;
        BehaviorWeights = staged.BehaviorWeights;
        BrakingPower = staged.BrakingPower;
    }

    private void ReleaseNavigationGuidance()
    {
        ApproachTarget = null;
        _closingThroughoutGrace = false;
        _legResume = LegResume.None;
        _returnToLeg = LegReturn.None;
        LastMovementStatus = null;
        // Repeated manual input also comes through here with no instruction to clear.
        if (PendingTransition.HasValue)
            PendingTransition = null;
        CancelAcquisition();
        _navigationGuideLease?.Dispose();
        _navigationGuideLease = null;
        _navigationFlowFieldLease?.Dispose();
        _navigationFlowFieldLease = null;
    }

    private void ResetMovementGroupSession()
    {
        RemoveMovementGroupSession();
        _movementGroupSession.Reset();
    }

    #endregion
}
