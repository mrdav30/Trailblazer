using System;
using FixedMathSharp;
using Gravitas;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Turning;
using Xunit;
using static Trailblazer.Gravitas.Tests.Support.GravitasPlanarPhysicsFixture;

namespace Trailblazer.Gravitas.Tests;

/// <content>Verifies collision turns against the accepted native planar pose.</content>
public sealed partial class GravitasNavigator2DAcceptedMotionTests
{
    [Fact]
    public void MotorlessBatchRetriesBlockedAndPartialCollisionTurnsFromAcceptedPoses()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        AddBox(physics, new Vector2d(1, 2), new Vector2d(6, 1), HostY);
        using var first = new GravitasNavigator2D(navigation, CreateCircle(physics, default), MapId,
            new Guid("1e14fc39-20c2-441f-b232-e6d33a9357a8"), CircleProfile, modules: NavigatorModules.Turning);
        using var second = new GravitasNavigator2D(navigation, CreateCircle(physics, new Vector2d(2, 0)), MapId,
            new Guid("eead115f-4ce3-45b5-80d8-ac31a3bbfa80"), CircleProfile, modules: NavigatorModules.Turning);
        first.Turning.Settings = second.Turning.Settings = TurnSettings.Immediate;
        first.HostDisplacement = second.HostDisplacement = _ => Vector2d.Forward * Fixed64.Two;

        Step();
        Assert.Equal(Vector2d.Forward, first.Pose.Center);
        Assert.Equal(new Vector2d(2, 1), second.Pose.Center);
        Assert.False(first.Turning.HasPendingTurn);
        Assert.False(second.Turning.HasPendingTurn);
        first.HostDisplacement = second.HostDisplacement = null;
        Step();
        Assert.True(first.Turning.HasPendingTurn);
        Assert.True(second.Turning.HasPendingTurn);

        Step(limitYaw: true);
        Assert.Equal(Fixed64.Zero, first.Pose.RotationRadians);
        Assert.Equal(second.Body.Rotation, second.Pose.RotationRadians);
        Assert.True(NavTurning2D.IsAligned(second.Body.Rotation, new Vector2d(1, 1)));
        Assert.False(first.Turning.TargetReached);
        Assert.False(second.Turning.TargetReached);

        Step();
        Assert.True(NavTurning2D.IsAligned(first.Body.Rotation, Vector2d.Forward));
        Assert.True(NavTurning2D.IsAligned(second.Body.Rotation, Vector2d.Forward));
        Assert.True(first.Turning.TargetReached);
        Assert.True(second.Turning.TargetReached);

        void Step(bool limitYaw = false)
        {
            navigation.Simulate();
            physics.Simulate();
            first.PrepareHostFrameMotion(default);
            second.PrepareHostFrameMotion(default);
            if (limitYaw)
            {
                var blocked = first.Body.Agent.Transform;
                var partial = second.Body.Agent.Transform;
                Assert.True(NavTurning2D.IsAligned(blocked.WorldRotationXZRadians, Vector2d.Forward));
                Assert.True(NavTurning2D.IsAligned(partial.WorldRotationXZRadians, Vector2d.Forward));
                blocked.LocalRotation = FixedQuaternion.Identity;
                partial.LocalRotationXZRadians = Fixed64.Pi * Fixed64.Quarter;
            }
            physics.LateSimulate();
            first.CommitFrameMotion();
            second.CommitFrameMotion();
            navigation.LateSimulate();
        }
    }

    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(-1, 0, false)]
    [InlineData(1, 0, true)]
    public void OnlyPhysicalYawDeflectionSignalsCollisionDuringUnclippedTravel(int x, int y, bool deflect)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishPlanarMap(world, navigation, physics);
        var body = CreateCircle(physics, default);
        using var actor = CreateNavigator(navigation, body, new Guid("d892191f-8c41-415b-8193-a7b93ba82c49"), (Fixed64)16);
        actor.FaceMovement = false;
        var turn = actor.Turning;
        turn.Settings = TurnSettings.Immediate;
        int checks = 0;
        turn.CanTurnOnCollision = () => { checks++; return true; };
        turn.RequestTurnDirection(Fixed64.Zero, new Vector2d(x, y));
        navigation.Simulate();
        physics.Simulate();
        actor.PrepareFrameMotion(Vector2d.Forward);
        var transform = body.Agent.Transform;
        // A non-cardinal yaw can round on decode. A half-turn wraps at the seam.
        // Negating either quaternion still represents the requested direction.
        if (deflect)
            transform.LocalRotationXZRadians = Fixed64.Pi * Fixed64.Quarter;
        else
            transform.LocalRotation = -transform.WorldRotation;
        physics.LateSimulate();
        actor.CommitFrameMotion();
        navigation.LateSimulate();
        Assert.Equal(Vector2d.Forward, actor.Pose.Center);
        Assert.True(turn.TargetReached);
        Assert.Equal(0, checks);

        AssertHorizontalStep(navigation, physics, actor, default, 0, 0);
        Assert.Equal(deflect ? 1 : 0, checks);
        Assert.Equal(deflect, turn.HasPendingTurn);
    }
}
