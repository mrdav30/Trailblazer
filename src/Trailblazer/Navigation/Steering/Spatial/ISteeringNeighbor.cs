//=======================================================================
// ISteeringNeighbor.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using GridForge.Spatial;

namespace Trailblazer.Navigation;

/// <summary>A registered body visible to spatial avoidance and movement groups.</summary>
/// <remarks>
/// The body can be independent of the actor's steering session. Publish its committed pose
/// and velocity together. The GridForge scan group is separate from movement group membership.
/// </remarks>
public interface ISteeringNeighbor : IVoxelOccupant
{
    /// <summary>Body radius in world units. A nonpositive radius excludes this body from local steering.</summary>
    Fixed64 Radius { get; }

    /// <summary>The last committed world velocity in units per second, used for group alignment.</summary>
    Vector3d Velocity { get; }
}
