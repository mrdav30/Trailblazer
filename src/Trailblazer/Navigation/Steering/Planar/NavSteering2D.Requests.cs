//=======================================================================
// NavSteering2D.Requests.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Admits a replacement trek and installs its destination and group intent.</content>
public sealed partial class NavSteering2D
{
    /// <summary>Replaces guidance and optionally joins a movement group or admits authored actions.</summary>
    /// <remarks>
    /// The destination defaults to the current medium. Changing medium requires an authored action and allowTransitions.
    /// The supplied budget bounds acquisition and each separate guided movement proof.
    /// A first Scheduled order can wait for capacity. Keep stepping without resubmitting it.
    /// After a live edit, accepted Solid travel can resume inside the first ordinary
    /// segment of a fresh guide on the same map.
    /// A positive arrival radius allows reachable centers within the inclusive range of the requested
    /// destination center on its map. The accepted pose can complete the final proved leg within that range.
    /// </remarks>
    /// <returns>Success or scheduled Pending accepts a replacement. A refusal leaves existing guidance intact.</returns>
    public NavigationGuideStatus ApplyGuidedTrekRequest(NavigationCellAddress destination, NavigationAreaPolicyKey policy,
        PathAlgorithm algorithm, NavigationWorkBudget budget, int groupId = -1, bool allowTransitions = false,
        Fixed64? arrivalRadius = null, TraversalMedium? destinationMedium = null)
    {
        EnsureIdle();
        return RequestTopDown(destination, policy, algorithm, budget, groupId, allowTransitions, arrivalRadius, destinationMedium);
    }

    internal NavigationGuideStatus RequestTopDown(NavigationCellAddress destination, NavigationAreaPolicyKey policy,
        PathAlgorithm algorithm, NavigationWorkBudget budget, int groupId, bool allowTransitions,
        Fixed64? arrivalRadius, TraversalMedium? destinationMedium)
    {
        if (_binding.Mode != NavigationMode2D.TopDown || !CanRequestMedium(destinationMedium, allowTransitions))
            return NavigationGuideStatus.InvalidProfile;
        policy.Validate(nameof(policy));
        ChronicleGuard.ThrowIfArgumentOutOfRange(groupId < -1, groupId, nameof(groupId));
        return BeginTrek(default, destination, policy, algorithm, budget, groupId, allowTransitions,
            arrivalRadius, destinationMedium);
    }

    private NavigationGuideStatus BeginTrek(NavigationCellAddress source, NavigationCellAddress destination,
        NavigationAreaPolicyKey policy, PathAlgorithm algorithm, NavigationWorkBudget budget, int groupId,
        bool allowTransitions, Fixed64? arrivalRadius, TraversalMedium? destinationMedium)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(arrivalRadius < Fixed64.Zero, actualValue: null, nameof(arrivalRadius));
        var candidate = new PlanarTrek
        {
            Source = source,
            Destination = destination,
            DestinationMedium = destinationMedium ?? _actor.Medium,
            Policy = policy,
            Budget = budget,
            ArrivalRadius = arrivalRadius.GetValueOrDefault(),
            Algorithm = algorithm,
            MovementGroupId = destination.MapId == null ? -1 : groupId,
            AllowTransitions = allowTransitions
        };
        // Resolve the slot once before admission. Acquiring the common goal first
        // would make the actor discard that guide on its first formation step.
        var target = UpdateGroup(candidate, preview: true);
        bool formation = TryResolveFormation(candidate, target, out var goal);
        return Acquire(ref candidate, goal, initial: true, formation);
    }

    private void InstallTrek(in PlanarTrek trek)
    {
        _trek = trek;
        _hasIntent = true;
        _routeGoal = trek.Destination;
    }
}
