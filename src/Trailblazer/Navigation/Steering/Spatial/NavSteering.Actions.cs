//=======================================================================
// NavSteering.Actions.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Holds a transition until the host confirms the landing and traversal medium.</content>
public partial class NavSteering
{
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
}
