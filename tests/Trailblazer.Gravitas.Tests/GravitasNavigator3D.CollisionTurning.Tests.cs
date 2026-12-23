using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DCollisionTurningTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void VetoedWallTurnReplaysOnceWhenTheRestoredHostPermitsIt(bool memoryPack)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var replay = new GravitasNavigatorScenarioFixture(addWall: false);
        foreach (var scene in new[] { world, replay })
            scene.AddBox(new Vector3d(1, 0, 2), new Vector3d(6, 2, 1));
        using var actor = world.CreateActor(modules: NavigatorModules.Turning);
        var navigator = actor.Navigator;
        var turn = navigator.Turning!;
        turn.Settings = TurnSettings.Immediate;
        turn.CanTurnOnCollision = () => false;
        navigator.SelectHostDisplacement = _ => Vector3d.Forward * Fixed64.Two;
        world.Step(actor);
        Assert.Equal(world.StartRoot + Vector3d.Forward, navigator.Position);
        navigator.SelectHostDisplacement = null;
        world.Step(actor);
        Assert.False(turn.HasPendingTurn);

        replay.Step();
        replay.Step();
        using var restored = replay.CreateActor(navigator.Position, modules: NavigatorModules.Turning);
        int checks = 0;
        var resumed = restored.Navigator.Turning!;
        resumed.CanTurnOnCollision = () => { checks++; return true; };
        GravitasRecordSnapshot.Load(restored.Body, GravitasRecordSnapshot.Save(actor.Body, memoryPack));
        GravitasRecordSnapshot.Load(restored.Navigator, GravitasRecordSnapshot.Save(navigator, memoryPack));
        Assert.Equal(0, checks);

        turn.CanTurnOnCollision = null;
        world.Step(actor);
        replay.Step(restored);
        Assert.Equal(1, checks);
        Assert.True(turn.HasPendingTurn);
        Assert.True(resumed.HasPendingTurn);
        Assert.Equal(navigator.Rotation, restored.Navigator.Rotation);
        Assert.NotEqual(FixedQuaternion.Identity, navigator.Rotation);

        world.Step(actor);
        replay.Step(restored);
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
        Assert.Equal(navigator.Rotation, restored.Navigator.Rotation);
        Assert.Equal(restored.Body.Rotation, restored.Navigator.Rotation);
        Assert.True(resumed.TargetReached);
        Assert.False(resumed.HasPendingTurn);
        replay.Step(restored);
        Assert.Equal(1, checks);
    }

    [Fact]
    public void VerticalCorrectionAloneDoesNotTurnAGroundedStrafingActor()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor(rotation: FixedQuaternion.Identity, modules: NavigatorModules.Turning);
        var navigator = actor.Navigator;
        navigator.FaceMovement = false;
        var turn = navigator.Turning!;
        turn.Settings = TurnSettings.Immediate;
        int checks = 0;
        turn.CanTurnOnCollision = () => { checks++; return true; };
        var strafe = Vector3d.Right * Fixed64.Quarter;
        var down = Vector3d.Up * Fixed64.FromFraction(1, 16);
        navigator.SelectHostDisplacement = _ => strafe - down;
        world.Prepare(actor);
        var accepted = world.StartRoot + strafe;
        Assert.Equal(accepted - down, actor.NavigatorRequestedPosition);
        // The host's floor constraint removes the downward step before the shared solve.
        actor.Body.PositionTransform.LocalPosition = accepted;
        world.Resolve(actor);
        Assert.Equal(accepted, navigator.Position);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(TraversalMedium.Solid, navigator.LastCommittedCell!.Value.Medium);

        navigator.SelectHostDisplacement = null;
        world.Step(actor);
        Assert.Equal(0, checks);
        Assert.False(turn.HasPendingTurn);
        world.Step(actor);
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
    }

    [Fact]
    public void MotorlessBatchRetriesBlockedAndPartialCollisionTurnsFromAcceptedPoses()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        world.AddBox(new Vector3d(1, 0, 2), new Vector3d(6, 2, 1));
        using var blocked = world.CreateActor(modules: NavigatorModules.Turning);
        using var partial = world.CreateActor(world.EndRoot, modules: NavigatorModules.Turning);
        var first = blocked.Navigator;
        var second = partial.Navigator;
        first.Turning!.Settings = second.Turning!.Settings = TurnSettings.Immediate;
        first.SelectHostDisplacement = second.SelectHostDisplacement = _ => Vector3d.Forward * Fixed64.Two;

        world.Step(blocked, partial);
        Assert.Equal(world.StartRoot + Vector3d.Forward, first.Position);
        Assert.Equal(world.EndRoot + Vector3d.Forward, second.Position);
        Assert.False(first.Turning.HasPendingTurn);
        Assert.False(second.Turning.HasPendingTurn);
        first.SelectHostDisplacement = second.SelectHostDisplacement = null;
        world.Step(blocked, partial);
        Assert.True(first.Turning.HasPendingTurn);
        Assert.True(second.Turning.HasPendingTurn);

        world.Prepare(blocked, partial);
        Assert.Equal(FixedQuaternion.Identity, blocked.Body.RotationTransform.WorldRotation);
        Assert.Equal(FixedQuaternion.Identity, partial.Body.RotationTransform.WorldRotation);
        // The host limits yaw independently for each sphere in this batch.
        var start = first.Rotation;
        var midway = FixedQuaternion.FromDirection(Vector3d.Right + Vector3d.Forward);
        blocked.Body.RotationTransform.LocalRotation = start;
        partial.Body.RotationTransform.LocalRotation = midway;
        world.Resolve(blocked, partial);
        Assert.Equal(start, first.Rotation);
        Assert.Equal(partial.Body.Rotation, second.Rotation);
        Assert.True(NavTurning.IsAligned(second.Forward, Vector3d.Right + Vector3d.Forward));
        Assert.False(first.Turning.TargetReached);
        Assert.False(second.Turning.TargetReached);

        world.Step(blocked, partial);
        Assert.Equal(FixedQuaternion.Identity, first.Rotation);
        Assert.Equal(FixedQuaternion.Identity, second.Rotation);
        Assert.True(first.Turning.TargetReached);
        Assert.True(second.Turning.TargetReached);
    }

    [Fact]
    public void PartialWallAcceptance_ShouldDriveCollisionTurnOnTheFollowingIdleFrames()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            wallCenterX: Fixed64.FromFraction(515, 256));
        using GravitasNavigatorActor actor = fixture.CreateActor(
            rotation: FixedQuaternion.Identity);
        actor.Navigator.Motor!.Handler.Move.MaxSidewaysSpeed = Fixed64.Half;

        int divergenceFrame = -1;
        Vector3d requested = Vector3d.Zero;
        for (int frame = 0; frame < 128; frame++)
        {
            actor.Navigator.ApplyInputTrekRequest(
                Vector3d.Right,
                TrekSpeed.Fast,
                facingDirection: Vector3d.Forward);
            fixture.Prepare(actor);
            requested = actor.Body.PositionTransform.LocalPosition;
            fixture.Resolve(actor);

            if (requested != actor.Body.Position3d)
            {
                divergenceFrame = frame;
                break;
            }
        }

        divergenceFrame.Should().Be(88, "the accepted root ended at {0}", actor.Navigator.Position);
        requested.Should().Be(new Vector3d(
            Fixed64.FromFraction(89, 64),
            Fixed64.Zero,
            Fixed64.Zero));
        actor.Navigator.Position.Should().Be(new Vector3d(
            Fixed64.FromFraction(355, 256),
            Fixed64.Zero,
            Fixed64.Zero));
        actor.Navigator.Velocity.Should().Be(
            Vector3d.Right * Fixed64.FromFraction(3, 8));
        actor.Navigator.Velocity.Should().Be(
            (actor.Navigator.Position - actor.Navigator.LastPosition)
            * fixture.Trailblazer.InvDeltaTime);
        actor.Navigator.Rotation.Should().Be(FixedQuaternion.Identity);
        actor.Navigator.Turning!.TargetReached.Should().BeTrue();
        actor.Navigator.Turning.TargetRotation.Should().Be(FixedQuaternion.Identity);

        actor.Navigator.ApplyInputTrekRequest();
        fixture.Step(actor);

        actor.Navigator.Turning.TargetReached.Should().BeTrue();
        actor.Navigator.Turning.TargetRotation.Should().Be(FixedQuaternion.Identity);
        actor.Navigator.Rotation.Should().Be(FixedQuaternion.Identity);

        actor.Navigator.ApplyInputTrekRequest();
        fixture.Step(actor);

        actor.Navigator.Turning.TargetReached.Should().BeFalse();
        actor.Navigator.Turning.TargetRotation.Should().Be(
            FixedQuaternion.FromDirection(Vector3d.Right));
        actor.Navigator.Rotation.Should().NotBe(FixedQuaternion.Identity);
        actor.Navigator.Rotation.Should().Be(actor.Body.Rotation);
    }
}
