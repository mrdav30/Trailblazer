//=======================================================================
// TrailblazerGuideService.TopDown.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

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
            startMedium, endMedium, profile.AllowedMedia, algorithm, budget, out var lease,
            allowTransitions, arrivalRadius);
        guide = new NavigationTopDownGuideLease(lease);
        return status;
    }
}
