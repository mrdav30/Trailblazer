//=======================================================================
// NavigationFlowFieldPayloadCache.Reservations.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Reserves reader slots and payload bytes, then converts or releases those reservations.</content>
internal sealed partial class NavigationFlowFieldPayloadCache
{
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
}
