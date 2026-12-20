//=======================================================================
// NavigationPose2D.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System.Runtime.CompilerServices;
using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>Describes a native planar collider pose in world X/Z coordinates.</summary>
public readonly struct NavigationPose2D
{
    /// <summary>Creates a pose with rotation in the interval [-π, π).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public NavigationPose2D(Vector2d center, Fixed64 rotationRadians)
    {
        Center = center;
        RotationRadians = WrapRadians(rotationRadians);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Fixed64 WrapRadians(Fixed64 rotationRadians)
    {
        // Most poses already carry the accepted angle. Avoid a remainder on
        // every motor step, while still mapping positive π to negative π.
        if (rotationRadians >= -Fixed64.Pi && rotationRadians < Fixed64.Pi)
            return rotationRadians;

        Fixed64 angle = rotationRadians % Fixed64.TwoPi;
        if (angle >= Fixed64.Pi)
            angle -= Fixed64.TwoPi;
        if (angle < -Fixed64.Pi)
            angle += Fixed64.TwoPi;
        return angle;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Fixed64 HorizontalSign(Vector2d direction)
    {
        ChronicleGuard.ThrowIfArgument(direction.Y != Fixed64.Zero || direction.X == Fixed64.Zero,
            nameof(direction), "Side-view facing must be horizontal and nonzero.");
        return direction.X < Fixed64.Zero ? -Fixed64.One : Fixed64.One;
    }

    // Subtracting two canonical angles can cross the seam at most once.
    // Keep arbitrary host angles on WrapRadians before taking a difference.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Fixed64 WrapDelta(Fixed64 delta) =>
        delta >= Fixed64.Pi ? delta - Fixed64.TwoPi : delta < -Fixed64.Pi ? delta + Fixed64.TwoPi : delta;

    // The canonical interval sends an exact half turn toward decreasing angles.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Fixed64 TurnTowards(Fixed64 rotation, Fixed64 target, Fixed64 limit)
    {
        Fixed64 difference = WrapDelta(target - rotation);
        return rotation + FixedMath.Clamp(difference, -limit, limit);
    }

    /// <summary>Gets the collider center in world X/Z.</summary>
    public Vector2d Center { get; }

    /// <summary>Gets the rotation from planar Right toward Forward in radians.</summary>
    public Fixed64 RotationRadians { get; }
}
