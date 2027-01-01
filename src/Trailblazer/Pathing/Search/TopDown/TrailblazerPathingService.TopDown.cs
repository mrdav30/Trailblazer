//=======================================================================
// TrailblazerPathingService.TopDown.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Resolves top-down placement, controller anchors and ordinary legs against the current publication.</content>
public sealed partial class TrailblazerPathingService
{
    /// <summary>Checks whether a top-down circle fits at the exact center and resolves its cell in the named map.</summary>
    /// <remarks>
    /// Coordinates are world X/Z. The map fixes the selected layer and world Y embedding.
    /// Compatible published layers at that embedding can supply neighboring footprint coverage.
    /// Tangency is allowed. Required cells must be present, open for the requested medium and capabilities,
    /// allowed by the area policy, and have sufficient radius clearance. The result is a snapshot address.
    /// </remarks>
    /// <returns>
    /// Success returns the canonical address. InvalidStart means the center or footprint cannot be admitted.
    /// NoMap means the named map is not a materialized top-down layer. An unavailable policy or changed evidence returns Stale.
    /// </returns>
    /// <exception cref="System.ArgumentException">The map ID or area policy key is invalid.</exception>
    public NavigationGuideStatus ResolveTopDownEndpoint(string mapId, Vector2d center, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities,
        NavigationWorkBudget budget, out NavigationCellAddress address)
    {
        EnsureUsable();
        ChronicleGuard.ThrowIfArgument(string.IsNullOrWhiteSpace(mapId), nameof(mapId));
        return RunTopDownQuery(mapId, null, center, default, radius, areaPolicy, medium, capabilities, budget, out address, out _);
    }

    /// <summary>Validates the swept top-down circle between the centers of two ordinary neighboring cells.</summary>
    /// <remarks>
    /// The addresses must be on materialized top-down layers with the same embedding. Rectangular legs use
    /// cardinal neighbors. Compatible footprints can meet across map boundaries. Exact tangency is allowed.
    /// Every required cell must be physically present and pass the current obstacle, medium, capability,
    /// area, and radius checks. An evaluated leg consumes one edge allowance and bounded lookup and coverage work.
    /// </remarks>
    /// <returns>
    /// Success means the complete leg is clear. NoPath means the leg is unsupported or blocked. InvalidStart and
    /// InvalidEnd identify invalid addresses. NoMap means a named top-down map is unavailable. Stale means the
    /// policy or publication evidence is unavailable or changed.
    /// </returns>
    /// <exception cref="System.ArgumentException">The area policy key is invalid.</exception>
    public NavigationGuideStatus ValidateTopDownLeg(NavigationCellAddress source, NavigationCellAddress destination,
        Fixed64 radius, NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities,
        NavigationWorkBudget budget)
    {
        EnsureUsable();
        if (source.MapId == null)
            return NavigationGuideStatus.InvalidStart;
        if (destination.MapId == null)
            return NavigationGuideStatus.InvalidEnd;
        return RunTopDownQuery(source.MapId, source.Index, default, destination, radius, areaPolicy, medium,
            capabilities, budget, out _, out _);
    }

    /// <summary>Finds an immediate route between cell centers on compatible published top-down maps.</summary>
    /// <remarks>
    /// The caller supplies a buffer for the route, including both endpoints. Success writes the ordered addresses and
    /// exact fixed-point cost. Other outcomes leave the buffer unchanged with zero count and cost. The result describes
    /// one graph snapshot. Both algorithms use ordinary swept-circle legs and charge forward destination entry costs.
    /// A positive arrival radius allows reachable centers within the inclusive range of the destination center on its map.
    /// </remarks>
    public NavigationGuideStatus FindTopDownRoute(NavigationCellAddress start, NavigationCellAddress end, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities, PathAlgorithm algorithm,
        NavigationWorkBudget budget, Span<NavigationCellAddress> route, out int count, out Fixed64 cost,
        Fixed64? arrivalRadius = null)
        => RunTopDownRoute(start, end, radius, areaPolicy, medium, capabilities, algorithm, budget, route,
            out count, out cost, null, out _, arrivalRadius: arrivalRadius);

    internal NavigationGuideStatus RunTopDownRoute(NavigationCellAddress start, NavigationCellAddress end, Fixed64 radius,
        NavigationAreaPolicyKey areaPolicy, TraversalMedium medium, TraversalCapability capabilities, PathAlgorithm algorithm,
        NavigationWorkBudget budget, Span<NavigationCellAddress> route, out int count, out Fixed64 cost,
        NavigationAStarPayloadCache? retention, out NavigationTopDownGuideLease guide, bool allowTransitions = false,
        Fixed64? arrivalRadius = null)
    {
        EnsureUsable();
        count = 0;
        cost = default;
        guide = default;
        var status = NavigationPlanarRouteRequest.TryCreate(start, end, radius, areaPolicy, medium, capabilities, algorithm,
            budget, allowTransitions, out var request, arrivalRadius);
        if (status != NavigationGuideStatus.Success)
            return status;
        status = FindPlanarRoute(request, algorithm, route, out count, out cost, retention, out var acquired);
        if (acquired.Lease != null)
            guide = new NavigationTopDownGuideLease(acquired.Lease);
        return status;
    }

    private NavigationGuideStatus RunTopDownQuery(string mapId, VoxelIndex? sourceIndex, Vector2d center,
        NavigationCellAddress destination, Fixed64 radius, NavigationAreaPolicyKey areaPolicy, TraversalMedium medium,
        TraversalCapability capabilities, NavigationWorkBudget budget, out NavigationCellAddress address, out NavigationWorkBudget retryBudget,
        Vector2d? motionTarget = null, NavigationPlanarBinding? controllerBinding = null,
        (string? Start, string? End) preferredMaps = default, Fixed64 axisLength = default, Vector2d? waypoint = null)
    {
        areaPolicy.Validate(nameof(areaPolicy));
        address = default;
        retryBudget = default;
        TraversalMedia media = NavigationCell.ToMedia(medium);
        if (!IsTopDownProfileValid(radius, media, capabilities))
            return NavigationGuideStatus.InvalidProfile;

        NavigationImmediateRayWorkspace immediate = _immediateRayWorkspace;
        lock (immediate.SyncRoot)
        {
            var world = _context.World;
            var epoch = (world.SpawnToken, world.Version, world.ChangeSequence);
            using NavigationWorldGraphLease? lease = TryAcquireNavigationGraph();
            if (lease == null)
                return NavigationGuideStatus.CapacityExceeded;
            NavigationWorldGraph graph = lease.Graph;
            NavigationMapInstance source;
            NavigationPlanarBinding binding;
            if (controllerBinding is NavigationPlanarBinding plane)
            {
                var reference = ResolveControllerReferenceMap(graph, mapId, plane, preferredMaps.Start, out source, out binding);
                if (reference != NavigationGuideStatus.Success)
                    return reference;
            }
            else if (!NavigationPlanarWork.TryGetMap(graph, mapId, out source, out binding))
                return NavigationGuideStatus.NoMap;
            if (graph.AreAllStructuralComponentsClosed
                || !graph.AreaCatalog.TryGet(areaPolicy, out NavigationAreaPolicy policy))
                return NavigationGuideStatus.Stale;

            NavigationPlanarWork topDown = immediate.RayWork.Workspace.Planar;
            immediate.WorkMeter.Reset(budget);
            NavigationGuideStatus status = motionTarget is Vector2d target
                ? topDown.ValidateMotion(world, graph, source, binding, center, target, radius, media,
                    capabilities, policy, immediate.WorkMeter, preferredMaps, axisLength, waypoint)
                : sourceIndex is VoxelIndex index
                ? topDown.ValidateLeg(world, graph, source, binding, index, destination, radius, media,
                    capabilities, policy, immediate.WorkMeter)
                : controllerBinding.HasValue
                ? topDown.ResolveControllerStart(world, graph, binding, center, radius, media,
                    capabilities, policy, immediate.WorkMeter, out address, preferredMaps.Start!, axisLength)
                : topDown.Resolve(world, graph, source, binding, center, radius, media, capabilities, policy,
                    immediate.WorkMeter, out address);
            status = FinishTopDownQuery(status, graph, _navigationGraph.Current, epoch,
                (world.SpawnToken, world.Version, world.ChangeSequence), ref address);
            if (status == NavigationGuideStatus.NoPath)
            {
                // A blocked bend can be retried along the original leg. Only the remaining
                // motion work survives the workspace lease. No search or staged legs run here.
                var meter = immediate.WorkMeter;
                retryBudget = new NavigationWorkBudget(meter.RemainingLookupProbes, meter.RemainingEndpointCandidates,
                    0, meter.RemainingEvaluatedEdges, 0, 0, 0, 0, meter.RemainingTraceIntervals,
                    meter.RemainingCoveredVoxelIntervals, 0);
            }
            return status;
        }
    }

    internal NavigationGuideStatus ValidatePlanarMotion(string mapId, NavigationPlanarBinding binding, Vector2d start,
        Vector2d end, Fixed64 radius, NavigationAreaPolicyKey policy, TraversalMedium medium,
        TraversalCapability capabilities, NavigationWorkBudget budget, (string? Start, string? End) preferredMaps = default, Fixed64 axisLength = default) =>
        RunTopDownQuery(mapId, null, start, default, radius, policy, medium, capabilities, budget, out _, out _, end, binding,
            preferredMaps, axisLength);

    internal NavigationGuideStatus ValidatePlanarBend(string mapId, NavigationPlanarBinding binding, Vector2d start,
        Vector2d end, Vector2d waypoint, Fixed64 radius, NavigationAreaPolicyKey policy, TraversalMedium medium,
        TraversalCapability capabilities, NavigationWorkBudget budget, (string? Start, string? End) preferredMaps,
        out NavigationWorkBudget retryBudget) =>
        RunTopDownQuery(mapId, null, start, default, radius, policy, medium, capabilities, budget, out _, out retryBudget,
            end, binding, preferredMaps, waypoint: end == waypoint ? null : waypoint);

    internal NavigationGuideStatus ResolvePlanarControllerStart(string mapId, NavigationPlanarBinding binding,
        Vector2d center, Fixed64 radius, NavigationAreaPolicyKey policy, TraversalMedium medium,
        TraversalCapability capabilities, NavigationWorkBudget budget, out NavigationCellAddress address,
        string preferredMapId, Fixed64 axisLength = default) =>
        RunTopDownQuery(mapId, null, center, default, radius, policy, medium, capabilities, budget, out address, out _,
            controllerBinding: binding, preferredMaps: (preferredMapId, null), axisLength: axisLength);

    internal bool TryGetTopDownCenter(NavigationCellAddress address, NavigationPlanarBinding plane, out Vector2d center)
    {
        center = default;
        using var lease = TryAcquireNavigationGraph();
        if (lease == null || address.MapId == null || !lease.Graph.TryGetMap(address.MapId, out var map)
            || !NavigationPlanarWork.TryGetControllerLayer(map, plane, out var layer) || address.Index.y != layer.LayerIndex
            || !map.Map.GridBinding.TryGetCellPrism(address.Index, out var prism))
            return false;
        center = prism.Center.ToVector2d();
        return true;
    }

    internal static bool IsTopDownProfileValid(Fixed64 radius, TraversalMedia media, TraversalCapability capabilities) =>
        radius > Fixed64.Zero && media != TraversalMedia.None && (capabilities & ~NavigationCell.KnownCapabilities) == 0;

    internal static NavigationGuideStatus FinishTopDownQuery(NavigationGuideStatus status,
        NavigationWorldGraph captured, NavigationWorldGraph current,
        (long Spawn, uint Version, ulong Sequence) before, (long Spawn, uint Version, ulong Sequence) after,
        ref NavigationCellAddress address)
    {
        status = ResolvePlanarSnapshotStatus(status, captured, current, before, after);
        if (status == NavigationGuideStatus.Stale)
            address = default;
        return status;
    }

}
