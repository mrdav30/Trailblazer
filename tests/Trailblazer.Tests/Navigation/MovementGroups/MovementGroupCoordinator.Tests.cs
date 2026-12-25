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
