//=======================================================================
// NavigationPlanarEdgeCache.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <summary>Remembers successful two-address sweeps on one planar search lane.</summary>
internal sealed class NavigationPlanarEdgeCache
{
    private const int PageBytes = 64;
    private const int MaxPages = 128;
    private int[] _tags = Array.Empty<int>();
    private byte[] _directions = Array.Empty<byte>();
    private int _pairShift;
    // The native hex lattice has six directions, rectangular has four.
    private readonly Fixed64[] _lengths = new Fixed64[6];
    private long _version;
    private ulong _sequence;
    private int _map;
    private TraversalMedium _medium;
    private NavigationAreaPolicyKey _policy;
    private TraversalCapability _capabilities;
    private Fixed64 _radius;
    private Fixed64 _axisLength;

    // The lane belongs to one world and graph store. Never hold a publication,
    // route or mutable cursor. A published map fixes the layer and cell centers.
    internal void Bind(long version, ulong sequence, int map,
        in NavigationPlanarRouteRequest request, Fixed64 axisLength, int addressCount, int directionCount)
    {
        if (_version == version && _sequence == sequence && _map == map && _medium == request.StartMedium
            && _policy == request.AreaPolicy && _capabilities == request.Capabilities
            && _radius == request.Radius && _axisLength == axisLength)
            return;

        ResetPages(addressCount, directionCount);
        Array.Clear(_lengths, 0, _lengths.Length);
        _version = version;
        _sequence = sequence;
        _map = map;
        _medium = request.StartMedium;
        _policy = request.AreaPolicy;
        _capabilities = request.Capabilities;
        _radius = request.Radius;
        _axisLength = axisLength;
    }

    private void ResetPages(int addressCount, int directionCount)
    {
        // A rectangle needs four direction bits per source. Hexes need six
        // and keep a whole byte. The published map fixes both layout inputs.
        _pairShift = directionCount == 4 ? 1 : 0;
        int slotsPerPage = PageBytes << _pairShift;
        // Preserve the original 1,024-slot reach even for small maps with
        // distant dynamic slots. Bound the lane at 8 KiB of direction masks.
        int pages = Math.Min(MaxPages, 1 + (Math.Max(1024, addressCount) - 1) / slotsPerPage);
        if (pages > _tags.Length)
        {
            // Leave room for edits instead of reallocating at every page boundary.
            pages = Math.Max(pages, Math.Min(MaxPages, _tags.Length * 2));
            _tags = new int[pages];
            _directions = new byte[pages * PageBytes];
        }
        else
            Array.Clear(_directions, 0, _directions.Length);
    }

    private int Locate(int slot, int direction, out int page, out int index, out int mask)
    {
        int offset = slot >> _pairShift;
        page = offset / PageBytes;
        // Baked slots are dense. Larger maps and sparse reservations can wrap
        // into the same page, so always match the full tag before replay.
        // Fold the next bit into the index on overflow. Otherwise two queues
        // a whole cache apart evict one another on every alternating order.
        index = page < _tags.Length ? page : (page ^ (page >> 1)) % _tags.Length;
        mask = 1 << (direction + 4 * (slot & _pairShift));
        return index * PageBytes + offset % PageBytes;
    }

    internal bool TryReplay(int slot, int direction, NavigationWorkMeter meter, out Fixed64 length)
    {
        length = default;
        int offset = Locate(slot, direction, out int page, out int index, out int mask);
        // One layer and two covered addresses. On short budgets let the
        // original trace determine the first failure and partial charges.
        if (_tags[index] != page || (_directions[offset] & mask) == 0
            || meter.RemainingLookupProbes < 1 || meter.RemainingCoveredVoxelIntervals < 2)
            return false;

        meter.TryConsumeLookupProbes(1);
        meter.TryConsumeCoveredVoxelIntervals(2);
        length = _lengths[direction];
        return true;
    }

    internal void Remember(int slot, int direction, Fixed64 length)
    {
        // Ordinary centers are distinct. Store one exact, positive length per
        // direction and skip edges whose fixed-point rounding differs.
        if (_lengths[direction] == Fixed64.Zero)
            _lengths[direction] = length;
        else if (_lengths[direction] != length)
            return;

        int offset = Locate(slot, direction, out int page, out int index, out int mask);
        if (_tags[index] != page)
        {
            Array.Clear(_directions, index * PageBytes, PageBytes);
            _tags[index] = page;
        }
        _directions[offset] |= (byte)mask;
    }
}
