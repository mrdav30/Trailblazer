//=======================================================================
// SpatialMotion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>Bounds spatial movement after fixed-point rounding.</summary>
internal static class SpatialMotion
{
    internal static Vector3d LimitVelocity(Vector3d velocity, Fixed64 limit)
    {
        if (limit <= Fixed64.Zero)
            return default;

        // A single component is already a signed speed. Avoid a root and rescaling.
        if (velocity.X == Fixed64.Zero & velocity.Y == Fixed64.Zero)
            return new Vector3d(default, default, LimitAxis(velocity.Z, limit));
        if (velocity.Z == Fixed64.Zero & velocity.Y == Fixed64.Zero)
            return new Vector3d(LimitAxis(velocity.X, limit), default, default);
        if (velocity.X == Fixed64.Zero & velocity.Z == Fixed64.Zero)
            return new Vector3d(default, LimitAxis(velocity.Y, limit), default);

        // Fixed64 squares can both saturate or round to zero. Compare the full
        // vector before rounding and only pay for a length on a constrained step.
        if (CompareLength(velocity, limit) <= 0)
            return velocity;
        return ScaleStep(velocity, VelocityLength(velocity), limit);
    }

    private static Fixed64 LimitAxis(Fixed64 component, Fixed64 limit)
    {
        if (component == Fixed64.MinValue)
            throw new OverflowException("The velocity magnitude is outside the representable volume.");
        return FixedMath.Clamp(component, -limit, limit);
    }

    private static int CompareLength(Vector3d velocity, Fixed64 length) =>
        Vector3d.CompareMagnitudeSquared(velocity, new Vector3d(length, default, default));

    private static Fixed64 VelocityLength(Vector3d velocity)
    {
        // Certify the ordinary root or its next raw unit as the exact ceiling.
        // Near zero, unity or saturation the estimate can be farther away.
        var length = velocity.Magnitude;
        int order = CompareLength(velocity, length);
        if (order == 0)
            return length;
        if (order < 0 && CompareLength(velocity, length - Fixed64.MinIncrement) > 0)
            return length;
        if (order > 0 && CompareLength(velocity, length + Fixed64.MinIncrement) <= 0)
            return length + Fixed64.MinIncrement;

        return velocity.TryGetMagnitudeCeiling(out length) ? length
            : throw new OverflowException("The velocity magnitude is outside the representable volume.");
    }

    // Callers supply a positive travel budget and a length bounding the nonzero offset.
    internal static Vector3d ScaleStep(Vector3d offset, Fixed64 length, Fixed64 travel)
    {
        Fixed64.TryMultiplyDivide(offset.X, travel, length, out var x);
        Fixed64 y = default;
        if (offset.Y != Fixed64.Zero)
            Fixed64.TryMultiplyDivide(offset.Y, travel, length, out y);
        Fixed64.TryMultiplyDivide(offset.Z, travel, length, out var z);
        var step = new Vector3d(x, y, z);
        if (Vector3d.CompareMagnitudeSquared(step, new Vector3d(travel, default, default)) > 0)
            step -= Vector3d.Sign(step) * Fixed64.MinIncrement;
        if (step != default)
            return step;

        // Rounding can erase a one-unit diagonal. Advance one raw unit on the dominant axis.
        var unit = Vector3d.Sign(offset) * Fixed64.MinIncrement;
        if (offset.X.Abs() >= FixedMath.Max(offset.Y.Abs(), offset.Z.Abs()))
            return new Vector3d(unit.X, default, default);
        return offset.Y.Abs() >= offset.Z.Abs()
            ? new Vector3d(default, unit.Y, default)
            : new Vector3d(default, default, unit.Z);
    }
}
