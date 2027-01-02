//=======================================================================
// PlanarMotion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using FixedMathSharp.Geometry;

namespace Trailblazer.Navigation;

/// <summary>Bounds planar travel and tests accepted points using the same fixed-point geometry.</summary>
internal static class PlanarMotion
{
    internal static Vector2d AcceptedVelocity(Vector2d previousCenter, Vector2d acceptedCenter, Fixed64 inverseDelta,
        out Vector2d displacement)
    {
        if (!Vector2d.TrySubtract(acceptedCenter, previousCenter, out displacement)
            || !Fixed64.TryMultiplyAdd(displacement.X, inverseDelta, Fixed64.Zero, out Fixed64 x)
            || !Fixed64.TryMultiplyAdd(displacement.Y, inverseDelta, Fixed64.Zero, out Fixed64 y))
            throw new OverflowException("The accepted displacement or velocity is outside the representable plane.");

        return new Vector2d(x, y);
    }

    internal static bool IsOnSegment(Vector2d start, Vector2d end, Vector2d point) =>
        point == start || point == end || new FixedSegment2d(start, end)
            .TryGetUniqueIntersection(new FixedSegment2d(point, point), out _);

    internal static bool TryAdvance(Vector2d center, Vector2d leg, Vector2d step, out Vector2d target) =>
        Vector2d.TryAdd(center, step, out target) && Vector2d.CompareMagnitudeSquared(leg - step, leg) < 0;

    internal static Vector2d LimitRoundedStep(Vector2d step, Fixed64 distance)
    {
        if (Vector2d.CompareMagnitudeSquared(step, new Vector2d(distance, Fixed64.Zero)) > 0)
        {
            // One final rounding can enlarge each component by at most half a raw unit.
            step -= Vector2d.Sign(step) * Fixed64.MinIncrement;
        }
        return step;
    }

    internal static Vector2d LimitStep(Vector2d delta, Fixed64 length, Fixed64 distance) =>
        length <= distance ? delta : ScaleStep(delta, length, distance);

    internal static Vector2d ScaleStep(Vector2d delta, Fixed64 length, Fixed64 distance)
    {
        // Length bounds both component magnitudes, so both scaled values fit.
        Fixed64.TryMultiplyDivide(delta.X, distance, length, out Fixed64 x);
        Fixed64.TryMultiplyDivide(delta.Y, distance, length, out Fixed64 y);
        Vector2d step = LimitRoundedStep(new Vector2d(x, y), distance);
        if (step == Vector2d.Zero && distance > Fixed64.Zero)
        {
            // A positive cap always admits one raw unit along the dominant component.
            Vector2d signs = Vector2d.Sign(delta);
            step = delta.X.Abs() >= delta.Y.Abs()
                ? new Vector2d(signs.X * Fixed64.MinIncrement, Fixed64.Zero)
                : new Vector2d(Fixed64.Zero, signs.Y * Fixed64.MinIncrement);
        }
        return step;
    }
}
