//=======================================================================
// NavigationFlowPayloadSortWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Canonically heap-sorts flow nodes or lookup ordinals with bounded comparisons.</summary>
internal struct NavigationFlowPayloadSortWork
{
    private enum SiftStage : byte
    {
        None = 0,
        ChooseChild = 1,
        CompareRoot = 2
    }

    private readonly NavigationFlowFieldNode[] _nodes;
    private readonly int[] _lookup;
    private readonly bool _sortByCost;
    private readonly bool _moveNodes;
    private SiftStage _siftStage;
    private int _heapSize;
    private int _buildIndex;
    private int _sortEnd;
    private int _siftRoot;
    private int _siftCandidate;
    private bool _building;

    internal NavigationFlowPayloadSortWork(
        NavigationFlowFieldNode[] nodes,
        int[] lookup,
        bool sortByCost,
        bool sharedNodes = false)
    {
        _nodes = nodes;
        _lookup = lookup;
        _sortByCost = sortByCost;
        _moveNodes = sortByCost && !sharedNodes;
        _siftStage = SiftStage.None;
        _heapSize = nodes.Length;
        _buildIndex = (nodes.Length / 2) - 1;
        _sortEnd = nodes.Length - 1;
        _siftRoot = 0;
        _siftCandidate = 0;
        _building = true;
    }

    internal bool Advance(NavigationWorkMeter meter, ref int lookupRemaining)
    {
        // The sort has exclusive use of the meter until it yields. Limit
        // every comparison locally and post the exact charge once per slice.
        int available = Math.Min(lookupRemaining, meter.RemainingLookupProbes);
        int remaining = available;
        bool complete = AdvanceHeap(ref remaining);
        int used = available - remaining;
        bool charged = meter.TryConsumeLookupProbes(used);
        System.Diagnostics.Debug.Assert(charged);
        lookupRemaining -= used;
        return complete;
    }

    private bool AdvanceHeap(ref int remaining)
    {
        // A nontrivial heap has a positive sort end throughout heap construction.
        while (_sortEnd > 0 || _siftStage != SiftStage.None)
        {
            if (_siftStage == SiftStage.None)
            {
                if (_building)
                {
                    if (_buildIndex < 0)
                    {
                        _building = false;
                        continue;
                    }
                    BeginSift(_buildIndex--);
                    continue;
                }
                Swap(0, _sortEnd);
                _heapSize = _sortEnd--;
                BeginSift(0);
                continue;
            }
            if (_siftStage == SiftStage.ChooseChild)
            {
                if (_siftRoot >= _heapSize / 2)
                {
                    _siftStage = SiftStage.None;
                    continue;
                }
                int left = (_siftRoot * 2) + 1;
                _siftCandidate = left;
                int right = left + 1;
                if (right < _heapSize)
                {
                    if (remaining == 0)
                        return false;
                    remaining--;
                    if (Compare(left, right) < 0)
                        _siftCandidate = right;
                }
                _siftStage = SiftStage.CompareRoot;
                continue;
            }
            if (remaining == 0)
                return false;
            remaining--;
            if (Compare(_siftRoot, _siftCandidate) >= 0)
            {
                _siftStage = SiftStage.None;
                continue;
            }
            Swap(_siftRoot, _siftCandidate);
            _siftRoot = _siftCandidate;
            _siftStage = SiftStage.ChooseChild;
        }
        return true;
    }

    private void BeginSift(int root)
    {
        _siftRoot = root;
        _siftStage = SiftStage.ChooseChild;
    }

    private int Compare(int left, int right)
    {
        if (!_moveNodes)
        {
            left = _lookup[left];
            right = _lookup[right];
        }
        ref readonly var leftNode = ref _nodes[left];
        ref readonly var rightNode = ref _nodes[right];
        if (_sortByCost)
        {
            int cost = leftNode.IntegrationCost.CompareTo(rightNode.IntegrationCost);
            if (cost != 0)
                return cost;
        }
        int comparison = leftNode.Address.CompareTo(rightNode.Address);
        return comparison != 0
            ? comparison
            : ((int)leftNode.Medium).CompareTo((int)rightNode.Medium);
    }

    private void Swap(int left, int right)
    {
        if (_moveNodes)
        {
            (_nodes[left], _nodes[right]) = (_nodes[right], _nodes[left]);
            return;
        }
        (_lookup[left], _lookup[right]) = (_lookup[right], _lookup[left]);
    }
}
