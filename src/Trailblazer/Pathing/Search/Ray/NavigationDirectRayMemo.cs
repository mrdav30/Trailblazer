//=======================================================================
// NavigationDirectRayMemo.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Pathing;

/// <summary>Remembers successful, cost-neutral Solid goal rays under one immediate workspace lock.</summary>
internal sealed class NavigationDirectRayMemo
{
    // A fixed ring keeps up to one 64-actor batch. A miss always falls back to the full trace.
    internal const int Capacity = 64;
    private readonly Entry[] _entries = new Entry[Capacity];
    private int _count;
    private int _next;
    private long _version;
    private ulong _sequence;
    private NavigationAgentProfile _profile;
    private NavigationAreaPolicyKey _policy;
    private NavigationWorkBudget _budget;
    private NavigationRayEndpointAllowance _allowance;

    private struct Entry
    {
        internal Vector3d Start;
        internal Vector3d End;
        internal NavigationDirectRayCost Cost;
    }

    // The context owns one world and store. Share the qualifications across the batch
    // so entries retain neither graph roots nor actor state. A policy key identifies
    // immutable rules within one publication.
    private bool Matches(in NavigationRayRequest request, ulong sequence, in NavigationWorkBudget budget) =>
        _version == request.ExpectedGraph.GraphVersion && _sequence == sequence
        && _profile == request.Profile && _policy == request.AreaPolicy.Key
        && _budget == budget && _allowance == request.EndpointAllowance;

    internal bool TryReuse(in NavigationRayRequest request, ulong sequence, in NavigationWorkBudget budget,
        NavigationWorkMeter meter)
    {
        if (!Matches(request, sequence, budget))
        {
            _count = _next = 0;
            _version = request.ExpectedGraph.GraphVersion;
            _sequence = sequence;
            _profile = request.Profile;
            _policy = request.AreaPolicy.Key;
            _budget = budget;
            _allowance = request.EndpointAllowance;
            return false;
        }

        for (int i = 0; i < _count; i++)
        {
            ref readonly var entry = ref _entries[i];
            if (entry.Start == request.Start && entry.End == request.End)
            {
                // A disjoint publication can still permit the original leg. Let a fresh
                // trace decide before charging any work if the snapshot moved.
                if (!NavigationWorldGraphStore.IsSampleEpochCurrent(
                    ReferenceEquals(request.ExpectedGraph, request.Store.Current), request.World.ChangeSequence, sequence))
                    return false;
                meter.RestoreDirectCost(entry.Cost);
                return true;
            }
        }
        return false;
    }

    internal void Remember(in NavigationRayRequest request, NavigationWorkMeter meter)
    {
        _entries[_next] = new Entry
        {
            Start = request.Start,
            End = request.End,
            Cost = new NavigationDirectRayCost(meter)
        };
        _next = (_next + 1) % Capacity;
        _count = System.Math.Min(_count + 1, Capacity);
    }

    internal void Clear()
    {
        _count = _next = 0;
        _policy = default;
    }
}
