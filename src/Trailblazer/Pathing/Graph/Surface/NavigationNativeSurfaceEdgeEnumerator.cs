//=======================================================================
// NavigationNativeSurfaceEdgeEnumerator.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <summary>Enumerates structural or physically present native surface neighbors in canonical address order.</summary>
internal struct NavigationNativeSurfaceEdgeEnumerator
{
    private readonly NavigationWorldGraph? _graph;
    private readonly NavigationMapInstance? _instance;
    private readonly int _mapOrdinal;
    private readonly VoxelIndex _sourceIndex;
    private readonly bool _structural;
    private int _directionIndex;

    internal NavigationNativeSurfaceEdgeEnumerator(
        NavigationWorldGraph graph,
        int mapOrdinal,
        NavigationMapInstance instance,
        VoxelIndex sourceIndex,
        bool structural = false)
    {
        _graph = graph;
        _instance = instance;
        _mapOrdinal = mapOrdinal;
        _sourceIndex = sourceIndex;
        _structural = structural;
        _directionIndex = 0;
        Current = default;
    }

    internal NavigationGraphEdge Current { get; private set; }

    internal bool MoveNext()
    {
        if (_instance == null)
            return false;

        while (_directionIndex < _instance.Map.NativePortalTemplateCount)
        {
            if (TrySelectDirection(_directionIndex++))
                return true;
        }

        Current = default;
        return false;
    }

    internal NavigationSurfaceEdgeAdvanceStatus AdvanceOne(
        MaintenanceWorkMeter meter,
        ref int edgeStepRemaining)
    {
        if (_instance == null || _directionIndex >= _instance.Map.NativePortalTemplateCount)
        {
            Current = default;
            return NavigationSurfaceEdgeAdvanceStatus.Complete;
        }
        if (edgeStepRemaining == 0 || !meter.TryConsumeSurfaceComponentEdges(1))
            return NavigationSurfaceEdgeAdvanceStatus.Blocked;
        edgeStepRemaining--;
        return TrySelectDirection(_directionIndex++)
            ? NavigationSurfaceEdgeAdvanceStatus.Edge
            : NavigationSurfaceEdgeAdvanceStatus.Pending;
    }

    private bool TrySelectDirection(int direction)
    {
        if (!_graph!.TryGetNativeSurfaceSlot(_instance!, _sourceIndex, direction, _structural, out int slot))
            return false;

        Current = new NavigationGraphEdge(
            new NavigationNodeRef(_mapOrdinal, slot),
            NavigationGraphEdgeKind.Native,
            _instance!.Map.GetNativePortalTemplate(direction),
            direction);
        return true;
    }
}
