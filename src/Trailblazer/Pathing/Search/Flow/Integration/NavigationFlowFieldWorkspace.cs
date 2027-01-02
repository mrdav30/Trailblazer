//=======================================================================
// NavigationFlowFieldWorkspace.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;

namespace Trailblazer.Pathing;

/// <summary>Owns reusable fixed-capacity buffers for one exclusive flow query.</summary>
internal sealed class NavigationFlowFieldWorkspace
{
    private readonly NavigationMediumStateRef[] _keys;
    private readonly NavigationFlowFieldSearchNode[] _records;
    private readonly int[] _buckets;
    private readonly int[] _activeBuckets;
    private readonly int _mask;
    private int _nodeCount;

    internal NavigationFlowFieldWorkspace(
        int mapCapacity,
        int dependencyPageCapacity,
        int dependencyComponentCapacity,
        int nodeCapacity,
        int rayCoveredAddressCapacity,
        int rayTraceIntervalCapacity,
        NavigationRayBuffers? rayBuffers = null)
    {
        ChronicleGuard.ThrowIfNegative(
            dependencyPageCapacity,
            nameof(dependencyPageCapacity));
        ChronicleGuard.ThrowIfNegative(
            dependencyComponentCapacity,
            nameof(dependencyComponentCapacity));
        ChronicleGuard.ThrowIfNegative(nodeCapacity, nameof(nodeCapacity));
        int tableSize = 1;
        int required = checked(Math.Max(1, nodeCapacity * 2));
        while (tableSize < required)
            tableSize = checked(tableSize * 2);
        // Only the hash index needs spare buckets. Dense node slots keep
        // heap reads direct and leave room for bounded volume evidence.
        _keys = Allocate<NavigationMediumStateRef>(nodeCapacity);
        _records = Allocate<NavigationFlowFieldSearchNode>(nodeCapacity);
        _buckets = new int[tableSize];
        VolumeEdges = NavigationVolumeEdgeCache.Create(tableSize / 2);
        _activeBuckets = Allocate<int>(nodeCapacity);
        _mask = tableSize - 1;
        HeapSlots = Allocate<int>(nodeCapacity);
        SettledSlots = Allocate<int>(nodeCapacity);
        EndpointWorkspace = new NavigationEndpointWorkspace(
            mapCapacity,
            dependencyPageCapacity,
            dependencyComponentCapacity,
            nodeCapacity);
        RayWorkspace = new NavigationRayWorkspace(
            mapCapacity,
            dependencyPageCapacity,
            dependencyComponentCapacity,
            rayCoveredAddressCapacity,
            rayTraceIntervalCapacity,
            rayBuffers);
    }

    private static T[] Allocate<T>(int count) => count == 0 ? Array.Empty<T>() : new T[count];

    // Keep the large cursor only on lanes used for spatial traversal.
    private StrongBox<NavigationIncomingTraversalEdgeEnumerator>? _incoming;
    internal ref NavigationIncomingTraversalEdgeEnumerator Incoming => ref _incoming!.Value;

    // Allocate on the first spatial search, before any budgeted Advance call.
    internal void PrepareSpatialTraversal() => _incoming ??= new();

    internal void ClearEdges()
    {
        if (_incoming != null)
            _incoming.Value = default;
    }

    internal NavigationEndpointWorkspace EndpointWorkspace { get; }

    internal NavigationRayWorkspace RayWorkspace { get; }

    internal NavigationVolumeEdgeCache? VolumeEdges { get; }

    internal int[] HeapSlots { get; }

    internal int[] SettledSlots { get; }

    internal long MaximumPayloadBytes(in PathQuery query)
    {
        int nodes = Math.Min(NodeCapacity, query.Budget.MaxExpandedNodes);
        return NavigationFlowFieldPayload.GetMaximumRetainedBytes(nodes,
            query.AllowTransitions ? Math.Max(0, nodes - 1) : 0, DependencyComponentCapacity, DependencyPageCapacity);
    }

    internal int NodeCapacity => _keys.Length;

    internal int DependencyPageCapacity => DependencyPages.Length;

    internal int DependencyComponentCapacity => DependencyComponents.Length;

    internal GraphPageDependencyAddress[] DependencyPages => EndpointWorkspace.Pages;

    internal NavigationSurfaceComponentKey[] DependencyComponents =>
        EndpointWorkspace.Components;

    // A different spatial or planar search replaces this association before
    // it can touch the heap, settled order or reverse edge cache.
    internal NavigationFlowContinuation? Continuation { get; set; }

    internal NavigationPlanarFlowContinuation? PlanarContinuation { get; set; }

    internal int HeapCount { get; set; }

    internal int SettledCount { get; set; }

    internal int DependencyPageCount => EndpointWorkspace.PageCount;

    internal int DependencyComponentCount => EndpointWorkspace.ComponentCount;

    internal void Reset()
    {
        ResetSearch();
        EndpointWorkspace.Reset();
        RayWorkspace.Reset();
    }

    internal void ResetSearch()
    {
        int remaining = int.MaxValue;
        AdvanceResetSearch(ref remaining);
    }

    /// <summary>Releases prior search records within the supplied node slice.</summary>
    internal bool AdvanceResetSearch(ref int nodeRemaining, NavigationFlowContinuation? continuation = null,
        NavigationPlanarFlowContinuation? planar = null)
    {
        Continuation = continuation;
        // A partial reset still owns its dirty slots but can never resume.
        planar?.InvalidateStop();
        PlanarContinuation = planar;
        // Newest first keeps probe chains intact between reset slices.
        while (_nodeCount > 0 && nodeRemaining > 0)
        {
            int slot = --_nodeCount;
            _buckets[_activeBuckets[slot]] = 0;
            _keys[slot] = default;
            _records[slot] = default;
            nodeRemaining--;
        }
        if (_nodeCount > 0)
            return false;
        VolumeEdges?.Reset();
        HeapCount = 0;
        SettledCount = 0;
        return true;
    }

    internal bool TryGetSlot(NavigationMediumStateRef node, out int slot) =>
        TryGetSlot(node, out slot, out _);

    private bool TryGetSlot(NavigationMediumStateRef node, out int slot, out int bucket)
    {
        // Zero marks an empty bucket. At most half of the table is occupied.
        bucket = node.GetHashCode() & _mask;
        while (_buckets[bucket] != 0 && !_keys[_buckets[bucket] - 1].Equals(node))
            bucket = (bucket + 1) & _mask;
        slot = _buckets[bucket] - 1;
        return slot >= 0;
    }

    internal bool TryGetOrAdd(
        NavigationMediumStateRef node,
        out int slot,
        out bool added)
    {
        if (TryGetSlot(node, out slot, out int bucket))
        {
            added = false;
            return true;
        }
        if (_nodeCount >= _keys.Length)
        {
            added = false;
            return false;
        }
        slot = _nodeCount++;
        _keys[slot] = node;
        _buckets[bucket] = slot + 1;
        _activeBuckets[slot] = bucket;
        added = true;
        return true;
    }

    internal ref NavigationFlowFieldSearchNode GetRecord(int slot) =>
        ref _records[slot];

    internal NavigationMediumStateRef GetNode(int slot) => _keys[slot];

    internal bool TryRecordComponent(NavigationSurfaceComponentKey key)
    {
        return EndpointWorkspace.TryRecordComponent(key);
    }

    internal bool TryRecordPage(string mapId, int pageIndex)
    {
        return EndpointWorkspace.TryRecordPage(mapId, pageIndex);
    }
}
