//=======================================================================
// NavigationBatchIndex.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Maps stable admission order to input order and back without retaining the queries.</summary>
internal struct NavigationBatchIndex : IComparable<NavigationBatchIndex>
{
    private long _ordinal;
    internal int InputIndex;
    private int _rank;

    internal static void Prepare(NavigationBatchIndex[] order, ReadOnlySpan<PathQueryBatchItem> items)
    {
        if (items.Length == 1)
        {
            order[0] = default;
            return;
        }

        for (int i = 0; i < items.Length; i++)
            order[i] = new NavigationBatchIndex { _ordinal = items[i].StableOrdinal, InputIndex = i };
        Array.Sort(order, 0, items.Length);

        // Workers take the sorted prefix. Store the inverse permutation in
        // the same array so polling by original input never scans that prefix.
        for (int rank = 0; rank < items.Length; rank++)
            order[order[rank].InputIndex]._rank = rank;
    }

    internal static int GetSlot(NavigationBatchIndex[] order, int inputIndex, int count, int admitted)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            inputIndex < 0 || inputIndex >= count,
            inputIndex,
            nameof(inputIndex));
        int rank = order[inputIndex]._rank;
        return rank < admitted ? rank : -1;
    }

    public readonly int CompareTo(NavigationBatchIndex other)
    {
        int comparison = _ordinal.CompareTo(other._ordinal);
        return comparison != 0 ? comparison : InputIndex.CompareTo(other.InputIndex);
    }
}
