//=======================================================================
// NavigationGraphRuntime.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <summary>Owns map operations, GridForge ingress, and immutable root publication for one context.</summary>
internal sealed partial class NavigationGraphRuntime : IDisposable
{
    private readonly GridWorld _world;
    private readonly NavigationOperationProcessor _operations;
    private readonly NavigationGridChangeIngress _ingress;
    private readonly NavigationWorldGraphStore _store;
    private readonly NavigationAreaCatalogProcessor _areaPolicies;
    private readonly MaintenanceWorkBudget _maintenanceBudget;
    private readonly MaintenanceWorkMeter _maintenanceMeter;
    private readonly int _maxDynamicSlotsPerMap;
    private readonly int _maxDynamicSlots;
    private readonly long _maxActiveSnapshotBytes;
    private readonly int _maxPersistentGraphPages;
    private readonly NavigationCandidatePublisher _publishCandidate;
    private readonly NavigationRetainedWorkGuard _retainedWorkGuard;
    private readonly Action _maintainSnapshot;
    private readonly NavigationGridChange[] _maintenanceEvents;
    private readonly NavigationGridChangeScope[] _blockedScopes;
    private readonly NavigationGridChangeScope[] _resnapshotScopes;
    private readonly NavigationGridChangeScope[] _deferredScopes;
    private readonly NavigationGridChangeScope[] _priorBlockedScopes;
    private readonly NavigationGridBaselineCapture[] _baselineCaptures;
    private PersistentStringMap<NavigationBaselineRebuild> _baselineRebuilds =
        PersistentStringMap<NavigationBaselineRebuild>.Empty;
    private NavigationStructuralCompositionWork? _compositionWork;
    private NavigationMaterializedComponentWork? _materializedComponentWork;
    private bool _materializedComponentWorkCompletesOperation;
    private bool _materializedStartsAutomaticSeamLifecycle;
    private NavigationAutomaticSeamLifecycleWork? _lifecycleWork;
    private readonly VoxelIndex[] _baselineAddressScratch;
    private readonly GridCoveredAddress[] _baselineCoveredAddressScratch;
    private int _publicationEventCount;
    private int _lifecycleEventCount;
    private int _publicationBlockedScopeCount;
    private int _publicationResnapshotScopeCount;
    private NavigationAreaCatalog _publicationAreaCatalog = NavigationAreaCatalog.Empty;
    private bool _publicationResnapshotAll;
    private bool _publicationBlockAll;
    private NavigationWorldGraph _snapshotGraph = NavigationWorldGraph.Empty;
    private NavigationWorldGraph _snapshotPreviousGraph = NavigationWorldGraph.Empty;
    private NavigationOperationFrameChange[] _snapshotChanges = Array.Empty<NavigationOperationFrameChange>();
    private int _snapshotChangeCount;
    private bool _snapshotStartsAutomaticSeamLifecycle;
    private int _snapshotAffectedCount;
    private int _snapshotDeferredScopeCount;
    private long _snapshotWorldSpawnToken;
    private bool _snapshotDeferAll;
    private int _priorBlockedScopeCount;
    private bool _priorBlockAll;
    private readonly int[] _affectedMapOrdinals;
    private readonly int[] _affectedMapStamps;
    private int _affectedMapStamp;
    private int _lastAffectedMapCollectionCount;
    private bool _publishedThisMaintenance;
    private bool _automaticSeamFullRebuildPending;
    private bool _previousSnapshotHadOverlap;
    private bool _operationClosureRollbackPending;
    private NavigationSurfaceComponentKeySet? _ownedStructuralClosureBaseline;
    private bool _ownedStructuralClosureBaselineAll;
    private bool _resetPending;
    private bool _disposed;

    internal NavigationGraphRuntime(GridWorld world, TrailblazerWorldContextSettings settings)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfNull(settings, nameof(settings));
        _world = world;
        _operations = new NavigationOperationProcessor(
            settings.OperationLimits,
            int.MaxValue,
            settings.NavigationAreaCount);
        int ingressCapacity = NavigationGridChangeIngress.GetMaximumCapacity(
            settings.MaxIngressEntries,
            settings.MaxIngressBytes,
            settings.OperationLimits.MaxMaps);
        ChronicleGuard.ThrowIfArgument(
            ingressCapacity <= 0,
            nameof(settings),
            "Ingress byte capacity must fit at least one final-state event.");
        _ingress = new NavigationGridChangeIngress(
            ingressCapacity,
            settings.OperationLimits.MaxMaps);
        _store = new NavigationWorldGraphStore(
            settings.MaxActiveSnapshots,
            settings.MaxRetiredSnapshots,
            settings.MaxRetiredSnapshotBytes,
            settings.MaxActiveSnapshotBytes,
            settings.MaxPersistentGraphPages,
            settings.MaxConcurrentSnapshotLeases);
        _areaPolicies = new NavigationAreaCatalogProcessor(settings);
        _maintenanceBudget = settings.MaintenanceBudget;
        _maintenanceMeter = new MaintenanceWorkMeter(_maintenanceBudget);
        _maxDynamicSlotsPerMap = settings.MaxDynamicCellSlotsPerMap;
        _maxDynamicSlots = settings.MaxDynamicCellSlots;
        _maxActiveSnapshotBytes = settings.MaxActiveSnapshotBytes;
        _maxPersistentGraphPages = settings.MaxPersistentGraphPages;
        _maintenanceEvents = new NavigationGridChange[_maintenanceBudget.MaxConsumedEnvelopes];
        _blockedScopes = new NavigationGridChangeScope[settings.OperationLimits.MaxMaps];
        _resnapshotScopes = new NavigationGridChangeScope[settings.OperationLimits.MaxMaps];
        _deferredScopes = new NavigationGridChangeScope[settings.OperationLimits.MaxMaps];
        _priorBlockedScopes = new NavigationGridChangeScope[settings.OperationLimits.MaxMaps];
        _baselineCaptures = new NavigationGridBaselineCapture[settings.OperationLimits.MaxMaps];
        _baselineAddressScratch = new VoxelIndex[_maintenanceBudget.MaxBaselineAddresses];
        _baselineCoveredAddressScratch =
            new GridCoveredAddress[_maintenanceBudget.MaxBaselineAddresses];
        _affectedMapOrdinals = new int[settings.OperationLimits.MaxMaps];
        _affectedMapStamps = new int[settings.OperationLimits.MaxMaps];
        _publishCandidate = PublishPendingCandidate;
        _retainedWorkGuard = IsOperationWithinRetainedWorkCapacity;
        _maintainSnapshot = MaintainSnapshot;
    }

    internal NavigationWorldGraph Current => _store.Current;

    internal NavigationWorldGraphStore Store => _store;

    internal bool Admit(NavigationMapCommitOperation operation)
    {
        EnsureUsable();
        return _operations.Admit(operation);
    }

    internal bool Admit(NavigationMapRemoveOperation operation)
    {
        EnsureUsable();
        return _operations.Admit(operation);
    }

    internal bool Admit(NavigationOverlayCommitOperation operation)
    {
        EnsureUsable();
        return _operations.Admit(operation);
    }

    internal bool Admit(NavigationAreaPolicyCommitOperation operation)
    {
        EnsureUsable();
        return _areaPolicies.Admit(operation);
    }

    internal NavigationWorldGraphLease? TryAcquire()
    {
        EnsureUsable();
        return _store.TryAcquire();
    }

    internal void Maintain(long frame)
    {
        EnsureUsable();
        _maintenanceMeter.Reset();
        _publicationEventCount = 0;
        _publishedThisMaintenance = false;
        if (_resetPending)
        {
            NavigationCandidatePublication resetPublication = _store.TryPublish(
                NavigationWorldGraph.CreateEmpty(_store.Current.GraphVersion + 1));
            if (resetPublication != NavigationCandidatePublication.Published)
                return;
            _resetPending = false;
            _store.ClearSafetyPending();
        }
        if (_operationClosureRollbackPending
            && !_automaticSeamFullRebuildPending
            && !_ingress.HasPendingWork
            && _materializedComponentWork == null
            && _lifecycleWork == null)
        {
            ApplyOperationTerminalRollback(
                OperationTerminalDisposition.ReleaseAndTryReopen);
            return;
        }
        if (_lifecycleWork != null)
        {
            // Lifecycle work owns the detached prefix in _maintenanceEvents. Its published
            // source is already all-closed, so leave later ingress queued while leases block
            // publication rather than overwriting the retained prefix with a pressure drain.
            if (!_store.CanPublish)
                return;
            MaintainAutomaticSeamLifecycle();
            return;
        }

        if (!_store.CanPublish)
        {
            DrainSafetyPrefixUnderPressure();
            return;
        }

        if (_materializedComponentWork != null)
        {
            if (!_materializedComponentWorkCompletesOperation
                || _operations.RetainedOperationWorkCount == 0)
            {
                MaintainMaterializedComponentWork();
                return;
            }
            if (MaintainMaterializedComponentWork(publish: false)
                == NavigationCandidatePublication.Deferred)
            {
                return;
            }
        }

        if (_operations.RetainedOperationWorkCount == 0
            && _compositionWork == null
            && _materializedComponentWork == null)
        {
            NavigationWorldGraph ingressCurrent = _store.Current;
            NavigationCandidatePublication ingressPublication = ReconcileAndPublish(
                ingressCurrent,
                Array.Empty<NavigationOperationFrameChange>(),
                0,
                ingressCurrent.GraphVersion + 1,
                startAutomaticSeamLifecycle: true);
            if (_lifecycleWork != null
                || _publishedThisMaintenance
                || ingressPublication != NavigationCandidatePublication.Published)
            {
                return;
            }
        }

        NavigationWorldGraph before = _store.Current;
        bool graphWorkWasPending = _operations.RetainedOperationWorkCount != 0
            || _compositionWork != null
            || _materializedComponentWork != null;
        NavigationAreaCatalogProcessor.PreparedFrame policyFrame = default;
        bool policyPrepared = !graphWorkWasPending;
        _publicationAreaCatalog = before.AreaCatalog;
        if (policyPrepared)
        {
            policyFrame = _areaPolicies.Prepare(
                frame,
                before.AreaCatalog,
                _maintenanceMeter,
                checked(_maxActiveSnapshotBytes - before.RetainedBytes + before.AreaCatalog.RetainedBytes),
                checked(_maxPersistentGraphPages - before.PersistentPageCount + before.AreaCatalog.PersistentPageCount));
            _publicationAreaCatalog = policyFrame.Candidate;
        }
        NavigationOperationFrameResult operationResult = _operations.ProcessFrame(
            frame,
            _publishCandidate,
            _maintenanceMeter,
            _retainedWorkGuard);
        OperationTerminalDisposition terminalDisposition =
            ClassifyOperationTerminalDisposition(
                operationResult,
                _operations.RetainedOperationWorkCount,
                _compositionWork != null,
                _materializedComponentWorkCompletesOperation,
                _store.Current.HasClosedStructuralScope,
                _automaticSeamFullRebuildPending);
        if (terminalDisposition != OperationTerminalDisposition.None)
        {
            _compositionWork = null;
            AbandonMaterializedSnapshot(_materializedComponentWorkCompletesOperation);
            bool returnsAfterCleanup = terminalDisposition is
                OperationTerminalDisposition.ReleaseAndBeginRollback or
                OperationTerminalDisposition.ReleaseAndTryReopen;
            ApplyOperationTerminalRollback(terminalDisposition);
            if (returnsAfterCleanup)
                return;
        }
        if (operationResult == NavigationOperationFrameResult.Published)
        {
            if (policyPrepared)
                policyFrame.Complete(frame);
            return;
        }
        if (operationResult == NavigationOperationFrameResult.Deferred)
        {
            _publicationAreaCatalog = before.AreaCatalog;
            long retainedWorkBytes = checked(
                _operations.RetainedOperationWorkBytes
                + (_compositionWork?.RetainedBytes ?? 0L));
            int retainedWorkPages = checked(
                _operations.RetainedOperationWorkPageCount
                + (_compositionWork?.PersistentPageCount ?? 0));
            if (!IsWithinRetainedWorkCapacity(retainedWorkBytes, retainedWorkPages)) RejectDeferredOperationForCapacity();
            else if (_compositionWork != null)
            {
                if (!_publishedThisMaintenance)
                {
                    NavigationWorldGraph compositionCurrent = _store.Current;
                    ReconcileAndPublish(
                        compositionCurrent,
                        Array.Empty<NavigationOperationFrameChange>(),
                        0,
                        compositionCurrent.GraphVersion + 1);
                }
            }
            else if (!_publishedThisMaintenance)
            {
                NavigationWorldGraph publishedGraph = _store.Current;
                long safetyVersion = publishedGraph.GraphVersion + 1;
                CaptureOwnedStructuralClosureBaseline(publishedGraph);
                NavigationWorldGraph closed = publishedGraph.WithClosedStructuralComponents(
                    NavigationSurfaceComponentKeySet.Empty,
                    true,
                    safetyVersion);
                NavigationCandidatePublication closurePublication = ReconcileAndPublish(
                    closed,
                    Array.Empty<NavigationOperationFrameChange>(),
                    0,
                    safetyVersion);
                if (closurePublication == NavigationCandidatePublication.PermanentCapacity)
                    RejectDeferredOperationForCapacity();
            }
            if (_compositionWork != null)
                RequeuePublicationEvents();
            return;
        }

        NavigationWorldGraph current = _store.Current;
        long nextVersion = current.GraphVersion + 1;
        NavigationAreaCatalog fallbackCatalog = policyPrepared
            ? policyFrame.Candidate
            : current.AreaCatalog;
        NavigationCandidatePublication fallbackPublication = ReconcileAndPublish(
            current.WithAreaCatalog(fallbackCatalog, nextVersion),
            Array.Empty<NavigationOperationFrameChange>(),
            0,
            nextVersion);
        CompletePolicyFrame(policyFrame, frame, policyPrepared, fallbackPublication);
        _publicationAreaCatalog = _store.Current.AreaCatalog;
    }

    internal static void CompletePolicyFrame(
        NavigationAreaCatalogProcessor.PreparedFrame policyFrame,
        long frame,
        bool policyPrepared,
        NavigationCandidatePublication publication)
    {
        switch (ClassifyPolicyFrameDisposition(policyPrepared, publication))
        {
            case PolicyFrameDisposition.Complete:
                policyFrame.Complete(frame);
                break;
            case PolicyFrameDisposition.RejectCapacity:
                policyFrame.CompleteCapacityRejected();
                break;
        }
    }

    internal static PolicyFrameDisposition ClassifyPolicyFrameDisposition(
        bool policyPrepared,
        NavigationCandidatePublication publication)
    {
        if (!policyPrepared)
            return PolicyFrameDisposition.None;
        return publication switch
        {
            NavigationCandidatePublication.Published => PolicyFrameDisposition.Complete,
            NavigationCandidatePublication.PermanentCapacity => PolicyFrameDisposition.RejectCapacity,
            _ => PolicyFrameDisposition.None
        };
    }

    internal static NavigationCandidatePublication ContinueAfterRetainedClosure(
        NavigationCandidatePublication publication) =>
        publication == NavigationCandidatePublication.Published
            ? NavigationCandidatePublication.Deferred
            : publication;

    internal static MaterializedAdvanceDisposition ClassifyMaterializedAdvance(
        bool requiresRestart,
        bool withinCapacity,
        bool complete,
        bool publish,
        out NavigationCandidatePublication? abandonmentPublication)
    {
        if (requiresRestart)
        {
            abandonmentPublication = NavigationCandidatePublication.Deferred;
            return MaterializedAdvanceDisposition.Restart;
        }
        if (!withinCapacity)
        {
            abandonmentPublication = NavigationCandidatePublication.PermanentCapacity;
            return MaterializedAdvanceDisposition.RejectCapacity;
        }
        abandonmentPublication = null;
        if (!complete)
            return MaterializedAdvanceDisposition.Defer;
        return publish
            ? MaterializedAdvanceDisposition.Publish
            : MaterializedAdvanceDisposition.Ready;
    }

    internal static OperationTerminalDisposition ClassifyOperationTerminalDisposition(
        NavigationOperationFrameResult result,
        int retainedOperationWorkCount,
        bool hasCompositionWork,
        bool materializedCompletesOperation,
        bool hasClosedStructuralScope,
        bool automaticSeamFullRebuildPending)
    {
        if (result == NavigationOperationFrameResult.Published
            && retainedOperationWorkCount == 0
            && (hasCompositionWork || materializedCompletesOperation))
        {
            return OperationTerminalDisposition.ReleaseAndBeginRollback;
        }
        if (result != NavigationOperationFrameResult.Rejected)
            return OperationTerminalDisposition.None;
        if (!hasClosedStructuralScope)
            return OperationTerminalDisposition.Release;
        return automaticSeamFullRebuildPending
            ? OperationTerminalDisposition.ReleaseAndBeginRollback
            : OperationTerminalDisposition.ReleaseAndTryReopen;
    }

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
            _baselineCoveredAddressScratch,
            _deferredScopes,
            out _snapshotDeferredScopeCount,
            out _snapshotDeferAll,
            _affectedMapOrdinals,
            _affectedMapStamps,
            ref _affectedMapStamp,
            out _lastAffectedMapCollectionCount);
    }

    private NavigationCandidatePublication ReconcileAndPublish(
        NavigationWorldGraph graph,
        NavigationOperationFrameChange[] changes,
        int changeCount,
        long graphVersion,
        bool startAutomaticSeamLifecycle = false)
    {
        if (_materializedComponentWork != null)
            return MaintainMaterializedComponentWork(structuralClosure: graph);
        AdvanceCoveredBaselineRebuilds(graph);
        _snapshotGraph = graph;
        _snapshotPreviousGraph = _store.Current;
        _snapshotChanges = changes;
        _snapshotChangeCount = changeCount;
        _snapshotStartsAutomaticSeamLifecycle = startAutomaticSeamLifecycle;
        _world.ExecuteNavigationMaintenanceSnapshot(_maintainSnapshot);

        NavigationCandidatePublication publication;
        try
        {
            NavigationWorldGraph next = graph.ApplyMaintenanceSnapshot(
                _snapshotWorldSpawnToken,
                _snapshotPreviousGraph,
                _maintenanceEvents.AsSpan(0, _publicationEventCount),
                _resnapshotScopes.AsSpan(0, _publicationResnapshotScopeCount),
                _publicationResnapshotAll,
                _blockedScopes.AsSpan(0, _publicationBlockedScopeCount),
                _publicationBlockAll,
                changes,
                changeCount,
                _baselineCaptures,
                _affectedMapOrdinals,
                _snapshotAffectedCount,
                graphVersion);
            bool hasAutomaticSeamLifecycle = startAutomaticSeamLifecycle
                && HasRelevantAutomaticSeamLifecycleEvent(graph, next);
            NavigationCandidatePublication? componentHold =
                !next.IsWithinDynamicSlotCapacity(
                    _maxDynamicSlotsPerMap,
                    _maxDynamicSlots)
                    ? NavigationCandidatePublication.PermanentCapacity
                    : TryPrepareMaterializedComponents(
                        ref next,
                        hasAutomaticSeamLifecycle);
            if (_automaticSeamFullRebuildPending && !startAutomaticSeamLifecycle)
            {
                next = next.WithClosedStructuralComponents(
                    NavigationSurfaceComponentKeySet.Empty,
                    true,
                    graphVersion);
            }
            NavigationWorldGraph current = _store.Current;
            publication = componentHold.HasValue
                ? componentHold.Value
                : hasAutomaticSeamLifecycle
                ? StartAutomaticSeamLifecycle(
                    current,
                    next,
                    graphVersion)
                : ReferenceEquals(current, next)
                    ? NavigationCandidatePublication.Published
                    : _store.TryPublish(next);
            if (!ReferenceEquals(current, next)
                && publication == NavigationCandidatePublication.Published)
            {
                _publishedThisMaintenance = true;
            }
            if (publication == NavigationCandidatePublication.Published
                && _automaticSeamFullRebuildPending
                && next.HasClosedStructuralScope)
            {
                _store.ClearSafetyPending();
            }
        }
        finally
        {
            if (_materializedComponentWork == null)
                ClearBaselineCaptures();
        }
        if (publication == NavigationCandidatePublication.Published)
        {
            RemoveCompletedBaselineRebuilds();
            CommitBlockedScopes(
                _publicationBlockedScopeCount,
                _publicationBlockAll,
                _snapshotDeferredScopeCount,
                _snapshotDeferAll);
            ClearSafetyPendingAfterExactResnapshot();
        }
        else
        {
            bool hasMaterializedWork = _materializedComponentWork != null;
            bool materializedWorkOwnsAllClosedSource = hasMaterializedWork
                && _store.Current.AreAllStructuralComponentsClosed;
            if (_automaticSeamFullRebuildPending
                && !materializedWorkOwnsAllClosedSource)
            {
                _store.MarkSafetyPending();
            }
            if (!hasMaterializedWork)
                MarkResnapshotRequired();
        }
        return publication;
    }

    private NavigationCandidatePublication? TryPrepareMaterializedComponents(
        ref NavigationWorldGraph candidate,
        bool startsAutomaticSeamLifecycle)
    {
        if (_snapshotAffectedCount == 0 && _publicationEventCount == 0)
            return null;
        var work = new NavigationMaterializedComponentWork(
            candidate,
            NavigationSurfaceComponentKeySet.Empty,
            NavigationSurfaceComponentKeySet.Empty,
            NavigationCellAddressSet.Empty,
            affectedMemberCount: 0,
            _world,
            _baselineCaptures,
            _affectedMapOrdinals,
            _snapshotAffectedCount,
            _maintenanceEvents,
            _publicationEventCount,
            _operations.Candidate);
        bool complete = work.Advance(_maintenanceMeter);
        if (!IsWithinRetainedWorkCapacity(
                GetCombinedMaterializedWorkBytes(work),
                GetCombinedMaterializedWorkPages(work)))
            return NavigationCandidatePublication.PermanentCapacity;
        if (complete && work.RevalidateForPublication())
        {
            candidate = work.Result;
            return null;
        }

        NavigationWorldGraph current = _store.Current;
        CaptureOwnedStructuralClosureBaseline(current);
        NavigationWorldGraph closed = CreateOwnedStructuralClosure(
            current,
            NavigationSurfaceComponentKeySet.Empty,
            closeAll: true,
            current.GraphVersion + 1);
        System.Diagnostics.Debug.Assert(!ReferenceEquals(current, closed),
            "Materialized work closes a newly versioned maintenance candidate.");
        NavigationCandidatePublication publication = _store.TryPublish(closed);
        ApplyPublishedCandidate(
            publication,
            PublishedCandidateEffect.InstallMaterialized,
            work,
            startsAutomaticSeamLifecycle);
        return ContinueAfterRetainedClosure(publication);
    }

    private NavigationCandidatePublication MaintainMaterializedComponentWork(
        bool publish = true,
        NavigationWorldGraph? structuralClosure = null)
    {
        NavigationMaterializedComponentWork work = _materializedComponentWork!;
        bool complete = work.Advance(_maintenanceMeter);
        bool requiresRestart = work.RequiresSnapshotRestart;
        bool revalidated = !requiresRestart
            && complete
            && work.RevalidateForPublication();
        requiresRestart |= work.RequiresSnapshotRestart;
        bool withinCapacity = requiresRestart
            || IsWithinRetainedWorkCapacity(
                GetCombinedMaterializedWorkBytes(work),
                GetCombinedMaterializedWorkPages(work));
        MaterializedAdvanceDisposition disposition = ClassifyMaterializedAdvance(
            requiresRestart,
            withinCapacity,
            complete,
            publish,
            out NavigationCandidatePublication? abandonmentPublication);
        if (abandonmentPublication.HasValue)
            return RestartMaterializedSnapshot(abandonmentPublication.Value);
        if (disposition == MaterializedAdvanceDisposition.Defer)
            return NavigationCandidatePublication.Deferred;
        System.Diagnostics.Debug.Assert(revalidated,
            "Completed failed revalidation always requests a snapshot restart above.");
        if (disposition == MaterializedAdvanceDisposition.Ready)
            return NavigationCandidatePublication.Published;

        NavigationWorldGraph current = _store.Current;
        System.Diagnostics.Debug.Assert(_ownedStructuralClosureBaseline != null,
            "Retained materialized work owns the structural-closure baseline captured at installation.");
        NavigationWorldGraph completed = structuralClosure == null
            ? work.Result.WithClosedStructuralComponents(
                _ownedStructuralClosureBaseline!,
                _ownedStructuralClosureBaselineAll,
                current.GraphVersion + 1)
            : work.Result.WithStructuralClosureFrom(
                structuralClosure,
                current.GraphVersion + 1);
        NavigationCandidatePublication publication;
        if (_materializedStartsAutomaticSeamLifecycle)
        {
            _publicationEventCount = work.RetainedEventCount;
            publication = StartAutomaticSeamLifecycle(
                current,
                completed,
                completed.GraphVersion);
        }
        else
        {
            publication = _store.TryPublish(completed);
        }
        ApplyPublishedCandidate(
            publication,
            structuralClosure == null
                ? PublishedCandidateEffect.CompleteMaterialized
                : PublishedCandidateEffect.CompleteMaterializedWithinStructuralPublication);
        return publication;
    }

    private NavigationCandidatePublication RestartMaterializedSnapshot(
        NavigationCandidatePublication publication = NavigationCandidatePublication.Deferred)
    {
        AbandonMaterializedSnapshot();
        return publication;
    }

    private void AbandonMaterializedSnapshot(bool required = true)
    {
        if (!required)
            return;
        _publicationEventCount = _materializedComponentWork!.RetainedEventCount;
        _materializedComponentWork = null;
        _materializedComponentWorkCompletesOperation = false;
        _materializedStartsAutomaticSeamLifecycle = false;
        ClearBaselineCaptures();
        RemoveCompletedBaselineRebuilds();
        RequeuePublicationEvents();
        MarkResnapshotRequired();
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
                _baselineCoveredAddressScratch,
                out _,
                out _);
            totalBytes = checked(totalBytes - beforeBytes + rebuild.RetainedBytes);
            totalPages = checked(totalPages - beforePages + rebuild.PersistentPageCount);
            _maintenanceMeter.TryConsumeBaselineAddresses(consumed);
            remainingAddresses -= consumed;
        }
    }

    internal void Reset()
    {
        EnsureUsable();
        _operations.Reset();
        _areaPolicies.Reset();
        _ingress.Reset();
        ClearBaselineScopeReferences();
        _priorBlockedScopeCount = 0;
        _priorBlockAll = false;
        _baselineRebuilds = PersistentStringMap<NavigationBaselineRebuild>.Empty;
        _compositionWork = null;
        _materializedComponentWork = null;
        _materializedComponentWorkCompletesOperation = false;
        _materializedStartsAutomaticSeamLifecycle = false;
        _lifecycleWork = null;
        _lifecycleEventCount = 0;
        _automaticSeamFullRebuildPending = false;
        _operationClosureRollbackPending = false;
        ClearOwnedStructuralClosureBaseline();
        Array.Clear(_baselineCaptures, 0, _baselineCaptures.Length);
        _resetPending = _store.TryPublish(
            NavigationWorldGraph.CreateEmpty(_store.Current.GraphVersion + 1))
            != NavigationCandidatePublication.Published;
        MarkSafetyPendingIf(_resetPending);
        if (!_resetPending)
            _store.ClearSafetyPending();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ClearBaselineScopeReferences();
        _baselineRebuilds = PersistentStringMap<NavigationBaselineRebuild>.Empty;
        _compositionWork = null;
        _materializedComponentWork = null;
        _materializedComponentWorkCompletesOperation = false;
        _materializedStartsAutomaticSeamLifecycle = false;
        _lifecycleWork = null;
        _lifecycleEventCount = 0;
        _automaticSeamFullRebuildPending = false;
        Array.Clear(_baselineCaptures, 0, _baselineCaptures.Length);
        _ingress.Dispose();
        _store.Dispose();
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

    private void EnsureUsable()
    {
        ChronicleGuard.ThrowIfDisposed(_disposed, nameof(NavigationGraphRuntime));
    }
}
