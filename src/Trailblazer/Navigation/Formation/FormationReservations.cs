//=======================================================================
// FormationReservations.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Navigation;

/// <summary>Reserves nonoverlapping formation stations across orders in one world.</summary>
/// <remarks>
/// Share one instance between competing squads. Use it on the simulation thread in host priority
/// order. Reservations survive movement group changes, arrival and map edits. They do not block
/// physics or other navigation. Dispose each reservation on departure or cancellation.
/// Recreate the table after a world reset.
/// </remarks>
public sealed class FormationReservations
{
    private readonly TrailblazerWorldContext _context;
    private readonly object _lifetime;
    private readonly ulong _reset;
    private readonly (FormationFootprint Space, ulong Id)[] _slots;

    /// <summary>Creates a fixed number of places. Include proposed replacements held during handoff.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Capacity is less than one.</exception>
    public FormationReservations(TrailblazerWorldContext context, int capacity)
    {
        TrailblazerWorldContext.ThrowIfUnusable(context);
        ChronicleGuard.ThrowIfArgumentOutOfRange(capacity < 1, capacity, nameof(capacity));
        _context = context;
        _lifetime = context.ClockLifetime;
        _reset = context.WorldResetCount;
        _slots = new (FormationFootprint, ulong)[capacity];
    }

    internal ulong Version { get; private set; }

    internal bool Matches(TrailblazerWorldContext context) => _context == context
        && _lifetime == context.ClockLifetime && _reset == context.WorldResetCount;

    /// <summary>Tries to hold the space assigned to one member in a completed placement.</summary>
    /// <remarks>
    /// Use the original member index. Discard the placement if any captured actor moved or changed
    /// permissions. A claim conveys no permission to travel. After a refusal, wait for a
    /// vacancy or choose a different station. Rebuild stale placements before retrying.
    /// </remarks>
    /// <returns>False without changing any claim if the placement is incomplete, stale or from
    /// another world or table, the member has no station, the space is taken or the table is full.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The member index is outside the placement.</exception>
    public bool TryReserve(FormationPlacement placement, int memberIndex, out FormationReservation reservation)
    {
        ChronicleGuard.ThrowIfNull(placement, nameof(placement));
        reservation = default;
        if (!placement.TryGetSpace(this, memberIndex, out var space) || !Fits(space, out int slot) || slot < 0)
            return false;

        // Reusing a hole must never revalidate a handle retained by an earlier order.
        ulong id = checked(++Version);
        _slots[slot] = (space, id);
        reservation = new FormationReservation(this, slot, id);
        return true;
    }

    // Assignment checks geometry only. Claim capacity matters at handoff.
    internal bool Fits(in FormationFootprint space, out int slot)
    {
        slot = -1;
        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly var held = ref _slots[i];
            if (held.Id == 0)
            {
                if (slot < 0)
                    slot = i;
            }
            else if (held.Space.Overlaps(space))
                return false;
        }
        return true;
    }

    internal bool IsHeld(int slot, ulong id) => _slots[slot].Id == id && !_context.IsDisposed
        && _context.World.IsActive && Matches(_context);

    internal void Release(int slot, ulong id)
    {
        if (_slots[slot].Id == id)
        {
            checked { Version++; }
            _slots[slot] = default;
        }
    }
}
