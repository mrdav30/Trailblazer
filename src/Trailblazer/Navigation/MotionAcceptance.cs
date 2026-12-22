//=======================================================================
// MotionAcceptance.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation;

/// <summary>Compares actual motion with the requested segment, independently of route status.</summary>
public static class MotionAcceptance
{
    /// <summary>Classifies the accepted center relative to a planar request, with exact fixed-point bounds.</summary>
    public static NavigationStepOutcome Classify(Vector2d start, Vector2d requested, Vector2d accepted)
    {
        if (accepted == requested)
            return NavigationStepOutcome.Accepted;
        if (accepted == start)
            return NavigationStepOutcome.Blocked;
        return PlanarMotion.IsOnSegment(start, requested, accepted)
            ? NavigationStepOutcome.Clipped : NavigationStepOutcome.Deflected;
    }

    /// <summary>Classifies the accepted spatial root, including any external travel in the request.</summary>
    public static NavigationStepOutcome Classify(Vector3d start, Vector3d requested, Vector3d accepted)
    {
        if (accepted == requested)
            return NavigationStepOutcome.Accepted;
        if (accepted == start)
            return NavigationStepOutcome.Blocked;

        // A varying X fixes the same segment parameter in both projections.
        // With constant X, check that plane first and use its complete YZ segment.
        bool onSegment = start.X == requested.X
            ? accepted.X == start.X && PlanarMotion.IsOnSegment(
                new(start.Y, start.Z), new(requested.Y, requested.Z), new(accepted.Y, accepted.Z))
            : PlanarMotion.IsOnSegment(new(start.X, start.Y), new(requested.X, requested.Y), new(accepted.X, accepted.Y))
                && PlanarMotion.IsOnSegment(new(start.X, start.Z), new(requested.X, requested.Z), new(accepted.X, accepted.Z));
        return onSegment ? NavigationStepOutcome.Clipped : NavigationStepOutcome.Deflected;
    }

    /// <summary>Credits carry first on one axis, bounded by the signed travel accepted on that axis.</summary>
    /// <remarks>Set <paramref name="unchanged"/> when the accepted coordinate equals the request.
    /// Full acceptance includes opposing carry and voluntary motion that cancel exactly.</remarks>
    public static Fixed64 AcceptedCarry(Fixed64 external, Fixed64 travel, bool unchanged) => unchanged
        ? external
        : FixedMath.Clamp(external, FixedMath.Min(Fixed64.Zero, travel), FixedMath.Max(Fixed64.Zero, travel));

    // Reconcile independent velocity contributions against the same accepted travel on one axis.
    internal static Fixed64 Component(Fixed64 speed, Fixed64 requested, Fixed64 accepted)
    {
        // Full acceptance includes exact cancellation and speeds below one unit of travel.
        // A collision can reduce an existing contribution, never reverse or amplify it.
        if (requested == accepted)
            return speed;
        if (requested == Fixed64.Zero || (requested < Fixed64.Zero) != (accepted < Fixed64.Zero))
            return Fixed64.Zero;
        if (accepted.Abs() >= requested.Abs())
            return speed;
        Fixed64.TryMultiplyDivide(speed, accepted, requested, out var clipped);
        return clipped;
    }
}
