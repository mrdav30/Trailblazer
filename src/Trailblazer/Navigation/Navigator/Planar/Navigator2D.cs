//=======================================================================
// Navigator2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>Coordinates native planar motion through a host-owned motion resolver.</summary>
/// <remarks>
/// Advance the context, prepare all controllers, resolve host motion, commit all controllers, then run the late step.
/// Queue writes from motion and occupancy notifications for the next ordered host command boundary.
/// </remarks>
public abstract partial class Navigator2D : IDisposable, ISteeringNeighbor2D
{
    private readonly PlanarActorBinding _actor;
    private readonly IDisposable _resetHook;
    private NavigatorOccupancyTracker _occupancy;
    private readonly NavMotor2D? _motor;
    private readonly NavSteering2D? _steering;
    private readonly NavTurning2D? _turning;
    private Vector2d _lastTurnTravel;
    private readonly HostMotion? _host;
    private bool _disposed;
    private bool _busy;

    // The controller owns the only submission slot. Store it inline with
    // the selected propulsion so the installed motor observes the same slot.
    private ref PlanarMotionFrame MotionFrame =>
        ref (_motor != null ? ref _motor.MotionFrame : ref _host!.MotionFrame);

    private TrailblazerWorldContext _context => _actor.Context;
    private string _mapId => _actor.MapId;
    private NavigationPlanarBinding _binding => _actor.Layer;
    private string CurrentMapId => _actor.CurrentMapId;

    // A motor callback can run outside a controller frame during a profile edit.
    private bool Busy
    {
        get => _busy || _motor?.NavigatorBusy == true;
        set
        {
            _busy = value;
            if (_motor != null)
                _motor.NavigatorBusy = value;
        }
    }

    /// <summary>Gets the fixed installation. Check this before accessing an optional module.</summary>
    public NavigatorModules Modules { get; }

    /// <summary>Whether a successfully submitted frame still needs a commit or abort.</summary>
    public bool HasPreparedFrame => MotionFrame.Pending.HasValue;

    /// <summary>Gets the installed guidance session. Null if steering was omitted.</summary>
    public NavSteering2D? Steering => _steering;

    private NavSteering2D RequireSteering() => _steering ?? throw new InvalidOperationException("Steering is not installed.");

    /// <summary>Gets the last committed center displacement outcome, including external travel.</summary>
    public NavigationStepOutcome LastStepOutcome { get; private set; }

    /// <summary>Gets the current route medium, changed only by a completed transition during a trek.</summary>
    public TraversalMedium CurrentMedium => _actor.Medium;

    /// <summary>Binds a native circle and its host-accepted pose to a published top-down layer.</summary>
    protected Navigator2D(TrailblazerWorldContext context, string initialMapId, Guid? globalId,
        NavigationPose2D initialPose, Fixed64 radius, Fixed64 moveSpeed, TraversalMedium medium,
        TraversalCapability capabilities = TraversalCapability.None, NavigatorModules modules = NavigatorModules.All)
        : this(context, initialMapId, globalId, initialPose,
            new NavigationAgentProfile2D(NavigationMode2D.TopDown, radius, Fixed64.Zero, Fixed64.Zero,
                Fixed64.Zero, Fixed64.Zero, NavigationCell.ToMedia(medium), capabilities),
            (modules & NavigatorModules.Motor) != 0 ? NavigationMotorSettings2D.TopDown(moveSpeed) : default, medium, modules)
    { }

    /// <summary>Binds native body geometry and motor tuning to a published layer of the same mode.</summary>
    /// <remarks>The explicit medium identifies navigation intent independently of physical grounding.</remarks>
    protected Navigator2D(TrailblazerWorldContext context, string initialMapId, Guid? globalId,
        NavigationPose2D initialPose, NavigationAgentProfile2D profile, NavigationMotorSettings2D settings,
        TraversalMedium medium = TraversalMedium.Solid, NavigatorModules modules = NavigatorModules.All)
        : this((modules & NavigatorModules.Motor) != 0 ? new LocomotionProfile2D(settings) : default,
            context, initialMapId, globalId, initialPose, profile, medium, modules)
    { }

    /// <summary>Binds a setup-time locomotion profile and body geometry to a published planar layer.</summary>
    protected Navigator2D(LocomotionProfile2D locomotionProfile, TrailblazerWorldContext context, string initialMapId,
        Guid? globalId, NavigationPose2D initialPose, NavigationAgentProfile2D profile,
        TraversalMedium medium = TraversalMedium.Solid, NavigatorModules modules = NavigatorModules.All)
    {
        modules.Validate();
        Modules = modules;
        _actor = new PlanarActorBinding(context, initialMapId, globalId, initialPose, profile, medium);
        if ((modules & NavigatorModules.Steering) != 0)
            _steering = new NavSteering2D(_actor, initialPose);
        if ((modules & NavigatorModules.Turning) != 0)
            _turning = new NavTurning2D(context, profile.Mode, profile.Radius) { NavigatorOwned = true };

        var initial = new NavigationMotionResult2D(initialPose, InitialSupport);
        if ((modules & NavigatorModules.Motor) != 0)
        {
            locomotionProfile.Validate(profile.Mode);
            _motor = new NavMotor2D(context, profile.Mode, initial, locomotionProfile, profile.Capabilities,
                profile.MinimumSupportNormalDot)
            { NavigatorOwned = true };
        }
        else
            _host = new HostMotion { Pose = initialPose, Condition = initial.Condition };
        Action reset = ResetNavigation;
        try
        {
            _resetHook = _actor.Register(reset);
        }
        catch
        {
            _motor?.Handler.Detach();
            throw;
        }
        context.World.OnReset += reset;
    }

    /// <inheritdoc/>
    public Guid GlobalId => _actor.GlobalId;

    /// <inheritdoc/>
    public byte OccupantGroupId { get; set; }

    Fixed64 ISteeringNeighbor2D.Radius => NavigationProfile.Radius;

    NavigationCellAddress? ISteeringNeighbor2D.TopDownCell =>
        _binding.Mode == NavigationMode2D.TopDown && _occupancy.Index is WorldVoxelIndex index
            ? new NavigationCellAddress(CurrentMapId, index.VoxelIndex) : null;

    internal bool OwnsRegistration(GridWorld world, WorldVoxelIndex index, in OccupantHit<ISteeringNeighbor2D> hit) =>
        // TopDownCell already established a registration. Check its grid lifetime
        // against the published map before accepting even an exact ticket match.
        _occupancy.Index.GetValueOrDefault() == index && _occupancy.OwnsRegistration(world, hit);

    Vector3d IVoxelOccupant.Position => new(Pose.Center.X, _binding.EmbeddingY, Pose.Center.Y);

    /// <summary>Gets the most recently accepted pose.</summary>
    public NavigationPose2D Pose => _motor?.Pose ?? _host!.Pose;

    /// <summary>Gets velocity derived from accepted displacement and the prepared timestep.</summary>
    public Vector2d Velocity => _motor?.Velocity ?? _host!.Velocity;

    /// <summary>Gets the installed motor or null. Use the Navigator for frame operations and profile replacement.</summary>
    public NavMotor2D? Motor => _motor;

    private NavMotor2D RequireMotor() => _motor ?? throw new InvalidOperationException("The motor is not installed.");

    /// <summary>Gets the installed turn or null. Issue requests here and step it through the controller.</summary>
    public NavTurning2D? Turning => _turning;

    private NavTurning2D RequireTurning() => _turning ?? throw new InvalidOperationException("Turning is not installed.");

    /// <summary>Allow voluntary movement to start an idle turn. Explicit facing still takes priority.</summary>
    public bool FaceMovement
    {
        get => _turning != null && _faceMovement;
        set
        {
            _ = RequireTurning();
            _faceMovement = value;
        }
    }
    private bool _faceMovement = true;

    /// <summary>Gets accepted top-down rotation or the committed logical side-view facing.</summary>
    public Vector2d Facing => _motor?.Facing ?? (_binding.Mode == NavigationMode2D.TopDown
        ? Vector2d.Rotate(Vector2d.Right, Pose.RotationRadians) : _host!.Facing);

    /// <summary>Gets whether accepted motion reached the final center of the current trek.</summary>
    public bool HasArrived => _steering?.HasArrived == true;

    /// <summary>Gets the exact selected route cost, excluding the initial approach to its first center.</summary>
    public Fixed64 GuideCost => _steering?.GuideCost ?? default;

    /// <summary>Gets the latest acquisition or movement proof status.</summary>
    public NavigationGuideStatus? GuidanceStatus => _steering?.GuidanceStatus;

    /// <summary>Gets the latest cell resolved from an accepted pose.</summary>
    public NavigationCommittedCellState? LastCommittedCell { get; private set; }

    /// <summary>Reports entry into a different committed cell, area, or medium.</summary>
    public event Action<NavigationCommittedCellState?>? CommittedCellChanged;

    /// <summary>Refreshes the installed steering session's group slot before the next batch of local samples.</summary>
    public void PrewarmMovementGroup()
    {
        EnsureIdle();
        RequireSteering().RefreshMembership();
    }

    /// <summary>Releases the current route and clears arrival and guidance status.</summary>
    public void CancelGuidance()
    {
        EnsureIdle();
        RequireSteering().ResetGuidance();
        _guidedSpeed = default;
    }

    /// <summary>Prepares a guided or idle step using the installed modules.</summary>
    /// <remarks>Without a motor, pass a travel budget to receive a nonzero guided suggestion.</remarks>
    public void Simulate() => Simulate(new TrekRequest2D(null, false));

    /// <summary>A manual direction of magnitude at most one replaces guidance. Null continues the current route.</summary>
    public void Simulate(Vector2d? move)
        => Simulate(new TrekRequest2D(move, false));

    /// <summary>Stages native movement, facing, jump, flight, climbing or swimming without publishing accepted state.</summary>
    /// <remarks>Manual water, climb and flight commands take priority in that order. Use WithFlightPermission for a guided Gas leg.
    /// WithSpeed overrides the trek speed for this frame only, before any guided selector runs.</remarks>
    public void Simulate(in TrekRequest2D input)
    {
        EnsureIdle();
        if (_motor == null)
        {
            ChronicleGuard.ThrowIfTrue(input.RequiresMotor, message: "Locomotion input requires an installed motor.");
            Simulate(Fixed64.Zero, input.Facing, input.FlightGranted == true);
            return;
        }
        RequireTurningFor(input.Facing);
        _motor.ValidateInput(input);
        BeginPrepareFrame();
        try
        {
            // Defer passive water until we know whether the guide supplies a swim command.
            bool manualMove = input.Move.HasValue && _motor.Handler.Move.IsEnabled;
            bool volume = !manualMove && _steering?.HasVolumeIntent == true;
            if (_motor.TryPrepareManualMotion(input, out var manual, deferPassiveWater: volume))
            {
                // A wet actor cannot adopt a grounded start. Release any queued work
                // while suspended, retaining the intent and any already adopted guide.
                if (!manualMove && _motor.PreparedPassiveWater)
                    _steering?.ReleaseRequest();
                else
                    _steering?.ResetGuidance();
                SubmitMotion(manual, input.Facing);
                return;
            }

            Vector2d center = Pose.Center;
            bool carrierSampled = false;
            if (!manualMove && _steering != null)
            {
                if (_binding.Mode == NavigationMode2D.SideView && _motor.CanStartJump(input))
                    _steering.ResetGuidance();
                else if (volume)
                {
                    SubmitMotion(PrepareVolumeFrame(input), input.Facing);
                    return;
                }
                else
                {
                    _steering.AdvanceAcquisition();
                    if (_steering.HasSolidLeg)
                    {
                        carrierSampled = _binding.Mode == NavigationMode2D.SideView;
                        if (carrierSampled)
                            _motor.PreparedCarry = ReadCarrierDisplacement();
                        center = PlanarMovement.PrepareLeg(_motor, _steering, RequestedSpeed(input), _selectGuidedSpeed);
                    }
                }
            }

            Vector2d target = PrepareMotorTarget(center, input, carrierSampled);
            SubmitMotion(target, input.Facing);
        }
        finally
        {
            if (!HasPreparedFrame)
                _steering?.ClearStep();
            Busy = false;
        }
    }

    /// <summary>Publishes host-accepted pose, velocity, guidance progress, and occupancy once for the prepared frame.</summary>
    /// <remarks>A full voxel does not veto an accepted pose or cell. The exited ticket is released
    /// and registration retries on the next commit, including at rest.</remarks>
    public void LateSimulate() => CommitPrepared(default);

    /// <summary>Commits the host's horizontal facing on a side-view actor without turning.</summary>
    /// <remarks>Omit facing to keep the previous sign. A prepared grip supplies its own sign.</remarks>
    public void LateSimulate(Vector2d acceptedFacing)
    {
        ChronicleGuard.ThrowIfTrue(_turning != null || _binding.Mode != NavigationMode2D.SideView,
            message: "External facing requires a side-view actor without turning.");
        CommitPrepared(NavigationPose2D.HorizontalSign(acceptedFacing));
    }

    /// <summary>Reports a collision after commitment using the last accepted movement, excluding carrier travel.</summary>
    /// <remarks>Does nothing without turning. A paused turn keeps the report until it can evaluate it.</remarks>
    public void NotifyCollision()
    {
        EnsureIdle();
        _turning?.NotifyCollision(_lastTurnTravel);
    }

    /// <summary>Reports the accepted displacement that should influence facing, such as a push excluding platform carry.</summary>
    public void NotifyCollision(Vector2d acceptedDisplacement)
    {
        EnsureIdle();
        _turning?.NotifyCollision(acceptedDisplacement);
    }

    /// <summary>Enable automatic collision reports for physical clipping of submitted positions or angles.</summary>
    /// <remarks>Leave false when the host can change a target for reasons other than collision.</remarks>
    protected virtual bool DetectMotionClipping => false;

    private void CommitPrepared(Fixed64 facingSign)
    {
        EnsureAvailable();
        var request = MotionFrame.Consume();
        Busy = true;
        try
        {
            MotionFrame.Epoch.Validate(_context);
            var result = ReadAcceptedMotion(request);
            var rotation = result.Accepted.RotationRadians;
            bool collision = _turning != null && CheckClipping(request.Target, result.Accepted.Center, ref rotation);
            MotionFrame.Epoch.Validate(_context);
            if (facingSign != Fixed64.Zero && _motor?.GripPrepared != true)
            {
                var facing = new Vector2d(facingSign, default);
                if (_motor != null)
                    _motor.PreparedFacing = facing;
                else
                    _host!.PreparedFacing = facing;
            }
            CommitAccepted(request, result, rotation, collision);
        }
        finally
        {
            _turning?.DiscardStep();
            _steering?.ClearStep();
            Busy = false;
        }
    }

    private bool CheckClipping(in NavigationPose2D target, Vector2d center, ref Fixed64 rotation)
    {
        bool detect = DetectMotionClipping;
        if (rotation != target.RotationRadians)
        {
            // Custom hosts that opted out expect conversion checks only at a final goal.
            bool final = _turning!.ProposedGoal;
            if (!detect && !final)
                return false;
            if (!IsRepresentedRotationAccepted(rotation))
                return detect;
            if (final)
                rotation = target.RotationRadians;
        }
        return detect && ClippedInMovementPlane(target.Center, center);
    }

    private bool ClippedInMovementPlane(Vector2d target, Vector2d accepted) =>
        _binding.Mode == NavigationMode2D.TopDown ? accepted != target : accepted.X != target.X;

    private Vector2d TurnTravel(Vector2d target, Vector2d accepted)
    {
        if (_host?.Carried == true)
            return default; // Only the host can separate its own carry from propulsion.
        var travel = accepted - Pose.Center;
        if (_binding.Mode == NavigationMode2D.SideView)
        {
            var carry = _motor?.PreparedCarry.X ?? default;
            travel.X -= MotionAcceptance.AcceptedCarry(carry, travel.X, accepted.X == target.X);
            travel.Y = default;
        }
        return travel;
    }

    private void CommitAccepted(in NavigationMotionRequest2D request, in NavigationMotionResult2D result,
        Fixed64 rotation, bool collision)
    {
        var target = request.Target.Center;
        var accepted = result.Accepted;
        Fixed64 vertical = default;
        var velocity = _motor != null
            ? _motor.Reconcile(result, target.Y, _steering?.IsActionStep == true, out vertical)
            : ReconcileHost(result);
        NavigationCommittedCellState? cell;
        VoxelGrid? grid;
        Voxel? voxel;
        string? map;
        NavigationStepOutcome outcome;
        NavigationCommittedCellResolveStatus status;
        if (_steering != null)
        {
            // A host can brake or override propulsion. Only the certified leg can earn a waypoint.
            var leg = _host != null && !_steering.IsActionStep ? _host.Leg : target;
            status = _steering.ResolveStep(leg, accepted.Center, request.Frame, out grid, out voxel, out cell, out map, out outcome);
            LastStepOutcome = leg == target ? outcome : MotionAcceptance.Classify(Pose.Center, target, accepted.Center);
        }
        else
        {
            status = _context.Pathing.ResolvePlanarCommittedCell(_mapId, _binding, accepted.Center, CurrentMedium,
                null, request.Frame, out grid, out voxel, out cell, out map, CurrentMapId, CurrentMapId);
            _actor.AcceptedMapId = map ?? _actor.AcceptedMapId;
            LastStepOutcome = MotionAcceptance.Classify(Pose.Center, target, accepted.Center);
            outcome = default;
        }

        if (_turning != null)
            _lastTurnTravel = TurnTravel(target, accepted.Center);
        MotorNotifications notifications = default;
        if (_motor != null)
        {
            _motor.PublishMotion(target, result, velocity, vertical, out notifications);
            _steering?.SetSupport(IsGrounded, Support);
        }
        else
        {
            _host!.Pose = accepted;
            _host.Velocity = velocity;
            _host.Facing = _host.PreparedFacing;
            SetHostContact(result);
        }
        _turning?.AcceptStep(_binding.Mode == NavigationMode2D.TopDown ? rotation : Facing.X);
        if (collision)
            RequireTurning().NotifyCollision(_lastTurnTravel);
        _steering?.AcceptStep(accepted, cell, map, outcome, CurrentMedium != TraversalMedium.Liquid || AdmitsVolume(CurrentMedium, true));
        try
        {
            if (status != NavigationCommittedCellResolveStatus.Unavailable)
                PublishCell(grid, voxel, cell);
            else
                _occupancy.ReleaseIfExited(_context.World, this, ((IVoxelOccupant)this).Position);
        }
        finally
        {
            _motor?.Dispatch(notifications);
        }
    }

    /// <summary>Discard an unresolved frame without spending its turn. The host must cancel its own submission.</summary>
    public void AbortFrameMotion()
    {
        EnsureAvailable();
        MotionFrame.Pending = null;
        _steering?.ClearStep();
        _turning?.DiscardStep();
    }

    /// <summary>Submits the absolute request to the host motion resolver.</summary>
    protected abstract void SubmitMotionTarget(in NavigationMotionRequest2D request);

    /// <summary>Reads accepted pose, support and water after resolution. A null request samples the current pose.</summary>
    protected abstract NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request);

    /// <summary>Gets the staged goal in top-down radians or a side-view sign. Null during idle, grips and actions.</summary>
    /// <remarks>Use during submission to distinguish an intermediate step from the final orientation.</remarks>
    protected Fixed64? PreparedTurnGoal => _turning?.PreparedGoal;

    /// <summary>Recognizes the submitted representation of a top-down angle that changed during conversion.</summary>
    /// <remarks>Override only for lossy pose formats. Compare the accepted angle against the submitted representation
    /// exactly. With clipping detection enabled, this can also run on intermediate or idle steps.
    /// The accepted pose remains authoritative even when this completes the turn.</remarks>
    protected virtual bool IsRepresentedRotationAccepted(Fixed64 acceptedRotation) => false;

    private void BeginPrepareFrame()
    {
        ref var frame = ref MotionFrame;
        frame.Epoch = frame.CaptureNext(_context);
        _motor?.BeginControllerFrame();
        if (_host != null)
        {
            _host.PreparedFacing = _host.Facing;
            _host.InvDelta = _context.InvDeltaTime;
        }
        Busy = true;
        _steering?.BeginProposal();
    }

    private void RequireTurningFor(Vector2d? facing)
    {
        if (facing.HasValue)
            _ = RequireTurning();
    }

    private void SubmitMotion(Vector2d center, Vector2d? facing)
    {
        var rotation = Pose.RotationRadians;
        if (_turning != null)
        {
            var heading = _faceMovement ? _motor?.TravelHeading ?? _steering?.PreparedHeading ?? default : default;
            if (_binding.Mode == NavigationMode2D.TopDown)
                rotation = _turning.PrepareMotion(rotation, facing, heading, _context.DeltaTime);
            else if (_motor?.GripPrepared == true)
                _turning.HoldStep();
            else
            {
                var next = new Vector2d(_turning.PrepareMotion(Facing.X, facing, heading, default), default);
                if (_motor != null)
                    _motor.PreparedFacing = next;
                else
                    _host!.PreparedFacing = next;
            }
        }

        SubmitPreparedTarget(new NavigationPose2D(center, rotation));
    }

    private void SubmitPreparedTarget(NavigationPose2D target)
    {
        var request = new NavigationMotionRequest2D(MotionFrame.Epoch.Frame, target);
        try
        {
            MotionFrame.Epoch.Validate(_context);
            SubmitMotionTarget(request);
            MotionFrame.Epoch.Validate(_context);
            MotionFrame.Pending = request;
        }
        catch
        {
            _turning?.DiscardStep();
            _steering?.ClearStep();
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        ChronicleGuard.ThrowIfTrue(Busy, message: "Cannot dispose during a frame operation.");
        _disposed = true;
        _steering?.Retire();
        _selectGuidedSpeed = null;
        _context.World.OnReset -= ResetNavigation;
        _resetHook.Dispose();
        try
        {
            ResetNavigation();
        }
        finally
        {
            // A failing host cleanup must not strand this actor's profile or identity.
            _motor?.Handler.Detach();
            _context.Navigation.NavigatorIds.Release(GlobalId);
        }
    }

    private bool CanPublishCell(Voxel? voxel) => NavigatorOccupancyTracker.CanOccupy(_context.World, this, voxel);

    private void PublishCell(VoxelGrid? grid, Voxel? voxel, NavigationCommittedCellState? cell, bool emitChange = true)
    {
        var previous = LastCommittedCell;
        LastCommittedCell = cell;
        try
        {
            _occupancy.Handoff(_context.World, grid, voxel, this);
        }
        finally
        {
            if (emitChange && !NavigationCommittedCellState.RepresentsSameCellEntry(previous, cell))
                CommittedCellChanged?.Invoke(cell);
        }
    }

    private void ResetNavigation() => ResetNavigation(releaseOccupancy: true);

    private void ResetNavigation(bool releaseOccupancy)
    {
        MotionFrame.Pending = null;
        _actor.AcceptedMapId = null;
        _steering?.Reset();
        _guidedSpeed = default;
        LastCommittedCell = null;
        LastStepOutcome = default;
        _motor?.ResetState();
        if (_host != null)
        {
            _host.Velocity = default;
            _host.Facing = Vector2d.Right;
            _host.Condition = new TrekCondition2D(InitialSupport);
        }
        _turning?.DiscardStep();
        _turning?.CancelTurn();
        _lastTurnTravel = default;
        if (releaseOccupancy)
            _occupancy.Release(_context.World, this);
        ClearHostSupport();
    }

    private void EnsureAvailable()
    {
        if (_disposed || _context.IsDisposed)
            throw new ObjectDisposedException(nameof(Navigator2D));
        ChronicleGuard.ThrowIfTrue(Busy || !_context.World.IsActive, message: "The controller cannot start a frame operation.");
    }

    /// <summary>Requires a live controller with no prepared motion or operation in progress.</summary>
    protected void EnsureIdle()
    {
        EnsureAvailable();
        ChronicleGuard.ThrowIfTrue(HasPreparedFrame, message: "Commit the prepared motion before starting another operation.");
    }
}
