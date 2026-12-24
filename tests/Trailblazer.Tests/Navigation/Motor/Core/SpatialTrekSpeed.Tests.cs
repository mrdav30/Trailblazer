using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class SpatialTrekSpeedTests
{
    private static TrekCondition Floor => new()
    {
        Medium = TraversalMedium.Solid,
        GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
    };

    private static TrekCondition Pool => new() { Medium = TraversalMedium.Liquid, SurfaceLevel = (Fixed64)100 };
    private static TrekCondition Air => new() { Medium = TraversalMedium.Gas };

    [Fact]
    public void AccelerationBoundSharesOneBudgetAcrossAllFlightAxes()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Air);
        var fly = motor.Handler.Fly!;
        fly.Speeds = TrekSpeeds.Uniform((Fixed64)160_000);
        fly.MaxHorizontalSpeed = fly.MaxAscendSpeed = (Fixed64)160_000;
        fly.MaxFlyAcceleration = (Fixed64)70_000;
        var request = new TrekRequest
        {
            Direction = new Vector3d(2, 3, -6) / 8,
            Speed = TrekSpeed.Fast,
            IsRequestingFlight = true
        };
        world.Simulate();
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(new Vector3d(20_000, 30_000, -60_000), step);
        motor.LateSimulate(step, default, request.Rotation, Air);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(-64)]
    [InlineData(64)]
    public void AccelerationBoundBrakesNearUnitSpeedWithoutSnappingToOne(int adjustment)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Floor);
        var current = new Vector3d(Fixed64.One + Fixed64.FromRaw(adjustment), default, Fixed64.MinIncrement);
        motor.SetVelocity(current);
        motor.Handler.Move.MaxGroundAcceleration = Fixed64.Half;
        world.Simulate();
        Assert.True(motor.Simulate(default, out var step, out _, out _));
        var change = current - step;
        Assert.True(change.X >= Fixed64.Half - Fixed64.MinIncrement);
        Assert.True(Vector3d.CompareMagnitudeSquared(change, Vector3d.Right * Fixed64.Half) <= 0);
        motor.LateSimulate(step, default, FixedQuaternion.Identity, Floor);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void AccelerationBoundsSubSquareTravel(int accelerationRaw, int expectedRaw)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Floor);
        var move = motor.Handler.Move;
        move.MaxSidewaysSpeed = Fixed64.One;
        move.MaxGroundAcceleration = Fixed64.FromRaw(accelerationRaw);
        move.Speeds = TrekSpeeds.Uniform(Fixed64.MinIncrement);
        world.Simulate();
        var request = new TrekRequest { Direction = Vector3d.Right, Speed = TrekSpeed.Fast };
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(Vector3d.Right * Fixed64.FromRaw(expectedRaw), step);
        motor.LateSimulate(step, default, request.Rotation, Floor);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AccelerationBoundRejectsUnrepresentableChangesBeforeRetry(bool reverse, bool minimumDelta)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Floor);
        var move = motor.Handler.Move;
        move.Speeds = TrekSpeeds.Uniform(Fixed64.MaxValue);
        move.MaxSidewaysSpeed = Fixed64.MaxValue;
        move.MaxGroundAcceleration = Fixed64.One;
        var current = Vector3d.Right * (minimumDelta ? Fixed64.MinIncrement : Fixed64.MaxValue);
        motor.SetVelocity(current);
        world.Simulate();
        var request = new TrekRequest { Direction = reverse ? Vector3d.Left : Vector3d.Forward, Speed = TrekSpeed.Fast };
        Assert.Throws<OverflowException>(() => motor.Simulate(request, out _, out _, out _));
        Assert.False(motor.TraversalInProgress);
        Assert.Equal(current, motor.Handler.Move.FrameVelocity);
        move.Speeds = TrekSpeeds.Uniform(current.X);
        request.Direction = Vector3d.Right;
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(current, step);
        motor.LateSimulate(step, default, request.Rotation, Floor);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AccelerationBoundAndFlightCapRespectOneRawUnitAcrossAxes(bool constrainFlight, bool equalSpeed)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(1);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Air);
        var fly = motor.Handler.Fly!;
        fly.Speeds = TrekSpeeds.Uniform(equalSpeed ? Fixed64.MinIncrement : Fixed64.Two);
        fly.MaxHorizontalSpeed = constrainFlight ? Fixed64.MinIncrement : Fixed64.Two;
        fly.MaxFlyAcceleration = constrainFlight ? Fixed64.Two : Fixed64.MinIncrement;
        var request = new TrekRequest
        {
            Direction = equalSpeed
                ? new Vector3d(Fixed64.FromFraction(3, 4), default, Fixed64.FromFraction(5, 8))
                : (Vector3d.Right + Vector3d.Forward) * Fixed64.Half,
            Speed = TrekSpeed.Fast,
            IsRequestingFlight = true
        };
        world.Simulate();
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(Vector3d.Right * Fixed64.MinIncrement, step);
        motor.LateSimulate(step, default, request.Rotation, Air);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FlatTravelStaysHorizontalUnderPitchAndRoll(bool vertical)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Floor);
        var move = motor.Handler.Move;
        move.Speeds = TrekSpeeds.Uniform((Fixed64)9);
        move.MaxSidewaysSpeed = move.MaxBackwardsSpeed = (Fixed64)9;
        move.MaxGroundAcceleration = (Fixed64)1024;
        var request = new TrekRequest
        {
            Direction = Vector3d.Left,
            Speed = TrekSpeed.Fast,
            Rotation = vertical ? new FixedQuaternion(Fixed64.One, default, default, Fixed64.One)
                : FixedQuaternion.AngleAxis((Fixed64)180, new Vector3d(1, 1, 1).Normalized)
        };

        world.Simulate();
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(Fixed64.Zero, step.Y);
        Assert.True((step - Vector3d.Left * Fixed64.FromFraction(9, 32)).Magnitude <= Fixed64.Epsilon);
        motor.LateSimulate(step, default, request.Rotation, Floor);
        world.LateSimulate();
    }

    [Fact]
    public void DirectionCanReduceButCannotIncreaseTheSelectedSpeed()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Floor);
        var move = motor.Handler.Move;
        move.Speeds = new TrekSpeeds(Fixed64.Two, (Fixed64)5, (Fixed64)9);
        move.MaxBackwardsSpeed = (Fixed64)4;
        move.MaxSidewaysSpeed = (Fixed64)3;
        move.MaxGroundAcceleration = (Fixed64)1024;
        Assert.Equal(Fixed64.Two, motor.GetHorizontalTargetSpeed(Vector3d.Backward, TrekSpeed.Slow));
        Assert.Equal(Fixed64.Two, motor.GetHorizontalTargetSpeed(Vector3d.Right, TrekSpeed.Slow));
        Assert.Equal((Fixed64)4, motor.GetHorizontalTargetSpeed(Vector3d.Backward, TrekSpeed.Moderate));
        Assert.Equal((Fixed64)3, motor.GetHorizontalTargetSpeed(Vector3d.Left, TrekSpeed.Fast));

        var diagonal = Vector3d.Backward + Vector3d.Right;
        Assert.Equal(Fixed64.Two, motor.GetHorizontalTargetSpeed(diagonal, TrekSpeed.Slow));
        // The reverse ellipse has radii 3 and 4. Its 45 degree intersection is (2.4, -2.4).
        var expected = new Vector3d(Fixed64.FromFraction(12, 5), default, -Fixed64.FromFraction(12, 5));
        world.Simulate();
        var request = new TrekRequest { Direction = diagonal, Speed = TrekSpeed.Moderate };
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.True((step * 32 - expected).Magnitude <= Fixed64.Epsilon);
        motor.AbortTraversalFrame();

        motor.SpeedMultiplier = Fixed64.Half;
        request.Direction = Vector3d.Forward * Fixed64.Half;
        request.Speed = TrekSpeed.FromUnitsPerSecond((Fixed64)90);
        Assert.Equal(Fixed64.FromFraction(9, 4), motor.GetHorizontalTargetSpeed(request.Direction, request.Speed));
        Assert.True(motor.Simulate(request, out step, out _, out _));
        Assert.Equal(Vector3d.Forward * Fixed64.FromFraction(9, 128), step);
        motor.LateSimulate(step, default, request.Rotation, Floor);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisabledReverseBlocksOnlyTheBackwardWaypointComponent(bool halfTurn)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Floor);
        var move = motor.Handler.Move;
        move.Speeds = TrekSpeeds.Uniform((Fixed64)8);
        move.MaxBackwardsSpeed = Fixed64.Zero;
        move.MaxGroundAcceleration = (Fixed64)1024;
        move.MaxSidewaysSpeed = (Fixed64)8;
        var right = halfTurn ? Vector3d.Left : Vector3d.Right;
        var forward = halfTurn ? Vector3d.Backward : Vector3d.Forward;
        var request = new TrekRequest
        {
            Rotation = halfTurn ? new FixedQuaternion(default, Fixed64.One, default, default) : FixedQuaternion.Identity,
            Direction = right,
            Speed = TrekSpeed.Fast
        };
        world.Simulate();
        var target = (right - forward) * world.DeltaTime;
        Assert.True(motor.Simulate(request, out var step, out _, out _, target));
        Assert.Equal(right * world.DeltaTime, step);
        motor.AbortTraversalFrame();
        request.Direction = forward - right;
        Assert.True(motor.Simulate(request, out step, out _, out _, -target));
        Assert.Equal(-target, step);
        motor.LateSimulate(step, default, request.Rotation, Floor);
        world.LateSimulate();
    }

    [Fact]
    public void SwimmingUsesOneBudgetAndRollsBackAnOverflowBeforeRetry()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Pool);
        motor.Handler.Move.Speeds = default;
        motor.Handler.Move.IsEnabled = false;
        var water = motor.Handler.Water!;
        water.Speeds = new TrekSpeeds((Fixed64)4, (Fixed64)10, (Fixed64)20);
        water.MaxWaterAcceleration = (Fixed64)1024;
        water.WaterDragFactor = Fixed64.Half;
        motor.SpeedMultiplier = Fixed64.MaxValue;
        world.Simulate();
        var request = new TrekRequest
        {
            Direction = Vector3d.Forward + Vector3d.Up,
            Speed = TrekSpeed.Moderate,
            IsRequestingSwim = true
        };
        Assert.Throws<OverflowException>(() => motor.Simulate(request, out _, out _, out _));
        Assert.False(motor.TraversalInProgress);
        Assert.False(water.IsSwimming);
        motor.SpeedMultiplier = Fixed64.Half;
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(step.Y, step.Z);
        Assert.True((step.Magnitude * 32 - Fixed64.FromFraction(5, 2)).Abs() <= Fixed64.Epsilon);
        motor.AbortTraversalFrame();
        water.MaxSwimSidewaysSpeed = Fixed64.One;
        request.Direction = (Vector3d.Right + Vector3d.Up) * Fixed64.Half;
        Assert.True(motor.Simulate(request, out step, out _, out _));
        Assert.Equal(new Vector3d(1, 10, 0) * Fixed64.FromFraction(1, 256), step);
        motor.AbortTraversalFrame();
        request.Direction = (Vector3d.Forward + Vector3d.Up) * Fixed64.Half;
        Assert.True(motor.Simulate(request, out step, out _, out _));
        Assert.Equal(Fixed64.FromFraction(5, 4), motor.GetHorizontalTargetSpeed(request.Direction, request.Speed));
        Assert.Equal(new Vector3d(0, 5, 5) * Fixed64.FromFraction(1, 128), step);
        motor.LateSimulate(step, default, request.Rotation, Pool);
        world.LateSimulate();
    }

    [Fact]
    public void FlightClipsEachAxisAfterSplittingTheSelectedBudget()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Air);
        motor.Handler.Move.Speeds = default;
        var fly = motor.Handler.Fly!;
        fly.Speeds = new TrekSpeeds((Fixed64)4, (Fixed64)10, (Fixed64)18);
        fly.MaxFlyAcceleration = (Fixed64)1024;
        fly.MaxAscendSpeed = (Fixed64)6;
        fly.MaxHorizontalSpeed = (Fixed64)7;
        var request = new TrekRequest
        {
            Direction = new Vector3d(Fixed64.FromFraction(3, 5), Fixed64.FromFraction(4, 5), default),
            Speed = TrekSpeed.Moderate,
            IsRequestingFlight = true
        };
        world.Simulate();
        Assert.True(motor.Simulate(request, out var step, out _, out _));
        Assert.Equal(new Vector3d(6, 6, 0) * world.DeltaTime, step);
        Assert.True((motor.GetHorizontalTargetSpeed(request.Direction, request.Speed) - (Fixed64)6).Abs() <= Fixed64.Epsilon);
        motor.AbortTraversalFrame();

        Assert.Throws<ArgumentException>(() => fly.MaxAscendSpeed = -Fixed64.One);
        request.Speed = TrekSpeed.Stationary;
        Assert.True(motor.Simulate(request, out step, out _, out _));
        Assert.Equal(Vector3d.Zero, step);
        motor.AbortTraversalFrame();

        fly.MaxHorizontalSpeed = Fixed64.Zero;
        motor.SpeedMultiplier = Fixed64.Half;
        request.Speed = TrekSpeed.FromUnitsPerSecond((Fixed64)10);
        Assert.True(motor.Simulate(request, out step, out _, out _));
        Assert.Equal(Vector3d.Up * Fixed64.FromFraction(3, 32), step);
        motor.AbortTraversalFrame();
        request.Direction = Vector3d.Up;
        request.Speed = TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(7, 2));
        Assert.True(motor.Simulate(request, out step, out _, out _));
        Assert.Equal(Vector3d.Up * Fixed64.FromFraction(7, 128), step);
        motor.LateSimulate(step, default, request.Rotation, Air);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(-1, 0, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(1, 0, 1)]
    public void FlightApproachCannotIncreaseAClippedComponent(int verticalSign, int horizontalCap, int rotate)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Air);
        var fly = motor.Handler.Fly!;
        fly.Speeds = TrekSpeeds.Uniform((Fixed64)8);
        fly.MaxFlyAcceleration = (Fixed64)1024;
        var cap = Fixed64.FromFraction(1, 8);
        fly.MaxHorizontalSpeed = horizontalCap == 1 ? cap : (Fixed64)8;
        fly.MaxAscendSpeed = fly.MaxDescendSpeed = horizontalCap == 1 ? (Fixed64)8 : cap;
        var request = new TrekRequest
        {
            Direction = new Vector3d(1, verticalSign, 0).Normalized,
            Rotation = rotate == 1 ? FixedQuaternion.FromDirection(Vector3d.Right) : FixedQuaternion.Identity,
            Speed = TrekSpeed.Fast,
            IsRequestingFlight = true
        };
        world.Simulate();
        var waypoint = new Vector3d(1, verticalSign, 0) * Fixed64.FromFraction(1, 16);
        Assert.True(motor.Simulate(request, out var step, out _, out _, waypoint));
        var expected = waypoint;
        if (horizontalCap == 1)
            expected.X = cap * world.DeltaTime;
        else
            expected.Y = verticalSign * cap * world.DeltaTime;
        Assert.Equal(expected, step);
        motor.LateSimulate(step, default, request.Rotation, Air);
        world.LateSimulate();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    public void FlightApproachCannotSnapToADisabledAxis(int verticalSign)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var motor = new NavMotor(world, Air);
        var fly = motor.Handler.Fly!;
        fly.Speeds = TrekSpeeds.FromMaximum((Fixed64)8);
        fly.MaxFlyAcceleration = (Fixed64)1024;
        fly.MaxHorizontalSpeed = verticalSign == 0 ? Fixed64.Zero : (Fixed64)8;
        fly.MaxAscendSpeed = verticalSign == 1 ? Fixed64.Zero : (Fixed64)8;
        fly.MaxDescendSpeed = verticalSign == -1 ? Fixed64.Zero : (Fixed64)8;
        var request = new TrekRequest
        {
            Direction = verticalSign == 0 ? Vector3d.Up : Vector3d.Right,
            Speed = TrekSpeed.Fast,
            IsRequestingFlight = true
        };
        world.Simulate();
        var waypoint = new Vector3d(1, verticalSign == -1 ? -1 : 1, 0) * Fixed64.FromFraction(1, 16);
        Assert.True(motor.Simulate(request, out var step, out _, out _, waypoint));
        Assert.Equal(request.Direction * Fixed64.FromFraction(1, 16), step);
        motor.LateSimulate(step, default, request.Rotation, Air);
        world.LateSimulate();
    }
}
