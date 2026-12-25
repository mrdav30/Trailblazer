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
    internal bool CoversInterior(Vector3d start, Vector3d end, NavigationWorkMeter meter)
    {
        // This proof never crosses a centerline portal. Pin the same spatial
        // generation a trace would see and defer all ambiguous picks to it.
        if (_graph.MapCount != 1 || _world.MayHaveOverlappingRegistrations)
            return false;
        var map = _graph.GetInstance(0);
        var binding = map.Map.GridBinding.Key;
        if (!map.Map.IsSpatial || binding.TopologyKind != GridTopologyKind.RectangularPrism
            || !meter.TryConsumeLookupProbes(1) || !_world.TryGetGrid(map.GridIdentity.GridIndex, out var grid))
            return false;

        // Physical prism bounds run half a cell on either side of the center.
        // The index is only a hint. Check both endpoints against the exact prism.
        var size = binding.TopologyMetrics;
        var half = new Vector3d(size.CellWidth, size.LayerHeight, size.CellLength) * Fixed64.Half;
        var middle = Vector3d.Lerp(start, end, Fixed64.Half);
        // Saturate the hint before adding half a cell at the last grid center.
        var hint = Vector3d.Max(grid!.BoundsMin, Vector3d.Min(middle, grid.BoundsMax - half) + half);
        bool indexed = grid.TryGetVoxelIndex(hint, out var index);
        System.Diagnostics.Debug.Assert(indexed, "The hint lies within the active grid bounds.");
        var address = new NavigationCellAddress(map.MapId, index);
        if (!_graph.TryGetSurfaceComponent(address, TraversalMedium.Solid, out var component, out _)
            || _graph.IsSurfaceComponentClosed(component)
            || EvaluateSurfaceVisibility(address, meter) != NavigationVolumeAnchorStatus.Success)
            return false;

        _graph.TryGetNodeRef(0, index, out var source);
        if (!IsPassable(source, TraversalMedium.Solid, out var prism)
            || start.Y != prism.VerticalMin || end.Y != prism.VerticalMin || _profile.Shape.Height > size.LayerHeight)
            return false;
        return meter.TryConsumeGuidePrismChecks(1)
            && CoversShoulders(source, prism, start, end, meter, _workspace.Dependencies)
            && meter.TryConsumeTraceIntervals(1);
    }

    internal NavigationVolumeAnchorStatus EvaluateMotion(NavigationNodeRef source, NavigationNodeRef target,
        Vector3d start, Vector3d end, NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies)
    {
        // The directed ray has already checked this centerline and the live grid generation.
        // An open rectangular patch can also prove the whole shoulder sweep. A missing
        // corner of the box alone says nothing about a round body, so retain the exact trace.
        if (!_world.MayHaveOverlappingRegistrations && source.MapOrdinal == target.MapOrdinal)
        {
            _graph.TryGetNodeState(source, TraversalMedium.Solid, out _, out var prism);
            if (CoversShoulders(source, prism, start, end, meter, dependencies, !source.Equals(target)))
                return NavigationVolumeAnchorStatus.Success;
        }
        var result = EvaluateSegment(new NavigationMediumStateRef(source, TraversalMedium.Solid),
            new NavigationMediumStateRef(target, TraversalMedium.Solid), start, end, meter, dependencies, motion: true);
        return result == NavigationVolumeAnchorStatus.Unavailable && source.Equals(target)
            ? CheckSeamShoulder(source, start, end, meter, dependencies)
            : result;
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

    private bool CoversShoulders(NavigationNodeRef source, in GridCellPrism prism, Vector3d start, Vector3d end,
        NavigationWorkMeter meter, NavigationDependencyWorkspace dependencies, bool crossesPortal = false)
    {
        var radius = _profile.Shape.Radius;
        if (prism.TopologyKind != GridTopologyKind.RectangularPrism || radius > prism.PlanarInradius
            || !prism.Contains(start))
            return false;

        // GridForge orders rectangular vertices from the minimum corner. Each
        // shoulder extends at most one neighbor beyond the center's prism.
        var min = prism.GetFootprintVertex(0);
        var max = prism.GetFootprintVertex(2);
        // An outward-rounded portal parameter may put the endpoint just inside
        // the next cell. Keep the exact endpoint. Half a cell of overrun plus
        // at most half a cell of radius still fits the same one-neighbor box.
        if (!prism.Contains(end))
        {
            var overrun = FixedMath.Max(FixedMath.Max(min.X - end.X, end.X - max.X),
                FixedMath.Max(min.Y - end.Z, end.Z - max.Y));
            if (!crossesPortal || end.Y != start.Y || overrun > prism.PlanarInradius)
                return false;
        }
        var map = _graph.GetInstance(source.MapOrdinal);
        var cell = map.GetSlotIndex(source.CellSlot);
        int left = FixedMath.Min(start.X, end.X) < min.X + radius ? cell.x - 1 : cell.x;
        int right = FixedMath.Max(start.X, end.X) > max.X - radius ? cell.x + 1 : cell.x;
        int back = FixedMath.Min(start.Z, end.Z) < min.Y + radius ? cell.z - 1 : cell.z;
        int front = FixedMath.Max(start.Z, end.Z) > max.Y - radius ? cell.z + 1 : cell.z;
        for (int z = back; z <= front; z++)
            for (int x = left; x <= right; x++)
            {
                if (x == cell.x && z == cell.z)
                    continue;
                if (!meter.TryConsumeLookupProbes(1)
                    || !_graph.TryGetNodeRef(source.MapOrdinal, new VoxelIndex(x, cell.y, z), out var node)
                    || !IsPassable(node, TraversalMedium.Solid)
                    || !dependencies.TryRecordPage(map.MapId, node.CellSlot / NavigationSemanticPage.SlotCount))
                    return false;
            }
        return true;
    }
}
