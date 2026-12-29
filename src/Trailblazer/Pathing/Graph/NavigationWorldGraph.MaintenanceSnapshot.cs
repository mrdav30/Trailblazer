//=======================================================================
// NavigationWorldGraph.MaintenanceSnapshot.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <content>Captures and applies maintenance snapshots and identifies the affected maps and baseline rebuilds.</content>
internal sealed partial class NavigationWorldGraph
{
    internal int CaptureMaintenanceSnapshot(
        GridWorld world,
        NavigationWorldGraph previousGraph,
        ReadOnlySpan<NavigationGridChange> events,
        ReadOnlySpan<NavigationGridChangeScope> resnapshotScopes,
        bool resnapshotAll,
        ReadOnlySpan<NavigationGridChangeScope> blockedScopes,
        bool blockAll,
        NavigationOperationFrameChange[] changes,
        int changeCount,
        MaintenanceWorkMeter maintenanceMeter,
        long maximumActiveSnapshotBytes,
        int maximumPersistentGraphPages,
        NavigationGridBaselineCapture[] baselineCaptures,
        ref PersistentStringMap<NavigationBaselineRebuild> baselineRebuilds,
        Span<VoxelIndex> baselineAddressScratch,
        Span<GridCoveredAddress> baselineCoveredAddressScratch,
        Span<NavigationGridChangeScope> deferredScopes,
        out int deferredScopeCount,
        out bool deferAll,
        int[] affectedOrdinals,
        int[] affectedStamps,
        ref int affectedStamp,
        out int affectedCollectionCount)
    {
        deferredScopeCount = 0;
        deferAll = false;
        affectedCollectionCount = 0;
        for (int changeIndex = 0; changeIndex < changeCount; changeIndex++)
        {
            if (changes[changeIndex].Kind == NavigationOperationFrameChangeKind.MapRemove)
                baselineRebuilds = baselineRebuilds.Remove(changes[changeIndex].MapId!, out _);
        }
        if (_instances.Count == 0)
            return 0;

        int affectedCount = CollectAffectedMaps(
            events,
            resnapshotScopes,
            resnapshotAll,
            blockedScopes,
            blockAll,
            changes,
            changeCount,
            affectedOrdinals,
            affectedStamps,
            ref affectedStamp);
        affectedCollectionCount = affectedCount;
        NavigationBaselineRebuild.GetRetainedTotals(
            baselineRebuilds,
            out long rebuildRetainedBytes,
            out int rebuildPersistentPages);
        int remainingBaselineAddresses = maintenanceMeter.RemainingBaselineAddresses;
        for (int affectedIndex = 0; affectedIndex < affectedCount; affectedIndex++)
        {
            int mapIndex = affectedOrdinals[affectedIndex];
            baselineCaptures[mapIndex] = default;
            NavigationMapInstance current = _instances.Get(mapIndex);
            GridConfigurationKey configurationKey = current.Map.GridBinding.Key;
            bool isBlocked = blockAll || ContainsScope(blockedScopes, configurationKey, current.MapId);
            bool requiresRecoveryBaseline = resnapshotAll
                || ContainsScope(resnapshotScopes, configurationKey, current.MapId)
                || EventsRequireBaseline(
                    events,
                    configurationKey,
                    current.Map.DefaultCell.HasValue,
                    !current.IsMaterialized && current.Map.GridName == null);
            bool operationChanged = !current.IsMaterialized
                && IsOperationChanged(changes, changeCount, current.MapId);
            bool requiresBaseline = requiresRecoveryBaseline || operationChanged;
            if (isBlocked || !requiresBaseline)
                continue;
            NavigationMapInstance? prior = null;
            bool isDelta = !requiresRecoveryBaseline
                && IsCellOverlayOnlyChanged(changes, changeCount, current.MapId)
                && previousGraph.TryGetMap(current.MapId, out prior)
                && prior.IsMaterialized;
            baselineRebuilds.TryGetValue(
                current.MapId,
                out NavigationBaselineRebuild? rebuild);
            if (rebuild != null && !rebuild.Matches(current))
            {
                RemoveBaselineRebuild(
                    ref baselineRebuilds,
                    current.MapId,
                    rebuild,
                    ref rebuildRetainedBytes,
                    ref rebuildPersistentPages);
                rebuild = null;
            }
            if (rebuild != null
                && rebuild.TryGetCompletedCapture(
                    out NavigationGridBaselineCapture readyCapture))
            {
                baselineCaptures[mapIndex] = readyCapture;
                continue;
            }
            if (rebuild != null)
                isDelta = false;
            int addressCount;
            bool requiresDefaultDiscovery = !isDelta && current.Map.DefaultCell.HasValue;
            if (isDelta)
            {
                if (!current.TryCopyNewCanonicalAddresses(
                        prior!,
                        baselineAddressScratch,
                        out addressCount))
                {
                    isDelta = false;
                    addressCount = 0;
                }
            }
            else if (rebuild == null && !requiresDefaultDiscovery)
            {
                addressCount = current.AddressCount <= remainingBaselineAddresses
                    ? current.CopyCanonicalAddresses(baselineAddressScratch)
                    : 0;
            }
            else
            {
                addressCount = 0;
            }

            bool requiresChunkedBaseline = !isDelta
                && (requiresDefaultDiscovery
                    || rebuild != null
                    || current.AddressCount > remainingBaselineAddresses);
            if (!requiresChunkedBaseline && addressCount <= remainingBaselineAddresses)
            {
                bool consumed = maintenanceMeter.TryConsumeBaselineAddresses(addressCount);
                System.Diagnostics.Debug.Assert(consumed,
                    "The capture is bounded by the meter's remaining baseline addresses.");
                remainingBaselineAddresses -= addressCount;
                System.Diagnostics.Debug.Assert(addressCount > 0 || !isDelta,
                    "a nonmaterialized cell-only delta owns at least one new canonical address");
                current.Map.TryCaptureBaseline(
                    world,
                    baselineAddressScratch.Slice(0, addressCount),
                    out GridNavigationBaseline? baseline);
                baselineCaptures[mapIndex] = new NavigationGridBaselineCapture(
                    addressCount,
                    baseline,
                    isDelta);
            }
            else
            {
                if (!isDelta)
                {
                    if (rebuild == null)
                    {
                        var proposed = new NavigationBaselineRebuild(current);
                        if (TryAddBaselineRebuild(
                                ref baselineRebuilds,
                                proposed,
                                RetainedBytes,
                                PersistentPageCount,
                                maximumActiveSnapshotBytes,
                                maximumPersistentGraphPages,
                                ref rebuildRetainedBytes,
                                ref rebuildPersistentPages))
                        {
                            rebuild = proposed;
                        }
                    }
                    if (rebuild != null && !rebuild.RequiresCoveredDiscovery)
                    {
                        long beforeBytes = rebuild.RetainedBytes;
                        int beforePages = rebuild.PersistentPageCount;
                        long otherBytes = rebuildRetainedBytes - beforeBytes;
                        int otherPages = rebuildPersistentPages - beforePages;
                        long maximumRebuildBytes = Math.Max(
                            0,
                            maximumActiveSnapshotBytes - RetainedBytes - otherBytes);
                        int maximumRebuildPages = Math.Max(
                            0,
                            maximumPersistentGraphPages - PersistentPageCount - otherPages);
                        int consumed = rebuild.Advance(
                            world,
                            current,
                            remainingBaselineAddresses,
                            maximumRebuildBytes,
                            maximumRebuildPages,
                            baselineAddressScratch,
                            baselineCoveredAddressScratch,
                            out NavigationGridBaselineCapture completedCapture,
                            out bool completed);
                        rebuildRetainedBytes = checked(
                            rebuildRetainedBytes - beforeBytes + rebuild.RetainedBytes);
                        rebuildPersistentPages = checked(
                            rebuildPersistentPages - beforePages + rebuild.PersistentPageCount);
                        maintenanceMeter.TryConsumeBaselineAddresses(consumed);
                        remainingBaselineAddresses -= consumed;
                        if (completed)
                        {
                            baselineCaptures[mapIndex] = completedCapture;
                            continue;
                        }
                    }
                }
                NavigationGridGenerationIdentity deferredIdentity = current.GridIdentity;
                if (!deferredIdentity.IsValid
                    && previousGraph.TryGetMap(current.MapId, out NavigationMapInstance deferredPrior))
                {
                    deferredIdentity = deferredPrior.GridIdentity;
                }
                if (deferredScopeCount < deferredScopes.Length)
                {
                    deferredScopes[deferredScopeCount++] = new NavigationGridChangeScope(
                        configurationKey,
                        deferredIdentity.WorldSpawnToken,
                        deferredIdentity.GridIndex,
                        deferredIdentity.GridSpawnToken,
                        current.Map.GridName == null ? null : current.MapId);
                }
                else
                {
                    deferredScopes[..deferredScopeCount].Clear();
                    deferredScopeCount = 0;
                    deferAll = true;
                }
            }
        }
        return affectedCount;
    }

    private static bool TryAddBaselineRebuild(
        ref PersistentStringMap<NavigationBaselineRebuild> rebuilds,
        NavigationBaselineRebuild rebuild,
        long graphRetainedBytes,
        int graphPersistentPages,
        long maximumRetainedBytes,
        int maximumPersistentPages,
        ref long rebuildRetainedBytes,
        ref int rebuildPersistentPages)
    {
        PersistentStringMap<NavigationBaselineRebuild> next = rebuilds.Set(
            rebuild.MapId,
            rebuild);
        long priorRegistryBytes = rebuilds.Count == 0 ? 0 : rebuilds.RetainedBytes;
        int priorRegistryPages = rebuilds.Count == 0
            ? 0
            : 1 + rebuilds.PersistentNodeCount;
        long nextRetainedBytes = checked(
            rebuildRetainedBytes
            - priorRegistryBytes
            + next.RetainedBytes
            + rebuild.RetainedBytes);
        int nextPersistentPages = checked(
            rebuildPersistentPages
            - priorRegistryPages
            + 1
            + next.PersistentNodeCount
            + rebuild.PersistentPageCount);
        if (graphRetainedBytes > maximumRetainedBytes - nextRetainedBytes
            || graphPersistentPages > maximumPersistentPages - nextPersistentPages)
        {
            return false;
        }

        rebuilds = next;
        rebuildRetainedBytes = nextRetainedBytes;
        rebuildPersistentPages = nextPersistentPages;
        return true;
    }

    private static void RemoveBaselineRebuild(
        ref PersistentStringMap<NavigationBaselineRebuild> rebuilds,
        string mapId,
        NavigationBaselineRebuild rebuild,
        ref long rebuildRetainedBytes,
        ref int rebuildPersistentPages)
    {
        GetBaselineRebuildRegistryFootprint(
            rebuilds,
            out long priorRegistryBytes,
            out int priorRegistryPages);
        PersistentStringMap<NavigationBaselineRebuild> next = rebuilds.Remove(mapId, out _);
        GetBaselineRebuildRegistryFootprint(
            next,
            out long nextRegistryBytes,
            out int nextRegistryPages);
        rebuildRetainedBytes = checked(
            rebuildRetainedBytes
            - priorRegistryBytes
            - rebuild.RetainedBytes
            + nextRegistryBytes);
        rebuildPersistentPages = checked(
            rebuildPersistentPages
            - priorRegistryPages
            - rebuild.PersistentPageCount
            + nextRegistryPages);
        rebuilds = next;
    }

    internal static void GetBaselineRebuildRegistryFootprint(
        PersistentStringMap<NavigationBaselineRebuild> rebuilds,
        out long retainedBytes,
        out int persistentPages)
    {
        bool hasRebuilds = rebuilds.Count != 0;
        retainedBytes = hasRebuilds ? rebuilds.RetainedBytes : 0;
        persistentPages = hasRebuilds ? 1 + rebuilds.PersistentNodeCount : 0;
    }

    internal NavigationWorldGraph ApplyMaintenanceSnapshot(
        long worldSpawnToken,
        NavigationWorldGraph previousGraph,
        ReadOnlySpan<NavigationGridChange> events,
        ReadOnlySpan<NavigationGridChangeScope> resnapshotScopes,
        bool resnapshotAll,
        ReadOnlySpan<NavigationGridChangeScope> blockedScopes,
        bool blockAll,
        NavigationOperationFrameChange[] changes,
        int changeCount,
        NavigationGridBaselineCapture[] baselineCaptures,
        int[] affectedOrdinals,
        int affectedCount,
        long graphVersion)
    {
        NavigationInstanceDirectory changed = _instances;
        long retainedBytes = RetainedBytes;
        int persistentPages = PersistentPageCount;
        for (int affectedIndex = 0; affectedIndex < affectedCount; affectedIndex++)
        {
            int mapIndex = affectedOrdinals[affectedIndex];
            NavigationMapInstance current = changed.Get(mapIndex);
            GridConfigurationKey configurationKey = current.Map.GridBinding.Key;
            bool isBlocked = blockAll || ContainsScope(blockedScopes, configurationKey, current.MapId);
            bool requiresRecoveryBaseline = resnapshotAll
                || ContainsScope(resnapshotScopes, configurationKey, current.MapId)
                || EventsRequireBaseline(
                    events,
                    configurationKey,
                    current.Map.DefaultCell.HasValue,
                    !current.IsMaterialized && current.Map.GridName == null);
            bool requiresBaseline = requiresRecoveryBaseline
                || (!current.IsMaterialized && IsOperationChanged(changes, changeCount, current.MapId));
            NavigationMapInstance next;
            if (isBlocked)
            {
                next = current.FailClosed(graphVersion);
            }
            else if (!requiresBaseline)
            {
                next = current.ApplyBatch(worldSpawnToken, events, false, graphVersion);
            }
            else if (!requiresRecoveryBaseline
                && IsCellOverlayOnlyChanged(changes, changeCount, current.MapId)
                && previousGraph.TryGetMap(current.MapId, out NavigationMapInstance prior))
            {
                next = current.MaterializeDelta(
                    prior,
                    baselineCaptures[mapIndex],
                    graphVersion).ApplyBatch(worldSpawnToken, events, false, graphVersion);
            }
            else
            {
                next = current.Materialize(baselineCaptures[mapIndex], graphVersion);
            }
            if (!ReferenceEquals(current, next))
            {
                retainedBytes = checked(retainedBytes - current.RetainedBytes + next.RetainedBytes);
                persistentPages += next.PersistentPageCount - current.PersistentPageCount;
                NavigationInstanceDirectory nextDirectory = changed.Set(current.MapId, next, current, out _, out _);
                retainedBytes = checked(retainedBytes - changed.RetainedBytes + nextDirectory.RetainedBytes);
                persistentPages += nextDirectory.PersistentPageCount - changed.PersistentPageCount;
                changed = nextDirectory;
            }
        }
        if (ReferenceEquals(changed, _instances))
            return this;
        var updated = new NavigationWorldGraph(
                graphVersion,
                changed,
                AreaCatalog,
                _mapIndex,
                SurfaceComponents,
                _explicitConnections,
                _automaticSeams,
                _transitionPages,
                TransitionRules,
                _closedStructuralComponents,
                _additionalClosedStructuralComponents,
                _allStructuralComponentsClosed,
                retainedBytes,
                persistentPages);
        return updated;
    }

    private int CollectAffectedMaps(
        ReadOnlySpan<NavigationGridChange> events,
        ReadOnlySpan<NavigationGridChangeScope> resnapshotScopes,
        bool resnapshotAll,
        ReadOnlySpan<NavigationGridChangeScope> blockedScopes,
        bool blockAll,
        NavigationOperationFrameChange[] changes,
        int changeCount,
        int[] ordinals,
        int[] stamps,
        ref int stamp)
    {
        if (++stamp == 0)
        {
            Array.Clear(stamps, 0, stamps.Length);
            stamp = 1;
        }

        int count = 0;
        bool all = resnapshotAll || blockAll;
        for (int i = 0; i < events.Length && !all; i++)
        {
            if (events[i].ChangeKind == GridEventKind.WorldReset)
            {
                all = true;
                break;
            }
            MarkConfiguration(events[i].ConfigurationKey, ordinals, ref count, stamps, stamp);
        }

        for (int i = 0; i < resnapshotScopes.Length && !all; i++)
            MarkConfiguration(resnapshotScopes[i].ConfigurationKey, ordinals, ref count, stamps, stamp);
        for (int i = 0; i < blockedScopes.Length && !all; i++)
            MarkConfiguration(blockedScopes[i].ConfigurationKey, ordinals, ref count, stamps, stamp);
        MarkOperationChanges(changes, changeCount, ordinals, ref count, stamps, stamp);

        if (all)
        {
            count = _instances.Count;
            for (int i = 0; i < count; i++)
                ordinals[i] = i;
        }
        else
            Array.Sort(ordinals, 0, count);
        return count;
    }

    private void MarkOperationChanges(
        NavigationOperationFrameChange[] changes,
        int changeCount,
        int[] ordinals,
        ref int count,
        int[] stamps,
        int stamp)
    {
        for (int i = 0; i < changeCount; i++)
        {
            NavigationOperationFrameChange change = changes[i];
            if (change.Kind == NavigationOperationFrameChangeKind.MapCommit)
            {
                MarkMapId(change.MapId!, ordinals, ref count, stamps, stamp);
                continue;
            }
            if (change.Kind != NavigationOperationFrameChangeKind.Overlay)
                continue;
            ReadOnlySpan<NavigationMapOverlayDelta> deltas = change.PreparedOverlay!.Transaction.MapSpan;
            for (int delta = 0; delta < deltas.Length; delta++)
                MarkMapId(deltas[delta].MapId, ordinals, ref count, stamps, stamp);
        }
    }

    private void MarkMapId(
        string mapId,
        int[] ordinals,
        ref int count,
        int[] stamps,
        int stamp)
    {
        int ordinal = FindMapOrdinal(mapId);
        TryMarkOrdinal(ordinal, ordinals, ref count, stamps, stamp);
    }

    private void MarkConfiguration(
        GridConfigurationKey key,
        int[] ordinals,
        ref int count,
        int[] stamps,
        int stamp)
    {
        _mapIndex.GetGeometryRange(key, out int start, out int end);
        for (int i = start; i < end; i++)
        {
            string mapId = _mapIndex.GetValueAt(i);
            int ordinal = FindMapOrdinal(mapId);
            TryMarkOrdinal(ordinal, ordinals, ref count, stamps, stamp);
        }
    }

    internal static bool TryMarkOrdinal(
        int ordinal,
        int[] ordinals,
        ref int count,
        int[] stamps,
        int stamp)
    {
        if (ordinal < 0 || stamps[ordinal] == stamp)
            return false;
        stamps[ordinal] = stamp;
        ordinals[count++] = ordinal;
        return true;
    }

    private static bool ContainsScope(
        ReadOnlySpan<NavigationGridChangeScope> scopes,
        GridConfigurationKey key, string mapId)
    {
        for (int i = 0; i < scopes.Length; i++)
        {
            if (scopes[i].Covers(key, mapId))
                return true;
        }
        return false;
    }

    private static bool EventsRequireBaseline(
        ReadOnlySpan<NavigationGridChange> events,
        GridConfigurationKey key,
        bool discoverDefaultPresence,
        bool recoverAmbiguousBinding)
    {
        for (int i = 0; i < events.Length; i++)
        {
            if ((events[i].ChangeKind == GridEventKind.GridAdded
                    || (recoverAmbiguousBinding && events[i].ChangeKind == GridEventKind.GridRemoved)
                    || events[i].ChangeKind == GridEventKind.GridChanged
                    || discoverDefaultPresence
                        && (events[i].ChangeKind == GridEventKind.SparseVoxelAdded
                            || events[i].ChangeKind == GridEventKind.SparseVoxelRemoved))
                && events[i].ConfigurationKey.Equals(key))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsOperationChanged(
        NavigationOperationFrameChange[] changes,
        int changeCount,
        string mapId)
    {
        for (int i = 0; i < changeCount; i++)
        {
            NavigationOperationFrameChange change = changes[i];
            if (change.Kind == NavigationOperationFrameChangeKind.MapCommit)
            {
                if (string.Equals(change.MapId, mapId, StringComparison.Ordinal))
                    return true;
                continue;
            }
            if (change.Kind != NavigationOperationFrameChangeKind.Overlay)
                continue;
            ReadOnlySpan<NavigationMapOverlayDelta> deltas = change.PreparedOverlay!.Transaction.MapSpan;
            for (int delta = 0; delta < deltas.Length; delta++)
            {
                if (string.Equals(deltas[delta].MapId, mapId, StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    private static bool IsCellOverlayOnlyChanged(
        NavigationOperationFrameChange[] changes,
        int changeCount,
        string mapId)
    {
        bool found = false;
        for (int i = 0; i < changeCount; i++)
        {
            NavigationOperationFrameChange change = changes[i];
            if (change.Kind == NavigationOperationFrameChangeKind.MapCommit
                && string.Equals(change.MapId, mapId, StringComparison.Ordinal))
            {
                return false;
            }
            if (change.Kind != NavigationOperationFrameChangeKind.Overlay)
                continue;
            ReadOnlySpan<NavigationMapOverlayDelta> deltas = change.PreparedOverlay!.Transaction.MapSpan;
            for (int delta = 0; delta < deltas.Length; delta++)
            {
                if (string.Equals(deltas[delta].MapId, mapId, StringComparison.Ordinal))
                    found = true;
            }
        }
        return found;
    }
}
