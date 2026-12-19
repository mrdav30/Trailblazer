//=======================================================================
// NavigationGraphRuntime.CandidatePublication.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Checks retained capacity, publishes a candidate root and rolls back rejected structural changes.</content>
internal sealed partial class NavigationGraphRuntime
{
    internal static void GetOwnedClosureBaselineAdditionalCapacity(
        NavigationSurfaceComponentKeySet? baseline,
        NavigationWorldGraph ownerGraph,
        out long retainedBytes,
        out int persistentPages)
    {
        if (baseline == null
            || ReferenceEquals(baseline, NavigationSurfaceComponentKeySet.Empty)
            || ownerGraph.RetainsClosedComponentRoot(baseline))
        {
            retainedBytes = 0;
            persistentPages = 0;
            return;
        }
        retainedBytes = baseline.RetainedBytes;
        persistentPages = baseline.PersistentPageCount;
    }

    internal static bool IsRetainedWorkWithinCapacity(
        long rootBytes,
        int rootPages,
        long workBytes,
        int workPages,
        long rebuildBytes,
        int rebuildPages,
        long maximumBytes,
        int maximumPages)
    {
        System.Diagnostics.Debug.Assert(workPages >= 0);
        System.Diagnostics.Debug.Assert(rebuildPages >= 0);
        long retainedPages = (long)rootPages + workPages + rebuildPages;
        return rootBytes <= maximumBytes
            && workBytes <= maximumBytes - rootBytes
            && rebuildBytes <= maximumBytes - rootBytes - workBytes
            && retainedPages <= maximumPages;
    }

    private NavigationCandidatePublication PublishCandidate(
        NavigationOperationCandidate candidate,
        NavigationAreaCatalog areaCatalog,
        NavigationOperationFrameChange[] changes,
        int changeCount)
    {
        if (_compositionWork != null)
        {
            if (_compositionWork.RequiresAllClosePublication) return PublishAllCompositionClosureAndDefer(_compositionWork);
            if (_compositionWork.RequiresAffectedClosurePublication)
            {
                if (!_compositionWork.RevalidateAutomaticSeamsForPublication()) return NavigationCandidatePublication.Deferred;
                return PublishAffectedCompositionClosureAndDefer(_compositionWork);
            }
            GetCompositionWorkAllowance(out long resumedBytes, out int resumedPages);
            if (!_compositionWork.Advance(
                    _maintenanceMeter,
                    resumedBytes,
                    resumedPages,
                    out bool resumedCapacityExceeded))
            {
                System.Diagnostics.Debug.Assert(
                    !_compositionWork.RequiresAllClosePublication,
                    "Affected closure publication follows completed seam capture; incomplete advancement cannot invalidate that completed cursor.");
                if (resumedCapacityExceeded) return RollbackCompositionForCapacityRejection();
                System.Diagnostics.Debug.Assert(IsWithinRetainedWorkCapacity(
                        GetCombinedCompositionWorkBytes(_compositionWork, _store.Current),
                        GetCombinedCompositionWorkPages(_compositionWork, _store.Current)),
                    "A non-capacity blocked advance remains inside its exact unchanged-root allowance.");
                return NavigationCandidatePublication.Deferred;
            }
            if (!_compositionWork.RevalidateAutomaticSeamsForPublication())
            {
                System.Diagnostics.Debug.Assert(
                    _compositionWork.RequiresAllClosePublication,
                    "Failed completed-work revalidation invalidates an affected-closure owner and requires all-close republication.");
                return PublishAllCompositionClosureAndDefer(_compositionWork);
            }
            System.Diagnostics.Debug.Assert(IsWithinRetainedWorkCapacity(
                    GetCombinedCompositionWorkBytes(_compositionWork, _store.Current),
                    GetCombinedCompositionWorkPages(_compositionWork, _store.Current)),
                "Completed revalidated work has not grown since its exact advance allowance check.");
            long completedVersion = checked(_store.Current.GraphVersion + 1);
            NavigationWorldGraph completed = _compositionWork.Result.WithAreaCatalog(
                areaCatalog,
                completedVersion).WithGraphVersion(completedVersion);
            completed = PreservePriorStructuralClosures(completed);
            if (!completed.IsWithinDynamicSlotCapacity(_maxDynamicSlotsPerMap, _maxDynamicSlots)) return RollbackCompositionForCapacityRejection();
            NavigationCandidatePublication completedPublication = ReconcileAndPublish(
                completed,
                changes,
                changeCount,
                completedVersion);
            if (completedPublication == NavigationCandidatePublication.PermanentCapacity) return RollbackCompositionForCapacityRejection();
            ApplyPublishedCandidate(
                completedPublication,
                PublishedCandidateEffect.CompleteComposition);
            return completedPublication;
        }

        NavigationWorldGraph current = _store.Current;
        long nextVersion = current.GraphVersion + 1;
        NavigationWorldGraph? completedStructural = null;
        if (changeCount > 0)
        {
            long minimumScratchBytes = NavigationStructuralCompositionWork.GetMinimumScratchBytes(
                current.MapCount,
                candidate.MapCount,
                changeCount,
                candidate.OverlayCellCount);
            int minimumScratchPages = NavigationStructuralCompositionWork.GetMinimumScratchPages(
                candidate.MapCount,
                candidate.OverlayCellCount);
            long candidateGrowthBytes = Math.Max(
                0L,
                candidate.RetainedBytes - current.RetainedBytes);
            int candidateGrowthPages = Math.Max(
                0,
                candidate.PersistentPageCount - current.PersistentPageCount);
            if (!IsWithinRetainedWorkCapacity(
                    checked(candidateGrowthBytes + minimumScratchBytes),
                    checked(candidateGrowthPages + minimumScratchPages))) return RejectInitialCompositionForCapacity();
            var work = new NavigationStructuralCompositionWork(
                _world,
                current,
                candidate,
                changes,
                changeCount);
            GetCompositionWorkAllowance(out long initialBytes, out int initialPages);
            if (!work.Advance(
                    _maintenanceMeter,
                    initialBytes,
                    initialPages,
                    out _))
            {
                NavigationSurfaceComponentKeySet closureBaseline =
                    _ownedStructuralClosureBaseline ?? current.ClosedStructuralComponents;
                bool closureBaselineAll = _ownedStructuralClosureBaseline == null
                    ? current.AreAllStructuralComponentsClosed
                    : _ownedStructuralClosureBaselineAll;
                NavigationWorldGraph closed = current.WithOwnedStructuralClosure(
                    closureBaseline,
                    work.AffectedComponents,
                    !work.IsChangedMapCaptureComplete || closureBaselineAll,
                    current.GraphVersion + 1);
                if (!IsWithinRetainedWorkCapacity(
                        GetCombinedCompositionWorkBytes(work, closed),
                        GetCombinedCompositionWorkPages(work, closed),
                        closed)) return RejectInitialCompositionForCapacity();
                CaptureOwnedStructuralClosureBaseline(current);
                System.Diagnostics.Debug.Assert(!ReferenceEquals(closed, current),
                    "An operation closure always advances the graph version.");
                NavigationCandidatePublication closedPublication = ReconcileAndPublish(
                    closed,
                    Array.Empty<NavigationOperationFrameChange>(),
                    0,
                    closed.GraphVersion);
                if (closedPublication != NavigationCandidatePublication.Published) return closedPublication;
                work.MarkInitialClosurePublished();
                _compositionWork = work;
                return NavigationCandidatePublication.Deferred;
            }
            completedStructural = PreservePriorStructuralClosures(work.Result);
        }
        NavigationWorldGraph next = changeCount == 0
            ? current.ReopenStructuralScopes(nextVersion)
            : completedStructural!;
        if (!next.IsWithinDynamicSlotCapacity(_maxDynamicSlotsPerMap, _maxDynamicSlots)) return RejectInitialCompositionForCapacity();
        NavigationCandidatePublication publication = ReconcileAndPublish(
            next.WithAreaCatalog(areaCatalog, nextVersion),
            changes,
            changeCount,
            nextVersion);
        ApplyPublishedCandidate(
            publication,
            PublishedCandidateEffect.CompleteComposition);
        return publication;
    }

    private bool IsWithinRetainedWorkCapacity(
        long workBytes,
        int workPages,
        NavigationWorldGraph? graph = null)
    {
        NavigationBaselineRebuild.GetRetainedTotals(
            _baselineRebuilds,
            out long rebuildBytes,
            out int rebuildPages);
        NavigationWorldGraph root = graph ?? _store.Current;
        // Conservative sum: persistent roots share pages, but double-counting is safer than
        // allowing aggregate active state to escape its configured ceiling.
        return IsRetainedWorkWithinCapacity(
            root.RetainedBytes,
            root.PersistentPageCount,
            workBytes,
            workPages,
            rebuildBytes,
            rebuildPages,
            _maxActiveSnapshotBytes,
            _maxPersistentGraphPages);
    }

    private bool TryRollbackCompositionClosure()
        => _automaticSeamFullRebuildPending || TryPublishReopenedStructuralScopes();

    private NavigationCandidatePublication RollbackCompositionForCapacityRejection()
    {
        bool rollbackCompleted = TryRollbackCompositionClosure();
        System.Diagnostics.Debug.Assert(rollbackCompleted,
            "A retained composition rolls back only after the maintenance writer preflight succeeds.");
        _compositionWork = null;
        return NavigationCandidatePublication.PermanentCapacity;
    }

    private NavigationCandidatePublication RejectInitialCompositionForCapacity()
    {
        System.Diagnostics.Debug.Assert(_compositionWork == null,
            "Initial composition capacity rejection cannot own retained composition work.");
        return NavigationCandidatePublication.PermanentCapacity;
    }

    private void CompleteCompositionPublication()
    {
        _compositionWork = null;
        ClearOwnedStructuralClosureBaseline();
    }

    private NavigationCandidatePublication PublishAffectedCompositionClosureAndDefer(
        NavigationStructuralCompositionWork work)
    {
        NavigationWorldGraph current = _store.Current;
        CaptureOwnedStructuralClosureBaseline(current);
        NavigationWorldGraph narrowed = CreateOwnedStructuralClosure(
            current,
            work.AffectedComponents,
            false,
            current.GraphVersion + 1);
        System.Diagnostics.Debug.Assert(!ReferenceEquals(current, narrowed),
            "Narrowing an owned all-close publication changes its closure root.");
        NavigationCandidatePublication publication = ReconcileAndPublish(
            narrowed,
            Array.Empty<NavigationOperationFrameChange>(),
            0,
            narrowed.GraphVersion);
        work.RecordAffectedClosurePublication(publication);
        return ContinueAfterRetainedClosure(publication);
    }

    private NavigationCandidatePublication PublishAllCompositionClosureAndDefer(
        NavigationStructuralCompositionWork work)
    {
        NavigationWorldGraph current = _store.Current;
        CaptureOwnedStructuralClosureBaseline(current);
        NavigationWorldGraph closed = current.WithClosedStructuralComponents(
            NavigationSurfaceComponentKeySet.Empty,
            true,
            current.GraphVersion + 1);
        System.Diagnostics.Debug.Assert(!ReferenceEquals(current, closed),
            "A stale affected closure must broaden before seam work restarts.");
        NavigationCandidatePublication publication = ReconcileAndPublish(
            closed,
            Array.Empty<NavigationOperationFrameChange>(),
            0,
            closed.GraphVersion);
        work.RecordAllClosePublication(publication);
        return ContinueAfterRetainedClosure(publication);
    }

    private void BeginOperationClosureRollback()
    {
        System.Diagnostics.Debug.Assert(_materializedComponentWork == null);
        System.Diagnostics.Debug.Assert(_lifecycleWork == null);
        System.Diagnostics.Debug.Assert(
            _automaticSeamFullRebuildPending
                || _publishedThisMaintenance
                || _ingress.HasPendingWork,
            "Terminal work begins rollback only while this maintenance pass still owns publication or ingress state.");
        _operationClosureRollbackPending = true;
    }

    private void ApplyOperationTerminalRollback(
        OperationTerminalDisposition disposition)
    {
        System.Diagnostics.Debug.Assert(disposition != OperationTerminalDisposition.None);
        if (disposition == OperationTerminalDisposition.ReleaseAndBeginRollback)
        {
            BeginOperationClosureRollback();
            return;
        }
        if (disposition == OperationTerminalDisposition.ReleaseAndTryReopen)
            TryCompleteOperationClosureRollback();
    }

    private void RejectDeferredOperationForCapacity()
    {
        _operations.RejectDeferredCapacity();
        _compositionWork = null;
        BeginOperationClosureRollback();
    }

    private void TryCompleteOperationClosureRollback()
    {
        _operationClosureRollbackPending = !TryPublishReopenedStructuralScopes();
    }

    private bool TryPublishReopenedStructuralScopes()
    {
        System.Diagnostics.Debug.Assert(!_automaticSeamFullRebuildPending);
        System.Diagnostics.Debug.Assert(!_publishedThisMaintenance);
        System.Diagnostics.Debug.Assert(
            _ownedStructuralClosureBaseline != null,
            "Only an operation-owned structural closure enters rollback.");
        NavigationWorldGraph current = _store.Current;
        NavigationWorldGraph reopened = current.WithClosedStructuralComponents(
            _ownedStructuralClosureBaseline!,
            _ownedStructuralClosureBaselineAll,
            current.GraphVersion + 1);
        System.Diagnostics.Debug.Assert(!ReferenceEquals(current, reopened),
            "An owned closure differs from the baseline it must restore.");
        NavigationCandidatePublication publication = _store.TryPublish(reopened);
        ApplyPublishedCandidate(
            publication,
            PublishedCandidateEffect.ReopenStructuralScopes);
        bool published = publication == NavigationCandidatePublication.Published;
        return published;
    }

    private void ApplyPublishedCandidate(
        NavigationCandidatePublication publication,
        PublishedCandidateEffect effect,
        NavigationMaterializedComponentWork? materializedWork = null,
        bool startsAutomaticSeamLifecycle = false,
        NavigationWorldGraph? automaticSeamGraph = null)
    {
        if (publication != NavigationCandidatePublication.Published)
            return;
        _publishedThisMaintenance = true;
        if (effect == PublishedCandidateEffect.InstallMaterialized)
        {
            System.Diagnostics.Debug.Assert(materializedWork != null);
            _materializedComponentWork = materializedWork;
            _materializedComponentWorkCompletesOperation =
                _operations.RetainedOperationWorkCount != 0;
            _materializedStartsAutomaticSeamLifecycle = startsAutomaticSeamLifecycle;
            return;
        }
        if (effect == PublishedCandidateEffect.CompleteMaterialized
            || effect == PublishedCandidateEffect.CompleteMaterializedWithinStructuralPublication)
        {
            _materializedComponentWork = null;
            _materializedComponentWorkCompletesOperation = false;
            _materializedStartsAutomaticSeamLifecycle = false;
            ClearBaselineCaptures();
            RemoveCompletedBaselineRebuilds();
            CommitBlockedScopes(
                _publicationBlockedScopeCount,
                _publicationBlockAll,
                _snapshotDeferredScopeCount,
                _snapshotDeferAll);
            ClearSafetyPendingAfterExactResnapshot();
            if (effect == PublishedCandidateEffect.CompleteMaterialized)
                ClearOwnedStructuralClosureBaseline();
            return;
        }
        if (effect == PublishedCandidateEffect.CompleteAutomaticSeam)
        {
            _lifecycleWork = null;
            _lifecycleEventCount = 0;
            _automaticSeamFullRebuildPending = false;
            _store.ClearSafetyPending();
            return;
        }
        if (effect == PublishedCandidateEffect.CompleteComposition)
        {
            CompleteCompositionPublication();
            return;
        }
        if (effect == PublishedCandidateEffect.ReopenStructuralScopes)
        {
            ClearOwnedStructuralClosureBaseline();
            return;
        }
        System.Diagnostics.Debug.Assert(
            effect == PublishedCandidateEffect.StartAutomaticSeam,
            "Every non-terminal published-candidate effect starts automatic-seam work.");
        System.Diagnostics.Debug.Assert(automaticSeamGraph != null);
        _lifecycleEventCount = _publicationEventCount;
        _lifecycleWork = new NavigationAutomaticSeamLifecycleWork(
            _world,
            automaticSeamGraph!,
            _maintenanceEvents,
            _lifecycleEventCount,
            _automaticSeamFullRebuildPending);
    }

    private void CaptureOwnedStructuralClosureBaseline(NavigationWorldGraph graph)
    {
        if (_ownedStructuralClosureBaseline != null)
            return;
        _ownedStructuralClosureBaseline = graph.ClosedStructuralComponents;
        _ownedStructuralClosureBaselineAll = graph.AreAllStructuralComponentsClosed;
    }

    private NavigationWorldGraph CreateOwnedStructuralClosure(
        NavigationWorldGraph graph,
        NavigationSurfaceComponentKeySet affected,
        bool closeAll,
        long graphVersion)
    {
        return graph.WithOwnedStructuralClosure(
            _ownedStructuralClosureBaseline!,
            affected,
            closeAll || _ownedStructuralClosureBaselineAll,
            graphVersion);
    }

    private NavigationWorldGraph PreservePriorStructuralClosures(
        NavigationWorldGraph graph) => _ownedStructuralClosureBaseline == null
            ? graph
            : graph.WithClosedStructuralComponents(
                _ownedStructuralClosureBaseline,
                _ownedStructuralClosureBaselineAll,
                graph.GraphVersion);

    private void ClearOwnedStructuralClosureBaseline()
    {
        _ownedStructuralClosureBaseline = null;
        _ownedStructuralClosureBaselineAll = false;
    }

    private bool IsOperationWithinRetainedWorkCapacity(long workBytes, int workPages) =>
        IsWithinRetainedWorkCapacity(workBytes, workPages);

    private long GetCombinedCompositionWorkBytes(
        NavigationStructuralCompositionWork work,
        NavigationWorldGraph ownerGraph) =>
        checked(
            work.RetainedBytes
            + _operations.RetainedOperationWorkBytes
            + GetOwnedClosureBaselineAdditionalRetainedBytes(ownerGraph));

    private int GetCombinedCompositionWorkPages(
        NavigationStructuralCompositionWork work,
        NavigationWorldGraph ownerGraph) =>
        checked(
            work.PersistentPageCount
            + _operations.RetainedOperationWorkPageCount
            + GetOwnedClosureBaselineAdditionalPersistentPages(ownerGraph));

    private long GetCombinedMaterializedWorkBytes(
        NavigationMaterializedComponentWork work)
    {
        System.Diagnostics.Debug.Assert(_lifecycleWork == null,
            "Materialized and automatic-seam lifecycle work are mutually exclusive.");
        return checked(
            work.RetainedBytes
            + _operations.RetainedOperationWorkBytes
            + (_compositionWork?.RetainedBytes ?? 0L)
            + GetOwnedClosureBaselineAdditionalRetainedBytes(_store.Current));
    }

    private int GetCombinedMaterializedWorkPages(
        NavigationMaterializedComponentWork work)
    {
        System.Diagnostics.Debug.Assert(_lifecycleWork == null,
            "Materialized and automatic-seam lifecycle work are mutually exclusive.");
        return checked(
            work.PersistentPageCount
            + _operations.RetainedOperationWorkPageCount
            + (_compositionWork?.PersistentPageCount ?? 0)
            + GetOwnedClosureBaselineAdditionalPersistentPages(_store.Current));
    }

    private long GetOwnedClosureBaselineAdditionalRetainedBytes(
        NavigationWorldGraph ownerGraph)
    {
        GetOwnedClosureBaselineAdditionalCapacity(
            _ownedStructuralClosureBaseline,
            ownerGraph,
            out long retainedBytes,
            out _);
        return retainedBytes;
    }

    private int GetOwnedClosureBaselineAdditionalPersistentPages(
        NavigationWorldGraph ownerGraph)
    {
        GetOwnedClosureBaselineAdditionalCapacity(
            _ownedStructuralClosureBaseline,
            ownerGraph,
            out _,
            out int persistentPages);
        return persistentPages;
    }

    private void GetCompositionWorkAllowance(out long bytes, out int pages)
    {
        NavigationBaselineRebuild.GetRetainedTotals(
            _baselineRebuilds,
            out long rebuildBytes,
            out int rebuildPages);
        NavigationWorldGraph current = _store.Current;
        bytes = _maxActiveSnapshotBytes
            - current.RetainedBytes
            - rebuildBytes
            - _operations.RetainedOperationWorkBytes
            - GetOwnedClosureBaselineAdditionalRetainedBytes(current);
        pages = _maxPersistentGraphPages
            - current.PersistentPageCount
            - rebuildPages
            - _operations.RetainedOperationWorkPageCount
            - GetOwnedClosureBaselineAdditionalPersistentPages(current);
    }

    private NavigationCandidatePublication PublishPendingCandidate(
        NavigationOperationCandidate candidate,
        long frame,
        NavigationOperationFrameChange[] changes,
        int changeCount)
    {
        if (changeCount == 0 && _store.Current.HasClosedStructuralScope)
        {
            bool available = _automaticSeamFullRebuildPending
                || TryPublishReopenedStructuralScopes();
            System.Diagnostics.Debug.Assert(available,
                "A no-change operation reopens its owned closure only after writer preflight succeeds.");
            return NavigationCandidatePublication.Published;
        }
        return PublishCandidate(
            candidate,
            _publicationAreaCatalog,
            changes,
            changeCount);
    }
}
