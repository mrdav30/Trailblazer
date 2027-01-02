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
