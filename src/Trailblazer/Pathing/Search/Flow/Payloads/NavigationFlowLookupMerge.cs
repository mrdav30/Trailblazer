//=======================================================================
// NavigationFlowLookupMerge.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Merges a prior answer’s address index with the newly settled ordinals.</summary>
internal struct NavigationFlowLookupMerge
{
    private int _previous;
    private int _added;
    private int _low;
    private int _high;

    internal NavigationFlowLookupMerge(NavigationFlowFieldPayload previous, int total)
    {
        _previous = _high = previous.NodeCount;
        _added = total - _previous;
        _low = 0;
    }

    internal bool Advance(NavigationFlowFieldPayload previous, NavigationFlowFieldNode[] tail,
        int[] lookup, NavigationWorkMeter meter, ref int remaining)
    {
        // The front of lookup contains the new ordinals, relative to the
        // private tail. Backwards writes never overwrite an unread ordinal.
        int before = remaining;
        while (_previous + _added > 0 && remaining > 0)
        {
            if (_low < _high)
            {
                Probe(previous, tail[lookup[_added - 1]]);
                remaining--;
            }
            else if (_previous > _high)
            {
                int copy = Math.Min(remaining, _previous - _high);
                _previous -= copy;
                previous.AddressLookupOrdinals.AsSpan(_previous, copy).CopyTo(lookup.AsSpan(_previous + _added));
                remaining -= copy;
            }
            else
            {
                _added--;
                lookup[_previous + _added] = previous.Nodes.Length + lookup[_added];
                remaining--;
                _low = 0;
                _high = _added == 0 ? 0 : _previous;
            }
        }
        bool charged = meter.TryConsumeLookupProbes(before - remaining);
        System.Diagnostics.Debug.Assert(charged);
        return _previous + _added == 0;
    }

    private void Probe(NavigationFlowFieldPayload previous, in NavigationFlowFieldNode next)
    {
        // A sparse addition would otherwise compare nearly every previous
        // address. At most N/16 binary searches keep even 31 comparisons
        // per search below two extra probes per row in the full-sort bound.
        int probe = _added <= _previous / 16
            ? _low + ((_high - _low) >> 1)
            : _high - 1;
        if (previous.GetNode(previous.AddressLookupOrdinals[probe]).CompareAddress(next) > 0)
            _high = probe;
        else
            _low = probe + 1;
    }
}
