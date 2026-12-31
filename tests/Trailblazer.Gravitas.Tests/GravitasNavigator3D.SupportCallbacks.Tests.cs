using System;
using FixedMathSharp;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using GridForge.Grids;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DSupportCallbackTests
{
    public enum Change { Registration, Pose, UnpublishedPose, Shape, Material }

    [Fact]
    public void WaterLookupCannotRetainMatchingClocksButChangeTheResolvedVelocity()
    {
        using var scene = new GravitasNavigatorScenarioFixture(addWall: false);
        bool changeRate = true;
        using var actor = scene.CreateActor(modules: NavigatorModules.Turning, waterSurface: _ =>
        {
            if (changeRate)
            {
                scene.Gravitas.SetFrameRate(16);
                scene.Trailblazer.SetFrameRate(16);
            }
            return null;
        });
        var navigator = actor.Navigator;
        navigator.SelectHostDisplacement = _ => Vector3d.Right * Fixed64.Quarter;
        scene.Prepare(actor);
        scene.Gravitas.LateSimulate();
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        Assert.Equal(16, scene.Trailblazer.FrameRate);
        Assert.Equal(scene.StartRoot, navigator.Position);
        Assert.True(navigator.HasPreparedFrame);

        changeRate = false;
        scene.Gravitas.SetFrameRate(32);
        scene.Trailblazer.SetFrameRate(32);
        navigator.LateSimulate();
        scene.Trailblazer.LateSimulate();
        Assert.Equal(Vector3d.Right * (Fixed64)8, navigator.Velocity);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void WaterLookupCannotReplaceTheResolvedMotorlessPose(bool rotate, bool changeMobility)
    {
        using var scene = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        Action? change = null;
        using var actor = scene.CreateActor(modules: NavigatorModules.Turning, waterSurface: _ =>
        {
            change?.Invoke();
            return null;
        });
        var navigator = actor.Navigator;
        var initial = navigator.Rotation;
        navigator.SelectHostDisplacement = _ => Vector3d.Right * Fixed64.Quarter;
        navigator.Turning!.RetargetTurnDirection(navigator.Forward, Vector3d.Forward, Fixed64.One);
        int events = 0;
        navigator.CommittedCellChanged += _ => events++;
        scene.Prepare(actor);
        scene.Gravitas.LateSimulate();
        var destination = scene.StartRoot + Vector3d.Right * Fixed64.Quarter;
        Assert.Equal(destination, actor.Body.Position3d);
        Assert.Equal(FixedQuaternion.Identity, actor.Body.Rotation);
        change = () =>
        {
            if (changeMobility)
                actor.Body.SetMotionType(PhysicsMobilityType.Dynamic);
            else if (rotate)
                actor.Body.SetRotation(initial);
            else
                actor.Body.SetPosition(scene.StartRoot);
        };

        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        Assert.True(navigator.HasPreparedFrame);
        Assert.Equal(scene.StartRoot, navigator.Position);
        Assert.Equal(initial, navigator.Rotation);
        Assert.Equal(NavigationSupportStatus.NotApplicable, navigator.SupportStatus);
        Assert.False(navigator.Turning.TargetReached);
        Assert.Equal(0, events);

        navigator.AbortFrameMotion();
        change = null;
        if (changeMobility)
            actor.Body.SetMotionType(PhysicsMobilityType.Kinematic);
        actor.Body.ResetPosition(scene.StartRoot, initial);
        scene.Trailblazer.LateSimulate();
        scene.Step(actor);
        Assert.Equal(destination, navigator.Position);
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
        Assert.True(navigator.Turning.TargetReached);
        Assert.Equal(1, events);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
    }

    [Theory]
    [InlineData(Change.Registration, false)]
    [InlineData(Change.Registration, true)]
    [InlineData(Change.Pose, false)]
    [InlineData(Change.Pose, true)]
    [InlineData(Change.UnpublishedPose, true)]
    [InlineData(Change.Shape, false)]
    [InlineData(Change.Material, true)]
    public void CarrierLookupCannotPairAnOldWitnessWithANewSurface(Change change, bool bounded)
    {
        using var scene = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        int calls = 0;
        using var actor = scene.CreateActor(carrierIdResolver: owner =>
        {
            if (++calls == 2)
                ChangeSupport(scene, owner, change);
            return calls == 1 ? 71 : 93;
        });
        var navigator = actor.Navigator;
        if (bounded)
            navigator.ConfigureSupportQueryBudget(new PhysicsQueryBudget(8192, 8192, 8192),
                new PhysicsQueryScratch(128, 16));
        scene.Step(actor);
        var world = scene.Trailblazer.World;
        var initialCell = navigator.LastCommittedCell;
        var initialTicket = Assert.Single(GridOccupantManager.GetOccupiedIndices(world, navigator));
        var motor = navigator.Motor!;
        Assert.Equal(71, motor.Handler.Platform.ActivePlatform?.Id);
        int events = 0;
        navigator.CommittedCellChanged += _ => events++;
        navigator.AddLocomotionDisplacement(Vector3d.Right);
        scene.Prepare(actor);
        scene.Gravitas.LateSimulate();
        var resolved = actor.Body.Position3d;
        Assert.Equal(scene.StartRoot + Vector3d.Right, resolved);

        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        Assert.Equal(2, calls);
        Assert.True(navigator.HasPreparedFrame);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(scene.StartRoot, navigator.Position);
        Assert.Equal(initialCell, navigator.LastCommittedCell);
        Assert.Equal(initialTicket, Assert.Single(GridOccupantManager.GetOccupiedIndices(world, navigator)));
        Assert.Equal(0, events);
        Assert.Equal(71, motor.Handler.Platform.ActivePlatform?.Id);
        Assert.Equal(Fixed64.Quarter, motor.CurrentState.GroundState?.SurfaceFriction);

        // The body has already moved. Only resample and commit the existing resolution.
        if (change == Change.UnpublishedPose)
            scene.SupportTransform!.LocalPosition -= Vector3d.Right * Fixed64.Quarter;
        navigator.LateSimulate();
        scene.Trailblazer.LateSimulate();
        Assert.Equal(3, calls);
        Assert.Equal(resolved, navigator.Position);
        Assert.Equal(93, motor.Handler.Platform.ActivePlatform?.Id);
        Assert.Equal(change == Change.Material ? Fixed64.Zero : Fixed64.Quarter,
            motor.CurrentState.GroundState?.SurfaceFriction);
        Assert.True(world.TryGetGridAndVoxel(resolved, out _, out var destination));
        Assert.Equal(destination!.WorldIndex, Assert.Single(GridOccupantManager.GetOccupiedIndices(world, navigator)));
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        Assert.Equal(1, events);
    }

    private static void ChangeSupport(GravitasNavigatorScenarioFixture scene, LSCollider owner, Change change)
    {
        switch (change)
        {
            case Change.Registration:
                var transform = owner.Transform;
                owner.Deactivate();
                owner.InitializeWithNoBody(new GravitasFixtureMatterAgent(scene.Gravitas, transform));
                break;
            case Change.Pose:
            case Change.UnpublishedPose:
                owner.Transform.LocalPosition += Vector3d.Right * Fixed64.Quarter;
                if (change == Change.Pose)
                    owner.Simulate();
                break;
            case Change.Shape:
                owner.Size += Vector3d.Right;
                owner.Simulate();
                break;
            case Change.Material:
                owner.Material = PhysicsMaterial.Frictionless;
                break;
        }
    }
}
