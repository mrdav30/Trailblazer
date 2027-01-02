//=======================================================================
// TrailblazerGuideService.SideView.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <content>Acquires side-view guides over support and free media.</content>
public sealed partial class TrailblazerGuideService
{
    /// <summary>Acquires an ordinary Solid side-view guide between two authored support anchors.</summary>
    /// <remarks>
    /// A* and Flow prove directed swept-capsule legs. Steps retain their lift or descent waypoint.
    /// The guide uses the shared A* payload lease and byte limits. A graph publication or raw world
    /// change invalidates it. A positive arrival radius allows reachable support anchors within the inclusive range
    /// on the destination map, centered at the destination support anchor or the cell center when unauthored.
    /// Null and zero require the exact destination anchor. Dispose each successful lease.
    /// </remarks>
    public NavigationGuideStatus RequestSideViewGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationSideViewGuideLease guide, Fixed64? arrivalRadius = null) =>
        RequestSideViewGuide(start, end, profile, areaPolicy, algorithm, budget, out guide, allowTransitions: false,
            arrivalRadius: arrivalRadius);

    /// <summary>Acquires a Solid side-view guide with optional authored actions between supported anchors.</summary>
    /// <remarks>
    /// The host owns the action trajectory and completes the exact held token after accepting the landing.
    /// A positive arrival radius affects only the final destination.
    /// </remarks>
    public NavigationGuideStatus RequestSideViewGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationSideViewGuideLease guide, bool allowTransitions,
        Fixed64? arrivalRadius = null)
    {
        var status = RequestPlanarGuide(start, end, profile, areaPolicy, NavigationMode2D.SideView,
            TraversalMedium.Solid, TraversalMedium.Solid, TraversalMedia.Solid, algorithm, budget, out var lease, out _,
            allowTransitions, arrivalRadius);
        guide = new NavigationSideViewGuideLease(lease);
        return status;
    }

    /// <summary>Acquires a side-view guide with explicit start and destination media.</summary>
    /// <remarks>
    /// Solid uses support anchors. Gas and Liquid use cell centers and sweep the full upright capsule.
    /// Only enabled authored actions may change medium, within the profile's allowed media.
    /// An arrival radius admits reachable anchors in the destination medium on the destination map.
    /// Dispose each successful lease.
    /// </remarks>
    public NavigationGuideStatus RequestSideViewGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, TraversalMedium startMedium,
        TraversalMedium endMedium, PathAlgorithm algorithm, NavigationWorkBudget budget,
        out NavigationSideViewGuideLease guide, bool allowTransitions = false, Fixed64? arrivalRadius = null)
    {
        var status = RequestPlanarGuide(start, end, profile, areaPolicy, NavigationMode2D.SideView,
            startMedium, endMedium, profile.AllowedMedia, algorithm, budget, out var lease, out _,
            allowTransitions, arrivalRadius);
        guide = new NavigationSideViewGuideLease(lease);
        return status;
    }

    /// <summary>Schedules an ordinary Solid side-view guide between two authored support anchors.</summary>
    /// <remarks>
    /// Pending returns an owned request. The shared FIFO advances admission, search and waypoint publication
    /// within context frame allowances. Flow can resume a search for another start at the same exact destination.
    /// Each request needs its full route budget. A positive arrival radius allows reachable support anchors within the inclusive
    /// range on the destination map. Dispose the request or take its result once.
    /// </remarks>
    public NavigationGuideStatus ScheduleSideViewGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationSideViewGuideRequest? request, Fixed64? arrivalRadius = null) =>
        ScheduleSideViewGuide(start, end, profile, areaPolicy, algorithm, budget, out request, allowTransitions: false,
            arrivalRadius: arrivalRadius);

    /// <summary>Schedules a Solid side-view guide with optional authored actions between supported anchors.</summary>
    /// <remarks>Allow budget for both anchors of each jump even when Flow resumes another search.
    /// A positive arrival radius affects only the final destination.</remarks>
    public NavigationGuideStatus ScheduleSideViewGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationSideViewGuideRequest? request, bool allowTransitions,
        Fixed64? arrivalRadius = null)
    {
        var status = SchedulePlanarGuide(start, end, profile, areaPolicy, NavigationMode2D.SideView,
            TraversalMedium.Solid, TraversalMedium.Solid, TraversalMedia.Solid, algorithm, budget, out var queued,
            allowTransitions, arrivalRadius);
        request = (NavigationSideViewGuideRequest?)queued;
        return status;
    }

    /// <summary>Schedules a side-view guide with explicit start and destination media.</summary>
    /// <remarks>
    /// Solid uses support anchors. Gas and Liquid use cell centers and sweep the full upright capsule.
    /// Only enabled authored actions may change medium, within the profile's allowed media.
    /// An arrival radius admits reachable anchors in the destination medium on the destination map.
    /// Dispose the pending request or take its result once.
    /// </remarks>
    public NavigationGuideStatus ScheduleSideViewGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, TraversalMedium startMedium,
        TraversalMedium endMedium, PathAlgorithm algorithm, NavigationWorkBudget budget,
        out NavigationSideViewGuideRequest? request, bool allowTransitions = false, Fixed64? arrivalRadius = null)
    {
        var status = SchedulePlanarGuide(start, end, profile, areaPolicy, NavigationMode2D.SideView,
            startMedium, endMedium, profile.AllowedMedia, algorithm, budget, out var queued,
            allowTransitions, arrivalRadius);
        request = (NavigationSideViewGuideRequest?)queued;
        return status;
    }
}
