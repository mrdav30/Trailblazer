//=======================================================================
// NavigationFlowFieldWork.Publication.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Publishes canonical rows and an independent index without modifying earlier answers.</content>
internal sealed partial class NavigationFlowFieldWork
{
    private int[] SortOrdinals => _payloadOrder == PayloadOrder.Shared ? _workspace.SettledSlots : _payloadLookup!;

    private int CopiedRows => _continuation?.Prefix?.PrivateTail.Length ?? 0;

    private void BeginPayload(NavigationFlowFieldPayload? candidate)
    {
        int count = _workspace.SettledCount;
        if (candidate != null && candidate.NodeCount == count && candidate.Nodes.Length == count)
        {
            // The equal-size reuse path sorts in SettledSlots. Even a late
            // mismatch will have overwritten the start of the settled order.
            _continuation?.InvalidateFrontier();
            _payloadOrder = PayloadOrder.Shared;
            _payloadNodes = candidate.Nodes;
            _payloadLookup = candidate.AddressLookupOrdinals;
            return;
        }

        int offset = 0;
        // Settlement often produces canonical order already, even for one reader.
        // Leave enough credit to sort both indexes if any comparison disagrees.
        if (!_query!.Query.AllowTransitions
            && CanAffordFullSort(count, _meter.RemainingLookupProbes))
            _payloadOrder = PayloadOrder.Verify;
        if (_continuation != null)
        {
            // A spare row in the existing reservation covers the tail's array
            // header. A full reservation uses ordinary contiguous storage.
            int limit = Math.Min(_workspace.NodeCapacity, _query.Query.Budget.MaxExpandedNodes);
            if (_payloadOrder == PayloadOrder.Verify && count < limit && _continuation.Prefix is { } prefix)
            {
                offset = prefix.Nodes.Length;
                _continuation.Merge = new NavigationFlowLookupMerge(prefix, count);
            }
            else
            {
                _continuation.Prefix = null;
            }
        }
        _payloadNodes = new NavigationFlowFieldNode[count - offset];
        _payloadLookup = new int[count];
    }

    private static bool CanAffordFullSort(int count, int remaining)
    {
        // Two heap sorts, each with at most 1.5 N sifts and two probes
        // per level. The extra level covers order checks and index merging.
        // A tighter caller must pay the exact ordinary comparison count.
        int levels = 1;
        for (int n = count; n > 1; n >>= 1)
            levels++;
        return remaining >= 6L * count * levels;
    }

    private bool AdvancePayloadRows(ref int nodeRemaining, ref int lookupRemaining)
    {
        int count = _payloadNodes!.Length;
        int offset = _workspace.SettledCount - count;
        // Keep only the immutable first block shared. Copy the previously
        // published tail under node credit, preserving its canonical order.
        // The next settled group starts strictly above those copied costs.
        int copied = CopiedRows;
        if (_postNodeOrdinal < copied)
        {
            int batch = Math.Min(copied - _postNodeOrdinal, nodeRemaining);
            _continuation!.Prefix!.PrivateTail.Slice(_postNodeOrdinal, batch)
                .CopyTo(_payloadNodes.AsSpan(_postNodeOrdinal));
            _postNodeOrdinal += batch;
            nodeRemaining -= batch;
        }
        while (_postNodeOrdinal < count && nodeRemaining > 0)
        {
            int slot = _workspace.SettledSlots[offset + _postNodeOrdinal];
            ref NavigationFlowFieldSearchNode record = ref _workspace.GetRecord(slot);
            var node = new NavigationFlowFieldNode(
                record.Address,
                _workspace.GetNode(slot).Medium,
                record.IntegrationCost,
                record.SelectedEdge,
                record.SelectedIsTransition ? _transitionOrdinal++ : -1,
                record.SelectedTargetIsGoal);

            if (_payloadOrder == PayloadOrder.Verify && _postNodeOrdinal > copied)
            {
                if (lookupRemaining == 0)
                    return false;
                lookupRemaining--;
                bool charged = _meter.TryConsumeLookupProbes(1);
                System.Diagnostics.Debug.Assert(charged);
                if (_payloadNodes[_postNodeOrdinal - 1].CompareCost(node) > 0)
                    _payloadOrder = PayloadOrder.Sort;
            }

            StoreNode(_postNodeOrdinal, node, copied);
            _postNodeOrdinal++;
            nodeRemaining--;
        }
        return _postNodeOrdinal == count;
    }

    private void StoreNode(int index, in NavigationFlowFieldNode node, int copied)
    {
        if (_payloadOrder == PayloadOrder.Shared)
        {
            if (NavigationFlowFieldPayloadCache.SameNode(node, _payloadNodes![index]))
            {
                // Transition replay is complete and this slot was just read.
                // Both sorts may now move its ordinal, never the cached node.
                _workspace.SettledSlots[index] = index;
                return;
            }

            // Copy only the verified prefix (at most 255 rows) on divergence.
            var matched = _payloadNodes;
            _payloadOrder = PayloadOrder.Sort;
            _payloadNodes = new NavigationFlowFieldNode[matched.Length];
            _payloadLookup = new int[matched.Length];
            matched.AsSpan(0, index).CopyTo(_payloadNodes);
            _workspace.SettledSlots.AsSpan(0, index).CopyTo(_payloadLookup);
        }
        _payloadNodes![index] = node;
        _payloadLookup![index - copied] = index;
    }
}
