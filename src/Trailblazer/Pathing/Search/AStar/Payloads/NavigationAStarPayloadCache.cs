//=======================================================================
// NavigationAStarPayloadCache.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using GridForge.Grids;

namespace Trailblazer.Pathing;

/// <summary>Stores a bounded concrete set of dependency-validated A* payloads.</summary>
internal sealed partial class NavigationAStarPayloadCache
{
    internal NavigationAcquisitionDiagnostics AcquisitionDiagnostics { get; } = new();

    private readonly object _sync = new();
    private readonly GridWorld _world;
    private readonly NavigationPayloadIndex<NavigationAStarPayloadKey, CacheEntry> _index;
    private readonly long _maximumReusableBytes;
    private readonly long _maximumSinglePayloadBytes;
    private readonly long _maximumActivePayloadBytes;
    private readonly int _maximumActiveLeases;
    private int _activeLeaseCount;
    private int _reservedLeaseCount;
    private long _cachedBytes;
    private long _leasedBytes;
    private long _detachedBytes;
    private long _reservedPayloadBytes;
    private NavigationAStarPayloadLease? _freeLeases;
    private NavigationAStarGuideLease? _freeGuides;
    private NavigationAStarPayloadReservationSlot? _freeReservationSlots;

    internal NavigationAStarPayload? PeekStorageCandidate(long rows) =>
        _index.PeekStorageCandidate(_sync, rows)?.Payload;

    internal NavigationAStarPayloadCache(
        GridWorld world,
        int maxEntries,
        long maxReusableBytes = long.MaxValue,
        long maxSinglePayloadBytes = long.MaxValue,
        long maxActivePayloadBytes = long.MaxValue,
        int maxActiveLeases = int.MaxValue)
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
        ChronicleGuard.ThrowIfArgument(
            maxSinglePayloadBytes > maxActivePayloadBytes,
            nameof(maxSinglePayloadBytes),
            "A single payload cannot exceed the complete active-payload byte ceiling.");
        _world = world;
        _index = new NavigationPayloadIndex<NavigationAStarPayloadKey, CacheEntry>(maxEntries);
        _maximumReusableBytes = maxReusableBytes;
        _maximumSinglePayloadBytes = maxSinglePayloadBytes;
        _maximumActivePayloadBytes = maxActivePayloadBytes;
        _maximumActiveLeases = maxActiveLeases;
    }

    internal bool HasPlanarHeadroom(int readers, long maximum)
    {
        lock (_sync)
            return readers <= _maximumActiveLeases - _activeLeaseCount - _reservedLeaseCount
                && maximum <= _maximumSinglePayloadBytes
                && (_maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes) / maximum >= readers;
    }

    internal long CachedBytes
    {
        get
        {
            lock (_sync)
                return _cachedBytes;
        }
    }

    internal long LeasedBytes
    {
        get
        {
            lock (_sync)
                return _leasedBytes;
        }
    }

    internal long DetachedBytes
    {
        get
        {
            lock (_sync)
                return _detachedBytes;
        }
    }

    internal int Count
    {
        get
        {
            lock (_sync)
                return _index.Count;
        }
    }

    internal int ActiveLeaseCount
    {
        get
        {
            lock (_sync)
                return _activeLeaseCount;
        }
    }

    internal int ReservedLeaseCount
    {
        get
        {
            lock (_sync)
                return _reservedLeaseCount;
        }
    }

    internal long ReservedPayloadBytes
    {
        get
        {
            lock (_sync)
                return _reservedPayloadBytes;
        }
    }

    internal GridWorld World => _world;

    internal bool IsWorldCurrent(NavigationAStarPayload payload) =>
        NavigationSearchFinalizationRules.IsWorldProofCurrent(_world, payload.CompositionReadSequence, payload.WorldChangeSequence.HasValue);

    internal NavigationAStarQueryStatus TryCreateGuide(
        NavigationWorldGraphStore store,
        NavigationAStarPayloadLease payloadLease,
        out NavigationAStarGuideLease? guide)
    {
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        ChronicleGuard.ThrowIfNull(payloadLease, nameof(payloadLease));
        NavigationAStarPayload payload = payloadLease.Payload;
        if (!payload.HasPath)
        {
            payloadLease.Dispose();
            guide = null;
            return NavigationAStarQueryStatus.NoPath;
        }
        NavigationWorldGraphLease? graphLease = store.TryAcquire();
        if (graphLease == null)
        {
            payloadLease.Dispose();
            guide = null;
            return NavigationAStarQueryStatus.CapacityExceeded;
        }
        using (graphLease)
        {
            NavigationWorldGraph graph = graphLease.Graph;
            if (!graph.IsDependencyCurrent(payload.Dependencies)
                || !store.Current.IsDependencyCurrent(payload.Dependencies, graph)
                || !NavigationEndpointProofWork.IsCurrent(store, payloadLease.EndpointProof)
                || !IsWorldCurrent(payload))
            {
                payloadLease.Dispose();
                guide = null;
                return NavigationAStarQueryStatus.Stale;
            }
        }
        guide = BindGuide(store, payloadLease);
        return NavigationAStarQueryStatus.Success;
    }

    internal NavigationAStarGuideLease BindGuide(NavigationWorldGraphStore store, NavigationAStarPayloadLease payloadLease)
    {
        NavigationAStarGuideLease? guide;
        lock (_sync)
        {
            guide = _freeGuides;
            if (guide == null)
                guide = new NavigationAStarGuideLease();
            else
            {
                _freeGuides = guide.NextPooled;
                guide.NextPooled = null;
            }
        }
        guide.Bind(store, payloadLease);
        return guide;
    }

    internal NavigationGuideStatus TryCreatePublicGuide(
        NavigationWorldGraphStore store,
        NavigationAStarPayloadLease payloadLease,
        out NavigationGuideLease? guide)
    {
        NavigationAStarQueryStatus status = TryCreateGuide(
            store,
            payloadLease,
            out NavigationAStarGuideLease? inner);
        if (status != NavigationAStarQueryStatus.Success)
        {
            guide = null;
            return NavigationGuideStatusMapper.ToPublic(status);
        }
        guide = new NavigationGuideLease(inner!);
        return NavigationGuideStatus.Success;
    }

    internal long GetPayloadShortfall(long bytes)
    {
        lock (_sync)
            return ClassifyReservation(bytes, _maximumSinglePayloadBytes);
    }

    internal bool CanReservePayload(long bytes, out bool hasSlot)
    {
        lock (_sync)
        {
            hasSlot = _activeLeaseCount + _reservedLeaseCount < _maximumActiveLeases;
            return ClassifyReservation(bytes, _maximumActivePayloadBytes) == 0;
        }
    }

    private long ClassifyReservation(long bytes, long maximum)
    {
        int issued = _activeLeaseCount + _reservedLeaseCount;
        return NavigationPayloadShortfall.Classify(bytes, maximum,
            _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes, _maximumActiveLeases - issued, issued);
    }

    internal bool TryReservePayload(long maximumBytes, out NavigationAStarPayloadReservation reservation) =>
        TryReservePayload(maximumBytes, out reservation, out _);

    internal bool TryReservePayload(
        long maximumBytes,
        out NavigationAStarPayloadReservation reservation,
        out long blockedPayloadBytes)
    {
        if (maximumBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        reservation = default;
        lock (_sync)
        {
            blockedPayloadBytes = ClassifyReservation(maximumBytes, _maximumSinglePayloadBytes);
            if (blockedPayloadBytes != 0)
                return false;
            _reservedPayloadBytes = checked(_reservedPayloadBytes + maximumBytes);
            _reservedLeaseCount++;
            NavigationAStarPayloadReservationSlot? slot = _freeReservationSlots;
            if (slot == null)
            {
                slot = new NavigationAStarPayloadReservationSlot();
            }
            else
            {
                _freeReservationSlots = slot.NextPooled;
                slot.NextPooled = null;
            }
            slot.Generation = unchecked(slot.Generation + 1UL);
            slot.MaximumBytes = maximumBytes;
            slot.IsReserved = true;
            reservation = new NavigationAStarPayloadReservation(
                this,
                slot,
                slot.Generation,
                maximumBytes);
            return true;
        }
    }

    internal void ReleasePayloadReservation(
        ref NavigationAStarPayloadReservation reservation)
    {
        if (reservation.Owner == null)
        {
            reservation = default;
            return;
        }
        if (!ReferenceEquals(reservation.Owner, this))
            return;
        NavigationAStarPayloadReservation released = reservation;
        reservation = default;
        lock (_sync)
        {
            if (IsReservationCurrentUnderLock(released))
                ReleasePayloadReservationUnderLock(released);
        }
    }

    internal bool TryCheckoutReserved(
        in NavigationAStarPayloadKey key,
        NavigationWorldGraph graph,
        ref NavigationAStarPayloadReservation reservation,
        out NavigationAStarPayloadLease lease)
    {
        ChronicleGuard.ThrowIfNull(graph, nameof(graph));
        lease = null!;
        lock (_sync)
        {
            if (!IsReservationCurrentUnderLock(reservation))
                return false;
            int slot = _index.Find(key, out _);
            if (slot < 0)
                return false;
            CacheEntry current = _index[slot];
            if (!graph.IsDependencyCurrent(current.Payload.Dependencies)
                || !IsWorldCurrent(current.Payload))
            {
                RemoveAt(slot);
                return false;
            }
            long otherReservations =
                _reservedPayloadBytes - reservation.MaximumBytes;
            if (current.Payload.RetainedBytes > reservation.MaximumBytes
                || (current.LeaseCount == 0
                    && current.Payload.RetainedBytes > _maximumActivePayloadBytes
                        - _leasedBytes
                        - otherReservations))
            {
                return false;
            }
            ReleasePayloadReservationUnderLock(reservation);
            reservation = default;
            lease = Checkout(current);
            _index.Touch(slot);
            return true;
        }
    }

    internal bool TryReserveEndpointProof(long bytes)
    {
        NavigationPayloadShortfall shortfall = default;
        return TryReserveEndpointProof(bytes, ref shortfall);
    }

    internal bool TryReserveEndpointProof(long bytes, ref NavigationPayloadShortfall shortfall)
    {
        lock (_sync)
        {
            if (bytes > _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes)
            {
                shortfall.RejectProof(bytes, _maximumActivePayloadBytes);
                return false;
            }
            _reservedPayloadBytes += bytes;
            return true;
        }
    }

    internal bool TryAttachEndpointProof(NavigationAStarPayloadLease lease,
        GraphDependencyStamp proof, ref long reservedBytes)
    {
        lock (_sync)
        {
            if (lease.GetOwnedEntry(this) == null)
                return false;
            ChronicleGuard.ThrowIfTrue(proof.RetainedBytes > reservedBytes,
                message: "Endpoint proof must be reserved before attachment.");
            _leasedBytes += proof.RetainedBytes - (lease.EndpointProof?.RetainedBytes ?? 0);
            lease.EndpointProof = proof;
            _reservedPayloadBytes -= reservedBytes;
            reservedBytes = 0;
            return true;
        }
    }

    internal void ReleaseEndpointProof(ref long bytes)
    {
        lock (_sync)
        {
            _reservedPayloadBytes -= bytes;
            bytes = 0;
        }
    }

    // Connector reservations share the existing active ceiling and reservation total.
    // Committed proof bytes are per guide, in addition to once-per-active-payload bytes.
    internal void CommitConnectorProof(ref long reservedBytes)
    {
        lock (_sync)
        {
            _reservedPayloadBytes -= reservedBytes;
            _leasedBytes += reservedBytes;
            reservedBytes = 0;
        }
    }

    internal void ReleaseConnectorProof(long bytes)
    {
        if (bytes == 0)
            return;
        lock (_sync)
            _leasedBytes -= bytes;
    }

    internal NavigationAStarQueryStatus TryCheckoutShared(
        NavigationWorldGraphStore store, NavigationWorldGraph expectedGraph,
        in NavigationAStarPayloadKey key, NavigationCohortSource source,
        GraphDependencyStamp? endpointProof, out NavigationAStarPayloadLease? lease,
        long reservedEndpointProofBytes = 0, bool preserveSourceProof = false, bool transferIfProofFull = false)
    {
        lease = null;
        lock (_sync)
        {
            NavigationAStarPayloadLease? pin = source.AStar;
            CacheEntry? entry = pin?.Generation == source.AStarGeneration
                ? pin!.GetOwnedEntry(this) : null;
            if (entry == null || !entry.Payload.Key.Matches(key))
                return NavigationAStarQueryStatus.Pending;
            if (preserveSourceProof) endpointProof = source.AStar!.EndpointProof;
            if (!expectedGraph.IsDependencyCurrent(entry.Payload.Dependencies)
                || !store.Current.IsDependencyCurrent(entry.Payload.Dependencies, expectedGraph)
                || !IsWorldCurrent(entry.Payload)
                || !NavigationEndpointProofWork.IsCurrent(store, source.AStar!.EndpointProof)
                || !NavigationEndpointProofWork.IsCurrent(store, endpointProof))
                return NavigationAStarQueryStatus.Stale;
            long proofBytes = endpointProof?.RetainedBytes ?? 0;
            long spare = _maximumActivePayloadBytes - _leasedBytes - _reservedPayloadBytes + reservedEndpointProofBytes;
            bool transfer = source.Transfer || _activeLeaseCount + _reservedLeaseCount >= _maximumActiveLeases
                || NavigationPayloadShortfall.NeedsProofTransfer(preserveSourceProof, transferIfProofFull, proofBytes, spare);
            long replacedBytes = transfer ? source.AStar!.EndpointProof?.RetainedBytes ?? 0 : 0;
            if (proofBytes - replacedBytes > spare)
                return NavigationAStarQueryStatus.CapacityExceeded;
            if (transfer)
            {
                lease = source.AStar;
                source.AStar = null;
            }
            else
                lease = Checkout(entry);
            _leasedBytes -= lease!.EndpointProof?.RetainedBytes ?? 0;
            lease.EndpointProof = endpointProof;
            _leasedBytes += proofBytes;
        }
        return CompleteSharedCheckoutValidation(store, expectedGraph, endpointProof, ref lease);
    }

    internal NavigationAStarQueryStatus CompleteSharedCheckoutValidation(
        NavigationWorldGraphStore store, NavigationWorldGraph validatedGraph,
        GraphDependencyStamp? endpointProof, ref NavigationAStarPayloadLease? lease)
    {
        if (!store.Current.IsDependencyCurrent(lease!.Payload.Dependencies, validatedGraph)
            || !NavigationEndpointProofWork.IsCurrent(store, endpointProof)
            || !IsWorldCurrent(lease.Payload))
        {
            lease.Dispose();
            lease = null;
            return NavigationAStarQueryStatus.Stale;
        }
        return NavigationAStarQueryStatus.Success;
    }

    internal bool TryPublish(
        NavigationAStarPayload payload,
        NavigationWorldGraphStore store,
        ref NavigationAStarPayloadReservation reservation,
        out NavigationAStarPayloadLease lease)
    {
        ChronicleGuard.ThrowIfNull(payload, nameof(payload));
        ChronicleGuard.ThrowIfNull(store, nameof(store));
        lease = null!;
        long retainedBytes = payload.RetainedBytes;
        if (!ReferenceEquals(reservation.Owner, this)
            || retainedBytes > reservation.MaximumBytes)
        {
            return false;
        }
        lock (_sync)
        {
            if (!IsReservationCurrentUnderLock(reservation))
                return false;
            NavigationWorldGraph graph = store.Current;
            if (!graph.IsDependencyCurrent(payload.Dependencies)
                || !IsWorldCurrent(payload))
                return false;
            long otherReservations =
                _reservedPayloadBytes - reservation.MaximumBytes;
            int slot = _index.Find(payload.Key, out int hash);
            if (slot >= 0)
            {
                CacheEntry current = _index[slot];
                if (graph.IsDependencyCurrent(current.Payload.Dependencies)
                    && IsWorldCurrent(current.Payload))
                {
                    if (current.LeaseCount == 0
                            && current.Payload.RetainedBytes > _maximumActivePayloadBytes
                                - _leasedBytes
                                - otherReservations)
                    {
                        return false;
                    }
                    ReleasePayloadReservationUnderLock(reservation);
                    reservation = default;
                    lease = Checkout(current);
                    _index.Touch(slot);
                    return true;
                }
                RemoveAt(slot);
            }

            if (_index.Capacity == 0 || retainedBytes > _maximumReusableBytes)
            {
                lease = CheckoutDetached(payload, retainedBytes, ref reservation);
                return true;
            }

            while (_index.Count >= _index.Capacity
                || retainedBytes > _maximumReusableBytes - _cachedBytes)
                RemoveAt(_index.LeastRecent);

            var entry = new CacheEntry(payload, isCached: true);
            _index.Add(entry, hash);
            _cachedBytes = checked(_cachedBytes + retainedBytes);
            ReleasePayloadReservationUnderLock(reservation);
            reservation = default;
            lease = Checkout(entry);
            return true;
        }
    }

    private NavigationAStarPayloadLease CheckoutDetached(NavigationAStarPayload payload, long retainedBytes,
        ref NavigationAStarPayloadReservation reservation)
    {
        var detached = new CacheEntry(payload, isCached: false);
        _detachedBytes = checked(_detachedBytes + retainedBytes);
        ReleasePayloadReservationUnderLock(reservation);
        reservation = default;
        return Checkout(detached);
    }

    internal NavigationGuideStatus PublishPlanarPayload(NavigationWorldGraphStore store,
        NavigationPlanarGuidePayload payload, ref NavigationAStarPayloadReservation reservation,
        out NavigationAStarPayloadLease? pin)
    {
        pin = null;
        lock (_sync)
        {
            if (store.IsSafetyPending)
                return NavigationGuideStatus.CapacityExceeded;
            if (!payload.IsCurrent(_world, store))
                return NavigationGuideStatus.Stale;
            System.Diagnostics.Debug.Assert(IsReservationCurrentUnderLock(reservation)
                && payload.RetainedBytes == reservation.MaximumBytes);
            pin = CheckoutDetached(payload, reservation.MaximumBytes, ref reservation);
        }
        return NavigationGuideStatus.Success;
    }

    internal NavigationGuideStatus TryCheckoutPlanarGuide(NavigationWorldGraphStore store,
        NavigationCohortSource source, NavigationCellAddress start, out NavigationGuideLease guide)
    {
        guide = default;
        NavigationAStarPayloadLease lease;
        lock (_sync)
        {
            var pin = source.AStar;
            var entry = pin?.Generation == source.AStarGeneration ? pin!.GetOwnedEntry(this) : null;
            if (entry?.Payload is not NavigationPlanarGuidePayload payload)
                return NavigationGuideStatus.Stale;
            // Planar Flow retains an exact selected route. Promote origins it did not cover.
            if (payload.GuidePoints[0].Address != start)
                return NavigationGuideStatus.Pending;
            if (!payload.IsCurrent(_world, store))
                return NavigationGuideStatus.Stale;
            if (store.IsSafetyPending)
                return NavigationGuideStatus.CapacityExceeded;
            if (source.Transfer || _activeLeaseCount + _reservedLeaseCount >= _maximumActiveLeases)
            {
                lease = pin!;
                source.AStar = null;
            }
            else
                lease = Checkout(entry);
        }
        guide = new NavigationGuideLease(BindGuide(store, lease));
        return NavigationGuideStatus.Success;
    }

    internal void RemoveExact(NavigationAStarPayload payload)
    {
        ChronicleGuard.ThrowIfNull(payload, nameof(payload));
        lock (_sync)
        {
            int slot = _index.Find(payload.Key, out _);
            if (slot >= 0 && ReferenceEquals(_index[slot].Payload, payload))
                RemoveAt(slot);
        }
    }

    internal void Return(NavigationAStarPayloadLease lease)
    {
        CacheEntry? entry = lease.DetachEntry();
        if (entry == null)
            return;
        lock (_sync)
        {
            _leasedBytes -= lease.EndpointProof?.RetainedBytes ?? 0;
            lease.EndpointProof = null;
            entry.LeaseCount--;
            _activeLeaseCount--;
            if (entry.LeaseCount == 0)
            {
                _leasedBytes = checked(_leasedBytes - entry.Payload.RetainedBytes);
                if (!entry.IsCached)
                    _detachedBytes = checked(_detachedBytes - entry.Payload.RetainedBytes);
            }
            RecycleLease(lease);
        }
    }

    // Permanent teardown retires reusable entries. Held payloads remain
    // charged as detached until their final caller releases them.
    internal void RetireCachedPayloads()
    {
        lock (_sync)
        {
            while (_index.LeastRecent >= 0)
                RemoveAt(_index.LeastRecent);
        }
    }

    internal void ReturnGuide(NavigationAStarGuideLease guide, long generation)
    {
        lock (_sync)
            RetainGuideIfReusable(generation, guide, ref _freeGuides);
    }

    internal static void RetainGuideIfReusable(
        long generation,
        NavigationAStarGuideLease guide,
        ref NavigationAStarGuideLease? freeGuides)
    {
        if (!NavigationGenerationCounter.CanAdvance(generation))
            return;
        guide.NextPooled = freeGuides;
        freeGuides = guide;
    }

    private NavigationAStarPayloadLease Checkout(CacheEntry entry)
    {
        if (entry.LeaseCount == 0)
            _leasedBytes = checked(_leasedBytes + entry.Payload.RetainedBytes);
        entry.LeaseCount++;
        _activeLeaseCount++;
        NavigationAStarPayloadLease? lease = _freeLeases;
        if (lease == null)
            lease = new NavigationAStarPayloadLease(this);
        else
        {
            _freeLeases = lease.NextPooled;
            lease.NextPooled = null;
        }
        lease.Bind(entry);
        return lease;
    }

    private void RecycleLease(NavigationAStarPayloadLease lease) =>
        RetainPayloadLeaseIfReusable(lease.Generation, lease, ref _freeLeases);

    internal static void RetainPayloadLeaseIfReusable(long generation,
        NavigationAStarPayloadLease lease, ref NavigationAStarPayloadLease? freeLeases)
    {
        if (!NavigationGenerationCounter.CanAdvance(generation))
            return;
        lease.NextPooled = freeLeases;
        freeLeases = lease;
    }

    private bool IsReservationCurrentUnderLock(
        NavigationAStarPayloadReservation reservation) =>
        ReferenceEquals(reservation.Owner, this)
        && reservation.Slot != null
        && reservation.Slot.Generation == reservation.Generation
        && reservation.Slot.IsReserved;

    private void ReleasePayloadReservationUnderLock(
        NavigationAStarPayloadReservation reservation)
    {
        NavigationAStarPayloadReservationSlot slot = reservation.Slot!;
        _reservedPayloadBytes -= slot.MaximumBytes;
        _reservedLeaseCount--;
        slot.MaximumBytes = 0;
        slot.IsReserved = false;
        slot.NextPooled = _freeReservationSlots;
        _freeReservationSlots = slot;
    }

    private void RemoveAt(int slot)
    {
        CacheEntry entry = _index[slot];
        _cachedBytes = checked(_cachedBytes - entry.Payload.RetainedBytes);
        entry.IsCached = false;
        if (entry.LeaseCount != 0)
            _detachedBytes = checked(_detachedBytes + entry.Payload.RetainedBytes);
        _index.Remove(slot);
    }
}
