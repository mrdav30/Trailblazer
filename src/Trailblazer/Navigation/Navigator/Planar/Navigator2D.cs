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
    private readonly NavigationPlanarBinding _binding;
    private TraversalMedium _medium;

    /// <summary>Gets the committed route medium. Only completion of an authored action can switch it during a trek.</summary>
    public TraversalMedium CurrentMedium => _medium;
    private readonly IDisposable _resetHook;
    private NavigationGuideLease? _guide;
    private NavigationAreaPolicyKey _policy;
    private NavigationWorkBudget _budget;
    private NavigatorOccupancyTracker _occupancy;
    private string? _acceptedMapId;
    private readonly NavMotor2D _motor;
    private bool _mayAdvance;
    private string? _preparedDestinationMap;
    private string? _preparedRegionalMap;
    private bool _disposed;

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
        ChronicleGuard.ThrowIfNull(context, nameof(context));
        ChronicleGuard.ThrowIfArgument(string.IsNullOrWhiteSpace(initialMapId), nameof(initialMapId));
        ChronicleGuard.ThrowIfArgument(globalId == Guid.Empty, nameof(globalId));
        profile.Validate(nameof(profile));
        locomotionProfile.Validate(profile.Mode);
        ChronicleGuard.ThrowIfArgument(NavigationCell.ToMedia(medium) == TraversalMedia.None, nameof(medium));
        ChronicleGuard.ThrowIfArgument((profile.AllowedMedia & NavigationCell.ToMedia(medium)) == 0, nameof(medium));
        ChronicleGuard.ThrowIfArgument(!context.Pathing.TryGetPlanarBinding(initialMapId, out _binding)
            || _binding.Mode != profile.Mode, nameof(initialMapId), "The initial map must be a materialized matching planar layer.");
        ChronicleGuard.ThrowIfArgument(profile.Mode == NavigationMode2D.SideView
            && initialPose.RotationRadians != Fixed64.Zero, nameof(initialPose));
        _context = context;
        _mapId = initialMapId;
        NavigationProfile = profile;
        var initialSupport = profile.Mode == NavigationMode2D.TopDown
            ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.Unavailable;
        _motor = new NavMotor2D(context, profile.Mode, new NavigationMotionResult2D(initialPose, initialSupport),
            locomotionProfile, profile.Capabilities, profile.MinimumSupportNormalDot) { NavigatorOwned = true };
        Turning = new NavTurning2D(context, profile.Mode) { NavigatorOwned = true, CollisionRadius = profile.Radius };
        _medium = medium;
        GlobalId = globalId;
        try
        {
            _resetHook = context.RegisterOnReset($"Navigator2D:{globalId:N}", 0, ResetNavigation);
        }
        catch
        {
            _motor.Handler.Detach();
            throw;
        }
        context.World.OnReset += ResetNavigation;
    }

    /// <inheritdoc/>
    public Guid GlobalId { get; }

    /// <inheritdoc/>
    public byte OccupantGroupId { get; set; }

    Vector3d IVoxelOccupant.Position => new(Pose.Center.X, _binding.EmbeddingY, Pose.Center.Y);

    private string CurrentMapId => _acceptedMapId ?? _mapId;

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
    public bool HasArrived { get; private set; }

    /// <summary>Gets the exact selected route cost, excluding the initial approach to its first center.</summary>
    public Fixed64 GuideCost { get; private set; }

    /// <summary>Gets the latest acquisition or movement proof status.</summary>
    public NavigationGuideStatus? GuidanceStatus { get; private set; }

    /// <summary>Gets the latest cell resolved from an accepted pose.</summary>
    public NavigationCommittedCellState? LastCommittedCell { get; private set; }

    /// <summary>Reports entry into a different committed cell, area, or medium.</summary>
    public event Action<NavigationCommittedCellState?>? CommittedCellChanged;

    /// <summary>Releases the current route and clears arrival and guidance status.</summary>
    public void CancelGuidance()
    {
        EnsureIdle();
        ResetGuidance();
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
            bool volume = !manualMove && HasVolumeIntent;
            if (_motor.TryPrepareManualMotion(input, out var manual, deferPassiveWater: volume))
            {
                // A wet actor cannot adopt a grounded start. Release any queued work
                // while suspended, retaining the intent and any already adopted guide.
                if (!manualMove && _motor.PreparedPassiveWater)
                    ReleaseRequest();
                else
                    ResetGuidance();
                SubmitMotion(manual, input.Facing);
                return;
            }

            Vector2d center = Pose.Center;
            bool carrierSampled = false;
            if (!manualMove)
            {
                if (_binding.Mode == NavigationMode2D.SideView && _motor.CanStartJump(input))
                    ResetGuidance();
                else if (volume)
                {
                    SubmitMotion(PrepareVolumeFrame(input), input.Facing);
                    return;
                }
                else
                {
                    AdvanceAcquisition();
                    if (_guide is NavigationGuideLease guide && !_heldTransition.HasValue)
                    {
                        if (_binding.Mode == NavigationMode2D.SideView)
                        {
                            carrierSampled = true;
                            _sideViewStagePrepared = TryPrepareSideViewStage(guide, input.Rate, out center);
                        }
                        else
                            center = PrepareGuidedCenter(new NavigationTopDownGuideLease(guide), input.Rate, out _mayAdvance);
                    }
                }
            }

            Vector2d target = PrepareMotorTarget(center, input, carrierSampled);
            SubmitMotion(target, input.Facing);
        }
        finally
        {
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
            Vector2d velocity = _motor.Reconcile(result, request.Target.Center.Y, _actionFrame, out Fixed64 motorVertical);
            bool acceptedTarget = accepted.Center == request.Target.Center;
            string? actionMap = GetAcceptedActionMap(accepted.Center);
            bool? acceptedGuidedSegment = _volumePrepared || _preparedRegionalMap != null || _preparedVisibleAnchor.HasValue
                ? NavMotor2D.IsOnSegment(Pose.Center, request.Target.Center, accepted.Center) : null;
            string? preparedMap = (acceptedTarget ? _preparedDestinationMap : null)
                ?? (acceptedGuidedSegment == true ? _preparedRegionalMap : null);
            string preferredMap = actionMap ?? preparedMap ?? CurrentMapId;
            var cellStatus = _context.Pathing.ResolvePlanarCommittedCell(_mapId, _binding, accepted.Center, _medium,
                _guide.HasValue ? _policy : null, request.Frame, out var grid, out var voxel, out var cell,
                out var acceptedMapId, CurrentMapId, preferredMap);
            Vector2d previousCenter = Pose.Center;
            _motor.PublishMotion(request.Target.Center, result, velocity, motorVertical, out var notifications);
            Turning.CommitStep(_binding.Mode == NavigationMode2D.TopDown ? rotation : _motor.PreparedFacing.X);
            CommitActionMotion(actionMap != null && cell.HasValue);
            CommitGuidance(acceptedTarget, previousCenter, request.Target.Center, cell?.Address.MapId,
                acceptedGuidedSegment);
            try
            {
                if (cellStatus != NavigationCommittedCellResolveStatus.Unavailable)
                {
                    _acceptedMapId = acceptedMapId ?? _acceptedMapId;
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
            _motor.NavigatorBusy = false;
        }
    }

    /// <summary>Discard an unresolved frame without spending its turn. The host must cancel its own submission.</summary>
    public void AbortFrameMotion()
    {
        EnsureAvailable();
        _motor.DiscardMotion();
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
        _mayAdvance = false;
        _volumePrepared = false;
        _sideViewStagePrepared = false;
        _preparedDestinationMap = null;
        _preparedRegionalMap = null;
        _preparedVisibleAnchor = null;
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
        _actionFrame = isAction;
        try
        {
            _motor.ValidatePreparedFrame();
            SubmitMotionTarget(request);
            _motor.MarkSubmitted(request);
        }
        catch
        {
            Turning.DiscardStep();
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

    private Vector2d PrepareGuidedCenter(NavigationTopDownGuideLease guide, TrekRate rate, out bool mayAdvance)
    {
        mayAdvance = false;
        var status = guide.TryGetCurrentStep(out var address, out Vector2d waypoint);
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return Pose.Center;
        }
        if (!TryValidateMovedOrigin(waypoint, address.MapId))
            return Pose.Center;
        string currentWaypointMap = address.MapId;
        bool atWaypoint = waypoint == Pose.Center;
        bool visible = false;
        if (atWaypoint)
        {
            GuidanceStatus = NavigationGuideStatus.Success;
            visible = TrySelectVisibleLeg(guide, out var nextAddress, out var nextCenter);
            if (visible)
            {
                address = nextAddress;
                waypoint = nextCenter;
            }
            else
            {
                // The current lease already certifies placement at this exact center.
                mayAdvance = true;
                _preparedDestinationMap = currentWaypointMap;
                return waypoint;
            }
        }
        if (!TryGetStepTarget(waypoint, rate, out Vector2d target, out _, out var heading))
        {
            GuidanceStatus = NavigationGuideStatus.CostOverflow;
            return Pose.Center;
        }
        if (visible && target == Pose.Center)
        {
            _motor.TravelHeading = heading;
            mayAdvance = true;
            _preparedDestinationMap = currentWaypointMap;
            return target;
        }
        if (!_requiresConnector || target != waypoint)
        {
            status = _context.Pathing.ValidatePlanarMotion(_mapId, _binding, Pose.Center, target, NavigationProfile.Radius,
                _policy, _medium, NavigationProfile.Capabilities, _budget, (CurrentMapId, address.MapId));
        }
        if (status == NavigationGuideStatus.Success)
            status = guide.Status;
        ApplyGuideStatus(status);
        if (status != NavigationGuideStatus.Success)
            return Pose.Center;
        _motor.TravelHeading = heading;
        if (visible)
            _preparedVisibleAnchor = waypoint;
        bool reachedCenter = target == waypoint;
        mayAdvance = reachedCenter && !visible;
        if (reachedCenter)
            _preparedDestinationMap = address.MapId;
        if (_arrivalRadius.HasValue
            && guide.CurrentStepIndex == guide.StepCount - (visible ? 2 : 1))
            _preparedRegionalMap = address.MapId;
        return target;
    }

    private bool TryGetStepTarget(Vector2d waypoint, TrekRate rate, out Vector2d target, out Fixed64 distance, out Vector2d delta)
    {
        target = Pose.Center;
        distance = default;
        if (!Vector2d.TrySubtract(waypoint, Pose.Center, out delta)
            || !delta.TryGetMagnitudeCeiling(out Fixed64 length))
            return false;
        distance = _motor.PrepareGuideDistance(delta, length, _context.DeltaTime, rate);
        target = Pose.Center + NavMotor2D.LimitStep(delta, length, distance);
        return true;
    }

    private void CommitGuidance(bool acceptedRequestedTarget, Vector2d previousCenter, Vector2d requestedCenter,
        string? acceptedMapId, bool? acceptedGuidedSegment)
    {
        if (_guide is not NavigationGuideLease route)
            return;
        if (_medium != TraversalMedium.Solid)
        {
            CommitVolumeStep(route, acceptedRequestedTarget, acceptedMapId, acceptedGuidedSegment);
            return;
        }
        if (_binding.Mode == NavigationMode2D.SideView)
        {
            CommitSideViewStage(route, acceptedRequestedTarget, previousCenter, requestedCenter, acceptedMapId,
                acceptedGuidedSegment);
            return;
        }
        var guide = new NavigationTopDownGuideLease(route);
        bool reachedTarget = _mayAdvance && acceptedRequestedTarget;
        if (!CommitVisibleLeg(guide, acceptedRequestedTarget, previousCenter, acceptedGuidedSegment.GetValueOrDefault(),
            ref reachedTarget))
            return;
        reachedTarget = reachedTarget || IsAcceptedRegionalArrival(route, acceptedMapId, acceptedGuidedSegment);
        if (reachedTarget)
            AcceptPlanarAnchor(route, canonical: true);
        else
            CheckGuideStatus(route);
    }

    private bool CheckGuideStatus(NavigationGuideLease route)
    {
        var status = route.Status;
        if (status == NavigationGuideStatus.Success)
            return true;
        ApplyGuideStatus(status);
        return false;
    }

    private void AcceptPlanarAnchor(NavigationGuideLease route, bool canonical)
    {
        if (_allowTransitions && HoldActionIfPresent(route))
        {
            _resumeSideView &= !canonical;
            return;
        }
        bool arrived = route.CurrentStepIndex == route.StepCount - 1;
        var status = route.TryAdvanceStep();
        if (status != NavigationGuideStatus.Success)
        {
            ApplyGuideStatus(status);
            return;
        }
        _resumeSideView &= !canonical;
        ReleaseConnectorValidation();
        if (arrived)
            FinishArrival();
    }

    private bool IsAcceptedRegionalArrival(NavigationGuideLease route, string? acceptedMapId, bool? acceptedRegionalSegment) =>
        acceptedRegionalSegment == true && _arrivalRadius is Fixed64 radius && !_requiresConnector
        && !_heldTransition.HasValue && _preparedRegionalMap is string map && acceptedMapId == map
        && route.IsPlanarArrivalInRange(Pose.Center, map, radius);

    private void ApplyGuideStatus(NavigationGuideStatus status)
    {
        GuidanceStatus = status;
        if (status == NavigationGuideStatus.Stale)
            ReleaseGuide();
    }

    private void ReleaseGuide()
    {
        _guide?.Dispose();
        _guide = null;
        _sideViewContinuesStage = false;
        ReleaseConnectorValidation();
        ClearHeldAction();
    }

    private void ResetGuidance()
    {
        ReleaseGuide();
        CancelAcquisition();
        LeaveGroup();
        HasArrived = false;
        GuidanceStatus = null;
        GuideCost = default;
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
        ResetGuidance();
        _acceptedMapId = null;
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
