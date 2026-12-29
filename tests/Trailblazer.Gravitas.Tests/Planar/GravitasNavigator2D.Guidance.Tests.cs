using System;
using System.Collections.Generic;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Colliders;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Gravitas.Tests.Support.GravitasPlanarPhysicsFixture;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator2DGuidanceTests
{
    private const string MapId = "planar-guidance";
    private static readonly Fixed64 HostY = (Fixed64)7;
    private static readonly Guid FirstId = new("3833213d-8e04-458c-bc30-7b7ba60d045b");
    private static readonly Guid SecondId = new("3833213d-8e04-458c-bc30-7b7ba60d045c");
    private static readonly NavigationAreaPolicy Policy = new(new NavigationAreaPolicyKey("planar-ground", 1),
        new[] { new NavigationAreaRule(true, Fixed64.Zero) });
    private static readonly NavigationWorkBudget Budget = new(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void FittedPortal_ShouldAcceptTheGuideAndBlockInwardMotion(PathAlgorithm algorithm)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishCorridor(world, navigation, physics);
        AddPortalWalls(physics);

        var tangent = new Vector2d(2, 1);
        using (var control = CreateActor(navigation, physics, SecondId, tangent, Fixed64.Half))
        {
            foreach (Vector2d inward in new[] { -Vector2d.Forward, Vector2d.Forward })
            {
                Step(navigation, physics, control, firstMove: inward).Should().Be(tangent + inward * Fixed64.Quarter);
                AssertAcceptedPose(control, tangent);
                control.Velocity.Should().Be(Vector2d.Zero);
                control.LastCommittedCell!.Value.Address.Should().Be(Cell(2));
            }
            control.Body.Deactivate();
        }

        using var navigator = CreateActor(navigation, physics, FirstId, new Vector2d(0, 1), Fixed64.Half);
        var entries = new List<NavigationCellAddress>();
        navigator.CommittedCellChanged += state => entries.Add(state!.Value.Address);
        navigator.ApplyGuidedTrekRequest(Cell(4), Policy.Key, algorithm, Budget).Should().Be(NavigationGuideStatus.Success);
        navigator.GuideCost.Should().Be((Fixed64)4);
        // The default cursor commits the origin once, then covers four units in quarter-unit steps.
        for (int step = 0; step <= 16; step++)
        {
            navigator.HasArrived.Should().BeFalse();
            Step(navigation, physics, navigator);
            AssertAcceptedPose(navigator, new Vector2d((Fixed64)step * Fixed64.Quarter, Fixed64.One));
        }
        navigator.HasArrived.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(Cell(4));
        entries.Should().Equal(Cell(0), Cell(1), Cell(2), Cell(3), Cell(4));
    }

    [Fact]
    public void GuidedMotorUsesThePersistentSpeedAndCommitsResolvedTravel()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishCorridor(world, navigation, physics);
        var start = Vector2d.Forward;
        using var actor = CreateActor(navigation, physics, FirstId, start, Fixed64.Quarter);
        var escort = TrekSpeed.FromUnitsPerSecond((Fixed64)3);
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(Cell(1), Policy.Key, PathAlgorithm.AStar, Budget, speed: escort));
        Step(navigation, physics, actor);
        AssertAcceptedPose(actor, start);
        Step(navigation, physics, actor);
        AssertAcceptedPose(actor, start + Vector2d.Right * Fixed64.FromFraction(3, 16));
        Assert.Equal(Vector2d.Right * (Fixed64)3, actor.Velocity);
        actor.SetGuidedTrekSpeed(TrekSpeed.Stationary);
        Step(navigation, physics, actor);
        AssertAcceptedPose(actor, start + Vector2d.Right * Fixed64.FromFraction(3, 16));
        Assert.Equal(Vector2d.Zero, actor.Velocity);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void GuidedWall_ShouldHoldInwardTravelThenAcceptAnExplicitTangent(PathAlgorithm algorithm, bool corner)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishCorridor(world, navigation, physics);
        var start = Vector2d.Forward;
        var wall = AddBox(physics, start + Vector2d.Right * Fixed64.FromFraction(3, 4), new Vector2d(1, 4), HostY);
        if (corner)
            AddBox(physics, start + Vector2d.Forward * Fixed64.FromFraction(3, 4), new Vector2d(4, 1), HostY);
        using var actor = CreateActor(navigation, physics, FirstId, start, Fixed64.Quarter, NavigatorModules.Steering);
        using var peer = CreateActor(navigation, physics, SecondId, new Vector2d(4, 1), Fixed64.Quarter);
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplyGuidedTrekRequest(Cell(2), Policy.Key, algorithm, Budget));
        var inward = Vector2d.Right * Fixed64.Eighth;
        var tangent = -Vector2d.Forward * Fixed64.Eighth;

        Vector2d Resolve(Vector2d? host = null)
        {
            Vector2d suggested = default;
            actor.SelectHostDisplacement = delta =>
            {
                suggested = delta;
                return host ?? delta;
            };
            navigation.Simulate();
            physics.Simulate();
            actor.Simulate(Fixed64.Eighth);
            peer.Simulate();
            Assert.Equal(actor.Pose.Center + (host ?? suggested), actor.Body.Agent.Transform.WorldPositionXZ);
            physics.LateSimulate();
            actor.LateSimulate();
            peer.LateSimulate();
            navigation.LateSimulate();
            AssertAcceptedPose(peer, new Vector2d(4, 1));
            AssertAcceptedPose(actor, actor.Body.Position);
            Assert.False(actor.HasArrived);
            Assert.Equal(Cell(0), actor.LastCommittedCell!.Value.Address);
            return suggested;
        }

        Assert.Equal(Vector2d.Zero, Resolve()); // accept the origin
        Assert.Equal(inward, Resolve());
        AssertAcceptedPose(actor, start);
        Assert.Equal(inward, Resolve(inward - tangent * Fixed64.Half));
        AssertAcceptedPose(actor, start);
        Assert.Equal(Vector2d.Zero, actor.Velocity);

        var bodyRecord = GravitasRecordSnapshot.Save(actor.Body, memoryPack: false);
        var actorRecord = GravitasRecordSnapshot.Save(actor, memoryPack: false);
        Assert.Equal(inward, Resolve(tangent));
        AssertAcceptedPose(actor, start + tangent);
        var acceptedVelocity = actor.Velocity;

        GravitasRecordSnapshot.Load(actor.Body, bodyRecord);
        GravitasRecordSnapshot.Load(actor, actorRecord);
        Assert.Equal(Vector2d.Zero, Resolve()); // reacquire the origin from the blocked pose
        AssertAcceptedPose(actor, start);
        Assert.Equal(inward, Resolve(tangent));
        AssertAcceptedPose(actor, start + tangent);
        Assert.Equal(acceptedVelocity, actor.Velocity);
        wall.Deactivate();
        var next = Resolve();
        Assert.True(next.X > Fixed64.Zero && next.Y > Fixed64.Zero);
        AssertAcceptedPose(actor, start + tangent + next);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuidedGroup_ShouldCommitDistinctFormationCellsThroughOneSharedResolve(bool crossScanCells)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        // Both actors advance two voxels along X, from 1 to 3 and from 3 to 5.
        var layout = crossScanCells ? new GridLayout(new GridDimensions(2, 3, 8)) : GridLayout.Default;
        PublishCorridor(world, navigation, physics, layout);
        AddPortalWalls(physics);
        using var first = CreateActor(navigation, physics, FirstId, new Vector2d(0, 1), Fixed64.Quarter);
        using var second = CreateActor(navigation, physics, SecondId, new Vector2d(2, 1), Fixed64.Quarter);
        const int groupId = 9;
        first.ApplyGuidedTrekRequest(Cell(3), Policy.Key, PathAlgorithm.AStar, Budget, groupId)
            .Should().Be(NavigationGuideStatus.Success);
        second.ApplyGuidedTrekRequest(Cell(3), Policy.Key, PathAlgorithm.FlowField, Budget, groupId)
            .Should().Be(NavigationGuideStatus.Success);
        first.MovementGroupId.Should().Be(groupId);
        second.MovementGroupId.Should().Be(groupId);

        for (int step = 0; step < 24 && (!first.HasArrived || !second.HasArrived); step++)
        {
            Step(navigation, physics, first, second);
            AssertAcceptedPose(first, new Vector2d(first.Body.Position.X, Fixed64.One));
            AssertAcceptedPose(second, new Vector2d(second.Body.Position.X, Fixed64.One));
            (second.Body.Position.X - first.Body.Position.X).Should().BeGreaterThanOrEqualTo(Fixed64.Half);
        }
        first.HasArrived.Should().BeTrue();
        second.HasArrived.Should().BeTrue();
        AssertAcceptedPose(first, new Vector2d(2, 1));
        AssertAcceptedPose(second, new Vector2d(4, 1));
        first.LastCommittedCell!.Value.Address.Should().Be(Cell(2));
        second.LastCommittedCell!.Value.Address.Should().Be(Cell(4));
        GravitasOccupancyAssertions.AssertHandoff(world, first, Cell(0).Index, Cell(2).Index, crossScanCells);
        GravitasOccupancyAssertions.AssertHandoff(world, second, Cell(2).Index, Cell(4).Index, crossScanCells);
        first.MovementGroupId.Should().Be(-1);
        second.MovementGroupId.Should().Be(-1);
    }

    [Theory]
    [InlineData(NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Motor | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.All)]
    public void MixedBatchCommitsTheResolvedPoseWithOrWithoutPropulsion(NavigatorModules modules)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishCorridor(world, navigation, physics);
        using var first = CreateActor(navigation, physics, FirstId, new Vector2d(0, 1), Fixed64.Quarter, modules);
        using var other = CreateActor(navigation, physics, SecondId, new Vector2d(4, 1), Fixed64.Quarter);
        bool propelled = (modules & NavigatorModules.Motor) == 0;
        bool guided = (modules & NavigatorModules.Steering) != 0;
        if (guided)
            first.ApplyGuidedTrekRequest(Cell(2), Policy.Key, PathAlgorithm.AStar, Budget)
                .Should().Be(NavigationGuideStatus.Success);

        int proposals = 0;
        if (propelled)
            first.SelectHostDisplacement = delta =>
            {
                proposals++;
                return guided ? delta : Vector2d.Right * Fixed64.Quarter;
            };

        // Guided actors spend the first frame accepting their origin.
        int frames = guided ? 9 : 8;
        for (int frame = 0; frame < frames; frame++)
        {
            navigation.Simulate();
            physics.Simulate();
            if (propelled)
                first.Simulate(Fixed64.Quarter);
            else
                first.Simulate(guided ? null : Vector2d.Right);
            first.HasPreparedFrame.Should().BeTrue();
            other.Simulate();
            physics.LateSimulate();
            first.LateSimulate();
            other.LateSimulate();
            navigation.LateSimulate();
            first.HasPreparedFrame.Should().BeFalse();
            AssertAcceptedPose(other, new Vector2d(4, 1));
        }
        proposals.Should().Be(propelled ? frames : 0);
        AssertAcceptedPose(first, new Vector2d(2, 1));
        first.LastCommittedCell!.Value.Address.Should().Be(Cell(2));
        if (guided)
            first.HasArrived.Should().BeTrue();
    }

    private static void PublishCorridor(GridWorld world, TrailblazerWorldContext navigation, GravitasWorldContext physics,
        GridLayout? layout = null)
    {
        Configure(navigation, physics);
        var grid = new GridConfiguration(new Vector3d(-1, 0, -1), new Vector3d(5, 1, 3), layout ?? GridLayout.Default);
        world.TryAddGrid(grid, out _).Should().BeTrue();
        var cell = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.Two);
        var builder = new NavigationMapBuilder(MapId, grid).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        for (int x = 0; x <= 4; x++)
            builder.AddCell(Cell(x).Index, cell);
        var policy = new NavigationAreaPolicyCommitOperation(Policy, 2, navigation.FrameCount + 1);
        navigation.Pathing.Admit(policy).Should().BeTrue();
        GravitasPlanarMapFixture.Publish(navigation, physics, builder.Build());
        policy.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
    }

    private static NavigationCellAddress Cell(int x) => new(MapId, new VoxelIndex(x + 1, 1, 2));

    private static void AddPortalWalls(GravitasWorldContext physics)
    {
        AddBox(physics, new Vector2d(2, 0), new Vector2d(3, 1), HostY);
        AddBox(physics, new Vector2d(2, 2), new Vector2d(3, 1), HostY);
    }

    private static GravitasNavigator2D CreateActor(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        Guid id, Vector2d center, Fixed64 radius, NavigatorModules modules = NavigatorModules.All)
    {
        var body = CreateKinematic(physics, center, HostY, new LSCircleCollider2D(radius));
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, radius, Fixed64.Zero,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var settings = NavigationMotorSettings2D.TopDown((Fixed64)4);
        return new GravitasNavigator2D(navigation, body, MapId, id, profile, settings, modules: modules);
    }

    private static Vector2d Step(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        GravitasNavigator2D first, GravitasNavigator2D? second = null, Vector2d? firstMove = null)
    {
        navigation.Simulate();
        physics.Simulate();
        first.Simulate(firstMove);
        second?.Simulate();
        Vector2d firstTarget = first.Body.Agent.Transform.WorldPositionXZ;
        physics.LateSimulate();
        first.LateSimulate();
        second?.LateSimulate();
        navigation.LateSimulate();
        return firstTarget;
    }

    private static void AssertAcceptedPose(GravitasNavigator2D navigator, Vector2d expected)
    {
        navigator.Body.Position.Should().Be(expected);
        navigator.Body.Collider.Center.Should().Be(expected);
        navigator.Pose.Center.Should().Be(expected);
        navigator.Pose.RotationRadians.Should().Be(navigator.Body.Rotation);
        navigator.Body.Agent.Transform.WorldPosition.Should().Be(expected.ToVector3d(HostY));
    }
}
