//=======================================================================
// NavSteering.Groups.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation.MovementGroups;

namespace Trailblazer.Navigation.Steering;

/// <content>Maintains movement group membership and resolves group guidance targets.</content>
public partial class NavSteering
{
    #region Steering Behaviors (Group & Avoidance)

    /// <summary>
    /// Computes a combined steering vector—
    /// Separation, Alignment, Cohesion, plus single-nearest obstacle avoidance.
    /// </summary>
    /// <remarks>
    /// The body radius is a non-negative world-space distance. Zero produces no local steering force.
    /// Pass the accepted velocity magnitude as speed. A nonpositive speed suppresses all local forces.
    /// Avoidance needs no route. Group forces require an active trek with a matching group and destination.
    /// Avoidance selects the nearest eligible neighbor strictly inside its range. Equal squared
    /// distances favor the lowest GlobalId in <see cref="Guid.CompareTo(Guid)"/> order.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="radius"/> is negative, including when speed is nonpositive.
    /// </exception>
    public Vector3d ComputeCombinedSteering(
        Vector3d position,
        Vector3d velocity,
        Fixed64 speed,
        Fixed64 radius,
        Guid id)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(radius < Fixed64.Zero, null, nameof(radius));

        if (speed <= Fixed64.Zero)
            return Vector3d.Zero;

        TrailblazerWorldContext context = ResolveContext();
        MovementGroupCoordinatorState groups = context.Navigation.MovementGroups;
        long currentFrame = context.FrameCount;

        // A group number alone must not match an active trek to the default destination (the origin).
        Fixed64 groupRadius = IsInGroup && ShouldMove ? radius * GroupFactor : Fixed64.Zero;
        Fixed64 invGR = groupRadius == Fixed64.Zero
            ? Fixed64.Zero
            : Fixed64.One / groupRadius;
        Fixed64 avoidRadius = radius * AvoidFactor;
        Fixed64 scanRadius = FixedMath.Max(groupRadius, avoidRadius);
        Fixed64 groupRadiusSq = groupRadius * groupRadius;

        // Accumulators
        Vector3d separation = Vector3d.Zero;
        Vector3d alignment = Vector3d.Zero;
        Vector3d cohesionCM = Vector3d.Zero;
        int groupCount = 0;

        ISteeringNeighbor? closest = null;
        Fixed64 closestDistSq = avoidRadius * avoidRadius;

        // Independent agents continue to steer around each other when terrain overlays change.
        GridScanManager.Resident.ScanRadiusInto<ISteeringNeighbor>(
            context.World,
            position,
            scanRadius,
            _nearbySteerAgents,
            _scanScratch);

        for (int i = 0; i < _nearbySteerAgents.Count; i++)
        {
            ISteeringNeighbor other = _nearbySteerAgents[i];
            if (other.Radius <= Fixed64.Zero)
                continue;

            Guid otherId = other.GlobalId;
            if (otherId == id)
                continue;

            Vector3d offset = other.Position - position;
            Fixed64 distSq = offset.MagnitudeSquared;
            if (distSq <= Fixed64.Epsilon)
                continue;

            // Group behaviors
            if (distSq < groupRadiusSq &&
                groups.IsNeighbor(_movementGroupSession, otherId, _requestedDestination, currentFrame))
            {
                groupCount++;
                Fixed64 d = FixedMath.Sqrt(distSq);
                Fixed64 invD = Fixed64.One / d;
                Vector3d norm = offset * invD;  // offset.Normalized
                // stronger separation the closer they are
                Fixed64 push = (groupRadius - d) * invGR;
                separation -= norm * push;
                alignment += other.Velocity.Normalized;
                cohesionCM += other.Position;
            }

            // Until a candidate wins, closestDistSq is the exclusive range boundary.
            if (distSq < closestDistSq ||
                (distSq == closestDistSq && closest != null && otherId.CompareTo(closest.GlobalId) < 0))
            {
                closestDistSq = distSq;
                closest = other;
            }
        }

        Vector3d groupForce = Vector3d.Zero;
        // Finalize group forces
        if (groupCount > 0)
        {
            Vector3d sep = separation * BehaviorWeights.Separation;
            Vector3d align = (alignment / groupCount).Normalized * BehaviorWeights.Alignment;
            Vector3d coh = ((cohesionCM / groupCount - position).Normalized) * BehaviorWeights.Cohesion;
            groupForce = sep + align + coh;
        }

        // Compute avoidance
        Vector3d avoidance = Vector3d.Zero;
        if (closest != null)
        {
            Vector3d dir = closest.Position - position;
            // pick left/right dodge
            bool dodgeLeft = Vector3d.Dot(velocity, dir) >= Fixed64.Zero;
            Vector3d perp = dodgeLeft
                ? new(-dir.Z, Fixed64.Zero, dir.X)
                : new(dir.Z, Fixed64.Zero, -dir.X);

            // prioritize evasive action when facing direct collision(dot ~ ±1),
            // and de-emphasize near misses(dot ~0)
            Fixed64 dynamicAvoidWeight = Vector3d.Dot(velocity.Normalized, dir.Normalized);
            Fixed64 totalAvoidWeight = BehaviorWeights.Avoidance * dynamicAvoidWeight;
            avoidance = perp.Normalized
                * ((radius + closest.Radius) / FixedMath.Sqrt(closestDistSq))
                * totalAvoidWeight;
        }

        return groupForce + avoidance;
    }

    #endregion

    #region Movement Groups

    private void CacheOwner(ISteer vessel)
    {
        if (IsInGroup)
            MovementGroups.CacheOwner(_movementGroupSession, vessel.GlobalId);
    }

    private Vector3d UpdateMovementGroupState(
        Vector3d position,
        Fixed64 radius,
        bool resetFormationOffset = false)
    {
        var target = new MovementGroupTarget(
            travelMode: IsInGroup ? MovementGroupTravelMode.Individual : MovementGroupTravelMode.None,
            destination: _requestedDestination);

        if (IsInGroup)
        {
            target = MovementGroups.UpdateTarget(
                _movementGroupSession,
                _requestedDestination,
                position,
                radius,
                resetFormationOffset);
        }

        // A new offset is only a candidate. Keep an active direct leg bound to the
        // endpoint its last visibility check proved until the next scheduled check.
        Vector3d preferred = _currentQuery.GetValueOrDefault().ArrivalRadius.HasValue ? _requestedDestination : target.Destination;
        if (!HasLineOfSightPath)
            _destination = preferred;
        return preferred;
    }

    #endregion
}
