//=======================================================================
// TrailblazerGuideService.TopDown.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <content>Acquires top-down routes immediately or through the shared scheduler.</content>
public sealed partial class TrailblazerGuideService
{
    /// <summary>Acquires a retained route between canonical centers on published top-down maps.</summary>
    /// <remarks>
    /// A* and Flow use swept-circle legs and retain the selected center sequence in the shared A* route-guide
    /// lease and byte limits. A positive arrival radius allows reachable centers within the inclusive range
    /// of the destination center on its map. Null and zero require the destination center itself.
    /// Dispose each successful lease. A graph publication or raw world change invalidates it.
    /// </remarks>
    public NavigationGuideStatus RequestTopDownGuide(NavigationCellAddress start, NavigationCellAddress end, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationTopDownGuideLease guide, Fixed64? arrivalRadius = null)
        => RequestTopDownGuide(start, end, radius, areaPolicy, medium, capabilities, algorithm, budget, out guide,
            allowTransitions: false, arrivalRadius: arrivalRadius);

    /// <summary>Acquires a retained top-down route with optional authored semantic actions.</summary>
    /// <remarks>
    /// Enabled actions hold the cursor at their canonical source until the host completes their exact lease token.
    /// A positive arrival radius allows reachable centers within the inclusive range of the destination center on its map.
    /// </remarks>
    public NavigationGuideStatus RequestTopDownGuide(NavigationCellAddress start, NavigationCellAddress end, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationTopDownGuideLease guide, bool allowTransitions,
        Fixed64? arrivalRadius = null)
    {
        TrailblazerPathingService pathing = _context.Pathing;
        return pathing.RunTopDownRoute(start, end, radius, areaPolicy, medium, capabilities, algorithm, budget,
            default, out _, out _, pathing.NavigationAStarAdmissionGate.PayloadCache, out guide, allowTransitions, arrivalRadius);
    }

    /// <summary>Acquires a top-down guide with explicit start and destination media.</summary>
    /// <remarks>
    /// Each step uses the cell center and sweeps the profile circle in its own medium.
    /// Only enabled authored actions may change medium, within the profile's allowed media.
    /// An arrival radius admits reachable anchors in the destination medium on the destination map.
    /// Dispose each successful lease.
    /// </remarks>
    public NavigationGuideStatus RequestTopDownGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, TraversalMedium startMedium,
        TraversalMedium endMedium, PathAlgorithm algorithm, NavigationWorkBudget budget,
        out NavigationTopDownGuideLease guide, bool allowTransitions = false, Fixed64? arrivalRadius = null)
    {
        var status = RequestPlanarGuide(start, end, profile, areaPolicy, NavigationMode2D.TopDown,
            startMedium, endMedium, profile.AllowedMedia, algorithm, budget, out var lease, out _,
            allowTransitions, arrivalRadius);
        guide = new NavigationTopDownGuideLease(lease);
        return status;
    }

    /// <summary>Schedules a retained top-down route between canonical cell centers.</summary>
    /// <remarks>
    /// Pending returns an owned request. The shared FIFO admits both endpoints and advances search within
    /// context frame allowances. Contiguous compatible requests share a build with independently admitted endpoints
    /// and lease cursors. For an exact destination, Flow can resume the reverse search for another start.
    /// Each request needs its full route budget. A positive arrival radius allows reachable centers within the inclusive range of the
    /// destination center on its map. Null and zero require the destination center itself. Dispose the request
    /// or take its result once.
    /// </remarks>
    public NavigationGuideStatus ScheduleTopDownGuide(NavigationCellAddress start, NavigationCellAddress end,
        Fixed64 radius, NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities,
        PathAlgorithm algorithm, NavigationWorkBudget budget, out NavigationTopDownGuideRequest? request,
        bool allowTransitions = false, Fixed64? arrivalRadius = null)
    {
        EnsureUsable();
        request = null;
        var status = NavigationPlanarRouteRequest.TryCreate(start, end, radius, areaPolicy, medium, capabilities, algorithm,
            budget, allowTransitions, out var query, arrivalRadius);
        if (status != NavigationGuideStatus.Success)
            return status;
        NavigationAdmissionAttempt direct = default;
        status = _scheduler.SchedulePlanar(query, algorithm, out var queued, default, ref direct);
        request = (NavigationTopDownGuideRequest?)queued;
        return status;
    }

    /// <summary>Schedules a top-down guide with explicit start and destination media.</summary>
    /// <remarks>
    /// Each step uses the cell center and sweeps the profile circle in its own medium.
    /// Only enabled authored actions may change medium, within the profile's allowed media.
    /// An arrival radius admits reachable anchors in the destination medium on the destination map.
    /// Dispose the pending request or take its result once.
    /// </remarks>
    public NavigationGuideStatus ScheduleTopDownGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, TraversalMedium startMedium,
        TraversalMedium endMedium, PathAlgorithm algorithm, NavigationWorkBudget budget,
        out NavigationTopDownGuideRequest? request, bool allowTransitions = false, Fixed64? arrivalRadius = null)
    {
        var status = SchedulePlanarGuide(start, end, profile, areaPolicy, NavigationMode2D.TopDown,
            startMedium, endMedium, profile.AllowedMedia, algorithm, budget, out var queued,
            allowTransitions, arrivalRadius);
        request = (NavigationTopDownGuideRequest?)queued;
        return status;
    }
}
