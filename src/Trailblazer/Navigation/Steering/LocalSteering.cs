//=======================================================================
// LocalSteering.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Steering;

/// <summary>Combines registered world-space influences. Top-down bodies supply horizontal offsets and velocities.</summary>
internal struct LocalSteering
{
    internal static readonly Fixed64 DefaultGroupFactor = (Fixed64)10;
    internal static readonly Fixed64 DefaultAvoidFactor = (Fixed64)3;

    private readonly Vector3d _origin;
    private Vector3d _separation;
    private Vector3d _alignment;
    private Vector3d _center;
    private int _count;

    // Summing absolute positions can saturate even for two nearby bodies. Translating
    // by whole units preserves ties-to-even when averaging fractional world positions.
    internal LocalSteering(Vector3d observer) =>
        _origin = new(observer.X.Floor(), observer.Y.Floor(), observer.Z.Floor());

    internal static Fixed64 AvoidRange(Fixed64 radius, Fixed64 factor, Fixed64 weight) =>
        weight == Fixed64.Zero ? Fixed64.Zero : radius * factor;

    internal void Add(Vector3d position, Vector3d offset, Fixed64 squaredDistance,
        Vector3d direction, Fixed64 range, Fixed64 inverseRange)
    {
        Fixed64 distance = FixedMath.Sqrt(squaredDistance);
        Vector3d normal = offset * (Fixed64.One / distance);
        _separation -= normal * ((range - distance) * inverseRange);
        _alignment += direction;
        _center += position - _origin;
        _count++;
    }

    internal readonly Vector3d Force(Vector3d position, in GroupBehaviorWeights weights) =>
        _count == 0 ? Vector3d.Zero :
            _separation * weights.Separation
            + (_alignment / _count).Normalized * weights.Alignment
            + (_center / _count - (position - _origin)).Normalized * weights.Cohesion;

    // The signed approach uses the whole direction. Only the dodge tangent
    // is horizontal, including for a spatial swimmer or flyer.
    internal static Vector3d Dodge(Vector3d velocity, Vector3d offset, Fixed64 squaredDistance,
        Fixed64 combinedRadius, Fixed64 weight)
    {
        bool left = Vector3d.Dot(velocity, offset) >= Fixed64.Zero;
        Vector3d unit = offset.Normalized;
        Vector3d horizontal = offset.Y == Fixed64.Zero ? unit : new Vector3d(offset.X, Fixed64.Zero, offset.Z).Normalized;
        Vector3d tangent = left
            ? new(-horizontal.Z, Fixed64.Zero, horizontal.X)
            : new(horizontal.Z, Fixed64.Zero, -horizontal.X);
        Fixed64 approach = Vector3d.Dot(velocity.Normalized, unit);
        return tangent * (combinedRadius / FixedMath.Sqrt(squaredDistance)) * (weight * approach);
    }
}
