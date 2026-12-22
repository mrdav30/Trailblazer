using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Materials;
using GridForge.Grids;
using Trailblazer.Navigation;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed partial class GravitasNavigator2DSupportTests
{
    [Fact]
    public void VerticalCorrectionAloneDoesNotFlipASideViewActorMovingBackward()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, default, new Vector2d(9, 1));
        var start = Vector2d.Forward * Fixed64.FromFraction(3, 2);
        var body = CreateCapsule(physics, start, Standing);
        using var actor = new GravitasNavigator2D(navigation, body, MapId,
            new Guid("2ac11363-7593-4f20-bf6a-87c09f7ba756"), Standing, supportProbeDistance: Fixed64.Quarter,
            modules: NavigatorModules.Turning);
        actor.FaceMovement = false;
        int checks = 0;
        actor.Turning!.CanTurnOnCollision = () => { checks++; return true; };
        var back = -Vector2d.Right * Fixed64.Quarter;
        var down = Vector2d.Forward * Fixed64.FromFraction(1, 16);
        actor.SelectHostDisplacement = _ => back - down;
        navigation.Simulate();
        physics.Simulate();
        actor.Simulate(Fixed64.Zero);
        var accepted = start + back;
        Assert.Equal(accepted - down, body.Agent.Transform.WorldPositionXZ);
        // Constrain the capsule to the floor without changing its horizontal travel.
        body.Agent.Transform.LocalPositionXZ = accepted;
        physics.LateSimulate();
        actor.LateSimulate();
        navigation.LateSimulate();
        AssertAcceptedPose(actor, accepted);
        Assert.True(actor.IsGrounded);

        actor.SelectHostDisplacement = null;
        AdvanceRider(navigation, physics, actor);
        Assert.Equal(0, checks);
        Assert.False(actor.Turning.HasPendingTurn);
        AdvanceRider(navigation, physics, actor);
        Assert.Equal(Vector2d.Right, actor.Facing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClippedSideViewTravelTurnsTheWalkerButNotThePassenger(bool carried)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var floor = AddBox(physics, default, new Vector2d(9, 1));
        var height = Fixed64.One + Fixed64.Half;
        AddBox(physics, new Vector2d(-height, height), new Vector2d(1, 2));
        var start = Vector2d.Forward * height;
        using var rider = CreateNavigator(navigation, CreateCapsule(physics, start, Standing), Standing,
            collider => ReferenceEquals(collider, floor) ? (19, 1L) : null);
        rider.FaceMovement = false;
        rider.RefreshSupport();
        int checks = 0;
        rider.Turning!.CanTurnOnCollision = () => { checks++; return true; };
        if (carried)
        {
            Assert.True(floor.Agent.Transform.TrySetWorldPosition(new Vector3d(-Fixed64.One, HostY, Fixed64.Zero)));
            floor.Simulate();
        }

        // Both capsules move half a unit left before reaching the wall.
        AdvanceRider(navigation, physics, rider, carried ? default : -Vector2d.Right);
        AssertAcceptedPose(rider, start - Vector2d.Right * Fixed64.Half);
        Assert.Equal(Vector2d.Right, rider.Facing);
        AdvanceRider(navigation, physics, rider);
        Assert.Equal(carried ? 0 : 1, checks);
        Assert.Equal(!carried, rider.Turning.HasPendingTurn);
        AdvanceRider(navigation, physics, rider);
        Assert.Equal(carried ? Vector2d.Right : -Vector2d.Right, rider.Facing);
        Assert.Equal(Fixed64.Zero, rider.Body.Rotation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MotorlessAscentKeepsTangentialSupportOnly(bool followRamp)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddRamp(physics, -1, PhysicsMaterial.Frictionless);
        var rise = Fixed64.FromFraction(1, 16);
        var start = Vector2d.Forward * (RampContactHeight + rise);
        var body = CreateCapsule(physics, start, Standing);
        using var actor = new GravitasNavigator2D(navigation, body, MapId,
            new Guid("97269462-d48d-4f62-b674-134b072e6c58"), Standing, supportProbeDistance: Fixed64.Quarter,
            modules: NavigatorModules.Turning);
        actor.RefreshSupport();
        actor.IsGrounded.Should().BeTrue();
        var step = new Vector2d(followRamp ? rise : Fixed64.Zero, rise);
        actor.SelectHostDisplacement = _ => step;
        AdvanceRider(navigation, physics, actor);
        AssertAcceptedPose(actor, start + step);
        actor.IsGrounded.Should().Be(followRamp);
        actor.Support.HasValue.Should().Be(followRamp);
    }

    [Fact]
    public void MotorlessRiderSamplesSupportAndRejectsStaleContact()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Zero, new Vector2d(9, 1));
        var center = new Vector2d(Fixed64.Zero, Fixed64.FromFraction(3, 2));
        var body = CreateCapsule(physics, center, Standing);
        bool invalidate = false;
        using var actor = new GravitasNavigator2D(navigation, body, MapId,
            new Guid("4812c1fe-2fa6-47bf-b6d0-33cd655921be"), Standing, supportProbeDistance: Fixed64.Quarter,
            waterContact: _ =>
            {
                if (invalidate)
                    physics.Simulate();
                return null;
            }, modules: NavigatorModules.Turning);
        actor.RefreshSupport();
        actor.IsGrounded.Should().BeTrue();
        var step = Vector2d.Right * Fixed64.Quarter;
        actor.SelectHostDisplacement = _ => step;
        AdvanceRider(navigation, physics, actor);
        AssertAcceptedPose(actor, center + step);
        actor.IsGrounded.Should().BeTrue();

        invalidate = true;
        Assert.Throws<InvalidOperationException>(() => AdvanceRider(navigation, physics, actor));
        actor.Pose.Center.Should().Be(center + step);
        navigation.LateSimulate();
    }
}
