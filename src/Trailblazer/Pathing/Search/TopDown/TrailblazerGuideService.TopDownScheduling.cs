//=======================================================================
// TrailblazerGuideService.TopDownScheduling.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <content>Queues a planar route in the shared acquisition scheduler.</content>
public sealed partial class TrailblazerGuideService
{
    /// <summary>Schedules a retained top-down route between canonical cell centers.</summary>
    /// <remarks>
    /// Pending returns an owned request. The shared FIFO admits both endpoints and advances search within
    /// context frame allowances. Contiguous compatible requests share a build with independently admitted endpoints
    /// and lease cursors. Flow cohorts may share destination intent across origins and promote uncovered origins in
    /// queue order. A positive arrival radius allows reachable centers within the inclusive range of the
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
        status = _scheduler.SchedulePlanar(query, algorithm, out var queued);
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
