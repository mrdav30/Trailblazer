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

    // Index every identified member, even when only its peers enable local forces.
    // Read the live slot so both decisions use the same destination and age.
    private SwiftDictionary<Guid, MovementGroupSession>? _membersByOwner;
    private long _scan;

    internal MovementGroupCoordinatorState(TrailblazerWorldContext context) => _context = context;

    private long FrameCount => _context.FrameCount;

    internal bool IsEmpty => _movementGroups.Count == 0;

    internal void CacheOwner(MovementGroupSession session, Guid ownerId)
    {
        if (session.OwnerId == ownerId)
            return;

        RemoveOwner(session);
        session.OwnerId = ownerId;
    }

    internal void Prewarm(
        MovementGroupSession session,
        Guid ownerId,
        Vector3d requestedDestination,
        Vector3d position,
        Fixed64 radius,
        string? destinationMapId = null,
        bool localOnly = false)
    {
        if (session.GroupId < 0)
            return;

        CacheOwner(session, ownerId);
        UpdateTarget(session, requestedDestination, position, radius, destinationMapId: destinationMapId, localOnly: localOnly);
    }

    internal MovementGroupTarget UpdateTarget(
        MovementGroupSession session,
        Vector3d requestedDestination,
        Vector3d position,
        Fixed64 radius,
        bool resetFormationOffset = false,
        string? destinationMapId = null,
        bool keepFormationGoal = false,
        bool localOnly = false)
    {
        if (session.GroupId < 0)
            return new(MovementGroupTravelMode.None, requestedDestination);

        MovementGroupState group = GetOrCreateGroup(session.GroupId);
        MovementGroupMember self = GetOrCreateMember(session, group);
        if (resetFormationOffset || self.RequestedDestination != requestedDestination || self.DestinationMapId != destinationMapId)
            self.ClearFormation();

        long previousFrame = self.LastSeenFrame;
        self.Position = position;
        self.Radius = radius;
        self.RequestedDestination = requestedDestination;
        self.DestinationMapId = destinationMapId;
        self.LastSeenFrame = FrameCount;
        if (session.HasOwnerId)
            (_membersByOwner ??= new())[session.OwnerId] = session;

        // A regional trek in either dimension can contribute to local steering without
        // displacing an exact-goal peer into a different formation cell.
        self.LocalOnly = localOnly;
        if (localOnly)
            return new(MovementGroupTravelMode.GroupIndividual, requestedDestination);

        // A planar actor keeps its chosen goal but still publishes its pose for peers.
        // While continuously present, it overlapped every current peer on one of
        // their last updates. That first overlap froze both offsets. After a gap
        // the returning actor may be the first to give a new peer its offset.
        if (keepFormationGoal && self.HasFormationOffset && previousFrame >= self.LastSeenFrame - MovementGroupHistoryFrames)
            return default;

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
        // Planar previews already use one coordinator per destination map.
        string? destinationMapId = self?.DestinationMapId;
        if (!TryGetFormationMetrics(group, destination, destinationMapId, minFrame, previous,
            ref center, ref averageRadius, ref count))
            return new(MovementGroupTravelMode.Individual, destination);

        var maxSpreadSq = UpdateFormationOffsets(group, destination, destinationMapId, minFrame, center, previous, preview);
        if (preview)
            maxSpreadSq = FixedMath.Max(maxSpreadSq, (position - center).MagnitudeSquared);
        var allowedSpreadSq = averageRadius * averageRadius * (Fixed64)(count * 2);
        // At the boundary the leading foot can already be on the shared goal. Keep
        // the frozen slots eligible there so a compact group can still fan out.
        if (maxSpreadSq > allowedSpreadSq || (destination - center).MagnitudeSquared < maxSpreadSq)
            return new(MovementGroupTravelMode.GroupIndividual, destination);

        return new(MovementGroupTravelMode.Formation, destination + (self?.FormationOffset ?? position - center));
    }

    internal void Remove(MovementGroupSession session)
    {
        if (session.GroupId < 0)
            return;

        if (_movementGroups.TryGetValue(session.GroupId, out MovementGroupState group))
        {
            // A surviving session's old slot may have been reused after world reset.
            if (TryGetMember(session, group, out var member))
            {
                group.Members.TryRemoveAt(session.GroupIndex);
                member.DestinationMapId = null;
            }
            if (group.Members.Count == 0)
                _movementGroups.Remove(session.GroupId);
        }
        RemoveOwner(session);
        if (session.Member != null)
            session.Member.ClearFormation();

        session.GroupIndex = -1;
    }

    private void RemoveOwner(MovementGroupSession session)
    {
        // After a reset, the same actor ID may already belong to a different session.
        if (session.HasOwnerId && _membersByOwner != null && _membersByOwner.TryGetValue(session.OwnerId, out var owner)
            && owner == session)
            _membersByOwner.Remove(session.OwnerId);
    }

    // Distinct GridForge tickets may refer to the very same group member.
    internal long BeginScan() => checked(++_scan);

    internal bool IsCurrentMember(
        MovementGroupSession session,
        Guid ownerId,
        Vector3d requestedDestination,
        long currentFrame,
        string? destinationMapId = null) =>
        FindNeighbor(session, ownerId, requestedDestination, currentFrame, destinationMapId) is { } member
        && member == session.Member;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal MovementGroupMember? FindNeighbor(MovementGroupSession session, Guid otherId,
        Vector3d requestedDestination, long currentFrame, string? destinationMapId = null) =>
        _membersByOwner != null && _membersByOwner.TryGetValue(otherId, out var peer)
            && peer.GroupId == session.GroupId
            && IsEligibleGroupMember(peer.Member!, requestedDestination, destinationMapId, currentFrame - MovementGroupHistoryFrames)
            ? peer.Member : null;

    internal void Reset()
    {
        _movementGroups.Clear();
        _membersByOwner?.Clear();
        _scan = 0;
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

    private static bool TryGetMember(MovementGroupSession session, MovementGroupState group,
        out MovementGroupMember member) =>
        group.Members.TryGetValue(session.GroupIndex, out member) && member == session.Member;

    private MovementGroupMember GetOrCreateMember(MovementGroupSession session, MovementGroupState group)
    {
        if (TryGetMember(session, group, out var self))
            return self;

        self = session.Member ??= new MovementGroupMember();
        // An unregistered member can carry a restored offset. A stale slot after reset cannot.
        if (session.GroupIndex >= 0)
            self.ClearFormation();
        self.LastScan = 0;
        session.GroupIndex = group.Members.Add(self);
        return self;
    }

    private bool TryGetFormationMetrics(
        MovementGroupState group,
        Vector3d requestedDestination,
        string? destinationMapId,
        long minFrame,
        MovementGroupMember? previous,
        ref Vector3d groupCenter,
        ref Fixed64 averageRadius,
        ref int groupCount)
    {
        foreach (MovementGroupMember member in group.Members)
        {
            if (member == previous || member.LocalOnly || !IsEligibleGroupMember(member, requestedDestination, destinationMapId, minFrame))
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
        string? destinationMapId,
        long minFrame,
        Vector3d groupCenter,
        MovementGroupMember? previous,
        bool preview)
    {
        Fixed64 maxSpreadSq = Fixed64.Zero;

        foreach (MovementGroupMember member in group.Members)
        {
            if (member == previous || member.LocalOnly || !IsEligibleGroupMember(member, requestedDestination, destinationMapId, minFrame))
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
    private static bool IsEligibleGroupMember(MovementGroupMember member, Vector3d requestedDestination,
        string? destinationMapId, long minFrame)
    {
        return member.LastSeenFrame >= minFrame
            && member.RequestedDestination == requestedDestination
            && member.DestinationMapId == destinationMapId;
    }
}
