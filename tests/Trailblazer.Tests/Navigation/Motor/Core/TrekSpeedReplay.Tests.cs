using System;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class TrekSpeedReplayTests
{
    private static readonly TrekSpeeds Land = new(Fixed64.One, Fixed64.Two, (Fixed64)3);
    private static readonly TrekSpeeds Swim = new((Fixed64)4, (Fixed64)10, (Fixed64)20);

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RequestRoundTripPreservesIntentAndRejectsMissingOrUnknownOrders(bool memoryPack)
    {
        foreach (var speed in new[] { TrekSpeed.Stationary, TrekSpeed.Moderate, TrekSpeed.FromUnitsPerSecond(Fixed64.Two),
            TrekSpeed.FromUnitsPerSecond(Fixed64.MaxValue) })
        {
            var request = new TrekRequest { Speed = speed, Direction = Vector3d.Right };
            object payload = SerializationUtility.SerializeRecord(request, memoryPack);
            IRecordable shell = new TrekRequest { Speed = TrekSpeed.Fast, Direction = Vector3d.Left };
            Reject(shell, SerializationUtility.RemovePayloadEntry(payload, memoryPack, "RequestSchema"), memoryPack);
            Reject(shell, SerializationUtility.SetPayloadValue(payload, memoryPack, -4L, "RequestedSpeed"), memoryPack);
            Reject(shell, SerializationUtility.SetPayloadValue(payload, memoryPack, FixedQuaternion.Zero, "Rotation"), memoryPack);
            Assert.Equal(Vector3d.Left, ((TrekRequest)shell).Direction);
            Assert.Equal(TrekSpeed.Fast, ((TrekRequest)shell).Speed);
            SerializationUtility.PopulateRecord(shell, payload, memoryPack);
            Assert.Equal(request, (TrekRequest)shell);
            Assert.Equal(speed, ((TrekRequest)shell).Speed);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SpatialActorRestoresIndependentSpeedsAndEffectBeforeNextSwim(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var pool = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = (Fixed64)100 };
        var template = new LocomotionProfileBuilder().WithWater(Swim).WithFly(Land).WithClimb(Land).Build();
        template.Move.Speeds = Land;
        Assert.Throws<ArgumentException>(() => template.Water!.WaterDragFactor = Fixed64.Two);
        Assert.Throws<ArgumentException>(() => template.Move.MaxBackwardsSpeed = -Fixed64.One);
        Assert.Throws<ArgumentException>(() => template.Move.MaxSidewaysSpeed = -Fixed64.One);
        Assert.Throws<ArgumentException>(() => template.Water!.MaxSwimSidewaysSpeed = -Fixed64.One);
        Assert.Throws<ArgumentException>(() => template.Fly!.MaxHorizontalSpeed = -Fixed64.MinIncrement);
        template.Water!.WaterDragFactor = Fixed64.Quarter;
        template.Water.MaxWaterAcceleration = (Fixed64)1024;
        Assert.Throws<ArgumentException>(() => template.Fly!.MaxAscendSpeed = -Fixed64.One);
        Assert.Throws<ArgumentException>(() => template.Fly!.MaxDescendSpeed = -Fixed64.One);
        template.Fly!.MaxHorizontalSpeed = Fixed64.Zero;
        var source = new NavMotor(world, pool, template.CreateForActor()) { SpeedMultiplier = Fixed64.Half };
        var peer = new NavMotor(world, pool, template.CreateForActor());
        var restored = new NavMotor(world, pool);
        Assert.Throws<ArgumentException>(() => source.SpeedMultiplier = -Fixed64.One);
        source.SetLocomotionProfile(template.CreateForActor());
        Assert.Equal(Fixed64.Half, source.SpeedMultiplier);
        var payload = SerializationUtility.SerializeRecord(source, memoryPack);
        foreach (var key in new[] { "MotorSchema", "SpeedMultiplier" })
            Reject(restored, SerializationUtility.RemovePayloadEntry(payload, memoryPack, key), memoryPack);
        Reject(restored, SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.Two,
            "Handler", "Water", "WaterDragFactor"), memoryPack);
        Assert.Equal(Fixed64.One, restored.SpeedMultiplier);
        Assert.Equal(TrekSpeeds.Default, restored.Handler.Move.Speeds);
        SerializationUtility.PopulateRecord(restored, payload, memoryPack);
        Assert.Equal(Land, restored.Handler.Move.Speeds);
        Assert.Equal(Land, restored.Handler.Fly!.Speeds);
        Assert.Equal(Fixed64.Zero, restored.Handler.Fly.MaxHorizontalSpeed);
        Assert.Equal(Land, restored.Handler.Climb!.Speeds);
        Assert.Equal(Swim, restored.Handler.Water!.Speeds);
        Assert.Equal(Fixed64.Quarter, restored.Handler.Water.WaterDragFactor);
        world.Simulate();
        var request = new TrekRequest { Speed = TrekSpeed.Moderate, Direction = Vector3d.Forward, IsRequestingSwim = true };
        foreach (var motor in new[] { source, peer, restored })
        {
            Assert.True(motor.Simulate(request, out var travel, out _, out _));
            Assert.Throws<InvalidOperationException>(() => motor.SpeedMultiplier = Fixed64.Zero);
            Assert.Throws<InvalidOperationException>(() => motor.Handler.Water!.Speeds = Land);
            Assert.Equal(Vector3d.Forward * Fixed64.FromFraction(15, motor == peer ? 64 : 128), travel);
            motor.LateSimulate(travel, default, FixedQuaternion.Identity, pool);
        }
        world.LateSimulate();
        Assert.Equal(source.Handler.Move.FrameVelocity, restored.Handler.Move.FrameVelocity);
        restored.OnInitialize(pool);
        Assert.Equal(Fixed64.One, restored.SpeedMultiplier);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void PlanarActorChecksAllMediaAndRestoresOnlyTheSavedEffect(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(32);
        world.Forces.GravityForce = Fixed64.Zero;
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideViewWithSpeeds(Land))
            .WithFly(Land).WithWater(Swim).WithClimb(Land);
        var initial = new NavigationMotionResult2D(default, NavigationSupportStatus.NoSupport);
        NavMotor2D Create() => new(world, NavigationMode2D.SideView, initial, profile.CreateForActor());
        var source = Create();
        var restored = Create();
        source.SpeedMultiplier = Fixed64.Half;
        var payload = SerializationUtility.SerializeRecord(source, memoryPack);
        foreach (var key in new[] { "Water", "Fly", "Climb" })
            Reject(restored, SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.Zero, key, "MaxSlowSpeed"), memoryPack);
        Assert.Equal(Fixed64.One, restored.SpeedMultiplier);
        SerializationUtility.PopulateRecord(restored, payload, memoryPack);
        Assert.Equal(Fixed64.Half, restored.SpeedMultiplier);
        restored.SetLocomotionProfile(profile.CreateForActor());
        var input = new TrekRequest2D(Vector2d.Right, false).WithSpeed(TrekSpeed.FromUnitsPerSecond(Fixed64.Two));
        world.Simulate();
        foreach (var motor in new[] { source, restored })
        {
            var target = motor.Simulate(input).Target;
            Assert.Equal(world.DeltaTime, target.Center.X);
            motor.LateSimulate(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
        }
        world.LateSimulate();
        Assert.Equal(source.Velocity, restored.Velocity);
    }

    private static void Reject(IRecordable target, object payload, bool memoryPack) =>
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, payload, memoryPack));
}
