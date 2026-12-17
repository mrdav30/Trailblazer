//=======================================================================
// NavigationPlanarRouteRequest.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using System.Runtime.CompilerServices;

namespace Trailblazer.Pathing;

/// <summary>Identifies a planar route and the traversal permissions shared by its search and scheduler.</summary>
internal readonly struct NavigationPlanarRouteRequest
{
    internal NavigationPlanarRouteRequest(NavigationCellAddress start, NavigationCellAddress end, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities,
        NavigationWorkBudget budget, bool allowTransitions = false, Fixed64? arrivalRadius = null)
        : this(start, end, radius, areaPolicy, medium, medium, NavigationCell.ToMedia(medium), capabilities, budget,
            allowTransitions, arrivalRadius) { }

    private NavigationPlanarRouteRequest(NavigationCellAddress start, NavigationCellAddress end, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalMedium endMedium,
        TraversalMedia allowedMedia, TraversalCapability capabilities, NavigationWorkBudget budget,
        bool allowTransitions, Fixed64? arrivalRadius)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(arrivalRadius < Fixed64.Zero, actualValue: null, nameof(arrivalRadius));
        Start = start;
        End = end;
        Radius = radius;
        AreaPolicy = areaPolicy;
        StartMedium = medium;
        EndMedium = endMedium;
        AllowedMedia = allowedMedia;
        Capabilities = capabilities;
        Budget = budget;
        AllowTransitions = allowTransitions;
        ArrivalRadius = arrivalRadius.GetValueOrDefault();
    }

    internal NavigationCellAddress Start { get; }
    internal NavigationCellAddress End { get; }
    internal Fixed64 Radius { get; }
    internal NavigationAreaPolicyKey AreaPolicy { get; }
    internal TraversalMedium StartMedium { get; }
    internal TraversalMedium EndMedium { get; }
    internal TraversalMedia AllowedMedia { get; }
    internal TraversalCapability Capabilities { get; }
    internal NavigationWorkBudget Budget { get; }
    internal bool AllowTransitions { get; }
    internal Fixed64 ArrivalRadius { get; }

    internal static NavigationGuideStatus TryCreate(NavigationCellAddress start, NavigationCellAddress end, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities, PathAlgorithm algorithm,
        NavigationWorkBudget budget, bool allowTransitions, out NavigationPlanarRouteRequest request,
        Fixed64? arrivalRadius = null)
    {
        var status = Validate(start, end, areaPolicy, algorithm,
            TrailblazerPathingService.IsTopDownProfileValid(radius, NavigationCell.ToMedia(medium), capabilities));
        request = status == NavigationGuideStatus.Success
            ? new NavigationPlanarRouteRequest(start, end, radius, areaPolicy, medium, capabilities, budget,
                allowTransitions, arrivalRadius)
            : default;
        return status;
    }

    internal static NavigationGuideStatus TryCreate(NavigationCellAddress start, NavigationCellAddress end,
        in NavigationAgentProfile2D profile, NavigationAreaPolicyKey areaPolicy, NavigationMode2D mode,
        TraversalMedium startMedium, TraversalMedium endMedium, TraversalMedia allowedMedia, PathAlgorithm algorithm,
        NavigationWorkBudget budget, bool allowTransitions, out NavigationPlanarRouteRequest request,
        Fixed64? arrivalRadius)
    {
        allowedMedia &= profile.AllowedMedia;
        var status = Validate(start, end, areaPolicy, algorithm, profile.Mode == mode
            && (allowedMedia & NavigationCell.ToMedia(startMedium)) != 0
            && (allowedMedia & NavigationCell.ToMedia(endMedium)) != 0);
        request = status == NavigationGuideStatus.Success
            ? new NavigationPlanarRouteRequest(start, end, profile.Radius, areaPolicy, startMedium, endMedium,
                allowedMedia, profile.Capabilities, budget, allowTransitions, arrivalRadius)
            : default;
        return status;
    }

    private static NavigationGuideStatus Validate(NavigationCellAddress start, NavigationCellAddress end,
        NavigationAreaPolicyKey areaPolicy, PathAlgorithm algorithm, bool validProfile)
    {
        areaPolicy.Validate(nameof(areaPolicy));
        if (start.MapId == null)
            return NavigationGuideStatus.InvalidStart;
        if (end.MapId == null)
            return NavigationGuideStatus.InvalidEnd;
        if (!validProfile)
            return NavigationGuideStatus.InvalidProfile;
        return algorithm is PathAlgorithm.AStar or PathAlgorithm.FlowField
            ? NavigationGuideStatus.Success : NavigationGuideStatus.Unsupported;
    }

    internal bool Matches(in NavigationPlanarRouteRequest candidate, bool requireStart) =>
        (!requireStart || Start == candidate.Start) && End == candidate.End && Radius == candidate.Radius
        && AreaPolicy == candidate.AreaPolicy && StartMedium == candidate.StartMedium && EndMedium == candidate.EndMedium
        && Capabilities == candidate.Capabilities && AllowedMedia == candidate.AllowedMedia
        && Budget == candidate.Budget && AllowTransitions == candidate.AllowTransitions
        && ArrivalRadius == candidate.ArrivalRadius;

    internal long GetLogicalRetainedBytes(in NavigationAgentProfile2D sideViewProfile = default) =>
        PathQueryBatchItem.LogicalRetainedBytes
        + Unsafe.SizeOf<NavigationPlanarRouteRequest>() + Unsafe.SizeOf<NavigationGuideLease?>()
        + (sideViewProfile.Mode == NavigationMode2D.SideView ? Unsafe.SizeOf<NavigationAgentProfile2D>() : 0)
        + ((long)Start.MapId.Length + End.MapId.Length + AreaPolicy.PolicyId.Length) * sizeof(char);
}
