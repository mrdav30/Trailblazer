//=======================================================================
// NavigationFlowAdmissionGate.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.InteropServices;
using System.Threading;
using FixedMathSharp;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Serializes context-owned flow resource admission.</summary>
internal sealed class NavigationFlowAdmissionGate : IDisposable
{
    private readonly object _sync = new();
    private readonly NavigationWorldGraphStore _store;
    private readonly NavigationQueryLimits _limits;
    private readonly NavigationQueryAdmissionCoordinator _coordinator;
    private readonly NavigationFlowFieldPayloadCache _cache;
    private readonly NavigationFlowQueryWork[] _queries;
    private readonly NavigationWorldGraphLease?[] _leases;
    private readonly NavigationBatchIndex[] _order;
    private NavigationQueryCapacityReservation _capacityReservation;
    private NavigationPayloadShortfall _shortfall;
    private ulong _generation;
    private ulong _activeGeneration;
    private int _activeCount;
    private int _activeAdmittedCount;
    private int _nextAdmission;
    private int _nextPublication;
    private bool _active;
    private bool _disposed;

    internal NavigationFlowAdmissionGate(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationQueryLimits limits,
        NavigationQueryAdmissionCoordinator coordinator,
        NavigationImmediateRayWorkspace immediateRayWorkspace)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(coordinator, nameof(coordinator));
        ChronicleGuard.ThrowIfArgument(
            limits.MaxConcurrentNavigationQueries <= 0,
            nameof(limits),
            "Query limits must be explicitly initialized.");
        _store = store;
        _limits = limits;
        _coordinator = coordinator;
        _cache = new NavigationFlowFieldPayloadCache(
            world,
            limits.MaxFlowCacheEntries,
            limits.MaxFlowReusablePayloadBytes,
            limits.MaxFlowSinglePayloadBytes,
            limits.MaxFlowActivePayloadBytes,
            limits.MaxFlowActivePayloadLeases,
            limits.FlowWorkspaceMapCapacity,
            immediateRayWorkspace,
            store.MaxConcurrentLeases);
        int count = Math.Min(coordinator.Capacity, limits.MaxConcurrentNavigationQueries);
        _queries = new NavigationFlowQueryWork[count];
        _leases = new NavigationWorldGraphLease[count];
        for (int i = 0; i < _queries.Length; i++)
        {
            var workspace = new NavigationFlowFieldWorkspace(
                limits.FlowWorkspaceMapCapacity,
                limits.FlowWorkspaceEndpointPageCapacity,
                limits.FlowWorkspaceComponentCapacity,
                limits.FlowWorkspaceNodeCapacity,
                limits.RayWorkspaceCoveredAddressCapacity,
                limits.RayWorkspaceTraceIntervalCapacity,
                rayBuffers: coordinator.GetRayBuffers(PathAlgorithm.FlowField, i, limits));
            _queries[i] = new NavigationFlowQueryWork(store, workspace, _cache);
        }
        _order = new NavigationBatchIndex[limits.MaxBatchItems];
    }

    internal NavigationFlowFieldPayloadCache PayloadCache => _cache;

    internal NavigationPlanarRouteWork? BeginScheduledPlanar(GridWorld world, in NavigationPlanarRouteRequest request,
        out bool skipped, in NavigationAgentProfile2D sideViewProfile = default, long mismatchVersion = 0)
    {
        lock (_sync)
        {
            skipped = false;
            if (!CanBegin() || request.GetLogicalRetainedBytes(sideViewProfile) > _limits.MaxBatchDescriptorBytes
                || _coordinator.TryReservePrefix(PathAlgorithm.FlowField, 1, out var reservation) == 0)
                return null;

            // Even a known mismatch must respect a busy lane, a pending
            // safety edit and the live graph lease ceiling.
            var snapshot = _store.TryAcquire();
            if (snapshot == null || (mismatchVersion != 0 && snapshot.Graph.GraphVersion == mismatchVersion))
            {
                skipped = snapshot != null;
                snapshot?.Dispose();
                _coordinator.Release(reservation);
                return null;
            }
            return new NavigationPlanarRouteWork(world, _store, request, null, null, _queries[0].Workspace,
                reservation, sideViewProfile, snapshot);
        }
    }

    // Use only otherwise idle credits. Another consumer can take the lane
    // between slices and owns its own reset from that point on.
    internal bool ClearPlanarRemainder(NavigationPlanarFlowContinuation continuation, ref int nodes)
    {
        lock (_sync)
        {
            if (_coordinator.TryReservePrefix(PathAlgorithm.FlowField, 1, out var reservation) == 0)
                return false;
            var workspace = _queries[0].Workspace;
            bool cleared = workspace.PlanarContinuation != continuation
                || workspace.AdvanceResetSearch(ref nodes, planar: continuation);
            _coordinator.Release(reservation);
            return cleared;
        }
    }

    internal NavigationGuideStatus FindPlanar(GridWorld world, in NavigationPlanarRouteRequest request,
        Span<NavigationCellAddress> route, out int count, out Fixed64 cost,
        NavigationAStarPayloadCache? retention, out (NavigationAStarGuideLease? Lease, long BlockedBytes) result,
        in NavigationAgentProfile2D sideViewProfile = default, bool proofOnly = false)
    {
        count = 0;
        cost = default;
        result = default;
        NavigationFlowQueryWork query = _queries[0];
        NavigationQueryCapacityReservation reservation;
        lock (_sync)
        {
            if (!CanBegin() || _coordinator.TryReservePrefix(PathAlgorithm.FlowField, 1, out reservation) == 0)
                return NavigationGuideStatus.CapacityExceeded;
            Monitor.Enter(query);
        }
        try
        {
            return NavigationPlanarRouteWork.Find(world, _store, request, null, null,
                query.Workspace, route, out count, out cost, retention, out result, sideViewProfile, proofOnly);
        }
        finally
        {
            Monitor.Exit(query);
            _coordinator.Release(reservation);
        }
    }

    internal NavigationFlowQueryStatus Begin(
        PathQuery query,
        out NavigationFlowBatchWork work,
        bool scheduled = false,
        NavigationCohortSource? sharedSource = null, NavigationGuideRequest? ticket = null,
        NavigationGuideRequest? controller = null)
    {
        lock (_sync)
        {
            if (!CanBegin() || !FitsSingleEnvelope(query))
            {
                work = default;
                return NavigationFlowQueryStatus.CapacityExceeded;
            }
            var item = new PathQueryBatchItem(0, query);
            if (ticket != null && !ticket.Owner!.CanReuseFlow(_cache, _queries[0].Workspace))
                ticket = null;
            _shortfall.Controller = controller;
            return BeginCore(MemoryMarshal.CreateReadOnlySpan(ref item, 1), out work, scheduled, sharedSource, ticket);
        }
    }

    internal NavigationFlowQueryStatus Begin(
        PathQueryBatch batch,
        out NavigationFlowBatchWork work)
    {
        lock (_sync)
        {
            if (!CanBegin() || !FitsBatchEnvelope(batch))
            {
                work = default;
                return NavigationFlowQueryStatus.CapacityExceeded;
            }
            return BeginCore(batch.Items.AsSpan(0, batch.Count), out work);
        }
    }

    public void Dispose()
    {
        NavigationFlowBatchWork active = default;
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_active)
                active = new NavigationFlowBatchWork(this, _activeGeneration);
        }
        active.Dispose();
        // Join a borrowed worker before the context can dispose the world.
        lock (_queries[0]) { }
        _cache.Dispose();
    }

    internal void CancelActive()
    {
        NavigationFlowBatchWork active = default;
        lock (_sync)
        {
            if (_active)
                active = new NavigationFlowBatchWork(this, _activeGeneration);
        }
        active.Dispose();
        lock (_queries[0]) { }
    }

    private bool CanBegin() =>
        !_disposed
        && !_active;

    private bool FitsBatchEnvelope(PathQueryBatch batch) =>
        batch.Count > 0
        && batch.Count <= _limits.MaxBatchItems
        && batch.GetLogicalRetainedBytes() <= _limits.MaxBatchDescriptorBytes;

    private bool FitsSingleEnvelope(PathQuery query) =>
        PathQueryBatchItem.GetLogicalRetainedBytes(query)
        <= _limits.MaxBatchDescriptorBytes;

    private NavigationFlowQueryStatus BeginCore(
        ReadOnlySpan<PathQueryBatchItem> items,
        out NavigationFlowBatchWork work,
        bool scheduled = false,
        NavigationCohortSource? sharedSource = null, NavigationGuideRequest? ticket = null)
    {
        int count = items.Length;
        NavigationBatchIndex.Prepare(_order, items);
        int candidateCount = _coordinator.TryReservePrefix(
            PathAlgorithm.FlowField,
            Math.Min(count, _queries.Length),
            out _capacityReservation);
        int leased = _store.TryAcquirePrefix(_leases.AsSpan(0, candidateCount));
        _capacityReservation = _coordinator.Trim(_capacityReservation, leased);
        for (int i = 0; i < leased; i++)
        {
            NavigationPayloadShortfall.ValidateProof(_shortfall.Controller ?? ticket, _leases[i]!, _cache.World);
            _queries[i].Begin(items[_order[i].InputIndex].Query, _leases[i]!, scheduled, sharedSource, ticket);
            _leases[i] = null;
        }
        _generation = unchecked(_generation + 1UL);
        _activeGeneration = _generation;
        _activeCount = count;
        _activeAdmittedCount = leased;
        _nextAdmission = 0;
        _nextPublication = 0;
        _active = true;
        work = new NavigationFlowBatchWork(this, _activeGeneration);
        return NavigationFlowQueryStatus.Pending;
    }

    private int GetSlot(int inputIndex) =>
        NavigationBatchIndex.GetSlot(_order, inputIndex, _activeCount, _activeAdmittedCount);

    internal long GetBlockedReservation(NavigationFlowBatchWork work)
    {
        lock (_sync)
        {
            EnsureActive(work);
            return _shortfall.BlockedReservation;
        }
    }

    internal int GetAdmittedCount(NavigationFlowBatchWork work)
    {
        lock (_sync)
        {
            EnsureActive(work);
            return _activeAdmittedCount;
        }
    }

    internal bool IsAdmissionComplete(NavigationFlowBatchWork work)
    {
        lock (_sync)
        {
            EnsureActive(work);
            return _nextAdmission >= _activeAdmittedCount;
        }
    }

    internal NavigationFlowQueryStatus GetStatus(
        NavigationFlowBatchWork work,
        int inputIndex)
    {
        lock (_sync)
        {
            EnsureActive(work);
            int slot = GetSlot(inputIndex);
            if (slot < 0)
                return NavigationFlowQueryStatus.CapacityExceeded;
            NavigationFlowQueryWork query = _queries[slot];
            lock (query)
                return query.Status;
        }
    }

    internal bool IsReadyToPublish(
        NavigationFlowBatchWork work,
        int inputIndex)
    {
        lock (_sync)
        {
            EnsureActive(work);
            int slot = GetSlot(inputIndex);
            return slot < 0
                || _queries[slot].IsReadyToPublish;
        }
    }

    internal void AdvanceAdmission(
        NavigationFlowBatchWork work,
        int lookupStepLimit,
        int endpointCandidateStepLimit)
    {
        var remaining = new NavigationAcquisitionSlice(lookupStepLimit, endpointCandidateStepLimit);
        AdvanceAdmission(work, ref remaining);
    }

    internal void AdvanceAdmission(NavigationFlowBatchWork work, ref NavigationAcquisitionSlice remaining,
        NavigationRegionProof? region = null)
    {
        lock (_sync)
        {
            EnsureActive(work);
            while (_nextAdmission < _activeAdmittedCount)
            {
                NavigationFlowQueryWork query = _queries[_nextAdmission];
                query.PrepareSearchOrCheckout(ref remaining, ref _shortfall, region);
                if (!query.IsPrepared)
                    return;
                if (query.ReservationRejected)
                {
                    CutCapacitySuffix(_nextAdmission);
                    return;
                }
                _nextAdmission++;
            }
        }
    }

    internal NavigationFlowQueryStatus AdvanceSearch(
        NavigationFlowBatchWork work,
        int inputIndex,
        int lookupStepLimit,
        int nodeStepLimit,
        int edgeStepLimit,
        int connectionStepLimit)
    {
        var remaining = new NavigationAcquisitionSlice(lookupStepLimit, 0, nodeStepLimit, edgeStepLimit, connectionStepLimit);
        return AdvanceSearch(work, inputIndex, ref remaining);
    }

    internal NavigationFlowQueryStatus AdvanceSearch(
        NavigationFlowBatchWork work, int inputIndex, ref NavigationAcquisitionSlice remaining)
    {
        NavigationFlowQueryWork query;
        lock (_sync)
        {
            EnsureActive(work);
            ChronicleGuard.ThrowIfTrue(
                _nextAdmission < _activeAdmittedCount,
                message: "The flow batch has not completed its sequential preparation barrier.");
            int slot = GetSlot(inputIndex);
            if (slot < 0)
                return NavigationFlowQueryStatus.CapacityExceeded;
            query = _queries[slot];
            Monitor.Enter(query);
        }
        try
        {
            return query.AdvanceSearch(ref remaining);
        }
        finally
        {
            Monitor.Exit(query);
        }
    }

    internal int PublishReadyPrefix(
        NavigationFlowBatchWork work,
        int maximumCount)
    {
        ChronicleGuard.ThrowIfNegative(maximumCount, nameof(maximumCount));
        lock (_sync)
        {
            EnsureActive(work);
            ChronicleGuard.ThrowIfTrue(
                _nextAdmission < _activeAdmittedCount,
                message: "The flow batch has not completed its sequential preparation barrier.");
            int published = 0;
            while (published < maximumCount
                && _nextPublication < _activeAdmittedCount)
            {
                NavigationFlowQueryWork query = _queries[_nextPublication];
                lock (query)
                {
                    if (!query.IsReadyToPublish)
                        break;
                    if (_shortfall.Controller != null && query.WorkspaceLimitReached)
                        _shortfall.BlockedReservation = NavigationPayloadShortfall.Impossible;
                    query.Publish();
                }
                _nextPublication++;
                published++;
            }
            return published;
        }
    }

    internal NavigationFlowQueryResult TakeResult(
        NavigationFlowBatchWork work,
        int inputIndex)
    {
        lock (_sync)
        {
            EnsureActive(work);
            int slot = GetSlot(inputIndex);
            ChronicleGuard.ThrowIfTrue(
                slot < 0,
                message: "The flow query was not admitted.");
            return _queries[slot].TakeResult();
        }
    }

    internal void Release(NavigationFlowBatchWork work)
    {
        lock (_sync)
        {
            if (!IsActive(work))
                return;
            for (int i = 0; i < _activeAdmittedCount; i++)
            {
                lock (_queries[i])
                    _queries[i].Dispose();
            }
            _coordinator.Release(_capacityReservation);
            _capacityReservation = default;
            _shortfall = default;
            _active = false;
            _activeGeneration = 0;
            _activeCount = 0;
            _activeAdmittedCount = 0;
            _nextAdmission = 0;
            _nextPublication = 0;
        }
    }

    private void CutCapacitySuffix(int firstRejected)
    {
        int previousCount = _activeAdmittedCount;
        for (int i = firstRejected; i < previousCount; i++)
            _queries[i].Dispose();
        _activeAdmittedCount = firstRejected;
        _nextAdmission = firstRejected;
        _capacityReservation = _coordinator.Trim(
            _capacityReservation,
            firstRejected);
    }

    private void EnsureActive(NavigationFlowBatchWork work)
    {
        if (!IsActive(work))
            throw new ObjectDisposedException(nameof(NavigationFlowBatchWork));
    }

    private bool IsActive(NavigationFlowBatchWork work) =>
        _active
        && work.IsOwnedBy(this)
        && work.Generation == _activeGeneration;
}
