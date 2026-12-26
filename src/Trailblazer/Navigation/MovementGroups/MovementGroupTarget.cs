//=======================================================================
// MovementGroupTarget.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.MovementGroups;

/// <summary>Pairs a resolved movement group destination with its travel mode.</summary>
internal readonly struct MovementGroupTarget
{
    public MovementGroupTarget(MovementGroupTravelMode travelMode, Vector3d destination)
    {
        TravelMode = travelMode;
        Destination = destination;
    }

    // A clamped slot can point at a different cell. Use the complete
    // shared goal on both fresh orders and restored direct legs.
    internal static MovementGroupTarget FromOffset(Vector3d goal, Vector3d offset) =>
        Vector3d.TryAdd(goal, offset, out var slot)
            ? new(MovementGroupTravelMode.Formation, slot)
            : new(MovementGroupTravelMode.GroupIndividual, goal);

    public MovementGroupTravelMode TravelMode { get; }

    public Vector3d Destination { get; }
}
