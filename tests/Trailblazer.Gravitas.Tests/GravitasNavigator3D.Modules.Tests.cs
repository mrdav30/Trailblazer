using System;
using FixedMathSharp;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DModuleTests
{
    [Theory]
    [InlineData(NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Motor | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.All)]
    public void MixedBatchResolvesOnlyTheInstalledModules(NavigatorModules modules)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor(modules: modules);
        using var other = world.CreateActor(world.EndRoot);
        var navigator = actor.Navigator;
        bool propelled = (modules & NavigatorModules.Motor) == 0;
        bool guided = (modules & NavigatorModules.Steering) != 0;
        int proposals = 0;
        if (guided)
            navigator.ApplyGuidedTrekRequest(world.CreateQuery(), TrekRate.Fast);
        if (propelled)
            navigator.HostDisplacement = heading =>
            {
                proposals++;
                Assert.Equal(guided ? Vector3d.Right : Vector3d.Zero, heading);
                return Vector3d.Right * Fixed64.Quarter;
            };
        else if (!guided)
            navigator.ApplyInputTrekRequest(Vector3d.Right, TrekRate.Fast);

        world.Prepare(actor, other);
        Assert.True(navigator.HasPreparedFrame);
        Assert.Equal(world.StartRoot, navigator.Position);
        Assert.Throws<InvalidOperationException>(navigator.Simulate);
        Assert.Throws<InvalidOperationException>(navigator.ClearSupportQueryBudget);
        Assert.Throws<InvalidOperationException>(navigator.CommitFrameMotion);
        world.Resolve(actor, other);
        Assert.False(navigator.HasPreparedFrame);
        Assert.Equal(propelled ? 1 : 0, proposals);
        Assert.Equal(world.StartRoot + Vector3d.Right * (propelled ? Fixed64.Quarter : Fixed64.FromFraction(1, 64)), navigator.Position);
        Assert.Equal(actor.Body.Position3d, navigator.Position);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(world.EndRoot, other.Navigator.Position);
        Assert.Equal(world.Trailblazer.FrameCount, navigator.LastCommittedCell!.Value.SimulationFrame);
        Assert.Throws<InvalidOperationException>(navigator.CommitFrameMotion);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void PropelledVehicleWaitsForClearanceBeforeResumingItsRoute(PathAlgorithm algorithm)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor(modules: NavigatorModules.Steering);
        var vehicle = actor.Navigator;
        // Drive along a straight rail. The host caps propulsion by the remaining distance.
        vehicle.HostDisplacement = heading => heading.X > Fixed64.Zero && vehicle.Position.X < world.EndRoot.X
            ? Vector3d.Right * Fixed64.Quarter
            : Vector3d.Zero;
        vehicle.ApplyGuidedTrekRequest(world.CreateQuery(algorithm), TrekRate.Fast);

        using (var blocker = world.CreateActor(world.StartRoot + Vector3d.Right))
        {
            world.Step(actor, blocker);
            Assert.Equal(world.StartRoot, vehicle.Position);
            Assert.True(vehicle.IsGuided);
        }
        for (int i = 0; i < 16 && vehicle.IsGuided; i++)
        {
            world.Step(actor);
            Assert.Equal(actor.Body.Position3d, vehicle.Position);
        }
        Assert.False(vehicle.IsGuided);
        Assert.Equal(world.EndRoot, vehicle.Position);
    }

    [Fact]
    public void PropelledAscentLeavesTheFloorWithinProbeRange()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor(modules: NavigatorModules.Turning);
        var navigator = actor.Navigator;
        world.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        navigator.HostDisplacement = _ => Vector3d.Up * Fixed64.FromFraction(1, 16);
        world.Step(actor);
        Assert.True(navigator.Position.Y > world.StartRoot.Y);
        Assert.Equal(NavigationSupportStatus.NoSupport, navigator.SupportStatus);
    }

    [Fact]
    public void PhysicsAdvanceDuringContactSamplingRejectsTheAcceptedPose()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = world.CreateActor(waterSurface: _ =>
        {
            world.Gravitas.Simulate();
            return null;
        }, modules: NavigatorModules.Turning);
        actor.Navigator.HostDisplacement = _ => Vector3d.Right * Fixed64.Quarter;
        world.Prepare(actor);
        world.Gravitas.LateSimulate();
        Assert.Throws<InvalidOperationException>(actor.Navigator.CommitFrameMotion);
        Assert.Equal(world.StartRoot, actor.Navigator.Position);
        actor.Navigator.AbortFrameMotion();
        world.Trailblazer.LateSimulate();
    }

    [Fact]
    public void ResolutionInsideThePropulsionCallbackCannotAcceptAnUnsubmittedTarget()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = world.CreateActor(modules: NavigatorModules.Turning);
        actor.Navigator.HostDisplacement = _ =>
        {
            world.Gravitas.LateSimulate();
            return Vector3d.Right;
        };
        world.Prepare(actor);
        Assert.Throws<InvalidOperationException>(actor.Navigator.CommitFrameMotion);
        Assert.Equal(world.StartRoot, actor.Navigator.Position);
        actor.Navigator.AbortFrameMotion();
        world.Trailblazer.LateSimulate();
    }
}
