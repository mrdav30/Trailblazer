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
    // Tag small pages rather than individual slots. Sparse or dynamically
    // assigned slots can be far apart even when a route is short.
    private const int PageSize = 64;
    private const int Pages = 16;
    private readonly int[] _tags = new int[Pages];
    private readonly byte[] _directions = new byte[Pages * PageSize];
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
        in NavigationPlanarRouteRequest request, Fixed64 axisLength)
    {
        if (_version == version && _sequence == sequence && _map == map && _medium == request.StartMedium
            && _policy == request.AreaPolicy && _capabilities == request.Capabilities
            && _radius == request.Radius && _axisLength == axisLength)
            return;

        Array.Clear(_directions, 0, _directions.Length);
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

    internal bool TryReplay(int slot, int direction, NavigationWorkMeter meter, out Fixed64 length)
    {
        length = default;
        int page = slot / PageSize;
        // One layer and two covered addresses. On short budgets let the
        // original trace determine the first failure and partial charges.
        if (_tags[page % Pages] != page || (_directions[slot % _directions.Length] & (1 << direction)) == 0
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

        int page = slot / PageSize;
        int index = page % Pages;
        if (_tags[index] != page)
        {
            Array.Clear(_directions, index * PageSize, PageSize);
            _tags[index] = page;
        }
        _directions[slot % _directions.Length] |= (byte)(1 << direction);
    }
}
