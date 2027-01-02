//=======================================================================
// NavigationPlanarSearch.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <summary>Admits canonical planar endpoints and supplies swept native edges to either search.</summary>
internal partial class NavigationPlanarSearch
{
    private const int CrossMapEdgeOrdinal = 6;

    private readonly GridWorld _world;
    private readonly NavigationPlanarWork _proof;
    private readonly NavigationMapInstance _map;
    private readonly NavigationPlanarBinding _binding;
    private readonly NavigationPlanarRouteRequest _request;
    private readonly NavigationAreaPolicy _policy;
    private readonly NavigationWorkMeter _meter;
    private TraversalMedium _currentMedium;
    private readonly int _mapOrdinal;
    private int _layerCount;
    private byte _direction;
    private bool _incoming;
    private bool _edgesBound;
    private VoxelIndex _current;
    private int _currentSlot;
    private NavigationMapInstance _currentMap = null!;
    private int _currentMapOrdinal;
    private GridTopologyKind _topology;
    private int _nextCrossLayer;
    private NavigationMapInstance? _crossMap;
    private GridPlanarLayer _crossLayer;
    private bool _crossLayerBound;

    internal NavigationPlanarSearch(GridWorld world, NavigationWorldGraph graph, NavigationPlanarWork proof,
        NavigationMapInstance map, NavigationPlanarBinding binding, in NavigationPlanarRouteRequest request,
        NavigationAreaPolicy policy, NavigationWorkMeter meter)
    {
        _world = world;
        Graph = graph;
        _proof = proof;
        _map = map;
        _binding = binding;
        _request = request;
        _policy = policy;
        _meter = meter;
        _mapOrdinal = graph.FindMapOrdinal(map.MapId);
    }

    // Route admission and publication read the search's immutable request without retaining a second copy.
    internal ref readonly NavigationPlanarRouteRequest Request => ref _request;

    internal NavigationWorldGraph Graph { get; }

    internal NavigationGuideStatus BindSource()
    {
        if (!_map.Map.ContainsGridIndex(_request.Start.Index))
            return NavigationGuideStatus.InvalidStart;
        _map.Map.GridBinding.TryGetCellPrism(_request.Start.Index, out GridCellPrism source);
        Vector3d point = new(source.Center.X, _binding.EmbeddingY, source.Center.Z);
        return _proof.BindLayers(_world, Graph, _map, _binding, point, _meter, out _layerCount);
    }

    internal NavigationGuideStatus ResolveStart(out NavigationResolvedEndpoint endpoint) =>
        Resolve(_map, _mapOrdinal, _request.Start, _request.StartMedium, NavigationGuideStatus.InvalidStart, out endpoint);

    internal NavigationGuideStatus ResolveEnd(out NavigationResolvedEndpoint endpoint)
    {
        endpoint = default;
        if (!NavigationPlanarWork.TryGetMap(Graph, _request.End.MapId, out var map, out var binding, _binding.Mode))
            return NavigationGuideStatus.NoMap;
        if (binding.EmbeddingY != _binding.EmbeddingY)
            return NavigationGuideStatus.NoPath;
        return Resolve(map, Graph.FindMapOrdinal(map.MapId), _request.End, _request.EndMedium,
            NavigationGuideStatus.InvalidEnd, out endpoint);
    }

    private NavigationGuideStatus Resolve(NavigationMapInstance map, int mapOrdinal,
        NavigationCellAddress address, TraversalMedium medium, NavigationGuideStatus blocked,
        out NavigationResolvedEndpoint endpoint, (Vector2d Center, Fixed64 Radius)? goalRegion = null)
    {
        endpoint = default;
        if (this is NavigationSideViewSearch sideView && medium == TraversalMedium.Solid)
        {
            var supportStatus = _proof.ResolveSideViewAnchor(_world, Graph, map, _binding, address.Index,
                _layerCount, sideView.Profile, _policy, _meter, out Vector2d anchor, blocked, goalRegion);
            if (supportStatus != NavigationGuideStatus.Success)
                return supportStatus;
            TryGetNode(map, mapOrdinal, address.Index, out var supportNode);
            endpoint = new NavigationResolvedEndpoint(supportNode, address, NavigationCell.ToMedia(medium), medium,
                new Vector3d(anchor.X, _binding.EmbeddingY, anchor.Y), Fixed64.Zero);
            return NavigationGuideStatus.Success;
        }
        if (!_meter.TryConsumeEndpointCandidates(1))
            return NavigationGuideStatus.BudgetExceeded;
        if (!TryGetNode(map, mapOrdinal, address.Index, out var node))
            return blocked;
        map.Map.GridBinding.TryGetCellPrism(address.Index, out GridCellPrism prism);
        Vector2d center = prism.Center.ToVector2d();
        if (!NavigationPlanarWork.IsInsideGoalRegion(center, goalRegion))
            return blocked;
        NavigationGuideStatus status = Trace(map, address.Index, map, address.Index, center, center, medium, blocked);
        if (status == NavigationGuideStatus.Success)
            endpoint = new NavigationResolvedEndpoint(node, address, NavigationCell.ToMedia(medium), medium,
                new Vector3d(center.X, _binding.EmbeddingY, center.Y), Fixed64.Zero);
        return status;
    }

    internal void BeginEdges(NavigationMediumStateRef current, bool incoming)
    {
        _currentMedium = current.Medium;
        _currentMapOrdinal = current.Node.MapOrdinal;
        _currentMap = Graph.GetInstance(_currentMapOrdinal);
        _currentSlot = current.Node.CellSlot;
        _currentMap.TryGetSlotIndex(_currentSlot, out _current);
        _topology = _currentMap.Map.GridBinding.Configuration.TopologyKind;
        _direction = 0;
        _incoming = incoming;
        _nextCrossLayer = _layerCount <= 1 ? _layerCount : 0;
        _crossMap = null;
        BeginTransitionEdges(current);
    }

    internal NavigationTraversalEdgeAdvanceStatus AdvanceEdge(ref NavigationAcquisitionSlice remaining,
        out NavigationMediumStateRef neighbor, out Fixed64 cost, out int ordinal, out NavigationTraversalEdgeKind kind)
    {
        if (remaining.LookupRemaining == 0 || remaining.EdgeRemaining == 0)
        {
            neighbor = default;
            cost = default;
            ordinal = default;
            kind = default;
            return NavigationTraversalEdgeAdvanceStatus.Blocked;
        }
        int lookups = _meter.LookupProbes;
        int edges = _meter.EvaluatedEdges;
        var status = AdvanceCandidate(out neighbor, out cost, out ordinal, out kind);
        NavigationAcquisitionSlice.ConsumeAtomicLookups(ref remaining.LookupRemaining, _meter, lookups);
        remaining.EdgeRemaining -= _meter.EvaluatedEdges - edges;
        return status;
    }

    private NavigationTraversalEdgeAdvanceStatus AdvanceCandidate(out NavigationMediumStateRef neighbor,
        out Fixed64 cost, out int ordinal, out NavigationTraversalEdgeKind kind)
    {
        neighbor = default;
        cost = default;
        ordinal = _direction;
        kind = NavigationTraversalEdgeKind.Surface;
        if (_direction == NavigationMap.GetNativeSurfaceDirectionCount(_topology))
        {
            ordinal = CrossMapEdgeOrdinal;
            var status = AdvanceCrossMapEdge(out neighbor, out cost);
            if (status != NavigationTraversalEdgeAdvanceStatus.Complete)
                return status;
            kind = NavigationTraversalEdgeKind.Transition;
            return AdvanceTransitionEdge(out neighbor, out cost, out ordinal);
        }
        if (!_meter.TryConsumeLookupProbes(1))
            return NavigationTraversalEdgeAdvanceStatus.BudgetExceeded;

        VoxelIndex offset = NavigationMap.GetNativeSurfaceOffset(_topology, _direction++);
        int sign = _incoming ? -1 : 1;
        var adjacent = new VoxelIndex(_current.x + sign * offset.x, _current.y, _current.z + sign * offset.z);
        if (!TryGetNode(_currentMap, _currentMapOrdinal, adjacent, out NavigationNodeRef node))
            return NavigationTraversalEdgeAdvanceStatus.Pending;

        return EvaluateEdge(_currentMap, adjacent, node, out neighbor, out cost);
    }

    private NavigationTraversalEdgeAdvanceStatus AdvanceCrossMapEdge(out NavigationMediumStateRef neighbor,
        out Fixed64 cost)
    {
        neighbor = default;
        cost = default;
        if (_crossMap == null)
        {
            if (_nextCrossLayer == _layerCount)
                return NavigationTraversalEdgeAdvanceStatus.Complete;
            if (!_meter.TryConsumeLookupProbes(1))
                return NavigationTraversalEdgeAdvanceStatus.BudgetExceeded;

            _crossLayer = _proof.GetBoundLayer(_nextCrossLayer++);
            var generation = _crossLayer.Generation;
            Graph.TryGetMapId(generation.ConfigurationKey, generation.GridIndex, generation.GridSpawnToken, out string mapId);
            if (mapId == _currentMap.MapId)
                return NavigationTraversalEdgeAdvanceStatus.Pending;
            Graph.TryGetMap(mapId, out var candidate);
            var currentGrid = _currentMap.Map.GridBinding.Configuration;
            var targetGrid = candidate.Map.GridBinding.Configuration;
            if (!NavigationPlanarWork.AreHorizontalLatticesCompatible(currentGrid, targetGrid))
                return NavigationTraversalEdgeAdvanceStatus.Pending;

            _currentMap.Map.GridBinding.TryGetCellPrism(_current, out var prism);
            candidate.Map.GridBinding.TryGetCellPrism(new VoxelIndex(0, _crossLayer.LayerIndex, 0), out var layerPrism);
            if (_proof.BeginNeighborCandidates(_world, _crossLayer, currentGrid, targetGrid, prism.Center, layerPrism.Center.Y))
            {
                _crossMap = candidate;
                _crossLayerBound = false;
            }
            return NavigationTraversalEdgeAdvanceStatus.Pending;
        }

        if (!_crossLayerBound)
        {
            _crossLayerBound = true;
            return _proof.BindNeighborCandidateLayer(_world, _crossLayer, _meter);
        }

        NavigationMapInstance map = _crossMap;
        NavigationTraversalEdgeAdvanceStatus status = _proof.ReadNeighborCandidate(_world, _meter,
            out var candidateAddress, out bool complete);
        if (complete)
            _crossMap = null;
        if (status == NavigationTraversalEdgeAdvanceStatus.Complete)
            return NavigationTraversalEdgeAdvanceStatus.Pending;
        if (status != NavigationTraversalEdgeAdvanceStatus.Edge)
            return status;

        VoxelIndex index = candidateAddress.VoxelIndex;
        if (!TryGetNode(map, Graph.FindMapOrdinal(map.MapId), index, out NavigationNodeRef node))
        {
            return NavigationTraversalEdgeAdvanceStatus.Pending;
        }
        return EvaluateEdge(map, index, node, out neighbor, out cost);
    }

    private NavigationTraversalEdgeAdvanceStatus EvaluateEdge(NavigationMapInstance adjacentMap, VoxelIndex adjacent,
        NavigationNodeRef node, out NavigationMediumStateRef neighbor, out Fixed64 cost)
    {
        neighbor = default;
        cost = default;
        if (!_meter.TryConsumeEvaluatedEdges(1))
            return NavigationTraversalEdgeAdvanceStatus.BudgetExceeded;

        NavigationMapInstance fromMap = _incoming ? adjacentMap : _currentMap;
        NavigationMapInstance toMap = _incoming ? _currentMap : adjacentMap;
        VoxelIndex from = _incoming ? adjacent : _current;
        VoxelIndex to = _incoming ? _current : adjacent;

        // Flow enumerates incoming edges by subtracting the forward offset.
        // Reuse only the exact forward source and direction, never the opposite edge.
        var cache = GetEdgeCache();
        int source = _incoming ? node.CellSlot : _currentSlot;
        int direction = _direction - 1;
        Fixed64 length = default;
        bool replayed = cache != null && cache.TryReplay(source, direction, _meter, out length);
        bool fits = true;
        int covered = _meter.CoveredVoxelIntervals;
        if (!replayed)
        {
            var status = MeasureLeg(fromMap, from, toMap, to, out length, out fits);
            if (status != NavigationGuideStatus.Success)
                return MapTraceFailure(status);
        }

        int slot = _incoming ? _currentSlot : node.CellSlot;
        toMap.TryGetEffectiveCell(slot, out NavigationCell cell);
        NavigationAreaRule rule = _policy.GetRequiredRule(cell.Area);
        bool costFits = fits & TraversalEvaluator.TryAddEntryCosts(length, cell.EnterCost, rule.AdditionalEnterCost, out cost);
        if (!costFits)
            return NavigationTraversalEdgeAdvanceStatus.CostOverflow;
        if (!replayed && cache != null && _meter.CoveredVoxelIntervals - covered == 2)
            cache.Remember(source, direction, length);

        neighbor = new NavigationMediumStateRef(node, _currentMedium);
        return NavigationTraversalEdgeAdvanceStatus.Edge;
    }

    private NavigationPlanarEdgeCache? GetEdgeCache()
    {
        if (_layerCount != 1 || _currentMedium != _request.StartMedium
            || (this is NavigationSideViewSearch && _currentMedium == TraversalMedium.Solid))
            return null;

        var cache = _proof.Edges;
        if (!_edgesBound)
        {
            cache.Bind(Graph.GraphVersion, _world.ChangeSequence, _mapOrdinal, _request,
                (this as NavigationSideViewSearch)?.Profile.AxisLength ?? Fixed64.Zero,
                _map.AddressCount, NavigationMap.GetNativeSurfaceDirectionCount(_topology));
            _edgesBound = true;
        }
        return cache;
    }

    private NavigationGuideStatus MeasureLeg(NavigationMapInstance fromMap, VoxelIndex from,
        NavigationMapInstance toMap, VoxelIndex to, out Fixed64 length, out bool fits)
    {
        length = default;
        fits = false;
        Vector2d start, end;
        Vector2d? bend = null;
        NavigationGuideStatus status;
        if (this is NavigationSideViewSearch sideView && _currentMedium == TraversalMedium.Solid)
            status = _proof.TraceSideViewLeg(_world, Graph, fromMap, _binding, from, toMap, to,
                _layerCount, sideView.Profile, _policy, _meter, out start, out end, out bend);
        else
        {
            fromMap.Map.GridBinding.TryGetCellPrism(from, out GridCellPrism source);
            toMap.Map.GridBinding.TryGetCellPrism(to, out GridCellPrism destination);
            start = source.Center.ToVector2d();
            end = destination.Center.ToVector2d();
            if (!NavigationPlanarWork.IsOrdinaryNeighbor(_topology, start, end))
                return NavigationGuideStatus.NoPath;
            status = Trace(fromMap, from, toMap, to, start, end, _currentMedium, NavigationGuideStatus.NoPath);
        }
        if (status != NavigationGuideStatus.Success)
            return status;

        Vector3d fromAnchor = new(start.X, Fixed64.Zero, start.Y);
        Vector3d toAnchor = new(end.X, Fixed64.Zero, end.Y);
        fits = bend is Vector2d waypoint
            ? TryGetBentLength(fromAnchor, new Vector3d(waypoint.X, Fixed64.Zero, waypoint.Y), toAnchor, out length)
            : NavigationDistanceMath.TryCeiling(fromAnchor, toAnchor, out length);
        return status;
    }

    private static bool TryGetBentLength(Vector3d start, Vector3d bend, Vector3d end, out Fixed64 length)
    {
        bool firstFits = NavigationDistanceMath.TryCeiling(start, bend, out Fixed64 first);
        bool secondFits = NavigationDistanceMath.TryCeiling(bend, end, out Fixed64 second);
        return firstFits & secondFits & Fixed64.TryAdd(first, second, out length);
    }

    private static NavigationTraversalEdgeAdvanceStatus MapTraceFailure(NavigationGuideStatus status) => status switch
    {
        NavigationGuideStatus.NoPath or NavigationGuideStatus.InvalidStart or NavigationGuideStatus.InvalidEnd
            => NavigationTraversalEdgeAdvanceStatus.Pending,
        NavigationGuideStatus.CapacityExceeded => NavigationTraversalEdgeAdvanceStatus.CapacityExceeded,
        NavigationGuideStatus.CostOverflow => NavigationTraversalEdgeAdvanceStatus.CostOverflow,
        _ => NavigationTraversalEdgeAdvanceStatus.BudgetExceeded
    };

    internal bool TryGetNode(NavigationCellAddress address, out NavigationNodeRef node) =>
        TryGetNode(address, out _, out node);

    internal bool TryGetNode(NavigationCellAddress address, out NavigationMapInstance map, out NavigationNodeRef node)
    {
        node = default;
        return NavigationPlanarWork.TryGetMap(Graph, address.MapId, out map, out var binding, _binding.Mode)
            && binding.EmbeddingY == _binding.EmbeddingY
            && TryGetNode(map, Graph.FindMapOrdinal(map.MapId), address.Index, out node);
    }

    private static bool TryGetNode(NavigationMapInstance map, int ordinal, VoxelIndex index, out NavigationNodeRef node)
    {
        if (map.Map.ContainsGridIndex(index) && map.TryGetSlot(index, out int slot))
        {
            node = new NavigationNodeRef(ordinal, slot);
            return true;
        }
        node = default;
        return false;
    }

    private NavigationGuideStatus Trace(NavigationMapInstance fromMap, VoxelIndex from, NavigationMapInstance toMap,
        VoxelIndex to, Vector2d start, Vector2d end, TraversalMedium medium, NavigationGuideStatus blocked) =>
        _proof.TraceBody(_world, Graph, _layerCount, _binding,
        NavigationPlanarWork.Pin(fromMap, from), NavigationPlanarWork.Pin(toMap, to), start, end,
        _request.Radius, (this as NavigationSideViewSearch)?.Profile.AxisLength ?? Fixed64.Zero,
        NavigationCell.ToMedia(medium), _request.Capabilities, _policy, _meter, blocked);
}
