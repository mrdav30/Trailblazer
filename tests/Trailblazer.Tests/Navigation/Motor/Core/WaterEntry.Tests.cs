using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class WaterEntryTests
{
    private static TrekCondition Pool(Fixed64 level = default) =>
        new() { Medium = TraversalMedium.Liquid, SurfaceLevel = level };

    [Theory]
    [InlineData(TrekRate.Stationary, 0)]
    [InlineData(TrekRate.Moderate, 1)]
    [InlineData(TrekRate.Fast, 2)]
    public void SwimRateControlsHorizontalAndVerticalTravel(TrekRate rate, int speed)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Pool());
        var water = motor.Handler.Water!;
        water.MaxSwimSpeed = water.MaxSwimSidewaysSpeed = Fixed64.Two;
        water.MaxWaterAcceleration = (Fixed64)64;
        motor.Handler.Move.WaterDragFactor = default;
        world.Simulate();
        var request = new TrekRequest { IsRequestingSwim = true, Rate = rate, Direction = Vector3d.Up };
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.Equal(Vector3d.Up * (Fixed64)speed * world.DeltaTime, step);
        Assert.Equal((Fixed64)speed, motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, rate));
        motor.FinalizeTraversal(step, default, FixedQuaternion.Identity, Pool(step.Y));
        world.LateSimulate();
    }

    private static TrekCondition Air => new() { Medium = TraversalMedium.Gas };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EntryKeepsAllAcceptedAxesAndBrakesByOneSwimStep(bool swim)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Air);
        motor.Handler.Water!.MaxWaterAcceleration = (Fixed64)16;
        var request = new TrekRequest { IsRequestingSwim = swim };
        world.Simulate();
        Assert.True(motor.TryTraversal(request, out _, out _, out _));
        var speed = new Vector3d(4, -4, 2);
        request.Origin = speed * world.DeltaTime;
        motor.FinalizeTraversal(request.Origin, default, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
        Assert.Equal(speed, motor.Handler.Move.FrameVelocity);
        Assert.True(motor.Handler.Water.IsDiving);
        Assert.False(motor.IsFalling);

        world.Simulate();
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.Equal((speed - speed.Normalized) * world.DeltaTime, step);
        motor.FinalizeTraversal(request.Origin + step, request.Origin, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeepOrDisabledWaterCannotLaunch(bool deep)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Pool());
        motor.Handler.Water!.IsEnabled = deep;
        var origin = deep ? Vector3d.Down * Fixed64.FromRaw(1) : Vector3d.Zero;
        var request = new TrekRequest { IsRequestingJump = true, Origin = origin };
        world.Simulate();
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.False(motor.HasPendingLaunch);
        Assert.True(step.Y <= Fixed64.Zero);
        motor.FinalizeTraversal(origin, origin, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
        Assert.Equal(0, motor.Handler.JumpCount);
    }

    [Fact]
    public void WetAscentCannotBankABreachOnTheNextPress()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Pool());
        var request = new TrekRequest { IsRequestingJump = true, IsRequestingSwim = true };
        world.Simulate();
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.True(motor.HasPendingLaunch);
        var wet = step * Fixed64.Half;
        motor.FinalizeTraversal(wet, default, FixedQuaternion.Identity, Pool(wet.Y));
        world.LateSimulate();
        Assert.Equal(Vector3d.Zero, motor.Handler.Move.FrameVelocity);
        Assert.Equal(0, motor.Handler.JumpCount);

        world.Simulate();
        request.Origin = wet;
        Assert.True(motor.TryTraversal(request, out var retry, out _, out _));
        Assert.Equal(step, retry);
        motor.FinalizeTraversal(wet + retry, wet, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.Equal(1, motor.Handler.JumpCount);
    }

    [Fact]
    public void PreStepWaterContactEndsFallAndRefreshDoesNotRefillBreath()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest(), out var step, out _, out _));
        motor.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(motor.IsFalling);
        var velocity = motor.Handler.Move.FrameVelocity;
        motor.SyncTraversalState(Pool());
        Assert.False(motor.IsFalling);
        Assert.Equal(velocity, motor.Handler.Move.FrameVelocity);

        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = step }, out var down, out _, out _));
        motor.FinalizeTraversal(step + down, step, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
        var surface = step + down;
        motor.SyncTraversalState(Pool(surface.Y));
        Assert.Equal(world.DeltaTime, motor.Handler.Water!.UnderwaterTimer);
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { IsRequestingJump = true, Origin = surface }, out _, out _, out _));
        Assert.True(motor.HasPendingLaunch);
        motor.AbortTraversalFrame();
        world.LateSimulate();
        motor.SyncTraversalState(Air);
        Assert.Equal(default, motor.Handler.Water.UnderwaterTimer);
    }

    [Fact]
    public void BreachCooldownSurvivesReentryUntilTheExactExpiryStep()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Pool());
        var jump = motor.Handler.Jump!;
        jump.MaxJumpCount = 1;
        jump.CooldownTime = world.DeltaTime * 3;
        var press = new TrekRequest { IsRequestingJump = true };
        world.Simulate();
        Assert.True(motor.TryTraversal(press, out var rise, out _, out _));
        motor.FinalizeTraversal(rise, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(jump.IsCoolingDown);

        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = rise }, out _, out _, out _));
        motor.FinalizeTraversal(default, rise, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
        Assert.Equal(0, jump.JumpCount);
        Assert.False(jump.IsHoldingJump);
        Assert.Equal(world.DeltaTime, jump.CooldownTimer);

        world.Simulate();
        Assert.True(motor.TryTraversal(press, out _, out _, out _));
        Assert.False(motor.HasPendingLaunch);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
        world.Simulate();
        Assert.True(motor.TryTraversal(press, out rise, out _, out _));
        Assert.True(motor.HasPendingLaunch);
        motor.FinalizeTraversal(rise, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.Equal(1, jump.JumpCount);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RetuningAndReplayingEntryKeepActorSpeedAndExposure(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var template = LocomotionProfile.CreateDefault();
        template.Water!.MaxWaterAcceleration = (Fixed64)16;
        var source = new NavMotor(world, Air, template.CreateForActor());
        var replay = new NavMotor(world, Air, template.CreateForActor());
        var request = new TrekRequest { IsRequestingSwim = true };
        var pool = Pool(Fixed64.One);
        world.Simulate();
        Assert.True(source.TryTraversal(request, out _, out _, out _));
        var entry = Vector3d.Right * Fixed64.Quarter;
        source.FinalizeTraversal(entry, default, FixedQuaternion.Identity, pool);
        world.LateSimulate();
        var saved = SerializationUtility.SerializeRecord(source, memoryPack);
        source.SetLocomotionProfile(template.CreateForActor());
        Assert.Equal(Vector3d.Right * 4, source.Handler.Move.FrameVelocity);
        Assert.Equal(world.DeltaTime, source.Handler.Water!.UnderwaterTimer);
        Assert.True(source.Handler.Water.IsSwimming);
        Assert.Equal(default, replay.Handler.Water!.UnderwaterTimer);
        SerializationUtility.PopulateRecord(replay, saved, memoryPack);
        request.Origin = entry;
        world.Simulate();
        foreach (var motor in new[] { source, replay })
        {
            Assert.True(motor.TryTraversal(request, out var step, out _, out _));
            Assert.Equal(Vector3d.Right * 3 * world.DeltaTime, step);
            motor.FinalizeTraversal(entry + step, entry, FixedQuaternion.Identity, pool);
            Assert.Equal(world.DeltaTime * 2, motor.Handler.Water!.UnderwaterTimer);
        }
        world.LateSimulate();
        source.Handler.Replace(new WaterLocomotion { CanSwim = false });
        Assert.True(source.Handler.Water.IsDiving);
        Assert.False(source.Handler.Water.IsSwimming);
        Assert.True(replay.Handler.Water.IsSwimming);
        Assert.Equal(world.DeltaTime * 2, source.Handler.Water.UnderwaterTimer);
    }

    [Fact]
    public void AbortingASurfacePressDiscardsSwimIntentAndLaunch()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Pool());
        var water = motor.Handler.Water!;
        world.Simulate();
        var press = new TrekRequest { IsRequestingJump = true, IsRequestingSwim = true };
        Assert.True(motor.TryTraversal(press, out _, out _, out _));
        Assert.True(motor.HasPendingLaunch);
        motor.AbortTraversalFrame();
        Assert.False(water.IsSwimming);
        Assert.False(water.RequestedSwimThisTraversal);
        Assert.False(motor.HasPendingLaunch);
        Assert.Equal(0, motor.Handler.JumpCount);
        water.CanBreachWater = false;
        Assert.True(motor.TryTraversal(press, out _, out _, out _));
        Assert.False(motor.HasPendingLaunch);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
    }

    [Theory]
    [InlineData(NavigationMode2D.SideView, false)]
    [InlineData(NavigationMode2D.TopDown, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(NavigationMode2D.SideView, true)]
    [InlineData(NavigationMode2D.TopDown, true)]
#endif
    public void FastPlanarEntryAndRestoreBrakeGradually(NavigationMode2D mode, bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        bool side = mode == NavigationMode2D.SideView;
        var status = side ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.NotApplicable;
        var settings = side ? NavigationMotorSettings2D.SideView((Fixed64)4) : NavigationMotorSettings2D.TopDown((Fixed64)4);
        var profile = new LocomotionProfile2D(settings).WithWater(new WaterLocomotion2D(Fixed64.One, (Fixed64)16));
        var dry = new NavigationMotionResult2D(default, status, water: NavigationWaterContact2D.Dry);
        var pool = side ? NavigationWaterContact2D.SideView(default) : NavigationWaterContact2D.TopDown();
        var source = new NavMotor2D(world, mode, dry, profile, TraversalCapability.Swim);
        var replay = new NavMotor2D(world, mode, dry, profile.CreateForActor(), TraversalCapability.Swim);
        world.Simulate();
        source.PrepareFrameMotion(default);
        var entry = new NavigationPose2D(Vector2d.Right * Fixed64.Quarter, default);
        var wet = new NavigationMotionResult2D(entry, status, water: pool);
        source.CommitFrameMotion(wet);
        world.LateSimulate();
        Assert.Equal(Vector2d.Right * (Fixed64)4, source.Handler.Water!.FrameVelocity);
        SerializationUtility.PopulateRecord(replay, SerializationUtility.SerializeRecord(source, memoryPack), memoryPack);
        replay.RefreshSupport(wet);

        world.Simulate();
        foreach (var motor in new[] { source, replay })
        {
            var target = motor.PrepareFrameMotion(default(TrekRequest2D).WithSwim(Vector2d.Zero)).Target;
            Assert.Equal(entry.Center + Vector2d.Right * (Fixed64)3 * world.DeltaTime, target.Center);
            motor.CommitFrameMotion(new NavigationMotionResult2D(target, status, water: pool));
            Assert.Equal(Vector2d.Right * (Fixed64)3, motor.Handler.Water!.FrameVelocity);
        }
        world.LateSimulate();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void UnconfirmedLaunchRetainsOnlyAcceptedSwimmingAndReportedPush(int acceptedSpeed, bool dry)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Pool());
        motor.Handler.Water!.MaxSwimSpeed = Fixed64.Two;
        motor.Handler.Water.MaxWaterAcceleration = (Fixed64)32;
        motor.Handler.Move.WaterDragFactor = default;
        world.Simulate();
        var press = new TrekRequest
        {
            IsRequestingJump = true, IsRequestingSwim = true, Direction = Vector3d.Up, Rate = TrekRate.Fast
        };
        Assert.True(motor.TryTraversal(press, out var target, out _, out _));
        var push = Vector3d.Up * world.DeltaTime;
        var travel = push + Vector3d.Up * acceptedSpeed * world.DeltaTime;
        Assert.True(target.Y > travel.Y);
        motor.FinalizeTraversal(travel, default, FixedQuaternion.Identity, dry ? Air : Pool(travel.Y),
            acceptedExternalDisplacement: push);
        world.LateSimulate();
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.Equal((Fixed64)(acceptedSpeed == 1 ? 2 : 3), motor.Handler.Move.FrameVelocity.Y);
    }

    [Fact]
    public void DisabledWaterUsesTheWholeAirBrakingBudgetHorizontally()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Pool());
        motor.Handler.Water!.IsEnabled = false;
        motor.Handler.Move.MaxAirAcceleration = (Fixed64)16;
        motor.SetVelocity(new Vector3d(5, -100, 0));
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest(), out var step, out _, out _));
        Assert.Equal(Fixed64.Quarter, step.X);
        Assert.True(step.Y < -(Fixed64)100 * world.DeltaTime);
        motor.FinalizeTraversal(step, default, FixedQuaternion.Identity, Pool());
        world.LateSimulate();
    }

    [Fact]
    public void WaterCanOnlyBeDisabledBetweenTraversals()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Pool());
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { IsRequestingSwim = true }, out _, out _, out _));
        foreach (var module in new LocomotionModule[] { motor.Handler.Water!, motor.Handler.Jump!, motor.Handler.Platform })
        {
            var saved = SerializationUtility.SerializeRecord(module, false);
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(module, saved, false));
        }
        Assert.Throws<InvalidOperationException>(() => motor.Handler.Water!.IsEnabled = false);
        Assert.True(motor.Handler.Water!.IsEnabled);
        motor.AbortTraversalFrame();
        world.LateSimulate();
        motor.Handler.Water!.IsEnabled = false;
        Assert.False(motor.Handler.Water.IsSwimming);
        motor.Handler.Replace(new WaterLocomotion());
        motor.Handler.Replace(new WaterLocomotion { IsEnabled = false });
        Assert.False(motor.Handler.Water.IsEnabled);
        motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest(), out var fall, out _, out _));
        motor.FinalizeTraversal(fall, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(motor.IsInGas);
        motor.SyncTraversalState(Pool());
        motor.SyncTraversalState(Air);
        motor.SyncTraversalState(Pool());
        motor.Handler.Install(new WaterLocomotion());
        Assert.Equal(default, motor.Handler.Water.UnderwaterTimer);
    }

    [Fact]
    public void LateWaterInstallationRejectsAnUnrepresentableTopDownEntry()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        var wet = NavigationWaterContact2D.TopDown();
        var motor = new NavMotor2D(world, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable),
            new LocomotionProfile2D(default), TraversalCapability.Swim);
        world.Simulate();
        motor.PrepareFrameMotion(default);
        var far = new NavigationPose2D(new Vector2d(Fixed64.MaxValue, Fixed64.One), default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(far, NavigationSupportStatus.NotApplicable, water: wet));
        world.LateSimulate();
        motor.SetLocomotionProfile(motor.Handler.Profile.WithWater(
            new WaterLocomotion2D((Fixed64)4, (Fixed64)8, waterDragFactor: default(Fixed64))));
        world.Simulate();
        var input = default(TrekRequest2D).WithSwim(Vector2d.Right);
        Assert.Throws<OverflowException>(() => motor.PrepareFrameMotion(input));
        Assert.False(motor.HasPreparedMotion);
        Assert.Equal(far, motor.Pose);
        world.LateSimulate();
    }

    [Fact]
    public void RecoveryAfterDrowningCallbackKeepsAcceptedSwimmingAndBreath()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var pool = Pool(Fixed64.One);
        var motor = new NavMotor(world, pool);
        var water = motor.Handler.Water!;
        water.HoldBreathTime = world.DeltaTime;
        var failure = new InvalidOperationException();
        motor.Events.OnDrowning = _ => throw failure;
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { IsRequestingSwim = true }, out _, out _, out _));
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, pool)));
        Assert.False(motor.TraversalInProgress);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, pool);
        world.LateSimulate();
        Assert.True(water.IsSwimming);
        Assert.Equal(world.DeltaTime, water.UnderwaterTimer);
        Assert.False(water.RequestedSwimThisTraversal);
    }

    [Fact]
    public void ReentryRetiresFallBeforeNotifyingTheHost()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        world.Forces.GravityForce = (Fixed64)8;
        var motor = new NavMotor(world, Pool());
        motor.Handler.Jump!.CooldownTime = default;
        var press = new TrekRequest { IsRequestingJump = true };
        world.Simulate();
        Assert.True(motor.TryTraversal(press, out var rise, out _, out _));
        motor.FinalizeTraversal(rise, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();

        motor.SetVelocity(Vector3d.Down);
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = rise }, out var down, out _, out _));
        motor.FinalizeTraversal(rise + down, rise, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(motor.IsFalling);

        var failure = new InvalidOperationException();
        motor.Events.OnStopWaterBreach = () => throw failure;
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = rise + down }, out _, out _, out _));
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            motor.FinalizeTraversal(default, rise + down, FixedQuaternion.Identity, Pool())));
        Assert.False(motor.TraversalInProgress);
        world.LateSimulate();
        Assert.True(motor.IsInLiquid);
        Assert.False(motor.IsFalling);
        world.Simulate();
        Assert.True(motor.TryTraversal(press, out _, out _, out _));
        Assert.True(motor.HasPendingLaunch);
        motor.AbortTraversalFrame();
        world.LateSimulate();
    }

    [Theory]
    [InlineData(1, 0, 1)]  // Quarter turn, world right is local forward.
    [InlineData(1, 0, 0)]  // Half turn, world right is local left.
    [InlineData(-1, 0, 4)] // Oblique yaw with an exact unit determinant.
    [InlineData(1, 0, 2)]  // The rounded determinant falls just below one.
    [InlineData(2, 0, 9, true)] // Exercise the other row of the rounded inverse.
    [InlineData(1, 0, 64)] // Transposing this rounded basis changes the step by one raw unit.
    [InlineData(0, 1, 1)]  // Roll takes the input off the local swim plane.
    public void RotatedSwimMatchesTheFullInverseAtFixedPointPrecision(int y, int z, int w, bool forward = false)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        var motor = new NavMotor(world, Pool());
        motor.Handler.Water!.MaxWaterAcceleration = (Fixed64)32;
        var request = new TrekRequest
        {
            Rotation = new FixedQuaternion(default, (Fixed64)y, (Fixed64)z, (Fixed64)w),
            Direction = forward ? Vector3d.Forward : Vector3d.Right,
            Rate = TrekRate.Fast,
            IsRequestingSwim = true
        };

        world.Simulate();
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        var basis = request.Rotation.ToMatrix3x3();
        var local = Fixed3x3.InverseTransformDirection(basis, request.Direction);
        var speed = motor.MaxHoritzontalSpeedInDirection(local, request.Rate);
        var expected = Fixed3x3.TransformDirection(basis, local * speed)
            * (Fixed64.One - motor.Handler.Move.WaterDragFactor);
        Assert.Equal(expected, step);
        motor.FinalizeTraversal(step, default, request.Rotation, Pool(), step);
        Assert.Equal(expected, motor.Handler.Move.FrameVelocity);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SwimSpeedUsesTheActorsAxesAndReturnsWorldTravel(bool turned, bool circular)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Pool());
        var water = motor.Handler.Water!;
        water.MaxSwimSpeed = Fixed64.Two;
        water.MaxSwimSidewaysSpeed = circular ? Fixed64.Two : Fixed64.One;
        water.MaxWaterAcceleration = (Fixed64)32;
        motor.Handler.Move.WaterDragFactor = default;
        // This exact unit quaternion cycles the axes, taking local forward to world right.
        var facing = turned ? new FixedQuaternion(Fixed64.Half, Fixed64.Half, Fixed64.Half, Fixed64.Half)
            : FixedQuaternion.Identity;
        var request = new TrekRequest
        {
            Direction = Vector3d.Right,
            Rotation = facing,
            Rate = TrekRate.Fast,
            IsRequestingSwim = true
        };
        world.Simulate();
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.Equal(Vector3d.Right * (turned || circular ? Fixed64.Two : Fixed64.One) * world.DeltaTime, step);
        Assert.Equal(Fixed64.Zero, motor.MaxHoritzontalSpeedInDirection(Vector3d.Up, TrekRate.Fast));
        motor.FinalizeTraversal(step, default, facing, Pool());
        world.LateSimulate();
    }
}
