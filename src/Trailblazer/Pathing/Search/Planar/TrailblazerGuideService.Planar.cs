//=======================================================================
// TrailblazerGuideService.Planar.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <content>Normalizes profile-based planar guides for immediate and scheduled acquisition.</content>
public sealed partial class TrailblazerGuideService
{
    internal NavigationGuideStatus RequestPlanarGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, NavigationMode2D mode,
        TraversalMedium startMedium, TraversalMedium endMedium, TraversalMedia allowedMedia, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationGuideLease guide, out long blockedBytes, bool allowTransitions,
        Fixed64? arrivalRadius)
    {
        EnsureUsable();
        guide = default;
        blockedBytes = 0;
        var status = NavigationPlanarRouteRequest.TryCreate(start, end, profile, areaPolicy, mode, startMedium,
            endMedium, allowedMedia, algorithm, budget, allowTransitions, out var query, arrivalRadius);
        if (status != NavigationGuideStatus.Success)
            return status;

        var pathing = _context.Pathing;
        status = pathing.FindPlanarRoute(query, algorithm, default, out _, out _,
            pathing.NavigationAStarAdmissionGate.PayloadCache, out var acquired, profile);
        blockedBytes = acquired.BlockedBytes;
        if (acquired.Lease != null)
            guide = new NavigationGuideLease(acquired.Lease);
        return status;
    }

    internal NavigationGuideStatus SchedulePlanarGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, NavigationMode2D mode,
        TraversalMedium startMedium, TraversalMedium endMedium, TraversalMedia allowedMedia, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationGuideRequest? request, bool allowTransitions, Fixed64? arrivalRadius)
    {
        NavigationAdmissionAttempt direct = default;
        return SchedulePlanarGuide(start, end, profile, areaPolicy, mode, startMedium, endMedium, allowedMedia,
            algorithm, budget, out request, allowTransitions, arrivalRadius, ref direct);
    }

    internal NavigationGuideStatus SchedulePlanarGuide(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, NavigationMode2D mode,
        TraversalMedium startMedium, TraversalMedium endMedium, TraversalMedia allowedMedia, PathAlgorithm algorithm,
        NavigationWorkBudget budget, out NavigationGuideRequest? request, bool allowTransitions, Fixed64? arrivalRadius,
        ref NavigationAdmissionAttempt attempt)
    {
        EnsureUsable();
        request = null;
        var status = NavigationPlanarRouteRequest.TryCreate(start, end, profile, areaPolicy, mode, startMedium,
            endMedium, allowedMedia, algorithm, budget, allowTransitions, out var query, arrivalRadius);
        return status == NavigationGuideStatus.Success
            ? _scheduler.SchedulePlanar(query, algorithm, out request, profile, ref attempt)
            : status;
    }
}
