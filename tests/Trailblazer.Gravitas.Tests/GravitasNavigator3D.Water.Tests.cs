using System;
using FixedMathSharp;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DWaterTests
{
    [Fact]
    public void ClockResetDuringSurfaceLookupCannotPublishSupportOrFacing()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor(profile: Swimmer(world), waterSurface: root =>
        {
            world.Trailblazer.Reset();
            return root.Y;
        });
        var navigator = actor.Navigator;
        var committed = navigator.Rotation;
        var support = navigator.SupportStatus;
        navigator.Turning!.RetargetTurnDirection(navigator.Forward, Vector3d.Forward, Fixed64.One);
        world.Prepare(actor);
        world.Gravitas.LateSimulate();

        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        navigator.AbortFrameMotion();
        Assert.Equal(support, navigator.SupportStatus);
        Assert.Equal(committed, navigator.Rotation);
        Assert.False(navigator.Turning.TargetReached);
    }

    [Fact]
    public void FailedSurfaceLookupCanRetryTheSameResolvedMotion()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        var failure = new InvalidOperationException("Pool lookup failed.");
        Action? beforeLookup = null;
        using var actor = world.CreateActor(profile: Swimmer(world),
            waterSurface: root =>
            {
                beforeLookup?.Invoke();
                return root.Y;
            });
        var navigator = actor.Navigator;
        var initial = navigator.Rotation;
        var snapshot = GravitasRecordSnapshot.Save(navigator, memoryPack: false);
        beforeLookup = () =>
        {
            beforeLookup = null;
            Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
            Assert.Throws<InvalidOperationException>(navigator.AbortFrameMotion);
            Assert.Throws<InvalidOperationException>(navigator.Reset);
            Assert.Throws<InvalidOperationException>(() => GravitasRecordSnapshot.Load(navigator, snapshot));
            throw failure;
        };
        navigator.Turning!.RetargetTurnDirection(navigator.Forward, Vector3d.Forward, Fixed64.One);
        navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
        world.Prepare(actor);
        world.Gravitas.LateSimulate();
        var travel = actor.Body.Position3d - world.StartRoot;
        Assert.NotEqual(Vector3d.Zero, travel);
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(navigator.LateSimulate));
        Assert.Equal(world.StartRoot, navigator.Position);
        Assert.Equal(initial, navigator.Rotation);
        Assert.False(navigator.Turning.TargetReached);
        Assert.True(navigator.Motor!.TraversalInProgress);

        navigator.LateSimulate();
        world.Trailblazer.LateSimulate();
        Assert.Equal(actor.Body.Position3d, navigator.Position);
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
        Assert.True(navigator.Turning.TargetReached);
        Assert.Equal(travel * 32, navigator.Velocity);
        Assert.True(navigator.Motor.IsInLiquid);
        Assert.False(navigator.Motor.TraversalInProgress);
    }

    [Fact]
    public void EnteringPoolAboveSupportKeepsAcceptedSpeedForFirstSwimStep()
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = world.CreateActor(rotation: FixedQuaternion.Identity, profile: Swimmer(world),
            waterSurface: root => root.Z > world.StartRoot.Z ? world.StartRoot.Y + Fixed64.One : null);
        var navigator = actor.Navigator;
        var motor = navigator.Motor!;
        motor.Handler.Move.Speeds = TrekSpeeds.FromMaximum(Fixed64.One);
        motor.Handler.Move.MaxSidewaysSpeed = Fixed64.One;
        motor.Handler.Water!.MaxWaterAcceleration = (Fixed64)4;

        navigator.ApplyInputTrekRequest(Vector3d.Forward, TrekSpeed.Fast, isRequestingSwim: true);
        world.Step(actor);
        Assert.Equal(world.StartRoot + Vector3d.Forward / 32, actor.Body.Position3d);
        Assert.True(motor.IsInLiquid);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(Vector3d.Up, motor.CurrentState.GroundState?.SurfaceNormal);
        Assert.False(motor.IsGrounded);
        Assert.True(motor.CurrentState.IsSubmerged(navigator.Position.Y));
        Assert.True(motor.Handler.Water.IsDiving);
        Assert.Equal(Vector3d.Forward, motor.Handler.Move.FrameVelocity);

        // At 32 Hz neutral swim input brakes by 4/32 units/s on the first wet step.
        navigator.ApplyInputTrekRequest(isRequestingSwim: true);
        world.Step(actor);
        Assert.Equal(Vector3d.Forward * Fixed64.FromFraction(7, 8), navigator.Velocity);
        Assert.Equal(Vector3d.Up, motor.CurrentState.PreviousState?.GroundState?.SurfaceNormal);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SharedBreachUsesAcceptedImmersionAndReplaysTheClippedSwimmersRetry(bool memoryPack)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        var profile = Swimmer(world);
        var surface = world.StartRoot.Y;
        // The host tracks immersion until the swimmer's root clears the surface by 1/16.
        Fixed64? Pool(Vector3d root) => root.Y < surface + Fixed64.FromFraction(1, 16) ? surface : null;
        using var clipped = world.CreateActor(profile: profile, waterSurface: Pool);
        using var free = world.CreateActor(world.EndRoot, profile: profile, waterSurface: Pool);
        var ceiling = world.AddBox(world.StartRoot + Vector3d.Up + Vector3d.Up / 32, Vector3d.One);
        world.Step(clipped, free);
        var wet = clipped.Navigator.Motor!;
        var dry = free.Navigator.Motor!;
        wet.Handler.Forces.GravityForce = dry.Handler.Forces.GravityForce = (Fixed64)8;
        wet.Handler.Jump!.BaseJumpHeight = dry.Handler.Jump!.BaseJumpHeight = Fixed64.One;
        int clippedStarts = 0, freeStarts = 0;
        wet.Events.OnStartWaterBreach = () => clippedStarts++;
        dry.Events.OnStartWaterBreach = () => freeStarts++;

        clipped.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        free.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        world.Prepare(clipped, free);
        var rise = Vector3d.Up * Fixed64.FromFraction(3, 32);
        Assert.Equal(world.StartRoot + rise, clipped.NavigatorRequestedPosition);
        Assert.Equal(world.EndRoot + rise, free.NavigatorRequestedPosition);
        Assert.Equal(0, clippedStarts + freeStarts);
        world.Resolve(clipped, free);
        Assert.True(clipped.Body.Position3d.Y > surface && clipped.Body.Position3d.Y <= surface + Fixed64.FromFraction(1, 32));
        Assert.Equal(clipped.Body.Position3d, clipped.Navigator.Position);
        Assert.True(wet.IsInLiquid);
        Assert.Equal(0, clippedStarts);
        Assert.Equal(0, wet.Handler.JumpCount);
        Assert.Equal(Fixed64.Zero, wet.Handler.Move.FrameVelocity.Y);
        Assert.Equal(world.EndRoot + rise, free.Body.Position3d);
        Assert.True(dry.IsInGas);
        Assert.Equal(1, freeStarts);
        Assert.Equal(1, dry.Handler.JumpCount);

        // Retry from the accepted wet pose without inheriting the unconfirmed impulse.
        using var replay = new GravitasNavigatorScenarioFixture(addWall: false);
        replay.Step();
        replay.Step();
        var start = clipped.Body.Position3d;
        using var restored = replay.CreateActor(start, profile: profile, waterSurface: Pool);
        GravitasRecordSnapshot.Load(restored.Body, GravitasRecordSnapshot.Save(clipped.Body, memoryPack));
        GravitasRecordSnapshot.Load(restored.Navigator, GravitasRecordSnapshot.Save(clipped.Navigator, memoryPack));
        ceiling.Deactivate();
        clipped.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        restored.Navigator.ApplyInputTrekRequest(isRequestingJump: true);
        world.Step(clipped, free);
        replay.Step(restored);
        Assert.Equal(start + rise, clipped.NavigatorRequestedPosition);
        Assert.Equal(start + rise, clipped.Body.Position3d);
        Assert.Equal(1, clippedStarts);
        Assert.Equal(1, freeStarts);
        Assert.Equal(1, wet.Handler.JumpCount);
        Assert.Equal(clipped.NavigatorRequestedPosition, restored.NavigatorRequestedPosition);
        Assert.Equal(clipped.Navigator.Position, restored.Navigator.Position);
        Assert.Equal(clipped.Navigator.Velocity, restored.Navigator.Velocity);
        Assert.Equal(1, restored.Navigator.Motor!.Handler.JumpCount);
    }

    private static NavigationAgentProfile Swimmer(GravitasNavigatorScenarioFixture world) =>
        new(world.Profile.Shape, default, default, TraversalMedia.Solid | TraversalMedia.AnyVolume,
            TraversalCapability.Jump | TraversalCapability.Swim);
}
