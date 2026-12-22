//=======================================================================
// SpatialMotion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>Bounds spatial movement after fixed-point rounding.</summary>
internal static class SpatialMotion
{
    // Callers supply a positive travel budget and a length bounding the nonzero offset.
    internal static Vector3d ScaleStep(Vector3d offset, Fixed64 length, Fixed64 travel)
    {
        Fixed64.TryMultiplyDivide(offset.X, travel, length, out var x);
        Fixed64.TryMultiplyDivide(offset.Y, travel, length, out var y);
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
