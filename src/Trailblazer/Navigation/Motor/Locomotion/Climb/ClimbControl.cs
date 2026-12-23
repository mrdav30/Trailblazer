//=======================================================================
// ClimbControl.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;

namespace Trailblazer.Navigation.Motor;

/// <summary>Shares climb intent and jump steering across planar and spatial axes.</summary>
internal static class ClimbControl
{
    internal static bool SameGrip(ClimbAffordanceKind kind, int? id, long lifetime,
        ClimbAffordanceKind previousKind, int? previousId, long previousLifetime) =>
        kind == previousKind && id == previousId && lifetime == previousLifetime;

    // A clip just below unit speed must not round back up to a full step.
    // Round mixed-axis momentum inward. Any larger-than-representable speed
    // already permits the full configured maximum.
    internal static Fixed64 AcceptedSpeed(Fixed64 x, Fixed64 y, Fixed64 z = default)
    {
        if (x == Fixed64.Zero & z == Fixed64.Zero)
            return y.Abs();

        var velocity = new Vector3d(x, y, z);
        if (!velocity.TryGetMagnitudeCeiling(out var length))
            return Fixed64.MaxValue;
        return Vector3d.CompareMagnitudeSquared(velocity, new Vector3d(length, default, default)) < 0
            ? length - Fixed64.MinIncrement : length;
    }

    // Entry, reversal and a fully blocked step all supply zero forward speed.
    internal static Fixed64 SpeedLimit(Fixed64 maximum, Fixed64 acceleration, Fixed64 delta, Fixed64 current) =>
        FixedMath.Min(maximum, Fixed64.MultiplyAdd(acceleration, delta, current));

    internal static Fixed64 AlongAxis(Fixed64 amount, bool allowDescent) =>
        allowDescent ? amount : FixedMath.Max(Fixed64.Zero, amount);

    internal static bool CanMantle(ClimbAffordanceKind kind, bool allowed) =>
        kind == ClimbAffordanceKind.Ledge && allowed;

    internal static Vector3d DetachDirection(Vector3d up, Vector3d outward, Fixed64 amount)
    {
        var axis = up != Vector3d.Zero ? up.Normalized : Vector3d.Up;
        var normal = outward != Vector3d.Zero ? outward.Normalized : Vector3d.Backward;
        return Vector3d.Slerp(axis, normal, amount);
    }
}
