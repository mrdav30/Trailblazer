//=======================================================================
// NavigationAStarWorkspace.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;

namespace Trailblazer.Pathing;

/// <summary>Owns the reusable bounded buffers for one exclusive graph A* query.</summary>
internal sealed class NavigationAStarWorkspace
{
    internal NavigationAStarWorkspace(
        int mapCapacity,
        int endpointPageCapacity,
        int componentCapacity,
        int nodeCapacity,
        int rayCoveredAddressCapacity,
        int rayTraceIntervalCapacity,
        int guidePointCapacity,
        NavigationRayBuffers? rayBuffers = null)
    {
        ChronicleGuard.ThrowIfNegative(mapCapacity, nameof(mapCapacity));
        ChronicleGuard.ThrowIfNegative(endpointPageCapacity, nameof(endpointPageCapacity));
        ChronicleGuard.ThrowIfNegative(nodeCapacity, nameof(nodeCapacity));
        ChronicleGuard.ThrowIfNegative(componentCapacity, nameof(componentCapacity));
        ChronicleGuard.ThrowIfNegative(guidePointCapacity, nameof(guidePointCapacity));
        EndpointWorkspace = new NavigationEndpointWorkspace(
            mapCapacity,
            endpointPageCapacity,
            componentCapacity,
            nodeCapacity);
        NodeTable = new NavigationAStarNodeTable(nodeCapacity);
        HeapNodes = nodeCapacity == 0
            ? Array.Empty<NavigationMediumStateRef>()
            : new NavigationMediumStateRef[nodeCapacity];
        PathNodes = nodeCapacity == 0
            ? Array.Empty<NavigationMediumStateRef>()
            : new NavigationMediumStateRef[nodeCapacity];
        PathNodeGuidePointOrdinals = nodeCapacity == 0
            ? Array.Empty<int>()
            : new int[nodeCapacity];
        RayWorkspace = new NavigationRayWorkspace(
            mapCapacity,
            endpointPageCapacity,
            componentCapacity,
            rayCoveredAddressCapacity,
            rayTraceIntervalCapacity,
            rayBuffers);
        GuidePoints = guidePointCapacity == 0
            ? Array.Empty<NavigationAStarGuidePoint>()
            : new NavigationAStarGuidePoint[guidePointCapacity];
    }

    // Spatial expansion and replay share one cursor across slices. Planar
    // requests and unused lanes never need to allocate this storage.
    private StrongBox<NavigationTraversalEdgeEnumerator>? _edges;
    internal ref NavigationTraversalEdgeEnumerator Edges => ref _edges!.Value;

    // Allocate on the first spatial search, before any budgeted Advance call.
    internal void PrepareSpatialTraversal() => _edges ??= new();

    internal void ClearEdges()
    {
        if (_edges != null)
            _edges.Value = default;
    }

    internal NavigationEndpointWorkspace EndpointWorkspace { get; }

    internal GraphPageDependencyAddress[] EndpointPages => EndpointWorkspace.Pages;

    internal NavigationSurfaceComponentKey[] EndpointComponents =>
        EndpointWorkspace.Components;

    internal int EndpointPageCount => EndpointWorkspace.PageCount;

    internal int EndpointComponentCount => EndpointWorkspace.ComponentCount;

    internal NavigationAStarNodeTable NodeTable { get; }

    internal NavigationMediumStateRef[] HeapNodes { get; }

    internal NavigationMediumStateRef[] PathNodes { get; }

    internal int[] PathNodeGuidePointOrdinals { get; }

    internal NavigationRayWorkspace RayWorkspace { get; }

    internal NavigationAStarGuidePoint[] GuidePoints { get; }

    internal int HeapCount { get; set; }

    internal int PathNodeCount { get; set; }

    internal int GuidePointCount { get; set; }

    internal void Reset()
    {
        EndpointWorkspace.Reset();
        RayWorkspace.Reset();
        ResetSearch();
    }

    internal bool TryRecordEndpointComponent(NavigationSurfaceComponentKey componentKey)
    {
        return EndpointWorkspace.TryRecordComponent(componentKey);
    }

    internal void ResetSearch()
    {
        NodeTable.Reset();
        HeapCount = 0;
        PathNodeCount = 0;
        GuidePointCount = 0;
    }
}
