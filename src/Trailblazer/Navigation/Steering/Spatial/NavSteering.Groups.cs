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
        Guid id)
    {
        ChronicleGuard.ThrowIfArgumentOutOfRange(radius < Fixed64.Zero, null, nameof(radius));

        if (speed <= Fixed64.Zero || radius == Fixed64.Zero)
            return Vector3d.Zero;

        var context = ResolveContext();
        Fixed64 groupRadius = GroupRange(context, id, radius);
        Fixed64 avoidRadius = BehaviorWeights.Avoidance == Fixed64.Zero ? Fixed64.Zero : radius * AvoidFactor;
        var nearest = new NearestNeighbor<ISteeringNeighbor>(avoidRadius);
        Vector3d groupForce = ScanNeighbors(context, position, id, groupRadius, avoidRadius, ref nearest);
        if (nearest.Body == null)
            return groupForce;

        Vector3d dir = nearest.Body.Position - position;
        bool dodgeLeft = Vector3d.Dot(velocity, dir) >= Fixed64.Zero;
        Vector3d unit = dir.Normalized;
        // Rotating a horizontal unit vector preserves its length. For a peer
        // above or below us the horizontal projection needs its own normalization.
        Vector3d horizontal = dir.Y == Fixed64.Zero ? unit : new Vector3d(dir.X, Fixed64.Zero, dir.Z).Normalized;
        Vector3d perp = dodgeLeft
            ? new(-horizontal.Z, Fixed64.Zero, horizontal.X)
            : new(horizontal.Z, Fixed64.Zero, -horizontal.X);

        // Direct approaches have more influence than near misses.
        Fixed64 dynamicAvoidWeight = Vector3d.Dot(velocity.Normalized, unit);
        Fixed64 totalAvoidWeight = BehaviorWeights.Avoidance * dynamicAvoidWeight;
        Vector3d avoidance = perp
            * ((radius + nearest.Body.Radius) / FixedMath.Sqrt(nearest.DistanceSquared))
            * totalAvoidWeight;
        return groupForce + avoidance;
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
        && (BehaviorWeights.Separation != Fixed64.Zero || BehaviorWeights.Alignment != Fixed64.Zero
            || BehaviorWeights.Cohesion != Fixed64.Zero)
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

        Vector3d separation = Vector3d.Zero;
        Vector3d alignment = Vector3d.Zero;
        Vector3d cohesionCM = Vector3d.Zero;
        int groupCount = 0;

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
            Fixed64 distSq = offset.MagnitudeSquared;
            if (distSq <= Fixed64.Epsilon)
                continue;

            var member = distSq < groupRadiusSq
                ? groups.FindNeighbor(_movementGroupSession, otherId, _requestedDestination, currentFrame, destinationMapId)
                : null;
            bool closer = nearest.WouldSelect(otherId, distSq);
            if (member == null && !closer)
                continue;
            if (other is Navigator navigator && !navigator.Occupancy.OwnsRegistration(context.World))
                continue;

            if (member is SpatialMovementGroupMember peer && peer.LastScan != scan)
            {
                peer.LastScan = scan;
                groupCount++;
                Fixed64 distance = FixedMath.Sqrt(distSq);
                Vector3d normal = offset * (Fixed64.One / distance);
                Fixed64 push = (groupRadius - distance) * inverseRange;
                separation -= normal * push;
                alignment += peer.Direction(other.Velocity);
                cohesionCM += otherPosition;
            }

            if (closer)
            {
                nearest.DistanceSquared = distSq;
                nearest.Body = other;
            }
        }

        if (groupCount == 0)
            return Vector3d.Zero;

        return separation * BehaviorWeights.Separation
            + (alignment / groupCount).Normalized * BehaviorWeights.Alignment
            + (cohesionCM / groupCount - position).Normalized * BehaviorWeights.Cohesion;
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
                resetFormationOffset,
                _currentQuery.GetValueOrDefault().End.MapId);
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
