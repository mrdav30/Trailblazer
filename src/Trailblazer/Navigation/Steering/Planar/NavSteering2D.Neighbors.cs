//=======================================================================
// NavSteering2D.Neighbors.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Discovers registered bodies on the actor's accepted top-down plane.</content>
public sealed partial class NavSteering2D
{
    /// <summary>Finds the nearest top-down body strictly inside a local world-space range of the accepted center.</summary>
    /// <remarks>No route or registration is required to look. Self, coincident centers and nonpositive
    /// body radii are excluded. Equal distances favor the lowest ID in <see cref="Guid.CompareTo(Guid)"/>
    /// order. Use a range whose square fits in Fixed64.
    /// Squared distances at or below Fixed64.Epsilon are treated as coincident.
    /// The returned body is live. Read it before commit.</remarks>
    /// <returns>The nearest eligible neighbor on the current map, or null for side-view,
    /// an unavailable map or no match.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The range is negative.</exception>
    public ISteeringNeighbor2D? FindNearestNeighbor(Fixed64 range)
    {
        EnsureLive();
        ChronicleGuard.ThrowIfArgumentOutOfRange(range < Fixed64.Zero, null, nameof(range));
        var nearest = new NearestNeighbor<ISteeringNeighbor2D>(range);
        ScanNeighbors(range, Fixed64.Zero, ref nearest);
        return nearest.Body;
    }

    private Vector2d ScanNeighbors(Fixed64 range, Fixed64 groupRange, ref NearestNeighbor<ISteeringNeighbor2D> nearest)
    {
        if (range == Fixed64.Zero || _binding.Mode != NavigationMode2D.TopDown)
            return default;

        var graph = _context.Pathing.NavigationGraphStore.Current;
        if (!graph.TryGetMap(CurrentMapId, out var map)
            || !NavigationPlanarWork.TryGetControllerLayer(map, _binding, out var layer)
            || (CurrentMapId == _mapId && layer != _binding))
            return default;

        // An embedding can lie on a shared face. Select the baked layer from its interior.
        map.Map.GridBinding.TryGetCellPrism(new VoxelIndex(0, layer.LayerIndex, 0), out var prism);
        var center = Pose.Center;
        var origin = new Vector3d(center.X, layer.EmbeddingY, center.Y);
        var squaredRange = groupRange * groupRange;
        long scan = groupRange > Fixed64.Zero ? _groupCoordinator!.BeginScan() : 0;
        Fixed64 inverseRange = groupRange > Fixed64.Zero ? Fixed64.One / groupRange : Fixed64.Zero;
        var forces = new LocalSteering(origin);
        using var workspace = NeighborScan<ISteeringNeighbor2D>.Rent();
        var hits = workspace.Hits;
        GridScanManager.Resident.ScanRadiusHitsInto(_context.World, center, range, hits, workspace.Scratch, prism.Center.Y);
        foreach (ref readonly var hit in hits.AsReadOnlySpan())
        {
            var body = hit.Occupant;
            Guid otherId = body.GlobalId;
            if (otherId == GlobalId || body.Radius <= Fixed64.Zero)
                continue;

            Fixed64 distanceSquared = hit.DistanceSquared;
            if (distanceSquared <= Fixed64.Epsilon)
                continue;

            var peer = distanceSquared < squaredRange
                ? _groupCoordinator!.FindNeighbor(_groupSession!, otherId,
                    _groupSession!.Member!.RequestedDestination, _context.FrameCount)
                : null;
            bool closer = nearest.WouldSelect(otherId, distanceSquared);
            if ((peer == null && !closer) || !IsRegistered(hit, map, layer, out Vector3d position))
                continue;

            if (peer != null && peer.LastScan != scan)
            {
                peer.LastScan = scan;
                forces.Add(position, position - origin, distanceSquared, peer.Direction(Horizontal(body.Velocity)),
                    groupRange, inverseRange);
            }

            if (closer)
            {
                nearest.Body = body;
                nearest.DistanceSquared = distanceSquared;
            }
        }
        return forces.Force(origin, BehaviorWeights).ToVector2d();
    }

    private bool IsRegistered(in OccupantHit<ISteeringNeighbor2D> hit,
        NavigationMapInstance map, NavigationPlanarBinding layer, out Vector3d position)
    {
        var body = hit.Occupant;
        position = body.Position;
        if (body.TopDownCell is not NavigationCellAddress cell || cell.MapId != map.MapId
            || cell.Index.y != layer.LayerIndex || position.Y != layer.EmbeddingY
            || !map.Map.GridBinding.TryGetCellPrism(cell.Index, out var prism) || !prism.Contains(position))
            return false;

        var index = NavigationPlanarWork.Pin(map, cell.Index);
        return body is Navigator2D controller
            ? controller.OwnsRegistration(_context.World, index, hit)
            : GridOccupantManager.TryGetOccupancyTicket(_context.World, body, index, out _);
    }
}
