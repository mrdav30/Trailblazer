using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DWaterTests
{
    private const TraversalCapability All = TraversalCapability.Swim | TraversalCapability.Jump | TraversalCapability.Fly;
    private static readonly NavigationWaterContact2D Surface = NavigationWaterContact2D.SideView(default);
    private static readonly NavigationWaterContact2D Deep = NavigationWaterContact2D.SideView((Fixed64)10);
    private static readonly NavigationWaterContact2D Dry = NavigationWaterContact2D.Dry;
    private static readonly NavigationMotorSettings2D Settings = NavigationMotorSettings2D.SideView((Fixed64)4, (Fixed64)4);

    [Fact]
    public void SwimSharesSpatialDragBuoyancyAndAcceptedExposure()
    {
        using var context = World();
        var water = new WaterLocomotion2D((Fixed64)4, (Fixed64)128, Fixed64.Half, Fixed64.Half,
            holdBreathTime: context.DeltaTime);
        var planar = Side(context, water, Deep);
        Step(context, planar, Swim(Vector2d.Forward), Deep);
        Assert.Equal(Fixed64.FromFraction(3, 2), planar.Velocity.Y);
        Assert.True(water.IsSwimming && water.IsDiving && water.IsDrowning);

        var pool = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = (Fixed64)10 };
        var spatial = new NavMotor(context, pool);
        var module = spatial.Handler.Water!;
        module.MaxSwimSpeed = water.MaxSwimSpeed;
        module.MaxWaterAcceleration = water.MaxSwimAcceleration;
        module.BuoyancyFactor = water.BuoyancyFactor;
        module.HoldBreathTime = water.HoldBreathTime;
        spatial.Handler.Move.WaterDragFactor = water.WaterDragFactor;
        var request = new TrekRequest { IsRequestingSwim = true, Rate = TrekRate.Fast, Direction = Vector3d.Up };
        context.Simulate();
        Assert.True(spatial.TryTraversal(request, out var motion, out _, out _));
        spatial.FinalizeTraversal(motion, default, request.Rotation, pool);
        context.LateSimulate();
        Assert.Equal(water.FrameVelocity.Y, spatial.Handler.Move.FrameVelocity.Y);
        Assert.Equal(water.UnderwaterTimer, module.UnderwaterTimer);
        Assert.True(module.IsDrowning);
        Assert.Equal(Fixed64.Zero, spatial.MaxHoritzontalSpeedInDirection(Vector3d.Zero, TrekRate.Fast));

        var level = NavigationWaterContact2D.SideView(planar.Pose.Center.Y);
        planar.RefreshSupport(Result(planar.Pose, level));
        Assert.False(water.IsDiving);
        Assert.Equal(context.DeltaTime, water.UnderwaterTimer);
        Step(context, planar, Swim(Vector2d.Forward), level);
        Assert.False(water.IsDrowning);
        Assert.Equal(default, water.UnderwaterTimer);
    }

    [Fact]
    public void TopDownBreathNeedsAcceptedEvidenceAndTimeAdvancesOnlyOnCommit()
    {
        using var context = World();
        var wet = NavigationWaterContact2D.TopDown(true);
        var water = new WaterLocomotion2D((Fixed64)4, (Fixed64)128, Fixed64.Half,
            holdBreathTime: context.DeltaTime, breathRegenerateIncrement: Fixed64.Half, canDrown: false);
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable, water: wet),
            new LocomotionProfile2D(default).WithWater(water), All);
        Assert.Equal(default, water.UnderwaterTimer);
        Advance(wet);
        Assert.Equal(Vector2d.Right * Fixed64.Two, water.FrameVelocity);
        Assert.True(water.IsDiving);
        Assert.False(water.IsDrowning);
        Advance(null);
        Assert.False(water.IsInLiquid);
        Assert.Equal(context.DeltaTime, water.UnderwaterTimer);
        Advance(NavigationWaterContact2D.TopDown());
        Assert.Equal(Vector2d.Zero, motor.Velocity);
        Assert.Equal(context.DeltaTime * Fixed64.Half, water.UnderwaterTimer);
        Advance(Dry);
        Assert.False(water.IsSwimming);
        Assert.Equal(default, water.UnderwaterTimer);

        void Advance(NavigationWaterContact2D? sample)
        {
            context.Simulate();
            var target = motor.PrepareFrameMotion(Swim(Vector2d.Right)).Target;
            motor.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NotApplicable, water: sample));
            context.LateSimulate();
        }
    }

    [Fact]
    public void UnrepresentableEntryCannotPoisonTheNextSnapshot()
    {
        using var context = World();
        context.SetFrameRate(1);
        var water = WaterLocomotion2D.Default;
        var motor = Side(context, water, Dry);
        context.Simulate();
        var fall = motor.PrepareFrameMotion(default).Target.Center.Y;
        Assert.Equal((Fixed64)(-16), fall);
        // Accept the downward step. Together with the maximum horizontal correction,
        // its velocity exceeds the replayable vector length on both entry and refresh.
        var far = new NavigationPose2D(new Vector2d(Fixed64.MaxValue, fall), default);
        Assert.Throws<OverflowException>(() => motor.CommitFrameMotion(Result(far, Deep)));
        Assert.Equal(Vector2d.Zero, motor.Pose.Center);
        context.LateSimulate();
        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(Result(far, Dry));
        context.LateSimulate();
        Assert.Equal(fall, motor.Velocity.Y);
        Assert.Throws<OverflowException>(() => motor.RefreshSupport(Result(far, Deep)));
        Assert.Equal(Dry, motor.Locomotion.WaterContact);
        Assert.False(water.IsInLiquid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnAcceptedBreachSpendsALaunchAndEntersAir(bool tuned)
    {
        using var context = World();
        var water = new WaterLocomotion2D(Fixed64.Two, (Fixed64)128, Fixed64.Zero);
        var motor = Side(context, water, Surface);
        if (!tuned)
            motor.SetLocomotionProfile(motor.Locomotion.Profile.WithJump(null));
        var jump = new NavigationInput2D(null, true);
        context.Simulate();
        var target = motor.PrepareFrameMotion(jump).Target;
        Assert.Equal((Fixed64)3 * context.DeltaTime, target.Center.Y);
        motor.CommitFrameMotion(Result(motor.Pose, Surface));
        context.LateSimulate();
        Assert.False(motor.Locomotion.IsCoolingDown);
        Assert.Equal(0, motor.Locomotion.JumpCount);
        Assert.True(water.IsInLiquid);
        Step(context, motor, jump, Dry);
        Assert.False(water.IsInLiquid);
        Assert.Equal((Fixed64)3, motor.Velocity.Y);
        Assert.Equal(1, motor.Locomotion.JumpCount);
        Assert.Equal(tuned, motor.Locomotion.IsHoldingJump);
        for (int i = 0; i < 4; i++)
            Step(context, motor, default, Dry);
        Assert.True(motor.Locomotion.Fall!.IsFalling);
        Step(context, motor, default, Deep);
        Assert.Equal(0, motor.Locomotion.JumpCount);
        Assert.False(motor.Locomotion.Fall.IsFalling);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedWetBreachAttemptsCannotBankTheUnconfirmedImpulse(bool unavailable)
    {
        using var context = World();
        var water = WaterLocomotion2D.Default;
        var motor = Side(context, water, Surface);
        var jump = new NavigationInput2D(null, true);
        Step(context, motor, jump, unavailable ? null : Surface);
        Assert.Equal((Fixed64)3, motor.Velocity.Y);
        if (unavailable)
            motor.RefreshSupport(Result(motor.Pose, Surface));
        Assert.Equal(0, motor.Locomotion.JumpCount);
        Assert.Equal(Fixed64.Zero, water.FrameVelocity.Y);
        Step(context, motor, jump, Dry);
        Assert.Equal((Fixed64)3, motor.Velocity.Y);
        Assert.Equal(1, motor.Locomotion.JumpCount);
    }

    [Fact]
    public void EnteringLiquidCancelsJumpWithoutStartingACooldown()
    {
        using var context = World();
        var motor = Side(context, WaterLocomotion2D.Default, Dry);
        var floor = new NavigationSupport2D(default, Vector2d.Forward, default);
        motor.RefreshSupport(new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.Found, floor, Dry));
        Step(context, motor, new NavigationInput2D(null, true), Deep);
        Assert.True(motor.Locomotion.Water!.IsInLiquid);
        Assert.False(motor.Locomotion.IsHoldingJump);
        Assert.False(motor.Locomotion.IsCoolingDown);
    }

    [Fact]
    public void PassiveBuoyancySurvivesDeniedSteeringAndSuppressesOtherMotion()
    {
        using var context = World();
        var water = new WaterLocomotion2D(Fixed64.Two, (Fixed64)128, buoyancyFactor: Fixed64.Half);
        var motor = Side(context, water, Deep, TraversalCapability.Fly);
        motor.SetLocomotionProfile(motor.Locomotion.Profile.WithSlide());
        var command = new NavigationInput2D(Vector2d.Right, true).WithFlight(Vector2d.Right, true)
            .WithSwim(Vector2d.Forward).WithControlledDescent().WithJumpHeld();
        context.Simulate();
        var target = motor.PrepareFrameMotion(command).Target;
        Assert.Equal(-Vector2d.Forward * Fixed64.Half * context.DeltaTime, target.Center);
        var ramp = new NavigationSupport2D(default, new Vector2d(Fixed64.FromFraction(12, 13),
            Fixed64.FromFraction(5, 13)), default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.Found, ramp, Deep));
        context.LateSimulate();
        Assert.True(water.IsDiving);
        Assert.False(water.IsSwimming);
        Assert.False(motor.Locomotion.Slide!.IsSliding);
        Assert.False(motor.Locomotion.Fall!.IsFalling);
        Assert.False(motor.Locomotion.Fly!.IsFlying);
        Assert.False(motor.Locomotion.IsGrounded);

        var floating = new WaterLocomotion2D(Fixed64.Two, (Fixed64)128, buoyancyFactor: Fixed64.Two, canSwim: false);
        motor.SetLocomotionProfile(motor.Locomotion.Profile.WithWater(floating));
        Step(context, motor, command, Deep);
        Assert.Equal(Vector2d.Forward, floating.FrameVelocity);
        Assert.False(floating.IsSwimming);
        Assert.Equal(context.DeltaTime * Fixed64.Two, floating.UnderwaterTimer);
    }

    [Fact]
    public void BreachRequiresSurfacePermissionAndConfirmedExitBeyondSwim()
    {
        using var context = World();
        var water = new WaterLocomotion2D(Fixed64.Two, (Fixed64)128, Fixed64.Zero);
        var motor = Side(context, water, Deep);
        var jump = new NavigationInput2D(null, true);
        Step(context, motor, jump, Surface);
        Assert.Equal(Vector2d.Zero, motor.Velocity);
        Step(context, motor, new NavigationInput2D(null, true, blockJump: true), Surface);
        Assert.Equal(Vector2d.Zero, motor.Velocity);
        context.Simulate();
        var target = motor.PrepareFrameMotion(jump.WithSwim(Vector2d.Forward)).Target;
        Assert.Equal((Fixed64)5 * context.DeltaTime, target.Center.Y);
        var partial = new NavigationPose2D(Vector2d.Forward * Fixed64.Two * context.DeltaTime, default);
        motor.CommitFrameMotion(Result(partial, Dry));
        context.LateSimulate();
        Assert.Equal(0, motor.Locomotion.JumpCount);
        Assert.False(motor.Locomotion.IsHoldingJump);
        motor.RefreshSupport(Result(motor.Pose, Surface));
        Step(context, motor, jump, null);
        Assert.Equal(0, motor.Locomotion.JumpCount);
        Assert.False(motor.Locomotion.IsHoldingJump);

        var denied = Side(context, new WaterLocomotion2D(Fixed64.One, Fixed64.One, canBreachWater: false), Surface);
        Step(context, denied, jump, Dry);
        Assert.Equal(Vector2d.Zero, denied.Velocity);
    }

    [Fact]
    public void AbortingAndSkippingAFrameCannotReuseLiquidEvidence()
    {
        using var context = World();
        var water = WaterLocomotion2D.Default;
        var motor = Side(context, water, Deep);
        context.Simulate();
        Assert.Throws<ArgumentException>(() => motor.PrepareFrameMotion(Swim(new Vector2d(0, 2))));
        motor.PrepareFrameMotion(Swim(Vector2d.Right));
        motor.AbortFrameMotion();
        context.LateSimulate();
        Assert.False(water.IsSwimming);
        Assert.Equal(default, water.UnderwaterTimer);
        Step(context, motor, Swim(Vector2d.Right), null);
        Assert.Equal(-Vector2d.Forward, motor.Velocity);
        Assert.False(water.IsInLiquid);
        Assert.True(motor.Locomotion.Fall!.IsFalling);
    }

    private static TrailblazerWorldContext World()
    {
        var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        world.Forces.GravityForce = (Fixed64)16;
        return world;
    }

    private static NavMotor2D Side(TrailblazerWorldContext context, WaterLocomotion2D water,
        NavigationWaterContact2D sample, TraversalCapability capabilities = All) =>
        new(context, NavigationMode2D.SideView, Result(default, sample),
            new LocomotionProfile2D(Settings).WithWater(water).WithJump().WithFly(), capabilities);

    private static NavigationInput2D Swim(Vector2d direction) => default(NavigationInput2D).WithSwim(direction);

    private static NavigationMotionResult2D Result(NavigationPose2D pose, NavigationWaterContact2D? sample) =>
        new(pose, NavigationSupportStatus.NoSupport, water: sample);

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, NavigationInput2D input,
        NavigationWaterContact2D? sample)
    {
        context.Simulate();
        var target = motor.PrepareFrameMotion(input).Target;
        motor.CommitFrameMotion(Result(target, sample));
        context.LateSimulate();
    }
}
