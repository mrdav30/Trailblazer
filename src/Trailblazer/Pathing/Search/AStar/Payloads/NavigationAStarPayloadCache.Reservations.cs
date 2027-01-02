//=======================================================================
// NavigationAStarPayloadCache.Reservations.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Accounts for pending readers and reserves payload capacity before publication.</content>
internal sealed partial class NavigationAStarPayloadCache
{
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
}
