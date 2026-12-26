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
    internal NavigationNodeRef Node;
    internal VoxelIndex Representative;
    internal byte ObstacleCount;
}
