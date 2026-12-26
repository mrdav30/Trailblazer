//=======================================================================
// NavigationRayMappingMemo.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <summary>Bounded immutable mapping facts for one immediate workspace's owning store.</summary>
internal sealed class NavigationRayMappingMemo
{
    internal const int Capacity = 1024;
    private readonly NavigationRayMappingSnapshot[] _entries = new NavigationRayMappingSnapshot[Capacity];
    private NavigationWorldGraphStore? _store;
    private long _graphVersion;

    // Only for single-map Solid rays against the current publication. The store
    // publishes strictly increasing versions, including reset; entries retain no graph or map root.
    internal bool TryPrepare(in NavigationRayRequest request)
    {
        if (_store == null)
            _store = request.Store;
        if (!ReferenceEquals(_store, request.Store))
            return false;
        // Version each slot so the first step after publication needn't clear the entire table.
        _graphVersion = request.ExpectedGraph.GraphVersion;
        return true;
    }

    private ref NavigationRayMappingSnapshot GetSlot(VoxelIndex index) =>
        ref _entries[index.GetHashCode() & (Capacity - 1)];

    internal void Remember(VoxelIndex index, NavigationNodeRef node, NavigationSurfaceComponentKey component,
        byte obstacleCount) =>
        GetSlot(index) = new NavigationRayMappingSnapshot
        {
            GraphVersion = _graphVersion,
            Index = index,
            EncodedCellSlot = node.CellSlot + 1,
            Representative = component.Representative.Index,
            ObstacleCount = obstacleCount
        };

    internal bool TryGet(VoxelIndex index, out NavigationRayMappingSnapshot snapshot)
    {
        snapshot = GetSlot(index);
        return snapshot.EncodedCellSlot != 0 && snapshot.GraphVersion == _graphVersion && snapshot.Index == index;
    }

    // TryGetFloor has already installed this exact slot under the workspace lock.
    // Zero means unproved. Leave unusually expensive masks to GridForge.
    internal void RememberVisibility(VoxelIndex index, int probes)
    {
        System.Diagnostics.Debug.Assert(TryGet(index, out _) && probes > 0);
        if (probes <= ushort.MaxValue)
            GetSlot(index).VisibilityProbes = (ushort)probes;
    }

    internal void Clear()
    {
        Array.Clear(_entries, 0, _entries.Length);
        _graphVersion = 0;
    }

    internal void Dispose()
    {
        Clear();
        _store = null;
    }
}
