//=======================================================================
// NavSteering2D.Local.cs
//=======================================================================
// MIT License, Copyright (c) 2026-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using Trailblazer.Pathing;

namespace Trailblazer.Navigation.Steering;

/// <content>Shapes a top-down heading using registered neighbors at their accepted poses.</content>
public sealed partial class NavSteering2D
{
    private Fixed64 _groupFactor = LocalSteering.DefaultGroupFactor;
    private Fixed64 _avoidFactor = LocalSteering.DefaultAvoidFactor;

    /// <summary>Local steering weights. All are zero until explicitly enabled.</summary>
    public GroupBehaviorWeights BehaviorWeights;

    /// <summary>Gets or sets the group search radius in body radii. Defaults to ten. Zero disables group forces.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The factor is negative.</exception>
    public Fixed64 GroupFactor
    {
        get => _groupFactor;
        set
        {
            ChronicleGuard.ThrowIfArgumentOutOfRange(value < Fixed64.Zero, null, nameof(value));
            _groupFactor = value;
        }
    }

    /// <summary>Gets or sets the avoidance search radius in body radii. Defaults to three. Zero disables avoidance.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The factor is negative.</exception>
    public Fixed64 AvoidFactor
    {
        get => _avoidFactor;
        set
        {
            ChronicleGuard.ThrowIfArgumentOutOfRange(value < Fixed64.Zero, null, nameof(value));
            _avoidFactor = value;
        }
    }

    /// <summary>Samples a top-down heading adjustment at the accepted pose without advancing the route.</summary>
    /// <remarks>Supply accepted world velocity and its magnitude in units per second. A nonpositive speed
    /// suppresses all forces. Avoidance works without a route. Group forces need a current shared destination.
    /// This raw sample uses velocity direction and can grow in overlap. Guided movement instead
    /// measures approach along the route and caps the distance factor at contact.
    /// Side-view returns zero. Sample serially before committing any actors. The vector does not certify clearance.</remarks>
    public Vector2d ComputeCombinedSteering(Vector2d velocity, Fixed64 speed) =>
        ComputeCombinedSteering(velocity, speed, guided: false);

    private Vector2d ComputeCombinedSteering(Vector2d motion, Fixed64 speed, bool guided)
    {
        EnsureLive();
        if (speed <= Fixed64.Zero || _binding.Mode != NavigationMode2D.TopDown)
            return default;

        Fixed64 radius = NavigationProfile.Radius;
        Fixed64 avoidance = LocalSteering.AvoidRange(radius, AvoidFactor, BehaviorWeights.Avoidance);
        Fixed64 group = GroupRange(radius);
        var nearest = new NearestNeighbor<ISteeringNeighbor2D>(avoidance);
        var force = ScanNeighbors(FixedMath.Max(avoidance, group), group, ref nearest);
        if (nearest.Body == null)
            return force;

        var offset = nearest.Body.Position.ToVector2d() - Pose.Center;
        return force + LocalSteering.Dodge(Horizontal(motion), Horizontal(offset), nearest.DistanceSquared,
            radius + nearest.Body.Radius, BehaviorWeights.Avoidance, guided).ToVector2d();
    }

    private Vector2d AdjustLeg(Vector2d delta, Fixed64 length, Vector2d velocity)
    {
        var direction = delta.Normalized;
        var force = ComputeCombinedSteering(direction, velocity.Magnitude, guided: true);
        if (force == Vector2d.Zero)
            return delta;

        // Preserve the original travel cap and aiming units. A cancelling or
        // reversing force cannot replace the route with an indefinite retreat.
        var adjusted = direction + force;
        if (Vector2d.CompareProjection(adjusted, Vector2d.Zero, delta) <= 0
            || !adjusted.TryGetMagnitudeCeiling(out var magnitude))
            return delta;
        return PlanarMotion.ScaleStep(adjusted, magnitude, length);
    }

    private Fixed64 GroupRange(Fixed64 radius) =>
        BehaviorWeights.HasGroupForces && GroupFactor > Fixed64.Zero
        && _groupCoordinator != null && _groupCoordinator.IsCurrentMember(_groupSession!, GlobalId,
            _groupSession!.Member!.RequestedDestination, _context.FrameCount)
        ? radius * GroupFactor : Fixed64.Zero;

    private static Vector3d Horizontal(Vector2d value) => new(value.X, Fixed64.Zero, value.Y);
}
