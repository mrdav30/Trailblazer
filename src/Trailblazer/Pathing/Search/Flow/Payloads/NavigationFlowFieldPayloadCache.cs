//=======================================================================
// NavigationFlowFieldPayloadCache.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Stores bounded destination-centric canonical flow-field prefixes.</summary>
internal sealed partial class NavigationFlowFieldPayloadCache : IDisposable
{
    internal NavigationAcquisitionDiagnostics AcquisitionDiagnostics { get; } = new();

    private enum PrefixRelation : byte
    {
        ReuseExisting = 0,
        CandidateLonger = 1,
        KeepSeparate = 2
    }

    private readonly object _sync = new();
    private readonly GridWorld _world;
    private readonly NavigationPayloadIndex<NavigationFlowFieldPayloadKey, CacheEntry> _index;
    private readonly LeaseSlot[] _leaseSlots;
    private readonly int[] _freeLeaseSlots;
    private readonly long _maximumReusableBytes;
    private readonly long _maximumSinglePayloadBytes;
    private readonly long _maximumActivePayloadBytes;
    private int _freeLeaseCount;
    private int _activeLeaseCount;
    private int _reservedLeaseCount;
    private long _cachedBytes;
    private long _leasedBytes;
    private long _detachedBytes;
    private long _reservedPayloadBytes;
    private long _availability;
    private bool _disposed;
    private NavigationFlowFieldGuideLease?[] _freeGuides;
    private int _freeGuideCount;
    private readonly int _guideMapCapacity;
    private NavigationFlowRecoveryWorkspace[] _recovery;
    private readonly NavigationImmediateRayWorkspace _immediateRayWorkspace;

    internal NavigationFlowFieldPayload? PeekStorageCandidate(long rows) =>
        _index.PeekStorageCandidate(_sync, rows)?.Payload;

    internal NavigationFlowFieldPayloadCache(
        GridWorld world,
        int maxEntries,
        long maxReusableBytes,
        long maxSinglePayloadBytes,
        long maxActivePayloadBytes,
        int maxActiveLeases,
        int guideMapCapacity,
        NavigationImmediateRayWorkspace immediateRayWorkspace,
        int snapshotCapacity = int.MaxValue)
    {
        ChronicleGuard.ThrowIfNull(world, nameof(world));
        ChronicleGuard.ThrowIfNegative(maxEntries, nameof(maxEntries));
        if (maxReusableBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maxReusableBytes));
        if (maxSinglePayloadBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maxSinglePayloadBytes));
        if (maxActivePayloadBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maxActivePayloadBytes));
        ChronicleGuard.ThrowIfNegative(maxActiveLeases, nameof(maxActiveLeases));
        ChronicleGuard.ThrowIfNegative(guideMapCapacity, nameof(guideMapCapacity));
        ChronicleGuard.ThrowIfNull(immediateRayWorkspace, nameof(immediateRayWorkspace));
        ChronicleGuard.ThrowIfArgument(
            maxSinglePayloadBytes > maxActivePayloadBytes,
            nameof(maxSinglePayloadBytes),
            "A single payload cannot exceed the complete active-payload byte ceiling.");

        _world = world;
        _index = new NavigationPayloadIndex<NavigationFlowFieldPayloadKey, CacheEntry>(maxEntries);
        _leaseSlots = maxActiveLeases == 0
            ? Array.Empty<LeaseSlot>()
            : new LeaseSlot[maxActiveLeases];
        _freeLeaseSlots = maxActiveLeases == 0
            ? Array.Empty<int>()
            : new int[maxActiveLeases];
        for (int i = 0; i < _freeLeaseSlots.Length; i++)
            _freeLeaseSlots[i] = _freeLeaseSlots.Length - i - 1;
        _freeLeaseCount = _freeLeaseSlots.Length;
        _freeGuides = maxActiveLeases == 0
            ? Array.Empty<NavigationFlowFieldGuideLease?>()
            : new NavigationFlowFieldGuideLease[maxActiveLeases];
        for (int i = 0; i < _freeGuides.Length; i++)
            _freeGuides[i] = new NavigationFlowFieldGuideLease();
        _recovery = new NavigationFlowRecoveryWorkspace[Math.Min(maxActiveLeases, snapshotCapacity)];
        for (int i = 0; i < _recovery.Length; i++)
            _recovery[i] = new NavigationFlowRecoveryWorkspace(guideMapCapacity);
        _freeGuideCount = _freeGuides.Length;
        _guideMapCapacity = guideMapCapacity;
        _immediateRayWorkspace = immediateRayWorkspace;
        _maximumReusableBytes = maxReusableBytes;
        _maximumSinglePayloadBytes = maxSinglePayloadBytes;
        _maximumActivePayloadBytes = maxActivePayloadBytes;
    }

    // A sample owns both slots until it returns. Use the smaller pool without
    // a second checkout or lock. Reset invalidates a live guide but cannot
    // recycle its payload slot until the reader releases its lock and detaches.
    internal NavigationFlowRecoveryWorkspace GetRecoveryWorkspace(int payloadSlot, NavigationWorldGraphLease snapshot) =>
        _recovery[_recovery.Length == _leaseSlots.Length ? payloadSlot : snapshot.Slot];

    internal int Count
    {
        get { lock (_sync) return _index.Count; }
    }

    internal NavigationImmediateRayWorkspace ImmediateRayWorkspace =>
        _immediateRayWorkspace;

    internal GridWorld World => _world;

    internal long CachedBytes
    {
        get { lock (_sync) return _cachedBytes; }
    }

    internal long LeasedBytes
    {
        get { lock (_sync) return _leasedBytes; }
    }

    internal long DetachedBytes
    {
        get { lock (_sync) return _detachedBytes; }
    }

    internal long ReservedPayloadBytes
    {
        get { lock (_sync) return _reservedPayloadBytes; }
    }

    internal int ActiveLeaseCount
    {
        get { lock (_sync) return _activeLeaseCount; }
    }

    internal int ReservedLeaseCount
    {
        get { lock (_sync) return _reservedLeaseCount; }
    }

    internal long MaximumSinglePayloadBytes => _maximumSinglePayloadBytes;

    internal NavigationGuideStatus TryCreateGuide(
        NavigationWorldGraphStore store,
        NavigationFlowQueryResult result,
        out NavigationFlowFieldLease guide)
    {
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        guide = default;
        NavigationFlowFieldPayloadLease payloadLease = result.PayloadLease;
        NavigationFlowFieldGuideLease? inner = null;
        NavigationFlowFieldPayload? payload = null;
        NavigationGuideStatus status = NavigationGuideStatus.Stale;
        int slot = -1;
        ulong generation = 0;
        FixedMathSharp.Fixed64 originIntegrationCost = FixedMathSharp.Fixed64.Zero;
        NavigationWorldGraph? validatedGraph = null;
        GraphDependencyStamp? endpointProof = null;
        lock (_sync)
        {
            if (!_disposed
                && payloadLease.IsOwnedBy(this, out slot, out generation))
            {
                ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
                if (leaseSlot.Generation == generation
                    && leaseSlot.State == LeaseSlotState.ActivePayload
                    && leaseSlot.Entry != null
                    && !leaseSlot.Entry.IsInvalidated)
                {
                    payload = leaseSlot.Entry.Payload;
                    endpointProof = leaseSlot.EndpointProof;
                    NavigationWorldGraph current = store.Current;
                    if (!current.FitsSpatialMapCapacity(_guideMapCapacity))
                    {
                        status = NavigationGuideStatus.CapacityExceeded;
                    }
                    else if (!IsPayloadCurrent(current, payload))
                    {
                        leaseSlot.Entry.IsInvalidated = true;
                    }
                    else if (endpointProof != null && !current.IsDependencyCurrent(endpointProof))
                    {
                        status = NavigationGuideStatus.Stale;
                    }
                    else if (!payload.TryGetNode(
                            result.ResolvedOrigin,
                            payload.Key.StartMedium,
                            out NavigationFlowFieldNode origin))
                    {
                        status = NavigationGuideStatus.Stale;
                    }
                    else
                    {
                        validatedGraph = current;
                        inner = RentGuide(_freeGuides, ref _freeGuideCount);
                        leaseSlot.State = LeaseSlotState.ActiveGuide;
                        originIntegrationCost = origin.IntegrationCost;
                        status = NavigationGuideStatus.Success;
                    }
                }
            }
        }
        if (status != NavigationGuideStatus.Success)
        {
            payloadLease.Dispose();
            return status;
        }
        NavigationFlowFieldGuideLease activeGuide = inner!;
        NavigationFlowFieldPayload activePayload = payload!;
        activeGuide.Bind(
            this,
            store,
            slot,
            generation,
            result.ResolvedOrigin,
            activePayload.Key.StartMedium,
            originIntegrationCost,
            endpointProof);
        guide = new NavigationFlowFieldLease(activeGuide);
        bool currentAfterBind = IsBoundGuideCurrent(
            TryGetGuidePayload(slot, generation, out _),
            IsPayloadCurrent(store.Current, activePayload, validatedGraph)
                && NavigationEndpointProofWork.IsCurrent(store, endpointProof));
        return ResolveBoundGuideValidation(currentAfterBind, ref guide);
    }

    internal static bool IsBoundGuideCurrent(
        NavigationFlowFieldStatus leaseStatus,
        bool payloadCurrent) =>
        leaseStatus == NavigationFlowFieldStatus.Success && payloadCurrent;

    internal static NavigationGuideStatus ResolveBoundGuideValidation(
        bool current,
        ref NavigationFlowFieldLease guide)
    {
        if (current)
            return NavigationGuideStatus.Success;
        guide.Dispose();
        guide = default;
        return NavigationGuideStatus.Stale;
    }

    internal NavigationFlowFieldStatus TryCheckout(
        NavigationWorldGraphStore store,
        NavigationWorldGraph expectedGraph,
        in NavigationFlowFieldPayloadKey key,
        NavigationCellAddress requiredOrigin,
        out NavigationFlowFieldPayloadLease lease,
        out NavigationFlowFieldPayload? proof,
        bool scheduled = false,
        ulong requestWorldChangeSequence = 0) =>
        TryCheckout(store, expectedGraph, key, requiredOrigin, out lease, out proof, out _, scheduled, requestWorldChangeSequence);

    internal NavigationFlowFieldStatus TryCheckout(
        NavigationWorldGraphStore store,
        NavigationWorldGraph expectedGraph,
        in NavigationFlowFieldPayloadKey key,
        NavigationCellAddress requiredOrigin,
        out NavigationFlowFieldPayloadLease lease,
        out NavigationFlowFieldPayload? proof,
        out long blockedReservation,
        bool scheduled,
        ulong requestWorldChangeSequence)
    {
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(expectedGraph, nameof(expectedGraph));
        lease = default;
        proof = null;
        blockedReservation = 0;
        NavigationFlowFieldPayload? checkedPayload = null;
        NavigationWorldGraph? validatedGraph = null;
        NavigationFlowFieldStatus status;
        lock (_sync)
        {
            if (_disposed)
                return NavigationFlowFieldStatus.Stale;
            int slot = _index.Find(key, out _);
            if (slot < 0)
                return NavigationFlowFieldStatus.Pending;
            CacheEntry entry = _index[slot];
            NavigationWorldGraph graph = store.Current;
            if (!IsPayloadCurrent(graph, entry.Payload))
            {
                bool currentQueryMiss = scheduled
                    && ReferenceEquals(graph, expectedGraph)
                    && _world.IsActive
                    && _world.ChangeSequence == requestWorldChangeSequence
                    && IsWorldCurrent(entry.Payload)
                    && !graph.IsDependencyCurrent(entry.Payload.Dependencies);
                ulong composition = _world.CompositionChangeSequence;
                currentQueryMiss |= !entry.Payload.WorldChangeSequence.HasValue && ReferenceEquals(graph, expectedGraph)
                    && composition > entry.Payload.CompositionReadSequence && composition <= requestWorldChangeSequence;
                RemoveAt(slot, invalidate: true);
                return currentQueryMiss ? NavigationFlowFieldStatus.Pending : NavigationFlowFieldStatus.Stale;
            }
            validatedGraph = graph;
            if (!IsPayloadCurrent(expectedGraph, entry.Payload, validatedGraph))
                return NavigationFlowFieldStatus.Pending;
            checkedPayload = entry.Payload;
            status = ClassifyCoverage(checkedPayload, requiredOrigin);
            if (status == NavigationFlowFieldStatus.Success)
            {
                if (!TryCheckout(entry, out lease, out blockedReservation))
                    return NavigationFlowFieldStatus.CapacityExceeded;
                _index.Touch(slot);
            }
            else if (status is NavigationFlowFieldStatus.NoPath
                or NavigationFlowFieldStatus.CostOverflow)
            {
                _index.Touch(slot);
            }
        }
        if (status != NavigationFlowFieldStatus.Pending)
        {
            status = CompletePostLockValidation(
                store,
                checkedPayload!,
                status,
                ref lease,
                validatedGraph);
            proof = ResolveValidatedProof(status, checkedPayload);
        }
        else if (scheduled)
        {
            // The candidate carries no lease. Only a validated continuation
            // of this exact field may use its immutable first rows.
            proof = checkedPayload;
        }
        return status;
    }

    internal NavigationFlowFieldStatus TryPublishOrPromote(
        NavigationWorldGraphStore store,
        NavigationFlowFieldPayload payload,
        NavigationCellAddress requiredOrigin,
        ref NavigationFlowFieldReservation reservation,
        out NavigationFlowFieldPayloadLease lease)
    {
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(payload, nameof(payload));
        lease = default;
        NavigationFlowFieldPayload? canonical = null;
        NavigationFlowFieldStatus status;
        lock (_sync)
        {
            if (_disposed || !TryGetReservationSlot(reservation, out int reservationSlot))
                return NavigationFlowFieldStatus.Stale;
            ref LeaseSlot reserved = ref _leaseSlots[reservationSlot];
            if (payload.RetainedBytes > reserved.MaximumBytes)
                return NavigationFlowFieldStatus.CapacityExceeded;
            NavigationWorldGraph graph = store.Current;
            if (!IsPayloadCurrent(graph, payload))
                return NavigationFlowFieldStatus.Stale;

            int currentSlot = _index.Find(payload.Key, out int hash);
            if (currentSlot >= 0
                && !IsPayloadCurrent(graph, _index[currentSlot].Payload))
            {
                RemoveAt(currentSlot, invalidate: true);
                currentSlot = -1;
            }

            status = ClassifyCoverage(payload, requiredOrigin);

            CacheEntry? incumbent = currentSlot >= 0 ? _index[currentSlot] : null;
            PrefixRelation relation = incumbent == null
                ? PrefixRelation.CandidateLonger
                : ComparePrefixes(graph, incumbent.Payload, payload);
            if (relation == PrefixRelation.ReuseExisting)
            {
                canonical = incumbent!.Payload;
                status = ClassifyCoverage(canonical, requiredOrigin);
                if (!TryFinishExisting(currentSlot, incumbent, status, reservationSlot, ref reservation, out lease))
                    return NavigationFlowFieldStatus.CapacityExceeded;
            }
            else
            {
                canonical = payload;
                // A simultaneous build may need its own start proof. Use its
                // reservation without evicting a field with equal or wider coverage.
                bool keepSeparate = relation == PrefixRelation.KeepSeparate;
                PublishCandidate(payload, status, currentSlot, hash, reservationSlot, ref reservation, out lease, keepSeparate);
                if (!keepSeparate && incumbent != null)
                    AcquisitionDiagnostics.RecordPromotion();
            }
        }

        return CompletePostLockValidation(
            store,
            canonical!,
            status,
            ref lease);
    }

    internal NavigationFlowFieldStatus TryGetPayload(
        int slot,
        ulong generation,
        out NavigationFlowFieldPayload payload)
    {
        lock (_sync)
        {
            ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
            CacheEntry? entry = leaseSlot.Entry;
            if (leaseSlot.Generation == generation
                && leaseSlot.State == LeaseSlotState.ActivePayload
                && entry != null
                && !entry!.IsInvalidated)
            {
                payload = entry!.Payload;
                return NavigationFlowFieldStatus.Success;
            }
        }
        payload = null!;
        return NavigationFlowFieldStatus.Stale;
    }

    internal NavigationFlowFieldStatus TryGetGuidePayload(
        int slot,
        ulong generation,
        out NavigationFlowFieldPayload payload)
    {
        lock (_sync)
        {
            ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
            CacheEntry? entry = leaseSlot.Entry;
            if (leaseSlot.Generation == generation
                && leaseSlot.State == LeaseSlotState.ActiveGuide
                && entry != null
                && !entry!.IsInvalidated)
            {
                payload = entry!.Payload;
                return NavigationFlowFieldStatus.Success;
            }
        }
        payload = null!;
        return NavigationFlowFieldStatus.Stale;
    }

    internal void RemoveExact(NavigationFlowFieldPayload payload)
    {
        ChronicleGuard.ThrowIfNull(payload, nameof(payload));
        InvalidateExact(payload);
    }

    internal void Reset()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            ResetUnderLock();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            ResetUnderLock();
            _freeGuides = Array.Empty<NavigationFlowFieldGuideLease?>();
            _freeGuideCount = 0;
            _disposed = true;
            ReleaseIdleRecovery();
        }
    }

    private bool TryFinishExisting(
        int currentSlot,
        CacheEntry incumbent,
        NavigationFlowFieldStatus status,
        int reservationSlot,
        ref NavigationFlowFieldReservation reservation,
        out NavigationFlowFieldPayloadLease lease)
    {
        lease = default;
        if (status == NavigationFlowFieldStatus.Success)
        {
            if (!CanActivate(incumbent, reservationSlot))
                return false;
            lease = ConvertReservation(
                incumbent,
                reservationSlot,
                ref reservation);
        }
        else
        {
            ReleaseReservationSlot(reservationSlot);
            reservation = default;
        }
        _index.Touch(currentSlot);
        return true;
    }

    private void PublishCandidate(
        NavigationFlowFieldPayload payload,
        NavigationFlowFieldStatus status,
        int currentSlot,
        int hash,
        int reservationSlot,
        ref NavigationFlowFieldReservation reservation,
        out NavigationFlowFieldPayloadLease lease,
        bool keepSeparate)
    {
        lease = default;
        bool reusable = !keepSeparate && _index.Capacity > 0
            && payload.RetainedBytes <= _maximumReusableBytes;
        if (!reusable && status != NavigationFlowFieldStatus.Success)
        {
            ReleaseReservationSlot(reservationSlot);
            reservation = default;
            return;
        }

        CacheEntry candidate;
        if (reusable)
        {
            if (currentSlot >= 0)
                RemoveAt(currentSlot, invalidate: false);
            while (_index.Count >= _index.Capacity || payload.RetainedBytes > _maximumReusableBytes - _cachedBytes)
                RemoveAt(_index.LeastRecent, invalidate: false);
            candidate = new CacheEntry(payload, isCached: true);
            _index.Add(candidate, hash);
            _cachedBytes = checked(_cachedBytes + payload.RetainedBytes);
        }
        else
        {
            candidate = new CacheEntry(payload, isCached: false);
        }

        if (status == NavigationFlowFieldStatus.Success)
        {
            lease = ConvertReservation(candidate, reservationSlot, ref reservation);
        }
        else
        {
            ReleaseReservationSlot(reservationSlot);
            reservation = default;
        }
    }

    internal bool IsWorldCurrent(NavigationFlowFieldPayload payload) =>
        NavigationSearchFinalizationRules.IsWorldProofCurrent(_world, payload.CompositionReadSequence, payload.WorldChangeSequence.HasValue);

    internal bool IsPayloadCurrent(
        NavigationWorldGraph graph,
        NavigationFlowFieldPayload payload,
        NavigationWorldGraph? validatedGraph = null) =>
        // The optional proof belongs to this exact payload and this method call.
        // Raw world changes remain live even when the immutable root is unchanged.
        (ReferenceEquals(graph, validatedGraph)
            || graph.IsDependencyCurrent(payload.Dependencies))
        && IsWorldCurrent(payload);

    internal NavigationFlowFieldStatus CompletePostLockValidation(
        NavigationWorldGraphStore store,
        NavigationFlowFieldPayload payload,
        NavigationFlowFieldStatus status,
        ref NavigationFlowFieldPayloadLease lease,
        NavigationWorldGraph? validatedGraph = null)
    {
        if (IsPayloadCurrent(store.Current, payload, validatedGraph))
            return status;
        InvalidateExact(payload);
        lease.Dispose();
        lease = default;
        return NavigationFlowFieldStatus.Stale;
    }

    private void InvalidateExact(NavigationFlowFieldPayload payload)
    {
        lock (_sync)
        {
            int slot = _index.Find(payload.Key, out _);
            if (slot >= 0 && ReferenceEquals(_index[slot].Payload, payload))
                RemoveAt(slot, invalidate: true);
            for (int i = 0; i < _leaseSlots.Length; i++)
            {
                ref LeaseSlot leaseSlot = ref _leaseSlots[i];
                if ((leaseSlot.State is LeaseSlotState.ActivePayload
                        or LeaseSlotState.ActiveGuide)
                    && leaseSlot.Entry != null
                    && ReferenceEquals(leaseSlot.Entry.Payload, payload))
                {
                    leaseSlot.Entry.IsInvalidated = true;
                }
            }
        }
    }

    private void ResetUnderLock()
    {
        while (_index.LeastRecent >= 0)
            RemoveAt(_index.LeastRecent, invalidate: true);
        for (int i = 0; i < _leaseSlots.Length; i++)
        {
            ref LeaseSlot leaseSlot = ref _leaseSlots[i];
            if (leaseSlot.State == LeaseSlotState.Reserved)
            {
                _reservedPayloadBytes -= leaseSlot.MaximumBytes;
                _reservedLeaseCount--;
                RecycleLeaseSlot(i);
            }
            else if (leaseSlot.State is LeaseSlotState.ActivePayload
                or LeaseSlotState.ActiveGuide)
            {
                leaseSlot.Entry!.IsInvalidated = true;
            }
        }
    }

    private void RemoveAt(int slot, bool invalidate)
    {
        CacheEntry entry = _index[slot];
        _cachedBytes = checked(_cachedBytes - entry.Payload.RetainedBytes);
        entry.IsCached = false;
        entry.IsInvalidated = entry.IsInvalidated || invalidate;
        if (entry.LeaseCount != 0)
            _detachedBytes = checked(_detachedBytes + entry.Payload.RetainedBytes);
        _index.Remove(slot);
    }

    private sealed class CacheEntry : INavigationPayloadEntry<NavigationFlowFieldPayloadKey>
    {
        internal CacheEntry(NavigationFlowFieldPayload payload, bool isCached)
        {
            Payload = payload;
            IsCached = isCached;
        }

        internal NavigationFlowFieldPayload Payload { get; }

        public bool Matches(in NavigationFlowFieldPayloadKey key) => Payload.Key.Matches(key);

        internal int LeaseCount { get; set; }
        internal bool IsCached { get; set; }
        internal bool IsInvalidated { get; set; }
    }

    private struct LeaseSlot
    {
        internal CacheEntry? Entry;
        internal GraphDependencyStamp? EndpointProof;
        internal long MaximumBytes;
        internal ulong Generation;
        internal LeaseSlotState State;
    }
}
