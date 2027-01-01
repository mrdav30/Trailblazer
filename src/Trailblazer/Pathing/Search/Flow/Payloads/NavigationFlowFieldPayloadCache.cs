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

    // An optional speedup must yield to ordinary reservation under pressure.
    // The subsequent checkout or reservation is still authoritative.
    internal bool HasHeadroom(int readers, long maximum, long proof)
    {
        lock (_sync)
            return readers <= _freeLeaseCount && maximum <= _maximumSinglePayloadBytes
                && (_maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes) / (maximum + proof) >= readers;
    }

    // A cold miss may now be covered by another origin. A live field
    // needs only a reader and any incremental proof bytes. Reconsider
    // once after a release or publication, never on every unchanged frame.
    internal bool CanResume(long observed)
    {
        lock (_sync)
            return _freeLeaseCount > 0
                ? observed != AvailabilityVersion(_availability)
                : _activeLeaseCount + _reservedLeaseCount == 0; // The last reader slot retired.
    }

    // Reserve zero and negative values for non-waiting outcomes, including
    // across wrap. The version is compared for equality only.
    private static long AvailabilityVersion(long counter) => (counter & (long.MaxValue >> 1)) + 1;

    private void SignalAvailability() => _availability = unchecked(_availability + 1);

    private long ClassifyReservation(long bytes)
    {
        if (_disposed)
            return NavigationPayloadShortfall.Impossible;
        long missing = NavigationPayloadShortfall.Classify(bytes, _maximumSinglePayloadBytes,
            _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes,
            _freeLeaseCount, _activeLeaseCount + _reservedLeaseCount);
        return missing is 0 or NavigationPayloadShortfall.Impossible ? missing : AvailabilityVersion(_availability);
    }

    internal bool TryReservePayload(long maximumBytes, out NavigationFlowFieldReservation reservation) =>
        TryReservePayload(maximumBytes, out reservation, out _);

    internal bool TryReservePayload(
        long maximumBytes,
        out NavigationFlowFieldReservation reservation,
        out long blockedReservation)
    {
        if (maximumBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        reservation = default;
        lock (_sync)
        {
            blockedReservation = ClassifyReservation(maximumBytes);
            if (blockedReservation != 0)
                return false;
            IssueLeaseSlot(out int slot, out ulong generation);
            ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
            leaseSlot.State = LeaseSlotState.Reserved;
            leaseSlot.MaximumBytes = maximumBytes;
            _reservedLeaseCount++;
            _reservedPayloadBytes = checked(_reservedPayloadBytes + maximumBytes);
            reservation = new NavigationFlowFieldReservation(this, slot, generation);
            return true;
        }
    }

    internal void ReleasePayloadReservation(
        ref NavigationFlowFieldReservation reservation)
    {
        if (reservation.Owner == null)
        {
            reservation = default;
            return;
        }
        if (!ReferenceEquals(reservation.Owner, this))
            return;
        NavigationFlowFieldReservation released = reservation;
        reservation = default;
        lock (_sync)
        {
            if (TryGetReservationSlot(released, out int slot))
                ReleaseReservationSlot(slot);
        }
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

    internal static NavigationFlowFieldPayload? ResolveValidatedProof(
        NavigationFlowFieldStatus status,
        NavigationFlowFieldPayload payload) => status == NavigationFlowFieldStatus.Stale
        ? null
        : payload;

    internal bool TryReserveEndpointProof(long bytes)
    {
        NavigationPayloadShortfall shortfall = default;
        return TryReserveEndpointProof(bytes, ref shortfall);
    }

    internal bool TryReserveEndpointProof(long bytes, ref NavigationPayloadShortfall shortfall)
    {
        lock (_sync)
        {
            if (_disposed || bytes > _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes)
            {
                shortfall.RejectProof(bytes, _maximumActivePayloadBytes);
                if (shortfall.BlockedReservation > 0)
                    shortfall.BlockedReservation = AvailabilityVersion(_availability);
                return false;
            }
            _reservedPayloadBytes += bytes;
            return true;
        }
    }

    internal void ReleaseEndpointProof(ref long bytes)
    {
        if (bytes == 0)
            return;
        lock (_sync)
        {
            _reservedPayloadBytes -= bytes;
            bytes = 0;
            SignalAvailability();
        }
    }

    internal bool TryAttachEndpointProof(NavigationFlowFieldPayloadLease lease,
        GraphDependencyStamp? proof, ref long reservedBytes)
    {
        lock (_sync)
        {
            if (!lease.IsOwnedBy(this, out int slot, out ulong generation)) return false;
            ref LeaseSlot owned = ref _leaseSlots[slot];
            if (owned.Generation != generation || owned.State != LeaseSlotState.ActivePayload
                || owned.Entry == null || owned.Entry.IsInvalidated) return false;
            ChronicleGuard.ThrowIfTrue((proof?.RetainedBytes ?? 0) > reservedBytes,
                message: "Endpoint proof must be reserved before attachment.");
            _leasedBytes += (proof?.RetainedBytes ?? 0) - (owned.EndpointProof?.RetainedBytes ?? 0);
            owned.EndpointProof = proof;
            _reservedPayloadBytes -= reservedBytes;
            reservedBytes = 0;
            return true;
        }
    }

    internal NavigationFlowFieldStatus TryCheckoutShared(
        NavigationWorldGraphStore store, NavigationWorldGraph expectedGraph,
        in NavigationFlowFieldPayloadKey key, NavigationCellAddress origin,
        NavigationCohortSource source, GraphDependencyStamp? endpointProof,
        out NavigationFlowFieldPayloadLease lease, out NavigationFlowFieldPayload? proof,
        long reservedEndpointProofBytes = 0, bool preserveSourceProof = false, bool transferIfProofFull = false)
    {
        lease = default;
        proof = null;
        NavigationFlowFieldStatus status;
        lock (_sync)
        {
            if (_disposed || !source.HasFlow
                || !source.Flow.IsOwnedBy(this, out int slot, out ulong generation))
                return NavigationFlowFieldStatus.Stale;
            ref LeaseSlot pin = ref _leaseSlots[slot];
            CacheEntry? entry = pin.Entry;
            if (pin.Generation != generation || pin.State != LeaseSlotState.ActivePayload
                || entry == null || entry.IsInvalidated)
                return NavigationFlowFieldStatus.Stale;
            if (!entry.Payload.Key.Matches(key))
                return NavigationFlowFieldStatus.Pending;
            if (preserveSourceProof) endpointProof = pin.EndpointProof;
            // Reuse the payload check only for this immutable graph. A world
            // edit or either reader's endpoint proof can still invalidate it.
            if (!IsPayloadCurrent(expectedGraph, entry.Payload)
                || !IsPayloadCurrent(store.Current, entry.Payload, expectedGraph)
                || !NavigationEndpointProofWork.IsCurrent(store, pin.EndpointProof)
                || !NavigationEndpointProofWork.IsCurrent(store, endpointProof))
                return NavigationFlowFieldStatus.Stale;
            proof = entry.Payload;
            status = ClassifyCoverage(proof, origin);
            if (status == NavigationFlowFieldStatus.Success)
            {
                long proofBytes = endpointProof?.RetainedBytes ?? 0;
                long spare = _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes + reservedEndpointProofBytes;
                bool transfer = source.Transfer || _freeLeaseCount == 0
                    || NavigationPayloadShortfall.NeedsProofTransfer(preserveSourceProof, transferIfProofFull, proofBytes, spare);
                long replacedBytes = transfer ? pin.EndpointProof?.RetainedBytes ?? 0 : 0;
                if (proofBytes - replacedBytes > spare)
                {
                    proof = null;
                    return NavigationFlowFieldStatus.CapacityExceeded;
                }
                if (transfer)
                {
                    lease = source.Flow;
                    source.Flow = default;
                    source.HasFlow = false;
                }
                else
                    lease = Checkout(entry);
                lease.IsOwnedBy(this, out int targetSlot, out _);
                _leasedBytes -= _leaseSlots[targetSlot].EndpointProof?.RetainedBytes ?? 0;
                _leaseSlots[targetSlot].EndpointProof = endpointProof;
                _leasedBytes += proofBytes;
                if (replacedBytes > proofBytes)
                    SignalAvailability();
            }
        }
        return CompleteSharedCheckoutValidation(store, endpointProof, status, ref lease, ref proof, expectedGraph);
    }

    internal NavigationFlowFieldStatus CompleteSharedCheckoutValidation(
        NavigationWorldGraphStore store, GraphDependencyStamp? endpointProof,
        NavigationFlowFieldStatus status, ref NavigationFlowFieldPayloadLease lease,
        ref NavigationFlowFieldPayload? proof, NavigationWorldGraph validatedGraph)
    {
        status = CompletePostLockValidation(store, proof!, status, ref lease, validatedGraph);
        if (!NavigationEndpointProofWork.IsCurrent(store, endpointProof))
        {
            lease.Dispose();
            lease = default;
            proof = null;
            return NavigationFlowFieldStatus.Stale;
        }
        if (status is NavigationFlowFieldStatus.Pending or NavigationFlowFieldStatus.Stale)
            proof = null;
        return status;
    }

    internal bool IsExactProofCurrent(
        NavigationWorldGraphStore store,
        NavigationFlowFieldPayload proof,
        NavigationCellAddress requiredOrigin,
        NavigationFlowFieldStatus expectedStatus)
    {
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(proof, nameof(proof));
        bool current;
        lock (_sync)
        {
            int slot = _index.Find(proof.Key, out _);
            current = !_disposed
                && slot >= 0
                && ReferenceEquals(_index[slot].Payload, proof)
                && IsPayloadCurrent(store.Current, proof)
                && ClassifyCoverage(proof, requiredOrigin) == expectedStatus;
        }
        if (current && IsPayloadCurrent(store.Current, proof))
        {
            return true;
        }
        InvalidateExact(proof);
        return false;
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

    internal bool IsEndpointProofCurrent(NavigationFlowFieldPayloadLease lease, NavigationWorldGraph graph)
    {
        lock (_sync)
        {
            if (!lease.IsOwnedBy(this, out int slot, out ulong generation))
                return false;
            ref LeaseSlot owned = ref _leaseSlots[slot];
            return owned.Generation == generation && owned.State == LeaseSlotState.ActivePayload
                && (owned.EndpointProof == null || graph.IsDependencyCurrent(owned.EndpointProof));
        }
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

    internal void Return(int slot, ulong generation, bool signal = true)
    {
        lock (_sync)
        {
            ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
            bool active = leaseSlot.Generation == generation
                && leaseSlot.State == LeaseSlotState.ActivePayload
                && leaseSlot.Entry != null;
            if (!active)
            {
                return;
            }
            CacheEntry entry = leaseSlot.Entry!;
            _leasedBytes -= leaseSlot.EndpointProof?.RetainedBytes ?? 0;
            entry.LeaseCount--;
            _activeLeaseCount--;
            if (entry.LeaseCount == 0)
            {
                _leasedBytes = checked(_leasedBytes - entry.Payload.RetainedBytes);
                if (!entry.IsCached)
                    _detachedBytes = checked(_detachedBytes - entry.Payload.RetainedBytes);
            }
            RecycleLeaseSlot(slot, signal);
        }
    }

    internal void ReturnDetachedGuide(
        NavigationFlowFieldGuideLease guide,
        ulong generation,
        int slot)
    {
        lock (_sync)
        {
            ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
            CacheEntry entry = leaseSlot.Entry!;
            _leasedBytes -= leaseSlot.EndpointProof?.RetainedBytes ?? 0;
            entry.LeaseCount--;
            _activeLeaseCount--;
            if (entry.LeaseCount == 0)
            {
                _leasedBytes = checked(_leasedBytes - entry.Payload.RetainedBytes);
                if (!entry.IsCached)
                {
                    _detachedBytes = checked(
                        _detachedBytes - entry.Payload.RetainedBytes);
                }
            }
            RecycleLeaseSlot(slot);
            _freeGuideCount = RetainGuideIfReusable(
                generation,
                _disposed,
                guide,
                _freeGuides,
                _freeGuideCount);
        }
    }

    internal static int RetainGuideIfReusable(
        ulong generation,
        bool disposed,
        NavigationFlowFieldGuideLease guide,
        NavigationFlowFieldGuideLease?[] freeGuides,
        int freeGuideCount)
    {
        if (disposed
            || !NavigationGenerationCounter.CanAdvance(generation)
            || freeGuideCount >= freeGuides.Length)
        {
            return freeGuideCount;
        }
        freeGuides[freeGuideCount] = guide;
        return freeGuideCount + 1;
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

    // Disposal can invalidate a sample already using a workspace. The final
    // live slot returns only after its owner leaves the sample's critical section.
    private void ReleaseIdleRecovery()
    {
        if (_disposed && _activeLeaseCount == 0)
            _recovery = Array.Empty<NavigationFlowRecoveryWorkspace>();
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

    private bool TryCheckout(
        CacheEntry entry,
        out NavigationFlowFieldPayloadLease lease,
        out long blockedReservation)
    {
        lease = default;
        blockedReservation = ClassifyReservation(entry.LeaseCount == 0 ? entry.Payload.RetainedBytes : 0);
        if (blockedReservation != 0)
            return false;
        lease = Checkout(entry);
        return true;
    }

    private NavigationFlowFieldPayloadLease Checkout(CacheEntry entry)
    {
        IssueLeaseSlot(out int slot, out ulong generation);
        ActivateEntry(entry);
        ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
        leaseSlot.State = LeaseSlotState.ActivePayload;
        leaseSlot.Entry = entry;
        _activeLeaseCount++;
        return new NavigationFlowFieldPayloadLease(this, slot, generation);
    }

    private NavigationFlowFieldPayloadLease ConvertReservation(
        CacheEntry entry,
        int reservationSlot,
        ref NavigationFlowFieldReservation reservation)
    {
        ref LeaseSlot leaseSlot = ref _leaseSlots[reservationSlot];
        _reservedPayloadBytes -= leaseSlot.MaximumBytes;
        _reservedLeaseCount--;
        leaseSlot.MaximumBytes = 0;
        leaseSlot.State = LeaseSlotState.ActivePayload;
        leaseSlot.Entry = entry;
        ActivateEntry(entry);
        _activeLeaseCount++;
        var lease = new NavigationFlowFieldPayloadLease(
            this,
            reservationSlot,
            leaseSlot.Generation);
        SignalAvailability();
        reservation = default;
        return lease;
    }

    private void ActivateEntry(CacheEntry entry)
    {
        if (entry.LeaseCount == 0)
        {
            _leasedBytes = checked(_leasedBytes + entry.Payload.RetainedBytes);
            if (!entry.IsCached)
                _detachedBytes = checked(_detachedBytes + entry.Payload.RetainedBytes);
        }
        entry.LeaseCount++;
    }

    internal static NavigationFlowFieldGuideLease RentGuide(
        NavigationFlowFieldGuideLease?[] freeGuides,
        ref int freeGuideCount)
    {
        if (freeGuideCount == 0)
            return new NavigationFlowFieldGuideLease();
        int index = --freeGuideCount;
        NavigationFlowFieldGuideLease guide = freeGuides[index]!;
        freeGuides[index] = null;
        return guide;
    }

    private bool CanActivate(CacheEntry entry, int reservationSlot) =>
        entry.LeaseCount != 0
        || CanActivateNew(entry.Payload.RetainedBytes, reservationSlot);

    private bool CanActivateNew(long retainedBytes, int reservationSlot)
    {
        long ownReservation = _leaseSlots[reservationSlot].MaximumBytes;
        long otherReservations = _reservedPayloadBytes - ownReservation;
        return retainedBytes <= _maximumActivePayloadBytes
            - _leasedBytes
            - otherReservations;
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

    private void IssueLeaseSlot(out int slot, out ulong generation)
    {
        // ClassifyReservation and issuance share the cache lock. Retired
        // generations never return to the free stack.
        slot = _freeLeaseSlots[--_freeLeaseCount];
        generation = ++_leaseSlots[slot].Generation;
    }

    private bool TryGetReservationSlot(
        NavigationFlowFieldReservation reservation,
        out int slot)
    {
        slot = reservation.Slot;
        return ReferenceEquals(reservation.Owner, this)
            && (uint)slot < (uint)_leaseSlots.Length
            && _leaseSlots[slot].Generation == reservation.Generation
            && _leaseSlots[slot].State == LeaseSlotState.Reserved;
    }

    private void ReleaseReservationSlot(int slot)
    {
        ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
        _reservedPayloadBytes -= leaseSlot.MaximumBytes;
        _reservedLeaseCount--;
        RecycleLeaseSlot(slot);
    }

    private void RecycleLeaseSlot(int slot, bool signal = true)
    {
        ReleaseIdleRecovery();
        if (signal)
            SignalAvailability();
        ref LeaseSlot leaseSlot = ref _leaseSlots[slot];
        leaseSlot.Entry = null;
        leaseSlot.EndpointProof = null;
        leaseSlot.MaximumBytes = 0;
        leaseSlot.State = RecycleLeaseSlotIdentity(
            leaseSlot.Generation,
            slot,
            _freeLeaseSlots,
            ref _freeLeaseCount);
    }

    internal static LeaseSlotState RecycleLeaseSlotIdentity(
        ulong generation,
        int slot,
        int[] freeLeaseSlots,
        ref int freeLeaseCount)
    {
        if (!NavigationGenerationCounter.CanAdvance(generation))
            return LeaseSlotState.Retired;
        freeLeaseSlots[freeLeaseCount++] = slot;
        return LeaseSlotState.Free;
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
