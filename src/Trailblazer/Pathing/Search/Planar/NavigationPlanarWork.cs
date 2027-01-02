//=======================================================================
// NavigationPlanarWork.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using GridForge.Utility;
using SwiftCollections;

namespace Trailblazer.Pathing;

/// <summary>Owns bounded native planar coverage against one published domain.</summary>
internal sealed partial class NavigationPlanarWork
{
    private readonly GridCoveredAddressCursor _cursor;
    private readonly SwiftList<GridPlanarLayer> _layers;
    private readonly NavigationRayWorkspace _workspace;
    private NavigationPlanarEdgeCache? _edges;

    internal NavigationPlanarEdgeCache Edges => _edges ??= new NavigationPlanarEdgeCache();

    internal NavigationPlanarWork(NavigationRayWorkspace workspace)
    {
        _workspace = workspace;
        _cursor = new GridCoveredAddressCursor(workspace.MapCapacity);
        _layers = new SwiftList<GridPlanarLayer>(workspace.MapCapacity);
    }

    internal static bool TryGetMap(NavigationWorldGraph graph, string mapId, out NavigationMapInstance instance,
        out NavigationPlanarBinding binding, NavigationMode2D mode = NavigationMode2D.TopDown)
    {
        if (graph.TryGetMap(mapId, out instance) && instance.IsMaterialized
            && instance.Map.PlanarBinding is NavigationPlanarBinding planar && planar.Mode == mode)
        {
            binding = planar;
            return true;
        }
        binding = default;
        return false;
    }

    private NavigationGuideStatus FindContainingCell(GridWorld world, NavigationWorldGraph graph,
        NavigationMapInstance map, NavigationPlanarBinding binding, Vector2d center, NavigationWorkMeter meter,
        out VoxelGrid? grid, out Voxel? voxel, bool requireAuthoredCell)
    {
        grid = null;
        voxel = null;
        var point = new Vector3d(center.X, binding.EmbeddingY, center.Y);
        NavigationGuideStatus status = BeginContainingCells(world, graph, map, point, meter, out var cursorStatus);
        if (status != NavigationGuideStatus.Success)
            return status;
        while (cursorStatus != GridCoveredAddressCursorStatus.Complete)
        {
            status = ReadContainingCell(world, map, binding, point, meter, ref cursorStatus, out var candidate);
            if (status != NavigationGuideStatus.Success)
                return status;
            if (!meter.TryConsumeLookupProbes(1))
                return NavigationGuideStatus.BudgetExceeded;
            if (requireAuthoredCell && !map.TryGetSlot(candidate, out _))
                continue;
            if (world.TryGetGridAndVoxel(Pin(map, candidate), out grid, out voxel))
                return NavigationGuideStatus.Success;
            if (requireAuthoredCell)
                return NavigationGuideStatus.InvalidStart;
        }
        grid = null;
        return NavigationGuideStatus.NoPath;
    }

    private NavigationGuideStatus BeginContainingCells(GridWorld world, NavigationWorldGraph graph,
        NavigationMapInstance map, Vector3d point, NavigationWorkMeter meter, out GridCoveredAddressCursorStatus cursorStatus)
    {
        graph.TryGetCoveredAddressGeneration(map.MapId, out var generation);
        world.TryBeginCoveredAddresses(_cursor, point, point, 1, map.Map.GridBinding.Key);
        Span<GridCoveredAddressGeneration> input = stackalloc GridCoveredAddressGeneration[1] { generation };
        return AdvanceCoverage(world, input, Span<GridCoveredAddress>.Empty, meter, out cursorStatus, out _);
    }

    private NavigationGuideStatus ReadContainingCell(GridWorld world, NavigationMapInstance map,
        NavigationPlanarBinding binding, Vector3d point, NavigationWorkMeter meter,
        ref GridCoveredAddressCursorStatus cursorStatus, out VoxelIndex index)
    {
        index = default;
        Span<GridCoveredAddress> output = stackalloc GridCoveredAddress[1];
        do
        {
            NavigationGuideStatus status = AdvanceCoverage(world, ReadOnlySpan<GridCoveredAddressGeneration>.Empty, output,
                meter, out cursorStatus, out int count);
            if (status != NavigationGuideStatus.Success)
                return status;
            if (count == 0 || output[0].VoxelIndex.y != binding.LayerIndex)
                continue;
            if (!meter.TryConsumeEndpointCandidates(1))
                return NavigationGuideStatus.BudgetExceeded;
            VoxelIndex candidate = output[0].VoxelIndex;
            map.Map.GridBinding.TryGetCellPrism(candidate, out var prism);
            if (prism.Contains(point))
            {
                index = candidate;
                return NavigationGuideStatus.Success;
            }
        }
        while (cursorStatus != GridCoveredAddressCursorStatus.Complete);
        return NavigationGuideStatus.NoPath;
    }

    internal NavigationGuideStatus BindLayers(GridWorld world, NavigationWorldGraph graph,
        NavigationMapInstance source, NavigationPlanarBinding binding, Vector3d point, NavigationWorkMeter meter,
        out int layerCount)
    {
        NavigationGuideStatus status = CollectLayers(graph, binding, meter);
        layerCount = _layers.Count;
        if (status != NavigationGuideStatus.Success)
            return status;
        world.TryBeginCoveredAddresses(_cursor, point, point, layerCount, source.Map.GridBinding.Key);
        Span<GridCoveredAddressGeneration> input = stackalloc GridCoveredAddressGeneration[1];
        for (int i = 0; i < layerCount; i++)
        {
            input[0] = _layers[i].Generation;
            // Bind all compatible generations to distinguish stale data from unsupported geometry.
            status = AdvanceCoverage(world, input, Span<GridCoveredAddress>.Empty, meter, out _, out _);
            if (status != NavigationGuideStatus.Success)
                return status;
        }
        return NavigationGuideStatus.Success;
    }

    private NavigationGuideStatus AdvanceCoverage(GridWorld world,
        ReadOnlySpan<GridCoveredAddressGeneration> input, Span<GridCoveredAddress> output,
        NavigationWorkMeter meter, out GridCoveredAddressCursorStatus status, out int outputCount)
    {
        status = world.AdvanceCoveredAddresses(_cursor, input, output,
            input.IsEmpty ? 0 : meter.RemainingLookupProbes, input.IsEmpty ? meter.RemainingLookupProbes : 0,
            output.Length, out int lookups, out int addresses, out _, out outputCount);
        int probes = lookups + addresses;
        meter.TryConsumeLookupProbes(probes);
        if (status == GridCoveredAddressCursorStatus.Stale)
            return NavigationGuideStatus.Stale;
        // Binding does not probe addresses and each enumeration call has room for one output.
        return status == GridCoveredAddressCursorStatus.More && probes == 0
            ? NavigationGuideStatus.BudgetExceeded
            : NavigationGuideStatus.Success;
    }

    private NavigationGuideStatus CollectLayers(NavigationWorldGraph graph, NavigationPlanarBinding binding,
        NavigationWorkMeter meter)
    {
        _layers.FastClear();
        for (int i = 0; i < graph.MapCount; i++)
        {
            if (!meter.TryConsumeLookupProbes(1))
                return NavigationGuideStatus.BudgetExceeded;
            if (!graph.TryGetCoveredAddressGeneration(i, out string mapId, out var generation))
                continue;
            graph.TryGetMap(mapId, out NavigationMapInstance instance);
            if (instance.Map.PlanarBinding is not NavigationPlanarBinding candidate
                || candidate.Mode != binding.Mode || candidate.EmbeddingY != binding.EmbeddingY)
            {
                continue;
            }
            if (_layers.Count == _workspace.MapCapacity)
                return NavigationGuideStatus.CapacityExceeded;
            _layers.Add(new GridPlanarLayer(generation, candidate.LayerIndex));
        }
        _layers.SortInPlace(LayerOrder);
        return NavigationGuideStatus.Success;
    }

    private static readonly IComparer<GridPlanarLayer> LayerOrder =
        Comparer<GridPlanarLayer>.Create((left, right) => left.Generation.CompareTo(right.Generation));

    internal static WorldVoxelIndex Pin(NavigationMapInstance instance, VoxelIndex index) =>
        new(instance.GridIdentity.WorldSpawnToken, instance.GridIdentity.GridIndex, instance.GridIdentity.GridSpawnToken, index);

    internal NavigationGuideStatus TraceBody(GridWorld world, NavigationWorldGraph graph,
        int layerCount, NavigationPlanarBinding binding, WorldVoxelIndex source, WorldVoxelIndex target, Vector2d start, Vector2d end,
        Fixed64 radius, Fixed64 axisLength, TraversalMedia medium, TraversalCapability capabilities, NavigationAreaPolicy? policy,
        NavigationWorkMeter meter, NavigationGuideStatus blocked,
        in (NavigationMapInstance Owner, NavigationAgentProfile2D Profile, Vector2d? Witness,
            NavigationWorkBudget WitnessBudget)? replacement = null)
    {
        int gridLimit = Math.Min(_workspace.MapCapacity, meter.RemainingLookupProbes);
        int addressLimit = Math.Min(_workspace.CoveredAddressCapacity, meter.RemainingCoveredVoxelIntervals);
        var cells = _workspace.BodyTraceCells;
        GridNavigationBodyTraceReport report = GridTracer.TracePlanarNavigationBodyInto(world,
            _layers.AsReadOnlySpan().Slice(0, layerCount), binding.EmbeddingY, source, target, start, end, axisLength, radius,
            cells, _workspace.BodyTraceScratch,
            gridLimit, addressLimit, _workspace.CoveredAddressCapacity, meter.RemainingGridCandidateWork);
        meter.TryConsumeLookupProbes(report.GridCandidateCount);
        meter.TryConsumeCoveredVoxelIntervals(report.AddressCandidateCount);
        NavigationVolumeAnchorStatus status = NavigationVolumeAnchorEvaluator.ClassifyTraceStatus(report.Status,
            gridLimit, _workspace.MapCapacity, addressLimit, _workspace.CoveredAddressCapacity);

        if (status == NavigationVolumeAnchorStatus.Success)
        {
            bool sideView = binding.Mode == NavigationMode2D.SideView;
            // Only supported legs prove medium and radius at their anchors. Free travel needs
            // the requested medium and clearance over the whole swept capsule.
            bool supported = sideView && medium == TraversalMedia.Solid;
            TraversalMedia coverageMedium = supported ? TraversalMedia.None : medium;
            Fixed64 coverageRadius = supported ? Fixed64.Zero : radius;
            // Complete traces contain only required cells. The cursor validated their generations before tracing.
            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                graph.TryGetMapId(cell.ConfigurationKey, cell.Cell.GridIndex, cell.Cell.GridSpawnToken, out string mapId);
                graph.TryGetMap(mapId, out NavigationMapInstance instance);
                VoxelIndex index = cell.Cell.VoxelIndex;
                if (instance.TryGetSlot(index, out int slot)
                    && instance.TryGetEffectiveCell(slot, out NavigationCell semantics))
                {
                    instance.TryGetPhysicalState(slot, out bool present, out byte obstacleCount);
                    if ((present & (obstacleCount == 0))
                        && IsPlanarCoveragePassable(semantics, coverageMedium, capabilities, coverageRadius, policy))
                    {
                        if (sideView && instance.Map.TryGetPlanarSupport(index, out var support))
                        {
                            status = support.CheckClearance(start, end, axisLength, radius);
                            if (status != NavigationVolumeAnchorStatus.Success)
                                break;
                            if (replacement is { } placement
                                && !FitsReplacementContact(support, semantics, start, placement.Profile))
                            {
                                status = NavigationVolumeAnchorStatus.Unavailable;
                                break;
                            }
                        }
                        continue;
                    }
                }
                status = NavigationVolumeAnchorStatus.Unavailable;
                break;
            }
        }
        var result = status switch
        {
            NavigationVolumeAnchorStatus.Success => NavigationGuideStatus.Success,
            NavigationVolumeAnchorStatus.Unavailable => blocked,
            NavigationVolumeAnchorStatus.CapacityExceeded => NavigationGuideStatus.CapacityExceeded,
            NavigationVolumeAnchorStatus.CostOverflow => NavigationGuideStatus.CostOverflow,
            _ => NavigationGuideStatus.BudgetExceeded
        };
        if (result == NavigationGuideStatus.Success && replacement is { Witness: Vector2d witness } witnessedPlacement)
        {
            meter.Reset(witnessedPlacement.WitnessBudget);
            result = ValidateReplacementWitness(world, graph, witnessedPlacement.Owner, binding, witness,
                start, witnessedPlacement.Profile, policy, meter);
        }
        // A top-down bend can inspect this sweep until the next GridForge trace
        // or workspace reset. Both clear the buffer before another query uses it.
        return result;
    }

    private static bool IsPlanarCoveragePassable(in NavigationCell cell, TraversalMedia medium,
        TraversalCapability capabilities, Fixed64 radius, NavigationAreaPolicy? policy) => policy != null
        ? TraversalEvaluator.IsCellPassable(cell, medium, capabilities, radius, policy, out _)
        : (cell.Media & medium) == medium & (cell.RequiredCapabilities & capabilities) == cell.RequiredCapabilities
            & radius <= cell.RadiusClearance;
}
