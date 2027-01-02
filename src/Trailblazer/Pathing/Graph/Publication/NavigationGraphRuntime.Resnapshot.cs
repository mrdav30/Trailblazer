//=======================================================================
// NavigationGraphRuntime.Resnapshot.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <content>Tracks uncovered changes and rebuilds baselines before clearing blocked scopes.</content>
internal sealed partial class NavigationGraphRuntime
{
    private void MaintainSnapshot()
    {
        _publicationEventCount = _ingress.DetachInto(
            _maintenanceEvents.AsSpan(0, _maintenanceMeter.RemainingEnvelopes),
            _blockedScopes,
            out _publicationBlockedScopeCount,
            out _publicationBlockAll,
            out bool topologyLifecycleCoverageLost);
        bool overlaps = _world.MayHaveOverlappingRegistrations;
        _automaticSeamFullRebuildPending |= RequiresOverlapSeamRebuild(_snapshotGraph,
            _maintenanceEvents.AsSpan(0, _publicationEventCount), overlaps, _previousSnapshotHadOverlap,
            _publicationBlockAll, _publicationBlockedScopeCount);
        _previousSnapshotHadOverlap = overlaps;
        if (topologyLifecycleCoverageLost
            || (!_snapshotStartsAutomaticSeamLifecycle
                && ContainsTopologyLifecycle(_maintenanceEvents, _publicationEventCount)))
        {
            _automaticSeamFullRebuildPending = true;
        }
        _maintenanceMeter.TryConsumeEnvelopes(_publicationEventCount);
        _resnapshotScopes.AsSpan(0, _publicationResnapshotScopeCount).Clear();
        _deferredScopes.AsSpan(0, _snapshotDeferredScopeCount).Clear();
        _publicationResnapshotScopeCount = PrepareResnapshotScopes(
            _publicationBlockedScopeCount,
            _publicationBlockAll);
        _publicationResnapshotAll = _priorBlockAll && !_publicationBlockAll;
        _snapshotWorldSpawnToken = _world.SpawnToken;
        long retainedWorkBytes = checked(
            _operations.RetainedOperationWorkBytes
            + (_compositionWork?.RetainedBytes ?? 0L));
        int retainedWorkPages = checked(
            _operations.RetainedOperationWorkPageCount
            + (_compositionWork?.PersistentPageCount ?? 0));
        long maximumGraphBytes = Math.Max(0L, _maxActiveSnapshotBytes - retainedWorkBytes);
        int maximumGraphPages = Math.Max(0, _maxPersistentGraphPages - retainedWorkPages);
        _snapshotAffectedCount = _snapshotGraph.CaptureMaintenanceSnapshot(
            _world,
            _snapshotPreviousGraph,
            _maintenanceEvents.AsSpan(0, _publicationEventCount),
            _resnapshotScopes.AsSpan(0, _publicationResnapshotScopeCount),
            _publicationResnapshotAll,
            _blockedScopes.AsSpan(0, _publicationBlockedScopeCount),
            _publicationBlockAll,
            _snapshotChanges,
            _snapshotChangeCount,
            _maintenanceMeter,
            maximumGraphBytes,
            maximumGraphPages,
            _baselineCaptures,
            ref _baselineRebuilds,
            _baselineAddressScratch,
            _deferredScopes,
            out _snapshotDeferredScopeCount,
            out _snapshotDeferAll,
            _affectedMapOrdinals,
            _affectedMapStamps,
            ref _affectedMapStamp,
            out _lastAffectedMapCollectionCount);
    }

    private void AdvanceCoveredBaselineRebuilds(NavigationWorldGraph graph)
    {
        int remainingAddresses = _maintenanceMeter.RemainingBaselineAddresses;
        if (remainingAddresses == 0 || _baselineRebuilds.Count == 0)
            return;
        NavigationBaselineRebuild.GetRetainedTotals(
            _baselineRebuilds,
            out long totalBytes,
            out int totalPages);
        for (int i = 0; i < _baselineRebuilds.Count && remainingAddresses > 0; i++)
        {
            NavigationBaselineRebuild rebuild = _baselineRebuilds.GetValueAt(i);
            if (!rebuild.RequiresCoveredDiscovery
                || rebuild.IsComplete)
            {
                continue;
            }
            bool mapFound = graph.TryGetMap(
                rebuild.MapId,
                out NavigationMapInstance instance);
            System.Diagnostics.Debug.Assert(
                mapFound && rebuild.Matches(instance),
                "An inspectable covered-baseline rebuild retains the exact live map generation that owns it.");
            long beforeBytes = rebuild.RetainedBytes;
            int beforePages = rebuild.PersistentPageCount;
            long maximumBytes = Math.Max(
                0L,
                _maxActiveSnapshotBytes - graph.RetainedBytes - (totalBytes - beforeBytes));
            int maximumPages = Math.Max(
                0,
                _maxPersistentGraphPages - graph.PersistentPageCount - (totalPages - beforePages));
            int consumed = rebuild.Advance(
                _world,
                instance,
                remainingAddresses,
                maximumBytes,
                maximumPages,
                _baselineAddressScratch,
                out _,
                out _);
            totalBytes = checked(totalBytes - beforeBytes + rebuild.RetainedBytes);
            totalPages = checked(totalPages - beforePages + rebuild.PersistentPageCount);
            _maintenanceMeter.TryConsumeBaselineAddresses(consumed);
            remainingAddresses -= consumed;
        }
    }

    private int PrepareResnapshotScopes(int blockedScopeCount, bool blockAll)
    {
        if (_priorBlockAll || blockAll)
            return 0;

        int count = 0;
        for (int i = 0; i < _priorBlockedScopeCount; i++)
        {
            NavigationGridChangeScope prior = _priorBlockedScopes[i];
            if (!ContainsScope(_blockedScopes, blockedScopeCount, prior))
                _resnapshotScopes[count++] = prior;
        }
        return count;
    }

    private void CommitBlockedScopes(
        int blockedScopeCount,
        bool blockAll,
        int deferredScopeCount,
        bool deferAll)
    {
        _priorBlockedScopes.AsSpan(0, _priorBlockedScopeCount).Clear();
        if (blockAll || deferAll)
        {
            _priorBlockedScopeCount = 0;
            _priorBlockAll = true;
            return;
        }

        _priorBlockedScopeCount = MergeBlockedScopes(
            _blockedScopes,
            blockedScopeCount,
            _deferredScopes,
            deferredScopeCount,
            _priorBlockedScopes,
            out _priorBlockAll);
    }

    internal static int MergeBlockedScopes(
        NavigationGridChangeScope[] blockedScopes,
        int blockedScopeCount,
        NavigationGridChangeScope[] deferredScopes,
        int deferredScopeCount,
        NavigationGridChangeScope[] destination,
        out bool blockAll)
    {
        System.Diagnostics.Debug.Assert(blockedScopeCount <= destination.Length,
            "The runtime sizes blocked-scope capture to its committed-scope capacity.");
        int count = 0;
        for (int i = 0; i < blockedScopeCount; i++)
            destination[count++] = blockedScopes[i];
        for (int i = 0; i < deferredScopeCount; i++)
        {
            NavigationGridChangeScope deferred = deferredScopes[i];
            if (ContainsScope(destination, count, deferred))
                continue;
            if (count == destination.Length)
            {
                destination.AsSpan(0, count).Clear();
                blockAll = true;
                return 0;
            }
            destination[count++] = deferred;
        }
        blockAll = false;
        return count;
    }

    private static bool ContainsScope(
        NavigationGridChangeScope[] scopes,
        int count,
        in NavigationGridChangeScope sought)
    {
        for (int i = 0; i < count; i++)
        {
            if (scopes[i].Covers(sought.ConfigurationKey, sought.MapId))
                return true;
        }
        return false;
    }

    internal void EnqueueCommittedChange(GridEventInfo eventInfo)
    {
        if (_disposed || eventInfo.WorldSpawnToken != _world.SpawnToken)
            return;
        _ingress.Enqueue(eventInfo);
    }

    private void MarkResnapshotRequired()
    {
        _ingress.MarkResnapshotRequired();
    }

    private void MarkSafetyPendingIf(bool required)
    {
        if (required)
            _store.MarkSafetyPending();
    }

    private void ClearSafetyPendingAfterExactResnapshot()
    {
        System.Diagnostics.Debug.Assert(!_publicationResnapshotAll || !_publicationBlockAll);
        if (CanClearSafetyPendingAfterSnapshot(
                _store.IsSafetyPending,
                _publicationResnapshotAll,
                _publicationBlockedScopeCount,
                _snapshotDeferAll,
                _snapshotDeferredScopeCount))
        {
            _store.ClearSafetyPending();
        }
    }

    internal static bool CanClearSafetyPendingAfterSnapshot(
        bool safetyPending,
        bool resnapshotAll,
        int blockedScopeCount,
        bool deferAll,
        int deferredScopeCount) => safetyPending
        && resnapshotAll
        && blockedScopeCount == 0
        && !deferAll
        && deferredScopeCount == 0;

    private void RequeuePublicationEvents()
    {
        _ingress.RequeuePrefix(_maintenanceEvents.AsSpan(0, _publicationEventCount));
    }

    private void DrainSafetyPrefixUnderPressure()
    {
        int count = _ingress.DetachInto(
            _maintenanceEvents,
            _blockedScopes,
            out int blockedScopeCount,
            out bool blockAll,
            out bool topologyLifecycleCoverageLost);
        _maintenanceMeter.TryConsumeEnvelopes(count);
        if (topologyLifecycleCoverageLost
            || ContainsTopologyLifecycle(_maintenanceEvents, count))
        {
            _automaticSeamFullRebuildPending = true;
        }
        bool requiresResnapshot = count != 0 || blockedScopeCount != 0 || blockAll;
        MarkSafetyPendingIf(requiresResnapshot);
        if (requiresResnapshot)
        {
            // Snapshot admission is already closed by the store while bounded leased generations
            // prevent publication. Drain a bounded final-state prefix now, then require an exact
            // baseline before any affected scope can reopen once publication pressure clears.
            _ingress.MarkResnapshotRequired();
        }
    }

    private static bool ContainsTopologyLifecycle(NavigationGridChange[] events, int count)
    {
        for (int i = 0; i < count; i++)
        {
            GridEventKind kind = events[i].ChangeKind;
            if (kind == GridEventKind.GridAdded
                || kind == GridEventKind.GridRemoved
                || kind == GridEventKind.WorldReset)
            {
                return true;
            }
        }
        return false;
    }

    private void ClearBaselineCaptures()
    {
        for (int i = 0; i < _snapshotAffectedCount; i++)
            _baselineCaptures[_affectedMapOrdinals[i]] = default;
    }

    private void ClearBaselineScopeReferences()
    {
        _priorBlockedScopes.AsSpan(0, _priorBlockedScopeCount).Clear();
        _resnapshotScopes.AsSpan(0, _publicationResnapshotScopeCount).Clear();
        _deferredScopes.AsSpan(0, _snapshotDeferredScopeCount).Clear();
    }

    private void RemoveCompletedBaselineRebuilds()
    {
        for (int i = _baselineRebuilds.Count - 1; i >= 0; i--)
        {
            NavigationBaselineRebuild rebuild = _baselineRebuilds.GetValueAt(i);
            if (rebuild.IsComplete)
                _baselineRebuilds = _baselineRebuilds.Remove(rebuild.MapId, out _);
        }
    }
}
