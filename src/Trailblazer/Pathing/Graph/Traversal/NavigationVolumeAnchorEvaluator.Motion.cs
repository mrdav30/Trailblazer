//=======================================================================
// NavigationVolumeAnchorEvaluator.Motion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Proves short movements on open rectangular ground before requesting an exact union.</content>
internal readonly partial struct NavigationVolumeAnchorEvaluator
{
    internal bool CoversInterior(Vector3d start, Vector3d end, NavigationWorkMeter meter, string? preferredMapId,
        NavigationRayMappingMemo? memo, ulong worldSequence)
    {
        // A route may have crossed a seam since admission. The start map is
        // only a hint. Never scan every published map to prove a short step.
        int ordinal = _graph.MapCount == 1 ? 0
            : preferredMapId == null ? -1 : _graph.FindMapOrdinal(preferredMapId);
        if (ordinal < 0)
            return false;
        var map = _graph.GetInstance(ordinal);
        var binding = map.Map.GridBinding.Key;
        if (!map.Map.IsSpatial || binding.TopologyKind != GridTopologyKind.RectangularPrism
            || !meter.TryConsumeLookupProbes(1) || !_world.TryGetGrid(map.GridIdentity.GridIndex, out var grid))
            return false;

        // Physical prism bounds run half a cell on either side of the center.
        // The index is only a hint. Check both endpoints against the exact prism.
        var size = binding.TopologyMetrics;
        var half = new Vector3d(size.CellWidth, size.LayerHeight, size.CellLength) * Fixed64.Half;
        var middle = Vector3d.Midpoint(start, end);
        // Saturate the hint before adding half a cell at the last grid center.
        var hint = Vector3d.Max(grid!.BoundsMin, Vector3d.Min(middle, grid.BoundsMax - half) + half);
        bool indexed = grid.TryGetVoxelIndex(hint, out var index);
        System.Diagnostics.Debug.Assert(indexed, "The hint lies within the active grid bounds.");
        if (!TryGetFloor(map, ordinal, index, memo, out var source, out var prism, out int visibilityProbes)
            || start.Y != prism.VerticalMin || end.Y != prism.VerticalMin || _profile.Shape.Height > size.LayerHeight)
            return false;
        // After a seam the clamped index can be far behind the actor. Do not
        // spend visibility probes there unless the prism actually fits.
        return meter.TryConsumeGuidePrismChecks(1)
            && CanBoundShoulders(prism, start, end, crossesPortal: false)
            && IsFloorVisible(map, index, meter, memo, worldSequence, visibilityProbes)
            && CoversShoulders(source, prism, start, end, meter, _workspace.Dependencies)
            && meter.TryConsumeTraceIntervals(1);
    }

    private bool IsFloorVisible(NavigationMapInstance map, VoxelIndex index, NavigationWorkMeter meter,
        NavigationRayMappingMemo? memo, ulong worldSequence, int probes)
    {
        // The mapping version fixes this grid's stamp. Only reuse when it also dates
        // the whole world: another registration can mask a cell without editing this grid.
        // RunRay rechecks the captured sequence and publication after the body sweep.
        if (memo == null || worldSequence != map.GridLastChangeSequence
            || _world.SpawnToken != map.GridIdentity.WorldSpawnToken)
            return EvaluateSurfaceVisibility(map, index, meter) == NavigationVolumeAnchorStatus.Success;

        // On a short budget GridForge must still charge its partial work before fallback.
        if (probes != 0 && meter.TryConsumeLookupProbes(probes))
            return true;

        int before = meter.LookupProbes;
        if (EvaluateSurfaceVisibility(map, index, meter) != NavigationVolumeAnchorStatus.Success)
            return false;
        memo.RememberVisibility(index, meter.LookupProbes - before);
        return true;
    }

    private bool TryGetFloor(NavigationMapInstance map, int ordinal, VoxelIndex index, NavigationRayMappingMemo? memo,
        out NavigationNodeRef source, out GridCellPrism prism, out int visibilityProbes)
    {
        // A direct ray may have mapped a blocked cell. Always recheck this actor.
        // Only IsFloorVisible can spend a saved visibility charge.
        if (memo != null && memo.TryGet(index, out var snapshot))
        {
            visibilityProbes = snapshot.VisibilityProbes;
            source = snapshot.Node;
            return IsPassable(source, TraversalMedium.Solid, out prism);
        }

        visibilityProbes = 0;
        var address = new NavigationCellAddress(map.MapId, index);
        if (!_graph.TryGetSurfaceComponent(address, TraversalMedium.Solid, out var component, out _)
            || _graph.IsSurfaceComponentClosed(component))
        {
            source = default;
            prism = default;
            return false;
        }
        _graph.TryGetNodeRef(ordinal, index, out source);
        if (!IsPassable(source, TraversalMedium.Solid, out prism))
            return false;

        // IsPassable established physical presence and zero obstacles on this publication.
        memo?.Remember(index, source, component, obstacleCount: 0);
        return true;
    }

    internal NavigationVolumeAnchorStatus EvaluateMotion(NavigationNodeRef source, NavigationNodeRef target,
        Vector3d start, Vector3d end, NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies)
    {
        // The directed ray has already checked this centerline and the live grid generation.
        // An open rectangular patch can also prove the whole shoulder sweep. A missing
        // corner of the box alone says nothing about a round body, so retain the exact trace.
        if (!_world.MayHaveOverlappingRegistrations && CoversMappedLeg(source, target, start, end, meter, dependencies))
            return NavigationVolumeAnchorStatus.Success;
        var result = EvaluateSegment(new NavigationMediumStateRef(source, TraversalMedium.Solid),
            new NavigationMediumStateRef(target, TraversalMedium.Solid), start, end, meter, dependencies, motion: true);
        return result == NavigationVolumeAnchorStatus.Unavailable && source.Equals(target)
            ? CheckSeamShoulder(source, start, end, meter, dependencies)
            : result;
    }

    internal bool CoversMappedLeg(NavigationNodeRef source, NavigationNodeRef target, Vector3d start, Vector3d end,
        NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies)
    {
        if (source.MapOrdinal != target.MapOrdinal)
            return false;
        _graph.TryGetNodeState(source, TraversalMedium.Solid, out _, out var prism);
        return CanBoundShoulders(prism, start, end, !source.Equals(target))
            && CoversShoulders(source, prism, start, end, meter, dependencies);
    }

    private NavigationVolumeAnchorStatus CheckSeamShoulder(NavigationNodeRef source, Vector3d start, Vector3d end,
        NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies)
    {
        // GridForge's union needs a matching lattice. Before or after the center crosses
        // an unequal seam, the shoulder alone can occupy its published opening.
        _graph.TryGetNodeAddress(source, out var address);
        _graph.TryGetNodeState(source, TraversalMedium.Solid, out _, out var prism);
        var metrics = _graph.GetInstance(source.MapOrdinal).Map.GridBinding.Key.TopologyMetrics;
        var shape = _profile.Shape;
        var seams = _graph.AutomaticSeams.GetActiveEndpointEnumerator(address);
        while (seams.MoveNext())
        {
            if (!meter.TryConsumeLookupProbes(1) || meter.IsGuideSampleBridge
                && (!meter.TryConsumeGuidePortalChecks(1) || !meter.TryConsumeGuidePrismChecks(1)))
                return NavigationVolumeAnchorStatus.BudgetExceeded;

            var seam = seams.Current;
            _graph.TryGetNodeRef(seam.Destination, out var neighbor);
            var other = _graph.GetInstance(neighbor.MapOrdinal).Map.GridBinding.Key.TopologyMetrics;
            if (!IsPassable(neighbor, TraversalMedium.Solid, out var adjacent)
                || !CanCertifyRectangularPortal(metrics != other, seam.Portal.FaceKind, prism, adjacent, shape.Radius)
                || !GridCellGeometry.IsNavigationBodySegmentValid(prism, start, end, shape.Radius, shape.Height,
                    default, seam.Portal, GridNavigationBodySegmentEndpointAllowance.None))
                continue;
            if (!dependencies.TryRecordPage(seam.Destination.MapId, neighbor.CellSlot / NavigationSemanticPage.SlotCount))
                return NavigationVolumeAnchorStatus.CapacityExceeded;
            return EvaluatePortalVisibility(address, seam.Destination, meter);
        }
        return NavigationVolumeAnchorStatus.Unavailable;
    }

    private bool CanBoundShoulders(in GridCellPrism prism, Vector3d start, Vector3d end, bool crossesPortal)
    {
        if (prism.TopologyKind != GridTopologyKind.RectangularPrism || _profile.Shape.Radius > prism.PlanarInradius
            || !prism.Contains(start))
            return false;

        if (prism.Contains(end))
            return true;

        // An outward-rounded portal parameter may put the endpoint just inside
        // the next cell. Half a cell of overrun plus at most half a cell of
        // radius still fits the same one-neighbor box.
        var min = prism.GetFootprintVertex(0);
        var max = prism.GetFootprintVertex(2);
        var overrun = FixedMath.Max(FixedMath.Max(min.X - end.X, end.X - max.X),
            FixedMath.Max(min.Y - end.Z, end.Z - max.Y));
        return crossesPortal && end.Y == start.Y && overrun <= prism.PlanarInradius;
    }

    private bool CoversShoulders(NavigationNodeRef source, in GridCellPrism prism, Vector3d start, Vector3d end,
        NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies)
    {
        // GridForge orders rectangular vertices from the minimum corner.
        var min = prism.GetFootprintVertex(0);
        var max = prism.GetFootprintVertex(2);
        var radius = _profile.Shape.Radius;
        var map = _graph.GetInstance(source.MapOrdinal);
        var cell = map.GetSlotIndex(source.CellSlot);
        int left = FixedMath.Min(start.X, end.X) < min.X + radius ? cell.x - 1 : cell.x;
        int right = FixedMath.Max(start.X, end.X) > max.X - radius ? cell.x + 1 : cell.x;
        int back = FixedMath.Min(start.Z, end.Z) < min.Y + radius ? cell.z - 1 : cell.z;
        int front = FixedMath.Max(start.Z, end.Z) > max.Y - radius ? cell.z + 1 : cell.z;
        bool checkVisibility = _world.MayHaveOverlappingRegistrations;
        for (int z = back; z <= front; z++)
            for (int x = left; x <= right; x++)
            {
                if (x == cell.x && z == cell.z)
                    continue;
                var index = new VoxelIndex(x, cell.y, z);
                if (!meter.TryConsumeLookupProbes(1)
                    || !_graph.TryGetNodeRef(source.MapOrdinal, index, out var node)
                    || !IsShoulderPassable(map, index, node.CellSlot)
                    || !dependencies.TryRecordPage(map.MapId, node.CellSlot / NavigationSemanticPage.SlotCount))
                    return false;
                // A higher priority grid can mask just the shoulder, even at a sparse hole.
                if (checkVisibility && EvaluateSurfaceVisibility(map, index, meter)
                    != NavigationVolumeAnchorStatus.Success)
                    return false;
            }
        return true;
    }

    private bool IsShoulderPassable(NavigationMapInstance map, VoxelIndex index, int slot)
    {
        // ValidateGridGeometry checks the extreme prisms of the rectangular lattice.
        // Every valid neighbor fits, so we only need its state and clearance.
        map.TryGetPhysicalState(slot, out bool present, out byte obstacles);
        return present && obstacles == 0
            && !_graph.IsSurfaceAddressClosed(new NavigationCellAddress(map.MapId, index), TraversalMedium.Solid)
            && map.TryGetEffectiveCell(slot, out var cell) && IsPassable(cell, TraversalMedia.Solid);
    }
}
