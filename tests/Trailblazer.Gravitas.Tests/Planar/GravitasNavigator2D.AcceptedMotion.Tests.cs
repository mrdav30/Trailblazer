using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Queries;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Gravitas.Tests.Support.GravitasPlanarPhysicsFixture;

namespace Trailblazer.Gravitas.Tests;

public sealed partial class GravitasNavigator2DAcceptedMotionTests
{
    private const string MapId = "planar-wall";
    private static readonly Fixed64 HostY = (Fixed64)7;
    private static readonly NavigationAgentProfile2D CircleProfile = new(NavigationMode2D.TopDown,
        Fixed64.Half, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero,
        TraversalMedia.Solid, TraversalCapability.None);

    [Fact]
    public void TopDownFlight_AcceleratesFromWallClippingAndEndsOnCapabilityLoss()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        var wall = AddBox(physics, Vector2d.Zero, new Vector2d(1, 4), HostY);
        var body = CreateCircle(physics, -Vector2d.Right * Fixed64.FromFraction(3, 2));
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.One))
            .WithFly(new FlyLocomotion2D((Fixed64)12, (Fixed64)64));
        using var actor = new GravitasNavigator2D(profile, navigation, body, MapId,
            new Guid("47e86613-079a-4664-ae5b-741d81006ad7"), WithCapabilities(TraversalCapability.Fly));

        var flight = default(TrekRequest2D).WithFlight(Vector2d.Right, true);
        AssertWallRestart(navigation, physics, actor, wall, flight);
        actor.LastSupportQueryWork.Should().BeNull();
        actor.TryReplaceNavigationProfile(WithCapabilities(TraversalCapability.Fly | TraversalCapability.Jump))
            .Should().Be(NavigationProfileReplacementStatus.Applied);
        actor.Motor.Handler.Fly!.IsFlying.Should().BeTrue();
        actor.TryReplaceNavigationProfile(CircleProfile).Should().Be(NavigationProfileReplacementStatus.Applied);
        actor.Motor.Handler.Fly.IsFlying.Should().BeFalse();
        AssertHorizontalStep(navigation, physics, actor, flight, requested: 0, accepted: 0);
    }

    private static NavigationAgentProfile2D WithCapabilities(TraversalCapability capabilities) => new(
        NavigationMode2D.TopDown, CircleProfile.Radius, default, default, default, default,
        TraversalMedia.Solid, capabilities);

    [Fact]
    public void TopDownSwim_ReadsExposureAtAcceptedWallPosesAndLosesControlWithoutLosingBreathTime()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        var wall = AddBox(physics, Vector2d.Zero, new Vector2d(1, 4), HostY);
        var body = CreateCircle(physics, -Vector2d.Right * Fixed64.FromFraction(3, 2));
        var samples = 0;
        using var actor = new GravitasNavigator2D(navigation, body, MapId,
            new Guid("b9a7777b-1d9e-4141-a61a-512461128a92"), WithCapabilities(TraversalCapability.Swim),
            NavigationMotorSettings2D.TopDown(Fixed64.One), waterContact: pose =>
            {
                samples++;
                pose.Center.Should().Be(body.Position);
                return NavigationWaterContact2D.TopDown(submerged: true);
            });
        var water = new WaterLocomotion2D((Fixed64)12, (Fixed64)64, waterDragFactor: Fixed64.Zero);
        actor.SetLocomotionProfile(actor.Motor.Handler.Profile.WithWater(water));
        actor.RefreshSupport();
        var swim = default(TrekRequest2D).WithSwim(Vector2d.Right);
        AssertWallRestart(navigation, physics, actor, wall, swim);
        samples.Should().Be(5);
        water.IsSwimming.Should().BeTrue();
        water.UnderwaterTimer.Should().Be(Fixed64.Quarter);
        actor.LastCommittedCell!.Value.Medium.Should().Be(TraversalMedium.Solid);

        actor.TryReplaceNavigationProfile(CircleProfile).Should().Be(NavigationProfileReplacementStatus.Applied);
        water.IsSwimming.Should().BeFalse();
        actor.RefreshSupport();
        AssertHorizontalStep(navigation, physics, actor, swim, requested: 0, accepted: 0);
        water.IsSwimming.Should().BeFalse();
        water.IsDiving.Should().BeTrue();
        water.UnderwaterTimer.Should().Be(Fixed64.FromFraction(5, 16));
    }

    [Fact]
    public void TopDownWall_ShouldCommitOnlyThePoseAcceptedByGravitas()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);

        AddBox(physics, Vector2d.Zero, new Vector2d(1, 4), (Fixed64)99);
        Vector2d start = -Vector2d.Right * (Fixed64)4;
        SolidBody2D body = CreateCircle(physics, start);
        using var navigator = CreateNavigator(navigation, body,
            new Guid("d42827f4-46e6-41d6-86ba-145eeec65a41"), (Fixed64)128);

        navigation.Simulate();
        physics.Simulate();
        navigator.PrepareFrameMotion(Vector2d.Right);

        body.Agent.Transform.WorldPosition.Should().Be(new Vector3d((Fixed64)4, HostY, Fixed64.Zero));
        body.Position.Should().Be(start);
        navigator.Pose.Center.Should().Be(start);

        physics.LateSimulate();
        navigator.CommitFrameMotion();
        navigation.LateSimulate();

        Vector2d accepted = -Vector2d.Right;
        body.Position.Should().Be(accepted);
        body.Collider.Center.Should().Be(accepted);
        body.Agent.Transform.WorldPosition.Should().Be(new Vector3d(-Fixed64.One, HostY, Fixed64.Zero));
        navigator.Pose.Center.Should().Be(accepted);
        navigator.Pose.RotationRadians.Should().Be(body.Rotation);
        navigator.Velocity.Should().Be(Vector2d.Right * (Fixed64)48);
        navigator.SupportStatus.Should().Be(NavigationSupportStatus.NotApplicable);
        navigator.LastCommittedCell!.Value.Address.Should().Be(new NavigationCellAddress(MapId, new VoxelIndex(15, 0, 16)));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TopDownRejectedTurnRetriesBeforeItsSuccessorWhileTravelResolvesIndependently(bool memoryPack)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        AddBox(physics, new Vector2d(2, 0), new Vector2d(1, 4), HostY);
        var body = CreateCircle(physics, Vector2d.Zero);
        using var navigator = CreateNavigator(navigation, body,
            new Guid("d42827f4-46e6-41d6-86ba-145eeec65a41"), (Fixed64)16);
        navigator.FaceMovement = false;
        var turn = navigator.Turning;
        turn.RetargetTurnDirection(Fixed64.Zero, new Vector2d(2, 1));
        turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Forward);

        navigation.Simulate();
        physics.Simulate();
        navigator.PrepareFrameMotion(Vector2d.Right);
        body.Agent.Transform.WorldRotationXZRadians.Should().BeGreaterThan(Fixed64.Zero);
        // The host allows travel to the wall but holds the actor's orientation.
        body.Agent.Transform.LocalRotation = FixedQuaternion.Identity;
        physics.LateSimulate();
        navigator.CommitFrameMotion();
        navigation.LateSimulate();
        navigator.Pose.Should().Be(new NavigationPose2D(Vector2d.Right, Fixed64.Zero));
        turn.TargetReached.Should().BeFalse();
        turn.HasPendingTurn.Should().BeTrue();

        var bodyRecord = GravitasRecordSnapshot.Save(body, memoryPack);
        var navigatorRecord = GravitasRecordSnapshot.Save(navigator, memoryPack);
        var uninterrupted = FinishTurns();
        GravitasRecordSnapshot.Load(body, bodyRecord);
        GravitasRecordSnapshot.Load(navigator, navigatorRecord);
        Assert.Equal(uninterrupted, FinishTurns());

        (NavigationPose2D Retry, NavigationPose2D Successor) FinishTurns()
        {
            // A non-cardinal yaw passes through Gravitas's quaternion conversion.
            AssertHorizontalStep(navigation, physics, navigator, default, requested: 0, accepted: 0);
            var retry = navigator.Pose;
            retry.RotationRadians.Should().Be(body.Rotation);
            body.Rotation.Should().BeGreaterThan(Fixed64.Zero);
            turn.TargetReached.Should().BeTrue();
            turn.HasPendingTurn.Should().BeTrue();

            AssertHorizontalStep(navigation, physics, navigator, new TrekRequest2D(Vector2d.Right, false),
                requested: 16, accepted: 0);
            navigator.Pose.RotationRadians.Should().Be(body.Rotation);
            body.Rotation.Should().BeLessThan(Fixed64.Zero);
            turn.HasPendingTurn.Should().BeFalse();
            turn.TargetReached.Should().BeTrue();
            return (retry, navigator.Pose);
        }
    }

    [Fact]
    public void FinalStepWithTheSameQuaternionAsThePriorAngleReleasesTheQueue()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        var body = CreateCircle(physics, Vector2d.Zero);
        using var navigator = CreateNavigator(navigation, body,
            new Guid("ac3b5d10-65e1-4e31-bc74-038fad66a61f"), Fixed64.One);
        var turn = navigator.Turning;
        // This first step projects to one raw unit below the goal. Both angles
        // encode the same quaternion, so Gravitas retains its preceding scalar.
        turn.RetargetTurnDirection(Fixed64.Zero, new Vector2d(2, 1), Fixed64.FromRaw(1991358294L * 16));
        turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Forward);
        AssertHorizontalStep(navigation, physics, navigator, default, 0, 0);
        Assert.False(turn.TargetReached);
        var previous = body.Rotation;
        Assert.Equal(previous + Fixed64.MinIncrement, turn.TargetRotationRadians);
        AssertHorizontalStep(navigation, physics, navigator, default, 0, 0);
        Assert.Equal(previous, body.Rotation);
        Assert.Equal(previous, navigator.Pose.RotationRadians);
        Assert.True(turn.TargetReached);
        AssertHorizontalStep(navigation, physics, navigator, default, 0, 0);
        Assert.False(turn.HasPendingTurn);
        Assert.True(body.Rotation < Fixed64.Zero);
    }

    [Theory]
    [InlineData(3, 7)]
    [InlineData(-21, 10)]
    public void InterpolatedTurnCanFinishWhenItsLastStepsAreSmallerThanQuaternionConversionError(int x, int y)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        var body = CreateCircle(physics, Vector2d.Zero);
        using var navigator = CreateNavigator(navigation, body,
            new Guid("27442969-37c5-4db4-8c7d-9ebb726881bd"), Fixed64.One);
        navigator.Turning.Settings = TurnSettings.Interpolated(Fixed64.One);
        navigator.Turning.RetargetTurnDirection(Fixed64.Zero, new Vector2d(x, y));
        // At 16 Hz, (15/16)^256 of the initial angle is below the final snap.
        for (int frame = 0; frame < 256 && !navigator.Turning.TargetReached; frame++)
            AssertHorizontalStep(navigation, physics, navigator, default, 0, 0);
        Assert.True(navigator.Turning.TargetReached);
        Assert.Equal(body.Rotation, navigator.Pose.RotationRadians);
        Assert.True(NavTurning2D.IsAligned(body.Rotation, new Vector2d(x, y)));
    }

    [Fact]
    public void TopDownMove_RampsFromClippedVelocityAndRestartsAfterAWallStop()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        var wall = AddBox(physics, Vector2d.Zero, new Vector2d(1, 4), HostY);
        var body = CreateCircle(physics, -Vector2d.Right * Fixed64.FromFraction(3, 2));
        using var navigator = CreateNavigator(navigation, body,
            new Guid("bc88e928-c4e5-41ae-b1c1-183dd90b24a6"), (Fixed64)12);
        navigator.SetLocomotionProfile(navigator.Motor.Handler.Profile.WithMove(
            new MoveLocomotion2D((Fixed64)64, (Fixed64)16, (Fixed64)32, (Fixed64)8)));

        AssertWallRestart(navigation, physics, navigator, wall, new TrekRequest2D(Vector2d.Right, false));
        AssertHorizontalStep(navigation, physics, navigator, new TrekRequest2D(Vector2d.Zero, false),
            requested: 2, accepted: 2);
        AssertHorizontalStep(navigation, physics, navigator, default, requested: 0, accepted: 0);
    }

    private static void AssertWallRestart(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        GravitasNavigator2D navigator, LSAABBoxCollider2D wall, TrekRequest2D input)
    {
        // Each motor gains 4 units/s per frame. Only accepted travel can carry over.
        AssertHorizontalStep(navigation, physics, navigator, input, requested: 4, accepted: 4);
        AssertHorizontalStep(navigation, physics, navigator, input, requested: 8, accepted: 4);
        AssertHorizontalStep(navigation, physics, navigator, input, requested: 8, accepted: 0);
        navigator.Pose.Center.Should().Be(-Vector2d.Right);
        wall.Deactivate();
        AssertHorizontalStep(navigation, physics, navigator, input, requested: 4, accepted: 4);
    }

    private static void AssertHorizontalStep(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        GravitasNavigator2D navigator, TrekRequest2D input, int requested, int accepted)
    {
        var previous = navigator.Pose.Center;
        navigation.Simulate();
        physics.Simulate();
        navigator.PrepareFrameMotion(input);
        navigator.Body.Agent.Transform.WorldPositionXZ.Should()
            .Be(previous + Vector2d.Right * Fixed64.FromFraction(requested, 16));
        physics.LateSimulate();
        navigator.CommitFrameMotion();
        navigation.LateSimulate();
        navigator.Velocity.Should().Be(Vector2d.Right * (Fixed64)accepted);
        navigator.Pose.Center.Should().Be(previous + Vector2d.Right * Fixed64.FromFraction(accepted, 16));
        navigator.Body.Position.Should().Be(navigator.Pose.Center);
    }

    [Fact]
    public void TopDownBatch_ShouldPrepareAllActorsBeforeOneSharedResolve()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);

        Vector2d firstStart = new(-4, -4);
        Vector2d secondStart = new(4, 4);
        SolidBody2D firstBody = CreateCircle(physics, firstStart);
        SolidBody2D secondBody = CreateCircle(physics, secondStart);
        using var first = CreateNavigator(navigation, firstBody,
            new Guid("d42827f4-46e6-41d6-86ba-145eeec65a41"), (Fixed64)16);
        using var second = CreateNavigator(navigation, secondBody,
            new Guid("d42827f4-46e6-41d6-86ba-145eeec65a42"), (Fixed64)16);
        first.ConfigureSupportQueryBudget(default, new PhysicsQueryScratch(0, 0));

        navigation.Simulate();
        physics.Simulate();
        first.PrepareFrameMotion(Vector2d.Right);
        second.PrepareFrameMotion(Vector2d.Forward);
        firstBody.Position.Should().Be(firstStart);
        secondBody.Position.Should().Be(secondStart);

        physics.LateSimulate();
        firstBody.Position.Should().Be(firstStart + Vector2d.Right);
        secondBody.Position.Should().Be(secondStart + Vector2d.Forward);
        first.Pose.Center.Should().Be(firstStart);
        second.Pose.Center.Should().Be(secondStart);

        first.CommitFrameMotion();
        second.CommitFrameMotion();
        navigation.LateSimulate();
        first.Pose.Center.Should().Be(firstBody.Position);
        second.Pose.Center.Should().Be(secondBody.Position);
        first.Pose.RotationRadians.Should().Be(firstBody.Rotation);
        second.Pose.RotationRadians.Should().Be(secondBody.Rotation);
        first.SupportStatus.Should().Be(NavigationSupportStatus.NotApplicable);
        first.LastSupportQueryExecutionStatus.Should().BeNull();
        first.LastSupportQueryWork.Should().BeNull();
        second.Pose.RotationRadians.Should().BeGreaterThan(Fixed64.Zero);
        firstBody.Agent.Transform.WorldPosition.Y.Should().Be(HostY);
        secondBody.Agent.Transform.WorldPosition.Y.Should().Be(HostY);
    }

    [Fact]
    public void TopDownCorner_ShouldHoldInwardMotionAndAcceptExplicitTangentAndRetreat()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        AddBox(physics, new Vector2d(1, 0), new Vector2d(1, 4), Fixed64.Zero);
        AddBox(physics, new Vector2d(0, 1), new Vector2d(4, 1), Fixed64.Zero);
        SolidBody2D body = CreateCircle(physics, Vector2d.Zero);
        using var navigator = CreateNavigator(navigation, body,
            new Guid("d42827f4-46e6-41d6-86ba-145eeec65a41"), (Fixed64)4);
        int cellEntries = 0;
        navigator.CommittedCellChanged += _ => cellEntries++;

        var inward = new Vector2d(Fixed64.Half, Fixed64.Half);
        for (int frame = 0; frame < 8; frame++)
            Step(inward, inward * Fixed64.Quarter, Vector2d.Zero, Vector2d.Zero);

        Vector2d tangent = -Vector2d.Forward * Fixed64.Quarter;
        Step(-Vector2d.Forward, tangent, tangent, -Vector2d.Forward * (Fixed64)4);
        Vector2d retreat = tangent - Vector2d.Right * Fixed64.Quarter;
        Step(-Vector2d.Right, retreat, retreat, -Vector2d.Right * (Fixed64)4);
        cellEntries.Should().Be(1);

        void Step(Vector2d input, Vector2d target, Vector2d accepted, Vector2d velocity)
        {
            navigation.Simulate();
            physics.Simulate();
            navigator.PrepareFrameMotion(input);
            body.Agent.Transform.WorldPosition.Should().Be(target.ToVector3d(HostY));
            physics.LateSimulate();
            navigator.CommitFrameMotion();
            navigation.LateSimulate();

            navigator.Pose.Center.Should().Be(accepted);
            navigator.Pose.RotationRadians.Should().Be(body.Rotation);
            navigator.Velocity.Should().Be(velocity);
            body.Position.Should().Be(accepted);
            body.Collider.Center.Should().Be(accepted);
            body.Agent.Transform.WorldPosition.Should().Be(accepted.ToVector3d(HostY));
            navigator.LastCommittedCell!.Value.Address.Should().Be(new NavigationCellAddress(MapId, new VoxelIndex(16, 0, 16)));
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public void TopDownCommit_ShouldRejectMissingRepeatedOrStalePhysicsPass(int passes, bool advancePhysics)
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        SolidBody2D body = CreateCircle(physics, Vector2d.Zero);
        using var navigator = CreateNavigator(navigation, body,
            new Guid("d42827f4-46e6-41d6-86ba-145eeec65a41"), (Fixed64)16);

        navigation.Simulate();
        physics.Simulate();
        navigator.PrepareFrameMotion(Vector2d.Right);
        for (int i = 0; i < passes; i++)
            physics.LateSimulate();
        if (advancePhysics)
            physics.Simulate();

        Action commit = navigator.CommitFrameMotion;
        commit.Should().Throw<InvalidOperationException>();
        navigator.Pose.Center.Should().Be(Vector2d.Zero);
        navigator.Velocity.Should().Be(Vector2d.Zero);
        navigator.LastCommittedCell.Should().BeNull();
        commit.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TopDownPosture_ShouldResizeTheCenteredCircleInPlace()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        var start = new Vector2d(-3, 2);
        SolidBody2D body = CreateCircle(physics, start);
        using var navigator = CreateNavigator(navigation, body,
            new Guid("d42827f4-46e6-41d6-86ba-145eeec65a41"), (Fixed64)16);
        LSCollider2D collider = body.Collider;
        var smaller = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);

        navigator.TryReplaceNavigationProfile(smaller).Should().Be(NavigationProfileReplacementStatus.Applied);
        navigator.NavigationProfile.Should().Be(smaller);
        body.Collider.Should().BeSameAs(collider);
        body.Collider.Should().BeOfType<LSCircleCollider2D>().Which.Radius.Should().Be(smaller.Radius);
        body.Position.Should().Be(start);
        navigator.Pose.Center.Should().Be(start);
        body.Agent.Transform.WorldPosition.Should().Be(start.ToVector3d(HostY));
    }

    [Fact]
    public void Binding_ShouldRejectParentedTransformsAndMismatchedColliderFamilies()
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext navigation = TrailblazerWorldContext.Attach(world);
        using GravitasWorldContext physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        SolidBody2D body = CreateCircle(physics, Vector2d.Zero);
        var id = new Guid("d42827f4-46e6-41d6-86ba-145eeec65a41");
        var settings = NavigationMotorSettings2D.TopDown(Fixed64.One);
        var sideView = new NavigationAgentProfile2D(NavigationMode2D.SideView, Fixed64.Half,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Half, TraversalMedia.Solid, TraversalCapability.None);

        Action bindCapsule = () => new GravitasNavigator2D(navigation, body, MapId, id, sideView, settings,
            supportProbeDistance: Fixed64.Quarter);
        bindCapsule.Should().Throw<ArgumentException>().WithParameterName("body");

        body.Agent.Transform.SetParentKeepingLocal(new FixedTransform(Vector3d.Zero,
            FixedQuaternion.Identity, Vector3d.One));
        Action bindCircle = () => CreateNavigator(navigation, body, id, Fixed64.One);
        bindCircle.Should().Throw<ArgumentException>().WithParameterName("body");
        body.Agent.Transform.SetParentKeepingLocal(null);
        using var navigator = CreateNavigator(navigation, body, id, Fixed64.One);
        navigator.Body.Should().BeSameAs(body);
    }

    private static void PublishPlanarMap(GridWorld world, TrailblazerWorldContext navigation, GravitasWorldContext physics)
    {
        Configure(navigation, physics);
        var grid = new GridConfiguration(new Vector3d(-16, 0, -16), new Vector3d(16, 0, 16));
        world.TryAddGrid(grid, out _).Should().BeTrue();
        var open = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default, Fixed64.Zero,
            Fixed64.One, Fixed64.One);
        var builder = new NavigationMapBuilder(MapId, grid)
            .SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Zero).SetDefaultCell(open);
        GravitasPlanarMapFixture.Publish(navigation, physics, builder.Build());
    }

    private static SolidBody2D CreateCircle(GravitasWorldContext context, Vector2d center) =>
        CreateKinematic(context, center, HostY, new LSCircleCollider2D(CircleProfile.Radius));

    private static GravitasNavigator2D CreateNavigator(TrailblazerWorldContext context, SolidBody2D body, Guid id,
        Fixed64 speed)
    {
        var navigator = new GravitasNavigator2D(context, body, MapId, id, CircleProfile,
            NavigationMotorSettings2D.TopDown(speed));
        navigator.Turning.Settings = TurnSettings.AngularSpeed(Fixed64.Pi * (Fixed64)16);
        return navigator;
    }
}
