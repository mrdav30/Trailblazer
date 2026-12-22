//=======================================================================
// Navigator.Serialization.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using FixedMathSharp;
using GridForge.Grids.Topology;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Stages and applies recorded navigator state.</content>
public abstract partial class Navigator
{
    private const int LegacyZeroRotationSchemaVersion = 10;
    private const int CurrentSerializationSchemaVersion = 11;

    #region Serialization

    /// <inheritdoc />
    public virtual void RecordData(IChronicler chronicler)
    {
        RequireOutsideFrame();
        bool isLoading = chronicler.Mode == SerializationMode.Loading;
        // A validated load can retire a proposal. Saving must never capture
        // one, including on shells with no turn or motor to guard the frame.
        ChronicleGuard.ThrowIfTrue(!isLoading && HasPreparedFrame,
            message: "Commit or abort the prepared frame before saving the Navigator.");
        int schemaVersion = isLoading ? 0 : CurrentSerializationSchemaVersion;
        var navigationProfileRecord = isLoading
            ? new NavigationAgentProfileRecord()
            : new NavigationAgentProfileRecord(_navigationProfile);
        Vector3d position = isLoading ? Vector3d.Zero : _position;
        TrekCondition frameCondition = isLoading ? new TrekCondition() : _frameCondition.Clone();
        var pathSession = new NavigatorPathSessionRecord();
        // A missing session is valid only without steering. Read any supplied
        // session even then, so a mismatched active route cannot slip through.
        if (!isLoading || _steering == null)
            pathSession.Capture(_steering?.CurrentQuery);

        // Validate the exact schema, shell profile, restored frame, and durable
        // query before any state on the existing runtime shell is changed.
        RecordValues.Look(chronicler, ref schemaVersion, "SchemaVersion", 0);
        Modules.Record(chronicler);
        RecordDeep.Look(chronicler, ref navigationProfileRecord, "NavigationProfile");
        RecordValues.Look(chronicler, ref position, "Position", Vector3d.Zero);
        RecordDeepStruct.Look(chronicler, ref frameCondition, "FrameCondition");
        if (isLoading || _steering != null)
            RecordDeep.Look(chronicler, ref pathSession, "PathSession");

        NavSteering? stagedSteering = null;
        NavTurning? stagedTurn = null;
        NavMotor? stagedMotor = null;
        PathQuery? restoredQuery = null;
        if (isLoading)
        {
            RequireSetup();
            ChronicleGuard.ThrowIfTrue(
                schemaVersion != CurrentSerializationSchemaVersion && schemaVersion != LegacyZeroRotationSchemaVersion,
                message: "Serialized Navigator schema is missing, retired, or unsupported.");
            ChronicleGuard.ThrowIfTrue(
                !navigationProfileRecord.TryCreate(out NavigationAgentProfile recordedProfile)
                || recordedProfile != _navigationProfile,
                message: "Serialized navigation profile must exactly match the configured Navigator shell.");
            ChronicleGuard.ThrowIfTrue(
                !TraversalTransitionDefinition.IsKnownMedium(frameCondition.Medium),
                message: "Serialized Navigator traversal medium is missing or unsupported.");

            Vector3d loadedFootPosition =
                position + Vector3d.Down * _navigationProfile.Shape.RootToFootOffsetY;
            ChronicleGuard.ThrowIfTrue(
                !pathSession.TryCreateQuery(
                    loadedFootPosition,
                    frameCondition.Medium,
                    _navigationProfile,
                    out restoredQuery)
                || (restoredQuery.HasValue && _steering == null),
                message: "Serialized Navigator path session is missing, invalid, or unsupported.");

            stagedMotor = ValidateNestedRecords(chronicler, frameCondition, out stagedTurn, out stagedSteering);
        }

        var lastExternal = _lastExternal;
        Vector3d lastPosition = isLoading ? Vector3d.Zero : _lastPosition;
        FixedQuaternion rotation = isLoading ? FixedQuaternion.Identity : _rotation;
        Vector3d velocity = isLoading ? Vector3d.Zero : _velocity;
        Fixed64 speed = isLoading ? Fixed64.Zero : _speed;
        Vector3d acceleration = isLoading ? Vector3d.Zero : _acceleration;
        Guid globalId = isLoading ? Guid.Empty : _globalId;
        byte occupantGroupId = isLoading ? (byte)1 : _occupantGroupId;
        bool faceMovement = FaceMovement;
        bool isLockedOn = !isLoading && _isLockedOn;
        Fixed64 stuckThresholdSpeed = isLoading ? Fixed64.Zero : _stuckThresholdSpeed;
        bool isGuided = !isLoading && _isGuided;
        TrekRequest frameRequest = isLoading ? new TrekRequest() : _frameRequest.Clone();
        NavigatorHeightmapGroundingSettings heightmapGrounding = isLoading
            ? new NavigatorHeightmapGroundingSettings()
            : _heightmapGrounding;

        RecordValues.Look(chronicler, ref lastPosition, "LastPosition", Vector3d.Zero);
        RecordValues.Look(chronicler, ref lastExternal, "LastExternal", Vector3d.Zero);
        RecordValues.Look(chronicler, ref rotation, "Rotation", FixedQuaternion.Identity);
        RecordValues.Look(chronicler, ref velocity, "Velocity", Vector3d.Zero);
        RecordValues.Look(chronicler, ref speed, "Speed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref acceleration, "Acceleration", Vector3d.Zero);
        RecordValues.Look(chronicler, ref globalId, "GlobalId", Guid.Empty);
        RecordValues.Look(chronicler, ref occupantGroupId, "OccupantGroupId", (byte)1);
        if (_turning != null)
            RecordValues.Look(chronicler, ref faceMovement, "FaceMovement", true);
        RecordValues.Look(chronicler, ref isLockedOn, "IsLockedOn", false);
        RecordValues.Look(chronicler, ref stuckThresholdSpeed, "StuckThresholdSpeed", Fixed64.Zero);
        RecordValues.Look(chronicler, ref isGuided, "IsGuided", false);
        RecordDeepStruct.Look(chronicler, ref frameRequest, "FrameRequest");
        RecordDeep.Look(chronicler, ref heightmapGrounding, "HeightmapGrounding");

        if (isLoading)
        {
            stagedSteering?.ValidateArrival(restoredQuery);
            ChronicleGuard.ThrowIfTrue(isGuided != restoredQuery.HasValue,
                message: "Serialized guided state must agree with the Navigator path session.");
            if (rotation == FixedQuaternion.Zero)
            {
                ChronicleGuard.ThrowIfTrue(schemaVersion != LegacyZeroRotationSchemaVersion,
                    message: "Serialized Navigator rotation must be nonzero.");
                rotation = FixedQuaternion.Identity;
            }

            // A sparse hole, like a point outside the world, requires no ticket.
            var world = RequireContext().World;
            var pick = world.PickPhysicalCell(OccupancySample(position, _navigationProfile, frameCondition.Medium),
                out _, out var voxel);
            ChronicleGuard.ThrowIfTrue(pick == GridPhysicalPickStatus.UnsupportedGeometry
                || !NavigatorOccupancyTracker.CanOccupy(world, this, voxel),
                message: "The restored Navigator cannot occupy its saved position.");

            // Keep the exact ticket for a same-identity handoff. A changed identity
            // must retire every registration still keyed by the old ID first.
            if (globalId != _globalId)
            {
                var ids = RequireContext().Navigation.NavigatorIds;
                ids.Reserve(globalId);
                try
                {
                    RetireOccupantIdentity(world);
                }
                catch
                {
                    ids.Release(globalId);
                    throw;
                }
                ids.Release(_globalId);
                Occupancy = default;
            }
            DiscardPreparedMotion();
            _motionConsumed = false;
            _position = position;
            _lastPosition = lastPosition;
            _lastExternal = lastExternal;
            LastStepOutcome = default;
            _rotation = rotation;
            _velocity = velocity;
            _speed = speed;
            _acceleration = acceleration;
            _globalId = globalId;
            _occupantGroupId = occupantGroupId;
            _faceMovement = faceMovement;
            _isLockedOn = isLockedOn;
            _stuckThresholdSpeed = stuckThresholdSpeed;
            _isGuided = isGuided;
            _frameCondition = frameCondition;
            _frameRequest = frameRequest;
            _heightmapGrounding = heightmapGrounding;
        }

        if (stagedSteering != null)
            _steering!.RestoreValidatedSteering(stagedSteering, restoredQuery);
        else if (!isLoading && _steering != null)
            RecordDeep.Look(chronicler, ref _steering, "Steering");
        if (stagedTurn != null)
            _turning!.RestoreValidatedTurn(stagedTurn);
        else if (!isLoading && _turning != null)
            RecordDeep.Look(chronicler, ref _turning, "Turning");
        if (stagedMotor != null)
            _motor!.RestoreValidatedMotor(stagedMotor);
        else if (!isLoading && _motor != null)
            RecordDeep.Look(chronicler, ref _motor, "Motor");

        if (isLoading)
        {
            TrailblazerWorldContext context = RequireContext();
            _acceptedTransitionLanding = _actionStarted = false;

            Forward = Rotation != FixedQuaternion.Identity
                ? Rotation.Rotate(Vector3d.Forward)
                : Vector3d.Forward;

            _isSet = true;
            // Derived shells can omit every controller and still restore occupancy.
            _isInitialized = _motor != null || _turning != null || _steering != null;

            _steering?.BindContext(context);
            _steering?.BindNavigator(this);

            _motor?.BindMotorContext(context);

            _turning?.BindTurnContext(context);
            _turning?.UpdateRadius(Radius);

            _lastCommittedCell = null;
            PublishCommittedCell(_frameCondition.Medium, restoring: true);
        }
    }

    private NavMotor? ValidateNestedRecords(IChronicler chronicler, TrekCondition frameCondition,
        out NavTurning? stagedTurn, out NavSteering? stagedSteering)
    {
        TrailblazerWorldContext context = RequireContext();
        stagedSteering = null;
        if (_steering != null)
        {
            _steering.RequireOutsideSampling();
            var steering = NavSteering.CreateSerializationValidationShell();
            steering.CopyTuning(_steering);
            RecordDeep.Look(chronicler, ref steering, "Steering");
            stagedSteering = steering;
        }

        stagedTurn = null;
        if (_turning != null)
        {
            var turning = new NavTurning(context, Radius);
            RecordDeep.Look(chronicler, ref turning, "Turning");
            if (turning.HasLoadedRecord)
                stagedTurn = turning;
        }

        if (_motor != null)
        {
            // Installed kinds come from the record. The host factory may return live actor modules.
            var motor = new NavMotor(context, frameCondition);
            RecordDeep.Look(chronicler, ref motor, "Motor");
            ChronicleGuard.ThrowIfTrue(
                motor.Handler.Move.MaxSlowSpeed < Fixed64.Zero
                || motor.Handler.Move.MaxModerateSpeed < Fixed64.Zero
                || motor.Handler.Move.MaxFastSpeed < Fixed64.Zero
                || motor.Handler.Move.MaxSidewaysSpeed < Fixed64.Zero
                || motor.Handler.Move.MaxBackwardsSpeed < Fixed64.Zero
                || motor.Handler.Move.MaxGroundAcceleration < Fixed64.Zero
                || motor.Handler.Move.MaxAirAcceleration < Fixed64.Zero,
                message: "Serialized movement limits must be non-negative.");

            // An absent Motor preserves the shell. A present but inactive motor would
            // leave an active Navigator unable to prepare any subsequent traversal.
            if (!motor.Handler.HasLoadedRecord)
                return null;
            ChronicleGuard.ThrowIfTrue(!motor.IsInitialized, message: "A recorded Navigator motor must be initialized.");
            return motor;
        }
        return null;
    }

    #endregion
}
