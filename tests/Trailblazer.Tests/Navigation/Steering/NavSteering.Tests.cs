using System;
using FixedMathSharp;
using FixedMathSharp.Assertions;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using SwiftCollections;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

[Collection("PathingCollection")]
public class NavSteeringTests : IDisposable
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeparationPreservesBothRoundedProductsAndMixedHeights(bool elevatedFirst)
    {
        var forces = new LocalSteering(Vector3d.Zero);
        var flat = new Vector3d(Fixed64.FromFraction(9, 8), Fixed64.Zero, Fixed64.FromFraction(3, 2));
        var elevated = new Vector3d(flat.X, flat.Z, Fixed64.Zero);
        Add(elevatedFirst ? elevated : flat);
        Add(elevatedFirst ? flat : elevated);

        // Both distances are 15/8. Folding the reciprocal into the falloff
        // before multiplying by the offset changes the last raw bit.
        var expected = new Vector3d(Fixed64.FromRaw(-2_576_980_378L),
            Fixed64.FromRaw(-1_717_986_919L), Fixed64.FromRaw(-1_717_986_919L));
        Assert.Equal(expected, forces.Force(Vector3d.Zero, new GroupBehaviorWeights { Separation = Fixed64.One }));

        void Add(Vector3d offset)
        {
            var range = Fixed64.FromFraction(15, 4);
            forces.Add(offset, offset, offset.MagnitudeSquared, default, range, Fixed64.One / range);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CohesionKeepsNearbyPeersInFrontAtLargeWorldCoordinates(bool reverse)
    {
        var observer = new Vector3d(1_200_000_000, 1_200_000_000, 0);
        var forces = new LocalSteering(observer);
        Add(reverse ? 2 : 1);
        Add(reverse ? 1 : 2);
        Assert.Equal(Vector3d.Right, forces.Force(observer, new GroupBehaviorWeights { Cohesion = Fixed64.One }));

        void Add(int units)
        {
            var offset = Vector3d.Right * (Fixed64)units;
            forces.Add(observer + offset, offset, offset.MagnitudeSquared, default, Fixed64.Two, Fixed64.Half);
        }
    }

    public NavSteeringTests()
    {
        if (TestWorld.IsActive)
            TestWorld.Reset();

        TestWorld.Setup();

        var config = new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8));
        TestWorld.World.TryAddGrid(config, out _);
    }

    public void Dispose()
    {
        TestWorld.Reset();

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void GetHeading_ShouldArrive_WhenMovementIsRequestedWithoutAValidCurrentRequest()
    {
        var agent = new MockSteerAgent(Vector3d.Zero);
        var steer = new TestableNavSteering();
        steer.ForceMissingRequestState(new Vector3d(2, 0, 0));

        Vector3d heading = steer.Simulate(agent, out _);

        heading.Should().Be(Vector3d.Zero);
        steer.ShouldMove.Should().BeFalse();
        steer.IsAtDestination.Should().BeTrue();
        steer.CurrentQuery.Should().BeNull();
    }

    [Fact]
    public void GetHeading_ShouldHoldRequestedStateWhileMovementIsDisabled()
    {
        var agent = new MockSteerAgent(Vector3d.Zero) { Velocity = Vector3d.Right };
        var steer = new TestableNavSteering { CanMove = false };
        steer.ForceMissingRequestState(new Vector3d(2, 0, 0));
        bool arrived = false;
        steer.Events.OnArrive += () => arrived = true;

        Vector3d heading = steer.Simulate(agent, out NavigationTransitionInstruction? pending);

        heading.Should().Be(Vector3d.Zero);
        pending.Should().BeNull();
        steer.ShouldMove.Should().BeTrue();
        steer.IsAtDestination.Should().BeFalse();
        arrived.Should().BeFalse();
    }

    [Fact]
    public void GetHeading_ShouldStopWhenCustomPathValidationRejectsTheRequest()
    {
        var agent = new MockSteerAgent(Vector3d.Zero);
        var steer = new SequencedPathValidationNavSteering(false);
        steer.ApplyPathQuery(CreateSurfaceQuery());

        Vector3d heading = steer.Simulate(agent, out NavigationTransitionInstruction? pending);

        heading.Should().Be(Vector3d.Zero);
        pending.Should().BeNull();
        steer.ShouldMove.Should().BeFalse();
        steer.IsAtDestination.Should().BeFalse();
        steer.CurrentQuery.Should().BeNull();
    }

    [Fact]
    public void GetHeading_ShouldHonorCustomValidationThatEndsTheSession()
    {
        var agent = new MockSteerAgent(Vector3d.Zero);
        var steer = new SessionEndingPathValidationNavSteering();
        steer.ApplyPathQuery(CreateSurfaceQuery());

        Action resolveHeading = () => steer.Simulate(agent, out _);

        resolveHeading.Should().NotThrow();
        steer.ShouldMove.Should().BeFalse();
        steer.IsAtDestination.Should().BeTrue();
        steer.CurrentQuery.Should().BeNull();
    }

    [Fact]
    public void FindTargetDirection_ShouldKeepZeroHeadingUnchanged()
    {
        var steer = new TestableNavSteering();
        Vector3d position = new(3, 0, 4);
        steer.ForceDirectDestination(position);

        steer.InvokeFindTargetDirection(position).Should().Be(Vector3d.Zero);
    }

    [Fact]
    public void FindTargetDirection_ShouldNormalizeNonZeroHeadingAndPreserveDistance()
    {
        var steer = new TestableNavSteering();
        steer.ForceDirectDestination(new Vector3d(3, 0, 4));

        Vector3d heading = steer.InvokeFindTargetDirection(Vector3d.Zero);

        heading.Magnitude.Should().BeApproximately(Fixed64.One, Fixed64.FromRaw(8));
        heading.X.Should().Be(Fixed64.FromFraction(3, 5));
        heading.Z.Should().Be(Fixed64.FromFraction(4, 5));
        steer.DistanceToTarget.Should().Be((Fixed64)5);
    }

    [Fact]
    public void NavSteering_Should_Apply_CombinedSteering()
    {
        var agent = new MockSteerAgent(new Vector3d(0, 0, 0)) { Velocity = new Vector3d(1, 0, 0) };
        var neighbor = new MockSteerAgent(new Vector3d(1, 0, 0)) { Velocity = new Vector3d(1, 0, 0) };

        TestWorld.World.TryGetGrid(new Vector3d(1, 0, 0), out VoxelGrid? grid);
        grid!.TryAddVoxelOccupant(neighbor);

        var steer = new NavSteering(TestWorld.Context);

        var force = steer.ComputeCombinedSteering(
            agent.Position,
            agent.Velocity,
            Fixed64.One,
            agent.Size,
            agent.GlobalId);
        force.Should().NotBe(Vector3d.Zero);

        grid!.TryRemoveVoxelOccupant(neighbor);
    }

    [Fact]
    public void ComputeCombinedSteering_Should_ReturnZero_When_NoNeighbors()
    {
        // Arrange
        var agent = new MockSteerAgent(new Vector3d(0, 0, 0))
        {
            Velocity = Vector3d.Zero,      // irrelevant here
            Size = Fixed64.One
        };
        var steer = new NavSteering(TestWorld.Context);

        // Act
        var result = steer.ComputeCombinedSteering(
            agent.Position,
            agent.Velocity,
            Fixed64.One,
            agent.Size,
            agent.GlobalId);

        // Assert
        result.Should().Be(Vector3d.Zero);
    }

    [Fact]
    public void ComputeCombinedSteering_Should_ReturnZero_When_SpeedIsZero()
    {
        // Arrange
        var agent = new MockSteerAgent(new Vector3d(0, 0, 0))
        {
            Velocity = new Vector3d(1, 0, 0),
            Size = Fixed64.One
        };
        var steer = new NavSteering(TestWorld.Context);

        // even if there’s a neighbor in range…
        var neighbor = new MockSteerAgent(new Vector3d(1, 0, 0))
        {
            Velocity = new Vector3d(1, 0, 0),
            Size = Fixed64.One
        };
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid);
        grid!.TryAddVoxelOccupant(neighbor);

        // Act
        var result = steer.ComputeCombinedSteering(
            agent.Position,
            agent.Velocity,
            Fixed64.Zero,
            agent.Size,
            agent.GlobalId);

        // Assert
        result.Should().Be(Vector3d.Zero);

        // Cleanup
        grid!.TryRemoveVoxelOccupant(neighbor);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, -1)]
    public void ComputeCombinedSteering_ShouldApplyExactSeparationForRegisteredGroupNeighbors(
        int groupFactor,
        int expectedHalfUnits)
    {
        var owner = new MockSteerAgent(Vector3d.Zero)
        {
            Velocity = Vector3d.Right,
            Size = (Fixed64)2
        };
        var neighbor = new MockSteerAgent(Vector3d.Right)
        {
            Velocity = Vector3d.Right
        };
        var secondNeighbor = new MockSteerAgent(Vector3d.Forward)
        {
            Velocity = Vector3d.Forward
        };
        PathQuery query = new(
            new NavigationEndpoint(Vector3d.Zero),
            new NavigationEndpoint(new Vector3d(4, 0, 0)),
            PathTestFactory.DefaultNavigationProfile,
            new NavigationAreaPolicyKey("group-steering", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1),
            allowTransitions: false);
        var ownerSteering = new NavSteering(TestWorld.Context)
        {
            GroupFactor = (Fixed64)groupFactor,
            AvoidFactor = Fixed64.Zero,
            BehaviorWeights = new GroupBehaviorWeights { Separation = Fixed64.One }
        };
        var neighborSteering = new NavSteering(TestWorld.Context);
        var secondNeighborSteering = new NavSteering(TestWorld.Context);
        ownerSteering.ApplyPathQuery(query, groupId: 7);
        neighborSteering.ApplyPathQuery(query, groupId: 7);
        secondNeighborSteering.ApplyPathQuery(query, groupId: 7);
        ownerSteering.PrewarmMovementGroup(owner);
        neighborSteering.PrewarmMovementGroup(neighbor);
        secondNeighborSteering.PrewarmMovementGroup(secondNeighbor);
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();
        grid!.TryAddVoxelOccupant(secondNeighbor).Should().BeTrue();
        var overlay = new GridRegistrationDefinition(
            new GridConfiguration(neighbor.Position, neighbor.Position), "steering-overlay", 1);
        TestWorld.World.TryRegisterGrid(overlay, out ushort overlaySlot).Should().BeTrue();

        Vector3d force = ownerSteering.ComputeCombinedSteering(
            owner.Position,
            owner.Velocity,
            Fixed64.One,
            owner.Radius,
            owner.GlobalId);

        Fixed64 expectedComponent = Fixed64.FromFraction(expectedHalfUnits, 2);
        force.Should().Be(new Vector3d(expectedComponent, Fixed64.Zero, expectedComponent));

        grid!.TryRemoveVoxelOccupant(neighbor).Should().BeTrue();
        grid!.TryRemoveVoxelOccupant(secondNeighbor).Should().BeTrue();
        TestWorld.World.TryRemoveGrid(overlaySlot).Should().BeTrue();
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldKeepAvoidanceWhenGroupFactorIsZero()
    {
        var owner = new MockSteerAgent(Vector3d.Zero)
        {
            Velocity = Vector3d.Right
        };
        var neighbor = new MockSteerAgent(Vector3d.Right)
        {
            Velocity = Vector3d.Right
        };
        PathQuery query = CreateSurfaceQuery();
        var ownerSteering = new NavSteering(TestWorld.Context)
        {
            GroupFactor = Fixed64.Zero,
            BehaviorWeights = new GroupBehaviorWeights
            {
                Separation = Fixed64.One,
                Alignment = Fixed64.One,
                Cohesion = Fixed64.One,
                Avoidance = Fixed64.One
            }
        };
        var neighborSteering = new NavSteering(TestWorld.Context);
        ownerSteering.ApplyPathQuery(query, groupId: 7);
        neighborSteering.ApplyPathQuery(query, groupId: 7);
        ownerSteering.PrewarmMovementGroup(owner);
        neighborSteering.PrewarmMovementGroup(neighbor);
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();

        Vector3d force = ownerSteering.ComputeCombinedSteering(
            owner.Position,
            owner.Velocity,
            Fixed64.One,
            owner.Radius,
            owner.GlobalId);

        force.Should().Be(Vector3d.Forward,
            "zero grouping range must suppress grouping without disabling avoidance");
        grid!.TryRemoveVoxelOccupant(neighbor).Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(0)] // A one-raw-unit forward component rounds away next to the dodge.
    public void GetHeading_ShouldPreserveFullPathIntentWhenGroupForcesOpposeIt(
        int halfUnits)
    {
        var owner = new MockSteerAgent(Vector3d.Zero)
        {
            Velocity = Vector3d.Left
        };
        var neighbor = new MockSteerAgent(Vector3d.Right * (Fixed64)2)
        {
            Velocity = Vector3d.Zero
        };
        PathQuery query = CreateSurfaceQuery();
        Fixed64 cohesion = halfUnits == 0 ? Fixed64.One - Fixed64.MinIncrement : Fixed64.FromFraction(halfUnits, 2);
        var ownerSteering = new FallbackNavSteering(Vector3d.Left)
        {
            BehaviorWeights = new GroupBehaviorWeights
            {
                Cohesion = cohesion,
                Avoidance = halfUnits == 0 ? (Fixed64)16 : Fixed64.Zero
            }
        };
        var neighborSteering = new NavSteering(TestWorld.Context);
        ownerSteering.AvoidFactor = (Fixed64)10;
        ownerSteering.ApplyPathQuery(query, groupId: 7);
        neighborSteering.ApplyPathQuery(query, groupId: 7);
        ownerSteering.PrewarmMovementGroup(owner);
        neighborSteering.PrewarmMovementGroup(neighbor);
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();

        Vector3d combined = ownerSteering.ComputeCombinedSteering(
            owner.Position,
            owner.Velocity,
            Fixed64.One,
            owner.Radius,
            owner.GlobalId);
        Vector3d heading = ownerSteering.Simulate(owner, out _);

        if (halfUnits == 0)
            Assert.True(combined.Z.Abs() > Fixed64.Two);
        combined.X.Should().Be(cohesion,
            "the regression requires group forces to oppose the selected path heading");
        heading.Should().Be(Vector3d.Left,
            "local group shaping must not reduce or erase a valid navigation direction's throttle");
        grid!.TryRemoveVoxelOccupant(neighbor).Should().BeTrue();
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldIgnoreNonPhysicalSteeringOccupants()
    {
        var owner = new MockSteerAgent(Vector3d.Zero)
        {
            Velocity = Vector3d.Right
        };
        var neighbor = new Neighbor(Vector3d.Right, Fixed64.Zero);
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();
        var steer = new NavSteering(TestWorld.Context);

        Vector3d force = steer.ComputeCombinedSteering(
            owner.Position,
            owner.Velocity,
            Fixed64.One,
            owner.Radius,
            owner.GlobalId);

        force.Should().Be(Vector3d.Zero);
        grid!.TryRemoveVoxelOccupant(neighbor).Should().BeTrue();
    }

    [Fact]
    public void IdleGroupNumberDoesNotMatchAPeerTravelingToTheOrigin()
    {
        var owner = new MockSteerAgent(Vector3d.Right) { Size = Fixed64.One };
        var peer = new MockSteerAgent(owner.Position + Vector3d.Right)
        {
            Size = Fixed64.One,
            Velocity = Vector3d.Forward
        };
        var steering = new NavSteering(TestWorld.Context)
        {
            GroupFactor = (Fixed64)4,
            AvoidFactor = (Fixed64)3,
            BehaviorWeights = new GroupBehaviorWeights { Alignment = Fixed64.One }
        };
        var other = new NavSteering(TestWorld.Context);
        Assert.True(TestWorld.World.TryGetGrid(owner.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(peer));
        steering.AddToMovementGroup(7);
        other.ApplyGuidedTrekRequest(ToOrigin(peer), peer, TraversalMedium.Solid, groupId: 7);
        other.PrewarmMovementGroup(peer);
        Assert.Equal(Vector3d.Zero, Sample());
        steering.BehaviorWeights = new GroupBehaviorWeights { Avoidance = Fixed64.One };
        Assert.Equal(Vector3d.Forward, Sample());

        steering.BehaviorWeights = new GroupBehaviorWeights { Alignment = Fixed64.One };
        steering.ApplyGuidedTrekRequest(ToOrigin(owner), owner, TraversalMedium.Solid, groupId: 7);
        steering.PrewarmMovementGroup(owner);
        Assert.Equal(Vector3d.Forward, Sample());
        Assert.False(steering.HasNavigationGuidance);
        steering.StopMove();
        other.StopMove();

        Vector3d Sample() => steering.ComputeCombinedSteering(
            owner.Position, Vector3d.Right, Fixed64.One, owner.Radius, owner.GlobalId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GroupForcesRequireTwoCurrentActorsRegardlessOfPrewarmOrder(bool ownerFirst)
    {
        var world = TestWorld.Context;
        var owner = new MockSteerAgent(Vector3d.Right) { Size = Fixed64.One };
        var peer = new MockSteerAgent(Vector3d.Right * 2) { Size = Fixed64.One };
        Assert.True(TestWorld.World.TryGetGrid(owner.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(peer));
        var steering = new NavSteering(world)
        {
            BehaviorWeights = new GroupBehaviorWeights { Cohesion = Fixed64.One }
        };
        var other = new NavSteering(world);
        steering.ApplyGuidedTrekRequest(ToOrigin(owner), owner, TraversalMedium.Solid, groupId: 7);
        other.ApplyGuidedTrekRequest(ToOrigin(peer), peer, TraversalMedium.Solid, groupId: 7);
        if (ownerFirst)
            steering.PrewarmMovementGroup(owner);
        else
            other.PrewarmMovementGroup(peer);
        Assert.Equal(Vector3d.Zero, Sample(owner.GlobalId));

        steering.PrewarmMovementGroup(owner);
        other.PrewarmMovementGroup(peer);
        Assert.Equal(Vector3d.Right, Sample(owner.GlobalId));
        Assert.Equal(Vector3d.Zero, Sample(Guid.NewGuid()));
        world.Simulate();
        Assert.Equal(Vector3d.Right, Sample(owner.GlobalId));
        world.LateSimulate();
        world.Simulate();
        other.PrewarmMovementGroup(peer);
        Assert.Equal(Vector3d.Zero, Sample(owner.GlobalId));
        steering.BehaviorWeights = new GroupBehaviorWeights { Avoidance = Fixed64.One };
        Assert.Equal(Vector3d.Forward, Sample(owner.GlobalId));
        steering.PrewarmMovementGroup(owner);
        steering.BehaviorWeights = new GroupBehaviorWeights { Cohesion = Fixed64.One };
        Assert.Equal(Vector3d.Right, Sample(owner.GlobalId));
        world.LateSimulate();
        steering.StopMove();
        other.StopMove();

        Vector3d Sample(Guid id) => steering.ComputeCombinedSteering(
            owner.Position, Vector3d.Right, Fixed64.One, owner.Radius, id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("West")]
    public void GroupForcesMatchTheExactDestinationMapEvenAtTheSamePosition(string? peerMap)
    {
        var owner = new MockSteerAgent(Vector3d.Right) { Size = Fixed64.One };
        var peer = new MockSteerAgent(Vector3d.Right * 2) { Size = Fixed64.One };
        Assert.True(TestWorld.World.TryGetGrid(owner.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(peer));
        var steering = new NavSteering(TestWorld.Context)
        {
            BehaviorWeights = new GroupBehaviorWeights { Cohesion = Fixed64.One }
        };
        var other = new NavSteering(TestWorld.Context);
        steering.ApplyGuidedTrekRequest(ToOrigin(owner, "west"), owner, TraversalMedium.Solid, groupId: 7);
        steering.PrewarmMovementGroup(owner);
        other.ApplyGuidedTrekRequest(ToOrigin(peer, peerMap), peer, TraversalMedium.Solid, groupId: 7);
        other.PrewarmMovementGroup(peer);
        Assert.Equal(Vector3d.Zero, Sample());

        other.ApplyGuidedTrekRequest(ToOrigin(peer, "west"), peer, TraversalMedium.Solid, groupId: 7);
        Assert.Equal(Vector3d.Right, Sample());
        steering.StopMove();
        other.StopMove();

        Vector3d Sample() => steering.ComputeCombinedSteering(
            owner.Position, Vector3d.Right, Fixed64.One, owner.Radius, owner.GlobalId);
    }

    private static PathQuery ToOrigin(MockSteerAgent actor, string? map = null)
    {
        var query = CreateSurfaceQuery();
        return new PathQuery(
            new NavigationEndpoint(actor.Position - Vector3d.Up * actor.BodyShape.RootToFootOffsetY),
            new NavigationEndpoint(Vector3d.Zero, map), actor.NavigationProfile, query.AreaPolicy,
            query.Traversal, query.Algorithm, query.Budget, allowTransitions: false);
    }

    [Fact]
    public void AlignmentUsesOnlyRegisteredNeighborBodiesAndTheirCommittedVelocity()
    {
        var owner = new MockSteerAgent();
        var peer = new MockSteerAgent(Vector3d.Right) { Velocity = Vector3d.Left };
        var steering = new NavSteering(TestWorld.Context)
        {
            GroupFactor = (Fixed64)4,
            BehaviorWeights = new GroupBehaviorWeights { Alignment = Fixed64.One }
        };
        var peerSteering = new NavSteering(TestWorld.Context);
        var query = CreateSurfaceQuery();
        steering.ApplyPathQuery(query, groupId: 7);
        peerSteering.ApplyPathQuery(query, groupId: 7);
        steering.PrewarmMovementGroup(owner);
        peerSteering.PrewarmMovementGroup(peer);

        // The route and the registered body can belong to different host objects.
        var body = new Neighbor(peer.Position, peer.Radius) { GlobalId = peer.GlobalId, Velocity = Vector3d.Forward };
        var scenery = new NonSteeringOccupant(Vector3d.Right * Fixed64.Half);
        Assert.True(TestWorld.World.TryGetGrid(owner.Position, out var grid));
        Assert.NotNull(grid);
        Assert.True(grid.TryAddVoxelOccupant(scenery));
        Assert.Equal(Vector3d.Zero, Align(owner.GlobalId));
        Assert.True(grid.TryAddVoxelOccupant(body));
        Assert.Equal(Vector3d.Forward, Align(owner.GlobalId));
        Assert.Equal(Vector3d.Zero, Align(peer.GlobalId));
        body.Velocity = Vector3d.Backward;
        Assert.Equal(Vector3d.Backward, Align(owner.GlobalId));
        Assert.True(grid.TryRemoveVoxelOccupant(body));
        Assert.Equal(Vector3d.Zero, Align(owner.GlobalId));
        Assert.True(grid.TryRemoveVoxelOccupant(scenery));
        peerSteering.StopMove();
        steering.StopMove();

        Vector3d Align(Guid id) => steering.ComputeCombinedSteering(
            owner.Position, Vector3d.Right, Fixed64.One, owner.Radius, id);
    }

    [Fact]
    public void DisabledForcesSkipDiscoveryAndCombinedForcesVisitEachBodyOnce()
    {
        var owner = new MockSteerAgent(Vector3d.Right) { Size = Fixed64.One };
        var peer = new MockSteerAgent(Vector3d.Right * 2) { Size = Fixed64.One };
        var steering = new NavSteering(TestWorld.Context);
        var other = new NavSteering(TestWorld.Context);
        steering.ApplyGuidedTrekRequest(ToOrigin(owner), owner, TraversalMedium.Solid, groupId: 7);
        other.ApplyGuidedTrekRequest(ToOrigin(peer), peer, TraversalMedium.Solid, groupId: 7);
        steering.PrewarmMovementGroup(owner);
        other.PrewarmMovementGroup(peer);
        var body = new Neighbor(peer.Position, peer.Radius) { GlobalId = peer.GlobalId };
        Assert.True(TestWorld.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(body));
        // A closer non-member wins avoidance. The group peer is considered once.
        Assert.True(grid!.TryAddVoxelOccupant(new Neighbor(owner.Position + Vector3d.Right * Fixed64.Half, peer.Radius)));
        var weights = steering.BehaviorWeights;
        steering.BehaviorWeights = default;
        int before = body.PositionReads;
        Assert.Equal(Vector3d.Zero, Sample(owner.Radius));
        steering.BehaviorWeights = weights;
        Assert.Equal(Vector3d.Zero, Sample(Fixed64.Zero));
        Assert.Null(steering.FindNearestNeighbor(owner.Position, Fixed64.Zero, owner.GlobalId));
        Assert.Equal(before, body.PositionReads);
        Assert.NotEqual(Vector3d.Zero, Sample(owner.Radius));
        Assert.Equal(1, body.RadiusReads);
        Assert.True(body.PositionReads > before);
        steering.StopMove();
        other.StopMove();

        Vector3d Sample(Fixed64 radius) => steering.ComputeCombinedSteering(
            owner.Position, Vector3d.Right, Fixed64.One, radius, owner.GlobalId);
    }

    [Fact]
    public void ASecondVoxelTicketDoesNotDoubleSeparation()
    {
        var owner = new MockSteerAgent(Vector3d.Right) { Size = Fixed64.One };
        var peer = new MockSteerAgent(Vector3d.Right * 2) { Size = Fixed64.One };
        var steering = new NavSteering(TestWorld.Context)
        {
            BehaviorWeights = new GroupBehaviorWeights { Separation = Fixed64.One }
        };
        var other = new NavSteering(TestWorld.Context);
        steering.ApplyGuidedTrekRequest(ToOrigin(owner), owner, TraversalMedium.Solid, groupId: 7);
        other.ApplyGuidedTrekRequest(ToOrigin(peer), peer, TraversalMedium.Solid, groupId: 7);
        steering.PrewarmMovementGroup(owner);
        other.PrewarmMovementGroup(peer);
        Assert.True(TestWorld.World.TryGetGrid(owner.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(peer));
        var separation = Sample();
        Assert.True(separation.X < Fixed64.Zero);

        // The first scan in a fresh coordinator must count a reused peer even
        // when its previous scan number was also one.
        TestWorld.Context.Navigation.MovementGroups.Reset();
        steering.PrewarmMovementGroup(owner);
        other.PrewarmMovementGroup(peer);
        Assert.Equal(separation, Sample());
        Assert.True(grid!.TryGetVoxel(new VoxelIndex(5, 4, 4), out var extra));
        Assert.True(grid.TryAddVoxelOccupant(extra!, peer));
        Assert.Equal(separation, Sample());
        Assert.Equal(separation, Sample());
        steering.StopMove();
        other.StopMove();

        Vector3d Sample() => steering.ComputeCombinedSteering(
            owner.Position, Vector3d.Right, Fixed64.One, owner.Radius, owner.GlobalId);
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldExcludeSameGroupNeighborOutsideGroupRadius()
    {
        var owner = new MockSteerAgent(Vector3d.Zero)
        {
            Velocity = Vector3d.Right
        };
        var neighbor = new MockSteerAgent(Vector3d.Right)
        {
            Velocity = Vector3d.Right
        };
        PathQuery query = CreateSurfaceQuery();
        var ownerSteering = new NavSteering(TestWorld.Context)
        {
            GroupFactor = Fixed64.One,
            AvoidFactor = (Fixed64)4,
            BehaviorWeights = new GroupBehaviorWeights { Cohesion = Fixed64.One }
        };
        var neighborSteering = new NavSteering(TestWorld.Context);
        ownerSteering.ApplyPathQuery(query, groupId: 7);
        neighborSteering.ApplyPathQuery(query, groupId: 7);
        ownerSteering.PrewarmMovementGroup(owner);
        neighborSteering.PrewarmMovementGroup(neighbor);
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();

        Vector3d force = ownerSteering.ComputeCombinedSteering(
            owner.Position,
            owner.Velocity,
            Fixed64.One,
            owner.Radius,
            owner.GlobalId);

        force.Should().Be(Vector3d.Zero);
        ownerSteering.GroupFactor = (Fixed64)4;
        Assert.Equal(Vector3d.Right, ownerSteering.ComputeCombinedSteering(
            owner.Position, owner.Velocity, Fixed64.One, owner.Radius, owner.GlobalId));
        grid!.TryRemoveVoxelOccupant(neighbor).Should().BeTrue();
    }

    [Theory]
    [InlineData(3, 0, -5)]
    [InlineData(-3, 0, 5)]
    [InlineData(3, 2, -5)]
    [InlineData(-3, -2, 5)]
    [InlineData(0, 1, 0)]
    public void DodgeMatchesTheNormalizedHorizontalTangent(int x, int y, int z)
    {
        var offset = new Vector3d(x, y, z) * Fixed64.Eighth;
        var peer = new Neighbor(offset, Fixed64.Quarter);
        Assert.True(TestWorld.World.TryGetGrid(offset, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(peer));
        var steer = new NavSteering(TestWorld.Context);
        var velocity = Vector3d.Right + Vector3d.Up;
        var tangent = new Vector3d(-offset.Z, Fixed64.Zero, offset.X);
        if (Vector3d.Dot(velocity, offset) < Fixed64.Zero)
            tangent = -tangent;

        var expected = tangent.Normalized * ((Fixed64.One + peer.Radius) / FixedMath.Sqrt(offset.MagnitudeSquared))
            * Vector3d.Dot(velocity.Normalized, offset.Normalized);
        Assert.Equal(expected, steer.ComputeCombinedSteering(default, velocity, Fixed64.One, Fixed64.One, Guid.Empty));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AvoidanceBreaksDistanceTiesByActorId(bool reverseRegistration)
    {
        TestWorld.World.TryGetGrid(Vector3d.Zero, out VoxelGrid? grid).Should().BeTrue();
        // Both bodies occupy one voxel. IDs 1 and 256 distinguish Guid order from byte order.
        Vector3d offset = Vector3d.Right * Fixed64.Quarter;
        var lower = new Neighbor(offset, Fixed64.Eighth)
        {
            GlobalId = new Guid("00000001-0000-0000-0000-000000000000")
        };
        var higher = new Neighbor(-offset, Fixed64.Eighth)
        {
            GlobalId = new Guid("00000100-0000-0000-0000-000000000000")
        };
        Assert.NotNull(grid);
        grid.TryAddVoxelOccupant(reverseRegistration ? higher : lower).Should().BeTrue();
        grid.TryAddVoxelOccupant(reverseRegistration ? lower : higher).Should().BeTrue();

        var steer = new NavSteering(TestWorld.Context);
        Assert.Throws<ArgumentOutOfRangeException>(() => steer.FindNearestNeighbor(default, -Fixed64.One, Guid.Empty));
        Assert.Null(steer.FindNearestNeighbor(default, Fixed64.Quarter, Guid.Empty));
        Assert.Same(lower, steer.FindNearestNeighbor(default, Fixed64.One, Guid.Empty));
        Assert.Same(higher, steer.FindNearestNeighbor(default, Fixed64.One, lower.GlobalId));
        Vector3d force = steer.ComputeCombinedSteering(
            Vector3d.Zero, Vector3d.Right, Fixed64.One, Fixed64.Eighth, Guid.Empty);

        force.Should().Be(Vector3d.Forward);
    }

    [Fact]
    public void AvoidanceOnASimplifiedLegDoesNotNeedTheWholeRouteInOneStepBudget()
    {
        using var context = PathTestFactory.CreateContextWithGrid(new Vector3d(-4, -4, -4), new Vector3d(48, 8, 8));
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        Assert.True(grid!.Configuration.TryNormalize(out var binding));
        var builder = new NavigationMapBuilder("lane", binding);
        var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        for (int x = 4; x <= 44; x++)
        {
            builder.AddCell(new VoxelIndex(x, 4, 4), ground);
            builder.AddCell(new VoxelIndex(x, 4, 5), ground);
        }
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, builder.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();
        var radius = Fixed64.FromFraction(3, 8);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var start = GuidedPathTestScene.Anchor(binding, new VoxelIndex(4, 4, 4));
        var goal = start + Vector3d.Right * 40;
        // A goal range forces a graph route even though this lane is open.
        var query = new PathQuery(new NavigationEndpoint(start, "lane"), new NavigationEndpoint(goal, "lane"),
            profile, policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
            new NavigationWorkBudget(65536, 256, 256, 4096, 4096, 0, 0, 0, 1024, 4096, 4),
            allowTransitions: false, arrivalRadius: Fixed64.Eighth);
        var root = start + Vector3d.Up * Fixed64.Half;
        var peer = new Neighbor(root + Vector3d.Right * Fixed64.Quarter, radius);
        Assert.True(grid.TryAddVoxelOccupant(peer));
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, root, profile,
            velocity: Vector3d.Right, modules: NavigatorModules.Steering);
        try
        {
            actor.ApplyGuidedTrekRequest(query);
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            Assert.True(actor.Steering!.HasNavigationGuidance);
            Assert.Equal(goal, actor.Steering.ApproachTarget);
            Assert.Equal(NavigationGuideStatus.Success, actor.Steering.LastMovementStatus);
            Assert.True(actor.RequestedFramePosition.Z > root.Z);
            actor.AcceptPosition(actor.RequestedFramePosition);
            context.LateSimulate();
        }
        finally
        {
            actor.Reset();
        }
    }

    private static (PathQuery Query, VoxelGrid Grid) PublishDodgeLane(
        TrailblazerWorldContext context, PathAlgorithm algorithm, int sideCells, bool graph)
    {
        Assert.True(context.World.TryAddGrid(new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8)), out _));
        context.Forces.GravityForce = Fixed64.Zero;
        context.SetFrameRate(16);
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        Assert.NotNull(grid);
        Assert.True(grid.Configuration.TryNormalize(out var binding));
        var source = new VoxelIndex(4, 4, 4);
        var end = new VoxelIndex(5, 4, 4);
        var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var builder = new NavigationMapBuilder("lane", binding).AddCell(source, ground).AddCell(end, ground);
        if (sideCells >= 1)
            builder.AddCell(new VoxelIndex(4, 4, 5), ground);
        if (sideCells == 2)
            builder.AddCell(new VoxelIndex(5, 4, 5), ground);
        var map = builder.Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();
        var radius = Fixed64.Half - Fixed64.Eighth;
        var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var start = GuidedPathTestScene.Anchor(binding, source);
        var query = new PathQuery(new NavigationEndpoint(start, "lane"),
            new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, end), "lane"), profile, policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 128, 1024, 0), allowTransitions: false,
            arrivalRadius: graph ? Fixed64.Eighth : null);
        return (query, grid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectDodgeChecksTheReturnWhileTheBodyCoversItsDeparture(bool beyondRadius)
    {
        var budget = new GuideSampleWorkBudget(256, 128, 8, 32, 32, 2, 1);
        using var context = TrailblazerWorldContext.CreateOwned(settings:
            PlanarSchedulingTestSettings.Create(guideSampleBudget: budget));
        var (query, grid) = PublishDodgeLane(context, PathAlgorithm.AStar, 2, false);
        var radius = query.Agent.Shape.Radius;
        var root = query.Start.Position + Vector3d.Up * query.Agent.Shape.RootToFootOffsetY;
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, root, query.Agent,
            globalId: new Guid(2, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
        try
        {
            actor.Steering!.BrakingPower = (Fixed64)64;
            actor.Steering.BehaviorWeights = new() { Avoidance = Fixed64.Three };
            actor.ApplyGuidedTrekRequest(query);
            var stride = beyondRadius ? radius + Fixed64.MinIncrement : radius;
            context.Simulate();
            actor.Simulate(stride);
            actor.AcceptPosition(actor.RequestedFramePosition);
            context.LateSimulate();
            Assert.Equal(root + Vector3d.Right * stride, actor.Position);

            // The bend stays in the first cell. Only the return crosses into the second.
            var peer = new Neighbor(actor.Position + Vector3d.Right * Fixed64.Quarter, radius);
            Assert.True(grid.TryAddVoxelOccupant(new VoxelIndex(5, 4, 4), peer));
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            var step = actor.RequestedFramePosition - actor.Position;
            actor.AcceptPosition(actor.RequestedFramePosition);
            context.LateSimulate();
            Assert.True(actor.Steering.HasLineOfSightPath);
            Assert.Equal(beyondRadius ? NavigationGuideStatus.Success : NavigationGuideStatus.BudgetExceeded,
                actor.Steering.LastMovementStatus);
            if (beyondRadius)
                Assert.True(step.Z > Fixed64.Eighth);
            else
                Assert.Equal(Vector3d.Zero, step);
        }
        finally
        {
            actor.Reset();
        }
    }

    [Theory]
    // Side cells: 0 = straight lane, 1 = L, 2 = open square. The L admits
    // the first dodge but clips the disc on its way back to the direct goal.
    [InlineData(PathAlgorithm.AStar, 0)]
    [InlineData(PathAlgorithm.AStar, 1)]
    [InlineData(PathAlgorithm.AStar, 2)]
    [InlineData(PathAlgorithm.FlowField, 0)]
    [InlineData(PathAlgorithm.FlowField, 1)]
    [InlineData(PathAlgorithm.FlowField, 2)]
    [InlineData(PathAlgorithm.AStar, 1, true)]
    [InlineData(PathAlgorithm.FlowField, 1, true)]
    [InlineData(PathAlgorithm.FlowField, 0, true)]
    // The blocked adjustment consumes two intervals. A straight retry needs one more.
    [InlineData(PathAlgorithm.AStar, 0, false, 2)]
    [InlineData(PathAlgorithm.AStar, 0, false, 3)]
    [InlineData(PathAlgorithm.AStar, 0, false, 2, true)]
    [InlineData(PathAlgorithm.AStar, 0, false, 3, true)]
    // Fitting the first stride alone cannot authorize the direct bend.
    [InlineData(PathAlgorithm.AStar, 1, false, 2)]
    [InlineData(PathAlgorithm.FlowField, 2, false, 2)]
    // The open A* bend and the local return toward its waypoint share five intervals.
    [InlineData(PathAlgorithm.AStar, 1, true, 4)]
    [InlineData(PathAlgorithm.AStar, 1, true, 5)]
    [InlineData(PathAlgorithm.FlowField, 1, true, 32, true)]
    [InlineData(PathAlgorithm.AStar, 2, false, 32, false, true)]
    public void SpatialDodgeChecksBodyClearanceBeforeSubmittingMotion(PathAlgorithm algorithm, int sideCells,
        bool graph = false, int intervals = 32, bool motor = false, bool fullStride = false)
    {
        var budget = new GuideSampleWorkBudget(256, 128, 8, 32, 32, intervals, 1);
        using var context = TrailblazerWorldContext.CreateOwned(settings:
            PlanarSchedulingTestSettings.Create(guideSampleBudget: budget));
        var (query, grid) = PublishDodgeLane(context, algorithm, sideCells, graph);
        var profile = query.Agent;
        var root = query.Start.Position + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var offset = Vector3d.Right * Fixed64.Quarter;
        var lower = new Neighbor(root + offset, profile.Shape.Radius) { GlobalId = new Guid(1, 0, 0, new byte[8]) };
        Assert.True(grid.TryAddVoxelOccupant(new VoxelIndex(4, 4, 4), lower));
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid, GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up } }, root, profile,
            velocity: Vector3d.Right, globalId: new Guid(2, 0, 0, new byte[8]), modules: motor
                ? NavigatorModules.Motor | NavigatorModules.Steering : NavigatorModules.Steering);
        try
        {
            actor.Steering!.BrakingPower = (Fixed64)64;
            // Request the same (1, 3) bend explicitly. Overlap no longer triples the dodge.
            actor.Steering.BehaviorWeights = new() { Avoidance = Fixed64.Three };
            int selections = 0;
            if (motor)
            {
                var move = actor.Motor!.Handler.Move;
                move.MaxGroundAcceleration = (Fixed64)1024;
                move.MaxSidewaysSpeed = move.MaxBackwardsSpeed = (Fixed64)4;
                move.Speeds = TrekSpeeds.FromMaximum((Fixed64)4);
                actor.SelectGuidedSpeed = (_, speed) => { selections++; return speed; };
            }
            actor.ApplyGuidedTrekRequest(query, motor ? TrekSpeed.Fast : null);
            context.Simulate();
            // At a full stride the forward bend would finish farther from the goal.
            var stride = fullStride ? Fixed64.One : Fixed64.Quarter;
            if (motor)
                actor.Simulate();
            else
                actor.Simulate(stride);
            Assert.Equal(graph, actor.Steering.HasNavigationGuidance);
            Assert.Equal(motor ? 1 : 0, selections);
            var step = actor.RequestedFramePosition - root;
            actor.AcceptPosition(actor.RequestedFramePosition);
            context.LateSimulate();
            if (intervals < (sideCells > 0 && graph ? 5 : 3))
            {
                Assert.Equal(NavigationGuideStatus.BudgetExceeded, actor.Steering.LastMovementStatus);
                Assert.Equal(Vector3d.Zero, step);
                return;
            }
            Assert.Equal(NavigationGuideStatus.Success, actor.Steering.LastMovementStatus);
            Assert.True(step.X > Fixed64.Zero);
            bool canReturn = graph ? sideCells > 0 && algorithm == PathAlgorithm.AStar : sideCells == 2;
            if (!fullStride && canReturn)
                Assert.True(step.Z > Fixed64.Eighth);
            else
                Assert.Equal(Vector3d.Right * stride, step);

            if (sideCells > 0 && graph && algorithm == PathAlgorithm.FlowField && !motor)
            {
                // A physical push through a different open face leaves the selected passage.
                // Rejoin the source without another dodge, then follow the same lease.
                context.Simulate();
                actor.Simulate(Fixed64.Quarter);
                actor.AcceptPosition(root + Vector3d.Forward * Fixed64.Quarter);
                context.LateSimulate();
                context.Simulate();
                actor.Simulate(Fixed64.Quarter);
                Assert.Equal(root, actor.RequestedFramePosition);
                actor.AcceptPosition(root);
                context.LateSimulate();
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                Assert.True(actor.RequestedFramePosition.X > root.X);
                actor.AcceptPosition(actor.RequestedFramePosition);
                context.LateSimulate();
            }
        }
        finally
        {
            actor.Reset();
        }
    }

    [Fact]
    public void GuidedSpatialDodgeKeepsTheAcceptedTraceWhenRegistrationOrderChanges()
    {
        var trace = Run(lowerFirst: true);
        Assert.True(trace[0].X > Fixed64.Zero && trace[0].Z > Fixed64.Zero);
        Assert.Equal(trace, Run(lowerFirst: false));

        static Vector3d[] Run(bool lowerFirst)
        {
            using var context = PathTestFactory.CreateContextWithGrid();
            context.SetFrameRate(16);
            Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
            Assert.NotNull(grid);
            Assert.True(grid.Configuration.TryNormalize(out var binding));
            var source = new VoxelIndex(4, 4, 4);
            var end = new VoxelIndex(5, 4, 4);
            var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
            var map = new NavigationMapBuilder("lane", binding).AddCell(source, ground).AddCell(end, ground).Build();
            var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
                new[] { new NavigationAreaRule(true, Fixed64.Zero) });
            GuidedPathTestScene.PublishMapAndPolicy(context, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
            context.LateSimulate();
            var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Eighth, Fixed64.One, Fixed64.Half),
                Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
            var start = GuidedPathTestScene.Anchor(binding, source);
            var query = new PathQuery(new NavigationEndpoint(start, "lane"),
                new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, end), "lane"), profile, policy.Key,
                new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
                new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 128, 1024, 0), allowTransitions: false);

            var root = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
            var offset = Vector3d.Right * Fixed64.Quarter;
            var lower = new Neighbor(root + offset, Fixed64.Eighth) { GlobalId = new Guid(1, 0, 0, new byte[8]) };
            var higher = new Neighbor(root - offset, Fixed64.Eighth) { GlobalId = new Guid(256, 0, 0, new byte[8]) };
            Assert.True(grid.TryAddVoxelOccupant(source, lowerFirst ? lower : higher));
            Assert.True(grid.TryAddVoxelOccupant(source, lowerFirst ? higher : lower));

            var actor = new TestNavigator(context);
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, root, profile,
                velocity: Vector3d.Right, globalId: new Guid(2, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
            try
            {
                actor.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.One };
                actor.ApplyGuidedTrekRequest(query);
                var accepted = new Vector3d[3];
                for (int i = 0; i < accepted.Length; i++)
                {
                    context.Simulate();
                    actor.Simulate(Fixed64.Eighth);
                    actor.AcceptPosition(actor.RequestedFramePosition);
                    accepted[i] = actor.Position - root;
                    context.LateSimulate();
                }
                return accepted;
            }
            finally
            {
                actor.Reset();
            }
        }
    }

    [Fact]
    public void AvoidanceExcludesTheExactRangeBoundary()
    {
        TestWorld.World.TryGetGrid(Vector3d.Zero, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(new Neighbor(Vector3d.Right, Fixed64.Half)).Should().BeTrue();
        var steer = new NavSteering(TestWorld.Context) { AvoidFactor = Fixed64.Two };

        steer.ComputeCombinedSteering(Vector3d.Zero, Vector3d.Right, Fixed64.One, Fixed64.Half, Guid.Empty)
            .Should().Be(Vector3d.Zero);
    }

    [Theory]
    [InlineData(false, GridStorageKind.Dense, 1, 1)]
    [InlineData(true, GridStorageKind.Dense, 1, 1)]
    [InlineData(false, GridStorageKind.Sparse, 1, 1)]
    [InlineData(true, GridStorageKind.Sparse, 1, 1)]
    [InlineData(false, GridStorageKind.Sparse, 8, 3)]
    [InlineData(true, GridStorageKind.Sparse, 8, 3)]
    public void AvoidancePrefersDistanceThenActorIdAcrossScanCells(
        bool lowerIdAhead, GridStorageKind storage, int width, int height)
    {
        TestWorld.Attach(new GridWorld(), takeOwnership: true);
        var layout = new GridLayout(new GridDimensions(width, height, width), storage,
            sparseBlockSize: storage == GridStorageKind.Sparse ? 16 : null);
        var configuration = new GridConfiguration(new Vector3d(-8, -4, -4), new Vector3d(7, 8, 8), layout);
        // The scan boundary at X index 8 falls inside a single sparse block.
        VoxelIndex[] cells = { new(7, 4, 4), new(8, 4, 4), new(9, 4, 4), new(10, 4, 4) };
        TestWorld.World.TryAddGrid(configuration, cells, out _).Should().BeTrue();
        TestWorld.World.TryGetGrid(Vector3d.Zero, out VoxelGrid? grid).Should().BeTrue();
        // Keep the cell order fixed and swap IDs so either cell can win.
        var behind = new Neighbor(Vector3d.Left, Fixed64.Half) { GlobalId = Id(lowerIdAhead ? 3 : 2) };
        var ahead = new Neighbor(Vector3d.Right, Fixed64.Half) { GlobalId = Id(lowerIdAhead ? 2 : 3) };
        var farther = new Neighbor(Vector3d.Right * Fixed64.Two, Fixed64.Half) { GlobalId = Id(1) };
        Assert.NotNull(grid);
        Assert.NotEqual(grid.GetScanCellKey(behind.Position), grid.GetScanCellKey(ahead.Position));
        grid.TryAddVoxelOccupant(farther).Should().BeTrue();
        grid.TryAddVoxelOccupant(ahead).Should().BeTrue();
        grid.TryAddVoxelOccupant(behind).Should().BeTrue();
        var steer = new NavSteering(TestWorld.Context);

        Assert.Same(lowerIdAhead ? ahead : behind, steer.FindNearestNeighbor(Vector3d.Zero, (Fixed64)3, Guid.Empty));
        Dodge().Should().Be(lowerIdAhead ? Vector3d.Forward : Vector3d.Backward);
        grid.TryRemoveVoxelOccupant(ahead).Should().BeTrue();
        Dodge().Should().Be(Vector3d.Backward);
        steer.AvoidFactor = (Fixed64)5;
        Dodge().Should().Be(Vector3d.Backward);

        static Guid Id(int value) => new(value, 0, 0, new byte[8]);

        Vector3d Dodge() => steer.ComputeCombinedSteering(
            Vector3d.Zero, Vector3d.Right, Fixed64.One, Fixed64.Half, Guid.Empty);
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldRestoreWiderRangeWhenRejoiningGroup()
    {
        var owner = new MockSteerAgent(Vector3d.Zero)
        {
            Size = Fixed64.One,
            Velocity = Vector3d.Right
        };
        var neighbor = new MockSteerAgent(new Vector3d(2, 0, 0)) { Size = Fixed64.One };
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();
        var steer = new NavSteering(TestWorld.Context)
        {
            BehaviorWeights = new GroupBehaviorWeights { Cohesion = Fixed64.One }
        };
        var peer = new NavSteering(TestWorld.Context);
        PathQuery query = CreateSurfaceQuery();
        steer.ApplyPathQuery(query, groupId: 7);
        peer.ApplyPathQuery(query, groupId: 7);
        steer.PrewarmMovementGroup(owner);
        peer.PrewarmMovementGroup(neighbor);

        Assert.Equal(Vector3d.Right, Sample());
        steer.LeaveMovementGroup();
        Assert.Equal(Vector3d.Zero, Sample());
        steer.AddToMovementGroup(7);
        Assert.Equal(Vector3d.Zero, Sample());
        steer.PrewarmMovementGroup(owner);
        Assert.Equal(Vector3d.Right, Sample());

        Vector3d Sample() => steer.ComputeCombinedSteering(
            owner.Position, owner.Velocity, Fixed64.One, owner.Radius, owner.GlobalId);
    }

    [Theory]
    [InlineData(true, -1L)]
    [InlineData(false, -1L)]
    [InlineData(true, long.MinValue)]
    [InlineData(false, long.MinValue)]
    public void SteeringFactors_ShouldRejectNegativeAssignmentsWithoutChangingSettings(
        bool groupFactor,
        long rawValue)
    {
        var steer = new NavSteering(TestWorld.Context)
        {
            GroupFactor = (Fixed64)2,
            AvoidFactor = (Fixed64)4
        };

        Action assign = () =>
        {
            if (groupFactor)
                steer.GroupFactor = Fixed64.FromRaw(rawValue);
            else
                steer.AvoidFactor = Fixed64.FromRaw(rawValue);
        };

        assign.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("value");
        steer.GroupFactor.Should().Be((Fixed64)2);
        steer.AvoidFactor.Should().Be((Fixed64)4);
    }

    [Theory]
    [InlineData(0, -1L)]
    [InlineData(1, -1L)]
    [InlineData(0, long.MinValue)]
    [InlineData(1, long.MinValue)]
    public void ComputeCombinedSteering_ShouldRejectNegativeRadiusEvenWhenStopped(
        int speed,
        long rawRadius)
    {
        var steer = new NavSteering(TestWorld.Context);

        Action compute = () => steer.ComputeCombinedSteering(
            Vector3d.Zero, Vector3d.Right, (Fixed64)speed, Fixed64.FromRaw(rawRadius), Guid.Empty);

        compute.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("radius");
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldKeepZeroRadiusValidWithNearbyOccupants()
    {
        var neighbor = new MockSteerAgent(Vector3d.Right);
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();
        var steer = new NavSteering(TestWorld.Context);

        Vector3d force = steer.ComputeCombinedSteering(
            Vector3d.Zero, Vector3d.Right, Fixed64.One, Fixed64.Zero, Guid.Empty);

        force.Should().Be(Vector3d.Zero);
    }

    [Theory]
    [InlineData(false, "GroupFactor")]
    [InlineData(false, "AvoidFactor")]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, "GroupFactor")]
    [InlineData(true, "AvoidFactor")]
#endif
    public void SteeringFactors_ShouldRejectNegativeRecordsBeforeApplyingEitherFactor(
        bool useMemoryPack,
        string member)
    {
        var source = new NavSteering(TestWorld.Context);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = SerializationUtility.SetPayloadValue(
            payload, useMemoryPack, Fixed64.FromRaw(-1), member);
        var target = new NavSteering(TestWorld.Context)
        {
            GroupFactor = (Fixed64)2,
            AvoidFactor = (Fixed64)4
        };

        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        target.GroupFactor.Should().Be((Fixed64)2);
        target.AvoidFactor.Should().Be((Fixed64)4);
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldNotGrowForOccupantsOutsideUngroupedAvoidance()
    {
        var owner = new MockSteerAgent(Vector3d.Zero)
        {
            Size = Fixed64.One,
            Velocity = Vector3d.Right
        };
        var neighbor = new MockSteerAgent(Vector3d.Right) { Size = Fixed64.One };
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid).Should().BeTrue();
        grid!.TryAddVoxelOccupant(neighbor).Should().BeTrue();
        var steer = new NavSteering(TestWorld.Context);

        for (int i = 0; i < 64; i++)
            steer.ComputeCombinedSteering(
                owner.Position, owner.Velocity, Fixed64.One, owner.Radius, owner.GlobalId);

        // These occupants share an already-scanned cell, but none can influence
        // the ungrouped owner: avoidance ends at 1.5, grouping would reach 5.
        for (int i = 0; i < 128; i++)
            grid!.TryAddVoxelOccupant(new MockSteerAgent(new Vector3d(2, 0, 0))).Should().BeTrue();

        Vector3d force = default;
        long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
            force = steer.ComputeCombinedSteering(
                owner.Position, owner.Velocity, Fixed64.One, owner.Radius, owner.GlobalId));

        force.Should().Be(Vector3d.Forward);
        allocated.Should().Be(0, "irrelevant occupants must not grow the retained steering results");
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldAvoidSteadyStateAllocation()
    {
        var world = new GridWorld();
        TestWorld.Attach(world, takeOwnership: true);
        world.TryAddGrid(
            new GridConfiguration(Vector3d.Zero, new Vector3d(10, 1, 5)),
            out _).Should().BeTrue();

        var agent = new MockSteerAgent(new Vector3d(4, 0, 2))
        {
            Velocity = Vector3d.Right,
            Size = Fixed64.One
        };

        var steer = new NavSteering(TestWorld.Context);
        var neighbors = new MockSteerAgent?[32];

        for (int i = 0; i < neighbors.Length; i++)
        {
            int x = i % 8;
            int z = i / 8;
            var neighbor = new MockSteerAgent(new Vector3d(x, 0, z))
            {
                Velocity = Vector3d.Right,
                Size = Fixed64.One
            };

            if (TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid))
            {
                grid!.TryAddVoxelOccupant(neighbor);
                neighbors[i] = neighbor;
            }
        }

        try
        {
            steer.ComputeCombinedSteering(
                agent.Position,
                agent.Velocity,
                Fixed64.One,
                agent.Size,
                agent.GlobalId);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            const int iterations = 256;
            long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
            {
                for (int i = 0; i < iterations; i++)
                {
                    _ = steer.ComputeCombinedSteering(
                        agent.Position,
                        agent.Velocity,
                        Fixed64.One,
                        agent.Size,
                        agent.GlobalId);
                }
            });

            allocated.Should().BeLessThan(512);
        }
        finally
        {
            for (int i = 0; i < neighbors.Length; i++)
            {
                MockSteerAgent? neighbor = neighbors[i];
                if (neighbor != null && TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid))
                    grid!.TryRemoveVoxelOccupant(neighbor);
            }
        }
    }

    [Fact]
    public void ScanRadiusInto_ShouldAvoidRepeatedAllocation_ForSteeringOccupants()
    {
        var world = new GridWorld();
        TestWorld.Attach(world, takeOwnership: true);
        world.TryAddGrid(
            new GridConfiguration(Vector3d.Zero, new Vector3d(10, 1, 5)),
            out _).Should().BeTrue();

        var neighbors = new MockSteerAgent?[32];
        var results = new SwiftList<ISteeringNeighbor>();
        var scratch = new GridScanScratch();

        for (int i = 0; i < neighbors.Length; i++)
        {
            int x = i % 8;
            int z = i / 8;
            var neighbor = new MockSteerAgent(new Vector3d(x, 0, z))
            {
                Velocity = Vector3d.Right,
                Size = Fixed64.One
            };

            if (TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid))
            {
                grid!.TryAddVoxelOccupant(neighbor);
                neighbors[i] = neighbor;
            }
        }

        try
        {
            GridScanManager.ScanRadiusInto<ISteeringNeighbor>(world, new Vector3d(4, 0, 2), (Fixed64)5, results, scratch);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            const int iterations = 256;
            long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
            {
                for (int i = 0; i < iterations; i++)
                    GridScanManager.ScanRadiusInto<ISteeringNeighbor>(world, new Vector3d(4, 0, 2), (Fixed64)5, results, scratch);
            });

            allocated.Should().BeLessThan(512);
        }
        finally
        {
            for (int i = 0; i < neighbors.Length; i++)
            {
                MockSteerAgent? neighbor = neighbors[i];
                if (neighbor != null && TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? grid))
                    grid!.TryRemoveVoxelOccupant(neighbor);
            }
        }
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldAvoidSteadyStateAllocation_WhenNearbyOccupantsDoNotSteer()
    {
        var world = new GridWorld();
        TestWorld.Attach(world, takeOwnership: true);
        world.TryAddGrid(
            new GridConfiguration(Vector3d.Zero, new Vector3d(10, 1, 5)),
            out _).Should().BeTrue();

        var agent = new MockSteerAgent(new Vector3d(4, 0, 2))
        {
            Velocity = Vector3d.Right,
            Size = Fixed64.One
        };

        var steer = new NavSteering(TestWorld.Context);
        var occupants = new NonSteeringOccupant?[32];

        for (int i = 0; i < occupants.Length; i++)
        {
            int x = i % 8;
            int z = i / 8;
            var occupant = new NonSteeringOccupant(new Vector3d(x, 0, z));

            if (TestWorld.World.TryGetGrid(occupant.Position, out VoxelGrid? grid))
            {
                grid!.TryAddVoxelOccupant(occupant);
                occupants[i] = occupant;
            }
        }

        try
        {
            steer.ComputeCombinedSteering(
                agent.Position,
                agent.Velocity,
                Fixed64.One,
                agent.Size,
                agent.GlobalId);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
                _ = steer.ComputeCombinedSteering(
                    agent.Position,
                    agent.Velocity,
                    Fixed64.One,
                    agent.Size,
                    agent.GlobalId));

            allocated.Should().BeLessThan(512);
        }
        finally
        {
            for (int i = 0; i < occupants.Length; i++)
            {
                NonSteeringOccupant? occupant = occupants[i];
                if (occupant != null && TestWorld.World.TryGetGrid(occupant.Position, out VoxelGrid? grid))
                    grid!.TryRemoveVoxelOccupant(occupant);
            }
        }
    }

    [Fact]
    public void NavSteering_Should_PauseAutoStop_BasedOnCooldown()
    {
        var steer = new NavSteering(TestWorld.Context);
        steer.PauseAutoStop();
        steer.CanAutoStop.Should().BeFalse();

        var agent = new MockSteerAgent();
        for (int i = 0; i < TestWorld.Context.FrameRate / 8; i++)
            steer.Simulate(agent, out _);

        steer.CanAutoStop.Should().BeTrue();
    }

    [Fact]
    public void WaypointTolerance_ShouldBeAnExplicitNonNegativeWorldDistance()
    {
        var steer = new NavSteering(TestWorld.Context);

        steer.WaypointTolerance.Should().Be(Fixed64.Half);

        Action setNegative = () => steer.WaypointTolerance = -Fixed64.One;

        setNegative.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void WaypointTolerance_ShouldControlOrdinaryStepAdvanceInWorldUnits()
    {
        var steer = new TestableNavSteering()
        {
            WaypointTolerance = Fixed64.Quarter
        };
        steer.ForceHeadingState(Vector3d.Right, distanceToTarget: Fixed64.Half);

        steer.ShouldAdvanceToNextWaypoint().Should().BeFalse();

        steer.WaypointTolerance = Fixed64.Half;
        steer.ShouldAdvanceToNextWaypoint().Should().BeTrue();
    }

    [Fact]
    public void ArrivalRadius_DoesNotAdvanceIntermediateSteps()
    {
        var steer = new TestableNavSteering
        {
            WaypointTolerance = Fixed64.Quarter
        };
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        steer.ApplyPathQuery(new PathQuery(
            new NavigationEndpoint(Vector3d.Zero),
            new NavigationEndpoint(Vector3d.Right),
            profile,
            new NavigationAreaPolicyKey("steering-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1),
            allowTransitions: false, arrivalRadius: Fixed64.Half));

        steer.ForceHeadingState(
            Vector3d.Right,
            Fixed64.Half,
            lastTargetDirection: Vector3d.Zero);
        steer.ShouldAdvanceToNextWaypoint().Should().BeFalse();

        steer.ForceHeadingState(
            Vector3d.Right,
            Fixed64.Half,
            lastTargetDirection: Vector3d.Forward);
        steer.ShouldAdvanceToNextWaypoint().Should().BeFalse();

        steer.ForceHeadingState(
            Vector3d.Right,
            Fixed64.Half,
            lastTargetDirection: Vector3d.Left);
        steer.ShouldAdvanceToNextWaypoint().Should().BeFalse();
    }

    [Fact]
    public void PrewarmMovementGroup_ShouldThrowForNullOwner()
    {
        var steer = new NavSteering(TestWorld.Context);

        steer.Invoking(s => s.PrewarmMovementGroup(null!))
            .Should().Throw<ArgumentNullException>()
            .WithParameterName("vessel");
    }

    [Fact]
    public void PrewarmMovementGroup_ShouldNoOp_WhenSessionIsNotActive()
    {
        var owner = new MockSteerAgent(Vector3d.Zero);
        var steer = new TestableNavSteering();

        steer.PrewarmMovementGroup(owner);

        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                new MovementGroupSession { GroupId = 77 },
                owner.GlobalId,
                Vector3d.Zero,
                TestWorld.Context.FrameCount)
            .Should().BeNull();
    }

    [Fact]
    public void AddToMovementGroup_ShouldPreserveMembershipWhenReapplyingSameGroup()
    {
        var owner = new MockSteerAgent(Vector3d.Zero);
        var steer = new NavSteering(TestWorld.Context);
        PathQuery query = CreateSurfaceQuery();
        steer.ApplyPathQuery(query, groupId: 7);
        steer.PrewarmMovementGroup(owner);
        var probe = new MovementGroupSession { GroupId = 7 };
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                probe,
                owner.GlobalId,
                query.End.Position,
                TestWorld.Context.FrameCount)
            .Should().NotBeNull();

        steer.AddToMovementGroup(7);

        steer.MovementGroupID.Should().Be(7);
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                probe,
                owner.GlobalId,
                query.End.Position,
                TestWorld.Context.FrameCount)
            .Should().NotBeNull();
    }

    [Fact]
    public void AddToMovementGroup_ShouldReleasePreviousMembershipWhenSwitchingGroups()
    {
        var owner = new MockSteerAgent(Vector3d.Zero);
        var steer = new NavSteering(TestWorld.Context);
        PathQuery query = CreateSurfaceQuery();
        steer.ApplyPathQuery(query, groupId: 7);
        steer.PrewarmMovementGroup(owner);
        var oldProbe = new MovementGroupSession { GroupId = 7 };

        steer.AddToMovementGroup(8);

        steer.MovementGroupID.Should().Be(8);
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                oldProbe,
                owner.GlobalId,
                query.End.Position,
                TestWorld.Context.FrameCount)
            .Should().BeNull();
    }

    [Fact]
    public void BindContext_ShouldReleaseMembershipFromPreviousWorld()
    {
        var owner = new MockSteerAgent(Vector3d.Zero);
        var steer = new NavSteering(TestWorld.Context);
        PathQuery query = CreateSurfaceQuery();
        steer.ApplyPathQuery(query, groupId: 7);
        steer.PrewarmMovementGroup(owner);
        var oldProbe = new MovementGroupSession { GroupId = 7 };
        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                oldProbe,
                owner.GlobalId,
                query.End.Position,
                TestWorld.Context.FrameCount)
            .Should().NotBeNull();
        using TrailblazerWorldContext replacement = TrailblazerWorldContext.CreateOwned();

        steer.BindContext(replacement);

        TestWorld.Context.Navigation.MovementGroups.FindNeighbor(
                oldProbe,
                owner.GlobalId,
                query.End.Position,
                TestWorld.Context.FrameCount)
            .Should().BeNull();
    }

    [Fact]
    public void StopMove_ShouldCancelGroupedRequestBeforeOwnerIsCached()
    {
        var steer = new NavSteering(TestWorld.Context);
        int stopCount = 0;
        steer.Events.OnStopMove += () => stopCount++;
        steer.ApplyPathQuery(CreateSurfaceQuery(), groupId: 9);

        steer.StopMove();

        steer.ShouldMove.Should().BeFalse();
        steer.IsInGroup.Should().BeFalse();
        steer.MovementGroupID.Should().Be(-1);
        stopCount.Should().Be(1);
    }

    [Fact]
    public void ReplacingAnEventBindingDetachesThePreviousListener()
    {
        var steer = new TestableNavSteering();
        steer.Events.OnMoveRequestApplied = () => Assert.Fail("The previous owner must not receive this request.");
        int calls = 0;
        steer.ReplaceEvents(new NavSteeringEvents { OnMoveRequestApplied = () => calls++ });
        steer.ApplyPathQuery(CreateSurfaceQuery());
        Assert.Equal(1, calls);
        steer.StopMove();
    }

    [Fact]
    public void ApplyPathQuery_ShouldRaiseMoveRequestAppliedOnce()
    {
        var steer = new NavSteering(TestWorld.Context);
        int appliedCount = 0;
        steer.Events.OnMoveRequestApplied += () => appliedCount++;

        steer.ApplyPathQuery(CreateSurfaceQuery());

        appliedCount.Should().Be(1);
        steer.ShouldMove.Should().BeTrue();
    }

    [Fact]
    public void GetHeading_ShouldRaiseStartTraversalEvent_WhenIdle()
    {
        var steer = new NavSteering(TestWorld.Context);
        var agent = new MockSteerAgent(Vector3d.Zero);

        Vector3d startedDirection = Vector3d.Zero;
        steer.Events.OnStartTraversal += direction => startedDirection = direction;

        steer.Simulate(agent, out _).Should().Be(Vector3d.Zero);
        startedDirection.Should().Be(Vector3d.Zero);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CheckStuckStatus_ShouldLeaveGroupForRetryThenDeclareHardStuck(bool subscribe, bool observeFailure)
    {
        var steer = new TestableNavSteering();
        steer.AddToMovementGroup(7);
        bool hardStuckRaised = false;
        if (subscribe)
            steer.Events.OnArrive += () => Assert.Fail("A stuck actor did not arrive.");
        if (observeFailure)
            steer.Events.OnIsStuck += () => hardStuckRaised = true;

        int frame = 0;
        while (steer.IsInGroup && frame++ < 64)
            steer.InvokeCheckStuckStatus(Fixed64.Zero, Fixed64.One).Should().BeTrue();

        steer.IsInGroup.Should().BeFalse();
        frame.Should().BeLessThanOrEqualTo(64);
        steer.PathRetryRequested.Should().BeTrue();
        steer.IsStuck.Should().BeFalse();

        for (int retry = 0; retry < 3; retry++)
            steer.InvokeCheckStuckStatus(Fixed64.Zero, Fixed64.One).Should().BeTrue();
        steer.InvokeCheckStuckStatus(Fixed64.Zero, Fixed64.One).Should().BeFalse();

        steer.IsStuck.Should().BeTrue();
        hardStuckRaised.Should().Be(observeFailure);
    }

    [Fact]
    public void CheckStuckStatus_ShouldHonorAutoStopCooldownWithoutRequestingRecovery()
    {
        var steer = new TestableNavSteering();
        steer.PauseAutoStop();

        for (int frame = 0; frame < TestWorld.Context.FrameRate; frame++)
            steer.InvokeCheckStuckStatus(Fixed64.Zero, Fixed64.One).Should().BeTrue();

        steer.CanAutoStop.Should().BeFalse();
        steer.PathRetryRequested.Should().BeFalse();
        steer.IsStuck.Should().BeFalse();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void GetHeading_StuckActionApproachRetry_ShouldReleaseEntryTargetBeforeReacquiringGuidance(
        PathAlgorithm algorithm)
    {
        var configuration = new GridConfiguration(
            new Vector3d(-4, -4, -4),
            new Vector3d(8, 8, 8));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        var sourceIndex = new VoxelIndex(4, 4, 4);
        var destinationIndex = new VoxelIndex(5, 4, 4);
        Vector3d start = GuidedPathTestScene.Anchor(binding, sourceIndex);
        Vector3d entry = start + Vector3d.Right * Fixed64.Quarter;
        Vector3d end = GuidedPathTestScene.Anchor(binding, destinationIndex);
        var policy = new NavigationAreaPolicy(
            new NavigationAreaPolicyKey("steering-action-retry", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        NavigationMap map = new NavigationMapBuilder("steering-action-retry", binding)
            .AddCell(sourceIndex, new NavigationCell(
                TraversalMedia.Solid, TraversalCapability.None, default,
                Fixed64.Zero, (Fixed64)4, (Fixed64)4))
            .AddCell(destinationIndex, new NavigationCell(
                TraversalMedia.Gas, TraversalCapability.None, default,
                Fixed64.Zero, (Fixed64)4, (Fixed64)4))
            .AddTransition(new TraversalTransitionDefinition(
                "climb-out",
                TraversalTransitionType.Climb,
                sourceIndex,
                TraversalMedium.Solid,
                new NavigationCellAddress("steering-action-retry", destinationIndex),
                TraversalMedium.Gas,
                actionCost: Fixed64.One,
                locomotionHints: TraversalTransitionLocomotionHints.RequestClimb,
                sourcePointOverride: entry,
                hasSourcePointOverride: true))
            .Build();
        GuidedPathTestScene.PublishMapAndPolicy(
            TestWorld.Context, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.FromFraction(1, 8), Fixed64.One, Fixed64.Quarter),
            Fixed64.One,
            Fixed64.One,
            TraversalMedia.Solid | TraversalMedia.Gas,
            TraversalCapability.Climb);
        var agent = new MockSteerAgent(start + Vector3d.Up * profile.Shape.RootToFootOffsetY)
        {
            NavigationProfile = profile
        };
        var steer = new TestableNavSteering();
        steer.ApplyPathQuery(new PathQuery(
            new NavigationEndpoint(start),
            new NavigationEndpoint(end),
            profile,
            policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            algorithm,
            new NavigationWorkBudget(8_192, 128, 1_024, 8_192, 1_024, 1_024, 1_024, 128, 1_024, 1_024, 1_024),
            allowTransitions: true));

        for (int frame = 0; frame < TestWorld.Context.FrameRate / 4; frame++)
        {
            TestWorld.Context.Simulate();
            steer.Simulate(agent, out NavigationTransitionInstruction? pending).Should().Be(Vector3d.Right);
            pending.Should().BeNull();
            steer.ApproachTarget.Should().Be(entry);
            steer.HasNavigationGuidance.Should().BeTrue();
        }

        TestWorld.Context.Simulate();
        steer.Simulate(agent, out NavigationTransitionInstruction? retryTransition).Should().Be(Vector3d.Zero);
        retryTransition.Should().BeNull();
        steer.ShouldMove.Should().BeTrue();
        steer.PathRetryRequested.Should().BeTrue();
        steer.HasNavigationGuidance.Should().BeFalse();
        steer.ApproachTarget.Should().BeNull(
            "the motor must not cap same-frame residual motion against a released action entry");

        agent.Velocity = Vector3d.Right * agent.StuckThresholdSpeed;
        agent.Acceleration = Vector3d.Right * (Fixed64)64;
        TestWorld.Context.Simulate();
        steer.Simulate(agent, out NavigationTransitionInstruction? reacquiredTransition).Should().Be(Vector3d.Right);
        reacquiredTransition.Should().BeNull();
        steer.PathRetryRequested.Should().BeFalse();
        steer.HasNavigationGuidance.Should().BeTrue();
        steer.ApproachTarget.Should().Be(entry);
        steer.StopMove();
    }

    [Fact]
    public void GetHeading_ShouldStopWithoutArrivingAfterBoundedStuckRecoveryIsExhausted()
    {
        var agent = new MockSteerAgent(Vector3d.Zero);
        var steer = new StuckHeadingNavSteering();
        PathQuery query = new(
            new NavigationEndpoint(Vector3d.Zero),
            new NavigationEndpoint(new Vector3d(10, 0, 0)),
            PathTestFactory.DefaultNavigationProfile,
            new NavigationAreaPolicyKey("stuck-heading", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1),
            allowTransitions: true);
        int stuckEvents = 0;
        int arrivalEvents = 0;
        steer.Events.OnIsStuck += () => stuckEvents++;
        steer.Events.OnArrive += () => arrivalEvents++;
        steer.ApplyPathQuery(query);

        int frameCount = 0;
        while (steer.ShouldMove && frameCount++ < 64)
            steer.Simulate(agent, out _);

        frameCount.Should().BeLessThanOrEqualTo(64);
        steer.IsAtDestination.Should().BeFalse();
        steer.IsStuck.Should().BeTrue();
        steer.ShouldMove.Should().BeFalse();
        stuckEvents.Should().Be(1);
        arrivalEvents.Should().Be(0);
    }

    [Fact]
    public void StopMove_ShouldClearRequestAndRaiseStopEventOnlyForActiveMovement()
    {
        var steer = new NavSteering(TestWorld.Context);
        PathQuery query = new(
            new NavigationEndpoint(Vector3d.Zero),
            new NavigationEndpoint(Vector3d.Right),
            PathTestFactory.DefaultNavigationProfile,
            new NavigationAreaPolicyKey("steering-stop", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1),
            allowTransitions: false);
        int stopCount = 0;
        steer.Events.OnStopMove += () => stopCount++;
        steer.ApplyPathQuery(query);

        steer.StopMove();
        steer.StopMove();

        steer.ShouldMove.Should().BeFalse();
        steer.CurrentQuery.Should().BeNull();
        stopCount.Should().Be(1);
    }

    [Fact]
    public void SteeringSession_ShouldRejectASecondNavigatorUntilReleased()
    {
        var steer = new NavSteering(TestWorld.Context);
        var first = new TestNavigator(TestWorld.Context);
        var second = new TestNavigator(TestWorld.Context);
        steer.BindNavigator(first);

        Action bindSecond = () => steer.BindNavigator(second);

        bindSecond.Should().Throw<InvalidOperationException>();

        steer.UnbindNavigator(second);
        bindSecond.Should().Throw<InvalidOperationException>();

        steer.UnbindNavigator(first);
        steer.Invoking(value => value.BindNavigator(second)).Should().NotThrow();
    }

    [Fact]
    public void SetDeceleration_ShouldUseBrakingPower_WhenAccelerationIsZero()
    {
        var steer = new TestableNavSteering();
        steer.ForceHeadingState(new Vector3d(1, 0, 0), distanceToTarget: (Fixed64)0.1f);

        steer.InvokeSetDeceleration(Vector3d.Zero, Fixed64.One);

        steer.TargetDirection.Magnitude.Should().BeLessThan(Fixed64.One);
    }

    [Theory]
    [InlineData(0, 1, 4, 3, 80)]
    [InlineData(2, 1, 4, 1, 2)]
    [InlineData(1, 0, 1, 1, 1)]
    [InlineData(1, 2, 1, 1, 1)]
    public void SetDeceleration_ShouldUseTheActiveBrakeSourceAndExactSlowDistanceBounds(
        int accelerationMagnitude,
        int distanceNumerator,
        int distanceDenominator,
        int expectedNumerator,
        int expectedDenominator)
    {
        var steer = new TestableNavSteering();
        steer.ForceHeadingState(
            Vector3d.Right,
            Fixed64.FromFraction(distanceNumerator, distanceDenominator));
        Vector3d acceleration = accelerationMagnitude == 0
            ? Vector3d.Zero
            : Vector3d.Right * (Fixed64)accelerationMagnitude;

        steer.InvokeSetDeceleration(acceleration, Fixed64.One);

        steer.TargetDirection.Should().Be(
            Vector3d.Right * Fixed64.FromFraction(expectedNumerator, expectedDenominator));
    }

    [Fact]
    public void Arrive_ShouldRaiseEvent_EvenWhenAlreadyIdle()
    {
        var steer = new NavSteering(TestWorld.Context);
        bool arrived = false;
        steer.Events.OnArrive += () => arrived = true;

        steer.Arrive();

        arrived.Should().BeTrue();
        steer.IsAtDestination.Should().BeTrue();
    }

    [Fact]
    public void ComputeCombinedSteering_ShouldUseRightSideDodge_WhenNeighborIsBehind()
    {
        var steer = new NavSteering(TestWorld.Context);
        var agent = new MockSteerAgent(new Vector3d(0, 0, 0))
        {
            Velocity = new Vector3d(1, 0, 0)
        };
        var neighbor = new MockSteerAgent(new Vector3d(-1, 0, 0))
        {
            Velocity = Vector3d.Zero
        };

        TestWorld.World.TryGetGrid(neighbor.Position, out var grid);
        grid!.TryAddVoxelOccupant(neighbor);

        Vector3d force = steer.ComputeCombinedSteering(
            agent.Position,
            agent.Velocity,
            Fixed64.One,
            agent.Size,
            agent.GlobalId);

        force.Z.Should().BeLessThan(Fixed64.Zero);

        grid!.TryRemoveVoxelOccupant(neighbor);
    }

    private sealed class TestableNavSteering : NavSteering
    {
        public TestableNavSteering() : base(TestWorld.Context) { }

        public void ReplaceEvents(NavSteeringEvents events) => Events = events;

        public bool PathRetryRequested => _shouldRequestPathThisFrame;

        public bool InvokeCheckStuckStatus(Fixed64 speed, Fixed64 stuckThreshold) =>
            CheckStuckStatus(Vector3d.Zero, speed, stuckThreshold);

        public void ForceMissingRequestState(Vector3d destination)
        {
            _destination = destination;
            _targetDirection = new Vector3d(1, 0, 0);
            _shouldMove = true;
            _isAtDestination = false;
        }

        public void ForceHeadingState(
            Vector3d targetDirection,
            Fixed64 distanceToTarget,
            Vector3d? lastTargetDirection = null)
        {
            _targetDirection = targetDirection;
            _lastTargetDirection = lastTargetDirection ?? targetDirection;
            _shouldMove = true;
            _isAtDestination = false;
            _hasLineOfSightPath = false;
            _distanceToTarget = distanceToTarget;
        }

        public void ForceDirectDestination(Vector3d destination)
        {
            _destination = destination;
            _hasLineOfSightPath = true;
        }

        public Vector3d InvokeFindTargetDirection(Vector3d position) =>
            FindTargetDirection(position, out _);

        public void InvokeSetDeceleration(Vector3d acceleration, Fixed64 speed) => SetDeceleration(acceleration, speed);
    }

    private sealed class FallbackNavSteering : NavSteering
    {
        private readonly Vector3d _movementDirection;

        public FallbackNavSteering(Vector3d movementDirection)
            : base(TestWorld.Context)
        {
            _movementDirection = movementDirection;
        }

        protected override bool ValidateMovementPath(Vector3d origin) => true;

        protected override Vector3d FindTargetDirection(
            Vector3d position,
            out NavigationTransitionInstruction? pendingTransition)
        {
            pendingTransition = null;
            return _movementDirection;
        }
    }

    private sealed class SequencedPathValidationNavSteering : NavSteering
    {
        private readonly bool[] _results;
        private int _index;

        public SequencedPathValidationNavSteering(params bool[] results)
            : base(TestWorld.Context)
        {
            _results = results;
        }

        protected override bool ValidateMovementPath(Vector3d origin)
        {
            if (_index >= _results.Length)
                return _results[^1];

            return _results[_index++];
        }
    }

    private sealed class SessionEndingPathValidationNavSteering : NavSteering
    {
        public SessionEndingPathValidationNavSteering()
            : base(TestWorld.Context)
        {
        }

        protected override bool ValidateMovementPath(Vector3d origin)
        {
            Arrive();
            return true;
        }
    }

    private sealed class StuckHeadingNavSteering : NavSteering
    {
        public StuckHeadingNavSteering()
            : base(TestWorld.Context)
        {
        }

        protected override bool ValidateMovementPath(Vector3d origin)
        {
            _shouldRequestPathThisFrame = false;
            return true;
        }

        protected override Vector3d FindTargetDirection(
            Vector3d position,
            out NavigationTransitionInstruction? pendingTransition)
        {
            pendingTransition = null;
            _distanceToTarget = (Fixed64)10;
            return Vector3d.Right;
        }
    }

    private static PathQuery CreateSurfaceQuery() => new(
        new NavigationEndpoint(Vector3d.Zero),
        new NavigationEndpoint(Vector3d.Right),
        PathTestFactory.DefaultNavigationProfile,
        new NavigationAreaPolicyKey("steering-validation", 1),
        new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
        PathAlgorithm.AStar,
        new NavigationWorkBudget(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1),
        allowTransitions: false);

    private sealed class NonSteeringOccupant : IVoxelOccupant
    {
        public Guid GlobalId { get; } = Guid.NewGuid();

        public byte OccupantGroupId { get; } = 1;

        public Vector3d Position { get; }

        public NonSteeringOccupant(Vector3d position)
        {
            Position = position;
        }
    }

    private sealed class Neighbor(Vector3d position, Fixed64 radius) : ISteeringNeighbor
    {
        public Guid GlobalId { get; init; } =
            new("40000000-0000-0000-0000-000000000001");

        public int PositionReads { get; private set; }
        public int RadiusReads { get; private set; }

        public Vector3d Position
        {
            get
            {
                PositionReads++;
                return position;
            }
        }
        public Vector3d Velocity { get; set; }
        public Fixed64 Radius
        {
            get
            {
                RadiusReads++;
                return radius;
            }
        }
        public byte OccupantGroupId => 1;
    }
}
