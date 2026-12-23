using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DWaterProfileTests
{
    private const TraversalCapability Capabilities = TraversalCapability.Swim | TraversalCapability.Fly;
    private static readonly TrekRequest2D Swim = default(TrekRequest2D).WithSwim(Vector2d.Right);
    private static readonly NavigationMotionResult2D Pool = new(default, NavigationSupportStatus.NotApplicable,
        water: NavigationWaterContact2D.TopDown(submerged: true));

    [Fact]
    public void WaterUsesSpatialDefaultsAndRejectsInvalidTuning()
    {
        var water = WaterLocomotion2D.Default;
        Assert.Equal(WaterLocomotion.DefaultMaxSwimSpeed, water.Speeds.Fast);
        Assert.Equal(WaterLocomotion.DefaultMaxSwimAcceleration, water.MaxSwimAcceleration);
        Assert.Equal(WaterLocomotion.DefaultWaterDragFactor, water.WaterDragFactor);
        Assert.Equal(WaterLocomotion.DefaultBuoyancyFactor, water.BuoyancyFactor);
        Assert.Equal(WaterLocomotion.DefaultBreachJumpMultiplier, water.BreachJumpMultiplier);
        Assert.Equal(WaterLocomotion.DefaultHoldBreathTime, water.HoldBreathTime);
        Assert.Equal(WaterLocomotion.DefaultBreathRegenerateIncrement, water.BreathRegenerateIncrement);
        Assert.True(water.CanSwim && water.CanBreachWater && water.CanDrown);

        var one = Fixed64.One;
        Assert.Equal(default, new WaterLocomotion2D(default, one).Speeds);
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(-one, one));
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(one, default));
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(one, one, -one));
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(one, one, Fixed64.Two));
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(one, one, buoyancyFactor: -one));
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(one, one, breachJumpMultiplier: Fixed64.Zero));
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(one, one, holdBreathTime: Fixed64.Zero));
        Assert.Throws<ArgumentException>(() => new WaterLocomotion2D(one, one, breathRegenerateIncrement: -one));
    }

    [Fact]
    public void RetuningCanRevokeActiveControlWithoutErasingExposureOrGivingItToAnotherActor()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var profile = new LocomotionProfile2D(default).WithWater().WithMove().WithFly();
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, Pool, profile, Capabilities);
        var water = motor.Handler.Require<WaterLocomotion2D>();
        Assert.Equal(LocomotionKind.Move | LocomotionKind.Water | LocomotionKind.Fly, motor.Handler.InstalledKinds);
        Assert.Equal(new ILocomotion[] { profile.Move, water, profile.Fly! }, motor.Handler.GetLocomotions());
        Step(context, motor, Swim, Pool.Condition.Water);
        Assert.True(water.IsSwimming);
        var speed = water.FrameVelocity;
        Assert.True(speed.X > Fixed64.Zero);

        var copy = profile.CreateForActor();
        var other = new NavMotor2D(context, NavigationMode2D.TopDown, Pool, copy, Capabilities);
        Assert.Equal(Fixed64.Zero, copy.Water!.UnderwaterTimer);
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(copy.WithMove().WithWater(water)));
        Assert.Same(copy.Move, other.Handler.Move);

        var passive = new WaterLocomotion2D(Fixed64.One, Fixed64.One,
            holdBreathTime: context.DeltaTime, canSwim: false, canBreachWater: false, canDrown: false);
        motor.SetLocomotionProfile(profile.WithWater(passive));
        Assert.False(water.IsInLiquid);
        Assert.True(passive.IsInLiquid && passive.IsDiving);
        Assert.False(passive.IsSwimming);
        Assert.False(passive.IsDrowning);
        Assert.Equal(context.DeltaTime, passive.UnderwaterTimer);
        Assert.Equal(speed, passive.FrameVelocity);
        var disabled = WaterLocomotion2D.Default;
        disabled.IsEnabled = false;
        motor.SetLocomotionProfile(profile.WithWater(disabled));
        Assert.False(motor.Handler.Profile.CreateForActor().Water!.IsEnabled);
        Assert.Equal(Fixed64.Zero, disabled.UnderwaterTimer);
        motor.SetLocomotionProfile(profile.WithoutWater());
        Assert.False(motor.Handler.Has<WaterLocomotion2D>());
    }

    [Fact]
    public void TransientTransfersRespectFlightMoveAndSwimPermissions()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var settings = NavigationMotorSettings2D.TopDown(Fixed64.One);
        var profile = new LocomotionProfile2D(settings).WithWater().WithMove().WithFly();
        var dry = new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable,
            water: NavigationWaterContact2D.Dry);
        var swimmer = new NavMotor2D(context, NavigationMode2D.TopDown, Pool, profile, Capabilities);
        var flyer = new NavMotor2D(context, NavigationMode2D.TopDown, dry, profile.CreateForActor(), Capabilities);
        var passive = new NavMotor2D(context, NavigationMode2D.TopDown, Pool, profile.CreateForActor());
        Step(context, swimmer, Swim, Pool.Condition.Water);
        Step(context, flyer, new TrekRequest2D(Vector2d.Right, false), dry.Condition.Water);
        ILocomotion water = profile.Water!;
        ILocomotion flyWater = flyer.Handler.Water!;
        ILocomotion move = profile.Move;
        Assert.Throws<InvalidOperationException>(() => move.SyncTransientState(flyer.Handler.Move));
        Assert.Throws<InvalidOperationException>(() => flyWater.SyncTransientState(water));
        Step(context, flyer, default(TrekRequest2D).WithFlight(Vector2d.Zero, true), dry.Condition.Water);
        Assert.True(flyer.Handler.Fly!.IsFlying);
        Assert.Throws<InvalidOperationException>(() => flyWater.SyncTransientState(water));
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)profile.Fly!).SyncTransientState(flyer.Handler.Fly));
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)passive.Handler.Water!).SyncTransientState(water));

        var detached = WaterLocomotion2D.Default;
        ((ILocomotion)detached).SyncTransientState(water);
        water.ClearTransientState();
        Assert.False(profile.Water!.IsInLiquid);
        water.SyncTransientState(detached);
        Assert.True(profile.Water.IsSwimming);
        Assert.Equal(detached.UnderwaterTimer, profile.Water.UnderwaterTimer);
        detached.IsEnabled = false;
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)detached).SyncTransientState(water));
        var restricted = new WaterLocomotion2D(Fixed64.One, Fixed64.One, canSwim: false);
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)restricted).SyncTransientState(water));
    }

    [Theory]
    [InlineData(NavigationMode2D.TopDown, false)]
    [InlineData(NavigationMode2D.SideView, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(NavigationMode2D.TopDown, true)]
    [InlineData(NavigationMode2D.SideView, true)]
#endif
    public void ClippedSwimAndBreathReplayRequireMatchingTuningAndRenewedContact(NavigationMode2D mode, bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)8;
        bool side = mode == NavigationMode2D.SideView;
        var status = side ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.NotApplicable;
        var contact = side ? NavigationWaterContact2D.SideView(Fixed64.One) : Pool.Condition.Water;
        var initial = new NavigationMotionResult2D(default, status, water: contact);
        var profile = new LocomotionProfile2D(side
            ? NavigationMotorSettings2D.SideView(Fixed64.One, Fixed64.Two) : default)
            .WithMove().WithFly().WithWater(new WaterLocomotion2D(Fixed64.Two, (Fixed64)16,
                waterDragFactor: Fixed64.Zero, holdBreathTime: Fixed64.FromFraction(1, 8)));
        var source = new NavMotor2D(context, mode, initial, profile, Capabilities);
        context.Simulate();
        var request = source.Simulate(Swim);
        var clipped = new NavigationPose2D(request.Target.Center * Fixed64.Half, default);
        source.LateSimulate(new NavigationMotionResult2D(clipped, status, water: contact));
        context.LateSimulate();
        Assert.Equal(Vector2d.Right * Fixed64.Half, profile.Water!.FrameVelocity);
        Assert.False(profile.Water.IsDrowning);

        var saved = SerializationUtility.SerializeRecord(source, memoryPack);
        var target = new NavMotor2D(context, mode, initial, profile.CreateForActor(), Capabilities);
        var water = target.Handler.Water!;
        water.IsEnabled = false;
        foreach (string field in new[] { "MaxFastSpeed", "MaxSwimAcceleration", "WaterDragFactor", "BuoyancyFactor",
            "BreachJumpMultiplier", "HoldBreathTime", "BreathRegenerateIncrement", "CanSwim", "CanBreachWater",
            "CanDrown", "IsInLiquid", "IsSwimming", "IsDiving", "UnderwaterTimer", "FrameVelocity" })
            Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Water", field));
        Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Water"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, false, "Water", "IsInLiquid"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, false, "Water", "IsEnabled"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, false, "Water", "CanDrown"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, true, "Fly", "IsFlying"));
        Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, Vector2d.Right, "Move", "MoveVelocity"));
        if (side)
        {
            Reject(SerializationUtility.SetPayloadValue<Fixed64?>(saved, memoryPack, Fixed64.One, "VerticalVelocity"));
            Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, 1, "JumpCount"));
            Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, 1, "CarrierId"));
        }

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        Assert.Same(water, target.Handler.Water);
        Assert.True(water.IsEnabled && water.IsDiving && water.IsSwimming);
        Assert.Null(target.CurrentState.WaterContact);
        Assert.Equal(profile.Water.FrameVelocity, water.FrameVelocity);
        Assert.Equal(context.DeltaTime, water.UnderwaterTimer);
        target.RefreshSupport(new NavigationMotionResult2D(target.Pose, status, water: contact));
        Assert.Equal(context.DeltaTime, water.UnderwaterTimer);
        context.Simulate();
        foreach (var actor in new[] { source, target })
        {
            var accepted = actor.Simulate(Swim).Target;
            actor.LateSimulate(new NavigationMotionResult2D(accepted, status, water: contact));
        }
        context.LateSimulate();
        Assert.Equal(source.Pose, target.Pose);
        Assert.Equal(source.Velocity, target.Velocity);
        Assert.Equal(Vector2d.Right * Fixed64.FromFraction(3, 2), water.FrameVelocity);
        Assert.True(water.IsDrowning);
        Assert.Equal(profile.Water.UnderwaterTimer, water.UnderwaterTimer);

        void Reject(object malformed)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, malformed, memoryPack));
            Assert.False(water.IsEnabled);
            Assert.Equal(Vector2d.Zero, target.Pose.Center);
            Assert.Equal(initial.Condition.Water, target.CurrentState.WaterContact);
        }
    }

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, TrekRequest2D input,
        NavigationWaterContact2D? water)
    {
        context.Simulate();
        var target = motor.Simulate(input).Target;
        motor.LateSimulate(new NavigationMotionResult2D(target, NavigationSupportStatus.NotApplicable, water: water));
        context.LateSimulate();
    }
}
