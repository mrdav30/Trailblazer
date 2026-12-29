//=======================================================================
// NavigationGraphRuntime.AutomaticSeams.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <content>Detects changes that require automatic seam work and advances or restarts the affected lifecycle.</content>
internal sealed partial class NavigationGraphRuntime
{
    internal static AutomaticSeamAdvanceDisposition ClassifyAutomaticSeamAdvance(
        AdvanceStatus status)
    {
        if (status == AdvanceStatus.Progressed)
            return AutomaticSeamAdvanceDisposition.Continue;
        if (status == AdvanceStatus.Blocked)
            return AutomaticSeamAdvanceDisposition.Retain;
        return status == AdvanceStatus.Complete
            ? AutomaticSeamAdvanceDisposition.Complete
            : AutomaticSeamAdvanceDisposition.Restart;
    }

    internal static bool RequiresOverlapSeamRebuild(NavigationWorldGraph graph, ReadOnlySpan<NavigationGridChange> changes,
        bool overlaps, bool previousOverlap, bool blockAll, int blockedScopes)
    {
        if (graph.MapCount == 0)
            return false;
        if (changes.IsEmpty)
            return overlaps && (blockAll || blockedScopes != 0);
        foreach (NavigationGridChange change in changes)
        {
            switch (change.ChangeKind)
            {
                case GridEventKind.GridAdded:
                case GridEventKind.GridRemoved:
                    if (overlaps || previousOverlap || graph.HasNamedBinding(change.ConfigurationKey))
                        return true;
                    break;
                case GridEventKind.SparseVoxelAdded:
                case GridEventKind.SparseVoxelRemoved:
                    if (overlaps)
                        return true;
                    break;
            }
        }
        return false;
    }

    private bool HasRelevantAutomaticSeamLifecycleEvent(
        NavigationWorldGraph source,
        NavigationWorldGraph prepared)
    {
        if (_automaticSeamFullRebuildPending)
            return true;
        for (int i = 0; i < _publicationEventCount; i++)
        {
            NavigationGridChange eventInfo = _maintenanceEvents[i];
            if (eventInfo.ChangeKind == GridEventKind.WorldReset)
            {
                if (source.MapCount != 0)
                    return true;
                continue;
            }
            GridForge.Configuration.GridConfigurationKey key =
                eventInfo.ConfigurationKey;
            if (eventInfo.ChangeKind == GridEventKind.GridRemoved
                && source.TryGetMapId(key, out _))
            {
                return true;
            }
            if (eventInfo.ChangeKind == GridEventKind.GridAdded
                && prepared.TryGetMapId(key, out _))
            {
                return true;
            }
        }
        return false;
    }

    private NavigationCandidatePublication StartAutomaticSeamLifecycle(
        NavigationWorldGraph current,
        NavigationWorldGraph prepared,
        long graphVersion)
    {
        NavigationWorldGraph closed = prepared.WithClosedStructuralComponents(
            NavigationSurfaceComponentKeySet.Empty,
            true,
            graphVersion);
        System.Diagnostics.Debug.Assert(IsWithinRetainedWorkCapacity(
                checked(
                    NavigationAutomaticSeamLifecycleWork.BaseRetainedBytes
                    + NavigationAutomaticSeamRefreshWork.FixedRetainedBytes),
                5,
                closed),
            "Successful materialized preparation strictly dominates the automatic-seam minimum retained-work envelope.");
        System.Diagnostics.Debug.Assert(!ReferenceEquals(current, closed),
            "Automatic seam lifecycle starts from a newly versioned closed candidate.");
        NavigationCandidatePublication publication = _store.TryPublish(closed);
        System.Diagnostics.Debug.Assert(
            publication == NavigationCandidatePublication.Published,
            "Maintenance preflight and retained-work bounds guarantee automatic-seam closure publication.");
        _store.SetSafetyPending(false);
        ApplyPublishedCandidate(
            publication,
            PublishedCandidateEffect.StartAutomaticSeam,
            automaticSeamGraph: closed);
        return publication;
    }

    private void MaintainAutomaticSeamLifecycle()
    {
        NavigationAutomaticSeamLifecycleWork work = _lifecycleWork!;
        GetLifecycleWorkAllowance(out long bytes, out int pages);
        AdvanceStatus status;
        while ((status = work.AdvanceOne(_maintenanceMeter, bytes, pages))
            == AdvanceStatus.Progressed)
        {
            // The cursor advanced a phase or consumed a unit of maintenance work.
        }

        switch (ClassifyAutomaticSeamAdvance(status))
        {
            case AutomaticSeamAdvanceDisposition.Restart:
                RestartAutomaticSeamLifecycle();
                break;
            case AutomaticSeamAdvanceDisposition.Complete:
                bool revalidated = work.RevalidateForPublication();
                bool withinCapacity = IsWithinRetainedWorkCapacity(0, 0, work.Result);
                System.Diagnostics.Debug.Assert(revalidated,
                    "A completed seam cursor is revalidated on the same deterministic maintenance boundary.");
                System.Diagnostics.Debug.Assert(withinCapacity,
                    "Completed automatic-seam work remains inside its exact retained-work allowance.");
                NavigationCandidatePublication publication = _store.TryPublish(work.Result);
                ApplyPublishedCandidate(
                    publication,
                    PublishedCandidateEffect.CompleteAutomaticSeam);
                break;
        }
    }

    private void GetLifecycleWorkAllowance(out long bytes, out int pages)
    {
        System.Diagnostics.Debug.Assert(_compositionWork == null,
            "Automatic-seam lifecycle work starts only from ingress reconciliation without operation composition ownership.");
        NavigationBaselineRebuild.GetRetainedTotals(
            _baselineRebuilds,
            out long rebuildBytes,
            out int rebuildPages);
        NavigationWorldGraph current = _store.Current;
        bytes = _maxActiveSnapshotBytes
            - current.RetainedBytes
            - rebuildBytes
            - _operations.RetainedOperationWorkBytes;
        pages = _maxPersistentGraphPages
            - current.PersistentPageCount
            - rebuildPages
            - _operations.RetainedOperationWorkPageCount;
    }

    private void RequeueAutomaticSeamLifecyclePrefix()
    {
        _ingress.RequeuePrefix(_maintenanceEvents.AsSpan(0, _lifecycleEventCount));
        _lifecycleEventCount = 0;
    }

    private void RestartAutomaticSeamLifecycle()
    {
        RequeueAutomaticSeamLifecyclePrefix();
        _lifecycleWork = null;
    }
}
