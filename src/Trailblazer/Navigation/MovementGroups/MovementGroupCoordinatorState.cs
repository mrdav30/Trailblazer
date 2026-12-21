//=======================================================================
// MovementGroupCoordinatorState.cs
//=======================================================================
// MIT License, Copyright (c) 2024-present David Oravsky (mrdav30)
// See LICENSE file in the project root for full license information.
//=======================================================================

using System;
using System.Runtime.CompilerServices;
using FixedMathSharp;
using SwiftCollections;

namespace Trailblazer.Navigation.MovementGroups;

/// <summary>
/// Tracks movement-group membership and resolves formation-preserving destinations for one world context.
/// </summary>
internal sealed class MovementGroupCoordinatorState
{
    private const int MinMovementGroupSize = 2;

    private const int MovementGroupHistoryFrames = 1;

    private readonly TrailblazerWorldContext _context;

    private readonly SwiftDictionary<int, MovementGroupState> _movementGroups = new();

    private readonly SwiftDictionary<Guid, MovementGroupMembership> _movementGroupMemberships = new();

    internal MovementGroupCoordinatorState(TrailblazerWorldContext context)
    {
        _context = context;
    }

    private long FrameCount => _context.FrameCount;

    internal bool IsEmpty => _movementGroups.Count == 0;

    internal void CacheOwner(MovementGroupSession session, Guid ownerId)
    {
        if (session.HasOwnerId && session.OwnerId == ownerId)
            return;

        if (session.HasOwnerId)
            _movementGroupMemberships.Remove(session.OwnerId);

        session.OwnerId = ownerId;
        session.HasOwnerId = true;
    }

    internal void Prewarm(
        MovementGroupSession session,
        Guid ownerId,
        Vector3d requestedDestination,
        Vector3d position,
        Fixed64 radius)
    {
        if (session.GroupId < 0)
            return;

        CacheOwner(session, ownerId);
        UpdateTarget(session, requestedDestination, position, radius);
    }

    internal MovementGroupTarget UpdateTarget(
        MovementGroupSession session,
        Vector3d requestedDestination,
        Vector3d position,
        Fixed64 radius,
        bool resetFormationOffset = false)
    {
        if (session.GroupId < 0)
            return new(MovementGroupTravelMode.None, requestedDestination);

        MovementGroupState group = GetOrCreateGroup(session.GroupId);
        MovementGroupMember self = GetOrCreateMember(session, group, ref resetFormationOffset);

        if (self.RequestedDestination != requestedDestination)
            resetFormationOffset = true;

        UpdateMemberState(self, requestedDestination, position, radius, resetFormationOffset);
        UpdateMembership(session, self, requestedDestination);

        return ResolveTarget(group, requestedDestination, position, radius, self, null);
    }

    // Treat the joining actor as one extra sample, excluding its old slot if it is
    // already in this group. Do not create a group or freeze any offsets on refusal.
    internal MovementGroupTarget PreviewTarget(int groupId, int previousIndex,
        Vector3d requestedDestination, Vector3d position, Fixed64 radius)
    {
        if (!_movementGroups.TryGetValue(groupId, out var group))
            return new(MovementGroupTravelMode.Individual, requestedDestination);

        group.Members.TryGetValue(previousIndex, out var previous);
        return ResolveTarget(group, requestedDestination, position, radius, null, previous);
    }

    private MovementGroupTarget ResolveTarget(MovementGroupState group, Vector3d destination,
        Vector3d position, Fixed64 radius, MovementGroupMember? self, MovementGroupMember? previous)
    {
        long minFrame = FrameCount - MovementGroupHistoryFrames;
        bool preview = self == null;
        Vector3d center = preview ? position : Vector3d.Zero;
        Fixed64 averageRadius = preview ? radius : Fixed64.Zero;
        int count = preview ? 1 : 0;
        if (!TryGetFormationMetrics(group, destination, minFrame, previous, ref center, ref averageRadius, ref count))
            return new(MovementGroupTravelMode.Individual, destination);

        var maxSpreadSq = UpdateFormationOffsets(group, destination, minFrame, center, previous, preview);
        if (preview)
            maxSpreadSq = FixedMath.Max(maxSpreadSq, (position - center).MagnitudeSquared);
        var allowedSpreadSq = averageRadius * averageRadius * (Fixed64)(count * 2);
        if (maxSpreadSq > allowedSpreadSq || (destination - center).MagnitudeSquared <= maxSpreadSq)
            return new(MovementGroupTravelMode.GroupIndividual, destination);

        return new(MovementGroupTravelMode.Formation, destination + (self?.FormationOffset ?? position - center));
    }

    internal void Remove(MovementGroupSession session)
    {
        if (session.GroupId < 0)
            return;

        if (_movementGroups.TryGetValue(session.GroupId, out MovementGroupState group))
        {
            if (group.Members.TryGetValue(session.GroupIndex, out MovementGroupMember member) && member.HasOccupantId)
                _movementGroupMemberships.Remove(member.OccupantId);

            group.Members.TryRemoveAt(session.GroupIndex);
            if (group.Members.Count == 0)
                _movementGroups.Remove(session.GroupId);
        }
        else if (session.HasOwnerId)
        {
            _movementGroupMemberships.Remove(session.OwnerId);
        }

        session.GroupIndex = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsNeighbor(
        MovementGroupSession session,
        Guid otherId,
        Vector3d requestedDestination,
        long currentFrame)
    {
        if (session.GroupId < 0 || !_movementGroupMemberships.TryGetValue(otherId, out MovementGroupMembership membership))
            return false;

        return membership.GroupId == session.GroupId
            && membership.RequestedDestination == requestedDestination
            && membership.LastSeenFrame >= currentFrame - MovementGroupHistoryFrames;
    }

    internal void Reset()
    {
        _movementGroups.Clear();
        _movementGroupMemberships.Clear();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private MovementGroupState GetOrCreateGroup(int groupId)
    {
        if (_movementGroups.TryGetValue(groupId, out MovementGroupState group))
            return group;

        group = new();
        _movementGroups[groupId] = group;
        return group;
    }

    private static MovementGroupMember GetOrCreateMember(
        MovementGroupSession session,
        MovementGroupState group,
        ref bool resetFormationOffset)
    {
        if (group.Members.TryGetValue(session.GroupIndex, out MovementGroupMember self))
            return self;

        self = new();
        session.GroupIndex = group.Members.Add(self);
        resetFormationOffset = true;
        return self;
    }

    private void UpdateMemberState(
        MovementGroupMember self,
        Vector3d requestedDestination,
        Vector3d position,
        Fixed64 radius,
        bool resetFormationOffset)
    {
        self.Position = position;
        self.Radius = radius;
        self.RequestedDestination = requestedDestination;
        self.LastSeenFrame = FrameCount;

        if (resetFormationOffset)
            self.HasFormationOffset = false;
    }

    private void UpdateMembership(
        MovementGroupSession session,
        MovementGroupMember self,
        Vector3d requestedDestination)
    {
        if (!session.HasOwnerId)
            return;

        if (self.HasOccupantId && self.OccupantId != session.OwnerId)
            _movementGroupMemberships.Remove(self.OccupantId);

        self.OccupantId = session.OwnerId;
        self.HasOccupantId = true;

        if (!_movementGroupMemberships.TryGetValue(session.OwnerId, out var membership))
        {
            membership = new MovementGroupMembership();
            _movementGroupMemberships.Add(session.OwnerId, membership);
        }

        membership.GroupId = session.GroupId;
        membership.RequestedDestination = requestedDestination;
        membership.LastSeenFrame = self.LastSeenFrame;
    }

    private bool TryGetFormationMetrics(
        MovementGroupState group,
        Vector3d requestedDestination,
        long minFrame,
        MovementGroupMember? previous,
        ref Vector3d groupCenter,
        ref Fixed64 averageRadius,
        ref int groupCount)
    {
        foreach (MovementGroupMember member in group.Members)
        {
            if (member == previous || !IsEligibleGroupMember(member, requestedDestination, minFrame))
                continue;

            groupCenter += member.Position;
            averageRadius += member.Radius;
            groupCount++;
        }

        if (groupCount < MinMovementGroupSize)
            return false;

        groupCenter /= groupCount;
        averageRadius = (averageRadius / groupCount) + _context.Settings.MovementGroupPadding;
        return true;
    }

    private static Fixed64 UpdateFormationOffsets(
        MovementGroupState group,
        Vector3d requestedDestination,
        long minFrame,
        Vector3d groupCenter,
        MovementGroupMember? previous,
        bool preview)
    {
        Fixed64 maxSpreadSq = Fixed64.Zero;

        foreach (MovementGroupMember member in group.Members)
        {
            if (member == previous || !IsEligibleGroupMember(member, requestedDestination, minFrame))
                continue;

            Vector3d formationOffset = member.Position - groupCenter;
            if (!member.HasFormationOffset && !preview)
            {
                member.FormationOffset = formationOffset;
                member.HasFormationOffset = true;
            }

            Fixed64 spreadSq = formationOffset.MagnitudeSquared;
            if (spreadSq > maxSpreadSq)
                maxSpreadSq = spreadSq;
        }

        return maxSpreadSq;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsEligibleGroupMember(MovementGroupMember member, Vector3d requestedDestination, long minFrame)
    {
        return member.LastSeenFrame >= minFrame
            && member.RequestedDestination == requestedDestination;
    }
}
