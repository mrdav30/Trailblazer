//=======================================================================
// NearestNeighbor.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Spatial;

namespace Trailblazer.Navigation.Steering;

/// <summary>Ranks eligible neighbors by squared distance, then stable actor identity.</summary>
internal struct NearestNeighbor<T> where T : class, IVoxelOccupant
{
    internal T? Body;
    internal Fixed64 DistanceSquared;

    internal NearestNeighbor(Fixed64 range)
    {
        Body = null;
        DistanceSquared = range * range;
    }

    // Until a candidate wins, the initial distance is an exclusive boundary.
    internal readonly bool WouldSelect(Guid id, Fixed64 distanceSquared) =>
        distanceSquared < DistanceSquared ||
        (distanceSquared == DistanceSquared && Body != null && id.CompareTo(Body.GlobalId) < 0);
}
