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
        Fixed64 reciprocal = Fixed64.One / distance;
        Fixed64 strength = (range - distance) * inverseRange;
        // Normalize before applying strength to preserve both rounding steps.
        // Level peers contribute no vertical separation, even in mixed groups.
        _separation.X -= offset.X * reciprocal * strength;
        if (offset.Y != Fixed64.Zero)
            _separation.Y -= offset.Y * reciprocal * strength;
        _separation.Z -= offset.Z * reciprocal * strength;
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
    internal static Vector3d Dodge(Vector3d motion, Vector3d offset, Fixed64 squaredDistance,
        Fixed64 combinedRadius, Fixed64 weight, bool guided)
    {
        Vector3d unit = offset.Normalized;
        Vector3d horizontal = offset.Y == Fixed64.Zero ? unit : new Vector3d(offset.X, Fixed64.Zero, offset.Z).Normalized;
        Vector3d tangent = new(-horizontal.Z, Fixed64.Zero, horizontal.X);
        Fixed64 distance = FixedMath.Sqrt(squaredDistance);
        if (guided)
        {
            // Sample the unadjusted unit heading. Feeding the last dodge back into
            // the next approach can alternate a hard turn with a straight fallback.
            Fixed64 approach = FixedMath.Clamp(Vector3d.Dot(motion, unit), -Fixed64.One, Fixed64.One);
            // Keep the same passing side, fading to zero directly behind.
            // Overlap must not amplify the dodge beyond its contact strength.
            if (approach < Fixed64.Zero)
                approach = -approach * (Fixed64.One + approach);
            Fixed64 gain = distance <= combinedRadius ? Fixed64.One : combinedRadius / distance;
            return tangent * gain * (weight * approach);
        }

        // A standalone sample has only the host's accepted velocity.
        if (Vector3d.Dot(motion, offset) < Fixed64.Zero)
            tangent = -tangent;
        return tangent * (combinedRadius / distance) * (weight * Vector3d.Dot(motion.Normalized, unit));
    }
}
