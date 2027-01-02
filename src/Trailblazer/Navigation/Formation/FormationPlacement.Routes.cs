//=======================================================================
// FormationPlacement.Routes.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <content>Checks exact stations with the native route services, returning each reader immediately.</content>
public sealed partial class FormationPlacement
{
    /// <summary>Copies the ordered members and cell addresses for an ordinary top-down placement pass.</summary>
    /// <remarks>
    /// Each check resolves the accepted center and checks an exact center-to-center route.
    /// Each operation uses the supplied budget. The final trek must still validate the approach
    /// from the current pose. The station occupies a circle on its published plane.
    /// Supply the shared reservations to skip held space. Claim each result separately after success.
    /// </remarks>
    /// <exception cref="ArgumentException">The batch requires top-down centers and initialized cell addresses.</exception>
    public static FormationPlacement ForTopDown(TrailblazerWorldContext context,
        ReadOnlySpan<FormationMember> members, ReadOnlySpan<NavigationCellAddress> stations,
        PathAlgorithm algorithm, NavigationWorkBudget budget, FormationReservations? reservations = null)
    {
        foreach (var station in stations)
            ChronicleGuard.ThrowIfArgument(station.MapId == null, nameof(stations));

        return new FormationPlacement(context, members, algorithm, budget, reservations, cells: stations.ToArray());
    }

    // Charge the pair even when we can skip its search. A held station
    // must not exhaust the route budget before we try a free one.
    private bool SkipReservedStation(in FormationMember actor, in Vector3d position)
    {
        if (_reservations == null || _reservations.Fits(actor.At(position), out _))
            return false;

        SkipOverlapForEqualBodies();
        return true;
    }

    private NavigationGuideStatus CheckTopDown(in FormationMember actor, NavigationCellAddress end, out Vector3d position)
    {
        position = default;
        // Release the graph before searching, even when only one snapshot is allowed.
        using (var lease = _context.Pathing.TryAcquireNavigationGraph())
        {
            if (lease == null)
                return NavigationGuideStatus.CapacityExceeded;
            if (!NavigationPlanarWork.TryGetMap(lease.Graph, end.MapId, out var map, out var layer))
                return NavigationGuideStatus.NoMap;
            if (!map.Map.GridBinding.TryGetCellPrism(end.Index, out var prism))
                return NavigationGuideStatus.InvalidEnd;
            position = new Vector3d(prism.Center.X, layer.EmbeddingY, prism.Center.Z);
        }

        if (SkipReservedStation(actor, position))
            return NavigationGuideStatus.InvalidEnd;

        var status = _context.Pathing.ResolveTopDownEndpoint(actor.MapId!, actor.Center, actor.Radius,
            actor.Policy, actor.Medium, actor.Capabilities, _budget, out var start);
        if (status != NavigationGuideStatus.Success)
            return status;

        var request = new NavigationPlanarRouteRequest(start, end, actor.Radius, actor.Policy,
            actor.Medium, actor.Capabilities, _budget);
        return _context.Pathing.FindPlanarRoute(request, _algorithm, default, out _, out _, null, out _,
            proofOnly: true);
    }

    /// <summary>Copies ordered members and strict spatial foot endpoints for an ordinary placement pass.</summary>
    /// <remarks>
    /// Only an exact navigable anchor qualifies. A point elsewhere in the same cell is skipped.
    /// The station occupies the vertical column above the foot. Final travel remains a separate order.
    /// Supply the shared reservations to skip held space. Claim each result separately after success.
    /// </remarks>
    /// <exception cref="ArgumentException">The batch requires spatial feet and strict endpoints.</exception>
    public static FormationPlacement ForSpatial(TrailblazerWorldContext context,
        ReadOnlySpan<FormationMember> members, ReadOnlySpan<NavigationEndpoint> stations,
        PathAlgorithm algorithm, NavigationWorkBudget budget, FormationReservations? reservations = null)
    {
        foreach (var station in stations)
            ChronicleGuard.ThrowIfArgument(station.Resolution != EndpointResolutionPolicy.Strict, nameof(stations));

        return new FormationPlacement(context, members, algorithm, budget, reservations, feet: stations.ToArray());
    }

    private NavigationGuideStatus CheckSpatial(in FormationMember actor, NavigationEndpoint station, out Vector3d position)
    {
        position = station.Position;
        if (SkipReservedStation(actor, position))
            return NavigationGuideStatus.InvalidEnd;

        // Strict selects the containing cell. Requiring zero resolution distance
        // also makes its guide anchor coincide with the host's direct target.
        var end = new NavigationEndpoint(station.Position, station.MapId, EndpointResolutionPolicy.NearestNavigable,
            maxResolutionDistance: Fixed64.Zero);
        var traversal = new TraversalIntent(actor.Medium, NavigationCell.ToMedia(actor.Medium));
        var query = new PathQuery(actor.SpatialStart, end, actor.SpatialProfile, actor.Policy, traversal, _algorithm, _budget,
            allowTransitions: false);
        if (_algorithm == PathAlgorithm.AStar)
        {
            var status = _context.Guides.RequestGuide(query, out var guide);
            guide?.Dispose();
            return status;
        }
        var result = _context.Guides.RequestFlowField(query, out var field);
        field?.Dispose();
        return result;
    }
}
