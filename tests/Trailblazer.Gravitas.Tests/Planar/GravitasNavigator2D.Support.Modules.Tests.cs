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
        actor.HostDisplacement = _ => step;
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
        actor.HostDisplacement = _ => step;
        AdvanceRider(navigation, physics, actor);
        AssertAcceptedPose(actor, center + step);
        actor.IsGrounded.Should().BeTrue();

        invalidate = true;
        Assert.Throws<InvalidOperationException>(() => AdvanceRider(navigation, physics, actor));
        actor.Pose.Center.Should().Be(center + step);
        navigation.LateSimulate();
    }
}
