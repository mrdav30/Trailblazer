//=======================================================================
// NavigationGridChange.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <summary>Captures the geometry, generation and final voxel state used by graph publication.</summary>
/// <remarks>Ingress and maintenance reuse their buffers. Keep them free of references to
/// registration names and host layouts, including after a grid has been removed.</remarks>
internal readonly struct NavigationGridChange
{
    internal NavigationGridChange(in GridEventInfo change)
    {
        ConfigurationKey = change.Configuration.ToGridKey();
        WorldSpawnToken = change.WorldSpawnToken;
        GridSpawnToken = change.GridSpawnToken;
        GridIndex = change.GridIndex;
        ChangeSequence = change.ChangeSequence;
        ChangeKind = change.ChangeKind;
        VoxelIndex = change.VoxelIndex;
        HasVoxelState = change.HasVoxelState;
        IsVoxelPresent = change.IsVoxelPresent;
        ObstacleCount = change.ObstacleCount;
    }

    internal GridConfigurationKey ConfigurationKey { get; }
    internal long WorldSpawnToken { get; }
    internal long GridSpawnToken { get; }
    internal ulong ChangeSequence { get; }
    internal VoxelIndex VoxelIndex { get; }
    internal GridEventKind ChangeKind { get; }
    internal ushort GridIndex { get; }
    internal bool HasVoxelState { get; }
    internal bool IsVoxelPresent { get; }
    internal byte ObstacleCount { get; }
}
