//=======================================================================
// NavigationRegionProof.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Retains ordered Solid candidates and their first-touch dependencies, never a route or graph lease.</summary>
internal sealed class NavigationRegionProof
{
    internal const int MaxGoals = 32;
    private readonly NavigationResolvedEndpoint[] _goals = new NavigationResolvedEndpoint[MaxGoals];
    private PathQuery _query;
    private long _version;
    private ulong _sequence;
    private int _count;
    private NavigationWorkBudget _charge;

    // All candidates use the same named map. Two tiny first-touch lists
    // avoid stamp tables retaining map identities after the wave drains.
    private readonly int[] _pages = new int[8];
    private readonly NavigationSurfaceComponentKey[] _components = new NavigationSurfaceComponentKey[8];
    private int _pageCount;
    private int _componentCount;

    internal bool MissingCandidateSlot { get; private set; }
    internal bool HasGoals => _count != 0;
    internal bool Matches(in PathQuery query) => _query.MatchesDestination(query);

    internal void Bind(in PathQuery query)
    {
        if (HasGoals && Matches(query))
            return;

        Reset();
        _query = query;
    }

    internal void Reset()
    {
        _goals.AsSpan(0, _count).Clear();
        _count = 0;
        MissingCandidateSlot = false;
        _pageCount = 0;
        _components.AsSpan(0, _componentCount).Clear();
        _componentCount = 0;
        _query = default;
    }

    internal void CheckPublication(long version, ulong sequence)
    {
        if (HasGoals && (_version != version || _sequence != sequence))
            Reset();
    }

    internal void Begin(long version, ulong sequence, NavigationWorkMeter meter)
    {
        _version = version;
        _sequence = sequence;
        _charge = meter.RemainingBudget;
    }

    internal bool RecordPage(int page) => Record(_pages, ref _pageCount, page);

    internal bool RecordComponent(NavigationSurfaceComponentKey key) => Record(_components, ref _componentCount, key);

    private static bool Record<T>(T[] items, ref int count, T item) where T : IEquatable<T>
    {
        if (items.AsSpan(0, count).IndexOf(item) >= 0)
            return true;
        if (count == items.Length)
            return false;
        items[count++] = item;
        return true;
    }

    internal void Save(ArraySegment<NavigationResolvedEndpoint> goals, bool missingCandidateSlot,
        NavigationWorkMeter meter, ref int remaining)
    {
        int copies = goals.Count + _pageCount + _componentCount;
        if (copies > remaining)
            return;

        remaining -= copies;
        _charge = NavigationWorkMeter.Difference(_charge, meter.RemainingBudget);
        goals.AsSpan().CopyTo(_goals);
        MissingCandidateSlot = missingCandidateSlot;
        _count = goals.Count;
    }

    // Let normal discovery decide which failure wins when capacity or
    // logical budget is tight. No part of the reader has changed yet.
    internal bool CanReplay(NavigationEndpointWorkspace workspace) =>
        workspace.Dependencies.CanFit(_componentCount, _pageCount)
        && workspace.Meter.CanAffordReplay(_charge);

    internal bool Replay(NavigationEndpointWorkspace workspace, ref int remaining, ref int copied)
    {
        int count = Math.Min(remaining, _count - copied);
        _goals.AsSpan(copied, count).CopyTo(workspace.Goals.AsSpan(copied));
        copied += count;
        remaining -= count;

        // Saving the proof fit in one slice. The dependencies
        // alone will always fit on a fresh frame. Commit them only once.
        int reads = _pageCount + _componentCount;
        if (copied != _count || remaining < reads)
            return false;
        remaining -= reads;
        workspace.Meter.DeductReplay(_charge);
        for (int i = 0; i < _pageCount; i++)
            workspace.TryRecordPage(_query.End.MapId!, _pages[i]);
        for (int i = 0; i < _componentCount; i++)
            workspace.TryRecordComponent(_components[i]);
        return true;
    }
}
