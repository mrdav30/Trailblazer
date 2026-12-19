//=======================================================================
// NavigationWorldGraph.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Threading;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;

namespace Trailblazer.Pathing;

/// <summary>Stores one immutable context-owned navigation graph root.</summary>
internal sealed partial class NavigationWorldGraph
{
    internal const long BaseRetainedBytes = 128L;

    private readonly NavigationInstanceDirectory _instances;
    private readonly PersistentGridConfigurationMap<string> _mapIndex;
    private readonly NavigationSurfaceComponentKeySet _closedStructuralComponents;
    private readonly NavigationSurfaceComponentKeySet _additionalClosedStructuralComponents;
    private readonly bool _allStructuralComponentsClosed;
    private readonly NavigationExplicitConnectionIndex _explicitConnections;
    private readonly NavigationAutomaticSeamIndex _automaticSeams;
    private readonly NavigationTransitionPageRoot _transitionPages;
    private int _leaseCount;

    internal NavigationWorldGraph(
        long graphVersion,
        NavigationMapInstance[] instances,
        NavigationAreaCatalog? areaCatalog = null,
        NavigationExplicitConnectionIndex? explicitConnections = null,
        NavigationSurfaceComponentIndex? surfaceComponents = null)
    {
        GraphVersion = graphVersion;
        _instances = NavigationInstanceDirectory.Create(instances);
        AreaCatalog = areaCatalog ?? NavigationAreaCatalog.Empty;
        _mapIndex = BuildMapIndex(instances);
        _explicitConnections = explicitConnections ?? NavigationExplicitConnectionIndex.Empty;
        _automaticSeams = NavigationAutomaticSeamIndex.Empty;
        SurfaceComponents = surfaceComponents ?? NavigationSurfaceComponentIndex.Empty;
        _transitionPages = NavigationTransitionPageRoot.Empty;
        TransitionRules = NavigationTransitionRuleTable.Empty;
        _closedStructuralComponents = NavigationSurfaceComponentKeySet.Empty;
        _additionalClosedStructuralComponents = NavigationSurfaceComponentKeySet.Empty;
        _allStructuralComponentsClosed = false;
        long bytes = checked(
            BaseRetainedBytes
            + _instances.RetainedBytes
            + _mapIndex.RetainedBytes
            + _closedStructuralComponents.RetainedBytes
            + SurfaceComponents.RetainedBytes
            + _explicitConnections.RetainedBytes
            + _automaticSeams.RetainedBytes
            + _transitionPages.RetainedBytes
            + TransitionRules.RetainedBytes
            + AreaCatalog.RetainedBytes);
        PersistentPageCount = _instances.PersistentPageCount
            + 1 + _mapIndex.Count
            + _closedStructuralComponents.PersistentPageCount
            + SurfaceComponents.PersistentPageCount
            + _explicitConnections.PersistentPageCount
            + _automaticSeams.PersistentPageCount
            + _transitionPages.PersistentPageCount
            + TransitionRules.PersistentPageCount
            + AreaCatalog.PersistentPageCount;
        for (int i = 0; i < instances.Length; i++)
        {
            bytes = checked(bytes + instances[i].RetainedBytes);
            PersistentPageCount += instances[i].PersistentPageCount;
        }
        RetainedBytes = bytes;
    }

    private NavigationWorldGraph(
        long graphVersion,
        NavigationInstanceDirectory instances,
        NavigationAreaCatalog areaCatalog,
        PersistentGridConfigurationMap<string> mapIndex,
        NavigationSurfaceComponentIndex surfaceComponents,
        NavigationExplicitConnectionIndex explicitConnections,
        NavigationAutomaticSeamIndex automaticSeams,
        NavigationTransitionPageRoot transitionPages,
        NavigationTransitionRuleTable transitionRules,
        NavigationSurfaceComponentKeySet closedStructuralComponents,
        NavigationSurfaceComponentKeySet additionalClosedStructuralComponents,
        bool allStructuralComponentsClosed,
        long retainedBytes,
        int persistentPageCount)
    {
        GraphVersion = graphVersion;
        _instances = instances;
        AreaCatalog = areaCatalog;
        _mapIndex = mapIndex;
        SurfaceComponents = surfaceComponents;
        _explicitConnections = explicitConnections;
        _automaticSeams = automaticSeams;
        _transitionPages = transitionPages;
        TransitionRules = transitionRules;
        _closedStructuralComponents = closedStructuralComponents;
        _additionalClosedStructuralComponents = additionalClosedStructuralComponents;
        _allStructuralComponentsClosed = allStructuralComponentsClosed;
        RetainedBytes = retainedBytes;
        PersistentPageCount = persistentPageCount;
    }

    internal static NavigationWorldGraph Empty { get; } = new(0, Array.Empty<NavigationMapInstance>());

    internal static NavigationWorldGraph CreateEmpty(long graphVersion) =>
        new(graphVersion, Array.Empty<NavigationMapInstance>());

    internal long GraphVersion { get; }

    internal NavigationAreaCatalog AreaCatalog { get; }

    internal NavigationSurfaceComponentIndex SurfaceComponents { get; }

    internal NavigationExplicitConnectionIndex ExplicitConnections => _explicitConnections;

    internal NavigationAutomaticSeamIndex AutomaticSeams => _automaticSeams;

    internal NavigationTransitionRuleTable TransitionRules { get; }

    internal NavigationTransitionPageRoot TransitionPages => _transitionPages;

    internal bool TryGetMapId(VoxelGrid grid, out string mapId)
    {
        GridConfigurationKey key = grid.Configuration.ToGridKey();
        if (grid.Name is string name && _mapIndex.TryGetValue(new NavigationMapBindingKey(key, name), out mapId!))
            return true;
        return TryGetMapId(key, out mapId);
    }

    internal void GetMapBindingRange(GridConfigurationKey geometry, out int start, out int end) =>
        _mapIndex.GetGeometryRange(geometry, out start, out end);

    internal bool HasNamedBinding(GridConfigurationKey key)
    {
        _mapIndex.GetGeometryRange(key, out int start, out int end);
        return start < end && !_mapIndex.TryGetValue(key, out _);
    }

    internal bool TryGetMapId(in GridEventInfo change, out string mapId)
    {
        GridConfigurationKey key = change.Configuration.ToGridKey();
        return TryGetMapId(key, out mapId)
            || TryGetMapId(key, change.GridIndex, change.GridSpawnToken, out mapId);
    }

    internal bool TryGetMapId(GridConfigurationKey key, ushort gridIndex, long gridSpawnToken, out string mapId)
    {
        if (_instances.TryGetNamedMapId(gridIndex, out mapId) || TryGetMapId(key, out mapId))
        {
            bool found = _instances.TryGet(mapId, out NavigationMapInstance candidate);
            System.Diagnostics.Debug.Assert(found, "Both indexes belong to the same graph root.");
            NavigationGridGenerationIdentity identity = candidate.GridIdentity;
            if (identity.IsValid && identity.GridIndex == gridIndex && identity.GridSpawnToken == gridSpawnToken
                && identity.ConfigurationKey.Equals(key))
                return true;
        }
        mapId = string.Empty;
        return false;
    }

    internal bool TryGetMapId(GridConfigurationKey key, out string mapId) =>
        _mapIndex.TryGetValue(key, out mapId!);

    internal bool IsPlanarMap(string? mapId) =>
        mapId != null && _instances.TryGet(mapId, out NavigationMapInstance instance)
        && !instance.Map.IsSpatial;

    internal bool TryGetSeamPrism(
        NavigationCellAddress address,
        out GridCellPrism prism)
    {
        if (_instances.TryGet(address.MapId, out NavigationMapInstance instance)
            && instance.Map.GridBinding.TryGetCellPrism(address.Index, out prism))
        {
            return true;
        }
        prism = default;
        return false;
    }

    internal bool HasEffectiveCell(NavigationCellAddress address) =>
        _instances.TryGet(address.MapId, out NavigationMapInstance instance)
        && instance.Map.IsSpatial
        && instance.TryGetSlot(address.Index, out int slot)
        && instance.TryGetEffectiveCell(slot, out _);

    internal bool TryGetSemanticState(
        NavigationCellAddress address,
        out NavigationCellSemanticSource source,
        out bool hasCell,
        out NavigationCell cell)
    {
        if (_instances.TryGet(address.MapId, out NavigationMapInstance instance)
            && instance.Map.IsSpatial)
        {
            return instance.TryGetSemanticState(
                address.Index,
                out source,
                out hasCell,
                out cell);
        }
        source = default;
        hasCell = false;
        cell = default;
        return false;
    }

    internal NavigationTransitionPage.Enumerator EnumerateOutgoingTransitions(
        NavigationMediumStateRef source) =>
        GetTransitionPage(source.Node)?.GetOutgoingEnumerator(this, source) ?? default;

    internal NavigationTransitionPage.Enumerator EnumerateOutgoingTransitionCandidates(
        NavigationMediumStateRef source) =>
        GetTransitionPage(source.Node)?.GetOutgoingCandidateEnumerator(this, source) ?? default;

    internal NavigationTransitionPage.Enumerator EnumerateIncomingTransitions(
        NavigationMediumStateRef destination) =>
        GetTransitionPage(destination.Node)?.GetIncomingEnumerator(this, destination) ?? default;

    internal NavigationTransitionPage.Enumerator EnumerateIncomingTransitionCandidates(
        NavigationMediumStateRef destination) =>
        GetTransitionPage(destination.Node)?.GetIncomingCandidateEnumerator(this, destination) ?? default;

    internal NavigationPublishedTransition GetPublishedTransition(
        NavigationIncomingTransitionRef incoming)
    {
        NavigationTransitionPage? page = GetTransitionPage(incoming.SourcePage);
        System.Diagnostics.Debug.Assert(page != null,
            "incoming transition references retain their exact immutable source page");
        NavigationPublishedTransition transition = default;
        bool transitionFound = page!.TryGetOutgoing(incoming.Owner, out transition);
        System.Diagnostics.Debug.Assert(transitionFound,
            "incoming transition references retain their exact immutable owner");
        return transition;
    }

    internal NavigationTransitionPage? GetTransitionPage(NavigationNodeRef node)
    {
        System.Diagnostics.Debug.Assert(
            TryGetNodeLocation(node, out _, out _),
            "transition lookup receives a node owned by this immutable graph");
        return GetTransitionPage(new NavigationTransitionPageAddress(
            _instances.GetMapId(node.MapOrdinal), node.CellSlot / NavigationSemanticPage.SlotCount));
    }

    internal NavigationTransitionPage? GetTransitionPage(NavigationTransitionPageAddress address)
    {
        _transitionPages.TryGet(address, out NavigationTransitionPage page);
        return page;
    }

    internal bool IsTransitionActive(
        NavigationPublishedTransition transition,
        NavigationMediumStateRef state,
        bool outgoing)
    {
        if (!TryGetMediumStateRef(
                transition.SourceAddress,
                transition.Definition.SourceMedium,
                out NavigationMediumStateRef source)
            || !TryGetMediumStateRef(
                transition.Definition.Destination,
                transition.Definition.DestinationMedium,
                out NavigationMediumStateRef destination))
        {
            return false;
        }
        return outgoing ? source.Equals(state) : destination.Equals(state);
    }

    internal bool IsTransitionEndpoint(
        NavigationPublishedTransition transition,
        NavigationMediumStateRef state,
        bool outgoing)
    {
        bool addressFound = TryGetNodeAddress(state.Node, out NavigationCellAddress address);
        System.Diagnostics.Debug.Assert(addressFound,
            "transition endpoint checks receive a state owned by this immutable graph");
        return outgoing
            ? state.Medium == transition.Definition.SourceMedium
                && address.Equals(transition.SourceAddress)
            : state.Medium == transition.Definition.DestinationMedium
                && address.Equals(transition.Definition.Destination);
    }

    internal int MapCount => _instances.Count;

    internal bool FitsSpatialMapCapacity(int capacity)
    {
        if (MapCount <= capacity)
            return true;

        // This admission check visits at most the bounded published map directory.
        for (int i = 0; i < MapCount; i++)
        {
            if (_instances.Get(i).Map.IsSpatial && --capacity < 0)
                return false;
        }
        return true;
    }

    internal bool TryGetCoveredAddressGeneration(
        int configurationOrdinal,
        out string mapId,
        out GridCoveredAddressGeneration generation,
        bool spatialOnly = false)
    {
        if ((uint)configurationOrdinal >= (uint)_mapIndex.Count)
        {
            mapId = string.Empty;
            generation = default;
            return false;
        }
        mapId = _mapIndex.GetValueAt(configurationOrdinal);
        return TryGetCoveredAddressGeneration(mapId, out generation, spatialOnly);
    }

    internal bool TryGetCoveredAddressGeneration(
        string mapId,
        out GridCoveredAddressGeneration generation,
        bool spatialOnly = false)
    {
        if (_instances.TryGet(mapId, out NavigationMapInstance instance)
            && instance.IsMaterialized
            && (!spatialOnly || instance.Map.IsSpatial))
        {
            NavigationGridGenerationIdentity identity = instance.GridIdentity;
            generation = new GridCoveredAddressGeneration(
                identity.ConfigurationKey,
                identity.GridIndex,
                identity.GridSpawnToken,
                instance.GridLastChangeSequence);
            return true;
        }
        generation = default;
        return false;
    }

    internal bool TryGetSurfaceComponent(
        NavigationCellAddress address,
        TraversalMedium medium,
        out NavigationSurfaceComponentKey key,
        out long version)
    {
        if (SurfaceComponents.TryGet(address, medium, out NavigationSurfaceComponent component))
        {
            key = component.Key;
            version = component.Version;
            return true;
        }
        key = default;
        version = 0;
        return false;
    }

    internal bool AreInSameSurfaceComponent(
        NavigationCellAddress left,
        TraversalMedium leftMedium,
        NavigationCellAddress right,
        TraversalMedium rightMedium) =>
        SurfaceComponents.TryGet(left, leftMedium, out NavigationSurfaceComponent leftComponent)
        && SurfaceComponents.TryGet(right, rightMedium, out NavigationSurfaceComponent rightComponent)
        && leftComponent.Key.Equals(rightComponent.Key);

    internal long RetainedBytes { get; }

    internal int PersistentPageCount { get; }

    internal static long EmptyMapIndexRetainedBytes =>
        PersistentGridConfigurationMap<string>.Empty.RetainedBytes;

    internal static int EmptyMapIndexPersistentPageCount => 1;

    internal static long EmptyClosedStructuralComponentsRetainedBytes =>
        NavigationSurfaceComponentKeySet.Empty.RetainedBytes;

    internal static int EmptyClosedStructuralComponentsPersistentPageCount =>
        NavigationSurfaceComponentKeySet.Empty.PersistentPageCount;

    internal int LeaseCount => Volatile.Read(ref _leaseCount);

    internal NavigationMapInstance GetInstance(int mapOrdinal) => _instances.Get(mapOrdinal);

    internal bool IsWithinDynamicSlotCapacity(int maximumPerMap, int maximumTotal)
    {
        int total = 0;
        for (int i = 0; i < _instances.Count; i++)
        {
            int count = _instances.Get(i).DynamicSlotCount;
            if (count > maximumPerMap || count > maximumTotal - total)
                return false;
            total += count;
        }
        return true;
    }

    internal void Checkout() => Interlocked.Increment(ref _leaseCount);

    internal void Return() => Interlocked.Decrement(ref _leaseCount);

    internal bool TryGetMap(string mapId, out NavigationMapInstance instance) =>
        _instances.TryGet(mapId, out instance);

    internal bool IsSurfaceAddressClosed(
        NavigationCellAddress address,
        TraversalMedium medium) =>
        _allStructuralComponentsClosed
        || ((_closedStructuralComponents.Count != 0
                || _additionalClosedStructuralComponents.Count != 0)
            && SurfaceComponents.TryGet(
                address,
                medium,
                out NavigationSurfaceComponent component)
            && (_closedStructuralComponents.Contains(component.Key)
                || _additionalClosedStructuralComponents.Contains(component.Key)));

    internal bool IsSurfaceComponentClosed(NavigationSurfaceComponentKey key) =>
        _allStructuralComponentsClosed
        || _closedStructuralComponents.Contains(key)
        || _additionalClosedStructuralComponents.Contains(key);

    internal NavigationWorldGraph WithSurfaceComponents(
        NavigationSurfaceComponentIndex surfaceComponents)
    {
        if (ReferenceEquals(surfaceComponents, SurfaceComponents))
            return this;
        return new NavigationWorldGraph(
            GraphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            surfaceComponents,
            _explicitConnections,
            _automaticSeams,
            _transitionPages,
            TransitionRules,
            _closedStructuralComponents,
            _additionalClosedStructuralComponents,
            _allStructuralComponentsClosed,
            checked(RetainedBytes - SurfaceComponents.RetainedBytes
                + surfaceComponents.RetainedBytes),
            PersistentPageCount - SurfaceComponents.PersistentPageCount
                + surfaceComponents.PersistentPageCount);
    }

    internal NavigationWorldGraph WithAutomaticSeams(NavigationAutomaticSeamIndex seams)
    {
        if (ReferenceEquals(seams, _automaticSeams))
            return this;
        return new NavigationWorldGraph(
            GraphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            seams,
            _transitionPages,
            TransitionRules,
            _closedStructuralComponents,
            _additionalClosedStructuralComponents,
            _allStructuralComponentsClosed,
            checked(RetainedBytes - _automaticSeams.RetainedBytes + seams.RetainedBytes),
            PersistentPageCount - _automaticSeams.PersistentPageCount
                + seams.PersistentPageCount);
    }

    internal NavigationWorldGraph WithTransitionPublication(
        NavigationTransitionPageRoot pages,
        NavigationTransitionRuleTable rules)
    {
        if (ReferenceEquals(pages, _transitionPages)
            && ReferenceEquals(rules, TransitionRules))
        {
            return this;
        }
        long priorBytes = checked(
            _transitionPages.RetainedBytes
            + TransitionRules.RetainedBytes);
        long nextBytes = checked(
            pages.RetainedBytes
            + rules.RetainedBytes);
        int priorPages = checked(
            _transitionPages.PersistentPageCount
            + TransitionRules.PersistentPageCount);
        int nextPages = checked(
            pages.PersistentPageCount
            + rules.PersistentPageCount);
        return new NavigationWorldGraph(
            GraphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            _automaticSeams,
            pages,
            rules,
            _closedStructuralComponents,
            _additionalClosedStructuralComponents,
            _allStructuralComponentsClosed,
            checked(RetainedBytes - priorBytes + nextBytes),
            PersistentPageCount - priorPages + nextPages);
    }

    internal NavigationWorldGraph WithClosedStructuralComponents(
        NavigationSurfaceComponentKeySet closed,
        bool closeAllStructuralComponents,
        long graphVersion)
    {
        if (ReferenceEquals(closed, _closedStructuralComponents)
            && ReferenceEquals(
                _additionalClosedStructuralComponents,
                NavigationSurfaceComponentKeySet.Empty)
            && closeAllStructuralComponents == _allStructuralComponentsClosed
            && graphVersion == GraphVersion)
        {
            return this;
        }
        return new NavigationWorldGraph(
            graphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            _automaticSeams,
            _transitionPages,
            TransitionRules,
            closed,
            NavigationSurfaceComponentKeySet.Empty,
            closeAllStructuralComponents,
            checked(RetainedBytes - GetClosedRootRetainedBytes()
                + closed.RetainedBytes),
            PersistentPageCount - GetClosedRootPersistentPages()
                + closed.PersistentPageCount);
    }

    internal NavigationWorldGraph WithOwnedStructuralClosure(
        NavigationSurfaceComponentKeySet baseline,
        NavigationSurfaceComponentKeySet affected,
        bool closeAllStructuralComponents,
        long graphVersion)
    {
        if (closeAllStructuralComponents)
        {
            return WithClosedStructuralComponents(
                NavigationSurfaceComponentKeySet.Empty,
                true,
                graphVersion);
        }
        NavigationSurfaceComponentKeySet additional = ReferenceEquals(baseline, affected)
            ? NavigationSurfaceComponentKeySet.Empty
            : affected;
        return new NavigationWorldGraph(
            graphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            _automaticSeams,
            _transitionPages,
            TransitionRules,
            baseline,
            additional,
            false,
            checked(RetainedBytes - GetClosedRootRetainedBytes()
                + baseline.RetainedBytes
                + GetAdditionalClosedRootRetainedBytes(baseline, additional)),
            PersistentPageCount - GetClosedRootPersistentPages()
                + baseline.PersistentPageCount
                + GetAdditionalClosedRootPersistentPages(baseline, additional));
    }

    internal NavigationWorldGraph WithStructuralClosureFrom(
        NavigationWorldGraph owner,
        long graphVersion) =>
        new(
            graphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            _automaticSeams,
            _transitionPages,
            TransitionRules,
            owner._closedStructuralComponents,
            owner._additionalClosedStructuralComponents,
            owner._allStructuralComponentsClosed,
            checked(RetainedBytes - GetClosedRootRetainedBytes()
                + owner._closedStructuralComponents.RetainedBytes
                + GetAdditionalClosedRootRetainedBytes(
                    owner._closedStructuralComponents,
                    owner._additionalClosedStructuralComponents)),
            PersistentPageCount - GetClosedRootPersistentPages()
                + owner._closedStructuralComponents.PersistentPageCount
                + GetAdditionalClosedRootPersistentPages(
                    owner._closedStructuralComponents,
                    owner._additionalClosedStructuralComponents));

    internal bool HasClosedStructuralScope =>
        _allStructuralComponentsClosed
        || _closedStructuralComponents.Count != 0
        || _additionalClosedStructuralComponents.Count != 0;

    internal NavigationSurfaceComponentKeySet ClosedStructuralComponents =>
        _closedStructuralComponents;

    internal bool RetainsClosedComponentRoot(NavigationSurfaceComponentKeySet root) =>
        ReferenceEquals(root, _closedStructuralComponents)
        || ReferenceEquals(root, _additionalClosedStructuralComponents);

    private long GetClosedRootRetainedBytes() => checked(
        _closedStructuralComponents.RetainedBytes
        + GetAdditionalClosedRootRetainedBytes(
            _closedStructuralComponents,
            _additionalClosedStructuralComponents));

    private int GetClosedRootPersistentPages() => checked(
        _closedStructuralComponents.PersistentPageCount
        + GetAdditionalClosedRootPersistentPages(
            _closedStructuralComponents,
            _additionalClosedStructuralComponents));

    private static long GetAdditionalClosedRootRetainedBytes(
        NavigationSurfaceComponentKeySet baseline,
        NavigationSurfaceComponentKeySet additional) =>
        ReferenceEquals(additional, NavigationSurfaceComponentKeySet.Empty)
        || ReferenceEquals(additional, baseline)
            ? 0L
            : additional.RetainedBytes;

    private static int GetAdditionalClosedRootPersistentPages(
        NavigationSurfaceComponentKeySet baseline,
        NavigationSurfaceComponentKeySet additional) =>
        ReferenceEquals(additional, NavigationSurfaceComponentKeySet.Empty)
        || ReferenceEquals(additional, baseline)
            ? 0
            : additional.PersistentPageCount;

    internal bool AreAllStructuralComponentsClosed => _allStructuralComponentsClosed;

    internal NavigationWorldGraph ReopenStructuralScopes(long graphVersion)
    {
        if (!_allStructuralComponentsClosed
            && _closedStructuralComponents.Count == 0
            && _additionalClosedStructuralComponents.Count == 0)
            return this;
        NavigationSurfaceComponentKeySet open = NavigationSurfaceComponentKeySet.Empty;
        return new NavigationWorldGraph(
            graphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            _automaticSeams,
            _transitionPages,
            TransitionRules,
            open,
            NavigationSurfaceComponentKeySet.Empty,
            false,
            checked(RetainedBytes - GetClosedRootRetainedBytes() + open.RetainedBytes),
            PersistentPageCount - GetClosedRootPersistentPages()
                + open.PersistentPageCount);
    }

    internal NavigationWorldGraph WithAreaCatalog(
        NavigationAreaCatalog catalog,
        long graphVersion)
    {
        if (ReferenceEquals(catalog, AreaCatalog))
            return this;
        long retainedBytes = checked(RetainedBytes - AreaCatalog.RetainedBytes + catalog.RetainedBytes);
        int persistentPages = PersistentPageCount - AreaCatalog.PersistentPageCount + catalog.PersistentPageCount;
        return new NavigationWorldGraph(
            graphVersion,
            _instances,
            catalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            _automaticSeams,
            _transitionPages,
            TransitionRules,
            _closedStructuralComponents,
            _additionalClosedStructuralComponents,
            _allStructuralComponentsClosed,
            retainedBytes,
            persistentPages);
    }

    internal NavigationWorldGraph WithGraphVersion(long graphVersion)
    {
        if (graphVersion == GraphVersion)
            return this;
        return new NavigationWorldGraph(
            graphVersion,
            _instances,
            AreaCatalog,
            _mapIndex,
            SurfaceComponents,
            _explicitConnections,
            _automaticSeams,
            _transitionPages,
            TransitionRules,
            _closedStructuralComponents,
            _additionalClosedStructuralComponents,
            _allStructuralComponentsClosed,
            RetainedBytes,
            PersistentPageCount);
    }

    private static PersistentGridConfigurationMap<string> BuildMapIndex(
        NavigationMapInstance[] instances)
    {
        PersistentGridConfigurationMap<string> index = PersistentGridConfigurationMap<string>.Empty;
        for (int i = 0; i < instances.Length; i++)
            index = index.Set(instances[i].Map.BindingKey, instances[i].MapId);
        return index;
    }

    internal int FindMapOrdinal(string mapId)
    {
        int low = 0;
        int high = _instances.Count - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int comparison = string.CompareOrdinal(_instances.GetMapId(middle), mapId);
            if (comparison == 0)
                return middle;
            if (comparison < 0)
                low = middle + 1;
            else
                high = middle - 1;
        }
        return -1;
    }
}
