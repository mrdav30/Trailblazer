using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed partial class NavMotor2DFlightTests
{
    private static readonly NavigationMotorSettings2D Settings = NavigationMotorSettings2D.SideView(Fixed64.One, Fixed64.Two, 2);
    private static readonly TrekRequest2D Ascend = Fly(Vector2d.Forward);

    [Fact]
    public void FlyUsesSpatialDefaultsAndRejectsInvalidTuning()
    {
        var fly = FlyLocomotion2D.Default;
        Assert.Equal(FlyLocomotion.DefaultMaxFlySpeed, fly.Speeds.Fast);
        Assert.Equal(FlyLocomotion.DefaultMaxFlyAcceleration, fly.MaxFlyAcceleration);
        Assert.Equal(FlyLocomotion.DefaultMaxAscendSpeed, fly.MaxAscendSpeed);
        Assert.Equal(FlyLocomotion.DefaultMaxDescendSpeed, fly.MaxDescendSpeed);
        Assert.Equal(FlyLocomotion.DefaultGravityCompensation, fly.GravityCompensation);

        Assert.Equal(default, new FlyLocomotion2D(default, Fixed64.One).Speeds);
        Assert.Throws<ArgumentException>(() => new FlyLocomotion2D(-Fixed64.One, Fixed64.One));
        Assert.Throws<ArgumentException>(() => new FlyLocomotion2D(Fixed64.One, default));
        Assert.Throws<ArgumentException>(() => new FlyLocomotion2D(Fixed64.One, Fixed64.One, -Fixed64.One));
        Assert.Throws<ArgumentException>(() => new FlyLocomotion2D(Fixed64.One, Fixed64.One, maxDescendSpeed: -Fixed64.One));
        Assert.Throws<ArgumentException>(() => new FlyLocomotion2D(Fixed64.One, Fixed64.One, maxHorizontalSpeed: -Fixed64.One));
        Assert.Throws<ArgumentException>(() => new FlyLocomotion2D(Fixed64.One, Fixed64.One, gravityCompensation: -Fixed64.One));
        Assert.Throws<ArgumentException>(() => new FlyLocomotion2D(Fixed64.One, Fixed64.One, gravityCompensation: Fixed64.Two));
    }

    [Fact]
    public void FlyBelongsToOneActorAndOnlyCompatibleStateCanBeTransferred()
    {
        using var context = CreateContext(gravity: 8);
        var profile = new LocomotionProfile2D(Settings).WithFly().WithMove().WithPlatform().WithJump()
            .WithFall().WithSlide().WithoutSlide().WithoutJump();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile, Capabilities);
        var fly = motor.Handler.Require<FlyLocomotion2D>();
        Assert.Equal(LocomotionKind.Core | LocomotionKind.Fly, motor.Handler.InstalledKinds);
        Assert.Equal(new ILocomotion[] { profile.Move, profile.Platform!, profile.Fall!, fly }, motor.Handler.GetLocomotions());
        Step(context, motor, Ascend);
        Assert.True(fly.IsFlying);

        var copy = profile.CreateForActor();
        var other = new NavMotor2D(context, NavigationMode2D.SideView, Air, copy, Capabilities);
        ILocomotion state = copy.Fly!;
        Assert.False(copy.Fly!.IsFlying);
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(copy.WithMove().WithFly(fly)));
        Assert.Same(copy.Move, other.Handler.Move);
        Assert.Throws<InvalidOperationException>(() => state.SyncTransientState(fly));
        Step(context, other, Ascend);
        state.ClearTransientState();
        Assert.False(copy.Fly.IsFlying);
        state.SyncTransientState(fly);
        Assert.Equal(fly.FrameVelocity, copy.Fly.FrameVelocity);

        context.Simulate();
        other.Simulate(default);
        Assert.Throws<InvalidOperationException>(state.ClearTransientState);
        Assert.Throws<InvalidOperationException>(() => state.IsEnabled = false);
        other.AbortFrameMotion();
        context.LateSimulate();
        Assert.True(copy.Fly.IsFlying);

        var detached = FlyLocomotion2D.Default;
        ((ILocomotion)detached).SyncTransientState(fly);
        Assert.True(detached.IsFlying);
        detached.IsEnabled = false;
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)detached).SyncTransientState(fly));
        motor.SetLocomotionProfile(profile.WithFly(detached));
        Assert.False(fly.IsFlying);
        Assert.False(detached.IsFlying);
        Assert.Equal(Vector2d.Zero, detached.FrameVelocity);
        Assert.False(motor.Handler.Profile.CreateForActor().Fly!.IsEnabled);
    }

    [Theory]
    [InlineData(NavigationMode2D.TopDown, false)]
    [InlineData(NavigationMode2D.SideView, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(NavigationMode2D.TopDown, true)]
    [InlineData(NavigationMode2D.SideView, true)]
#endif
    public void ClippedFlightSurvivesRetuneAndTransactionalRestore(NavigationMode2D mode, bool memoryPack)
    {
        using var context = CreateContext(gravity: 8);
        bool side = mode == NavigationMode2D.SideView;
        var status = side ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.NotApplicable;
        var initial = new NavigationMotionResult2D(default, status);
        var profile = new LocomotionProfile2D(side ? Settings : default).WithMove()
            .WithFly(new FlyLocomotion2D(Fixed64.Two, (Fixed64)16, Fixed64.Two));
        var source = new NavMotor2D(context, mode, initial, profile, Capabilities);
        context.Simulate();
        var request = source.Simulate(Ascend);
        Assert.Equal(Vector2d.Forward * Fixed64.FromFraction(1, 16), request.Target.Center);
        var clipped = new NavigationPose2D(request.Target.Center * Fixed64.Half, default);
        source.LateSimulate(new NavigationMotionResult2D(clipped, status));
        context.LateSimulate();

        var tuning = profile.WithFly(new FlyLocomotion2D((Fixed64)4, (Fixed64)16, (Fixed64)3, Fixed64.One));
        source.SetLocomotionProfile(tuning);
        Assert.False(profile.Fly!.IsFlying);
        Assert.True(tuning.Fly!.IsFlying);
        Assert.Equal(Vector2d.Forward * Fixed64.Half, tuning.Fly.FrameVelocity);
        var saved = SerializationUtility.SerializeRecord(source, memoryPack);
        var target = new NavMotor2D(context, mode, initial, tuning.CreateForActor(), Capabilities);
        var fly = target.Handler.Fly!;
        fly.IsEnabled = false;
        foreach (string field in new[] { "MaxFastSpeed", "MaxFlyAcceleration", "MaxHorizontalSpeed", "MaxAscendSpeed", "MaxDescendSpeed",
            "GravityCompensation", "IsFlying", "FrameVelocity" })
            Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Fly", field));
        Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Fly"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, false, "Fly", "IsEnabled"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, false, "Fly", "IsFlying"));
        Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, Fixed64.One, "Fly", "MaxFastSpeed"));
        Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, Vector2d.Right, "Move", "MoveVelocity"));
        if (side)
            Reject(SerializationUtility.SetPayloadValue<Fixed64?>(saved, memoryPack, Fixed64.Zero, "VerticalVelocity"));

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        Assert.Same(fly, target.Handler.Fly);
        Assert.True(fly.IsEnabled);
        Assert.True(fly.IsFlying);
        Assert.Equal(tuning.Fly.FrameVelocity, fly.FrameVelocity);
        Step(context, source, Ascend);
        Step(context, target, Ascend);
        Assert.Equal(Vector2d.Forward * Fixed64.FromFraction(3, 2), fly.FrameVelocity);
        Assert.Equal(source.Pose, target.Pose);
        Assert.Equal(source.Velocity, target.Velocity);

        void Reject(object malformed)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, malformed, memoryPack));
            Assert.False(fly.IsEnabled);
            Assert.False(fly.IsFlying);
            Assert.Equal(Vector2d.Zero, target.Pose.Center);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RemovingFlyPreservesAscentWithoutGrantingAnAirJump(bool memoryPack)
    {
        using var context = CreateContext(gravity: 8);
        var profile = new LocomotionProfile2D(Settings).WithFly(new FlyLocomotion2D((Fixed64)4, (Fixed64)64, (Fixed64)4));
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile, Capabilities);
        Step(context, motor, Ascend);
        motor.SetLocomotionProfile(profile.WithoutFly());
        Assert.False(motor.Handler.Has<FlyLocomotion2D>());
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        var restored = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile.WithoutFly().CreateForActor(), Capabilities);
        SerializationUtility.PopulateRecord(restored, saved, memoryPack);
        Step(context, restored, new TrekRequest2D(null, true));
        Assert.Equal(0, restored.Handler.JumpCount);
        Assert.Equal(Fixed64.FromFraction(7, 2), restored.Velocity.Y);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DescendingFlightStartsSpentJumpCooldownBeforeDisableOrGrantLoss(bool disable)
    {
        using var context = CreateContext(gravity: 8);
        var floor = new NavigationMotionResult2D(default, NavigationSupportStatus.Found,
            new NavigationSupport2D(default, Vector2d.Forward, default));
        var profile = new LocomotionProfile2D(Settings).WithJump(new JumpLocomotion2D(default, Fixed64.One, default))
            .WithFly(new FlyLocomotion2D(Fixed64.One, (Fixed64)128));
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, floor, profile, Capabilities);
        Step(context, motor, new TrekRequest2D(null, true));
        Assert.Equal(1, motor.Handler.JumpCount);
        Step(context, motor, Fly(-Vector2d.Forward));
        Assert.True(motor.Velocity.Y < Fixed64.Zero);
        Assert.True(profile.Fly!.IsFlying);
        Assert.False(profile.Fall!.IsFalling);
        Assert.True(motor.Handler.IsCoolingDown);
        if (disable)
            profile.Fly.IsEnabled = false;
        Step(context, motor, default(TrekRequest2D).WithFlight(-Vector2d.Forward, disable ? true : null));
        Assert.False(profile.Fly.IsFlying);
        Assert.True(profile.Fall.IsFalling);
        Assert.Equal(Fixed64.FromFraction(1, 16), profile.Jump!.CooldownTimer);
    }

    [Fact]
    public void ActiveFlightRejectsCompetingMotionAndCannotOverwriteRestoredAttachment()
    {
        using var context = CreateContext(gravity: 8);
        var floor = new NavigationMotionResult2D(default, NavigationSupportStatus.Found,
            new NavigationSupport2D(default, Vector2d.Forward, default, new NavigationCarrier2D(1, 1, default, default)));
        var profile = new LocomotionProfile2D(Settings).WithMove().WithPlatform()
            .WithJump(new JumpLocomotion2D(default, default, default))
            .WithControlledDescent(Fixed64.One, Fixed64.Two).WithFly(new FlyLocomotion2D(Fixed64.One, (Fixed64)128));
        var jumper = new NavMotor2D(context, NavigationMode2D.SideView, floor, profile, Capabilities);
        var rider = new NavMotor2D(context, NavigationMode2D.SideView, floor, profile.CreateForActor(), Capabilities);
        var flight = rider.Handler;
        var launch = new TrekRequest2D(Vector2d.Right, true);
        context.Simulate();
        var jump = jumper.Simulate(launch, Vector2d.Right * Fixed64.Quarter);
        jumper.LateSimulate(new NavigationMotionResult2D(jump.Target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        Step(context, rider, launch);
        Step(context, rider, Fly(Vector2d.Zero));
        Assert.True(flight.Fly!.IsFlying);
        Assert.Equal(Vector2d.Zero, flight.Fly.FrameVelocity);
        Assert.Equal(1, flight.JumpCount);

        Reject(flight.Move, profile.Move);
        Reject(flight.Platform!, profile.Platform!);
        Reject(flight.Jump!, profile.Jump!);
        var attached = new NavMotor2D(context, NavigationMode2D.SideView, floor, profile.CreateForActor(), Capabilities);
        var saved = SerializationUtility.SerializeRecord(attached, false);
        SerializationUtility.PopulateRecord(attached, saved, false);
        Assert.False(attached.IsGrounded);
        Reject(attached.Handler.Fly!, flight.Fly);

        var falling = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile.CreateForActor(), Capabilities);
        var deploy = default(TrekRequest2D).WithControlledDescent();
        Step(context, falling, default);
        Step(context, falling, deploy);
        Step(context, rider, Fly(-Vector2d.Forward));
        Assert.True(falling.Handler.Fall!.IsControlledDescending);
        Reject(flight.Fall!, falling.Handler.Fall);
        Assert.False(flight.Fall!.IsControlledDescending);
        SerializationUtility.SerializeRecord(rider, false);

        static void Reject(ILocomotion target, ILocomotion source) =>
            Assert.Throws<InvalidOperationException>(() => target.SyncTransientState(source));
    }
}
