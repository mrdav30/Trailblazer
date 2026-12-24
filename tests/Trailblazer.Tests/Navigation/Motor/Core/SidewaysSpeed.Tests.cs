using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class SidewaysSpeedTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AccelerationBoundsDirectAndComposedTravelWhenSquaresSaturate(bool diagonal)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        world.Forces.GravityForce = Fixed64.Zero;
        var contact = Contact(false);
        var tuning = LocomotionProfile.CreateCoreOnly();
        tuning.Move.MaxGroundAcceleration = (Fixed64)50_000;
        tuning.Move.MaxSidewaysSpeed = (Fixed64)(diagonal ? 160_000 : 100_000);
        tuning.Move.Speeds = TrekSpeeds.Uniform(tuning.Move.MaxSidewaysSpeed);
        var motor = new NavMotor(world, contact, tuning.CreateForActor());
        var actor = new Controller(world, swimming: false);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Half, (Fixed64)2, Fixed64.One),
            default, default, TraversalMedia.Solid, default);
        actor.Activate(contact, Vector3d.Up, profile, FixedQuaternion.Identity,
            globalId: new Guid(1, 0, 0, new byte[8]), modules: NavigatorModules.Motor);
        actor.Motor!.SetLocomotionProfile(tuning);
        // Both inputs target speed 100,000. The 3:4 diagonal must share one acceleration budget.
        var direction = diagonal ? new Vector3d(Fixed64.FromFraction(3, 8), default, Fixed64.Half) : Vector3d.Right;
        var expected = diagonal ? new Vector3d(30_000, 0, 40_000) : Vector3d.Right * 50_000;
        var request = new TrekRequest { Direction = direction, Speed = TrekSpeed.Fast };
        world.Simulate();
        actor.ApplyInputTrekRequest(direction, request.Speed);
        actor.Simulate();
        Assert.True(motor.Simulate(request, out var travel, out _, out _));
        Assert.Equal(expected, travel);
        Assert.Equal(expected, actor.Travel);
        actor.LateSimulate();
        motor.LateSimulate(travel, default, request.Rotation, contact);
        world.LateSimulate();
        Assert.Equal(expected, motor.Handler.Move.FrameVelocity);
        Assert.Equal(expected, actor.Motor.Handler.Move.FrameVelocity);
        actor.Reset();
    }

    [Fact]
    public void ZeroPresetStopsGroundInputEvenWhenBackwardAndSidewaysLimitsArePositive()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Contact(false));
        var tuning = LocomotionProfile.CreateCoreOnly();
        tuning.Move.Speeds = new TrekSpeeds(Fixed64.Zero, Fixed64.One, Fixed64.Two);
        motor.SetLocomotionProfile(tuning);
        var actor = new Controller(world, swimming: false);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Half, (Fixed64)2, Fixed64.One),
            default, default, TraversalMedia.Solid, default);
        actor.Activate(Contact(false), Vector3d.Up, profile, FixedQuaternion.Identity,
            globalId: new Guid(1, 0, 0, new byte[8]), modules: NavigatorModules.Motor);
        actor.Motor!.SetLocomotionProfile(tuning.CreateForActor());
        var request = new TrekRequest
        {
            Direction = (Vector3d.Right + Vector3d.Backward) * Fixed64.Half,
            Speed = TrekSpeed.Slow
        };
        world.Simulate();
        Assert.Equal(Fixed64.Zero, motor.GetHorizontalTargetSpeed(Vector3d.Backward, request.Speed));
        Assert.Equal(Fixed64.Zero, motor.GetHorizontalTargetSpeed(Vector3d.Right, request.Speed));
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(Vector3d.Zero, step);
        actor.ApplyInputTrekRequest(request.Direction, request.Speed);
        actor.Simulate();
        Assert.Equal(step, actor.Travel);
        actor.LateSimulate();
        motor.LateSimulate(step, default, request.Rotation, Contact(false));
        world.LateSimulate();
        Assert.Equal(Vector3d.Zero, motor.Handler.Move.FrameVelocity);
        Assert.Equal(Vector3d.Up, actor.Position);
        actor.Reset();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ZeroStrafePreservesLongitudinalInputAndAllowsRetry(bool swimming)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var contact = Contact(swimming);
        var motor = new NavMotor(world, contact);
        Configure(motor, swimming);
        world.Simulate();

        var request = new TrekRequest
        {
            Speed = TrekSpeed.Fast,
            Direction = Vector3d.Forward,
            IsRequestingSwim = swimming
        };
        Assert.True(motor.Simulate(request, out var forward, out _, out _));
        Assert.Equal(Vector3d.Forward * Fixed64.Quarter, forward);
        Assert.Equal((Fixed64)8, motor.GetHorizontalTargetSpeed(Vector3d.Forward, TrekSpeed.Fast));
        Assert.Equal(Fixed64.Zero, motor.GetHorizontalTargetSpeed(Vector3d.Right, TrekSpeed.Fast));
        Assert.Equal(Fixed64.Zero, motor.GetHorizontalTargetSpeed(Vector3d.Up, TrekSpeed.Fast));
        motor.AbortTraversalFrame();
        Assert.False(motor.TraversalInProgress);
        Assert.False(motor.Handler.Water!.IsSwimming);

        request.Direction = Vector3d.Right;
        Assert.True(motor.Simulate(request, out var sideways, out _, out _));
        Assert.Equal(Vector3d.Zero, sideways);
        motor.AbortTraversalFrame();

        request.Direction = (Vector3d.Right + Vector3d.Backward) * Fixed64.Half;
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(Vector3d.Backward * Fixed64.FromFraction(swimming ? 4 : 2, 32), step);
        motor.LateSimulate(step, default, request.Rotation, contact);
        world.LateSimulate();
        Assert.False(motor.TraversalInProgress);
        Assert.Equal(step * 32, motor.Handler.Move.FrameVelocity);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ApproachCannotRestoreStrafeAtAnOffAxisWaypoint(bool swimming, bool rotated)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Contact(swimming));
        Configure(motor, swimming);
        var request = new TrekRequest
        {
            Rotation = rotated ? FixedQuaternion.FromDirection(Vector3d.Right) : FixedQuaternion.Identity,
            Direction = new Vector3d(Fixed64.Half, swimming ? Fixed64.Half : default, Fixed64.Half),
            Speed = TrekSpeed.Fast,
            IsRequestingSwim = swimming
        };
        world.Simulate();
        var target = request.Direction * Fixed64.Two * world.DeltaTime;
        Assert.True(motor.Simulate(request, out var step, out _, out _, target));
        var expected = (rotated ? Vector3d.Right : Vector3d.Forward) * world.DeltaTime;
        expected.Y = target.Y;
        Assert.Equal(expected, step);
        motor.AbortTraversalFrame();
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApproachCannotSupplyMoreLateralTravelThanThePreparedStep(bool swimming)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Contact(swimming));
        Configure(motor, swimming);
        var limit = Fixed64.FromFraction(1, 8);
        motor.Handler.Move.MaxSidewaysSpeed = motor.Handler.Water!.MaxSwimSidewaysSpeed = limit;
        var request = new TrekRequest
        {
            Direction = Vector3d.Forward + Vector3d.Right * Fixed64.FromFraction(1, 128),
            Speed = TrekSpeed.Fast,
            IsRequestingSwim = swimming
        };
        world.Simulate();
        var target = new Vector3d(1, 0, 1) * world.DeltaTime;
        Assert.True(motor.Simulate(request, out var unbounded, out _, out _));
        Assert.True(unbounded.X > Fixed64.Zero && unbounded.X <= limit * world.DeltaTime);
        motor.AbortTraversalFrame();
        Assert.True(motor.Simulate(request, out var step, out _, out _, target));
        Assert.Equal(unbounded.X, step.X);
        Assert.Equal(target.Z, step.Z);
        motor.LateSimulate(step, default, request.Rotation, Contact(swimming));
        world.LateSimulate();
    }

    [Theory]
    [InlineData(4, 1, 1)]
    [InlineData(-4, -1, -4)]
    public void ApproachPreservesMomentumOnDisabledAxes(int initialZ, int targetZ, int expectedZ)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Contact(false));
        motor.Handler.Move.MaxSidewaysSpeed = Fixed64.Zero;
        motor.Handler.Move.MaxGroundAcceleration = Fixed64.Zero;
        motor.Handler.Move.MaxBackwardsSpeed = Fixed64.Zero;
        motor.SetVelocity(new Vector3d(3, 0, initialZ));
        var request = new TrekRequest { Direction = Vector3d.Forward, Speed = TrekSpeed.Fast };
        world.Simulate();
        var target = new Vector3d(1, 0, targetZ) * world.DeltaTime;
        Assert.True(motor.Simulate(request, out var step, out _, out _, target));
        Assert.Equal(new Vector3d(3, 0, expectedZ) * world.DeltaTime, step);
        motor.LateSimulate(step, default, request.Rotation, Contact(false));
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NavigatorCanAbortAndCommitWithoutStrafing(bool swimming)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var actor = new Controller(world, swimming);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Half, (Fixed64)2, Fixed64.One),
            default, default, TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.Swim);
        actor.Activate(Contact(swimming), Vector3d.Up, profile, FixedQuaternion.Identity,
            globalId: new Guid(1, 0, 0, new byte[8]), modules: NavigatorModules.Motor);
        Configure(actor.Motor!, swimming);
        world.Simulate();
        actor.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast, isRequestingSwim: swimming);
        actor.Simulate();
        Assert.Equal(Vector3d.Zero, actor.Travel);
        actor.AbortFrameMotion();
        Assert.False(actor.HasPreparedFrame);
        Assert.False(actor.Motor!.TraversalInProgress);

        var direction = swimming ? Vector3d.Up : Vector3d.Forward;
        actor.ApplyInputTrekRequest(direction, TrekSpeed.Fast, isRequestingSwim: swimming);
        actor.Simulate();
        Assert.Equal(direction * Fixed64.Quarter, actor.Travel);
        actor.LateSimulate();
        world.LateSimulate();
        Assert.Equal(Vector3d.Up + direction * Fixed64.Quarter, actor.Position);
        actor.Reset();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(17)]
    public void TinyPositiveSidewaysLimitKeepsBothAxesAvailable(int raw)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Contact(false));
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var minimum = Fixed64.FromRaw(raw);
        motor.Handler.Move.MaxSidewaysSpeed = minimum;
        motor.Handler.Move.Speeds = TrekSpeeds.FromMaximum((Fixed64)8);
        Assert.Equal(minimum, motor.GetHorizontalTargetSpeed(Vector3d.Right, TrekSpeed.Fast));
        Assert.Equal((Fixed64)8, motor.GetHorizontalTargetSpeed(Vector3d.Forward, TrekSpeed.Fast));
        Assert.Equal(Fixed64.Zero, motor.GetHorizontalTargetSpeed(Vector3d.Up, TrekSpeed.Fast));
        world.Simulate();
        var request = new TrekRequest { Direction = Vector3d.Forward * Fixed64.FromFraction(1, 8), Speed = TrekSpeed.Fast };
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(Vector3d.Forward * world.DeltaTime, step);
        motor.AbortTraversalFrame();
        world.LateSimulate();
    }

    private static TrekCondition Contact(bool swimming) => swimming
        ? new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = (Fixed64)100 }
        : new TrekCondition { Medium = TraversalMedium.Solid, GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up } };

    private static void Configure(NavMotor motor, bool swimming)
    {
        var move = motor.Handler.Move;
        move.Speeds = TrekSpeeds.FromMaximum((Fixed64)8);
        move.MaxBackwardsSpeed = (Fixed64)4;
        move.MaxGroundAcceleration = (Fixed64)1024;
        motor.Handler.Water!.WaterDragFactor = Fixed64.Zero;
        if (swimming)
        {
            var water = motor.Handler.Water!;
            water.MaxSwimSidewaysSpeed = Fixed64.Zero;
            water.Speeds = TrekSpeeds.FromMaximum((Fixed64)8);
            water.MaxWaterAcceleration = (Fixed64)1024;
            water.SwimAccelerationModifier = Fixed64.One;
        }
        else
            move.MaxSidewaysSpeed = Fixed64.Zero;
    }

    private sealed class Controller(TrailblazerWorldContext world, bool swimming) : Navigator(world)
    {
        public Vector3d Travel => _locomotionDisplacement;

        public override void CheckTrekCondition()
        {
            if (swimming)
                SetWaterContact((Fixed64)100);
            else
                SetGroundContact(Fixed64.Zero, Vector3d.Up);
        }
    }
}
