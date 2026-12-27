//=======================================================================
// NavigationPlanarWork.Controller.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Resolves accepted controller centers within the bound plane.</content>
internal sealed partial class NavigationPlanarWork
{
    internal NavigationGuideStatus FindControllerCell(GridWorld world, NavigationWorldGraph graph,
        NavigationPlanarBinding plane, Vector2d center, NavigationWorkMeter meter,
        out NavigationMapInstance map, out VoxelGrid? grid, out Voxel? voxel, string? preferredMapId = null,
        bool requireAuthoredCell = false)
    {
        grid = null;
        voxel = null;
        int preferred = preferredMapId == null ? -1 : graph.FindMapOrdinal(preferredMapId);
        int next = preferred < 0 ? 0 : -1;
        NavigationGuideStatus status;
        while ((status = AdvanceControllerLayer(graph, plane, meter, preferred, ref next, out map, out var layer))
            == NavigationGuideStatus.Success)
        {
            status = FindContainingCell(world, graph, map, layer, center, meter, out grid, out voxel, requireAuthoredCell);
            if (status != NavigationGuideStatus.NoPath)
                return status;
        }
        return status;
    }

    internal NavigationGuideStatus ValidateMotion(GridWorld world, NavigationWorldGraph graph,
        NavigationMapInstance map, NavigationPlanarBinding binding, Vector2d start, Vector2d end, Fixed64 radius,
        TraversalMedia medium, TraversalCapability capabilities, NavigationAreaPolicy policy, NavigationWorkMeter meter,
        (string? Start, string? End) preferredMaps, Fixed64 axisLength, Vector2d? waypoint)
    {
        if (!meter.TryConsumeEvaluatedEdges(1))
            return NavigationGuideStatus.BudgetExceeded;
        NavigationGuideStatus status = FindControllerCell(world, graph, binding, start, meter, out _, out _, out var source,
            preferredMaps.Start);
        if (status != NavigationGuideStatus.Success)
            return status;
        status = FindControllerCell(world, graph, binding, end, meter, out _, out _, out var target, preferredMaps.End);
        if (status != NavigationGuideStatus.Success)
            return status;
        status = TraceBoundMotion(world, graph, map, binding, source!.WorldIndex, target!.WorldIndex,
            start, end, radius, axisLength, medium, capabilities, policy, meter);
        if (status != NavigationGuideStatus.Success || !waypoint.HasValue)
            return status;

        // A dodge can clear a corner but strand the actor on the wrong side. Prove the
        // return to the selected waypoint with the same snapshot, bend cell and meter.
        if (!meter.TryConsumeEvaluatedEdges(1))
            return NavigationGuideStatus.BudgetExceeded;
        status = FindControllerCell(world, graph, binding, waypoint.Value, meter, out _, out _, out var goal, preferredMaps.End);
        if (status != NavigationGuideStatus.Success)
            return status;
        var point = new Vector3d(end.X, binding.EmbeddingY, end.Y);
        status = BindLayers(world, graph, map, binding, point, meter, out int layerCount);
        if (status != NavigationGuideStatus.Success)
            return status;

        // Only this second leg can use the preceding sweep. Finding the waypoint
        // and rebinding the layers leave its evidence intact in this workspace.
        var cleared = _workspace.BodyTraceCells.AsReadOnlySpan();
        if (layerCount == 1 && binding.Mode == NavigationMode2D.TopDown
            && CoversReturn(map, cleared, end, waypoint.Value, radius, meter))
        {
            meter.TryConsumeLookupProbes(1);
            meter.TryConsumeCoveredVoxelIntervals(cleared.Length);
            return NavigationGuideStatus.Success;
        }
        return TraceBody(world, graph, layerCount, binding, target.WorldIndex, goal!.WorldIndex, end, waypoint.Value,
            radius, axisLength, medium, capabilities, policy, meter, NavigationGuideStatus.NoPath);
    }

    private static bool CoversReturn(NavigationMapInstance map, ReadOnlySpan<GridNavigationBodyTraceCell> cleared,
        Vector2d bend, Vector2d goal, Fixed64 radius, NavigationWorkMeter meter)
    {
        var grid = map.Map.GridBinding;
        var size = grid.Configuration.TopologyMetrics;
        // Let the tracer handle partial debits. GridForge requires exact half
        // widths and lengths when it constructs a rectangular prism.
        if (cleared.Length > 4 || meter.RemainingLookupProbes == 0 || meter.RemainingCoveredVoxelIntervals < cleared.Length
            || grid.Configuration.TopologyKind != GridTopologyKind.RectangularPrism)
            return false;

        // One layer gives distinct cells ordered by X then Z. The whole rectangle
        // must be clear, including both corners of a diagonal neighbor crossing.
        VoxelIndex min = cleared[0].Cell.VoxelIndex, max = min;
        for (int i = 1; i < cleared.Length; i++)
        {
            var index = cleared[i].Cell.VoxelIndex;
            min.z = Math.Min(min.z, index.z);
            max.z = Math.Max(max.z, index.z);
            max.x = index.x;
        }
        int dx = max.x - min.x, dz = max.z - min.z;
        if (Math.Max(dx, dz) > 1 || cleared.Length != (dx + 1) * (dz + 1))
            return false;

        bool hasFirst = grid.TryGetCellPrism(min, out var first);
        bool hasLast = grid.TryGetCellPrism(max, out var last);
        System.Diagnostics.Debug.Assert(hasFirst && hasLast);
        return MatchesClearedSpan(bend.X, goal.X, radius, first.Center.X, last.Center.X, size.CellWidth)
            && MatchesClearedSpan(bend.Y, goal.Y, radius, first.Center.Z, last.Center.Z, size.CellLength);
    }

    private static bool MatchesClearedSpan(Fixed64 start, Fixed64 end, Fixed64 radius,
        Fixed64 first, Fixed64 last, Fixed64 size)
    {
        // Both extremes must fall strictly inside the outer cells. This proves
        // containment and the exact candidate charge. Tangency can add a candidate.
        var half = size * Fixed64.Half;
        var min = FixedMath.Min(start, end) - radius;
        var max = FixedMath.Max(start, end) + radius;
        return FixedMath.Abs(min - first) < half & FixedMath.Abs(max - last) < half;
    }

    internal NavigationGuideStatus TraceBoundMotion(GridWorld world, NavigationWorldGraph graph,
        NavigationMapInstance map, NavigationPlanarBinding binding, WorldVoxelIndex source, WorldVoxelIndex target,
        Vector2d start, Vector2d end, Fixed64 radius, Fixed64 axisLength, TraversalMedia medium,
        TraversalCapability capabilities, NavigationAreaPolicy? policy, NavigationWorkMeter meter,
        in (NavigationMapInstance Owner, NavigationAgentProfile2D Profile, Vector2d? Witness,
            NavigationWorkBudget WitnessBudget)? replacement = null)
    {
        var point = new Vector3d(start.X, binding.EmbeddingY, start.Y);
        var status = BindLayers(world, graph, map, binding, point, meter, out int layerCount);
        return status == NavigationGuideStatus.Success
            ? TraceBody(world, graph, layerCount, binding, source, target, start, end, radius, axisLength, medium,
                capabilities, policy, meter, NavigationGuideStatus.NoPath, replacement)
            : status;
    }

    internal NavigationGuideStatus ResolveControllerStart(GridWorld world, NavigationWorldGraph graph,
        NavigationPlanarBinding plane, Vector2d center, Fixed64 radius, TraversalMedia medium,
        TraversalCapability capabilities, NavigationAreaPolicy policy, NavigationWorkMeter meter,
        out NavigationCellAddress address, string preferredMapId, Fixed64 axisLength)
    {
        address = default;
        int preferred = graph.FindMapOrdinal(preferredMapId);
        int next = preferred < 0 ? 0 : -1;
        int layerCount = 0;
        var point = new Vector3d(center.X, plane.EmbeddingY, center.Y);
        NavigationGuideStatus status;
        while ((status = AdvanceControllerLayer(graph, plane, meter, preferred, ref next, out var map, out var layer))
            == NavigationGuideStatus.Success)
        {
            var cursorStatus = GridCoveredAddressCursorStatus.More;
            // Only the selected map's local address cursor changes between candidates.
            status = layerCount == 0
                ? BindLayers(world, graph, map, layer, point, meter, out layerCount)
                : BeginContainingCells(world, graph, map, point, meter, out cursorStatus);
            if (status != NavigationGuideStatus.Success)
                return status;
            status = ResolveContainingCells(world, graph, map, layer, point, center, radius, medium, capabilities,
                policy, meter, layerCount, cursorStatus, out address, axisLength);
            if (status != NavigationGuideStatus.InvalidStart)
                return status;
        }
        return status == NavigationGuideStatus.NoPath ? NavigationGuideStatus.InvalidStart : status;
    }

    private static NavigationGuideStatus AdvanceControllerLayer(NavigationWorldGraph graph, NavigationPlanarBinding plane,
        NavigationWorkMeter meter, int preferred, ref int next, out NavigationMapInstance map, out NavigationPlanarBinding layer)
    {
        layer = default;
        while (next < graph.MapCount)
        {
            int ordinal = next++;
            if (ordinal == preferred)
                continue;
            if (!meter.TryConsumeLookupProbes(1))
            {
                map = null!;
                return NavigationGuideStatus.BudgetExceeded;
            }
            map = graph.GetInstance(ordinal < 0 ? preferred : ordinal);
            if (TryGetControllerLayer(map, plane, out layer))
                return NavigationGuideStatus.Success;
        }
        map = null!;
        return NavigationGuideStatus.NoPath;
    }

    internal static bool TryGetControllerLayer(NavigationMapInstance map, NavigationPlanarBinding plane,
        out NavigationPlanarBinding layer)
    {
        if (map.IsMaterialized && map.Map.PlanarBinding is NavigationPlanarBinding binding
            && binding.Mode == plane.Mode && binding.EmbeddingY == plane.EmbeddingY)
        {
            layer = binding;
            return true;
        }
        layer = default;
        return false;
    }
}
