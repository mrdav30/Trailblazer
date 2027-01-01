//=======================================================================
// NavSteering.Simulation.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using FixedMathSharp;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Advances steering and guide progress through a simulation step.</content>
public partial class NavSteering
{
    /// <summary>Exact foot target of the leg sampled by the latest heading, including ordinary waypoints.</summary>
    /// <remarks>This can be a temporary return to the guide. It limits approach distance.
    /// Clearance depends on the actual step. An action needs separate completion.</remarks>
    public Vector3d? ApproachTarget { get; private set; }

    // Only an ordinary step still under the cursor can request a return.
    private enum AStarLeg : byte { None, Waypoint, Goal }
    private AStarLeg _sampledLeg;
    private bool _closingThroughoutGrace;
    private Vector3d _closingVelocity;

    #region Simulation Lifecycle

    /// <summary>
    /// Initializes the object by setting up its defaults, events, traversal state, and movement controller.
    /// </summary>
    protected virtual void OnInitialize()
    {
        ApproachTarget = null;
        LastMovementStatus = null;
        _returnToLeg = LegReturn.None;
        ReleaseGroup();

        _stoppedFrameCount = 0;
        _autoStopFrameCount = 0;

        _shouldRequestPathThisFrame = false;
        _hasLineOfSightPath = false;
        _shouldMove = false;

        _isStuck = false;
        _stuckFrameCount = 0;
        _repathTries = 0;

        _isAtDestination = false;

        ReleaseActor();
        _currentQuery = null;
        _pendingCommittedAreaPolicy = null;
        _navigationGuideLease = null;
        _navigationFlowFieldLease = null;
        _requestedDestination = Vector3d.Zero;
        ClearPhasedPathRecheckSchedule();
    }

    private void ReleaseActor()
    {
        if (_standaloneActorId == Guid.Empty)
            return;
        _context!.Navigation.NavigatorIds.Release(_standaloneActorId);
        _standaloneActorId = Guid.Empty;
    }

    internal void Reset()
    {
        ReleaseNavigationGuidance();
        OnInitialize();
    }

    private TrailblazerWorldContext ResolveContext()
    {
        TrailblazerWorldContext context = _context!;
        TrailblazerWorldContext.ThrowIfUnusable(context);
        return context;
    }

    private MovementGroupCoordinatorState MovementGroups => ResolveContext().Navigation.MovementGroups;

    private void RemoveMovementGroupSession()
    {
        ResolveContext().Navigation.MovementGroups.Remove(_movementGroupSession);
    }

    private int StuckFrameThresholdForContext => ResolveFrameRate() / 4;

    private int AutoPauseStopTimeForContext => ResolveFrameRate() / 8;

    private int ResolveFrameRate()
    {
        return ResolveContext().FrameRate;
    }

    /// <summary>Computes the Navigator stuck threshold for the next steering sample.</summary>
    /// <remarks>
    /// At commit, pass the change in accepted world velocity per second. Keep the result
    /// with the actor's acceleration. A stopped trek or zero acceleration yields zero.
    /// If every slow step through the first retry, including this commit, brings
    /// the foot closer to the target sampled for that step, zero starts a fresh window.
    /// </remarks>
    public Fixed64 GetStuckThresholdSpeed(Vector3d acceptedAcceleration)
    {
        if (!ShouldMove || acceptedAcceleration == Vector3d.Zero)
            return Fixed64.Zero;

        var context = ResolveContext();
        if (_closingThroughoutGrace && _stuckFrameCount == context.FrameRate / 4)
        {
            // Check the commit that would trigger recovery too. A single reversal
            // can erase the whole window. Undo the host's two velocity differences
            // with its actual fixed step, including at non-power-of-two rates.
            var velocity = _closingVelocity + acceptedAcceleration / context.InvDeltaTime;
            var foot = _sampleFoot + velocity / context.InvDeltaTime;
            var target = ApproachTarget.GetValueOrDefault();
            if (Vector3d.CompareDistanceSquared(foot, target, _sampleFoot, target) < 0)
                return Fixed64.Zero;
        }
        return (acceptedAcceleration / context.FrameRate).Magnitude;
    }

    /// <summary>
    /// Samples a heading from the actor's accepted root position, velocity and profile.
    /// </summary>
    /// <remarks>
    /// Sample once per fixed frame with the same actor. An installed session requires its owning
    /// Navigator as the actor. Commit or abort any prepared motion before sampling again.
    /// A heading alone does not certify travel. Use <see cref="SuggestDisplacement(Fixed64)"/>
    /// or <see cref="SpatialMovement.Simulate"/> for a checked ordinary step.
    /// A nested heading read returns zero without advancing a second step.
    /// While an action is held, the heading stays zero and the same instruction
    /// is returned until completion, cancellation or invalidation.
    /// </remarks>
    public virtual Vector3d Simulate(
        ISteer vessel,
        out NavigationTransitionInstruction? pendingTransition)
    {
        ValidateVessel(vessel);
        // A nested validation hook cannot spend the caller's connector proof or advance its cursor.
        pendingTransition = null;
        if (_sampling)
            return Vector3d.Zero;
        _navigator?.RequireIdleGuidance(sampling: true);
        _sampling = true;
        try
        {
            LastMovementStatus = null;
            _straightHeading = default;
            _rejoining = false;
            if (PendingTransition.HasValue)
            {
                if (PendingTransitionGuideStatus == NavigationGuideStatus.Stale)
                    StopMove();
                pendingTransition = PendingTransition;
                return Vector3d.Zero;
            }

            var previousTarget = ApproachTarget;
            bool wasClosing = _closingThroughoutGrace;
            _closingThroughoutGrace = false;
            ApproachTarget = null;
            if (_acquisitionState != null)
                _acquisitionState.ValidationWaiting = false;
            if (_acquisitionState != null || _acquisitionMode == NavigationAcquisitionMode.Scheduled)
            {
                EnsureAcquisitionLifetime();
                if (_acquisitionState != null && _acquisitionState.DeferAcquisition && !AttemptedThisFrame())
                    _acquisitionState.DeferAcquisition = false;
            }

            if (!CanMove)
                return Vector3d.Zero;

            if (!ShouldMove || IsAtDestination)
                return FinalizeIdleHeading(_navigator?.Speed ?? vessel.Velocity.Magnitude);

            if (!TryEnsureCurrentRequest(out Vector3d heading))
                return heading;

            if (_currentQuery!.Value.ArrivalRadius.HasValue && !CanPathfind)
            {
                LastAcquisitionStatus = NavigationGuideStatus.Unsupported;
                HandleInvalidPath("Goal range requires graph pathfinding.");
                return Vector3d.Zero;
            }

            var shape = vessel.NavigationProfile.Shape;
            Vector3d pathPosition = FootPosition(vessel, shape);
            // An idle sample has no actor reservation and cannot claim group membership.
            CacheOwner(vessel);
            Vector3d preferredTarget = UpdateMovementGroupState(pathPosition, shape.Radius);

            if (!TryPrepareMovementPathForHeading(pathPosition, preferredTarget))
                return Vector3d.Zero;

            // Installed steering already has the magnitude from the same accepted step.
            Vector3d velocity = vessel.Velocity;
            Fixed64 speed = _navigator?.Speed ?? velocity.Magnitude;
            var previousFoot = _sampleFoot;
            CaptureMotion(pathPosition);
            UpdateTargetDirection(vessel, pathPosition, shape.Radius, speed, out pendingTransition);
            if (_acquisitionState != null && (_acquisitionState.DeferAcquisition || _acquisitionState.ValidationWaiting))
            {
                _targetDirection = Vector3d.Zero;
                pendingTransition = null;
                return Vector3d.Zero;
            }
            if (!ShouldMove || IsAtDestination)
                return Vector3d.Zero;
            // Direct-only steering can reach the goal without ever running graph admission.
            if (ShouldArriveWithoutNavigationGuidance(pathPosition))
            {
                Arrive();
                return Vector3d.Zero;
            }

            if (_currentQuery.HasValue && _shouldRequestPathThisFrame)
                return FinalizeHeadingFrame();

            if (pendingTransition.HasValue)
            {
                FinalizeActionHeading(ref pendingTransition);
                return Vector3d.Zero;
            }

            if (!CheckStuckStatus(vessel.Position, speed, vessel.StuckThresholdSpeed))
            {
                TrailblazerLogger.DebugChannel.Info($"Stuck agent stopping before arrival.");
                StopMove();
                return Vector3d.Zero;
            }

            ObserveApproach(previousTarget, previousFoot, wasClosing, velocity);
            UpdateNavigationGuidanceProgress(vessel.Acceleration, speed);
            return FinalizeHeadingFrame();
        }
        finally
        {
            _sampling = false;
            // A virtual hook may create state after this heading has started.
            AcquisitionState? state = _acquisitionState;
            if (state != null)
            {
                if (state.AdoptionSample != null)
                    state.AdoptionSample.Value = null;
                // A pending return or live connector keeps its place in the
                // validation rotation until it completes or the guide is released.
                if (_navigationGuideLease.HasValue && _returnToLeg != LegReturn.Search && !HasNavigationConnector)
                    state.ValidationInterest?.Owner?.ReleaseValidation(state.ValidationInterest);
            }
        }
    }

    /// <summary>
    /// Computes the steering direction toward the destination or along the path.
    /// </summary>
    protected virtual Vector3d FindTargetDirection(
        Vector3d position,
        out NavigationTransitionInstruction? pendingTransition)
    {
        pendingTransition = null;
        Vector3d targetDirection = Vector3d.Zero;
        if (HasLineOfSightPath)
        {
            targetDirection = Destination - position;
            ApproachTarget = Destination;
        }
        else if (_navigationFlowFieldLease is NavigationFlowFieldLease flowGuide)
        {
            NavigationFlowSample sample;
            NavigationGuideStatus status;
            FlowAdoptionSample? adoptionSample = _acquisitionState?.AdoptionSample;
            if (adoptionSample != null && adoptionSample.Value.HasValue)
                status = SampleAdoptedFlowGuidance(adoptionSample, flowGuide, position, out sample);
            else
                status = flowGuide.TrySample(position, ResolveContext().Settings.GuideSampleBudget, out sample);
            targetDirection = sample.Heading;
            if (status != NavigationGuideStatus.Success)
            {
                if (status is NavigationGuideStatus.Stale or NavigationGuideStatus.CapacityExceeded)
                    PreparePathRetry();
                LastMovementStatus = status;
                return Vector3d.Zero;
            }
            if (sample.HasTransition)
            {
                pendingTransition = sample.Transition;
                return Vector3d.Zero;
            }
            _rejoining = sample.IsRejoining;
            ApproachTarget = sample.Target;
            if (sample.IsTransitionApproach || sample.IsGoalApproach)
                targetDirection = sample.Target - position;
            if (sample.IsGoalReached)
            {
                Arrive();
                return Vector3d.Zero;
            }
        }
        else if (_navigationGuideLease != null)
        {
            NavigationGuideLease guide = _navigationGuideLease.Value;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                NavigationGuideStatus status = guide.TryGetCurrentStep(position, out NavigationGuideStep step);
                if (status != NavigationGuideStatus.Success)
                {
                    DeferAStarHeading(status);
                    return Vector3d.Zero;
                }

                targetDirection = step.Position - position;
                if (step.HasTransition)
                {
                    if (targetDirection == Vector3d.Zero)
                    {
                        pendingTransition = step.Transition;
                        return Vector3d.Zero;
                    }
                    ApproachTarget = step.Position;
                    break;
                }
                bool reachedGoal = CanCompleteAStarGoal(guide, step, position, out status);
                if (status != NavigationGuideStatus.Success)
                {
                    DeferAStarHeading(status);
                    return Vector3d.Zero;
                }
                if (reachedGoal)
                {
                    Arrive();
                    return Vector3d.Zero;
                }
                if (_returnToLeg != LegReturn.None)
                {
                    if (!TryRecoverLeg(guide, position, out var join, out bool passed))
                        return Vector3d.Zero;

                    if (join != position && join != step.Position)
                    {
                        _rejoining = true;
                        ApproachTarget = join;
                        targetDirection = join - position;
                        break;
                    }
                    _returnToLeg = LegReturn.None;
                    if (passed)
                    {
                        guide.TryAdvanceStep();
                        continue;
                    }
                }
                // Never expose an occupied anchor as a cap for the next leg or action.
                if (targetDirection != Vector3d.Zero || attempt == 1)
                {
                    ApproachTarget = step.Position;
                    _sampledLeg = IsAtFinalWaypoint(guide) ? AStarLeg.Goal : AStarLeg.Waypoint;
                    break;
                }
                guide.TryAdvanceStep();
            }
        }
        if (targetDirection == Vector3d.Zero)
        {
            TrailblazerLogger.DebugChannel.Info($"No viable movement direction found.");
            return Vector3d.Zero;
        }

        // This is now the direction we want to be travelling in
        return targetDirection.NormalizeInPlace(out _distanceToTarget);
    }

    /// <summary>
    /// Returns true when the agent enters the ordinary-step tolerance.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ShouldAdvanceToNextWaypoint() => _distanceToTarget <= WaypointTolerance;

    // A sharp turn can change velocity more than the actor's entire speed.
    // Judge the accepted step against the target that produced it, even if
    // this sample has advanced to another waypoint. Below 4 Hz there are no
    // grace samples. Only the commit itself needs to show progress.
    private void ObserveApproach(in Vector3d? previousTarget, in Vector3d previousFoot, bool wasClosing,
        in Vector3d velocity)
    {
        _closingThroughoutGrace = ApproachTarget.HasValue && (_stuckFrameCount == 0
            ? StuckFrameThresholdForContext == 0
            : (_stuckFrameCount == 1 || wasClosing)
                && previousTarget is Vector3d target
                && Vector3d.CompareDistanceSquared(_sampleFoot, target, previousFoot, target) < 0);
        if (_closingThroughoutGrace)
            _closingVelocity = velocity;
    }

    /// <summary>Applies the actor's speed threshold and bounded retry policy.</summary>
    protected virtual bool CheckStuckStatus(
        Vector3d position,
        Fixed64 speed,
        Fixed64 stuckThreshold)
    {
        if (!CanAutoStop)
            return true;

        if (stuckThreshold <= Fixed64.Zero || speed >= stuckThreshold)
            return ResetStuckStatus();

        _stuckFrameCount++;
        if (_stuckFrameCount <= StuckFrameThresholdForContext)
            return true;

        return _repathTries < StuckRepathTries
            ? TryRecoverFromStuck(position)
            : DeclareHardStuck();
    }

    private Vector3d FinalizeIdleHeading(Fixed64 speed)
    {
        _targetDirection = Vector3d.Zero;
        if (speed <= Fixed64.Epsilon)
            _stoppedFrameCount++;

        return FinalizeHeadingFrame();
    }

    private bool TryEnsureCurrentRequest(out Vector3d heading)
    {
        if (_currentQuery.HasValue)
        {
            heading = Vector3d.Zero;
            return true;
        }

        Arrive();
        heading = TargetDirection;
        return false;
    }

    private void HandleInvalidPath(string debugMessage)
    {
        TrailblazerLogger.DebugChannel.Info($"{debugMessage}");
        _events?.OnInvalidPath?.Invoke();
        StopMove();
    }

    private void UpdateTargetDirection(
        ISteer vessel,
        Vector3d pathPosition,
        Fixed64 radius,
        Fixed64 speed,
        out NavigationTransitionInstruction? pendingTransition)
    {
        _sampledLeg = AStarLeg.None;
        _lastTargetDirection = _targetDirection;
        _targetDirection = FindTargetDirection(
            pathPosition,
            out pendingTransition);
        if (_targetDirection == Vector3d.Zero || HasNavigationConnector || _rejoining)
            return;
        Vector3d pathDirection = _targetDirection;
        Vector3d localSteering = ComputeCombinedSteering(
            vessel.Position,
            pathDirection,
            speed,
            radius,
            vessel.GlobalId,
            guided: true);
        if (localSteering == Vector3d.Zero)
            return;

        // Normalization can round a small forward component away. Only keep a
        // heading that still makes forward progress at the actual output precision.
        var adjusted = (pathDirection + localSteering).Normalized;
        if (adjusted != pathDirection && Vector3d.CompareProjection(adjusted, Vector3d.Zero, pathDirection) > 0)
        {
            _straightHeading = pathDirection;
            _targetDirection = adjusted;
        }
    }

    private bool ShouldArriveWithoutNavigationGuidance(Vector3d acceptedFoot) =>
        HasLineOfSightPath && acceptedFoot == Destination;

    private void UpdateNavigationGuidanceProgress(Vector3d acceleration, Fixed64 speed)
    {
        if (TargetDirection == Vector3d.Zero)
            return;

        if (_sampledLeg == AStarLeg.Waypoint && ShouldAdvanceToNextWaypoint())
        {
            _navigationGuideLease!.Value.TryAdvanceStep();
            _sampledLeg = AStarLeg.None;
        }

        if (HasNavigationGuidance)
            SetDeceleration(acceleration, speed);
    }

    private static bool IsAtFinalWaypoint(NavigationGuideLease guide) =>
        guide.CurrentStepIndex == guide.StepCount - 1;

    private bool CanCompleteAStarGoal(NavigationGuideLease guide, in NavigationGuideStep step, Vector3d foot,
        out NavigationGuideStatus status)
    {
        status = NavigationGuideStatus.Success;
        PathQuery query = _currentQuery!.Value;
        if (!IsAtFinalWaypoint(guide) || step.Medium != query.Traversal.StartMedium)
            return false;
        if (foot == step.Position)
            return true;
        if (guide.HasConnector || query.ArrivalRadius is not Fixed64 radius
            || Vector3d.CompareDistanceSquared(foot, query.End.Position, Vector3d.Zero,
                new Vector3d(radius, Fixed64.Zero, Fixed64.Zero)) > 0)
            return false;
        bool fits = ResolveContext().Guides.IsAStarGoalFootValid(query, step, foot);
        status = guide.Status;
        return fits;
    }

    /// <summary>Completes the held standalone action after the host commits its exact landing.</summary>
    /// <remarks>
    /// Supply the accepted root and medium. Set <paramref name="canOccupyExit"/> only with walkable
    /// support on Solid or permission to fly or swim in Gas or Liquid. InvalidEnd keeps the action
    /// available for retry. Stale indicates a mismatched, completed or invalidated action.
    /// </remarks>
    public NavigationGuideStatus CompletePendingTransition(in NavigationTransitionInstruction instruction,
        ISteer vessel, TraversalMedium medium, bool canOccupyExit)
    {
        RequireStandalone();
        if (PendingTransition is not NavigationTransitionInstruction held || !held.HasSameCompletion(instruction))
            return NavigationGuideStatus.Stale;

        ChronicleGuard.ThrowIfNull(vessel, nameof(vessel));
        ValidateActor(vessel, _currentQuery!.Value.Agent);
        return CompleteLanding(held, FootPosition(vessel, vessel.NavigationProfile.Shape), medium, canOccupyExit);
    }

    internal NavigationGuideStatus CompleteLanding(in NavigationTransitionInstruction instruction,
        Vector3d foot, TraversalMedium medium, bool canOccupyExit)
    {
        PathQuery query = _currentQuery!.Value;
        var media = GuidedMedia.For(query.Agent.AllowedMedia, query.Agent.Capabilities);
        if (!canOccupyExit || foot != instruction.DestinationPosition || medium != instruction.DestinationMedium
            || (media & NavigationCell.ToMedia(medium)) == 0)
        {
            // An invalidated lease must not look retryable. Successful completions validate inside the lease.
            var current = PendingTransitionGuideStatus;
            return current == NavigationGuideStatus.Success ? NavigationGuideStatus.InvalidEnd : current;
        }
        NavigationGuideStatus status = query.Algorithm == PathAlgorithm.AStar
            ? _navigationGuideLease!.Value.CompletePendingTransition(instruction)
            : _navigationFlowFieldLease!.Value.CompletePendingTransition(instruction);
        if (status == NavigationGuideStatus.Success)
        {
            PendingTransition = null;
            _currentQuery = query.WithStartState(
                query.Start.Position,
                instruction.DestinationMedium);
        }
        return status;
    }

    private void FinalizeActionHeading(ref NavigationTransitionInstruction? instruction)
    {
        // Stopping at an action is intentional. Stuck recovery would release
        // the very lease that issued it. A callback may still cancel the trek.
        ResetStuckStatus();
        PendingTransition = instruction;
        FinalizeHeadingFrame();
        instruction = PendingTransition;
    }

    private Vector3d FinalizeHeadingFrame()
    {
        _autoStopFrameCount--;
        if (!_pathRecheckPhase.HasValue)
            _pathCheckCooldown--;

        _events?.OnStartTraversal?.Invoke(TargetDirection);
        return TargetDirection;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ResetStuckStatus()
    {
        _isStuck = false;
        _stuckFrameCount = 0;
        _repathTries = 0;
        return true;
    }

    private bool TryRecoverFromStuck(Vector3d position)
    {
        _hasLineOfSightPath = false;

        if (IsInGroup)
            ReleaseGroup();

        PreparePathRetry();
        // Direct-only recovery needs a fresh ray before the next heading,
        // even when the periodic visibility slot is still several frames away.
        if (!CanPathfind)
            _pathCheckCooldown = 0;
        _repathTries++;
        return true;
    }

    private void PreparePathRetry(bool interrupted = false)
    {
        _targetDirection = Vector3d.Zero;
        _shouldRequestPathThisFrame = true;
        DisposeCurrentNavigationGuidance();
        _interruptedLeg = interrupted;
    }

    private bool DeclareHardStuck()
    {
        _isStuck = true;
        DisposeCurrentNavigationGuidance();
        _events?.OnIsStuck?.Invoke();
        return false;
    }

    private void DisposeCurrentNavigationGuidance()
    {
        ReleaseNavigationGuidance();
    }

    /// <summary>
    /// Adjusts the target direction to decelerate the object as it approaches its destination based on the specified
    /// acceleration and current speed.
    /// </summary>
    /// <remarks>
    /// This method is intended to be overridden in derived classes to customize deceleration behavior.
    /// It modulates the target direction to ensure smooth slowing as the object nears its target.
    /// </remarks>
    /// <param name="acceleration">
    /// The acceleration vector used to determine the deceleration rate.
    /// If the vector is zero, a default braking power is used.
    /// </param>
    /// <param name="speed">The current speed of the object, used to calculate the distance required to slow down.</param>
    protected virtual void SetDeceleration(Vector3d acceleration, Fixed64 speed)
    {
        // Scaling direction before passing to the motor lets us
        // modulate movement before acceleration is applied
        Fixed64 deceleration = acceleration != Vector3d.Zero
            ? acceleration.Magnitude
            : BrakingPower;
        Fixed64 slowDistance = speed / deceleration;
        if (DistanceToTarget > Fixed64.Epsilon && DistanceToTarget <= slowDistance)
        {
            Fixed64 closingSpeed = DistanceToTarget / slowDistance;
            _straightHeading *= closingSpeed;
            _targetDirection *= closingSpeed; // reduce magnitude = slow down
        }
    }

    /// <summary>
    /// Triggers the arrival event and resets internal movement tracking.
    /// </summary>
    public void Arrive()
    {
        NavigationAreaPolicyKey? areaPolicy = _currentQuery?.AreaPolicy;
        StopMove();
        // An explicit Arrive can start another trek synchronously through OnStopMove.
        if (ShouldMove)
            return;
        _pendingCommittedAreaPolicy = areaPolicy;

        _distanceToTarget = Fixed64.Zero;
        _isAtDestination = true;
        _targetDirection = Vector3d.Zero;

        _events?.OnArrive?.Invoke();
    }

    /// <summary>
    /// Resets the movement and pathfinding logic, halting the agent.
    /// </summary>
    public virtual void StopMove()
    {
        bool wasMoving = _shouldMove;
        _pendingCommittedAreaPolicy = null;
        _navigator?.NotifySteeringSessionEnded();
        ReleaseNavigationGuidance();
        _targetDirection = Vector3d.Zero;
        ReleaseActor();
        // Manual input stops steering every frame. Avoid zeroing an already empty PathQuery.
        if (_currentQuery.HasValue)
            _currentQuery = null;
        _requestedDestination = Vector3d.Zero;
        _destination = Vector3d.Zero;
        _shouldMove = false;
        _shouldRequestPathThisFrame = false;
        if (_acquisitionState != null)
        {
            _acquisitionState.DeferAcquisition = false;
            _acquisitionState.GraphOnlyRetry = false;
        }
        _hasLineOfSightPath = false;
        ClearPhasedPathRecheckSchedule();
        ReleaseGroup();
        if (!wasMoving)
            return;

        _autoStopFrameCount = 0;
        _stuckFrameCount = 0;
        _stoppedFrameCount = 0;

        _events?.OnStopMove?.Invoke();
    }

    #endregion
}
