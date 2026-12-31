//=======================================================================
// NavigationWorldGraph.NativeEdges.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Enumerates native incoming and outgoing traversal edges.</content>
internal sealed partial class NavigationWorldGraph
{
    internal bool TryGetNodeRef(
        int mapOrdinal,
        VoxelIndex index,
        out NavigationNodeRef node)
    {
        if ((uint)mapOrdinal >= (uint)_instances.Count)
        {
            node = default;
            return false;
        }

        NavigationMapInstance instance = _instances.Get(mapOrdinal);
        if (!instance.Map.IsSpatial || !instance.Map.GridBinding.IsValidIndex(index)
            || !instance.TryGetSlot(index, out int slot))
        {
            node = default;
            return false;
        }

        node = new NavigationNodeRef(mapOrdinal, slot);
        return node.IsValid;
    }

    internal bool TryGetNodeRef(
        NavigationCellAddress address,
        out NavigationNodeRef node)
    {
        int mapOrdinal = FindMapOrdinal(address.MapId);
        return TryGetNodeRef(mapOrdinal, address.Index, out node);
    }

    internal bool TryGetNodeAddress(
        NavigationNodeRef node,
        out NavigationCellAddress address)
    {
        if (!TryGetNodeLocation(node, out NavigationMapInstance? instance, out VoxelIndex index))
        {
            address = default;
            return false;
        }

        address = new NavigationCellAddress(instance!.MapId, index);
        return true;
    }

    internal bool TryGetNodeState(NavigationNodeRef node, out NavigationNodeState state)
        => TryGetNodeState(node, TraversalMedium.Solid, out state);

    internal bool TryGetNodeState(
        NavigationNodeRef node,
        TraversalMedium medium,
        out NavigationNodeState state) =>
        TryGetNodeState(node, medium, out state, out _);

    internal bool TryGetNodeState(
        NavigationNodeRef node,
        TraversalMedium medium,
        out NavigationNodeState state,
        out GridCellPrism prism)
    {
        System.Diagnostics.Debug.Assert(NavigationCell.IsKnownMedium(medium),
            "graph node-state callers retain one validated exact traversal medium");
        if (!TryGetNodeLocation(node, out NavigationMapInstance? instance, out VoxelIndex index)
            || IsSurfaceAddressClosed(
                new NavigationCellAddress(instance!.MapId, index),
                medium)
            || !TryGetRawNodeState(node, instance, index, out state, out prism))
        {
            state = default;
            prism = default;
            return false;
        }

        return true;
    }

    // Map admission proves the extreme prisms of a rectangular lattice.
    // Callers with a known slot and address can check the cell without rebuilding its prism.
    internal bool TryGetOpenSolidCell(NavigationMapInstance map, int slot,
        in NavigationCellAddress address, out NavigationCell cell)
    {
        cell = default;
        map.TryGetPhysicalState(slot, out bool present, out byte obstacles);
        return present && obstacles == 0 && !IsSurfaceAddressClosed(address, TraversalMedium.Solid)
            && map.TryGetEffectiveCell(slot, out cell);
    }

    internal bool TryGetRawNodeState(
        NavigationNodeRef node,
        out NavigationNodeState state)
    {
        bool found = TryGetNodeLocation(
            node,
            out NavigationMapInstance? instance,
            out VoxelIndex index);
        System.Diagnostics.Debug.Assert(found,
            "raw node-state lookup receives a node owned by this immutable graph");
        return TryGetRawNodeState(node, instance!, index, out state, out _);
    }

    private static bool TryGetRawNodeState(
        NavigationNodeRef node,
        NavigationMapInstance instance,
        VoxelIndex index,
        out NavigationNodeState state,
        out GridCellPrism prism)
    {
        if (!instance.TryGetEffectiveCell(node.CellSlot, out NavigationCell cell)
            || !instance.Map.GridBinding.TryGetCellPrism(index, out prism))
        {
            state = default;
            prism = default;
            return false;
        }

        instance.TryGetPhysicalState(node.CellSlot, out bool isPresent, out byte obstacleCount);
        state = new NavigationNodeState(
            cell,
            isPresent,
            obstacleCount,
            prism.Center,
            new Vector3d(prism.Center.X, prism.VerticalMin, prism.Center.Z));
        return true;
    }

    internal int GetCompleteDirectionCount(NavigationNodeRef node)
    {
        bool found = TryGetNodeLocation(node, out NavigationMapInstance? instance, out _);
        System.Diagnostics.Debug.Assert(found,
            "direction lookup receives a node owned by this immutable graph");
        return instance!.Map.GridBinding.Configuration.TopologyKind
            == GridTopologyKind.HexPrism
                ? HexDirectionUtility.Offsets.Length
                : RectangularDirectionUtility.Offsets.Length;
    }

    internal bool TryGetCompleteNeighbor(
        NavigationNodeRef source,
        int directionOrdinal,
        out NavigationNodeRef neighbor,
        out bool isPrimary)
    {
        bool found = TryGetNodeLocation(
            source,
            out NavigationMapInstance? instance,
            out VoxelIndex index);
        System.Diagnostics.Debug.Assert(found,
            "neighbor lookup receives a source node owned by this immutable graph");

        bool hex = instance!.Map.GridBinding.Configuration.TopologyKind
            == GridTopologyKind.HexPrism;
        int count = hex
            ? HexDirectionUtility.Offsets.Length
            : RectangularDirectionUtility.Offsets.Length;
        if ((uint)directionOrdinal >= (uint)count)
        {
            neighbor = default;
            isPrimary = false;
            return false;
        }

        VoxelIndex offset;
        if (hex)
        {
            HexDirection direction = HexDirectionUtility.All[directionOrdinal];
            offset = HexDirectionUtility.GetOffset(direction);
            isPrimary = HexDirectionUtility.IsPlanar(direction)
                || HexDirectionUtility.IsVertical(direction);
        }
        else
        {
            RectangularDirection direction = RectangularDirectionUtility.All[
                directionOrdinal];
            (int x, int y, int z) rectangular = RectangularDirectionUtility.Offsets[
                directionOrdinal];
            offset = new VoxelIndex(rectangular.x, rectangular.y, rectangular.z);
            isPrimary = RectangularDirectionUtility.IsPerpendicularNeighbor(direction);
        }

        var address = new NavigationCellAddress(
            instance.MapId,
            new VoxelIndex(index.x + offset.x, index.y + offset.y, index.z + offset.z));
        return TryGetNodeRef(address, out neighbor);
    }

    internal bool TryGetMediumStateRef(
        NavigationCellAddress address,
        TraversalMedium medium,
        out NavigationMediumStateRef state)
    {
        if (!TryGetStructuralMediumStateRef(address, medium, out state)
            || IsSurfaceAddressClosed(address, medium))
        {
            state = default;
            return false;
        }
        NavigationNodeRef node = state.Node;
        NavigationMapInstance instance = _instances.Get(node.MapOrdinal);
        if (!instance.TryGetPhysicalState(node.CellSlot, out bool isPresent, out _)
            || !isPresent)
        {
            state = default;
            return false;
        }
        return true;
    }

    internal bool TryGetStructuralMediumStateRef(
        NavigationCellAddress address,
        TraversalMedium medium,
        out NavigationMediumStateRef state)
    {
        if (!NavigationCell.IsKnownMedium(medium)
            || !TryGetNodeRef(address, out NavigationNodeRef node)
            || !_instances.Get(node.MapOrdinal).TryGetEffectiveCell(
                node.CellSlot,
                out NavigationCell cell)
            || !cell.SupportsMedium(medium))
        {
            state = default;
            return false;
        }

        state = new NavigationMediumStateRef(node, medium);
        return true;
    }

    internal int GetPrimaryDirectionCount(NavigationNodeRef node)
    {
        bool found = TryGetNodeLocation(node, out NavigationMapInstance? instance, out _);
        System.Diagnostics.Debug.Assert(found,
            "direction lookup receives a node owned by this immutable graph");
        return instance!.Map.GridBinding.Configuration.TopologyKind
            == GridTopologyKind.HexPrism
                ? HexDirectionUtility.Primary.Length
                : RectangularDirectionUtility.Primary.Length;
    }

    internal bool TryGetStructuralPrimaryMediumNeighbor(
        NavigationMediumStateRef source,
        int directionOrdinal,
        out NavigationMediumStateRef neighbor)
    {
        if (!TryGetPrimaryNeighbor(
                source.Node,
                directionOrdinal,
                out NavigationNodeRef neighborNode)
            || !TryGetNodeAddress(neighborNode, out NavigationCellAddress address))
        {
            neighbor = default;
            return false;
        }
        return TryGetStructuralMediumStateRef(address, source.Medium, out neighbor);
    }

    internal bool TryGetPrimaryNeighbor(
        NavigationNodeRef source,
        int directionOrdinal,
        out NavigationNodeRef neighbor)
    {
        bool found = TryGetNodeLocation(
            source,
            out NavigationMapInstance? instance,
            out VoxelIndex index);
        System.Diagnostics.Debug.Assert(found,
            "neighbor lookup receives a source node owned by this immutable graph");
        bool hex = instance!.Map.GridBinding.Configuration.TopologyKind
            == GridTopologyKind.HexPrism;
        int count = hex
            ? HexDirectionUtility.Primary.Length
            : RectangularDirectionUtility.Primary.Length;
        if ((uint)directionOrdinal >= (uint)count)
        {
            neighbor = default;
            return false;
        }
        VoxelIndex offset;
        if (hex)
        {
            offset = HexDirectionUtility.GetOffset(
                HexDirectionUtility.Primary[directionOrdinal]);
        }
        else
        {
            (int x, int y, int z) rectangular = RectangularDirectionUtility.Offsets[
                (int)RectangularDirectionUtility.Primary[directionOrdinal]];
            offset = new VoxelIndex(rectangular.x, rectangular.y, rectangular.z);
        }
        var address = new NavigationCellAddress(
            instance.MapId,
            new VoxelIndex(index.x + offset.x, index.y + offset.y, index.z + offset.z));
        return TryGetNodeRef(address, out neighbor);
    }

    // Native edges stay within one map. The direction indexes its templates
    // even when a sparse row omits earlier neighbors.
    internal ref readonly GridNavigationPortal GetNativePortal(in NavigationGraphEdge edge) =>
        ref GetInstance(edge.Target.MapOrdinal).Map.GetNativePortalTemplate(edge.NativeDirectionOrdinal);

    private bool HasOnlyNativeSurfaceEdges(NavigationCellAddress source) =>
        ExplicitConnections.GetEndpointOwnerRow(source).Count == 0
        && AutomaticSeams.GetActiveRow(source).Count == 0;

    // Search already chose a surface edge between these nodes in this graph.
    // Sparse rows can omit directions, so its structural rank is not a template index.
    internal bool TryGetSelectedNativePortal(
        NavigationNodeRef source, NavigationNodeRef target, out GridNavigationPortal template)
    {
        NavigationMapInstance instance = GetInstance(source.MapOrdinal);
        VoxelIndex start = instance.GetSlotIndex(source.CellSlot);
        if (!HasOnlyNativeSurfaceEdges(new NavigationCellAddress(instance.MapId, start)))
        {
            template = default;
            return false;
        }

        System.Diagnostics.Debug.Assert(source.MapOrdinal == target.MapOrdinal);
        VoxelIndex end = instance.GetSlotIndex(target.CellSlot);
        var offset = new VoxelIndex(end.x - start.x, end.y - start.y, end.z - start.z);
        NavigationMap map = instance.Map;
        GridTopologyKind topology = map.GridBinding.Configuration.TopologyKind;
        int direction = 0;
        while (direction + 1 < map.NativePortalTemplateCount
            && NavigationMap.GetNativeSurfaceOffset(topology, direction) != offset)
            direction++;
        System.Diagnostics.Debug.Assert(NavigationMap.GetNativeSurfaceOffset(topology, direction) == offset);
        template = map.GetNativePortalTemplate(direction);
        return true;
    }

    // Native directions are sorted by offset, so reversing a direction also
    // reverses its index. Mixed rows need the full merge, including lookahead
    // charges for incident connections that point the other way.
    internal bool TryResolveNativeIncoming(
        NavigationNodeRef destination,
        in NavigationGraphEdge incoming,
        bool structural,
        out NavigationGraphEdge forward,
        out int ordinal)
    {
        NavigationMapInstance instance = GetInstance(incoming.Target.MapOrdinal);
        VoxelIndex source = instance.GetSlotIndex(incoming.Target.CellSlot);
        var address = new NavigationCellAddress(instance.MapId, source);
        ordinal = 0;
        if (!HasOnlyNativeSurfaceEdges(address))
        {
            forward = default;
            return false;
        }

        NavigationMap map = instance.Map;
        int direction = map.NativePortalTemplateCount - 1 - incoming.NativeDirectionOrdinal;
        forward = new NavigationGraphEdge(destination, direction);

        // Rank counts earlier neighbors in this view. Structural walks include
        // effective cells even when physically absent or temporarily closed.
        for (int i = 0; i < direction; i++)
        {
            if (TryGetNativeSurfaceSlot(instance, source, i, structural, out _))
                ordinal++;
        }
        return true;
    }

    internal bool TryGetNativeSurfaceSlot(
        NavigationMapInstance instance,
        VoxelIndex source,
        int direction,
        bool structural,
        out int slot)
    {
        GridTopologyKind topology = instance.Map.GridBinding.Configuration.TopologyKind;
        VoxelIndex offset = NavigationMap.GetNativeSurfaceOffset(topology, direction);
        var index = new VoxelIndex(source.x + offset.x, source.y + offset.y, source.z + offset.z);
        if (!instance.TryGetSlot(index, out slot) || !instance.TryGetEffectiveCell(slot, out _))
            return false;
        if (structural)
            return true;

        // Map admission validates prism geometry. Neighbor discovery needs
        // only presence, even for cells an agent will reject during traversal.
        instance.TryGetPhysicalState(slot, out bool present, out _);
        return present && !IsSurfaceAddressClosed(new NavigationCellAddress(instance.MapId, index), TraversalMedium.Solid);
    }

    internal NavigationNativeSurfaceEdgeEnumerator EnumerateNativeSurfaceEdges(
        NavigationNodeRef source)
    {
        if (!TryGetNodeLocation(
                source,
                out NavigationMapInstance? instance,
                out VoxelIndex sourceIndex)
            || !TryGetNodeState(source, out NavigationNodeState sourceState)
            || !sourceState.IsPresent)
        {
            return default;
        }

        return new NavigationNativeSurfaceEdgeEnumerator(
            this,
            source.MapOrdinal,
            instance!,
            sourceIndex);
    }

    internal NavigationNativeSurfaceEdgeEnumerator EnumerateStructuralNativeSurfaceEdges(
        NavigationNodeRef source)
    {
        bool foundSource = TryGetNodeLocation(
            source,
            out NavigationMapInstance? instance,
            out VoxelIndex sourceIndex);
        System.Diagnostics.Debug.Assert(foundSource,
            "structural enumeration retains its exact graph-owned source node");
        if (!instance!.TryGetEffectiveCell(source.CellSlot, out _))
        {
            return default;
        }
        return new NavigationNativeSurfaceEdgeEnumerator(
            this,
            source.MapOrdinal,
            instance!,
            sourceIndex,
            structural: true);
    }

    internal NavigationSurfaceEdgeEnumerator EnumerateSurfaceEdges(
        NavigationNodeRef source) => new(
            this,
            source,
            incoming: false,
            includeNative: true,
            includeAutomaticSeams: true);

    internal NavigationIncomingSurfaceEdgeEnumerator EnumerateIncomingSurfaceEdges(
        NavigationNodeRef destination) => new(this, destination);

    internal NavigationSurfaceEdgeEnumerator EnumerateStructuralSurfaceEdges(
        NavigationNodeRef source) => new(
            this,
            source,
            incoming: false,
            includeNative: true,
            includeAutomaticSeams: true,
            structural: true);

    internal NavigationIncomingSurfaceEdgeEnumerator EnumerateIncomingStructuralSurfaceEdges(
        NavigationNodeRef destination) => new(this, destination, structural: true);

    internal NavigationSurfaceEdgeEnumerator EnumerateIncomingExplicitSurfaceEdges(
        NavigationNodeRef destination) => new(
            this,
            destination,
            incoming: true,
            includeNative: false,
            includeAutomaticSeams: false);

    private bool TryGetNodeLocation(
        NavigationNodeRef node,
        out NavigationMapInstance? instance,
        out VoxelIndex index)
    {
        if (!node.IsValid || (uint)node.MapOrdinal >= (uint)_instances.Count)
        {
            instance = null;
            index = default;
            return false;
        }

        instance = _instances.Get(node.MapOrdinal);
        if (instance.TryGetSlotIndex(node.CellSlot, out index))
            return true;

        instance = null;
        index = default;
        return false;
    }
}
