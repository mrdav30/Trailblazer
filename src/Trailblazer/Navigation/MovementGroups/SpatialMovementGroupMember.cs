//=======================================================================
// SpatialMovementGroupMember.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.MovementGroups;

/// <summary>Reuses a spatial peer's heading across observers and counts its tickets once per scan.</summary>
internal sealed class SpatialMovementGroupMember : MovementGroupMember
{
    internal long LastScan;
    private Vector3d _velocity;
    private Vector3d _direction;

    // Many observers see the same velocity during preparation. The value itself
    // is the key because a direct host can commit again in the same frame.
    internal Vector3d Direction(Vector3d velocity)
    {
        if (velocity != _velocity)
        {
            _direction = velocity.Normalized;
            _velocity = velocity;
        }
        return _direction;
    }
}
