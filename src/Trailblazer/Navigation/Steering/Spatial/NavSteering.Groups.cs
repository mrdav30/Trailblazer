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
    /// This raw sample uses velocity direction and can grow in overlap. Guided movement instead
    /// measures approach along the route and caps the distance factor at contact.
    /// Avoidance needs no route. Group forces require an active trek with a matching group and destination.
    /// Sample grouped actors serially in a stable order within one context. Keep body getters
    /// side-effect free and finish all samples before committing movement.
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
        Guid id) => ComputeCombinedSteering(position, velocity, speed, radius, id, guided: false);

    private Vector3d ComputeCombinedSteering(
        Vector3d position,
        Vector3d motion,
        Fixed64 speed,
        Fixed64 radius,
        Guid id,
        bool guided)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(radius < Fixed64.Zero, null, nameof(radius));

        if (speed <= Fixed64.Zero || radius == Fixed64.Zero)
            return Vector3d.Zero;

        var context = ResolveContext();
        Fixed64 groupRadius = GroupRange(context, id, radius);
        Fixed64 avoidRadius = LocalSteering.AvoidRange(radius, AvoidFactor, BehaviorWeights.Avoidance);
        var nearest = new NearestNeighbor<ISteeringNeighbor>(avoidRadius);
        Vector3d groupForce = ScanNeighbors(context, position, id, groupRadius, avoidRadius, ref nearest);
        if (nearest.Body == null)
            return groupForce;

        return groupForce + LocalSteering.Dodge(motion, nearest.Body.Position - position, nearest.DistanceSquared,
            radius + nearest.Body.Radius, BehaviorWeights.Avoidance, guided);
    }

    /// <summary>Finds the nearest registered spatial body strictly inside a local world-space range.</summary>
    /// <remarks>Use the accepted position and actor ID. No route or registration is required to look.
    /// Self, coincident centers and nonpositive body radii are excluded. Equal distances favor the lowest
    /// ID in <see cref="Guid.CompareTo(Guid)"/> order. Use a range whose square fits in Fixed64.
    /// Squared distances at or below Fixed64.Epsilon are treated as coincident.
    /// The returned body is live. Read it before commit.</remarks>
    /// <returns>The nearest eligible neighbor, or null if none qualifies.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The range is negative.</exception>
    public ISteeringNeighbor? FindNearestNeighbor(Vector3d position, Fixed64 range, Guid id)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(range < Fixed64.Zero, null, nameof(range));
        var nearest = new NearestNeighbor<ISteeringNeighbor>(range);
        ScanNeighbors(ResolveContext(), position, id, Fixed64.Zero, range, ref nearest);
        return nearest.Body;
    }

    private Fixed64 GroupRange(TrailblazerWorldContext context, Guid id, Fixed64 radius) =>
        IsInGroup && ShouldMove && GroupFactor > Fixed64.Zero
        && BehaviorWeights.HasGroupForces
        && context.Navigation.MovementGroups.IsCurrentMember(_movementGroupSession, id,
            _requestedDestination, context.FrameCount, _currentQuery.GetValueOrDefault().End.MapId)
        ? radius * GroupFactor : Fixed64.Zero;

    private Vector3d ScanNeighbors(TrailblazerWorldContext context, Vector3d position, Guid id,
        Fixed64 groupRadius, Fixed64 avoidRadius, ref NearestNeighbor<ISteeringNeighbor> nearest)
    {
        Fixed64 scanRadius = FixedMath.Max(groupRadius, avoidRadius);
        if (scanRadius == Fixed64.Zero)
            return Vector3d.Zero;

        var groups = context.Navigation.MovementGroups;
        long currentFrame = context.FrameCount;
        string? destinationMapId = groupRadius == Fixed64.Zero ? null : _currentQuery.GetValueOrDefault().End.MapId;
        Fixed64 inverseRange = groupRadius == Fixed64.Zero ? Fixed64.Zero : Fixed64.One / groupRadius;
        Fixed64 groupRadiusSq = groupRadius * groupRadius;

        var forces = new LocalSteering(position);

        // Independent agents continue to steer around each other when terrain overlays change.
        using var workspace = NeighborScan<ISteeringNeighbor>.Rent();
        var bodies = workspace.Bodies;
        GridScanManager.Resident.ScanRadiusInto(
            context.World,
            position,
            scanRadius,
            bodies,
            workspace.Scratch);

        long scan = groupRadius > Fixed64.Zero ? groups.BeginScan() : 0;
        for (int i = 0; i < bodies.Count; i++)
        {
            ISteeringNeighbor other = bodies[i];
            if (other.Radius <= Fixed64.Zero)
                continue;

            Guid otherId = other.GlobalId;
            if (otherId == id)
                continue;

            Vector3d otherPosition = other.Position;
            Vector3d offset = otherPosition - position;
            Fixed64 distSq = offset.Y == Fixed64.Zero ? offset.ToVector2d().MagnitudeSquared : offset.MagnitudeSquared;
            if (distSq <= Fixed64.Epsilon)
                continue;

            var peer = distSq < groupRadiusSq
                ? groups.FindNeighbor(_movementGroupSession, otherId, _requestedDestination, currentFrame, destinationMapId)
                : null;
            bool closer = nearest.WouldSelect(otherId, distSq);
            if (peer == null && !closer)
                continue;
            if (other is Navigator navigator && !navigator.Occupancy.OwnsRegistration(context.World))
                continue;

            if (peer != null && peer.LastScan != scan)
            {
                peer.LastScan = scan;
                forces.Add(otherPosition, offset, distSq, peer.Direction(other.Velocity), groupRadius, inverseRange);
            }

            if (closer)
            {
                nearest.DistanceSquared = distSq;
                nearest.Body = other;
            }
        }

        return forces.Force(position, BehaviorWeights);
    }

    #endregion

    #region Movement Groups

    private void CacheOwner(ISteer vessel)
    {
        if (IsInGroup)
            MovementGroups.CacheOwner(_movementGroupSession, vessel.GlobalId);
    }

    private Vector3d UpdateMovementGroupState(Vector3d foot, Fixed64 radius, bool resetOffset = false)
    {
        var preferred = _requestedDestination;
        if (IsInGroup)
        {
            // Formation shares the route's foot coordinates. Neighbor discovery uses body roots.
            var query = _currentQuery.GetValueOrDefault();
            preferred = MovementGroups.UpdateTarget(_movementGroupSession, _requestedDestination, foot,
                radius, resetOffset, query.End.MapId, localOnly: query.ArrivalRadius.HasValue).Destination;
            var member = _movementGroupSession.Member!;
            if (member.ResumeDirect)
                preferred = member.UseOffset
                    ? MovementGroupTarget.FromOffset(_requestedDestination, member.FormationOffset).Destination
                    : _requestedDestination;
        }

        // Keep an active direct leg bound to the endpoint its last visibility check proved.
        if (!HasLineOfSightPath)
            _destination = preferred;
        return preferred;
    }

    #endregion
}
