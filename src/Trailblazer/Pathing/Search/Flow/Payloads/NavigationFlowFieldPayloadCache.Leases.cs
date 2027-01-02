//=======================================================================
// NavigationFlowFieldPayloadCache.Leases.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Checks out and returns readers, recycles guides and retires lease identities.</content>
internal sealed partial class NavigationFlowFieldPayloadCache
{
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

    // Disposal can invalidate a sample already using a workspace. The final
    // live slot returns only after its owner leaves the sample's critical section.
    private void ReleaseIdleRecovery()
    {
        if (_disposed && _activeLeaseCount == 0)
            _recovery = Array.Empty<NavigationFlowRecoveryWorkspace>();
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

    private void IssueLeaseSlot(out int slot, out ulong generation)
    {
        // ClassifyReservation and issuance share the cache lock. Retired
        // generations never return to the free stack.
        slot = _freeLeaseSlots[--_freeLeaseCount];
        generation = ++_leaseSlots[slot].Generation;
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
}
