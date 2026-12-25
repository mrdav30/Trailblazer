//=======================================================================
// GroupBehaviorWeights.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>Weights for group movement and nearest-body avoidance. A zero weight disables that influence.</summary>
/// <remarks>Spatial steering uses <see cref="Default"/>. Top-down steering starts with all four weights at zero.</remarks>
public struct GroupBehaviorWeights
{
    /// <summary>Gets the standard spatial weights. Assign to top-down steering to opt into the same mix.</summary>
    public static GroupBehaviorWeights Default => new()
    {
        Separation = (Fixed64)2,
        Alignment = Fixed64.Half,
        Cohesion = Fixed64.FromFraction(1, 5),
        Avoidance = Fixed64.One
    };

    internal readonly bool HasGroupForces => Separation != Fixed64.Zero || Alignment != Fixed64.Zero || Cohesion != Fixed64.Zero;

    /// <summary>
    /// Controls the tendency to avoid crowding neighbors
    /// </summary>
    public Fixed64 Separation;

    /// <summary>
    /// Adjusts the tendency to match the direction of nearby agents
    /// </summary>
    public Fixed64 Alignment;

    /// <summary>
    /// Influences the tendency to move toward the average position of the group
    /// </summary>
    public Fixed64 Cohesion;

    /// <summary>
    /// Determines the strength of nearest-body avoidance
    /// </summary>
    public Fixed64 Avoidance;
}
