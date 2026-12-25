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
public abstract partial class Navigator : ISteer, ISteeringNeighbor, IRecordable
{
    #region Fields

    /// <inheritdoc cref="Position"/>
    protected Vector3d _position;

    /// <inheritdoc cref="LastPosition"/>
    protected Vector3d _lastPosition;

    /// <inheritdoc cref="Rotation"/>
    protected FixedQuaternion _rotation = FixedQuaternion.Identity;

    /// <inheritdoc cref="Velocity"/>
    private Vector3d _velocity;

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
    private Guid _globalId;

    private byte _occupantGroupId = 1;

    // Only the installation path can assign peers. Sharing a queue, lease or
    // motor across controllers would let either actor consume the other's frame.
    private protected NavSteering? _steering;
    private protected NavTurning? _turning;
    private protected NavMotor? _motor;

    private Fixed64 _stuckThresholdSpeed;

    private bool _isGuided;

    /// <summary>
    /// The change in position to apply during the current simulation frame.
    /// </summary>
    protected Vector3d _positionDelta;

    // Queued external travel already belongs to the next proposal after commit.
    private Vector3d _lastExternal;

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
    private bool _isSet;

    /// <summary>
    /// Indicates whether the Navigator has been initialized.
    /// </summary>
    private bool _isInitialized;

    /// <inheritdoc cref="TrekCondition"/>
    protected TrekCondition _frameCondition = new();

    /// <inheritdoc cref="TrekRequest"/>
    protected TrekRequest _frameRequest = new();

    private bool _acceptedTransitionLanding;

    private NavigationCommittedCellState? _lastCommittedCell;

    internal NavigatorOccupancyTracker Occupancy;

    private TrailblazerWorldContext? _context;

    private NavigatorHeightmapGroundingSettings _heightmapGrounding = new();

    #endregion

    #region State - Identity / Transform

    /// <summary>The accepted world-space root position.</summary>
    public Vector3d Position => _position;

    /// <summary>The root position before the latest committed step.</summary>
    public Vector3d LastPosition => _lastPosition;

    /// <summary>Gets the last committed root displacement outcome, including external travel.</summary>
    public NavigationStepOutcome LastStepOutcome { get; private set; }

    /// <summary>The accepted world-space rotation before presentation smoothing.</summary>
    public FixedQuaternion Rotation => _rotation;

    /// <summary>The facing direction of the accepted rotation.</summary>
    public Vector3d Forward { get; protected set; }

    /// <summary>The starting velocity, then the accepted root displacement per second.</summary>
    /// <remarks>Assigning accepted velocity also updates <see cref="Speed"/> for the next steering sample.</remarks>
    public Vector3d Velocity
    {
        get => _velocity;
        protected set
        {
            _velocity = value;
            Speed = value != Vector3d.Zero ? value.Magnitude : Fixed64.Zero;
        }
    }

    /// <summary>The magnitude of the accepted velocity in world units per second.</summary>
    public Fixed64 Speed { get; private set; }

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
    /// Reset hides the pooled motor until the next installation.
    /// Override <see cref="CreateLocomotionProfile"/> to select modules at initialization.</remarks>
    public NavMotor? Motor => Modules != default ? _motor : null;

    /// <summary>Gets the modules selected at initialization. Zero means no active installation.</summary>
    public NavigatorModules Modules { get; private set; }

    /// <summary>Whether a successful simulation still needs a commit or abort.</summary>
    public bool HasPreparedFrame { get; private set; }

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

    /// <summary>The body shape of the current navigation profile.</summary>
    public KinematicBodyShape BodyShape => NavigationProfile.Shape;

    /// <inheritdoc/>
    public Fixed64 Radius => BodyShape.Radius;

    /// <summary>
    /// Gets the derived world-space foot point used by navigation and locomotion.
    /// </summary>
    public Vector3d FootPosition => new(_position.X, _position.Y - BodyShape.RootToFootOffsetY, _position.Z);

    /// <summary>
    /// Gets the opt-in heightmap grounding settings owned by this navigator.
    /// </summary>
    public NavigatorHeightmapGroundingSettings HeightmapGrounding => _heightmapGrounding;

    /// <summary>Allow movement and guidance to suggest a turn when idle. Explicit facing remains available.</summary>
    /// <remarks>While active without turning this reads false and cannot be enabled or changed.</remarks>
    public bool FaceMovement
    {
        get => _faceMovement && (!IsActive || Turning != null);
        set
        {
            ChronicleGuard.ThrowIfTrue(IsActive && Turning == null, message: "Automatic facing requires turning.");
            _faceMovement = value;
        }
    }

    private bool _faceMovement = true;

    /// <summary>Gets the exact transition action currently awaiting host completion.</summary>
    public NavigationTransitionInstruction? PendingTransition => _steering?.PendingTransition;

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
        _motor?.BindMotorContext(context);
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
    /// <param name="modules">Modules to install. Select at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="rotation"/> is zero.</exception>
    public virtual void Activate(
        TrailblazerWorldContext context,
        TrekCondition condition,
        Vector3d position,
        NavigationAgentProfile navigationProfile,
        FixedQuaternion? rotation = null,
        Vector3d? velocity = null,
        Guid? globalId = null,
        NavigatorModules modules = NavigatorModules.All)
    {
        modules.Validate();
        ValidateStartingRotation(rotation);
        BindContext(context);
        Activate(condition, position, navigationProfile, rotation, velocity, globalId, modules);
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
    /// <param name="modules">Modules to install. Select at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="rotation"/> is zero.</exception>
    public virtual void Activate(
        TrekCondition condition,
        Vector3d position,
        NavigationAgentProfile navigationProfile,
        FixedQuaternion? rotation = null,
        Vector3d? velocity = null,
        Guid? globalId = null,
        NavigatorModules modules = NavigatorModules.All)
    {
        modules.Validate();
        Setup(position, navigationProfile, rotation, velocity, globalId);
        try
        {
            Initialize(condition, modules);
        }
        catch
        {
            Reset();
            throw;
        }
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

        var id = globalId ?? GenerateGUID();
        _context!.Navigation.NavigatorIds.Reserve(id);
        _globalId = id;

        LastStepOutcome = default;
        _lastExternal = default;
        _lastPosition = _position = position;
        _rotation = rotation ?? FixedQuaternion.Identity;
        if (_rotation != FixedQuaternion.Identity)
            Forward = _rotation.Rotate(Vector3d.Forward);
        else
            Forward = Vector3d.Forward;
        Velocity = velocity ?? Vector3d.Zero;
        _acceleration = Vector3d.Zero;
        _stuckThresholdSpeed = Fixed64.Zero;
        _navigationProfile = navigationProfile;

        _isSet = true;
    }

    private static void ValidateStartingRotation(FixedQuaternion? rotation) =>
        ChronicleGuard.ThrowIfArgument(rotation == FixedQuaternion.Zero, nameof(rotation),
            "A starting rotation must be nonzero. Use FixedQuaternion.Identity for an unchanged orientation.");

    /// <summary>
    /// Initializes the object by setting up its defaults, events, traversal state, and movement controller.
    /// </summary>
    /// <remarks>Reinitialization retires any previous steering session, including its live guide and group.</remarks>
    public virtual void Initialize(TrekCondition condition, NavigatorModules modules = NavigatorModules.All)
    {
        RequireOutsideFrame();
        TrailblazerWorldContext context = RequireContext();
        RequireSetup();
        modules.Validate();
        ChronicleGuard.ThrowIfTrue(HasPreparedFrame, message: "Finish the prepared frame before replacing modules.");
        _motor?.Handler.RequireClosedTraversal();
        _steering?.RequireIdleSession();

        var nextCondition = condition.Clone();

        // Validate the factory and ownership of every incoming slot before
        // retiring a live guide or publishing another module selection.
        var nextMotor = PrepareMotorInstallation(context, nextCondition, modules);
        if (_isInitialized)
        {
            RetireSteering();
            DiscardPreparedMotion();
            _faceMovement = true;
            _motionConsumed = false;
        }
        _frameCondition = nextCondition;
        LastStepOutcome = default;
        Modules = modules;
        _motor = nextMotor;
        _host = nextMotor == null ? new HostMotion() : null;
        InstallGuidanceAndTurning(context, modules);

        CheckVoxelOccupancy(true);
        _isInitialized = true;
    }

    private void InstallGuidanceAndTurning(TrailblazerWorldContext context, NavigatorModules modules)
    {
        _steering = (modules & NavigatorModules.Steering) != 0 ? new NavSteering(context) : null;
        _steering?.BindNavigator(this);
        _turning = (modules & NavigatorModules.Turning) != 0 ? new NavTurning(context, Radius) { NavigatorOwned = true } : null;
    }

    private NavMotor? PrepareMotorInstallation(TrailblazerWorldContext context, TrekCondition condition, NavigatorModules modules)
    {
        var motor = _motor;
        if ((modules & NavigatorModules.Motor) == 0)
        {
            // Release the host's live profile slots and subscriptions. A pooled
            // actor may reinstall those exact instances after a motorless run.
            motor?.Reinitialize(condition, LocomotionProfile.CreateCoreOnly());
            return null;
        }
        if (motor == null)
            motor = new NavMotor(context, condition, CreateLocomotionProfile()) { NavigatorOwned = true };
        else
            motor.Reinitialize(condition, CreateLocomotionProfile());
        motor.InitializeVelocity(Velocity);
        return motor;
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
        // A direct occupancy retry has no pending motor or turn. GridForge's
        // registration diagnostic can still retire that actor synchronously.
        if (_motionPhase != MotionPhase.DirectOccupancy)
            RequireOutsideFrame();
        if (_context != null && !_context.IsDisposed && _context.World.IsActive)
            RetireOccupantIdentity(_context.World);

        DiscardPreparedMotion();
        _motionConsumed = false;
        LastStepOutcome = default;
        _faceMovement = true;
        _frameCondition.Reset();
        _motor?.CurrentState.Restore(_frameCondition, null);
        _lastCommittedCell = null;
        _heightmapGrounding.Reset();
        RetireSteering();
        _turning = null;

        Occupancy = default;
        if (_isSet)
            _context!.Navigation.NavigatorIds.Release(_globalId);
        _isSet = false;
        Modules = default;
        _host = null;
        _isInitialized = false;
        _context = null;
    }

    private void RetireSteering()
    {
        _selectGuidedSpeed = null;
        // End ownership without firing stop callbacks into a half-initialized actor.
        _frameRequest.Reset();
        _isGuided = false;
        _acceptedTransitionLanding = _actionStarted = false;
        _steering?.UnbindNavigator(this);
        _steering?.Reset();
        _steering = null;
    }

    private void RequireSetup() =>
        ChronicleGuard.ThrowIfTrue(!_isSet, message: "Call Setup to reserve this actor's identity first.");

    private void RetireOccupantIdentity(GridWorld world)
    {
        // Reset and changed-ID loads must reject reentry before dropping the first ticket.
        _motor?.RequireOutsideTraversalCallback();
        // GridForge deregisters a snapshot. A callback can register again, so
        // keep the old identity addressable rather than orphaning its tickets.
        var previous = _motionPhase;
        SetMotionPhase(MotionPhase.Retiring);
        try
        {
            GridOccupantManager.TryDeregister(world, this);
        }
        finally
        {
            SetMotionPhase(previous);
        }
        using var remaining = GridOccupantManager.GetOccupiedIndices(world, this).GetEnumerator();
        ChronicleGuard.ThrowIfTrue(remaining.MoveNext(),
            message: "A callback registered the retiring Navigator again. Clear its registrations before retrying.");
    }

    private enum MotionPhase : byte { Idle, Sampling, Preparing, Committing, Retiring, DirectOccupancy }

    private MotionPhase _motionPhase;
    private bool _motionConsumed;

    private void SetMotionPhase(MotionPhase phase)
    {
        _motionPhase = phase;
        // Host callbacks can run before the motor opens its own traversal.
        if (_motor != null)
            _motor.NavigatorBusy = phase != MotionPhase.Idle;
    }

    private void RequireOutsideFrame() =>
        ChronicleGuard.ThrowIfTrue(_motionPhase != MotionPhase.Idle, message: "Cannot reenter a Navigator frame callback.");

    /// <summary>Discards queued motion and the turn proposal. Hosts own rollback of external physics.</summary>
    public virtual void AbortFrameMotion()
    {
        RequireOutsideFrame();
        DiscardPreparedMotion();
    }

    /// <summary>Releases the prepared frame if an adapter cannot submit its requested pose.</summary>
    protected void DiscardPreparedMotion()
    {
        _actionPrepared = false;
        _motor?.DiscardTraversal();
        _motionConsumed |= HasPreparedFrame;
        HasPreparedFrame = false;
        _turning?.Discard();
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

        RequireSteering().PrewarmMovementGroup(this);
    }

    #endregion

    #region Simulation Lifecycle

    /// <summary>
    /// Prepares guidance, motor displacement and a turn without publishing the proposed pose.
    /// </summary>
    public virtual void Simulate()
    {
        RequireReadyForMotion();
        PrepareFrame(null);
    }

    private void RequireReadyForMotion()
    {
        ChronicleGuard.ThrowIfTrue(
            !IsActive,
            message: "Navigator must be Setup and Initialized before Simulate().");

        RequireOutsideFrame();
        Motor?.RequireIdleEvents();
        ChronicleGuard.ThrowIfTrue(HasPreparedFrame,
            message: "Commit or abort the prepared Navigator frame before preparing another.");
    }

    private void PrepareFrame(Vector3d? actionTarget, Fixed64 maxDistance = default)
    {
        SetMotionPhase(MotionPhase.Preparing);
        try
        {
            var frame = NavigatorFrame.Capture(_context!);
            if (actionTarget is Vector3d target)
                PrepareActionMotion(frame, target);
            else
                PrepareMotion(frame, maxDistance);
            frame.Validate(_context!);
            HasPreparedFrame = true;
            _motionConsumed = false;
        }
        catch
        {
            DiscardPreparedMotion();
            _motionConsumed = true;
            throw;
        }
        finally
        {
            SetMotionPhase(MotionPhase.Idle);
        }
    }

    private void PrepareMotion(in NavigatorFrame frame, Fixed64 maxDistance)
    {
        Vector3d heading = IsGuided ? PrepareGuidance(frame) : Vector3d.Zero;
        _frameRequest.SetTransientState(
             origin: Position,
             footPosition: FootPosition,
             rotation: Rotation,
             direction: IsGuided ? heading : null
        );

        if (_motor != null)
            PrepareMotor(frame);
        else
            PrepareHostMotion(frame, maxDistance);

        if (IsGuided && Steering!.LastMovementStatus.HasValue)
            _frameRequest.Direction = Steering.TargetDirection;
        if (_turning != null)
            PrepareFrameTurn();
    }

    private void PrepareMotor(in NavigatorFrame frame)
    {
        MaskUnsupportedNavigationRequests();
        // A hold belongs to this traversal only. Keep the trek's speed for the next step and for saves.
        var request = _frameRequest;
        if (_selectGuidedSpeed != null && IsGuided)
        {
            request.Speed = GuidedSpeed.Select(_selectGuidedSpeed, request.Direction, request.Speed, frame, _context!);
            // StopMove can still retire the leg from inside host code.
            ChronicleGuard.ThrowIfTrue(!IsGuided, message: "The trek ended during speed selection.");
        }

        // The initialized, idle motor belongs to this Navigator. Duplicate
        // preparation was rejected before guidance could advance.
        Motor!.Simulate(
            request,
            IsGuided && !Steering!.PendingTransition.HasValue
                ? Steering!.ApproachTarget : null,
            out Vector3d locomotionDisplacement,
            out Vector3d platformDisplacement,
            out FixedQuaternion platformRotationDelta,
            IsGuided ? Steering!.Travel : default);
        AddLocomotionDisplacement(locomotionDisplacement);
        AddPositionDelta(platformDisplacement);
        ApplyRotationDelta(platformRotationDelta);
    }

    /// <summary>
    /// Commits queued motion and finalizes controller and motor state for one authoritative fixed step.
    /// </summary>
    /// <remarks>
    /// Call once per fixed simulation frame after <see cref="Simulate()"/>, not once per rendering frame.
    /// The queued locomotion and platform values are displacements with the timestep already applied.
    /// After traversal-state corrections, velocity and acceleration are derived from committed motion
    /// using the context's fixed timestep. This method does not resolve engine physics or semantic actions.
    /// If a voxel is full, the accepted pose and cell stand. The exited ticket is released
    /// and registration retries on the next commit, including at rest.
    /// Hosts resolving collisions can pass the accepted pose and external contribution to
    /// <see cref="CommitResolvedMotion(Vector3d, Vector3d, FixedQuaternion, bool, bool)"/> from their override.
    /// </remarks>
    public virtual void LateSimulate() =>
        CommitResolvedMotion(_position + (_positionDelta + _locomotionDisplacement), _positionDelta);

    /// <summary>Commits an accepted world position and identifies how much travel came from outside the motor.</summary>
    /// <param name="acceptedPosition">Authoritative root position after host resolution.</param>
    /// <param name="acceptedExternalDisplacement">
    /// The accepted portion of platform carry and other host displacement. It contributes to world velocity
    /// but cannot establish that a jump succeeded.
    /// </param>
    /// <remarks>Call once in place of the base commit. A jump notification failure propagates after commitment.</remarks>
    protected void CommitResolvedMotion(Vector3d acceptedPosition, Vector3d acceptedExternalDisplacement)
        => CommitResolvedMotion(acceptedPosition, acceptedExternalDisplacement, GetPendingFrameRotation());

    /// <summary>
    /// Publishes the accepted position and rotation together. Supply accepted external travel separately
    /// from motor travel. A collision signal applies to the next step. Observer failures do not undo acceptance.
    /// </summary>
    /// <remarks>For a lossy transform, set <paramref name="acceptedTurnProposal"/> only when the
    /// voluntary turn was submitted without additional rotation and the resolver accepted its exact
    /// encoded orientation. The body pose always comes from <paramref name="acceptedRotation"/>.</remarks>
    protected void CommitResolvedMotion(Vector3d acceptedPosition, Vector3d acceptedExternalDisplacement,
        FixedQuaternion acceptedRotation, bool notifyCollision = false, bool acceptedTurnProposal = false)
    {
        RequireOutsideFrame();
        ChronicleGuard.ThrowIfTrue(!IsActive,
            message: "Navigator must be Setup and Initialized before LateSimulate().");
        ChronicleGuard.ThrowIfTrue(_motionConsumed,
            message: "This prepared frame was already committed or aborted.");
        ValidatePendingFrameMotion();
        TrailblazerWorldContext context = RequireContext();
        ChronicleGuard.ThrowIfArgument(acceptedRotation == FixedQuaternion.Zero, nameof(acceptedRotation),
            "The accepted rotation must be nonzero.");

        SetMotionPhase(MotionPhase.Committing);
        try
        {
            PublishAcceptedPose(acceptedPosition, acceptedRotation, acceptedTurnProposal);
            _lastExternal = acceptedExternalDisplacement;
            if (notifyCollision)
                NotifyCollision();

            CheckTrekCondition();
            CompleteMotion(context, acceptedExternalDisplacement);
        }
        finally
        {
            SetMotionPhase(MotionPhase.Idle);
            // A throwing host condition can leave the motor open after the pose was published.
            if (Motor?.TraversalInProgress == true)
                DiscardPreparedMotion();
            _locomotionDisplacement = _positionDelta = default;
        }
    }

    private void PublishAcceptedPose(in Vector3d acceptedPosition, in FixedQuaternion acceptedRotation, bool acceptedTurnProposal)
    {
        // Host-only commits do not consume a simulated step. Prepared frames
        // retire before callbacks, even when neither motor nor turn is installed.
        // A blocked departure still needs the source permission on its next attempt.
        _actionStarted |= _actionPrepared && acceptedPosition != _position;
        _actionPrepared = false;
        _motionConsumed = HasPreparedFrame;
        HasPreparedFrame = false;
        if (_motionConsumed)
            Turning?.Accept(acceptedRotation, acceptedTurnProposal);
        LastStepOutcome = MotionAcceptance.Classify(_position,
            _position + (_positionDelta + _locomotionDisplacement), acceptedPosition);
        _lastPosition = _position;
        _position = acceptedPosition;
        _rotation = acceptedRotation;
        _rotationDelta = FixedQuaternion.Identity;
        Forward = _rotation == FixedQuaternion.Identity ? Vector3d.Forward : _rotation.Rotate(Vector3d.Forward);
    }

    private void CompleteMotion(TrailblazerWorldContext context, Vector3d acceptedExternalDisplacement)
    {
        Vector3d previousVelocity = Velocity;
        Fixed64 invDelta = context.InvDeltaTime;
        Velocity = (Position - LastPosition) * invDelta;
        _acceleration = (Velocity - previousVelocity) * invDelta;
        _stuckThresholdSpeed = Steering?.GetStuckThresholdSpeed(_acceleration) ?? Fixed64.Zero;

        _positionDelta = Vector3d.Zero;
        _locomotionDisplacement = Vector3d.Zero;

        var motor = Motor;
        var foot = FootPosition;
        if (motor == null)
        {
            FinishCommittedFrame(foot, _frameCondition.Medium);
            return;
        }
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
        if (PendingTransition is NavigationTransitionInstruction held)
            _acceptedTransitionLanding = foot == held.DestinationPosition
                && medium == held.DestinationMedium
                && (medium != TraversalMedium.Solid || HasLandingSupport);

        if (!_motionConsumed)
            SetMotionPhase(MotionPhase.DirectOccupancy);
        PublishCommittedCell(medium);
    }

    /// <summary>
    /// Rejects pending motion from another fixed frame or clock lifetime.
    /// Host adapters must call this before mutating accepted motion during commit.
    /// </summary>
    protected void ValidatePendingFrameMotion()
    {
        Motor?.RequireIdleEvents();
        if (!HasPreparedFrame)
            return;
        if (_host != null)
            _host.Frame.Validate(_context!);
        else
            Motor!.ValidatePendingTraversalFrame();
    }

    /// <summary>Computes the orientation that the pending frame would publish.</summary>
    /// <returns>The proposed voluntary orientation multiplied by the queued rotation delta.</returns>
    /// <exception cref="InvalidOperationException">The resulting quaternion is zero.</exception>
    protected FixedQuaternion GetPendingFrameRotation()
    {
        var voluntary = _turning?.IsTurnPrepared == true ? _turning.Proposal : _rotation;
        FixedQuaternion rotation = _rotationDelta == FixedQuaternion.Identity
            ? voluntary
            : voluntary * _rotationDelta;
        ChronicleGuard.ThrowIfTrue(rotation == FixedQuaternion.Zero,
            message: "The pending rotation cannot be represented as a nonzero quaternion.");
        return rotation;
    }

    /// <summary>
    /// Reports the last accepted motion excluding the external contribution supplied at commitment.
    /// </summary>
    public virtual void NotifyCollision()
    {
        NotifyCollision(_position - _lastPosition - _lastExternal);
    }

    /// <summary>Reports the accepted displacement that should influence facing, such as a push excluding platform carry.</summary>
    public void NotifyCollision(Vector3d acceptedDisplacement)
    {
        if (IsActive)
            Turning?.NotifyCollision(acceptedDisplacement);
    }

    #endregion

    #region Motion - Position / Locomotion / Rotation

    /// <summary>
    /// Queues an additional world-space displacement for the next <see cref="LateSimulate"/>.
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

        BeginQueuedMotion();
        _positionDelta += delta;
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
        BeginQueuedMotion();
        _rotationDelta = accumulated;
    }

    /// <summary>
    /// Queues a world-space locomotion displacement for the next <see cref="LateSimulate"/>.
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

        BeginQueuedMotion();
        _locomotionDisplacement += displacement;
    }

    private void BeginQueuedMotion()
    {
        ChronicleGuard.ThrowIfTrue(_motionPhase >= MotionPhase.Committing,
            message: "Queue motion outside a commit callback.");
        _motionConsumed = false;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Proposes a deterministic ID in this context. Setup reserves it for this actor.
    /// </summary>
    /// <remarks>A context reset restarts generation and skips IDs still reserved.
    /// Overrides must return a nonempty ID that is free in this context.</remarks>
    /// <exception cref="OverflowException">The context has exhausted its ID sequence.</exception>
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
