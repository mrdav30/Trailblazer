//=======================================================================
// GravitasNavigator3D.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using Chronicler;
using Chronicler.Diagnostics;
using FixedMathSharp;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Queries;
using Gravitas.Support;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>
/// Adapts one Trailblazer navigator to a host-owned Gravitas kinematic body.
/// </summary>
/// <remarks>
/// The host advances Trailblazer and Gravitas, calls <see cref="Simulate()"/> to
/// publish the requested pose, advances Gravitas late simulation once for the
/// actor batch, and then calls <see cref="LateSimulate"/> to accept the
/// resolved pose.
/// <para>
/// Gravitas supplies ground contact and the accepted pose. The inherited
/// <c>ConfigureHeightmapGrounding</c> method only stores settings for this adapter.
/// </para>
/// </remarks>
public sealed class GravitasNavigator3D : Navigator
{
    private readonly SolidBody _body;
    private readonly Func<LSCollider, int>? _carrierIdResolver;
    private readonly Func<Vector3d, Fixed64?>? _waterSurface;
    private Fixed64? _acceptedSurface;
    private readonly Fixed64 _supportProbeRadius;
    private readonly Fixed64 _supportProbeOffset;
    private readonly Fixed64 _supportProbeDistance;
    private GravitasContact _contact;
    private Vector3d _requestedPosition;
    private FixedQuaternion _requestedRotation = FixedQuaternion.Identity;
    private bool _encodedTurn;
    private GravitasMotionFrame _physicsFrame;
    private bool _processingFrame;
    private SupportQueryPolicy _supportQuery;

    /// <summary>
    /// Creates an adapter bound to contexts that share the same GridForge world.
    /// </summary>
    /// <param name="context">The Trailblazer context that owns navigation state.</param>
    /// <param name="body">The active, host-owned Gravitas kinematic body.</param>
    /// <param name="supportLayers">Additional layer filter for physically eligible support surfaces.</param>
    /// <param name="supportProbeRadius">Positive radius of the downward probe, at most <see cref="ColliderSettings.MaximumGeometryReach"/>.</param>
    /// <param name="supportProbeOffset">Non-negative height above the accepted foot point where the sweep starts.</param>
    /// <param name="supportProbeDistance">Positive downward sweep distance.</param>
    /// <param name="carrierIdResolver">
    /// Optional deterministic, read-only lookup of a positive moving-platform identity.
    /// Return zero for inert support. Changing the sampled body or platform during lookup invalidates the commit.
    /// </param>
    /// <param name="waterSurface">Optional deterministic, read-only lookup at the accepted root position.
    /// Return the water height while wet, or null when dry. Liquid takes precedence over support.</param>
    public GravitasNavigator3D(
        TrailblazerWorldContext context,
        SolidBody body,
        PhysicsLayerMask supportLayers,
        Fixed64 supportProbeRadius,
        Fixed64 supportProbeOffset,
        Fixed64 supportProbeDistance,
        Func<LSCollider, int>? carrierIdResolver = null,
        Func<Vector3d, Fixed64?>? waterSurface = null)
    {
        ChronicleGuard.ThrowIfNull(body, nameof(body));
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            supportProbeRadius <= Fixed64.Zero || supportProbeRadius > ColliderSettings.MaximumGeometryReach,
            actualValue: null,
            nameof(supportProbeRadius),
            "Support probe radius must be positive and within the Gravitas geometry limit.");
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            supportProbeOffset < Fixed64.Zero,
            actualValue: null,
            nameof(supportProbeOffset),
            "Support probe offset cannot be negative.");
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            supportProbeDistance <= Fixed64.Zero,
            actualValue: null,
            nameof(supportProbeDistance),
            "Support probe distance must be positive.");

        _body = body;
        _carrierIdResolver = carrierIdResolver;
        _waterSurface = waterSurface;
        _supportProbeRadius = supportProbeRadius;
        _supportProbeOffset = supportProbeOffset;
        _supportProbeDistance = supportProbeDistance;
        SupportLayers = supportLayers;
        BindContext(context);
    }

    /// <summary>Gets the host-owned kinematic body resolved for this navigator.</summary>
    public SolidBody Body => _body;

    /// <summary>Gets the physical layers sampled for support after resolution.</summary>
    public PhysicsLayerMask SupportLayers { get; }

    private MotionTransfer _platformTransfer;

    /// <summary>Gets or sets the transfer policy for the next carrier contact sampled by this adapter.</summary>
    /// <remarks>Defaults to <see cref="MotionTransfer.None"/>. Configure before the first support sample.</remarks>
    public MotionTransfer PlatformTransfer
    {
        get => _platformTransfer;
        set
        {
            EnsureSupportQueryPolicyMutable();
            _platformTransfer = value;
        }
    }

    /// <summary>Gets the physical support outcome from the last accepted motion commit.</summary>
    /// <remarks>A steep contact can be found without grounding the motor. Incomplete probes
    /// and unrepresentable witnesses report <see cref="NavigationSupportStatus.Unavailable"/>.</remarks>
    public NavigationSupportStatus SupportStatus { get; private set; }

    /// <summary>Gets the execution status of the last bounded support probe, if one was issued.</summary>
    public PhysicsQueryExecutionStatus? LastSupportQueryExecutionStatus => _supportQuery.ExecutionStatus;

    /// <summary>Gets the work reported by the last bounded support probe, if one was issued.</summary>
    public PhysicsQueryWork? LastSupportQueryWork => _supportQuery.Work;

    /// <summary>Opts into bounded support probes with caller-owned scratch.</summary>
    /// <remarks>Call between motion operations. Scratch may be shared across sequential probes.</remarks>
    public void ConfigureSupportQueryBudget(PhysicsQueryBudget budget, PhysicsQueryScratch scratch)
    {
        EnsureSupportQueryPolicyMutable();
        _supportQuery.Configure(budget, scratch);
    }

    /// <summary>Restores synchronous support sampling and releases the scratch reference.</summary>
    public void ClearSupportQueryBudget()
    {
        EnsureSupportQueryPolicyMutable();
        _supportQuery = default;
    }

    /// <inheritdoc/>
    public override void BindContext(TrailblazerWorldContext context)
    {
        ChronicleGuard.ThrowIfNull(context, nameof(context));
        ChronicleGuard.ThrowIfArgument(
            !ReferenceEquals(context.World, _body.World),
            nameof(context),
            "Trailblazer and Gravitas must share the same GridForge world.");
        base.BindContext(context);
    }

    /// <inheritdoc/>
    /// <remarks>Advance both contexts before submitting targets. Without a motor, use
    /// <see cref="Navigator.SelectHostDisplacement"/> to supply propulsion for this step.</remarks>
    public override void Simulate()
    {
        BeginSubmission();
        try
        {
            base.Simulate();
            SubmitPose();
        }
        finally
        {
            _processingFrame = false;
        }
    }

    /// <inheritdoc/>
    /// <remarks>Use the same batch barrier as an ordinary step. The distance is in world units.</remarks>
    public override void Simulate(Fixed64 maxDistance)
    {
        BeginSubmission();
        try
        {
            base.Simulate(maxDistance);
            SubmitPose();
        }
        finally
        {
            _processingFrame = false;
        }
    }

    /// <inheritdoc/>
    /// <remarks>Only Success submits a target. Resolve the shared physics batch before accepting the landing.</remarks>
    public override NavigationGuideStatus Simulate(in NavigationTransitionInstruction instruction,
        Vector3d target, bool canOccupySource = false)
    {
        BeginSubmission();
        try
        {
            var status = base.Simulate(instruction, target, canOccupySource);
            if (status == NavigationGuideStatus.Success)
                SubmitPose();
            return status;
        }
        finally
        {
            _processingFrame = false;
        }
    }

    private void BeginSubmission()
    {
        ChronicleGuard.ThrowIfTrue(
            _processingFrame || HasPreparedFrame,
            nameof(GravitasNavigator3D),
            "The current frame is already in progress. Commit or abort before preparing another frame.");
        ValidateBody();
        // Steering can invoke host callbacks before motor traversal opens.
        _processingFrame = true;
    }

    private void SubmitPose()
    {
        try
        {
            // A steering or collision predicate can advance the clock.
            // Validate again before writing to the host transform.
            ValidatePendingFrameMotion();
            ValidateBody();
            var physics = _body.Context;
            _physicsFrame = new GravitasMotionFrame(Context!, physics, physics.Collisions.Version);
            Vector3d requestedPosition = Position + _positionDelta + _locomotionDisplacement;
            FixedQuaternion requestedRotation = GetPendingFrameRotation();
            ChronicleGuard.ThrowIfTrue(
                !_body.PositionTransform.TrySetWorldPose(requestedPosition, requestedRotation),
                nameof(FixedTransform),
                "The Gravitas host transform cannot represent the requested world pose.");
            _requestedRotation = _body.RotationTransform.WorldRotation;
            // A rotated parent can round the world-to-local round trip. Keep
            // carrier rotation separate from conversion of a voluntary turn.
            _encodedTurn = _requestedRotation != requestedRotation
                && (_rotationDelta == FixedQuaternion.Identity || _rotationDelta == -FixedQuaternion.Identity);
        }
        catch
        {
            // No pose reached the host. Release the proposal so it can be prepared again.
            DiscardPreparedMotion();
            throw;
        }
        _requestedPosition = _body.PositionTransform.WorldPosition;
    }

    /// <summary>Discards the prepared navigation step without advancing the turn.</summary>
    /// <remarks>The host owns rollback of the submitted transform and any resolved physics state.</remarks>
    public override void AbortFrameMotion()
    {
        RequireOutsideMotionCallback();
        base.AbortFrameMotion();
    }

    /// <inheritdoc/>
    /// <remarks>Resolve the entire Gravitas batch once before committing. An early call leaves the
    /// request pending. Resolve once and retry in this frame, or abort and restore host state.</remarks>
    public override void LateSimulate()
    {
        RequireOutsideMotionCallback();
        ChronicleGuard.ThrowIfTrue(
            !HasPreparedFrame,
            nameof(GravitasNavigator3D),
            "The current frame must be prepared before it can be committed.");
        ValidatePendingFrameMotion();
        ValidateBody();
        _physicsFrame.Validate(Context!, _body.Context, _body.Context.Collisions.Version);

        _processingFrame = true;
        try
        {
            AcceptBodyPose();
        }
        finally
        {
            _processingFrame = false;
        }
    }

    private void AcceptBodyPose()
    {
        Vector3d acceptedPosition = _body.Position3d;
        FixedQuaternion acceptedRotation = _body.Rotation;

        Fixed64? surface = null;
        if (_waterSurface != null)
        {
            var source = new Physics3DSupportState(_body.Collider);
            surface = _waterSurface(acceptedPosition);
            ChronicleGuard.ThrowIfTrue(!source.IsCurrent, message: "Water lookup changed the resolved body.");
        }
        var contact = GravitasContactTranslator.Sample(
            _body,
            acceptedPosition,
            BodyShape.RootToFootOffsetY,
            SupportLayers,
            _supportProbeRadius,
            _supportProbeOffset,
            _supportProbeDistance,
            Motor?.Handler.Move.SlopeLimit ?? MoveLocomotion.DefaultSlopeLimit,
            _carrierIdResolver,
            ref _supportQuery,
            out var supportStatus);
        // Both host lookups can invalidate the frame. Publish neither sample
        // until the controller confirms the same clock and step.
        ValidatePendingFrameMotion();
        _physicsFrame.Validate(Context!, _body.Context, _body.Context.Collisions.Version);
        if ((_waterSurface != null) | (_carrierIdResolver != null))
            ChronicleGuard.ThrowIfTrue(!_body.IsKinematic | (_body.Position3d != acceptedPosition)
                | (_body.Rotation != acceptedRotation), message: "A contact lookup changed the resolved body.");
        _contact = contact;
        _acceptedSurface = surface;
        SupportStatus = supportStatus;

        bool clipped = acceptedPosition != _requestedPosition;
        var external = clipped ? ResolveExternalTravel(acceptedPosition) : _positionDelta;
        if (LeavingSupport(acceptedPosition, external))
        {
            _contact = default;
            SupportStatus = NavigationSupportStatus.NoSupport;
        }

        // A resolver may return the opposite quaternion sign for the same pose.
        bool deflected = acceptedRotation != _requestedRotation && acceptedRotation != -_requestedRotation;
        CommitResolvedMotion(acceptedPosition, external, acceptedRotation,
            notifyCollision: deflected || (clipped && ClippedInMovementPlane(acceptedPosition)),
            acceptedTurnProposal: _encodedTurn && !deflected);
    }

    // Landing alone must not turn a walking actor toward a deliberate strafe.
    private bool ClippedInMovementPlane(Vector3d accepted) =>
        accepted.X != _requestedPosition.X || accepted.Z != _requestedPosition.Z || UsesThreeDimensionalFacing();

    private Vector3d ResolveExternalTravel(Vector3d accepted)
    {
        if (_positionDelta == Vector3d.Zero)
            return Vector3d.Zero;

        // A wall can clip X without changing Y. Credit queued carry first on clipped axes,
        // bounded by actual travel so a blocked downward correction cannot create ascent.
        var travel = accepted - Position;
        return new Vector3d(
            MotionAcceptance.AcceptedCarry(_positionDelta.X, travel.X, accepted.X == _requestedPosition.X),
            MotionAcceptance.AcceptedCarry(_positionDelta.Y, travel.Y, accepted.Y == _requestedPosition.Y),
            MotionAcceptance.AcceptedCarry(_positionDelta.Z, travel.Z, accepted.Z == _requestedPosition.Z));
    }

    private bool LeavingSupport(Vector3d accepted, Vector3d external) =>
        // A downward probe can still reach the floor during the first few steps of ascent.
        // A host-propelled vehicle supplies no launch flags. The accepted ascent
        // relative to external travel is the evidence that it left support.
        _contact.HasSupport && (Motor is not { } motor || motor.HasPendingLaunch || motor.IsJumping || motor.HasPendingFlight)
        && accepted.Y - BodyShape.RootToFootOffsetY > _contact.SurfaceLevel
        && Vector3d.CompareProjection(accepted - Position, external, _contact.SurfaceNormal) > 0;

    /// <inheritdoc/>
    public override void CheckTrekCondition()
    {
        if (_contact.HasSupport)
        {
            // The floor remains observable beneath a pool. Only Solid can attach the swimmer to it.
            SetTrekCondition(
                _acceptedSurface.HasValue ? TraversalMedium.Liquid : TraversalMedium.Solid,
                _acceptedSurface ?? _contact.SurfaceLevel,
                new GroundCondition
                {
                    SurfaceNormal = _contact.SurfaceNormal,
                    Platform = _contact.Platform,
                    SurfaceFriction = _contact.SurfaceFriction,
                    MotionTransferState = PlatformTransfer
                });
            return;
        }

        if (_acceptedSurface.HasValue)
            SetWaterContact(_acceptedSurface.Value);
        else
            SetTrekCondition(medium: TraversalMedium.Gas, surfaceLevel: FootPosition.Y);
    }

    /// <inheritdoc/>
    protected override bool TryCommitPhysicalProfileReplacement(
        NavigationAgentProfile replacement,
        Vector3d replacementRootPosition,
        Action publishNavigationState,
        out Exception? notificationException)
    {
        notificationException = null;
        if (!TryGetProfileReplacementGeometry(replacement, out var definition, out var localOffset))
            return false;

        ValidateBody();
        ColliderReconfigurationStatus status = _body.TryReconfigureCollider(
            definition, localOffset, replacementRootPosition, out _, out notificationException,
            publishSynchronizedState: publishNavigationState);
        return status is ColliderReconfigurationStatus.Applied or ColliderReconfigurationStatus.Unchanged;
    }

    /// <summary>Replaces the navigation profile using bounded native physical clearance.</summary>
    /// <remarks>
    /// Call between motion operations with caller-owned scratch. Work covers native detached preparation
    /// and clearance. Navigation preflight, publication, and notifications surround that query.
    /// A nested replacement on this Navigator returns <see cref="NavigationProfileReplacementStatus.UnsafeLifecycle"/>
    /// before clearance, even during contact exit notifications.
    /// An incomplete query preserves state. Notification failures propagate after commitment.
    /// </remarks>
    /// <param name="replacement">The complete immutable replacement profile.</param>
    /// <param name="budget">Native clearance work limits.</param>
    /// <param name="scratch">Scratch reusable across sequential queries.</param>
    /// <param name="clearanceStatus">The native result, or null when rejected before the query.</param>
    /// <param name="work">The native clearance work, including when notifications fail.</param>
    /// <returns>The complete navigation and physical replacement outcome.</returns>
    public NavigationProfileReplacementStatus TryReplaceNavigationProfile(NavigationAgentProfile replacement,
        in PhysicsQueryBudget budget, PhysicsQueryScratch scratch,
        out PhysicsQueryExecutionStatus? clearanceStatus, out PhysicsQueryWork work)
    {
        clearanceStatus = null;
        work = default;
        ChronicleGuard.ThrowIfNull(scratch, nameof(scratch));
        if (_processingFrame || HasPreparedFrame)
            return NavigationProfileReplacementStatus.UnsafeLifecycle;

        PhysicsQueryBudget limits = budget;
        PhysicsQueryExecutionStatus? observedStatus = null;
        PhysicsQueryWork observedWork = default;
        try
        {
            return TryReplaceNavigationProfile(replacement, Commit);
        }
        finally
        {
            clearanceStatus = observedStatus;
            work = observedWork;
        }

        NavigationProfileReplacementStatus Commit(NavigationAgentProfile profile, Vector3d position,
            Action publish, out Exception? failure)
        {
            failure = null;
            if (!TryGetProfileReplacementGeometry(profile, out var definition, out var localOffset))
                return NavigationProfileReplacementStatus.PhysicalFitRejected;
            ValidateBody();
            observedStatus = _body.TryReconfigureCollider(definition, localOffset, position, limits, scratch,
                out var result, out _, out failure, out observedWork, publish);
            return ProfileReplacementQueryResult.Resolve(observedStatus.Value, result);
        }
    }

    private bool TryGetProfileReplacementGeometry(NavigationAgentProfile replacement,
        out ColliderShapeDefinition definition, out Vector3d localOffset)
    {
        definition = default;
        localOffset = default;
        KinematicBodyShape shape = replacement.Shape;
        bool hasUnitScale = _body.PositionTransform.TryGetLossyScale(
                out Vector3d physicalScale)
            & physicalScale == Vector3d.One;
        if (!hasUnitScale
            || _body.Collider is not LSCapsuleCollider
            || shape.Radius <= Fixed64.Zero
            || Fixed64.CompareProducts(
                shape.Height,
                Fixed64.One,
                shape.Radius,
                Fixed64.Two) < 0)
        {
            return false;
        }

        localOffset = Vector3d.Up * (shape.Height * Fixed64.Half - shape.RootToFootOffsetY);
        definition = ColliderShapeDefinition.Capsule(shape.Radius, shape.Height);
        return true;
    }

    /// <inheritdoc/>
    public override void Reset()
    {
        RequireOutsideMotionCallback();
        base.Reset();
        ClearPreparedMotion();
    }

    /// <inheritdoc/>
    public override void RecordData(IChronicler chronicler)
    {
        if (chronicler.Mode == SerializationMode.Loading)
            RequireOutsideMotionCallback();
        base.RecordData(chronicler);
        // A rejected base population must leave the live prepared frame intact.
        // The body is restored by the host; do not sample or mutate it here.
        if (chronicler.Mode == SerializationMode.Loading)
            ClearPreparedMotion();
    }

    private void ClearPreparedMotion()
    {
        _contact = default;
        _acceptedSurface = null;
        SupportStatus = NavigationSupportStatus.NotApplicable;
        _supportQuery.ResetDiagnostics();
        _requestedPosition = Vector3d.Zero;
        _requestedRotation = FixedQuaternion.Identity;
        _encodedTurn = false;
    }

    private void ValidateBody()
    {
        ChronicleGuard.ThrowIfTrue(
            !_body.Active,
            nameof(SolidBody),
            "Gravitas body must remain active while the adapter is in use.");
        ChronicleGuard.ThrowIfTrue(
            !_body.IsKinematic,
            nameof(SolidBody),
            "GravitasNavigator3D requires a kinematic body.");
        ChronicleGuard.ThrowIfTrue(
            !_body.Context.Query3D.IsSupportSource(_body.Collider),
            nameof(SolidBody),
            "The body collider must be active and registered in its physics world.");
    }

    private void RequireOutsideMotionCallback() => ChronicleGuard.ThrowIfTrue(
        _processingFrame,
        message: "Finish the current motion callback before changing the frame.");

    private void EnsureSupportQueryPolicyMutable() => ChronicleGuard.ThrowIfTrue(
        _processingFrame || HasPreparedFrame,
        message: "Commit the prepared motion before changing the support query policy.");
}
