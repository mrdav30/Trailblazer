//=======================================================================
// ISteeringNeighbor2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation;

/// <summary>A registered body visible to top-down steering.</summary>
/// <remarks>Publish the last accepted center in world XZ at the map's embedding Y.
/// Keep the registration and all samples stable until the batch finishes preparing.</remarks>
public interface ISteeringNeighbor2D : IVoxelOccupant
{
    /// <summary>The last registered map and voxel, or null outside top-down occupancy. Discovery verifies the live ticket.</summary>
    NavigationCellAddress? TopDownCell { get; }

    /// <summary>Body radius in world units. Nonpositive radii exclude this body.</summary>
    Fixed64 Radius { get; }

    /// <summary>Last committed planar velocity in world units per second.</summary>
    Vector2d Velocity { get; }
}
