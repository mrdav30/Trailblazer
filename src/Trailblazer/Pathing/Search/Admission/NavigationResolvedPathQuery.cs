//=======================================================================
// NavigationResolvedPathQuery.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Owns one resolved immutable query and its exact graph snapshot lease.</summary>
internal sealed class NavigationResolvedPathQuery : IDisposable
{
    private NavigationWorldGraphLease? _lease;

    internal NavigationResolvedPathQuery()
    {
    }

    internal void Bind(
        NavigationWorldGraphLease lease,
        PathQuery query,
        NavigationResolvedEndpoint start,
        NavigationResolvedEndpoint end,
        NavigationAreaPolicy areaPolicy,
        TraversalMedium startMedium,
        TraversalMedia targetMedia,
        NavigationWorkMeter meter,
        ulong worldChangeSequence,
        bool requiresWorldStamp,
        ArraySegment<NavigationResolvedEndpoint> goals = default,
        bool canValidateRegionByPage = false)
    {
        ChronicleGuard.ThrowIfNull(lease, nameof(lease));
        ChronicleGuard.ThrowIfNull(areaPolicy, nameof(areaPolicy));
        ChronicleGuard.ThrowIfNull(meter, nameof(meter));
        _lease = lease;
        Query = query;
        Start = start;
        End = end;
        AreaPolicy = areaPolicy;
        StartMedium = startMedium;
        TargetMedia = targetMedia;
        Meter = meter;
        WorldChangeSequence = worldChangeSequence;
        RequiresWorldStamp = requiresWorldStamp;
        Goals = goals;
        RequiresGraphVersion = goals.Count != 0 && (query.AllowTransitions || !canValidateRegionByPage);
    }

    internal NavigationWorldGraph Graph => Planar?.Graph ?? _lease?.Graph
        ?? throw new ObjectDisposedException(nameof(NavigationResolvedPathQuery));

    internal NavigationPlanarSearch? Planar { get; private set; }

    // The immediate route caller owns the snapshot through result extraction.
    internal void BindPlanar(NavigationPlanarSearch search, NavigationResolvedEndpoint start,
        NavigationResolvedEndpoint end, NavigationAreaPolicy policy, NavigationWorkMeter meter, ulong sequence,
        ArraySegment<NavigationResolvedEndpoint> goals = default)
    {
        Planar = search;
        Start = start;
        End = end;
        AreaPolicy = policy;
        StartMedium = start.ResolutionMedium;
        TargetMedia = end.Media;
        Meter = meter;
        WorldChangeSequence = sequence;
        RequiresWorldStamp = true;
        Goals = goals;
        RequiresGraphVersion = goals.Count != 0;
    }

    internal PathQuery Query { get; private set; }

    internal NavigationResolvedEndpoint Start { get; private set; }

    internal NavigationResolvedEndpoint End { get; private set; }

    internal ArraySegment<NavigationResolvedEndpoint> Goals { get; private set; }

    internal NavigationAreaPolicy AreaPolicy { get; private set; } = null!;

    internal TraversalMedium StartMedium { get; private set; }

    internal TraversalMedia TargetMedia { get; private set; }

    internal NavigationWorkMeter Meter { get; private set; } = null!;

    internal ulong WorldChangeSequence { get; private set; }

    internal bool RequiresWorldStamp { get; private set; }

    internal bool RequiresGraphVersion { get; private set; }

    internal void ReleaseLease()
    {
        NavigationWorldGraphLease? lease = _lease;
        _lease = null;
        lease?.Dispose();
    }

    public void Dispose()
    {
        ReleaseLease();
        if (Planar == null)
            Goals.AsSpan().Clear();
        Planar = null;
        Query = default;
        Start = default;
        End = default;
        Goals = default;
        AreaPolicy = null!;
        StartMedium = default;
        TargetMedia = default;
        Meter = null!;
        WorldChangeSequence = 0;
        RequiresWorldStamp = false;
        RequiresGraphVersion = false;
    }
}
