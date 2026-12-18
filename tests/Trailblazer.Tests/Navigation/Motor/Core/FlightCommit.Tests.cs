using System;
using System.Collections.Generic;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class FlightCommitTests
{
    private static TrekCondition Air => new() { Medium = TraversalMedium.Gas };
    private static TrekCondition Floor => new()
    {
        Medium = TraversalMedium.Solid, GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
    };
    private static TrekCondition Ramp => new()
    {
        Medium = TraversalMedium.Solid, GroundState = new GroundCondition { SurfaceNormal = new Vector3d(4, 3, 0).Normalized }
    };
    private static TrekRequest Flight => new()
    {
        IsRequestingFlight = true, Direction = Vector3d.Up, Rate = TrekRate.Fast
    };

    private static Vector3d Prepare(NavMotor motor, TrekRequest request)
    {
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        return step;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbortedFlightLeavesTheSameRetryAsNoRequest(bool jumping)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, jumping ? Floor : Air);
        var control = new NavMotor(world, jumping ? Floor : Air);
        var request = new TrekRequest { IsRequestingJump = jumping, IsHoldingJump = jumping };
        world.Simulate();
        foreach (var actor in new[] { motor, control })
        {
            actor.Handler.Forces.GravityForce = (Fixed64)8;
            actor.Handler.Jump!.BaseJumpHeight = Fixed64.One;
            actor.Handler.Jump.ExtraJumpHeight = Fixed64.One;
            actor.Handler.Fall.CanControlDescent = true;
            actor.Handler.Fall.ControlledDescentTerminalSpeed = Fixed64.One;
            actor.Handler.Fall.ControlledDescentDeceleration = (Fixed64)8;
            var step = Prepare(actor, request);
            actor.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
            Assert.Equal(jumping, actor.Handler.Jump.IsHoldingJump);
            Assert.Equal(!jumping, actor.IsFalling);
        }
        world.LateSimulate();

        world.Simulate();
        var retry = Flight;
        retry.IsHoldingJump = jumping;
        retry.IsRequestingControlledDescent = !jumping;
        Prepare(motor, retry);
        motor.AbortTraversalFrame();
        motor.Handler.Fly!.CanFly = control.Handler.Fly!.CanFly = false;
        var expected = Prepare(control, retry);
        var actual = Prepare(motor, retry);
        Assert.Equal(expected, actual);
        Assert.False(motor.IsFlying);
        Assert.Equal(jumping, motor.IsJumping);
        Assert.Equal(jumping, motor.Handler.Jump!.IsHoldingJump);
        Assert.Equal(!jumping, motor.IsFalling);
        motor.FinalizeTraversal(actual, default, FixedQuaternion.Identity, Air);
        control.FinalizeTraversal(expected, default, FixedQuaternion.Identity, Air);
        Assert.Equal(control.Handler.Fall.IsControlledDescending, motor.Handler.Fall.IsControlledDescending);
        Assert.Equal(control.Handler.Move.FrameVelocity, motor.Handler.Move.FrameVelocity);
        world.LateSimulate();

        world.Simulate();
        motor.Handler.Fly.CanFly = true;
        var turn = Flight;
        // Local up points along world forward for this exact cyclic rotation.
        turn.Rotation = new FixedQuaternion(Fixed64.Half, Fixed64.Half, Fixed64.Half, Fixed64.Half);
        turn.Direction = Vector3d.Forward;
        var flight = Prepare(motor, turn);
        Assert.True(flight.Z > Fixed64.Zero);
        Assert.Equal(!jumping, motor.Handler.Fall.IsControlledDescending);
        Assert.Equal(jumping, motor.Handler.Jump.IsHoldingJump);
        motor.FinalizeTraversal(flight, default, turn.Rotation, Air);
        Assert.True(motor.IsFlying);
        Assert.False(motor.InLimbo);
        Assert.False(motor.IsFalling);
        Assert.False(motor.Handler.Fall.IsControlledDescending);
        Assert.False(motor.IsJumping);
        Assert.False(motor.Handler.Jump.IsHoldingJump);
        Assert.Equal(jumping ? 1 : 0, motor.Handler.Jump.JumpCount);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RetuningAndReplayKeepAcceptedFlightUntilSupportReturns(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Air);
        world.Simulate();
        var rise = Prepare(motor, Flight);
        var fly = motor.Handler.Fly!;
        var record = SerializationUtility.SerializeRecord(fly, memoryPack);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(fly, record, memoryPack));
        Assert.Throws<InvalidOperationException>(() => fly.IsEnabled = false);
        Assert.Throws<InvalidOperationException>(() => motor.SyncTraversalState(Floor));
        Assert.True(motor.HasPendingFlight);
        var clipped = rise / 2;
        motor.FinalizeTraversal(clipped, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        var speed = clipped * 16;
        motor.Handler.Replace(new MoveLocomotion());
        motor.Handler.Replace(new FlyLocomotion());
        Assert.Equal(speed, motor.Handler.Move.FrameVelocity);
        Assert.True(motor.IsFlying);
        motor.SetLocomotionProfile(LocomotionProfile.CreateDefault());
        Assert.True(motor.IsFlying);
        Assert.Equal(speed, motor.Handler.Move.FrameVelocity);
        Assert.False(fly.IsFlying);

        var replay = new NavMotor(world, Air);
        SerializationUtility.PopulateRecord(replay, SerializationUtility.SerializeRecord(motor, memoryPack), memoryPack);
        world.Simulate();
        foreach (var actor in new[] { motor, replay })
        {
            Assert.True(actor.IsFlying);
            Assert.Equal(speed, actor.Handler.Move.FrameVelocity);
            var step = Prepare(actor, Flight);
            Assert.Equal(Vector3d.Up * Fixed64.FromFraction(3, 32), step);
            actor.FinalizeTraversal(clipped + step, clipped, FixedQuaternion.Identity, Air);
            Assert.True(actor.IsFlying);
            actor.SyncTraversalState(Floor);
            Assert.False(actor.IsFlying);
        }
        world.LateSimulate();
    }

    [Fact]
    public void FlightToSwimmingPublishesReleaseBeforeEntryAndRepeatsOnlyExposure()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        var water = motor.Handler.Water!;
        water.HoldBreathTime = world.DeltaTime;
        var pool = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = Fixed64.One };
        var swim = new TrekRequest { IsRequestingSwim = true };
        var signals = new List<string>();
        motor.Events.OnStartFlight = () => signals.Add("fly");
        motor.Events.OnStopFlight = () =>
        {
            Assert.False(motor.TraversalInProgress);
            Assert.False(motor.IsFlying);
            Assert.True(water.IsSwimming);
            Assert.True(motor.IsInLiquid);
            signals.Add("leave air");
        };
        motor.Events.OnStartSwim = () => signals.Add("swim");
        motor.Events.OnStopSwim = () => signals.Add("drift");
        motor.Events.OnDrowning = duration =>
        {
            Assert.Equal(water.UnderwaterTimer, duration);
            signals.Add("exposure");
        };

        void Step(TrekRequest input, TrekCondition contact)
        {
            world.Simulate();
            Prepare(motor, input);
            motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, contact);
            world.LateSimulate();
        }

        world.Simulate();
        Prepare(motor, Flight);
        motor.AbortTraversalFrame();
        world.LateSimulate();
        Assert.Empty(signals);
        Step(Flight, Air);
        Step(Flight, Air);
        Step(swim, pool);
        Step(swim, pool);
        Step(default, pool);
        Assert.Equal(new[] { "fly", "leave air", "swim", "exposure", "exposure", "drift", "exposure" }, signals);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void LoadingFlightPreservesSubscriptionsWithoutReplayingAndResetRetiresThem(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        world.Simulate();
        Prepare(motor, Flight);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        int starts = 0, stops = 0;
        motor.Events.OnStartFlight = () => starts++;
        motor.Events.OnStopFlight = () => stops++;
        motor.Handler.Fly!.IsEnabled = false;
        Assert.Equal(1, stops);
        SerializationUtility.PopulateRecord(motor, saved, memoryPack);
        Assert.True(motor.IsFlying);
        motor.Handler.Replace(new FlyLocomotion());
        Assert.True(motor.IsFlying);
        Assert.Equal((0, 1), (starts, stops));
        motor.Handler.Remove<FlyLocomotion>();
        Assert.Equal(2, stops);
        SerializationUtility.PopulateRecord(motor, saved, memoryPack);
        motor.OnInitialize(Air);
        Assert.Null(motor.Events.OnStartFlight);
        Assert.Null(motor.Events.OnStopFlight);
        Assert.Equal((0, 2), (starts, stops));
    }

    [Fact]
    public void UnexpectedImmersionUsesSwimIntentInsteadOfFlight()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        var request = Flight;
        request.IsRequestingSwim = true;
        world.Simulate();
        Prepare(motor, request);
        Assert.True(motor.HasPendingFlight);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity,
            new TrekCondition { Medium = TraversalMedium.Liquid });
        Assert.False(motor.IsFlying);
        Assert.True(motor.Handler.Water!.IsSwimming);
        world.LateSimulate();
    }

    [Fact]
    public void InstallingFlyDoesNotResumeDisabledFlight()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air, LocomotionProfile.CreateCoreOnly());
        motor.Handler.Install(new FlyLocomotion());
        Assert.False(motor.IsFlying);
        world.Simulate();
        var step = Prepare(motor, Flight);
        motor.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(motor.IsFlying);
        motor.Handler.Replace(new FlyLocomotion { IsEnabled = false });
        Assert.False(motor.IsFlying);
        motor.Handler.Fly!.IsEnabled = true;
        Assert.False(motor.IsFlying);
        motor.Handler.Replace(new FlyLocomotion());
        Assert.False(motor.IsFlying);
    }

    [Fact]
    public void FloorCorrectionDoesNotLaunchAHover()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Floor);
        motor.Handler.Fly!.MaxFlyAcceleration = (Fixed64)16;
        world.Simulate();
        Prepare(motor, new TrekRequest());
        motor.FinalizeTraversal(Vector3d.Up * Fixed64.Quarter, default, FixedQuaternion.Identity, Floor);
        world.LateSimulate();

        world.Simulate();
        Assert.Equal(default, Prepare(motor, new TrekRequest { IsRequestingFlight = true }));
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Floor);
        Assert.False(motor.IsFlying);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LandingObserverPreservesOnlyAnUnfinishedFall(bool steep)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        world.Simulate();
        var down = Prepare(motor, new TrekRequest());
        motor.FinalizeTraversal(down, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.True(motor.IsFalling);

        world.Simulate();
        motor.Events.OnLandedFall = () => throw new InvalidOperationException();
        Prepare(motor, Flight);
        Assert.True(motor.IsFalling);
        var support = steep ? Ramp : Floor;
        Assert.Throws<InvalidOperationException>(() => motor.FinalizeTraversal(down, down, FixedQuaternion.Identity, support));
        Assert.False(motor.TraversalInProgress);
        motor.FinalizeTraversal(down, down, FixedQuaternion.Identity, Air);
        Assert.Equal(support, motor.CurrentState.ToTrekCondition());
        Assert.Equal(Air, motor.CurrentState.PreviousState);
        Assert.False(motor.IsFlying);
        Assert.Equal(steep, motor.IsFalling);
        world.LateSimulate();

        world.Simulate();
        Prepare(motor, new TrekRequest { IsRequestingJump = true });
        Assert.Equal(!steep, motor.HasPendingLaunch);
        motor.AbortTraversalFrame();
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LandingEndsControlledDescentEvenWhenTheFallContinuesOrAnObserverThrows(bool steep)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Air);
        var fall = motor.Handler.Fall;
        fall.CanControlDescent = true;
        var position = Vector3d.Up;
        for (int i = 0; i < 2; i++)
        {
            world.Simulate();
            var step = Prepare(motor, new TrekRequest { IsRequestingControlledDescent = true });
            motor.FinalizeTraversal(position + step, position, FixedQuaternion.Identity, Air);
            position += step;
            world.LateSimulate();
        }
        Assert.True(fall.IsControlledDescending);

        world.Simulate();
        var fallStart = fall.FallStart;
        motor.Events.OnStopFall = height =>
        {
            Assert.False(motor.TraversalInProgress);
            Assert.Equal(fallStart, height);
            Assert.Equal(Fixed64.Zero, fall.FallHeight);
            throw new InvalidOperationException();
        };
        Prepare(motor, Flight);
        if (steep)
        {
            motor.FinalizeTraversal(default, position, FixedQuaternion.Identity, Ramp);
            Assert.True(motor.IsFalling);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => motor.FinalizeTraversal(default, position, FixedQuaternion.Identity, Floor));
            Assert.False(motor.TraversalInProgress);
            Assert.Equal(default, fall.FallHeight);
        }
        Assert.False(fall.IsControlledDescending);
        world.LateSimulate();

        world.Simulate();
        var rise = Prepare(motor, Flight);
        motor.FinalizeTraversal(rise, default, FixedQuaternion.Identity, Air);
        Assert.True(motor.IsFlying);
        Assert.False(fall.IsControlledDescending);
        Assert.Equal(default, fall.FallHeight);
        world.LateSimulate();
    }

    [Fact]
    public void HoverAndExitOnlyPublishOnAcceptance()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        world.Simulate();
        Assert.True(Prepare(motor, Flight).Y > Fixed64.Zero);
        Assert.False(motor.IsFlying);
        Assert.False(motor.Handler.Fly!.IsFlying);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Air);
        Assert.True(motor.IsFlying);
        Assert.Equal(default, motor.Handler.Move.FrameVelocity);
        world.LateSimulate();

        world.Simulate();
        Assert.True(Prepare(motor, new TrekRequest()).Y < Fixed64.Zero);
        Assert.True(motor.IsFlying);
        motor.AbortTraversalFrame();
        Assert.True(motor.IsFlying);
        Assert.True(motor.Handler.IsInControl);
        motor.Handler.Fly.CanFly = false;
        var fall = Prepare(motor, Flight);
        Assert.True(motor.IsFlying);
        Assert.True(fall.Y < Fixed64.Zero);
        motor.FinalizeTraversal(fall, default, FixedQuaternion.Identity, Air);
        Assert.False(motor.IsFlying);
        Assert.True(motor.IsFalling);
        world.LateSimulate();
    }
}
