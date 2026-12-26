//=======================================================================
// NavigationRayMappingSnapshot.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using GridForge.Spatial;

namespace Trailblazer.Pathing;

/// <summary>Stores one publication's Solid mapping without retaining a map name or graph.</summary>
internal struct NavigationRayMappingSnapshot
{
    internal long GraphVersion;
    internal VoxelIndex Index;
    // Single-map rays always use ordinal zero. Keep the node's zero sentinel for empty slots.
    internal int EncodedCellSlot;
    internal VoxelIndex Representative;
    internal byte ObstacleCount;
    internal ushort VisibilityProbes;
    internal readonly NavigationNodeRef Node => new(0, EncodedCellSlot - 1);
}
