//=======================================================================
// NavigationDependencyStampWork.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <summary>Captures one immutable dependency stamp with bounded graph reads.</summary>
internal sealed class NavigationDependencyStampWork
{
    private readonly NavigationWorldGraph _graph;
    private readonly NavigationAreaPolicy _areaPolicy;
    private readonly NavigationSurfaceComponentKey[] _componentAddresses;
    private readonly GraphPageDependencyAddress[] _pageAddresses;
    private GraphDependencyStamp? _candidate;
    private GraphComponentDependency[] _components;
    private GraphPageDependency[] _pages;
    private readonly bool _includeTransitionRules;
    private readonly long _requiredGraphVersion;
    private int _componentOrdinal;
    private int _pageOrdinal;

    internal NavigationDependencyStampWork(
        NavigationWorldGraph graph,
        NavigationAreaPolicy areaPolicy,
        NavigationSurfaceComponentKey[] componentAddresses,
        int componentCount,
        GraphPageDependencyAddress[] pageAddresses,
        int pageCount,
        bool includeTransitionRules = false,
        bool requireGraphVersion = false,
        GraphDependencyStamp? candidate = null)
    {
        ChronicleGuard.ThrowIfNull(graph, nameof(graph));
        ChronicleGuard.ThrowIfNull(areaPolicy, nameof(areaPolicy));
        ChronicleGuard.ThrowIfNull(componentAddresses, nameof(componentAddresses));
        ChronicleGuard.ThrowIfNull(pageAddresses, nameof(pageAddresses));
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            (uint)componentCount > (uint)componentAddresses.Length,
            componentCount,
            nameof(componentCount));
        ChronicleGuard.ThrowIfArgumentOutOfRange(
            (uint)pageCount > (uint)pageAddresses.Length,
            pageCount,
            nameof(pageCount));
        _graph = graph;
        _areaPolicy = areaPolicy;
        _componentAddresses = componentAddresses;
        _pageAddresses = pageAddresses;
        _includeTransitionRules = includeTransitionRules && !requireGraphVersion;
        _requiredGraphVersion = requireGraphVersion ? graph.GraphVersion : -1;
        // Compare evidence, never borrow permission. Every ordered row still
        // comes from this graph and consumes its ordinary lookup credit.
        if (candidate != null
            && candidate.Components.Length == componentCount && candidate.Pages.Length == pageCount
            && candidate.AreaPolicy.Equals(areaPolicy.Key)
            && candidate.HasTransitionRuleDependency == _includeTransitionRules
            && candidate.TransitionRuleVersion == (_includeTransitionRules ? graph.TransitionRules.Version : 0)
            && candidate.RequiredGraphVersion == _requiredGraphVersion)
            _candidate = candidate;
        _components = _candidate?.Components ?? new GraphComponentDependency[componentCount];
        _pages = _candidate?.Pages ?? new GraphPageDependency[pageCount];
        IsValid = true;
    }

    internal bool IsComplete { get; private set; }

    internal bool IsValid { get; private set; }

    internal GraphDependencyStamp Result { get; private set; } = null!;

    internal bool Advance(NavigationWorkMeter meter, int lookupStepLimit)
    {
        ChronicleGuard.ThrowIfNull(meter, nameof(meter));
        ChronicleGuard.ThrowIfNegative(lookupStepLimit, nameof(lookupStepLimit));
        int remaining = Math.Min(lookupStepLimit, meter.RemainingLookupProbes);
        while (_componentOrdinal < _components.Length)
        {
            if (remaining == 0 || !meter.TryConsumeLookupProbes(1))
                return false;
            remaining--;
            NavigationSurfaceComponentKey representative =
                _componentAddresses[_componentOrdinal];
            if ((_componentOrdinal > 0
                    && _componentAddresses[_componentOrdinal - 1]
                        .CompareTo(representative) >= 0)
                || !_graph.TryGetComponentDependency(
                    representative,
                    out var component))
            {
                return CompleteInvalid();
            }
            if (_candidate != null && !_components[_componentOrdinal].Equals(component))
                MakePrivate();
            if (_candidate == null)
                _components[_componentOrdinal] = component;
            _componentOrdinal++;
        }
        while (_pageOrdinal < _pages.Length)
        {
            if (remaining == 0 || !meter.TryConsumeLookupProbes(1))
                return false;
            remaining--;
            GraphPageDependencyAddress address = _pageAddresses[_pageOrdinal];
            if ((_pageOrdinal > 0
                    && ComparePageAddresses(
                        _pageAddresses[_pageOrdinal - 1],
                        address) >= 0)
                || !_graph.TryGetPageDependency(
                    address,
                    _includeTransitionRules,
                    out var page))
            {
                return CompleteInvalid();
            }
            if (_candidate != null && !_pages[_pageOrdinal].Equals(page))
                MakePrivate();
            if (_candidate == null)
                _pages[_pageOrdinal] = page;
            _pageOrdinal++;
        }
        Result = _candidate ?? new GraphDependencyStamp(
            _areaPolicy.Key,
            _components,
            _pages,
            _includeTransitionRules,
            _graph.TransitionRules.Version,
            _requiredGraphVersion);
        IsComplete = true;
        return true;
    }

    // The first mismatch ends sharing. Copy only verified rows and leave
    // the candidate untouched even if this search is cancelled next slice.
    private void MakePrivate()
    {
        _components = new GraphComponentDependency[_components.Length];
        _pages = new GraphPageDependency[_pages.Length];
        Array.Copy(_candidate!.Components, _components, _componentOrdinal);
        Array.Copy(_candidate.Pages, _pages, _pageOrdinal);
        _candidate = null;
    }

    private bool CompleteInvalid()
    {
        IsValid = false;
        IsComplete = true;
        Result = null!;
        return true;
    }

    private static int ComparePageAddresses(
        GraphPageDependencyAddress left,
        GraphPageDependencyAddress right)
    {
        int mapComparison = string.CompareOrdinal(left.MapId, right.MapId);
        return mapComparison != 0
            ? mapComparison
            : left.PageIndex.CompareTo(right.PageIndex);
    }
}
