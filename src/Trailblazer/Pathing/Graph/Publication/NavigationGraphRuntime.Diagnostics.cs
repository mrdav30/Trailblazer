//=======================================================================
// NavigationGraphRuntime.Diagnostics.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Inspects published cells, area policies and surface components and reports maintenance costs.</content>
internal sealed partial class NavigationGraphRuntime
{
    internal int RetainedBaselineCaptureCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _baselineCaptures.Length; i++)
            {
                if (_baselineCaptures[i].IsRequested)
                    count++;
            }
            return count;
        }
    }

    internal int RetainedCompositionWorkCount => (_compositionWork == null ? 0 : 1)
        + (_materializedComponentWork == null ? 0 : 1)
        + (_lifecycleWork == null ? 0 : 1);

    internal long RetainedCompositionWorkBytes => checked(
        (_compositionWork?.RetainedBytes ?? 0L)
        + (_materializedComponentWork?.RetainedBytes ?? 0L)
        + (_lifecycleWork?.RetainedBytes ?? 0L)
        + GetOwnedClosureBaselineAdditionalRetainedBytes(_store.Current));

    internal long RetainedOperationWorkBytes => _operations.RetainedOperationWorkBytes;

    internal int RetainedOperationWorkCount => _operations.RetainedOperationWorkCount;

    internal int RetainedCompositionWorkPageCount =>
        checked(
            (_compositionWork?.PersistentPageCount ?? 0)
            + (_materializedComponentWork?.PersistentPageCount ?? 0)
            + (_lifecycleWork?.PersistentPageCount ?? 0)
            + GetOwnedClosureBaselineAdditionalPersistentPages(_store.Current));

    internal int RetainedOperationWorkPageCount => _operations.RetainedOperationWorkPageCount;

    internal MaintenanceWorkMeter MaintenanceMeter => _maintenanceMeter;

    internal int LastAffectedMapCollectionCount => _lastAffectedMapCollectionCount;

    internal bool TryGetCellState(
        string mapId,
        VoxelIndex index,
        out NavigationGraphCellState state)
    {
        EnsureUsable();
        return TryGetCellState(_store.Current, mapId, index, out state);
    }

    internal static bool TryGetCellState(NavigationWorldGraph graph, string mapId,
        VoxelIndex index, out NavigationGraphCellState state)
    {
        if (!graph.TryGetMap(mapId, out NavigationMapInstance instance)
            || !instance.TryGetSlot(index, out int slot))
        {
            state = default;
            return false;
        }

        bool hasCell = instance.TryGetEffectiveCell(slot, out NavigationCell cell);
        instance.TryGetPhysicalState(slot, out bool isPresent, out byte obstacleCount);
        state = new NavigationGraphCellState(
            mapId,
            index,
            slot,
            slot >= instance.BakedSlotCount,
            hasCell,
            cell,
            instance.IsMaterialized
                && !graph.IsSurfaceAddressClosed(
                    new NavigationCellAddress(mapId, index),
                    TraversalMedium.Solid),
            isPresent,
            obstacleCount,
            instance.GridIdentity.GridSpawnToken);
        return true;
    }

    internal bool TryResolveAreaPolicy(
        NavigationAreaPolicyKey key,
        out NavigationAreaPolicy? policy)
    {
        EnsureUsable();
        return _store.Current.AreaCatalog.TryGet(key, out policy);
    }

    internal NavigationGraphDiagnosticsSnapshot GetDiagnostics(int maximumCells)
    {
        EnsureUsable();
        NavigationWorldGraph graph = _store.Current;
        NavigationBaselineRebuild.GetRetainedTotals(
            _baselineRebuilds,
            out long baselineRebuildBytes,
            out int baselineRebuildPages);
        int baselineCapacityBlockedCount =
            NavigationBaselineRebuild.CountCapacityBlocked(_baselineRebuilds);
        long compositionWorkBytes = RetainedCompositionWorkBytes;
        int compositionWorkPages = RetainedCompositionWorkPageCount;
        long operationWorkBytes = _operations.RetainedOperationWorkBytes;
        int operationWorkPages = _operations.RetainedOperationWorkPageCount;
        var maps = new NavigationGraphMapDiagnostic[graph.MapCount];
        int remaining = maximumCells;
        bool truncated = false;
        for (int i = 0; i < graph.MapCount; i++)
        {
            NavigationMapInstance instance = graph.GetInstance(i);
            GetSurfaceComponentDiagnostic(
                graph,
                instance,
                out int componentId,
                out long componentVersion);
            maps[i] = instance.CreateDiagnostic(
                remaining,
                componentId,
                componentVersion,
                graph.ExplicitConnections.GetActiveIncidentEdgeCount(
                    instance.MapId),
                out bool mapTruncated);
            remaining -= maps[i].Cells.Count;
            truncated |= mapTruncated;
        }
        return new NavigationGraphDiagnosticsSnapshot(
            graph.GraphVersion,
            graph.AreaCatalog.Version,
            checked(
                graph.RetainedBytes
                + baselineRebuildBytes
                + compositionWorkBytes
                + operationWorkBytes
                + _areaPolicies.PendingRetainedBytes),
            _store.ActiveGenerationCount,
            _store.ActiveLeaseCount,
            checked(
                graph.PersistentPageCount
                + baselineRebuildPages
                + compositionWorkPages
                + operationWorkPages
                + _areaPolicies.PendingCount),
            _store.RetiredGenerationCount,
            _store.RetiredBytes,
            _areaPolicies.PendingCount,
            _areaPolicies.PendingRuleCount,
            _areaPolicies.PendingRetainedBytes,
            _baselineRebuilds.Count,
            baselineCapacityBlockedCount,
            baselineRebuildBytes,
            baselineRebuildPages,
            truncated,
            maps);
    }

    private static void GetSurfaceComponentDiagnostic(
        NavigationWorldGraph graph,
        NavigationMapInstance instance,
        out int componentId,
        out long componentVersion)
    {
        componentId = 0;
        componentVersion = 0;
        NavigationSurfaceComponentKey selected = default;
        bool found = false;
        int bakedCursor = 0;
        int dynamicCursor = 0;
        Span<GridForge.Spatial.VoxelIndex> address =
            stackalloc GridForge.Spatial.VoxelIndex[1];
        for (int ordinal = 0; ordinal < instance.AddressCount; ordinal++)
        {
            instance.CopyCanonicalAddressChunk(
                ref bakedCursor,
                ref dynamicCursor,
                address);
            var exact = new NavigationCellAddress(instance.MapId, address[0]);
            if (!graph.HasEffectiveCell(exact)
                || !graph.TryGetSurfaceComponent(
                    exact,
                    TraversalMedium.Solid,
                    out NavigationSurfaceComponentKey key,
                    out long version))
            {
                continue;
            }
            if (!found)
            {
                selected = key;
                componentId = key.GetHashCode();
                componentVersion = version;
                found = true;
            }
            else if (!key.Equals(selected))
            {
                componentId = -1;
                componentVersion = 0;
                return;
            }
        }
    }
}
