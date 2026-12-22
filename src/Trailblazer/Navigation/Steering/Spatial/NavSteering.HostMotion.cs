//=======================================================================
// NavSteering.HostMotion.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;

namespace Trailblazer.Navigation.Steering;

/// <content>Converts one sampled heading to a bounded displacement for host propulsion.</content>
public partial class NavSteering
{
    /// <summary>Suggests world displacement from one heading without sampling or advancing a route.</summary>
    /// <param name="direction">The sampled heading or manual input. Magnitudes below one reduce travel.</param>
    /// <param name="maxDistance">Nonnegative distance budget in world units for this step.</param>
    /// <param name="footPosition">The accepted foot position used for this sample.</param>
    /// <param name="approachTarget">The same sample's <see cref="ApproachTarget"/>, or null for manual motion.</param>
    /// <remarks>The host owns clearance and physical resolution. Apply the timestep only when computing the budget.</remarks>
    /// <exception cref="OverflowException">The direction length or approach offset cannot be represented.</exception>
    public static Vector3d SuggestDisplacement(Vector3d direction, Fixed64 maxDistance,
        Vector3d footPosition, Vector3d? approachTarget)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(maxDistance < Fixed64.Zero, actualValue: null, nameof(maxDistance));
        if (maxDistance == Fixed64.Zero || direction == Vector3d.Zero)
            return default;
        if (!direction.TryGetMagnitudeCeiling(out var length))
            throw new OverflowException("Host direction exceeds the representable volume.");

        // Preserve steering slowdown and analog input. Snap only when the step reaches the
        // waypoint's plane so an avoidance heading can still steer around a neighbor.
        var step = SpatialMotion.ScaleStep(direction, FixedMath.Max(length, Fixed64.One), maxDistance);
        if (approachTarget is Vector3d target)
        {
            if (!Vector3d.TrySubtract(target, footPosition, out var remaining))
                throw new OverflowException("The approach offset exceeds the representable volume.");
            if (Vector3d.CompareProjection(step, remaining, remaining) >= 0)
                return remaining;
        }
        return step;
    }
}
