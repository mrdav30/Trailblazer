//=======================================================================
// SpatialMovement.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;

namespace Trailblazer.Navigation;

/// <summary>Combines an ordinary spatial steering sample with independent motor propulsion.</summary>
public static class SpatialMovement
{
    /// <summary>Checks this frame's voluntary step and prepares the standalone motor once.</summary>
    /// <remarks>
    /// First sample standalone steering. Pass its nonzero direction and the same accepted foot in the request.
    /// Resolve the returned displacements and rotation as for <c>NavMotor.Simulate</c>, then commit
    /// or abort the motor. Check <see cref="NavSteering.LastMovementStatus"/> for a held travel step.
    /// Use the motor directly for manual input, waiting and host actions.
    /// </remarks>
    public static bool Simulate(NavMotor motor, NavSteering steering, TrekRequest request,
        out Vector3d locomotionDisplacement, out Vector3d platformDisplacement,
        out FixedQuaternion platformRotationDelta)
    {
        ChronicleGuard.ThrowIfNull(motor, nameof(motor));
        ChronicleGuard.ThrowIfNull(steering, nameof(steering));
        motor.RequireStandalone();
        var travel = steering.StandaloneTravel(motor.RequireContext(), request.FootPosition ?? request.Origin, request.Direction);
        return motor.Simulate(request, steering.ApproachTarget, out locomotionDisplacement,
            out platformDisplacement, out platformRotationDelta, travel);
    }
}
