//=======================================================================
// MovementGroupMember.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.MovementGroups;

/// <summary>Tracks an agent's position, requested destination, and formation offset within a movement group.</summary>
internal sealed class MovementGroupMember
{
    public Vector3d Position;

    public Fixed64 Radius;

    public Vector3d RequestedDestination;

    public string? DestinationMapId;

    public Vector3d FormationOffset;

    public bool HasFormationOffset;

    // Keep these flags together. A nullable field adds 8 bytes per member on x64.
    // Only the first fresh proof needs to distinguish a shared leg from an offset.
    internal bool ResumeDirect;
    internal bool UseOffset;

    public bool LocalOnly;

    public long LastSeenFrame;

    internal long LastScan;

    private Vector3d _velocity;
    private Vector3d _direction;

    internal void ClearFormation()
    {
        HasFormationOffset = false;
        ResumeDirect = false;
    }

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
