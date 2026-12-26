using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using Trailblazer.Navigation.MovementGroups;
using Xunit;

namespace Trailblazer.Tests.Navigation;

[Collection("PathingCollection")]
public sealed class MovementGroupCoordinatorTests : IDisposable
{
    private static readonly Guid FirstOwnerId = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid SecondOwnerId = new("10000000-0000-0000-0000-000000000002");

    public MovementGroupCoordinatorTests()
    {
        if (TestWorld.IsActive)
            TestWorld.Reset();
        else
            TestWorld.Setup();

        var config = new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8));
        TestWorld.World.TryAddGrid(config, out _);
        TestWorld.Context.Navigation.MovementGroups.Reset();
        TestWorld.Context.Reset();
    }

    public void Dispose()
    {
        TestWorld.Context.Navigation.MovementGroups.Reset();
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Prewarm_ShouldIgnoreUngroupedSessions()
    {
        var session = new MovementGroupSession();

        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            session,
            Guid.NewGuid(),
            new Vector3d(4, 0, 0),
            Vector3d.Zero,
            Fixed64.One);

        session.HasOwnerId.Should().BeFalse();
        session.GroupIndex.Should().Be(-1);
    }

    [Fact]
    public void UpdateTarget_ShouldLeaveUngroupedDestinationUnchanged()
    {
        var session = new MovementGroupSession();
        Vector3d destination = new(4, 0, 2);

        MovementGroupTarget target = TestWorld.Context.Navigation.MovementGroups.UpdateTarget(
            session,
            destination,
            Vector3d.Right,
            Fixed64.One);

        target.TravelMode.Should().Be(MovementGroupTravelMode.None);
        target.Destination.Should().Be(destination);
        session.GroupIndex.Should().Be(-1);
    }

    [Fact]
    public void UpdateTarget_ShouldRefreshMembershipWhenOwnerChanges()
    {
        TestWorld.Context.Simulate();

        var session = new MovementGroupSession { GroupId = 7 };
        var probe = new MovementGroupSession { GroupId = 7 };
        Guid initialOwner = Guid.NewGuid();
        Guid replacementOwner = Guid.NewGuid();
        Vector3d destination = new(5, 0, 0);

        TestWorld.Context.Navigation.MovementGroups.Prewarm(session, initialOwner, destination, Vector3d.Zero, Fixed64.One);
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(probe, initialOwner, destination, TestWorld.Context.FrameCount).Should().NotBeNull();

        TestWorld.Context.Navigation.MovementGroups.CacheOwner(session, replacementOwner);
        TestWorld.Context.Navigation.MovementGroups.UpdateTarget(session, destination, Vector3d.Right, Fixed64.One)
            .TravelMode.Should().Be(MovementGroupTravelMode.Individual);

        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(probe, initialOwner, destination, TestWorld.Context.FrameCount).Should().BeNull();
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(probe, replacementOwner, destination, TestWorld.Context.FrameCount).Should().NotBeNull();
    }

    [Fact]
    public void RejoiningALiveGroupReusesStorageButRecomputesTheOffset()
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var waiting = new MovementGroupSession { GroupId = 7 };
        var returning = new MovementGroupSession { GroupId = 7 };
        var goal = Vector3d.Right * 10;
        groups.Prewarm(waiting, FirstOwnerId, goal, Vector3d.Zero, Fixed64.One);
        groups.Prewarm(returning, SecondOwnerId, goal, Vector3d.Left, Fixed64.One);
        Assert.Equal(goal + Vector3d.Left * Fixed64.Half, Target(Vector3d.Left));

        Vector3d actual = default;
        void Rejoin()
        {
            groups.Remove(returning);
            returning.Reset();
            returning.GroupId = 7;
            groups.CacheOwner(returning, SecondOwnerId);
            actual = Target(Vector3d.Right);
        }

        Rejoin();
        Assert.Equal(goal + Vector3d.Right * Fixed64.Half, actual);
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(Rejoin));
        Assert.Equal(goal + Vector3d.Right * Fixed64.Half, actual);

        Vector3d Target(Vector3d position) =>
            groups.UpdateTarget(returning, goal, position, Fixed64.One).Destination;
    }

    [Fact]
    public void KeepingAPlanarGoalStillFreezesNewOffsetsAfterAGapAndPublishesMotion()
    {
        var context = TestWorld.Context;
        var groups = context.Navigation.GetPlanarMovementGroups(context, "map");
        var leader = new MovementGroupSession { GroupId = 7 };
        var peer = new MovementGroupSession { GroupId = 7 };
        var goal = Vector3d.Right * 10;
        groups.UpdateTarget(leader, goal, Vector3d.Zero, Fixed64.One);
        groups.UpdateTarget(peer, goal, Vector3d.Right, Fixed64.One);
        groups.Remove(peer);
        context.Simulate();
        context.LateSimulate();
        context.Simulate();

        // A newcomer joins alone at x=2. The leader's first refresh at x=0
        // must freeze the peer's +1 offset before the leader moves again.
        var newcomer = new MovementGroupSession { GroupId = 7 };
        var position = Vector3d.Right * 2;
        var alone = groups.UpdateTarget(newcomer, goal, position, Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.Individual, alone.TravelMode);
        groups.UpdateTarget(leader, goal, Vector3d.Zero, Fixed64.One, keepFormationGoal: true);
        context.LateSimulate();
        context.Simulate();
        groups.UpdateTarget(leader, goal, position, Fixed64.One, keepFormationGoal: true);
        var frozen = groups.UpdateTarget(newcomer, goal, position, Fixed64.One);
        Assert.Equal(goal + Vector3d.Right, frozen.Destination);

        // A fresh join sees the leader's latest x=2, even with a fixed goal.
        groups.Remove(newcomer);
        context.LateSimulate();
        context.Simulate();
        var joined = groups.UpdateTarget(peer, goal, Vector3d.Right * 4, Fixed64.One);
        Assert.Equal(goal + Vector3d.Right, joined.Destination);
    }

    [Fact]
    public void UpdateTarget_ShouldRefreshExistingMembershipWithoutAllocation()
    {
        var context = TestWorld.Context;
        var coordinator = context.Navigation.MovementGroups;
        var session = new MovementGroupSession { GroupId = 7 };
        var probe = new MovementGroupSession { GroupId = 7 };
        Vector3d originalDestination = new(5, 0, 0);
        Vector3d destination = originalDestination;
        coordinator.Prewarm(session, FirstOwnerId, destination, Vector3d.Zero, Fixed64.One);
        Action update = () => coordinator.UpdateTarget(session, destination, Vector3d.Zero, Fixed64.One);
        update();

        context.Simulate();
        context.Simulate();
        long frame = context.FrameCount;
        coordinator.FindNeighbor(probe, FirstOwnerId, originalDestination, frame).Should().BeNull();

        destination += Vector3d.Right;
        long allocated = AllocationTestUtility.MeasureAllocatedBytes(update);

        allocated.Should().Be(0);
        coordinator.FindNeighbor(probe, FirstOwnerId, destination, frame).Should().NotBeNull();
        coordinator.FindNeighbor(probe, FirstOwnerId, originalDestination, frame).Should().BeNull();
    }

    [Fact]
    public void UpdateTarget_ShouldReturnFormationForClusteredMembers()
    {
        TestWorld.Context.Simulate();

        var first = new MovementGroupSession { GroupId = 3 };
        var second = new MovementGroupSession { GroupId = 3 };
        Vector3d destination = new(10, 0, 0);

        TestWorld.Context.Navigation.MovementGroups.Prewarm(first, Guid.NewGuid(), destination, Vector3d.Zero, Fixed64.One);
        TestWorld.Context.Navigation.MovementGroups.Prewarm(second, Guid.NewGuid(), destination, new Vector3d(1, 0, 0), Fixed64.One);

        MovementGroupTarget target = TestWorld.Context.Navigation.MovementGroups.UpdateTarget(first, destination, Vector3d.Zero, Fixed64.One);

        target.TravelMode.Should().Be(MovementGroupTravelMode.Formation);
        target.Destination.Should().NotBe(destination);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1200000000)]
    [InlineData(-1200000000)]
    public void PreviewAndAdmissionKeepTranslatedSlots(int origin)
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var left = new MovementGroupSession { GroupId = 5 };
        var right = new MovementGroupSession { GroupId = 5 };
        var start = new Vector3d(origin, -origin, origin);
        var goal = start + Vector3d.Right * 10;
        var peer = start + Vector3d.Right * 2;
        groups.UpdateTarget(left, goal, start, Fixed64.One);
        var preview = groups.PreviewTarget(5, -1, goal, peer, Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.Formation, preview.TravelMode);
        Assert.Equal(goal + Vector3d.Right, preview.Destination);
        Assert.False(left.Member!.HasFormationOffset);
        var admitted = groups.UpdateTarget(right, goal, peer, Fixed64.One);
        Assert.Equal(preview, admitted);
        Assert.Equal(goal - Vector3d.Right, groups.UpdateTarget(left, goal, start, Fixed64.One).Destination);

        // Preview a replacement once, leaving the two existing slots untouched.
        var replacement = groups.PreviewTarget(5, right.GroupIndex, goal, start + Vector3d.Right, Fixed64.One);
        Assert.Equal(goal + Vector3d.Right * Fixed64.Half, replacement.Destination);
        Assert.Equal(admitted, groups.UpdateTarget(right, goal, start + Vector3d.Right, Fixed64.One));
    }

    [Theory]
    [InlineData(1, 2, 2)]
    [InlineData(2, 3, 2)]
    [InlineData(-2, -1, -2)]
    [InlineData(-3, -2, -2)]
    public void CenterRoundsTheAbsoluteMeanOnceToEven(int a, int b, int rounded)
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var first = new MovementGroupSession { GroupId = 5 };
        var second = new MovementGroupSession { GroupId = 5 };
        var origin = new Vector3d(1200000000, -1200000000, 0);
        var goal = origin + Vector3d.Forward * 10;
        var axis = new Vector3d(1, 1, 1);
        groups.UpdateTarget(first, goal, origin + axis * Fixed64.FromRaw(a), Fixed64.One);
        var target = groups.UpdateTarget(second, goal, origin + axis * Fixed64.FromRaw(b), Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.Formation, target.TravelMode);
        Assert.Equal(goal + axis * Fixed64.FromRaw(b - rounded), target.Destination);
        Assert.Equal(axis * Fixed64.FromRaw(a - rounded), first.Member!.FormationOffset);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void UnrepresentableSlotKeepsTheWholeSharedGoal(int direction)
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var first = new MovementGroupSession { GroupId = 5 };
        var second = new MovementGroupSession { GroupId = 5 };
        var step = new Vector3d(direction, 0, 1);
        var limit = direction > 0 ? Fixed64.MaxValue : Fixed64.MinValue;
        var edge = new Vector3d(limit, default, (Fixed64)10) - step;
        var goal = edge + Vector3d.Right * Fixed64.FromRaw(direction);
        groups.UpdateTarget(first, goal, -step, Fixed64.One);
        var preview = groups.PreviewTarget(5, -1, goal, step, Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.GroupIndividual, preview.TravelMode);
        Assert.Equal(goal, preview.Destination);
        Assert.Equal(preview, groups.UpdateTarget(second, goal, step, Fixed64.One));

        groups.UpdateTarget(first, edge, -step, Fixed64.One);
        var fits = groups.UpdateTarget(second, edge, step, Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.Formation, fits.TravelMode);
        Assert.Equal(edge + step, fits.Destination);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedSignsCancelBeforeTheJoiningSlotIsFrozen(bool reversed)
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var first = new MovementGroupSession { GroupId = 5 };
        var second = new MovementGroupSession { GroupId = 5 };
        var third = new MovementGroupSession { GroupId = 5 };
        var goal = Vector3d.Forward * 10;
        var far = new Vector3d(1800000000, 0, 0);
        groups.UpdateTarget(first, goal, reversed ? -far : far, Fixed64.One);
        groups.UpdateTarget(second, goal, far, Fixed64.One);
        var target = groups.UpdateTarget(third, goal, reversed ? far : -far, Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.GroupIndividual, target.TravelMode);
        // The last offset in the forward order cannot fit. Reordering the
        // peers must still yield the same center for the fourth actor.
        var last = new MovementGroupSession { GroupId = 5 };
        groups.UpdateTarget(last, goal, Vector3d.Zero, Fixed64.One);
        Assert.Equal(new Vector3d(-450000000, 0, 0), last.Member!.FormationOffset);
    }

    [Theory]
    [InlineData(30000, 100000, 0, false)]
    [InlineData(30000, 60001, 0, true)]
    [InlineData(30000, 60001, 1, false)]
    [InlineData(1, 3, 1, false)]
    public void SpacingIncludesTheBoundaryButRejectsEvenOneExtraSquaredRawUnit(
        int wholeRadius, int x, int rawZ, bool fits)
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var first = new MovementGroupSession { GroupId = 5 };
        var second = new MovementGroupSession { GroupId = 5 };
        var goal = Vector3d.Forward * 300000;
        var radius = (Fixed64)wholeRadius;
        var offset = new Vector3d((Fixed64)x, Fixed64.Zero, Fixed64.FromRaw(rawZ));
        groups.UpdateTarget(first, goal, -offset, radius);
        var preview = groups.PreviewTarget(5, -1, goal, offset, radius);
        Assert.False(first.Member!.HasFormationOffset);
        var admitted = groups.UpdateTarget(second, goal, offset, radius);

        Assert.Equal(preview, admitted);
        Assert.Equal(fits ? MovementGroupTravelMode.Formation : MovementGroupTravelMode.GroupIndividual, admitted.TravelMode);
        Assert.Equal(fits ? goal + offset : goal, admitted.Destination);
        Assert.Equal(-offset, first.Member.FormationOffset);
        Assert.Equal(offset, second.Member!.FormationOffset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DispersedPeersKeepTheirSlotsAndFreezeTheNewcomerOnlyOnAdmission(bool topDown)
    {
        var context = TestWorld.Context;
        var groups = topDown ? context.Navigation.GetPlanarMovementGroups(context, "map")
            : context.Navigation.MovementGroups;
        var left = new MovementGroupSession { GroupId = 5 };
        var right = new MovementGroupSession { GroupId = 5 };
        var newcomer = new MovementGroupSession { GroupId = 5 };
        var goal = Vector3d.Forward * 300000;
        var offset = Vector3d.Right * 100000;
        var radius = (Fixed64)30000;
        groups.UpdateTarget(left, goal, -offset, radius);
        groups.UpdateTarget(right, goal, offset, radius);

        // The newcomer fits, but the first peer disqualifies the group.
        var preview = groups.PreviewTarget(5, -1, goal, Vector3d.Right * 3, radius);
        Assert.Equal(MovementGroupTravelMode.GroupIndividual, preview.TravelMode);
        Assert.Equal(preview, groups.UpdateTarget(newcomer, goal, Vector3d.Right * 3, radius));
        Assert.Equal(-offset, left.Member!.FormationOffset);
        Assert.Equal(offset, right.Member!.FormationOffset);
        Assert.Equal(Vector3d.Right * 2, newcomer.Member!.FormationOffset);
    }

    [Theory]
    [InlineData(100000, 0)]
    [InlineData(1, 32768)]
    public void AThreeAxisOffsetExactlyAtTheSpacingLimitStillFits(int whole, int rawFraction)
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var goal = Vector3d.Forward * 300000;
        var padded = (Fixed64)whole + Fixed64.FromRaw(rawFraction);
        var offset = new Vector3d(padded * 2, padded, padded);
        // The squared distance is exactly six times the padded radius squared.
        // One case overflows Fixed64, the other loses a raw unit if rounded early.
        var radius = padded - Fixed64.Half;
        groups.UpdateTarget(new MovementGroupSession { GroupId = 5 }, goal, -offset, radius);
        groups.UpdateTarget(new MovementGroupSession { GroupId = 5 }, goal, Vector3d.Zero, radius);
        var third = new MovementGroupSession { GroupId = 5 };
        var preview = groups.PreviewTarget(5, -1, goal, offset, radius);
        Assert.Equal(MovementGroupTravelMode.Formation, preview.TravelMode);
        Assert.Equal(goal + offset, preview.Destination);
        Assert.Equal(preview, groups.UpdateTarget(third, goal, offset, radius));
    }

    [Fact]
    public void AGoalInsideALargeGroupDoesNotBecomeAnEdgeWhenDistancesSaturate()
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var left = new MovementGroupSession { GroupId = 5 };
        var right = new MovementGroupSession { GroupId = 5 };
        var offset = Vector3d.Right * 100000;
        var goal = Vector3d.Forward * 80000;
        var radius = (Fixed64)60000;
        groups.UpdateTarget(left, goal, -offset, radius);
        var preview = groups.PreviewTarget(5, -1, goal, offset, radius);
        Assert.Equal(MovementGroupTravelMode.GroupIndividual, preview.TravelMode);
        Assert.Equal(goal, preview.Destination);
        Assert.Equal(preview, groups.UpdateTarget(right, goal, offset, radius));
    }

    [Theory]
    [InlineData(1540000000, true)]
    [InlineData(1600000000, false)]
    public void GoalDistanceStillBoundsSpreadWhenTheDifferenceCannotFit(int component, bool fits)
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var center = new Vector3d(-1000000000, 0, 0);
        var goal = new Vector3d(1200000000, 0, 0);
        var offset = new Vector3d(0, component, component);
        var radius = (Fixed64)1200000000;
        // Both spreads exceed Fixed64.MaxValue and fit the spacing allowance.
        // Only the first fits the actual 2.2 billion units to the goal.
        groups.UpdateTarget(new MovementGroupSession { GroupId = 5 }, goal, center - offset, radius);
        var preview = groups.PreviewTarget(5, -1, goal, center + offset, radius);
        var target = groups.UpdateTarget(new MovementGroupSession { GroupId = 5 }, goal, center + offset, radius);
        Assert.Equal(preview, target);
        Assert.Equal(fits ? goal + offset : goal, target.Destination);
    }

    [Fact]
    public void OppositeExtremesCannotFreezeAClippedOffset()
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var first = new MovementGroupSession { GroupId = 5 };
        var second = new MovementGroupSession { GroupId = 5 };
        var far = new MovementGroupSession { GroupId = 5 };
        var left = new Vector3d(Fixed64.MinValue, default, default);
        var right = new Vector3d(Fixed64.MaxValue, default, default);
        var goal = left + Vector3d.Forward * 10;
        groups.UpdateTarget(first, goal, left, Fixed64.One);
        groups.UpdateTarget(second, goal, left, Fixed64.One);
        var preview = groups.PreviewTarget(5, -1, goal, right, Fixed64.One);
        var target = groups.UpdateTarget(far, goal, right, Fixed64.One);
        Assert.Equal(preview, target);
        Assert.Equal(MovementGroupTravelMode.GroupIndividual, target.TravelMode);
        Assert.False(far.Member!.HasFormationOffset);
        Assert.Equal(goal, groups.UpdateTarget(far, goal, left, Fixed64.One).Destination);
    }

    [Fact]
    public void FrozenOffsetsRemainEligibleAtTheEdgeOfACompactGroup()
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var left = new MovementGroupSession { GroupId = 5 };
        var right = new MovementGroupSession { GroupId = 5 };
        var goal = Vector3d.Right * (Fixed64)10;
        groups.UpdateTarget(left, goal, Vector3d.Zero, Fixed64.One);
        groups.UpdateTarget(right, goal, Vector3d.Right * 2, Fixed64.One);
        groups.UpdateTarget(left, goal, goal - Vector3d.Right, Fixed64.One);

        var onEdge = groups.UpdateTarget(right, goal, goal, Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.Formation, onEdge.TravelMode);
        Assert.Equal(goal + Vector3d.Right, onEdge.Destination);
        var inside = groups.UpdateTarget(right, goal, goal + Vector3d.Right, Fixed64.One);
        Assert.Equal(MovementGroupTravelMode.GroupIndividual, inside.TravelMode);
        Assert.Equal(goal, inside.Destination);
    }

    [Fact]
    public void UpdateTarget_ShouldFallbackToGroupIndividualWhenFormationSpreadIsTooLarge()
    {
        TestWorld.Context.Simulate();

        var first = new MovementGroupSession { GroupId = 4 };
        var second = new MovementGroupSession { GroupId = 4 };
        Vector3d destination = new(25, 0, 0);

        TestWorld.Context.Navigation.MovementGroups.Prewarm(first, Guid.NewGuid(), destination, Vector3d.Zero, Fixed64.One);
        TestWorld.Context.Navigation.MovementGroups.Prewarm(second, Guid.NewGuid(), destination, new Vector3d(20, 0, 0), Fixed64.One);

        MovementGroupTarget target = TestWorld.Context.Navigation.MovementGroups.UpdateTarget(first, destination, Vector3d.Zero, Fixed64.One);

        target.TravelMode.Should().Be(MovementGroupTravelMode.GroupIndividual);
        target.Destination.Should().Be(destination);
    }

    [Fact]
    public void UpdateTarget_ShouldUseExplicitWorldPaddingInsteadOfVoxelSize()
    {
        TrailblazerWorldContextSettings defaults = TrailblazerWorldContextSettings.Default;
        TestWorld.Setup(new TrailblazerWorldContextSettings(
            defaults.OperationLimits,
            defaults.MaintenanceBudget,
            defaults.GuideSampleBudget,
            movementGroupPadding: Fixed64.Zero,
            defaults.MaxIngressEntries,
            defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots,
            defaults.MaxActiveSnapshotBytes,
            defaults.MaxRetiredSnapshots,
            defaults.MaxRetiredSnapshotBytes,
            defaults.MaxPersistentGraphPages,
            defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots,
            defaults.NavigationAreaCount,
            defaults.MaxAreaPolicies,
            defaults.MaxAreaRulesPerPolicy,
            defaults.MaxAreaRules,
            defaults.MaxConcurrentSnapshotLeases,
            defaults.QueryLimits));

        var first = new MovementGroupSession { GroupId = 5 };
        var second = new MovementGroupSession { GroupId = 5 };
        Vector3d destination = new(25, 0, 0);

        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            first,
            Guid.NewGuid(),
            destination,
            Vector3d.Zero,
            Fixed64.One);
        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            second,
            Guid.NewGuid(),
            destination,
            new Vector3d(Fixed64.FromFraction(9, 2), Fixed64.Zero, Fixed64.Zero),
            Fixed64.One);

        MovementGroupTarget target = TestWorld.Context.Navigation.MovementGroups.UpdateTarget(
            first,
            destination,
            Vector3d.Zero,
            Fixed64.One);

        target.TravelMode.Should().Be(MovementGroupTravelMode.GroupIndividual);
    }

    [Fact]
    public void ChangingOwnerBeforePublicationDoesNotExposeEitherActor()
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var session = new MovementGroupSession { GroupId = 1 };
        groups.CacheOwner(session, FirstOwnerId);
        groups.CacheOwner(session, Guid.NewGuid());
        Assert.Null(groups.FindNeighbor(session, FirstOwnerId, default, TestWorld.Context.FrameCount));
        Assert.Null(groups.FindNeighbor(session, session.OwnerId, default, TestWorld.Context.FrameCount));
        groups.Remove(session);
        Assert.True(groups.IsEmpty);
    }

    [Fact]
    public void RemovingRetiredSessionKeepsReplacementWithSameIdAndSlot()
    {
        var context = TestWorld.Context;
        var groups = context.Navigation.MovementGroups;
        var retired = new MovementGroupSession { GroupId = 6 };
        var replacement = new MovementGroupSession { GroupId = 6 };
        Vector3d destination = new(3, 0, 0);
        groups.Prewarm(retired, FirstOwnerId, destination, Vector3d.Zero, Fixed64.One);
        context.Reset();
        groups.Prewarm(replacement, FirstOwnerId, destination, Vector3d.Right, Fixed64.One);
        Assert.Equal(retired.GroupIndex, replacement.GroupIndex);
        Assert.False(groups.IsCurrentMember(retired, FirstOwnerId, destination, context.FrameCount));
        Assert.True(groups.IsCurrentMember(replacement, FirstOwnerId, destination, context.FrameCount));

        groups.Remove(retired);

        Assert.NotNull(groups.FindNeighbor(replacement, FirstOwnerId, destination, context.FrameCount));
        groups.Remove(replacement);
        Assert.True(groups.IsEmpty);
    }

    [Fact]
    public void ChangingOnlyTheDestinationMapRebuildsFormationAgainstTheNewPeers()
    {
        var groups = TestWorld.Context.Navigation.MovementGroups;
        var walker = new MovementGroupSession { GroupId = 3 };
        var west = new MovementGroupSession { GroupId = 3 };
        var east = new MovementGroupSession { GroupId = 3 };
        var goal = Vector3d.Right * 10;
        groups.UpdateTarget(west, goal, Vector3d.Left, Fixed64.One, destinationMapId: "west");
        groups.UpdateTarget(east, goal, Vector3d.Right, Fixed64.One, destinationMapId: "east");

        Assert.Equal(goal, Target(null));
        Assert.Equal(goal + Vector3d.Right * Fixed64.Half, Target("west"));
        Assert.Equal(goal + Vector3d.Left * Fixed64.Half, Target("east"));

        Vector3d Target(string? map) => groups.UpdateTarget(
            walker, goal, Vector3d.Zero, Fixed64.One, destinationMapId: map).Destination;
    }

    [Fact]
    public void Remove_ShouldDropMembershipWhenSessionPointsAtMissingGroup()
    {
        TestWorld.Context.Simulate();

        var session = new MovementGroupSession { GroupId = 6 };
        var probe = new MovementGroupSession { GroupId = 6 };
        Guid ownerId = Guid.NewGuid();
        Vector3d destination = new(3, 0, 0);

        TestWorld.Context.Navigation.MovementGroups.Prewarm(session, ownerId, destination, Vector3d.Zero, Fixed64.One);
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(probe, ownerId, destination, TestWorld.Context.FrameCount).Should().NotBeNull();

        TestWorld.Context.Navigation.MovementGroups.Reset();
        TestWorld.Context.Navigation.MovementGroups.Remove(session);

        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(probe, ownerId, destination, TestWorld.Context.FrameCount).Should().BeNull();
        session.GroupIndex.Should().Be(-1);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(2147483646L)]
    [InlineData(4294967294L)]
    public void IsNeighbor_ShouldRequireMatchingGroupDestinationAndFreshFrame(long initialFrame)
    {
        TimingTestUtility.SetTime(TestWorld.Context, initialFrame);
        TestWorld.Context.Simulate();

        var member = new MovementGroupSession { GroupId = 12 };
        Guid ownerId = FirstOwnerId;
        Vector3d destination = new(8, 0, 0);
        long frame = TestWorld.Context.FrameCount;
        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            member,
            ownerId,
            destination,
            Vector3d.Zero,
            Fixed64.One);

        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                new MovementGroupSession { GroupId = 13 },
                ownerId,
                destination,
                frame)
            .Should().BeNull();
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                new MovementGroupSession { GroupId = 12 },
                ownerId,
                destination + Vector3d.Right,
                frame)
            .Should().BeNull();
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                new MovementGroupSession { GroupId = 12 },
                ownerId,
                destination,
                frame + 2)
            .Should().BeNull();

        TestWorld.Context.Simulate();
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
            member, ownerId, destination, TestWorld.Context.FrameCount).Should().NotBeNull();
        TestWorld.Context.Simulate();
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
            member, ownerId, destination, TestWorld.Context.FrameCount).Should().BeNull();
        TestWorld.Context.Reset();
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
            member, ownerId, destination, TestWorld.Context.FrameCount).Should().BeNull();
    }

    [Fact]
    public void Remove_ShouldRemainIdempotentWhileOtherGroupMembersRemain()
    {
        TestWorld.Context.Simulate();

        var first = new MovementGroupSession { GroupId = 14 };
        var second = new MovementGroupSession { GroupId = 14 };
        Guid firstOwner = FirstOwnerId;
        Guid secondOwner = SecondOwnerId;
        Vector3d destination = new(6, 0, 0);
        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            first,
            firstOwner,
            destination,
            Vector3d.Zero,
            Fixed64.One);
        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            second,
            secondOwner,
            destination,
            Vector3d.Right,
            Fixed64.One);

        TestWorld.Context.Navigation.MovementGroups.Remove(first);
        TestWorld.Context.Navigation.MovementGroups.Remove(first);

        var probe = new MovementGroupSession { GroupId = 14 };
        first.GroupIndex.Should().Be(-1);
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                probe,
                firstOwner,
                destination,
                TestWorld.Context.FrameCount)
            .Should().BeNull();
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                probe,
                secondOwner,
                destination,
                TestWorld.Context.FrameCount)
            .Should().NotBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdateTarget_ShouldExcludeMembersWithDifferentDestinationOrStaleFrame(bool makeStale)
    {
        TestWorld.Context.Simulate();

        var first = new MovementGroupSession { GroupId = 15 };
        var second = new MovementGroupSession { GroupId = 15 };
        Vector3d destination = new(10, 0, 0);
        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            first,
            FirstOwnerId,
            destination,
            Vector3d.Zero,
            Fixed64.One);
        TestWorld.Context.Navigation.MovementGroups.Prewarm(
            second,
            SecondOwnerId,
            destination,
            Vector3d.Right,
            Fixed64.One);

        if (makeStale)
        {
            TestWorld.Context.Simulate();
            TestWorld.Context.Simulate();
        }
        else
        {
            TestWorld.Context.Navigation.MovementGroups.UpdateTarget(
                second,
                destination + Vector3d.Right,
                Vector3d.Right,
                Fixed64.One);
        }

        MovementGroupTarget target = TestWorld.Context.Navigation.MovementGroups.UpdateTarget(
            first,
            destination,
            Vector3d.Zero,
            Fixed64.One);

        target.TravelMode.Should().Be(MovementGroupTravelMode.Individual);
        target.Destination.Should().Be(destination);
    }
}
