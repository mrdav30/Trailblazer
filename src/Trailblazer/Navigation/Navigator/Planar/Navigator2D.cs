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
public abstract partial class Navigator2D : IDisposable, IVoxelOccupant
{
    private readonly TrailblazerWorldContext _context;
    private readonly string _mapId;
    private readonly IDisposable _resetHook;
    private NavigatorOccupancyTracker _occupancy;
    private readonly NavMotor2D _motor;
    private bool _disposed;

    private NavigationPlanarBinding _binding => Steering.Binding;
    private string CurrentMapId => Steering.CurrentMapId;

    /// <summary>Gets this actor's guidance session. Drive it through this controller.</summary>
    public NavSteering2D Steering { get; }

    /// <summary>Gets the last committed center displacement outcome, including external travel.</summary>
    public NavigationStepOutcome LastStepOutcome => Steering.LastStepOutcome;

    /// <summary>Gets the current route medium, changed only by a completed transition during a trek.</summary>
    public TraversalMedium CurrentMedium => Steering.CurrentMedium;

    /// <summary>Binds a native circle and its host-accepted pose to a published top-down layer.</summary>
    protected Navigator2D(TrailblazerWorldContext context, string initialMapId, Guid globalId,
        NavigationPose2D initialPose, Fixed64 radius, Fixed64 moveSpeed, TraversalMedium medium,
        TraversalCapability capabilities = TraversalCapability.None)
        : this(context, initialMapId, globalId, initialPose,
            new NavigationAgentProfile2D(NavigationMode2D.TopDown, radius, Fixed64.Zero, Fixed64.Zero,
                Fixed64.Zero, Fixed64.Zero, NavigationCell.ToMedia(medium), capabilities),
            NavigationMotorSettings2D.TopDown(moveSpeed), medium) { }

    /// <summary>Binds native body geometry and motor tuning to a published layer of the same mode.</summary>
    /// <remarks>The explicit medium identifies navigation intent independently of physical grounding.</remarks>
    protected Navigator2D(TrailblazerWorldContext context, string initialMapId, Guid globalId,
        NavigationPose2D initialPose, NavigationAgentProfile2D profile, NavigationMotorSettings2D settings,
        TraversalMedium medium = TraversalMedium.Solid)
        : this(new LocomotionProfile2D(settings), context, initialMapId, globalId, initialPose, profile, medium) { }

    /// <summary>Binds a setup-time locomotion profile and body geometry to a published planar layer.</summary>
    protected Navigator2D(LocomotionProfile2D locomotionProfile, TrailblazerWorldContext context, string initialMapId,
        Guid globalId, NavigationPose2D initialPose, NavigationAgentProfile2D profile,
        TraversalMedium medium = TraversalMedium.Solid)
    {
        Steering = new NavSteering2D(context, initialMapId, globalId, initialPose, profile, medium);
        locomotionProfile.Validate(profile.Mode);
        _context = context;
        _mapId = initialMapId;
        var initialSupport = profile.Mode == NavigationMode2D.TopDown
            ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable;
        _motor = new NavMotor2D(context, profile.Mode, new NavigationMotionResult2D(initialPose, initialSupport),
            locomotionProfile, profile.Capabilities, profile.MinimumSupportNormalDot) { NavigatorOwned = true };
        Turning = new NavTurning2D(context, profile.Mode) { NavigatorOwned = true, CollisionRadius = profile.Radius };
        try
        {
            _resetHook = context.RegisterOnReset(Steering.ResetOwner, 0, ResetNavigation);
        }
        catch
        {
            _motor.Handler.Detach();
            throw;
        }
        context.World.OnReset += ResetNavigation;
    }

    /// <inheritdoc/>
    public Guid GlobalId => Steering.GlobalId;

    /// <inheritdoc/>
    public byte OccupantGroupId { get; set; }

    Vector3d IVoxelOccupant.Position => new(Pose.Center.X, _binding.EmbeddingY, Pose.Center.Y);

    /// <summary>Gets the most recently accepted pose.</summary>
    public NavigationPose2D Pose => _motor.Pose;

    /// <summary>Gets velocity derived from accepted displacement and the prepared timestep.</summary>
    public Vector2d Velocity => _motor.Velocity;

    /// <summary>Gets the controller-owned motor. Use the Navigator for frame operations and profile replacement.</summary>
    public NavMotor2D Motor => _motor;

    /// <summary>Gets this actor's turn. Issue requests here and step it through the controller.</summary>
    public NavTurning2D Turning { get; }

    /// <summary>Allow voluntary movement to start an idle turn. Explicit facing still takes priority.</summary>
    public bool FaceMovement { get; set; } = true;

    /// <summary>Gets accepted top-down rotation or the committed logical side-view facing.</summary>
    public Vector2d Facing => _motor.Facing;

    /// <summary>Gets whether accepted motion reached the final center of the current trek.</summary>
    public bool HasArrived => Steering.HasArrived;

    /// <summary>Gets the exact selected route cost, excluding the initial approach to its first center.</summary>
    public Fixed64 GuideCost => Steering.GuideCost;

    /// <summary>Gets the latest acquisition or movement proof status.</summary>
    public NavigationGuideStatus? GuidanceStatus => Steering.GuidanceStatus;

    /// <summary>Gets the latest cell resolved from an accepted pose.</summary>
    public NavigationCommittedCellState? LastCommittedCell { get; private set; }

    /// <summary>Reports entry into a different committed cell, area, or medium.</summary>
    public event Action<NavigationCommittedCellState?>? CommittedCellChanged;

    /// <summary>Releases the current route and clears arrival and guidance status.</summary>
    public void CancelGuidance()
    {
        EnsureIdle();
        Steering.ResetGuidance();
    }

    /// <summary>Submits an absolute target without publishing accepted motion.</summary>
    /// <remarks>
    /// Null uses guidance. A manual direction has magnitude at most one and replaces guidance.
    /// The host resolves manual motion. Guided targets also pass the navigation sweep.
    /// </remarks>
    public void PrepareFrameMotion(Vector2d? move = null)
        => PrepareFrameMotion(new TrekRequest2D(move, false));

    /// <summary>Stages native movement, facing, jump, flight, climbing or swimming without publishing accepted state.</summary>
    /// <remarks>Manual water, climb and flight commands take priority in that order. Use WithFlightPermission for a guided Gas leg.</remarks>
    public void PrepareFrameMotion(in TrekRequest2D input)
    {
        EnsureIdle();
        _motor.ValidateInput(input);
        BeginPrepareFrame();
        try
        {
            // Defer passive water until we know whether the guide supplies a swim command.
            bool manualMove = input.Move.HasValue && _motor.Handler.Move.IsEnabled;
            bool volume = !manualMove && Steering.HasVolumeIntent;
            if (_motor.TryPrepareManualMotion(input, out var manual, deferPassiveWater: volume))
            {
                // A wet actor cannot adopt a grounded start. Release any queued work
                // while suspended, retaining the intent and any already adopted guide.
                if (!manualMove && _motor.PreparedPassiveWater)
                    Steering.ReleaseRequest();
                else
                    Steering.ResetGuidance();
                SubmitMotion(manual, input.Facing);
                return;
            }

            Vector2d center = Pose.Center;
            bool carrierSampled = false;
            if (!manualMove)
            {
                if (_binding.Mode == NavigationMode2D.SideView && _motor.CanStartJump(input))
                    Steering.ResetGuidance();
                else if (volume)
                {
                    SubmitMotion(PrepareVolumeFrame(input), input.Facing);
                    return;
                }
                else
                {
                    Steering.AdvanceAcquisition();
                    if (Steering.HasSolidLeg)
                    {
                        carrierSampled = _binding.Mode == NavigationMode2D.SideView;
                        if (carrierSampled)
                            _motor.PreparedCarry = ReadCarrierDisplacement();
                        center = Steering.PrepareSolid(new MotorTravel(_motor, input.Rate, _context.DeltaTime),
                            _motor.PreparedCarry != Vector2d.Zero);
                        _motor.TravelHeading = Steering.PreparedHeading;
                    }
                }
            }

            Vector2d target = PrepareMotorTarget(center, input, carrierSampled);
            SubmitMotion(target, input.Facing);
        }
        finally
        {
            if (!_motor.HasPreparedMotion)
                Steering.ClearStep();
            _motor.NavigatorBusy = false;
        }
    }

    /// <summary>Publishes host-accepted pose, velocity, guidance progress, and occupancy once for the prepared frame.</summary>
    /// <remarks>A full voxel does not veto an accepted pose or cell. The exited ticket is released
    /// and registration retries on the next commit, including at rest.</remarks>
    public void CommitFrameMotion()
    {
        EnsureAvailable();
        var request = _motor.ConsumeRequest();
        _motor.NavigatorBusy = true;
        try
        {
            _motor.ValidatePreparedFrame();
            NavigationMotionResult2D result = ReadAcceptedMotion(request);
            var rotation = result.Accepted.RotationRadians;
            var proposed = request.Target.RotationRadians;
            if (rotation != proposed && PreparedTurnGoal == proposed && IsRepresentedRotationAccepted(rotation))
                rotation = proposed;
            _motor.ValidatePreparedFrame();
            NavigationPose2D accepted = result.Accepted;
            Vector2d velocity = _motor.Reconcile(result, request.Target.Center.Y, Steering.IsActionStep, out Fixed64 motorVertical);
            var cellStatus = Steering.ResolveStep(request.Target.Center, accepted.Center, request.Frame,
                out var grid, out var voxel, out var cell, out var acceptedMapId, out var outcome);
            _motor.PublishMotion(request.Target.Center, result, velocity, motorVertical, out var notifications);
            Turning.CommitStep(_binding.Mode == NavigationMode2D.TopDown ? rotation : _motor.PreparedFacing.X);
            Steering.SetSupport(IsGrounded, Support);
            Steering.AcceptStep(accepted, cell, acceptedMapId, outcome,
                CurrentMedium != TraversalMedium.Liquid || AdmitsVolume(CurrentMedium, true));
            try
            {
                if (cellStatus != NavigationCommittedCellResolveStatus.Unavailable)
                {
                    PublishCell(grid, voxel, cell);
                }
                else
                    _occupancy.ReleaseIfExited(_context.World, this, ((IVoxelOccupant)this).Position);
            }
            finally
            {
                _motor.Dispatch(notifications);
            }
        }
        finally
        {
            Turning.DiscardStep();
            Steering.ClearStep();
            _motor.NavigatorBusy = false;
        }
    }

    /// <summary>Discard an unresolved frame without spending its turn. The host must cancel its own submission.</summary>
    public void AbortFrameMotion()
    {
        EnsureAvailable();
        _motor.DiscardMotion();
        Steering.ClearStep();
        Turning.DiscardStep();
    }

    /// <summary>Submits the absolute request to the host motion resolver.</summary>
    protected abstract void SubmitMotionTarget(in NavigationMotionRequest2D request);

    /// <summary>Reads accepted pose, support and water after resolution. A null request samples the current pose.</summary>
    protected abstract NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request);

    /// <summary>Gets the staged goal in top-down radians or a side-view sign. Null during idle, grips and actions.</summary>
    /// <remarks>Use during submission to distinguish an intermediate step from the final orientation.</remarks>
    protected Fixed64? PreparedTurnGoal => Turning.PreparedGoal;

    /// <summary>Recognizes an exact host representation of a final top-down angle that changed during conversion.</summary>
    /// <remarks>Override only for lossy pose formats. Compare the accepted angle against the submitted representation
    /// exactly. The accepted pose remains authoritative even when this completes the turn.</remarks>
    protected virtual bool IsRepresentedRotationAccepted(Fixed64 acceptedRotation) => false;

    private void BeginPrepareFrame()
    {
        _motor.BeginFrame();
        _motor.NavigatorBusy = true;
        Steering.BeginProposal();
    }

    private void SubmitMotion(Vector2d center, Vector2d? facing)
    {
        // Wait for the final target before staging a turn. A grip owns the
        // side-view sign, so neither grip nor mantle spends a queued turn.
        var heading = FaceMovement ? _motor.TravelHeading : default;
        Fixed64 rotation = default;
        if (_binding.Mode == NavigationMode2D.TopDown)
            rotation = Turning.PrepareMotion(Pose.RotationRadians, facing, heading, _context.DeltaTime);
        else if (_motor.GripPrepared)
            Turning.HoldStep();
        else
        {
            var sign = Turning.PrepareMotion(_motor.PreparedFacing.X, facing, heading, default);
            _motor.PreparedFacing = new Vector2d(sign, default);
        }

        SubmitPreparedTarget(_motor.CreateRequest(new NavigationPose2D(center, rotation)), isAction: false);
    }

    private void SubmitPreparedTarget(in NavigationMotionRequest2D request, bool isAction)
    {
        Steering.IsActionStep = isAction;
        try
        {
            _motor.ValidatePreparedFrame();
            SubmitMotionTarget(request);
            _motor.MarkSubmitted(request);
        }
        catch
        {
            Turning.DiscardStep();
            Steering.ClearStep();
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        ChronicleGuard.ThrowIfTrue(_motor.NavigatorBusy, message: "Cannot dispose during a frame operation.");
        _disposed = true;
        _context.World.OnReset -= ResetNavigation;
        _resetHook.Dispose();
        ResetNavigation();
        _motor.Handler.Detach();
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
        Steering.Reset();
        LastCommittedCell = null;
        _motor.ResetState();
        Turning.DiscardStep();
        Turning.CancelTurn();
        ClearHostSupport();
        if (releaseOccupancy)
            _occupancy.Release(_context.World, this);
    }

    private void EnsureAvailable()
    {
        if (_disposed || _context.IsDisposed)
            throw new ObjectDisposedException(nameof(Navigator2D));
        ChronicleGuard.ThrowIfTrue(_motor.NavigatorBusy || !_context.World.IsActive, message: "The controller cannot start a frame operation.");
    }

    /// <summary>Requires a live controller with no prepared motion or operation in progress.</summary>
    protected void EnsureIdle()
    {
        EnsureAvailable();
        ChronicleGuard.ThrowIfTrue(_motor.HasPreparedMotion, message: "Commit the prepared motion before starting another operation.");
    }
}
