//=======================================================================
// Navigator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using Chronicler;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>
/// Base class for an object that owns movement, traversal state, and simulation flow.
/// </summary>
/// <remarks>
/// This class acts as a bridge between the simulation logic and the entity's external representation.
/// It defines common traversal behaviors and lifecycle methods that can be extended by concrete implementations.
/// </remarks>
[Serializable]
public abstract partial class Navigator : INavigate, IRecordable
{
    #region Fields

    /// <inheritdoc cref="Position"/>
    protected Vector3d _position;

    /// <inheritdoc cref="LastPosition"/>
    protected Vector3d _lastPosition;

    /// <inheritdoc cref="Rotation"/>
    protected FixedQuaternion _rotation = FixedQuaternion.Identity;

    /// <inheritdoc cref="Velocity"/>
    protected Vector3d _velocity;

    /// <inheritdoc cref="Speed"/>
    protected Fixed64 _speed;

    /// <inheritdoc cref="Acceleration"/>
    protected Vector3d _acceleration;

    /// <inheritdoc cref="NavigationProfile"/>
    private NavigationAgentProfile _navigationProfile;

    /// <summary>
    /// Stable runtime identity used for occupancy and steering coordination.
    /// </summary>
    /// <remarks>
    /// By default this is allocated deterministically from object setup order.
    /// Hosts can override it during setup
    /// when a broader simulation stack already owns stable agent ids.
    /// </remarks>
    protected Guid _globalId;

    private byte _occupantGroupId = 1;

    private bool _isLockedOn;

    /// <summary>
    /// The controller responsible for managing the object's desired movement direction.
    /// </summary>
    protected NavSteering? _steering;

    /// <summary>
    /// The controller responsible for managing the object's rotation towards the movement direction.
    /// </summary>
    protected NavTurning? _turning;

    // A derived host must not inject a standalone motor or share another controller's actor state.
    private protected NavMotor? _motor;

    private Fixed64 _stuckThresholdSpeed;

    private bool _isGuided;

    /// <summary>
    /// The change in position to apply during the current simulation frame.
    /// </summary>
    protected Vector3d _positionDelta;

    /// <summary>
    /// The change in rotation to apply during the current simulation frame.
    /// </summary>
    protected FixedQuaternion _rotationDelta = FixedQuaternion.Identity;

    /// <summary>
    /// The locomotion displacement accumulated for the current fixed frame, with the timestep already applied.
    /// </summary>
    protected Vector3d _locomotionDisplacement;

    /// <summary>
    /// Indicates whether the Navigator has been set.
    /// </summary>
    protected bool _isSet;

    /// <summary>
    /// Indicates whether the Navigator has been initialized.
    /// </summary>
    protected bool _isInitialized;

    /// <inheritdoc cref="TrekCondition"/>
    protected TrekCondition _frameCondition = new();

    /// <inheritdoc cref="TrekRequest"/>
    protected TrekRequest _frameRequest = new();

    private NavigationTransitionInstruction? _pendingTransition;
    private bool _acceptedTransitionLanding;

    private NavigationCommittedCellState? _lastCommittedCell;

    internal NavigatorOccupancyTracker Occupancy;

    private TrailblazerWorldContext? _context;

    private NavigatorHeightmapGroundingSettings _heightmapGrounding = new();

    #endregion

    #region State - Identity / Transform

    /// <inheritdoc/>
    public Vector3d Position => _position;

    /// <inheritdoc/>
    public Vector3d LastPosition => _lastPosition;

    /// <inheritdoc/>
    public FixedQuaternion Rotation => _rotation;

    /// <inheritdoc/>
    public Vector3d Forward { get; protected set; }

    /// <inheritdoc/>
    /// <remarks>Derived from committed world displacement divided by the context's fixed timestep.</remarks>
    public Vector3d Velocity => _velocity;

    /// <inheritdoc/>
    public Fixed64 Speed => _speed;

    /// <inheritdoc/>
    /// <remarks>Derived from the change in committed velocity divided by the context's fixed timestep.</remarks>
    public Vector3d Acceleration => _acceleration;

    /// <summary>
    /// Minimum velocity threshold used to determine if the object is considered stuck.
    /// </summary>
    public Fixed64 StuckThresholdSpeed => _stuckThresholdSpeed;

    /// <summary>
    /// Indicates whether the Navigator is currently active and ready for simulation.
    /// </summary>
    public bool IsActive => _isSet && _isInitialized;

    /// <summary>
    /// Gets the world context this navigator is bound to.
    /// </summary>
    public TrailblazerWorldContext? Context => _context;

    #endregion

    #region State - Controllers

    /// <summary>
    /// The controller responsible for managing the object's desired movement direction.
    /// </summary>
    public NavSteering? Steering => _steering;

    /// <summary>
    /// The controller responsible for managing the object's rotation towards the movement direction.
    /// </summary>
    public NavTurning? Turning => _turning;

    /// <summary>
    /// Gets the controller-owned motor for inspecting state, subscribing to events and configuring locomotion.
    /// </summary>
    /// <remarks>Use the Navigator for frame motion, contact updates, reset and restore.
    /// Override <see cref="CreateLocomotionProfile"/> to select modules at initialization.</remarks>
    public NavMotor? Motor => _motor;

    /// <summary>
    /// Indicates whether the current traversal session owns navigation guidance.
    /// </summary>
    public bool IsGuided => _isGuided;

    #endregion

    #region Settings

    /// <summary>
    /// Gets the exact immutable navigation profile supplied during setup.
    /// </summary>
    public NavigationAgentProfile NavigationProfile => _navigationProfile;

    /// <inheritdoc/>
    public KinematicBodyShape BodyShape => NavigationProfile.Shape;

    /// <inheritdoc/>
    public Fixed64 Radius => BodyShape.Radius;

    /// <summary>
    /// Gets the derived world-space foot point used by navigation and locomotion.
    /// </summary>
    public Vector3d FootPosition => Position + Vector3d.Down * BodyShape.RootToFootOffsetY;

    /// <summary>
    /// Gets the opt-in heightmap grounding settings owned by this navigator.
    /// </summary>
    public NavigatorHeightmapGroundingSettings HeightmapGrounding => _heightmapGrounding;

    /// <summary>
    /// Gets or sets a value indicating whether the object is currently locked on to a target.
    /// </summary>
    public bool IsLockedOn { get => _isLockedOn; set => _isLockedOn = value; }

    /// <summary>Allow movement and guidance to suggest a turn when idle. Explicit facing remains available.</summary>
    public bool FaceMovement { get; set; } = true;

    /// <summary>Gets the exact transition action currently awaiting host completion.</summary>
    public NavigationTransitionInstruction? PendingTransition => _pendingTransition;

    /// <summary>Gets the effective navigation cell resolved after the latest motion commit.</summary>
    public NavigationCommittedCellState? LastCommittedCell => _lastCommittedCell;

    /// <summary>Occurs after committed motion enters a different effective cell or leaves navigation data.</summary>
    public event Action<NavigationCommittedCellState?>? CommittedCellChanged;

    #endregion

    #region Voxel Occupancy

    /// <inheritdoc cref="_globalId"/>
    public Guid GlobalId => _globalId;

    /// <inheritdoc />
    public byte OccupantGroupId { get => _occupantGroupId; set => _occupantGroupId = value; }

    #endregion

    #region Setup / Initialization

    /// <summary>
    /// Initializes a new unbound navigator. Bind it to a context before setup.
    /// </summary>
    protected Navigator() { }

    /// <summary>
    /// Initializes a new navigator bound to the supplied world context.
    /// </summary>
    protected Navigator(TrailblazerWorldContext context)
    {
        BindContext(context);
    }

    /// <summary>
    /// Binds this navigator to a world context before setup.
    /// </summary>
    public virtual void BindContext(TrailblazerWorldContext context)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);

        if (ReferenceEquals(_context, context))
            return;

        ChronicleGuard.ThrowIfTrue(
            _isSet || _isInitialized,
            message: "Navigator context cannot be changed after setup. Call Reset() before rebinding.");

        _context = context;
        _steering?.BindContext(context);
        _motor?.BindMotorContext(context);
        _turning?.BindContext(context);
    }

    /// <summary>
    /// Initializes and activates the object with the specified condition, position, and optional parameters.
    /// </summary>
    /// <param name="context">The world context that owns this navigator.</param>
    /// <param name="condition">The condition that determines how the object is initialized and activated.</param>
    /// <param name="position">The position in world coordinates where the object will be placed.</param>
    /// <param name="rotation">The starting rotation. Null selects <see cref="FixedQuaternion.Identity"/>.</param>
    /// <param name="velocity">The optional initial velocity of the object. If null, the object is initialized with zero velocity.</param>
    /// <param name="navigationProfile">The exact body geometry and traversal capabilities owned by the object.</param>
    /// <param name="globalId">The optional global identifier for the object. If null, a new identifier may be generated.</param>
    /// <exception cref="ArgumentException"><paramref name="rotation"/> is zero.</exception>
    public virtual void Activate(
        TrailblazerWorldContext context,
        TrekCondition condition,
        Vector3d position,
        NavigationAgentProfile navigationProfile,
        FixedQuaternion? rotation = null,
        Vector3d? velocity = null,
        Guid? globalId = null)
    {
        ValidateStartingRotation(rotation);
        BindContext(context);
        Activate(condition, position, navigationProfile, rotation, velocity, globalId);
    }

    /// <summary>
    /// Initializes and activates the object with the specified condition, position, and optional parameters.
    /// </summary>
    /// <param name="condition">The condition that determines how the object is initialized and activated.</param>
    /// <param name="position">The position in world coordinates where the object will be placed.</param>
    /// <param name="rotation">The starting rotation. Null selects <see cref="FixedQuaternion.Identity"/>.</param>
    /// <param name="velocity">The optional initial velocity of the object. If null, the object is initialized with zero velocity.</param>
    /// <param name="navigationProfile">The exact body geometry and traversal capabilities owned by the object.</param>
    /// <param name="globalId">The optional global identifier for the object. If null, a new identifier may be generated.</param>
    /// <exception cref="ArgumentException"><paramref name="rotation"/> is zero.</exception>
    public virtual void Activate(
        TrekCondition condition,
        Vector3d position,
        NavigationAgentProfile navigationProfile,
        FixedQuaternion? rotation = null,
        Vector3d? velocity = null,
        Guid? globalId = null)
    {
        Setup(position, navigationProfile, rotation, velocity, globalId);
        Initialize(condition);
    }

    /// <summary>
    /// Sets the initial position, exact navigation profile, rotation, velocity, and optional stable identity.
    /// </summary>
    /// <param name="context">The world context that owns this navigator.</param>
    /// <param name="position">Initial world-space position.</param>
    /// <param name="rotation">The starting rotation. Null selects <see cref="FixedQuaternion.Identity"/>.</param>
    /// <param name="velocity">Optional initial velocity.</param>
    /// <param name="navigationProfile">The exact body geometry and traversal capabilities owned by the object.</param>
    /// <param name="globalId">Optional host-provided stable identity. When omitted, Trailblazer assigns one deterministically from setup order.</param>
    /// <exception cref="ArgumentException"><paramref name="rotation"/> is zero.</exception>
    public virtual void Setup(
        TrailblazerWorldContext context,
        Vector3d position,
        NavigationAgentProfile navigationProfile,
        FixedQuaternion? rotation = null,
        Vector3d? velocity = null,
        Guid? globalId = null)
    {
        ValidateStartingRotation(rotation);
        BindContext(context);
        Setup(position, navigationProfile, rotation, velocity, globalId);
    }

    /// <summary>
    /// Sets the initial position, exact navigation profile, rotation, velocity, and optional stable identity.
    /// </summary>
    /// <param name="position">Initial world-space position.</param>
    /// <param name="rotation">The starting rotation. Null selects <see cref="FixedQuaternion.Identity"/>.</param>
    /// <param name="velocity">Optional initial velocity.</param>
    /// <param name="navigationProfile">The exact body geometry and traversal capabilities owned by the object.</param>
    /// <param name="globalId">Optional host-provided stable identity. When omitted, Trailblazer assigns one deterministically from setup order.</param>
    /// <exception cref="ArgumentException"><paramref name="rotation"/> is zero.</exception>
    public virtual void Setup(
        Vector3d position,
        NavigationAgentProfile navigationProfile,
        FixedQuaternion? rotation = null,
        Vector3d? velocity = null,
        Guid? globalId = null)
    {
        ChronicleGuard.ThrowIfTrue(
            _isSet || _isInitialized,
            message: "Navigator is already set up. Call Reset() before setting it up again.");

        ValidateStartingRotation(rotation);
        EnsureContextForSetup();
        navigationProfile.Validate(nameof(navigationProfile));

        ChronicleGuard.ThrowIfArgument(
            globalId.HasValue && globalId.Value == Guid.Empty,
            paramName: nameof(globalId),
            message: "Navigator globalId cannot be Guid.Empty.");

        _globalId = globalId ?? GenerateGUID();

        _lastPosition = _position = position;
        _rotation = rotation ?? FixedQuaternion.Identity;
        if (_rotation != FixedQuaternion.Identity)
            Forward = _rotation.Rotate(Vector3d.Forward);
        else
            Forward = Vector3d.Forward;
        _velocity = velocity ?? Vector3d.Zero;
        _navigationProfile = navigationProfile;

        _isSet = true;
    }

    private static void ValidateStartingRotation(FixedQuaternion? rotation) =>
        ChronicleGuard.ThrowIfArgument(rotation == FixedQuaternion.Zero, nameof(rotation),
            "A starting rotation must be nonzero. Use FixedQuaternion.Identity for an unchanged orientation.");

    /// <summary>
    /// Initializes the object by setting up its defaults, events, traversal state, and movement controller.
    /// </summary>
    public virtual void Initialize(TrekCondition condition)
    {
        TrailblazerWorldContext context = RequireContext();
        _motor?.Handler.RequireClosedTraversal();

        _frameCondition = condition.Clone();

        _steering = new NavSteering(context);
        _steering.BindPendingTransitionOwner(this);

        if (_motor == null)
            _motor = new NavMotor(context, _frameCondition, CreateLocomotionProfile()) { NavigatorOwned = true };
        else
        {
            // A pooled actor may retain its own modules across activations.
            _motor.Reinitialize(_frameCondition, CreateLocomotionProfile());
        }
        _motor.InitializeVelocity(Velocity);

        _turning = new NavTurning(context, Radius);

        CheckVoxelOccupancy(true);

        _isInitialized = true;
    }

    /// <summary>
    /// Creates the locomotion profile used when this object initializes its motor.
    /// </summary>
    /// <remarks>
    /// Override this to install a smaller or custom locomotion set per object type while preserving
    /// the default profile for callers that do not opt in.
    /// </remarks>
    protected virtual LocomotionProfile CreateLocomotionProfile()
    {
        return LocomotionProfile.CreateDefault();
    }

    /// <summary>
    /// Resets the state of the object to its initial configuration, clearing any active conditions, requests, and internal flags.
    /// </summary>
    /// <remarks>
    /// Call this method to reinitialize the object for reuse or to clear any ongoing operations.
    /// After calling this method, the object will be in the same state as after construction, and any previous state or
    /// intent will be lost.
    /// This method is intended to be overridden in derived classes to extend the reset behavior as needed.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Reset was requested during a traversal callback or notification or a removal callback registered the retiring identity again.</exception>
    public virtual void Reset()
    {
        if (_context != null && !_context.IsDisposed && _context.World.IsActive)
            RetireOccupantIdentity(_context.World);

        DiscardPreparedMotion();
        FaceMovement = true;
        _frameCondition.Reset();
        _motor?.CurrentState.Restore(_frameCondition, null);
        _frameRequest.Reset();
        _isGuided = false;
        _pendingTransition = null;
        _lastCommittedCell = null;
        _heightmapGrounding.Reset();
        _steering?.UnbindPendingTransitionOwner(this);
        _steering?.Reset();

        Occupancy = default;
        _isSet = false;
        _isInitialized = false;
        _context = null;
    }

    private void RetireOccupantIdentity(GridWorld world)
    {
        // Reset and changed-ID loads must reject reentry before dropping the first ticket.
        _motor?.RequireOutsideTraversalCallback();
        // GridForge deregisters a snapshot. A callback can register again, so
        // keep the old identity addressable rather than orphaning its tickets.
        GridOccupantManager.TryDeregister(world, this);
        using var remaining = GridOccupantManager.GetOccupiedIndices(world, this).GetEnumerator();
        ChronicleGuard.ThrowIfTrue(remaining.MoveNext(),
            message: "A callback registered the retiring Navigator again. Clear its registrations before retrying.");
    }

    private void DiscardPreparedMotion()
    {
        _motor?.DiscardTraversal();
        _positionDelta = Vector3d.Zero;
        _locomotionDisplacement = Vector3d.Zero;
        _rotationDelta = FixedQuaternion.Identity;
    }

    #endregion

    #region Host Bindings

    /// <summary>
    /// Prewarms the steering movement-group coordinator from this object's currently loaded state.
    /// </summary>
    /// <remarks>
    /// This is primarily useful after loading several grouped navigators through Chronicler. Call it once
    /// for each loaded object before the next simulation frame if you want movement-group formation state
    /// available immediately. If it is skipped, grouped steering will still rejoin lazily on the next update.
    /// </remarks>
    public virtual void PrewarmMovementGroup()
    {
        ChronicleGuard.ThrowIfTrue(
            !IsActive,
            message: "Navigator must be Setup and Initialized before prewarming movement groups.");

        Steering!.PrewarmMovementGroup(this);
    }

    #endregion

    #region Simulation Lifecycle

    /// <summary>
    /// Runs simulation logic for this object (input handling, steering, etc.).
    /// </summary>
    public virtual void Simulate()
    {
        ChronicleGuard.ThrowIfTrue(
            !IsActive,
            message: "Navigator must be Setup and Initialized before Simulate().");

        // A motor callback must not advance guidance or turning a second time during commit.
        ValidatePendingFrameMotion();

        Vector3d heading = Vector3d.Zero;
        if (IsGuided)
        {
            if (_pendingTransition is NavigationTransitionInstruction pending)
            {
                if (Steering!.PendingTransitionGuideStatus == NavigationGuideStatus.Stale)
                    Steering.StopMove();
                else
                    ApplyTransitionLocomotionHints(pending.LocomotionHints, pending: true);
            }
            else
            {
                heading = Steering!.GetHeading(this, out NavigationTransitionInstruction? transition);
                if (transition.HasValue)
                {
                    _pendingTransition = transition;
                    _acceptedTransitionLanding = false;
                    ApplyTransitionLocomotionHints(transition.Value.LocomotionHints, pending: true);
                    heading = Vector3d.Zero;
                }
            }
        }

        _frameRequest.SetTransientState(
             origin: Position,
             footPosition: FootPosition,
             rotation: Rotation,
             direction: IsGuided ? heading : null
        );

        MaskUnsupportedNavigationRequests();

        if (Motor!.TryTraversal(
                _frameRequest,
                IsGuided && !_pendingTransition.HasValue
                    ? Steering!.TransitionApproachTarget : null,
                out Vector3d locomotionDisplacement,
                out Vector3d platformDisplacement,
                out FixedQuaternion platformRotationDelta))
        {
            AddLocomotionDisplacement(locomotionDisplacement);
            AddPositionDelta(platformDisplacement);
            ApplyRotationDelta(platformRotationDelta);
        }

        RequestFrameTurn();

        Vector3d turnPosition = _position;
        Vector3d lastTurnPosition = _lastPosition;
        if (!UsesThreeDimensionalFacing())
            lastTurnPosition.Y = turnPosition.Y;
        if (Turning!.TrySimulateTurn(
                turnPosition,
                lastTurnPosition,
                Forward,
                _rotation,
                out FixedQuaternion appliedRotation))
            _rotation = appliedRotation;
    }

    /// <summary>
    /// Commits queued motion and finalizes controller and motor state for one authoritative fixed step.
    /// </summary>
    /// <remarks>
    /// Call once per fixed simulation frame after <see cref="Simulate"/>, not once per rendering frame.
    /// The queued locomotion and platform values are displacements with the timestep already applied.
    /// After traversal-state corrections, velocity and acceleration are derived from committed motion
    /// using the context's fixed timestep. This method does not resolve engine physics or semantic actions.
    /// If a voxel is full, the accepted pose and cell stand. The exited ticket is released
    /// and registration retries on the next commit, including at rest.
    /// Hosts resolving collisions can pass the accepted pose and external contribution to
    /// <see cref="CommitResolvedMotion"/> from their override.
    /// </remarks>
    public virtual void CommitFrameMotion() =>
        CommitResolvedMotion(_position + (_positionDelta + _locomotionDisplacement), _positionDelta);

    /// <summary>Commits an accepted world position and identifies how much travel came from outside the motor.</summary>
    /// <param name="acceptedPosition">Authoritative root position after host resolution.</param>
    /// <param name="acceptedExternalDisplacement">
    /// The accepted portion of platform carry and other host displacement. It contributes to world velocity
    /// but cannot establish that a jump succeeded.
    /// </param>
    /// <remarks>Call once in place of the base commit. A jump notification failure propagates after commitment.</remarks>
    protected void CommitResolvedMotion(Vector3d acceptedPosition, Vector3d acceptedExternalDisplacement)
    {
        ChronicleGuard.ThrowIfTrue(
            !IsActive,
            message: "Navigator must be Setup and Initialized before CommitFrameMotion().");

        ValidatePendingFrameMotion();

        FixedQuaternion rotation = GetPendingFrameRotation();

        _lastPosition = _position;
        _position = acceptedPosition;
        _rotation = rotation;
        _rotationDelta = FixedQuaternion.Identity;

        if (_rotation != FixedQuaternion.Identity)
            Forward = _rotation.Rotate(Vector3d.Forward);
        else
            Forward = Vector3d.Forward;

        CheckTrekCondition();

        Vector3d previousVelocity = _velocity;
        TrailblazerWorldContext context = RequireContext();
        Fixed64 invDelta = context.InvDeltaTime;
        _velocity = (Position - LastPosition) * invDelta;
        _speed = _velocity != Vector3d.Zero ? _velocity.Magnitude : Fixed64.Zero;
        _acceleration = (_velocity - previousVelocity) * invDelta;

        if (Steering!.ShouldMove && _acceleration != Vector3d.Zero)
            _stuckThresholdSpeed = (_acceleration / context.FrameRate).Magnitude;
        else
            _stuckThresholdSpeed = Fixed64.Zero;

        _positionDelta = Vector3d.Zero;
        _locomotionDisplacement = Vector3d.Zero;

        var motor = Motor!;
        var foot = FootPosition;
        motor.CommitTraversal(Position, LastPosition, Rotation, _frameCondition, newFootPosition: foot,
            acceptedExternalDisplacement: acceptedExternalDisplacement, out var notifications);
        try
        {
            FinishCommittedFrame(foot, _frameCondition.Medium);
        }
        finally
        {
            // A failed cell observer cannot strand the motor or suppress its committed transitions.
            motor.Dispatch(notifications);
        }
    }

    private void FinishCommittedFrame(in Vector3d foot, TraversalMedium medium)
    {
        // If the object is currently following a guided path,
        // reset only the transient request state to preserve path-following values.
        if (IsGuided)
            _frameRequest.ResetTransient();
        else
            _frameRequest.Reset();

        // Compare the exact foot since action points may be off-center or on a shared face.
        // A ladder hint can hold the grip until completion. The landing needs walkable
        // support even while the grip still prevents ordinary grounding.
        if (_pendingTransition is NavigationTransitionInstruction held)
            _acceptedTransitionLanding = foot == held.DestinationPosition
                && medium == held.DestinationMedium
                && (medium != TraversalMedium.Solid || Motor!.HasWalkableSupport);

        PublishCommittedCell(medium);
    }

    /// <summary>
    /// Rejects pending motor motion from another fixed frame or clock lifetime.
    /// Host adapters must call this before mutating accepted motion during commit.
    /// </summary>
    protected void ValidatePendingFrameMotion()
    {
        Motor!.RequireIdleEvents();
        if (Motor.TraversalInProgress)
            Motor.ValidatePendingTraversalFrame();
    }

    /// <summary>Computes the orientation that the pending frame would publish.</summary>
    /// <returns>The current orientation composed with the queued rotation delta.</returns>
    /// <exception cref="InvalidOperationException">The resulting quaternion is zero.</exception>
    protected FixedQuaternion GetPendingFrameRotation()
    {
        FixedQuaternion rotation = _rotationDelta == FixedQuaternion.Identity
            ? _rotation
            : _rotation * _rotationDelta;
        ChronicleGuard.ThrowIfTrue(rotation == FixedQuaternion.Zero,
            message: "The pending rotation cannot be represented as a nonzero quaternion.");
        return rotation;
    }

    /// <summary>
    /// Notifies the object that a collision occurred so collision-driven subsystem responses can run on the next simulation step.
    /// </summary>
    public virtual void NotifyCollision()
    {
        if (!IsActive) return;

        Turning!.NotifyCollision();
    }

    #endregion

    #region Motion - Position / Locomotion / Rotation

    /// <summary>
    /// Queues an additional world-space displacement for the next <see cref="CommitFrameMotion"/>.
    /// </summary>
    /// <remarks>
    /// The base commit includes this external displacement in velocity but excludes it when confirming a jump.
    /// The supplied value is already a displacement; no timestep or inverse-mass conversion is applied here.
    /// </remarks>
    /// <param name="delta">
    /// The vector representing the positional change to apply. If the vector is <see cref="Vector3d.Zero"/>, no change is made.
    /// </param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void AddPositionDelta(Vector3d delta)
    {
        if (delta == Vector3d.Zero) return;

        _positionDelta += delta;
        _lastPosition += delta;
    }

    /// <summary>
    /// Applies the specified rotation delta to the current rotation state.
    /// </summary>
    /// <param name="delta">
    /// The rotation delta to apply. <see cref="FixedQuaternion.Identity"/> has no effect.
    /// </param>
    /// <exception cref="ArgumentException">The delta or the accumulated delta is zero.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void ApplyRotationDelta(FixedQuaternion delta)
    {
        if (delta == FixedQuaternion.Identity) return;

        FixedQuaternion accumulated = _rotationDelta * delta;
        ChronicleGuard.ThrowIfArgument(accumulated == FixedQuaternion.Zero, nameof(delta),
            "The rotation delta must compose to a nonzero quaternion.");
        _rotationDelta = accumulated;
    }

    /// <summary>
    /// Queues a world-space locomotion displacement for the next <see cref="CommitFrameMotion"/>.
    /// </summary>
    /// <remarks>
    /// The supplied displacement is in world units, not a velocity change, force, or impulse.
    /// Motor traversal has already applied the fixed timestep; do not apply another timestep or inverse-mass conversion.
    /// </remarks>
    /// <param name="displacement">The locomotion displacement to add. Zero has no effect.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void AddLocomotionDisplacement(Vector3d displacement)
    {
        if (displacement == Vector3d.Zero) return;

        _locomotionDisplacement += displacement;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Generates a new globally unique identifier (GUID) for use in object identification or tracking.
    /// </summary>
    /// <remarks>Override this method to customize GUID generation logic if a different strategy is required by derived classes.</remarks>
    /// <returns>A new <see cref="Guid"/> value that is guaranteed to be unique across space and time.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected virtual Guid GenerateGUID()
    {
        TrailblazerWorldContext context = RequireContext();
        return context.Navigation.CreateNavigatorId();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TrailblazerWorldContext EnsureContextForSetup()
    {
        if (_context != null)
            return RequireContext();

        throw new InvalidOperationException(
            "Navigator requires a TrailblazerWorldContext before setup. Pass a context to the constructor, " +
            "call BindContext(context), or use Setup(context, ...).");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TrailblazerWorldContext RequireContext()
    {
        ChronicleGuard.ThrowIfTrue(
            _context == null,
            message: "Navigator requires a TrailblazerWorldContext before simulation.");

        TrailblazerWorldContext.ThrowIfUnusable(_context);
        return _context;
    }

    #endregion
}
