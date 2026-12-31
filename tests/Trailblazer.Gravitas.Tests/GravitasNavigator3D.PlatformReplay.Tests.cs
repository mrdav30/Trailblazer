using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas.Queries;
using Gravitas.Support;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DPlatformReplayTests
{
    private readonly ITestOutputHelper _output;

    public GravitasNavigator3DPlatformReplayTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void InterleavedWorldsCarryEachRiderOnceAndLeaveMotorlessTravelToTheHost()
    {
        using var first = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var second = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        second.Trailblazer.SetFrameRate(16);
        second.Gravitas.SetFrameRate(16);
        using var rider = first.CreateActor(carrierIdResolver: _ => 71);
        using var vehicle = first.CreateActor(first.EndRoot, carrierIdResolver: _ => 71, modules: NavigatorModules.Turning);
        using var peer = second.CreateActor(carrierIdResolver: _ => 71);
        using var truck = second.CreateActor(second.EndRoot, carrierIdResolver: _ => 71, modules: NavigatorModules.Turning);
        var scratch = new PhysicsQueryScratch(128, 16);
        var budget = new PhysicsQueryBudget(8192, 8192, 8192);
        peer.Navigator.ConfigureSupportQueryBudget(budget, scratch);
        truck.Navigator.ConfigureSupportQueryBudget(budget, scratch);
        var actors = new[] { rider, vehicle, peer, truck };
        foreach (var actor in actors)
        {
            var navigator = actor.Navigator;
            navigator.Turning!.RetargetTurnDirection(navigator.Forward, Vector3d.Forward, Fixed64.One);
        }

        Step();
        var east = Vector3d.Right * first.Trailblazer.DeltaTime;
        var west = Vector3d.Left * second.Trailblazer.DeltaTime;
        first.SupportTransform!.LocalPosition += east;
        second.SupportTransform!.LocalPosition += west;
        Step();
        Assert.Equal(first.StartRoot, rider.Navigator.Position);
        Assert.Equal(second.StartRoot, peer.Navigator.Position);

        // The motors consume the sampled carry on the next proposal.
        // Only the first host supplies that travel to its motorless peer.
        vehicle.Navigator.SelectHostDisplacement = _ => east;
        Step();
        Assert.Equal(first.StartRoot + east, rider.Navigator.Position);
        Assert.Equal(first.EndRoot + east, vehicle.Navigator.Position);
        Assert.Equal(second.StartRoot + west, peer.Navigator.Position);
        Assert.Equal(second.EndRoot, truck.Navigator.Position);
        Assert.Null(vehicle.Navigator.LastSupportQueryExecutionStatus);
        Assert.Equal(PhysicsQueryExecutionStatus.Completed, truck.Navigator.LastSupportQueryExecutionStatus);

        void Step()
        {
            first.Prepare(rider, vehicle);
            second.Prepare(peer, truck);
            second.Resolve(truck, peer);
            Assert.True(rider.Navigator.HasPreparedFrame);
            Assert.True(vehicle.Navigator.HasPreparedFrame);
            first.Resolve(rider, vehicle);
            foreach (var actor in actors)
            {
                Assert.Equal(NavigationSupportStatus.Found, actor.Navigator.SupportStatus);
                Assert.Equal(actor.Body.Position3d, actor.Navigator.Position);
                Assert.Equal(actor.Body.Rotation, actor.Navigator.Rotation);
                Assert.Equal(FixedQuaternion.Identity, actor.Navigator.Rotation);
                Assert.True(actor.Navigator.Turning!.TargetReached);
                Assert.False(actor.Navigator.HasPreparedFrame);
            }
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SharedTakeoffRequestsCarryOnceAndOnlyTheAirborneRiderKeepsMomentum(bool memoryPack)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        var profile = new NavigationAgentProfile(world.Profile.Shape, default, default,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Jump);
        using var blocked = world.CreateActor(profile: profile, carrierIdResolver: _ => 71);
        using var free = world.CreateActor(world.EndRoot, profile: profile, carrierIdResolver: _ => 71);
        blocked.Body.Collider.IgnoredCollisionLayers = PhysicsLayerMask.None;
        free.Body.Collider.IgnoredCollisionLayers = PhysicsLayerMask.None;
        world.AddBox(world.StartRoot + Vector3d.Up, Vector3d.One);
        blocked.Navigator.PlatformTransfer = free.Navigator.PlatformTransfer = MotionTransfer.PermaTransfer;
        var grounded = blocked.Navigator.Motor!.Handler;
        var rising = free.Navigator.Motor!.Handler;

        // Gravitas publishes the shifted anchor at commit. It drives the next prepared target.
        world.Step(blocked, free);
        var carry = Vector3d.Right / 32;
        world.SupportTransform!.LocalPosition += carry;
        world.Step(blocked, free);
        grounded.Forces.GravityForce = rising.Forces.GravityForce = (Fixed64)8;
        grounded.Jump!.BaseJumpHeight = rising.Jump!.BaseJumpHeight = Fixed64.One;
        blocked.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        free.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        world.Prepare(blocked, free);
        var takeoff = carry + Vector3d.Up / 8;
        Assert.Equal(world.StartRoot + takeoff, blocked.NavigatorRequestedPosition);
        Assert.Equal(world.EndRoot + takeoff, free.NavigatorRequestedPosition);
        Assert.Throws<InvalidOperationException>(() => free.Navigator.PlatformTransfer = MotionTransfer.None);
        Assert.Equal(MotionTransfer.PermaTransfer, free.Navigator.PlatformTransfer);
        world.Resolve(blocked, free);

        // The ceiling touches the rider at the start of the sweep. CCD clips the entire segment.
        Assert.Equal(world.StartRoot, blocked.Body.Position3d);
        Assert.Equal(blocked.Body.Position3d, blocked.Navigator.Position);
        Assert.Equal(0, grounded.JumpCount);
        Assert.Equal(Vector3d.Zero, grounded.Platform.FramePlatformVelocity);
        Assert.Equal(71, grounded.Platform.ActivePlatform!.Value.Id);
        Assert.Equal(world.EndRoot + takeoff, free.Body.Position3d);
        Assert.Equal(1, rising.JumpCount);
        Assert.Null(rising.Platform.ActivePlatform);
        var launch = free.Navigator.Motor!.CurrentState;
        Assert.Null(launch.GroundState);
        Assert.Equal(71, launch.PreviousState?.GroundState?.Platform.Id);
        Assert.Equal(Vector3d.Right, rising.Platform.FramePlatformVelocity);

        // Resume a detached actor in a world without the original collider.
        using var replay = new GravitasNavigatorScenarioFixture(addWall: false);
        for (int frame = 0; frame < 3; frame++)
            replay.Step();
        using var restored = replay.CreateActor(free.Body.Position3d, profile: profile);
        restored.Navigator.PlatformTransfer = MotionTransfer.PermaTransfer;
        GravitasRecordSnapshot.Load(restored.Body, GravitasRecordSnapshot.Save(free.Body, memoryPack));
        GravitasRecordSnapshot.Load(restored.Navigator, GravitasRecordSnapshot.Save(free.Navigator, memoryPack));
        for (int frame = 1; frame <= 4; frame++)
        {
            world.Step(blocked, free);
            replay.Step(restored);
            Assert.Equal(world.StartRoot.X, blocked.NavigatorRequestedPosition.X);
            Assert.Equal(world.StartRoot, blocked.Navigator.Position);
            Assert.Equal(world.EndRoot.X + (frame + 1) * carry.X, free.Navigator.Position.X);
            Assert.Equal(free.NavigatorRequestedPosition, restored.NavigatorRequestedPosition);
            Assert.Equal(free.Navigator.Position, restored.Navigator.Position);
            Assert.Equal(free.Body.Position3d, restored.Body.Position3d);
            Assert.Equal(free.Navigator.Velocity, restored.Navigator.Velocity);
            Assert.Equal(Vector3d.Zero, grounded.Platform.FramePlatformVelocity);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void ChangedPostureOnMovingPlatform_ShouldRestoreAndContinueTheExactTrace(bool memoryPack, bool boundedReplay)
    {
        _output.WriteLine($"platform replay memoryPack={memoryPack} boundedReplay={boundedReplay}: platform-position|navigator-request|host-request|accepted|velocity|local-attachment");
        using var sourceFixture = new GravitasProfileReplacementScenarioFixture(addSupport: true);
        using GravitasNavigatorActor source = sourceFixture.CreateActor(carrierIdResolver: _ => 71);
        source.Body.Collider.IgnoredCollisionLayers = PhysicsLayerMask.None;
        sourceFixture.Step(source);
        NavigationAgentProfile standing = source.Navigator.NavigationProfile;
        var compact = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Quarter),
            standing.MaxStepUp, standing.MaxDropDown,
            standing.AllowedMedia, standing.Capabilities);
        source.Navigator.TryReplaceNavigationProfile(compact).Should().Be(NavigationProfileReplacementStatus.Applied);
        for (int frame = 0; frame < 8; frame++)
        {
            MovePlatform(sourceFixture, frame);
            sourceFixture.Step(source);
        }
        source.Navigator.Motor!.Handler.Platform.ActivePlatform!.Value.Id.Should().Be(71);
        object bodySnapshot = GravitasRecordSnapshot.Save(source.Body, memoryPack);
        object navigatorSnapshot = GravitasRecordSnapshot.Save(source.Navigator, memoryPack);

        using var restoredFixture = new GravitasProfileReplacementScenarioFixture(addSupport: true);
        // Publish the checkpoint platform pose during the last world-only step so
        // the first resumed CCD step sees the same committed collider as the source.
        for (int frame = 0; frame < 8; frame++)
            restoredFixture.Step();
        restoredFixture.SupportTransform!.LocalPosition = sourceFixture.SupportTransform!.LocalPosition;
        restoredFixture.SupportTransform.LocalRotation = sourceFixture.SupportTransform.LocalRotation;
        restoredFixture.Step();
        using GravitasNavigatorActor restored = restoredFixture.CreateActor(
            profile: compact, carrierIdResolver: _ => 71);
        if (boundedReplay)
            restored.Navigator.ConfigureSupportQueryBudget(new PhysicsQueryBudget(8192, 8192, 8192),
                new PhysicsQueryScratch(128, 16));
        GravitasRecordSnapshot.Load(restored.Body, bodySnapshot);
        GravitasRecordSnapshot.Load(restored.Navigator, navigatorSnapshot);
        restored.Navigator.NavigationProfile.Should().Be(compact);
        restored.Body.Position3d.Should().Be(source.Body.Position3d);
        restored.Body.Rotation.Should().Be(source.Body.Rotation);
        restored.Navigator.Rotation.Should().Be(source.Navigator.Rotation);
        restored.Navigator.Forward.Should().Be(source.Navigator.Forward);
        restored.Navigator.Turning!.TargetReached.Should().Be(source.Navigator.Turning!.TargetReached);
        restored.Navigator.Turning.TargetRotation.Should().Be(source.Navigator.Turning.TargetRotation);

        for (int frame = 8; frame < 40; frame++)
        {
            MovePlatform(sourceFixture, frame);
            MovePlatform(restoredFixture, frame);
            sourceFixture.Step(source);
            restoredFixture.Step(restored);
            restored.Navigator.SupportStatus.Should().Be(NavigationSupportStatus.Found);
            restored.Navigator.LastSupportQueryExecutionStatus.Should().Be(boundedReplay
                ? PhysicsQueryExecutionStatus.Completed : null);
            restored.NavigatorRequestedPosition.Should().Be(source.NavigatorRequestedPosition, "replay frame {0}", frame);
            restored.Navigator.Position.Should().Be(source.Navigator.Position, "replay frame {0}", frame);
            restored.Navigator.Velocity.Should().Be(source.Navigator.Velocity, "replay frame {0}", frame);
            restored.Navigator.Rotation.Should().Be(source.Navigator.Rotation);
            restored.Body.Position3d.Should().Be(restored.Navigator.Position);
            restored.Navigator.Motor!.CurrentState.Medium.Should().Be(TraversalMedium.Solid);
            restored.Navigator.Motor.Handler.Platform.ActivePlatform!.Value.Id.Should().Be(71);
            var sourcePlatform = source.Navigator.Motor!.Handler.Platform;
            var restoredPlatform = restored.Navigator.Motor.Handler.Platform;
            restoredPlatform.ActivePlatform!.Value.Transform.Should().Be(sourcePlatform.ActivePlatform!.Value.Transform);
            restoredPlatform.ScoutLocalPoint.Should().Be(sourcePlatform.ScoutLocalPoint);
            restoredPlatform.ScoutLocalRotation.Should().Be(sourcePlatform.ScoutLocalRotation);
            GravitasMotionTrace.WriteFrame(_output, frame,
                restoredFixture.SupportTransform!.LocalPosition,
                restored.NavigatorRequestedPosition, restored.HostRequestedPosition,
                restored.Navigator.Position, restored.Navigator.Velocity, restoredPlatform.ScoutLocalPoint);
        }

        // Consume the last sampled platform transform, then check ordinary
        // frictional coasting without any displacement from the stationary carrier.
        for (int frame = 0; frame < 10; frame++)
        {
            if (frame == 2)
            {
                GravitasRecordSnapshot.Load(restored.Navigator, GravitasRecordSnapshot.Save(source.Navigator, memoryPack));
                restored.Navigator.SupportStatus.Should().Be(NavigationSupportStatus.NotApplicable);
                restored.Navigator.LastSupportQueryExecutionStatus.Should().BeNull();
                restored.Navigator.LastSupportQueryWork.Should().BeNull();
            }

            Vector3d coastingPosition = source.Navigator.Position
                + source.Navigator.Velocity * Fixed64.FromFraction(3, 4) * sourceFixture.Trailblazer.DeltaTime;
            sourceFixture.Step(source);
            restoredFixture.Step(restored);
            restored.Navigator.SupportStatus.Should().Be(NavigationSupportStatus.Found);
            restored.Navigator.LastSupportQueryExecutionStatus.Should().Be(boundedReplay
                ? PhysicsQueryExecutionStatus.Completed : null);
            restored.NavigatorRequestedPosition.Should().Be(source.NavigatorRequestedPosition, "stationary platform frame {0}", frame);
            restored.Navigator.Position.Should().Be(source.Navigator.Position, "stationary platform frame {0}", frame);
            restored.Navigator.Velocity.Should().Be(source.Navigator.Velocity);
            restored.Navigator.Rotation.Should().Be(source.Navigator.Rotation);
            if (frame < 2)
                continue;

            source.NavigatorRequestedPosition.Should().Be(coastingPosition, "stationary platform frame {0}", frame);
        }
        source.Dispose();
        restored.Dispose();
        sourceFixture.Gravitas.Physics.BodyCount.Should().Be(0);
        restoredFixture.Gravitas.Physics.BodyCount.Should().Be(0);
        sourceFixture.Gravitas.Physics.ColliderCount.Should().Be(1, "only the host platform remains");
        restoredFixture.Gravitas.Physics.ColliderCount.Should().Be(1);
    }

    private static void MovePlatform(GravitasNavigatorScenarioFixture fixture, int frame)
    {
        fixture.SupportTransform!.LocalPosition = new Vector3d(
            Fixed64.One + (Fixed64)(frame + 1) / (Fixed64)32,
            Fixed64.FromFraction(-3, 4), Fixed64.Zero);
        fixture.SupportTransform.LocalRotation = FixedQuaternion.FromAxisAngle(
            Vector3d.Up, (Fixed64)(frame + 1) * Fixed64.Pi / (Fixed64)128);
    }
}
