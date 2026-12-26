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

        var spread = new FormationSpread(center, destination, averageRadius, count);
        Vector3d proposed = default;
        // No membership changes between scans. A preview contributes one
        // extra sample and can exclude a slot that is still in the group.
        bool allEligible = count - (preview ? 1 : 0) == group.Members.Count;
        if ((preview && (!Vector3d.TrySubtract(position, center, out proposed) || !spread.Contains(proposed)))
            || !UpdateFormationOffsets(group, destination, destinationMapId, minFrame, previous, preview, allEligible, in spread))
            return new(MovementGroupTravelMode.GroupIndividual, destination);

        return MovementGroupTarget.FromOffset(destination, self?.FormationOffset ?? proposed);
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
        var x = new FormationSum(groupCenter.X);
        var y = new FormationSum(groupCenter.Y);
        var z = new FormationSum(groupCenter.Z);
        var radii = new FormationSum(averageRadius);
        foreach (MovementGroupMember member in group.Members)
        {
            if (member == previous || member.LocalOnly || !IsEligibleGroupMember(member, requestedDestination, destinationMapId, minFrame))
                continue;

            x.Add(member.Position.X);
            y.Add(member.Position.Y);
            z.Add(member.Position.Z);
            radii.Add(member.Radius);
            groupCount++;
        }

        if (groupCount < MinMovementGroupSize)
            return false;

        groupCenter = new Vector3d(x.Mean(groupCount), y.Mean(groupCount), z.Mean(groupCount));
        averageRadius = radii.Mean(groupCount) + _context.Settings.MovementGroupPadding;
        return true;
    }

    // A group has at most int.MaxValue samples. Signed whole parts and
    // unsigned fractional parts each fit a long even when the sum cannot
    // fit a Fixed64. Accumulate both during the existing membership scan.
    private struct FormationSum
    {
        private long _whole;
        private long _fraction;

        internal FormationSum(Fixed64 initial)
        {
            this = default;
            Add(initial);
        }

        internal void Add(Fixed64 value)
        {
            _whole += value.m_rawValue >> FixedMath.SHIFT_AMOUNT_I;
            _fraction += value.m_rawValue & FixedMath.MAX_SHIFTED_AMOUNT_UI;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal readonly Fixed64 Mean(int count)
        {
            long whole = _whole + (_fraction >> FixedMath.SHIFT_AMOUNT_I);
            long fraction = _fraction & FixedMath.MAX_SHIFTED_AMOUNT_UI;
            if (whole is >= int.MinValue and <= int.MaxValue)
            {
                var total = Fixed64.FromRaw((whole << FixedMath.SHIFT_AMOUNT_I) | fraction);
                return count == 2 ? FixedMath.Midpoint(total, Fixed64.Zero) : total / count;
            }

            return WideMean(whole, fraction, count);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Fixed64 WideMean(long whole, long fraction, int count)
        {
            // Remove whole units of the mean. The remainder fits Fixed64
            // and the removed units cannot change a nearest-even raw tie.
            long units = Math.DivRem(whole, count, out long remainder);
            return (Fixed64)(int)units + Fixed64.FromRaw((remainder << FixedMath.SHIFT_AMOUNT_I) | fraction) / count;
        }
    }

    private static bool UpdateFormationOffsets(
        MovementGroupState group,
        Vector3d requestedDestination,
        string? destinationMapId,
        long minFrame,
        MovementGroupMember? previous,
        bool preview,
        bool allEligible,
        in FormationSpread spread)
    {
        bool fits = true;
        foreach (MovementGroupMember member in group.Members)
        {
            // A failed preview has nothing to freeze. Admission still needs
            // each new slot, but an existing offset must stay unchanged.
            if (!fits)
            {
                if (preview)
                    return false;
                if (member.HasFormationOffset)
                    continue;
            }

            if (!allEligible && (member == previous || member.LocalOnly
                || !IsEligibleGroupMember(member, requestedDestination, destinationMapId, minFrame)))
                continue;

            // Freeze every representable slot on first contact, even if the
            // group is too dispersed to use it during this frame.
            if (!Vector3d.TrySubtract(member.Position, spread.Center, out var offset))
            {
                fits = false;
                continue;
            }
            if (!member.HasFormationOffset && !preview)
            {
                member.FormationOffset = offset;
                member.HasFormationOffset = true;
            }
            fits = fits && spread.Contains(offset);
        }
        return fits;
    }

    private readonly struct FormationSpread
    {
        private enum Boundary { Spacing, GoalOffset, Both }

        internal readonly Vector3d Center;
        private readonly Vector3d _goalOrOffset;
        private readonly Fixed64 _radius;
        private readonly uint _scale;
        private readonly Boundary _boundary;

        internal FormationSpread(Vector3d center, Vector3d goal, Fixed64 radius, int count)
        {
            Center = center;
            _radius = radius;
            _scale = (uint)count * 2;

            // Choose the tighter limit once. If the goal offset cannot fit,
            // keep the original point and check both limits without clipping.
            if (Vector3d.TrySubtract(goal, center, out _goalOrOffset))
                _boundary = Vector3d.CompareMagnitudeSquared(_goalOrOffset, radius, _scale) < 0
                    ? Boundary.GoalOffset : Boundary.Spacing;
            else
            {
                _goalOrOffset = goal;
                _boundary = Boundary.Both;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Contains(Vector3d offset)
        {
            if (_boundary == Boundary.GoalOffset)
                return Vector3d.CompareMagnitudeSquared(offset, _goalOrOffset) <= 0;
            return Vector3d.CompareMagnitudeSquared(offset, _radius, _scale) <= 0
                && (_boundary != Boundary.Both || Vector3d.CompareDistanceSquared(Center, _goalOrOffset, Vector3d.Zero, offset) >= 0);
        }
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
