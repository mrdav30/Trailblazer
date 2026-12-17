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
