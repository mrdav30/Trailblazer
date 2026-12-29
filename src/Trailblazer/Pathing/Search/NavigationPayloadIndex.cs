//=======================================================================
// NavigationPayloadIndex.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Indexes reusable guide payloads in exact least-to-most-recent order under the owning cache lock.</summary>
/// <remarks>Only live entries occupy bucket chains. Removing a payload releases its slot immediately.
/// Leases and pins refer to the entry itself and can outlive that slot.</remarks>
internal sealed class NavigationPayloadIndex<TKey, TEntry>
    where TKey : struct
    where TEntry : class, INavigationPayloadEntry<TKey>
{
    private readonly int[] _heads;
    private readonly Slot[] _slots;
    private readonly int _shift;
    private int _free;
    private int _mostRecent = -1;

    internal NavigationPayloadIndex(int capacity)
    {
        int buckets = 2;
        int required = checked(capacity * 2);
        int shift = 31;
        while (buckets < required)
        {
            buckets = checked(buckets * 2);
            shift--;
        }

        _shift = shift;
        _heads = new int[buckets];
        Array.Fill(_heads, -1);
        _slots = new Slot[capacity];
        for (int i = 0; i < capacity; i++)
            _slots[i].Next = i + 1;
    }

    internal int Capacity => _slots.Length;

    internal int Count { get; private set; }
    internal int LeastRecent { get; private set; } = -1;
    internal TEntry this[int slot] => _slots[slot].Entry!;

    // A late mismatch copies at most 255 verified dependency rows. Flow
    // can also compare 256 lookup ordinals and nodes in the same slice.
    // Peek without touching recency. Compare outside the owner's lock.
    internal TEntry? PeekStorageCandidate(object sync, long rows)
    {
        const int maximumSharedRows = 256;
        if (Capacity == 0 || rows > maximumSharedRows)
            return null;
        lock (sync)
            return _mostRecent < 0 ? null : _slots[_mostRecent].Entry;
    }

    // Fractional target changes can affect only high hash bits. Fibonacci hashing
    // spreads those keys without changing exact equality or public hash codes.
    private int Bucket(int hash) => (int)(unchecked((uint)hash * 2654435769u) >> _shift);

    internal int Find(in TKey key, out int hash)
    {
        hash = key.GetHashCode();
        for (int i = _heads[Bucket(hash)]; i >= 0; i = _slots[i].Next)
        {
            ref Slot slot = ref _slots[i];
            if (slot.Hash == hash && slot.Entry!.Matches(key))
                return i;
        }
        return -1;
    }

    // Callers have already proved absence and made room under the same lock.
    internal void Add(TEntry entry, int hash)
    {
        int bucket = Bucket(hash);
        int i = _free;
        ref Slot slot = ref _slots[i];
        _free = slot.Next;
        slot.Hash = hash;
        slot.Entry = entry;
        slot.Previous = -1;
        slot.Next = _heads[bucket];
        if (slot.Next >= 0)
            _slots[slot.Next].Previous = i;
        _heads[bucket] = i;
        LinkMostRecent(i);
        Count++;
    }

    internal void Remove(int i)
    {
        Unlink(i);
        ref Slot slot = ref _slots[i];
        if (slot.Previous < 0)
            _heads[Bucket(slot.Hash)] = slot.Next;
        else
            _slots[slot.Previous].Next = slot.Next;
        if (slot.Next >= 0)
            _slots[slot.Next].Previous = slot.Previous;
        slot.Entry = null;
        slot.Next = _free;
        _free = i;
        Count--;
    }

    internal void Touch(int i)
    {
        if (_mostRecent == i)
            return;
        Unlink(i);
        LinkMostRecent(i);
    }

    private void LinkMostRecent(int i)
    {
        _slots[i].Older = _mostRecent;
        _slots[i].Newer = -1;
        if (_mostRecent >= 0)
            _slots[_mostRecent].Newer = i;
        else
            LeastRecent = i;
        _mostRecent = i;
    }

    private void Unlink(int i)
    {
        int older = _slots[i].Older;
        int newer = _slots[i].Newer;
        if (older >= 0)
            _slots[older].Newer = newer;
        else
            LeastRecent = newer;
        if (newer >= 0)
            _slots[newer].Older = older;
        else
            _mostRecent = older;
    }

    private struct Slot
    {
        internal TEntry? Entry;
        internal int Hash;
        // A free slot uses Next for the free list. Live slots belong to
        // independent collision and recency lists, both unlinked in O(1).
        internal int Previous;
        internal int Next;
        internal int Older;
        internal int Newer;
    }
}
