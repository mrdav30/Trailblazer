//=======================================================================
// NavigationAStarAdmissionGate.cs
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

/// <summary>Serializes context-owned A* resource admission.</summary>
internal sealed class NavigationAStarAdmissionGate : IDisposable
{
    private readonly object _sync = new();
    private readonly NavigationWorldGraphStore _store;
    private readonly NavigationQueryLimits _limits;
    private readonly NavigationQueryAdmissionCoordinator _coordinator;
    private readonly NavigationAStarPayloadCache _cache;
    private readonly NavigationAStarQueryWork[] _queries;
    private readonly NavigationWorldGraphLease?[] _leases;
    private readonly NavigationAStarPayloadReservation[] _reservations;
    private readonly NavigationBatchIndex[] _order;
    private ulong _generation;
    private ulong _activeGeneration;
    private NavigationQueryCapacityReservation _capacityReservation;
    private NavigationPayloadShortfall _shortfall;
    private long _deferredMaximum;
    private int _activeCount;
    private int _activeAdmittedCount;
    private int _nextAdmission;
    private int _nextPublication;
    private bool _active;
    private bool _disposed;

    internal NavigationAStarAdmissionGate(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationQueryLimits limits,
        NavigationQueryAdmissionCoordinator coordinator)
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
        _cache = new NavigationAStarPayloadCache(
            world,
            limits.MaxAStarCacheEntries,
            limits.MaxAStarReusablePayloadBytes,
            limits.MaxAStarSinglePayloadBytes,
            limits.MaxAStarActivePayloadBytes,
            limits.MaxAStarActivePayloadLeases);
        int count = Math.Min(coordinator.Capacity, limits.MaxConcurrentNavigationQueries);
        _queries = new NavigationAStarQueryWork[count];
        _leases = new NavigationWorldGraphLease[count];
        _reservations = new NavigationAStarPayloadReservation[count];
        for (int i = 0; i < _queries.Length; i++)
        {
            var workspace = new NavigationAStarWorkspace(
                mapCapacity: limits.AStarWorkspaceMapCapacity,
                endpointPageCapacity: limits.AStarWorkspaceEndpointPageCapacity,
                componentCapacity: limits.AStarWorkspaceComponentCapacity,
                nodeCapacity: limits.AStarWorkspaceNodeCapacity,
                rayCoveredAddressCapacity: limits.RayWorkspaceCoveredAddressCapacity,
                rayTraceIntervalCapacity: limits.RayWorkspaceTraceIntervalCapacity,
                guidePointCapacity: limits.AStarWorkspaceGuidePointCapacity,
                rayBuffers: coordinator.GetRayBuffers(PathAlgorithm.AStar, i, limits));
            _queries[i] = new NavigationAStarQueryWork(world, store, workspace, _cache);
        }
        _order = new NavigationBatchIndex[limits.MaxBatchItems];
    }

    internal NavigationAStarPayloadCache PayloadCache => _cache;

    internal NavigationPlanarRouteWork? BeginScheduledPlanar(GridWorld world, in NavigationPlanarRouteRequest request,
        in NavigationAgentProfile2D sideViewProfile = default)
    {
        lock (_sync)
        {
            if (!CanBegin() || request.GetLogicalRetainedBytes(sideViewProfile) > _limits.MaxBatchDescriptorBytes
                || _coordinator.TryReservePrefix(PathAlgorithm.AStar, 1, out var reservation) == 0)
                return null;
            var query = _queries[0];
            return new NavigationPlanarRouteWork(world, _store, request, query.Workspace, query.RayWork,
                null, reservation, sideViewProfile);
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
        NavigationAStarQueryWork query = _queries[0];
        NavigationQueryCapacityReservation reservation;
        lock (_sync)
        {
            if (!CanBegin() || _coordinator.TryReservePrefix(PathAlgorithm.AStar, 1, out reservation) == 0)
                return NavigationGuideStatus.CapacityExceeded;
            Monitor.Enter(query);
        }
        try
        {
            return NavigationPlanarRouteWork.Find(world, _store, request, query.Workspace, query.RayWork,
                null, route, out count, out cost, retention, out result, sideViewProfile, proofOnly);
        }
        finally
        {
            Monitor.Exit(query);
            _coordinator.Release(reservation);
        }
    }

    internal NavigationAStarQueryStatus Begin(
        PathQuery query,
        out NavigationAStarBatchWork work,
        NavigationCohortSource? sharedSource = null, NavigationGuideRequest? controller = null)
    {
        lock (_sync)
        {
            if (!CanBegin() || !FitsSingleEnvelope(query))
            {
                work = default;
                return NavigationAStarQueryStatus.CapacityExceeded;
            }
            var item = new PathQueryBatchItem(0, query);
            return BeginCore(MemoryMarshal.CreateReadOnlySpan(ref item, 1), out work, sharedSource, controller);
        }
    }

    internal NavigationAStarQueryStatus Begin(
        PathQueryBatch batch,
        out NavigationAStarBatchWork work)
    {
        lock (_sync)
        {
            if (!CanBegin() || !FitsBatchEnvelope(batch))
            {
                work = default;
                return NavigationAStarQueryStatus.CapacityExceeded;
            }
            return BeginCore(batch.Items.AsSpan(0, batch.Count), out work);
        }
    }

    public void Dispose()
    {
        NavigationAStarBatchWork active = default;
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_active)
                active = new NavigationAStarBatchWork(this, _activeGeneration);
        }
        active.Dispose();
        // Detached routes use the reserved worker without holding the admission lock.
        lock (_queries[0]) { }
        _cache.RetireCachedPayloads();
    }

    internal void CancelActive()
    {
        NavigationAStarBatchWork active = default;
        lock (_sync)
        {
            if (_active)
                active = new NavigationAStarBatchWork(this, _activeGeneration);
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

    private bool FitsSingleEnvelope(PathQuery query)
    {
        return PathQueryBatchItem.GetLogicalRetainedBytes(query)
            <= _limits.MaxBatchDescriptorBytes;
    }

    private NavigationAStarQueryStatus BeginCore(
        ReadOnlySpan<PathQueryBatchItem> items,
        out NavigationAStarBatchWork work,
        NavigationCohortSource? sharedSource = null, NavigationGuideRequest? controller = null)
    {
        int count = items.Length;
        NavigationBatchIndex.Prepare(_order, items);
        int candidateCount = _coordinator.TryReservePrefix(
            PathAlgorithm.AStar,
            Math.Min(count, _queries.Length),
            out _capacityReservation);
        int leased = _store.TryAcquirePrefix(_leases.AsSpan(0, candidateCount));
        _capacityReservation = _coordinator.Trim(_capacityReservation, leased);

        _shortfall.Controller = controller;
        int admitted = 0;
        for (; admitted < leased; admitted++)
        {
            PathQuery query = items[_order[admitted].InputIndex].Query;
            long maximumBytes = Math.Min(
                NavigationAStarPayload.GetMaximumRetainedBytes(
                    _limits.AStarWorkspaceGuidePointCapacity,
                    query.AllowTransitions
                        ? _limits.AStarWorkspaceNodeCapacity - 1
                        : 0,
                    _limits.AStarWorkspaceComponentCapacity,
                    _limits.AStarWorkspaceEndpointPageCapacity),
                _limits.MaxAStarSinglePayloadBytes);
            // Diagnose invalid controller orders even while every reader is
            // busy. Explicit batches retain their up-front prefix contract.
            if (controller != null)
            {
                NavigationPayloadShortfall.ValidateProof(controller, _leases[admitted]!, _cache.World);
                _deferredMaximum = maximumBytes;
            }
            else if (sharedSource == null && !_cache.TryReservePayload(maximumBytes, out _reservations[admitted]))
                break;
        }
        for (int i = admitted; i < leased; i++)
        {
            _leases[i]!.Dispose();
            _leases[i] = null;
        }
        _capacityReservation = _coordinator.Trim(_capacityReservation, admitted);
        for (int i = 0; i < admitted; i++)
        {
            _queries[i].BeginReserved(
                items[_order[i].InputIndex].Query,
                _leases[i]!,
                ref _reservations[i], sharedSource, deferReservation: controller != null);
            _leases[i] = null;
        }
        _generation = unchecked(_generation + 1UL);
        _activeGeneration = _generation;
        _activeCount = count;
        _activeAdmittedCount = admitted;
        _nextAdmission = 0;
        _nextPublication = 0;
        _active = true;
        work = new NavigationAStarBatchWork(this, _activeGeneration);
        return NavigationAStarQueryStatus.Pending;
    }

    private int GetSlot(int inputIndex) =>
        NavigationBatchIndex.GetSlot(_order, inputIndex, _activeCount, _activeAdmittedCount);

    internal long GetBlockedPayloadBytes(NavigationAStarBatchWork work)
    {
        lock (_sync)
        {
            EnsureActive(work);
            return _shortfall.BlockedReservation;
        }
    }

    internal int GetAdmittedCount(NavigationAStarBatchWork work)
    {
        lock (_sync)
        {
            EnsureActive(work);
            return _activeAdmittedCount;
        }
    }

    internal bool IsAdmissionComplete(NavigationAStarBatchWork work)
    {
        lock (_sync)
        {
            EnsureActive(work);
            return _nextAdmission >= _activeAdmittedCount;
        }
    }

    internal NavigationAStarQueryStatus GetStatus(
        NavigationAStarBatchWork work,
        int inputIndex)
    {
        lock (_sync)
        {
            EnsureActive(work);
            int slot = GetSlot(inputIndex);
            if (slot < 0)
                return NavigationAStarQueryStatus.CapacityExceeded;
            NavigationAStarQueryWork query = _queries[slot];
            lock (query)
                return query.Status;
        }
    }

    internal bool IsReadyToPublish(
        NavigationAStarBatchWork work,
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
        NavigationAStarBatchWork work,
        int lookupStepLimit,
        int endpointCandidateStepLimit)
    {
        var remaining = new NavigationAcquisitionSlice(lookupStepLimit, endpointCandidateStepLimit);
        AdvanceAdmission(work, ref remaining);
    }

    internal void AdvanceAdmission(NavigationAStarBatchWork work, ref NavigationAcquisitionSlice remaining,
        NavigationRegionProof? region = null)
    {
        lock (_sync)
        {
            EnsureActive(work);
            while (_nextAdmission < _activeAdmittedCount)
            {
                NavigationAStarQueryWork query = _queries[_nextAdmission];
                query.PrepareSearchOrCheckout(ref remaining, ref _shortfall, _deferredMaximum, region);
                if (!query.IsPrepared)
                    return;
                _nextAdmission++;
            }
        }
    }

    internal NavigationAStarQueryStatus AdvanceSearch(
        NavigationAStarBatchWork work,
        int inputIndex,
        int lookupStepLimit,
        int nodeStepLimit,
        int edgeStepLimit,
        int connectionStepLimit)
    {
        var remaining = new NavigationAcquisitionSlice(lookupStepLimit, 0, nodeStepLimit, edgeStepLimit, connectionStepLimit);
        return AdvanceSearch(work, inputIndex, ref remaining);
    }

    internal NavigationAStarQueryStatus AdvanceSearch(
        NavigationAStarBatchWork work, int inputIndex, ref NavigationAcquisitionSlice remaining)
    {
        NavigationAStarQueryWork query;
        lock (_sync)
        {
            EnsureActive(work);
            int slot = GetSlot(inputIndex);
            if (slot < 0)
                return NavigationAStarQueryStatus.CapacityExceeded;
            query = _queries[slot];
            ChronicleGuard.ThrowIfTrue(
                !query.IsPrepared,
                message: "The query has not completed sequential admission.");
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
        NavigationAStarBatchWork work,
        int maximumCount)
    {
        ChronicleGuard.ThrowIfNegative(maximumCount, nameof(maximumCount));
        lock (_sync)
        {
            EnsureActive(work);
            int published = 0;
            while (published < maximumCount
                && _nextPublication < _activeAdmittedCount)
            {
                NavigationAStarQueryWork query = _queries[_nextPublication];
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

    internal NavigationAStarPayloadLease TakeResult(
        NavigationAStarBatchWork work,
        int inputIndex)
    {
        lock (_sync)
        {
            EnsureActive(work);
            int slot = GetSlot(inputIndex);
            ChronicleGuard.ThrowIfTrue(
                slot < 0,
                message: "The query was not admitted.");
            return _queries[slot].TakeResult();
        }
    }

    internal void Release(NavigationAStarBatchWork work)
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
            _deferredMaximum = 0;
            _active = false;
            _activeGeneration = 0;
            _activeCount = 0;
            _activeAdmittedCount = 0;
            _nextAdmission = 0;
            _nextPublication = 0;
        }
    }

    private void EnsureActive(NavigationAStarBatchWork work)
    {
        if (!IsActive(work))
            throw new ObjectDisposedException(nameof(NavigationAStarBatchWork));
    }

    private bool IsActive(NavigationAStarBatchWork work) =>
        _active
        && work.IsOwnedBy(this)
        && work.Generation == _activeGeneration;
}
