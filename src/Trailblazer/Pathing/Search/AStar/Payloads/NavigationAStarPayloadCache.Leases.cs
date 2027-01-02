//=======================================================================
// NavigationAStarPayloadCache.Leases.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

namespace Trailblazer.Pathing;

/// <content>Binds guides to payloads and returns idle leases and guides to their pools.</content>
internal sealed partial class NavigationAStarPayloadCache
{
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

    private NavigationAStarPayloadLease CheckoutDetached(NavigationAStarPayload payload, long retainedBytes,
        ref NavigationAStarPayloadReservation reservation)
    {
        var detached = new CacheEntry(payload, isCached: false);
        _detachedBytes = checked(_detachedBytes + retainedBytes);
        ReleasePayloadReservationUnderLock(reservation);
        reservation = default;
        return Checkout(detached);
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
}
