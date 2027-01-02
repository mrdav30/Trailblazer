//=======================================================================
// NavSteering.Steps.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Selects the next heading and tests waypoint and goal progress.</content>
public partial class NavSteering
{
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
}
