//=======================================================================
// NavSteering.Frame.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Samples guidance and combines the current steering inputs into a heading.</content>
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

    private Vector3d FinalizeHeadingFrame()
    {
        _autoStopFrameCount--;
        if (!_pathRecheckPhase.HasValue)
            _pathCheckCooldown--;

        _events?.OnStartTraversal?.Invoke(TargetDirection);
        return TargetDirection;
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
}
