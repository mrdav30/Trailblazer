//=======================================================================
// FormationReservation.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Navigation;

/// <summary>Holds one station until the host releases it or the world resets or closes.</summary>
/// <remarks>Copies refer to the same reservation. Store it with the order, including after arrival.</remarks>
public readonly struct FormationReservation : IDisposable
{
    private readonly FormationReservations? _owner;
    private readonly int _slot;
    private readonly ulong _id;

    internal FormationReservation(FormationReservations owner, int slot, ulong id)
    {
        _owner = owner;
        _slot = slot;
        _id = id;
    }

    /// <summary>Whether this order still holds the space. Check route validity separately.</summary>
    public bool IsHeld => _owner != null && _owner.IsHeld(_slot, _id);

    /// <summary>Releases the place once. A previous holder cannot release a later reservation.</summary>
    public void Dispose() => _owner?.Release(_slot, _id);
}
