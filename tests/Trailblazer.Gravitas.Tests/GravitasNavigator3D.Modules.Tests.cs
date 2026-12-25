using System;
using FixedMathSharp;
using GridForge.Spatial;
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
            navigator.ApplyGuidedTrekRequest(world.CreateQuery(), propelled ? null : TrekSpeed.Fast);
        if (propelled)
            navigator.SelectHostDisplacement = suggested =>
            {
                proposals++;
                Assert.Equal(guided ? Vector3d.Right * Fixed64.Quarter : Vector3d.Zero, suggested);
                return Vector3d.Right * Fixed64.Quarter;
            };
        else if (!guided)
            navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);

        world.Trailblazer.Simulate();
        world.Gravitas.Simulate();
        if (propelled)
            navigator.Simulate(Fixed64.Quarter);
        else
            navigator.Simulate();
        other.Navigator.Simulate();
        Assert.True(navigator.HasPreparedFrame);
        Assert.Equal(world.StartRoot, navigator.Position);
        Assert.Throws<InvalidOperationException>(navigator.Simulate);
        Assert.Throws<InvalidOperationException>(navigator.ClearSupportQueryBudget);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        world.Resolve(actor, other);
        Assert.False(navigator.HasPreparedFrame);
        Assert.Equal(propelled ? 1 : 0, proposals);
        Assert.Equal(world.StartRoot + Vector3d.Right * (propelled ? Fixed64.Quarter : Fixed64.FromFraction(1, 64)), navigator.Position);
        Assert.Equal(actor.Body.Position3d, navigator.Position);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(world.EndRoot, other.Navigator.Position);
        Assert.Equal(world.Trailblazer.FrameCount, navigator.LastCommittedCell!.Value.SimulationFrame);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
    }

    [Fact]
    public void GuidedMotorUsesThePersistentSpeedAndCommitsResolvedTravel()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor();
        var navigator = actor.Navigator;
        var escort = TrekSpeed.FromUnitsPerSecond(Fixed64.Quarter);
        navigator.ApplyGuidedTrekRequest(world.CreateQuery(), escort);
        world.Step(actor);
        var expected = world.StartRoot + Vector3d.Right * (Fixed64.Quarter * world.Trailblazer.DeltaTime);
        Assert.Equal(expected, navigator.Position);
        Assert.Equal(expected, actor.Body.Position3d);
        Assert.Equal(Fixed64.Quarter, navigator.Speed);
        navigator.SetGuidedTrekSpeed(TrekSpeed.Stationary);
        world.Step(actor);
        Assert.Equal(expected, navigator.Position);
        Assert.Equal(Fixed64.Zero, navigator.Speed);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void PropelledVehicleWaitsForClearanceBeforeResumingItsRoute(PathAlgorithm algorithm)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor(modules: NavigatorModules.Steering);
        var vehicle = actor.Navigator;
        vehicle.Steering!.BrakingPower = (Fixed64)64;
        vehicle.ApplyGuidedTrekRequest(world.CreateQuery(algorithm));

        using (var blocker = world.CreateActor(world.StartRoot + Vector3d.Right))
        {
            world.Trailblazer.Simulate();
            world.Gravitas.Simulate();
            vehicle.Simulate(Fixed64.Quarter);
            blocker.Navigator.Simulate();
            world.Resolve(actor, blocker);
            Assert.Equal(world.StartRoot, vehicle.Position);
            Assert.True(vehicle.IsGuided);
        }
        for (int i = 0; i < 16 && vehicle.IsGuided; i++)
        {
            world.Trailblazer.Simulate();
            world.Gravitas.Simulate();
            vehicle.Simulate(Fixed64.Quarter);
            world.Resolve(actor);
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
        navigator.SelectHostDisplacement = _ => Vector3d.Up * Fixed64.FromFraction(1, 16);
        world.Step(actor);
        Assert.True(navigator.Position.Y > world.StartRoot.Y);
        Assert.Equal(NavigationSupportStatus.NoSupport, navigator.SupportStatus);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void GuidedWall_ShouldHoldInwardTravelThenAcceptAnExplicitTangent(PathAlgorithm algorithm, bool corner)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Quarter),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var start = world.StartFoot + Vector3d.Up * Fixed64.Quarter;
        var wall = world.AddBox(start + Vector3d.Right * Fixed64.FromFraction(3, 4), new Vector3d(1, 4, 4));
        if (corner)
            world.AddBox(start + Vector3d.Forward * Fixed64.FromFraction(3, 4), new Vector3d(4, 4, 1));
        using var actor = world.CreateActor(profile: profile, modules: NavigatorModules.Steering);
        using var peer = world.CreateActor(world.EndRoot);
        var vehicle = actor.Navigator;
        vehicle.Steering!.BrakingPower = (Fixed64)64;
        vehicle.ApplyGuidedTrekRequest(world.CreateQueryForProfile(algorithm, profile));
        var inward = Vector3d.Right * Fixed64.Eighth;
        var tangent = Vector3d.Backward * Fixed64.Eighth;

        Vector3d Resolve(Vector3d? host = null)
        {
            Vector3d suggested = default;
            vehicle.SelectHostDisplacement = delta =>
            {
                suggested = delta;
                return host ?? delta;
            };
            world.Trailblazer.Simulate();
            world.Gravitas.Simulate();
            vehicle.Simulate(Fixed64.Eighth);
            peer.Navigator.Simulate();
            Assert.Equal(vehicle.Position + (host ?? suggested), actor.Body.PositionTransform.WorldPosition);
            world.Resolve(actor, peer);
            Assert.Equal(world.EndRoot, peer.Navigator.Position);
            Assert.Equal(actor.Body.Position3d, vehicle.Position);
            Assert.True(vehicle.IsGuided);
            Assert.Equal(new VoxelIndex(4, 4, 4), vehicle.LastCommittedCell!.Value.Address.Index);
            return suggested;
        }

        Assert.Equal(inward, Resolve());
        Assert.Equal(start, vehicle.Position);
        Assert.Equal(inward, Resolve(inward - tangent * Fixed64.Half));
        Assert.Equal(start, vehicle.Position);
        Assert.Equal(Vector3d.Zero, vehicle.Velocity);

        var bodyRecord = GravitasRecordSnapshot.Save(actor.Body, memoryPack: false);
        var actorRecord = GravitasRecordSnapshot.Save(vehicle, memoryPack: false);
        Assert.Equal(inward, Resolve(tangent));
        Assert.Equal(start + tangent, vehicle.Position);
        var acceptedVelocity = vehicle.Velocity;

        GravitasRecordSnapshot.Load(actor.Body, bodyRecord);
        GravitasRecordSnapshot.Load(vehicle, actorRecord);
        Assert.Equal(start, vehicle.Position);
        Assert.Equal(inward, Resolve(tangent));
        Assert.Equal(start + tangent, vehicle.Position);
        Assert.Equal(acceptedVelocity, vehicle.Velocity);
        wall.Deactivate();
        var next = Resolve();
        Assert.True(next.X > Fixed64.Zero && next.Z > Fixed64.Zero);
        Assert.Equal(start + tangent + next, vehicle.Position);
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
        actor.Navigator.SelectHostDisplacement = _ => Vector3d.Right * Fixed64.Quarter;
        world.Prepare(actor);
        world.Gravitas.LateSimulate();
        Assert.Throws<InvalidOperationException>(actor.Navigator.LateSimulate);
        Assert.Equal(world.StartRoot, actor.Navigator.Position);
        actor.Navigator.AbortFrameMotion();
        world.Trailblazer.LateSimulate();
    }

    [Fact]
    public void ResolutionInsideThePropulsionCallbackCannotAcceptAnUnsubmittedTarget()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        using var actor = world.CreateActor(modules: NavigatorModules.Turning);
        actor.Navigator.SelectHostDisplacement = _ =>
        {
            world.Gravitas.LateSimulate();
            return Vector3d.Right;
        };
        world.Prepare(actor);
        Assert.Throws<InvalidOperationException>(actor.Navigator.LateSimulate);
        Assert.Equal(world.StartRoot, actor.Navigator.Position);
        actor.Navigator.AbortFrameMotion();
        world.Trailblazer.LateSimulate();
    }
}
