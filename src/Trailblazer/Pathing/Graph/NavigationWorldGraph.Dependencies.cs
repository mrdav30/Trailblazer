//=======================================================================
// NavigationWorldGraph.Dependencies.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;

namespace Trailblazer.Pathing;

/// <content>Resolves component and page stamps and checks them against this graph revision.</content>
internal sealed partial class NavigationWorldGraph
{
    internal bool TryGetDependencyStamp(
        NavigationAreaPolicyKey areaPolicy,
        ReadOnlySpan<NavigationSurfaceComponentKey> componentKeys,
        ReadOnlySpan<GraphPageDependencyAddress> pageAddresses,
        out GraphDependencyStamp stamp) => TryGetDependencyStamp(
        areaPolicy,
        componentKeys,
        pageAddresses,
        includeTransitionRules: false,
        out stamp);

    internal bool TryGetDependencyStamp(
        NavigationAreaPolicyKey areaPolicy,
        ReadOnlySpan<NavigationSurfaceComponentKey> componentKeys,
        ReadOnlySpan<GraphPageDependencyAddress> pageAddresses,
        bool includeTransitionRules,
        out GraphDependencyStamp stamp)
    {
        if (!AreaCatalog.TryGet(areaPolicy, out _))
        {
            stamp = null!;
            return false;
        }

        var components = new GraphComponentDependency[componentKeys.Length];
        NavigationSurfaceComponentKey priorComponent = default;
        for (int i = 0; i < componentKeys.Length; i++)
        {
            NavigationSurfaceComponentKey key = componentKeys[i];
            if ((i > 0 && priorComponent.CompareTo(key) >= 0)
                || !TryGetComponentDependency(key, out components[i]))
            {
                stamp = null!;
                return false;
            }
            priorComponent = key;
        }

        var pages = new GraphPageDependency[pageAddresses.Length];
        string? priorMapId = null;
        int priorPageIndex = -1;
        for (int i = 0; i < pageAddresses.Length; i++)
        {
            GraphPageDependencyAddress address = pageAddresses[i];
            int mapComparison = priorMapId == null
                ? 1
                : string.CompareOrdinal(address.MapId, priorMapId);
            if (string.IsNullOrEmpty(address.MapId)
                || address.PageIndex < 0
                || mapComparison < 0
                || (mapComparison == 0 && address.PageIndex <= priorPageIndex)
                || !TryGetPageDependency(
                    address,
                    includeTransitionRules,
                    out pages[i]))
            {
                stamp = null!;
                return false;
            }
            priorMapId = address.MapId;
            priorPageIndex = address.PageIndex;
        }

        stamp = new GraphDependencyStamp(
            areaPolicy,
            components,
            pages,
            includeTransitionRules,
            TransitionRules.Version);
        return true;
    }

    internal bool TryGetComponentDependency(
        NavigationSurfaceComponentKey key,
        out GraphComponentDependency dependency)
    {
        if (!IsSurfaceComponentClosed(key)
            && SurfaceComponents.TryGet(key, out NavigationSurfaceComponent component))
        {
            System.Diagnostics.Debug.Assert(component.Key.Equals(key),
                "Surface component records are indexed by their exact immutable key.");
            dependency = new GraphComponentDependency(
                key,
                component.Version);
            return true;
        }
        dependency = default;
        return false;
    }

    internal bool TryGetPageDependency(
        GraphPageDependencyAddress address,
        out GraphPageDependency dependency) => TryGetPageDependency(
        address,
        includeTransitionPage: false,
        out dependency);

    internal bool TryGetPageDependency(
        GraphPageDependencyAddress address,
        bool includeTransitionPage,
        out GraphPageDependency dependency)
    {
        if (!string.IsNullOrEmpty(address.MapId)
            && address.PageIndex >= 0
            && TryGetMap(address.MapId, out NavigationMapInstance instance))
        {
            long transitionVersion = includeTransitionPage && _transitionPages.TryGet(
                new NavigationTransitionPageAddress(address.MapId, address.PageIndex),
                out NavigationTransitionPage transitionPage)
                    ? transitionPage.Version
                    : 0;
            dependency = instance.GetPageDependency(address.PageIndex, transitionVersion);
            return true;
        }
        dependency = default;
        return false;
    }

    // Only pass a graph that already validated this exact stamp. A replacement
    // root needs its own check. World and endpoint evidence stay independent.
    internal bool IsDependencyCurrent(GraphDependencyStamp stamp, NavigationWorldGraph? validatedGraph) =>
        ReferenceEquals(this, validatedGraph) || IsDependencyCurrent(stamp);

    internal bool IsDependencyCurrent(GraphDependencyStamp stamp)
    {
        if (stamp.RequiredGraphVersion >= 0 && stamp.RequiredGraphVersion != GraphVersion)
            return false;
        if (!AreaCatalog.TryGet(stamp.AreaPolicy, out _))
            return false;
        if (stamp.HasTransitionRuleDependency
            && stamp.TransitionRuleVersion != TransitionRules.Version)
        {
            return false;
        }
        for (int component = 0; component < stamp.Components.Length; component++)
        {
            GraphComponentDependency dependency = stamp.Components[component];
            if (IsSurfaceComponentClosed(dependency.Key)
                || !SurfaceComponents.TryGet(
                    dependency.Key,
                    out NavigationSurfaceComponent current))
                return false;
            System.Diagnostics.Debug.Assert(current.Key.Equals(dependency.Key),
                "Surface component records are indexed by their exact immutable key.");
            if (current.Version != dependency.Version)
                return false;
        }
        for (int page = 0; page < stamp.Pages.Length; page++)
        {
            GraphPageDependency dependency = stamp.Pages[page];
            if (!TryGetPageDependency(
                    new GraphPageDependencyAddress(dependency.MapId, dependency.PageIndex),
                    stamp.HasTransitionRuleDependency,
                    out GraphPageDependency current)
                || !current.Equals(dependency))
                return false;
        }
        return true;
    }
}
