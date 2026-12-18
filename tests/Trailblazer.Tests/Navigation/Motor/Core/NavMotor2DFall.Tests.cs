using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DFallTests
{
    private static readonly NavigationMotorSettings2D Settings = NavigationMotorSettings2D.SideView(Fixed64.Two, (Fixed64)4);
    private static readonly TrekRequest2D Deploy = default(TrekRequest2D).WithControlledDescent();

    [Fact]
    public void TopDownOmitsFallAndRejectsEvenDisabledTuning()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var profile = new LocomotionProfile2D(default);
        var top = new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable), profile);
        Assert.Null(top.Handler.Fall);
        Assert.False(top.Handler.Has<FallLocomotion2D>());
        Assert.Equal(LocomotionKind.Move, top.Handler.InstalledKinds);
        Assert.Single(top.Handler.GetLocomotions());
        Assert.Equal(Fixed64.Zero, profile.ControlledDescentTerminalSpeed);
        Assert.Equal(Fixed64.Zero, profile.ControlledDescentDeceleration);
        Assert.Equal(Fixed64.Zero, profile.ControlledDescentControlMultiplier);
        top.SetLocomotionProfile(profile.WithoutControlledDescent());
        top.SetLocomotionProfile(profile.WithControlledDescent(Fixed64.One, Fixed64.Two).WithoutControlledDescent());

        var invalid = profile.WithFall();
        invalid.Fall!.IsEnabled = false;
        Assert.Throws<ArgumentException>(() => top.SetLocomotionProfile(invalid));
    }

    [Fact]
    public void FallTuningAndStateBelongToOneActor()
    {
        using var context = CreateContext();
        var template = new LocomotionProfile2D(Settings).WithControlledDescent(Fixed64.Half, (Fixed64)8).WithFall();
        var motor = Create(context, template.WithoutJump());
        var forces = motor.Handler.Forces;
        Assert.False(forces.HasTerminalVelocityOverride);
        forces.TerminalVelocity = Fixed64.One;
        Assert.Throws<ArgumentException>(() => forces.TerminalVelocity = -Fixed64.MinIncrement);
        Assert.Equal(Fixed64.One, forces.TerminalVelocity);
        var fall = motor.Handler.Require<FallLocomotion2D>();
        Assert.Equal(LocomotionKind.Core, motor.Handler.InstalledKinds);
        Assert.True(fall.CanControlDescent);
        Assert.False(fall.IsFalling);
        Step(context, motor);
        Step(context, motor);
        Step(context, motor, Deploy);
        Assert.True(fall.IsFalling);
        Assert.True(fall.IsControlledDescending);

        var copy = motor.Handler.Profile.CreateForActor();
        var other = Create(context, copy);
        Assert.False(other.Handler.Forces.HasTerminalVelocityOverride);
        var original = other.Handler.Fall!;
        Assert.False(original.IsFalling);
        Assert.False(original.IsControlledDescending);
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(copy.WithMove().WithFall(fall)));
        Assert.Same(copy.Move, other.Handler.Move);
        Assert.Same(original, other.Handler.Fall);
        ILocomotion state = original;
        Assert.Throws<InvalidOperationException>(() => state.SyncTransientState(fall));
        Step(context, other);
        state.SyncTransientState(fall);
        Assert.True(original.IsControlledDescending);
        state.ClearTransientState();
        Assert.False(original.IsControlledDescending);
        Assert.True(original.IsFalling);
        var detached = template.CreateForActor().Fall!;
        ((ILocomotion)detached).SyncTransientState(fall);
        Assert.True(detached.IsControlledDescending);
        Assert.False(detached.IsFalling);

        context.Simulate();
        motor.PrepareFrameMotion(default);
        Assert.Throws<InvalidOperationException>(() => fall.IsEnabled = false);
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)fall).ClearTransientState());
        motor.AbortFrameMotion();
        context.LateSimulate();
        Assert.True(fall.IsControlledDescending);
        forces.TerminalVelocity = Fixed64.Two;
        motor.SetLocomotionProfile(motor.Handler.Profile.WithControlledDescent(Fixed64.Half, (Fixed64)8));
        Assert.Equal(Fixed64.Two, motor.Handler.Forces.TerminalVelocity);
        Assert.False(fall.IsControlledDescending);
        var replacement = motor.Handler.Fall!;
        Assert.True(replacement.IsControlledDescending);
        replacement.IsEnabled = false;
        Assert.False(replacement.IsFalling);
        Assert.False(replacement.IsControlledDescending);
        Assert.False(motor.Handler.Profile.ControlledDescentEnabled);
        for (int i = 0; i < 4; i++)
            Step(context, motor, Deploy);
        Assert.Equal(-Fixed64.Two, motor.Velocity.Y);
        replacement.IsEnabled = true;
        Assert.True(replacement.IsFalling);
        motor.SetLocomotionProfile(motor.Handler.Profile.WithFall(null));
        Assert.Equal(Fixed64.Two, motor.Handler.Forces.TerminalVelocity);
        forces.TerminalVelocity = null;
        Assert.True(forces.HasTerminalVelocityOverride);
        Assert.False(motor.Handler.Profile.ControlledDescentEnabled);
        Step(context, motor);
        Assert.Equal(Fixed64.FromFraction(-5, 2), motor.Velocity.Y);
    }

    [Fact]
    public void OrdinaryAndControlledSpeedsFollowTheSameTraceAsSpatialFall()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(Settings).WithControlledDescent(Fixed64.Half, (Fixed64)8);
        var motor = Create(context, profile);
        motor.Handler.Forces.TerminalVelocity = Fixed64.FromFraction(5, 4);
        var fall = profile.Fall!;
        foreach (var (controlled, quarters) in new[]
            { (false, 2), (false, 4), (false, 5), (false, 5), (true, 3), (true, 2), (false, 4), (false, 5) })
        {
            Step(context, motor, controlled ? Deploy : default);
            Assert.Equal(Fixed64.FromFraction(-quarters, 4), motor.Velocity.Y);
            Assert.True(fall.IsFalling);
            Assert.Equal(controlled, fall.IsControlledDescending);
        }

        Action cycle = () =>
        {
            Step(context, motor, Deploy);
            Step(context, motor);
        };
        for (int i = 0; i < 8; i++)
            cycle();
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(cycle));
        Step(context, motor, Deploy);
        motor.RefreshSupport(Floor(motor.Pose));
        Assert.True(motor.IsGrounded);
        Assert.False(fall.IsFalling);
        Assert.False(fall.IsControlledDescending);
    }

    [Fact]
    public void CappedFallPreservesSubStepVelocityAndFusedTies()
    {
        using var context = CreateContext();
        context.SetFrameRate(2);
        context.Forces.GravityForce = Fixed64.FromRaw(2);
        var motor = Create(context, new LocomotionProfile2D(NavigationMotorSettings2D.SideView(default)));
        Step(context, motor);
        Assert.Equal(Fixed64.Zero, motor.Velocity.Y);
        Assert.True(motor.Handler.Fall!.IsFalling);

        // Raw speed -1 minus half an increment rounds to -2, so the next step travels one increment.
        context.Forces.GravityForce = Fixed64.MinIncrement;
        Step(context, motor);
        Assert.Equal(-Fixed64.MinIncrement, motor.Pose.Center.Y);
    }

    [Fact]
    public void TighteningLimitCanBoundAnOtherwiseUnrepresentableGravityStep()
    {
        using var context = CreateContext();
        context.SetFrameRate(1);
        context.Forces.GravityForce = Fixed64.MaxValue;
        context.Forces.TerminalVelocity = null;
        var start = new NavigationPose2D(Vector2d.Forward * Fixed64.MaxValue, default);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(start, NavigationSupportStatus.NoSupport));
        Step(context, motor);
        Assert.Equal(Fixed64.Zero, motor.Pose.Center.Y);
        Assert.Equal(-Fixed64.MaxValue, motor.Velocity.Y);
        context.Forces.TerminalVelocity = Fixed64.Two;
        Step(context, motor);
        Assert.Equal(-Fixed64.Two, motor.Velocity.Y);
    }

    [Fact]
    public void ClampAfterHoldCompensationPreservesLaunchSpeedEvenWhenGravityExceedsIt()
    {
        using var context = CreateContext();
        context.Forces.GravityForce = (Fixed64)128;
        context.Forces.TerminalVelocity = Fixed64.Two;
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(default, Fixed64.One)).WithJump();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, motor, new TrekRequest2D(null, true));
        Assert.Equal(Fixed64.One, motor.Velocity.Y);
        Step(context, motor, default(TrekRequest2D).WithJumpHeld());
        Assert.Equal(Fixed64.One, motor.Velocity.Y);
        Step(context, motor);
        Assert.Equal(-Fixed64.Two, motor.Velocity.Y);
        Assert.True(profile.Fall!.IsFalling);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void MidFallRestoreIsTransactionalAndAppliesRetunedLimitOnNextStep(bool memoryPack)
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(Settings).WithControlledDescent(Fixed64.Half, Fixed64.One);
        var motor = Create(context, profile);
        Step(context, motor);
        Step(context, motor);
        motor.Handler.Forces.TerminalVelocity = Fixed64.Half;
        object payload = SerializationUtility.SerializeRecord(motor, memoryPack);
        var other = Create(context, profile.CreateForActor());
        other.Handler.Forces.TerminalVelocity = null;
        var fall = other.Handler.Fall!;
        fall.IsEnabled = false;
        foreach (var malformed in new[]
        {
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "VerticalVelocity"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Forces", "TerminalVelocity"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Forces", "HasTerminalVelocityOverride"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Forces", "GravityForce"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Forces", "HasGravityOverride"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Forces", "Uncapped"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Forces", "SchemaVersion"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Fall", "IsControlledDescending"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, -Fixed64.One, "Forces", "TerminalVelocity"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.One, "Forces", "GravityForce"),
            SerializationUtility.SetPayloadValue<bool?>(payload, memoryPack, true, "Forces", "Uncapped"),
            SerializationUtility.SetPayloadValue<bool?>(
                SerializationUtility.SetPayloadValue<bool?>(payload, memoryPack, false, "Fall", "IsEnabled"),
                memoryPack, true, "Fall", "IsControlledDescending"),
            SerializationUtility.SetPayloadValue<bool?>(
                SerializationUtility.SetPayloadValue<Fixed64?>(payload, memoryPack, Fixed64.Zero, "VerticalVelocity"),
                memoryPack, true, "Fall", "IsControlledDescending")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(other, malformed, memoryPack));
            Assert.Equal(Vector2d.Zero, other.Pose.Center);
            Assert.False(fall.IsEnabled);
            Assert.True(other.Handler.Forces.HasTerminalVelocityOverride);
            Assert.Null(other.Handler.Forces.TerminalVelocity);
        }
        SerializationUtility.PopulateRecord(other, payload, memoryPack);
        Assert.Equal(Fixed64.Half, other.Handler.Forces.TerminalVelocity);
        Assert.Same(fall, other.Handler.Fall);
        Assert.True(fall.IsFalling);
        Assert.Equal(-Fixed64.One, other.Velocity.Y);
        Step(context, other);
        Assert.Equal(-Fixed64.Half, other.Velocity.Y);
    }

    [Fact]
    public void LateSubscriptionPreservesTheDropAcrossAnUpwardCorrection()
    {
        using var context = CreateContext();
        var motor = Create(context, new LocomotionProfile2D(Settings));
        Step(context, motor);
        var accepted = motor.Pose.Center.Y;
        int landed = 0;
        motor.Events.OnStopFall = height =>
        {
            Assert.Equal(Fixed64.One, height);
            landed++;
        };
        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(new NavigationPose2D(
            new Vector2d(default, accepted + Fixed64.Half), default), NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(Floor(new NavigationPose2D(new Vector2d(default, accepted - Fixed64.Half), default)));
        context.LateSimulate();
        Assert.Equal(1, landed);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredDropWarnsPastTheLimitAndReportsOnlyAcceptedHeight(bool memoryPack)
    {
        using var context = CreateContext();
        Assert.Throws<ArgumentException>(() => new FallLocomotion2D(-Fixed64.One));
        var profile = new LocomotionProfile2D(Settings).WithFall(new FallLocomotion2D(Fixed64.One));
        var motor = Create(context, profile);
        var order = new System.Collections.Generic.List<string>();
        var events = motor.Events;
        events.OnStartFall = () => order.Add("fall");
        events.OnMaxFallHeightReached = () => order.Add("warning");
        events.OnLandedFall = () =>
        {
            Assert.True(motor.IsGrounded);
            order.Add("land");
        };
        events.OnStopFall = height =>
        {
            Assert.Equal(Fixed64.FromFraction(15, 8), height);
            Assert.False(motor.Handler.Fall!.IsFalling);
            order.Add("height");
        };

        Drop(-Fixed64.Quarter);
        Drop(-Fixed64.Quarter); // Blocked for one frame without a landing.
        Drop(-Fixed64.FromFraction(5, 4));
        Assert.Equal(new[] { "fall" }, order);
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        Drop(-Fixed64.FromFraction(3, 2));
        Drop(-Fixed64.Two);
        Drop(-Fixed64.FromFraction(17, 8), true);
        Assert.Equal(new[] { "fall", "warning", "warning", "land", "height" }, order);

        order.Clear();
        foreach (var incomplete in new[]
        {
            SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Fall", "FallStart"),
            SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Fall", "TrackingFall"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, 7, "CarrierId")
        })
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, incomplete, memoryPack));
        var bad = SerializationUtility.SetPayloadValue(saved, memoryPack, Fixed64.Zero, "Fall", "MaxFallHeight");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, bad, memoryPack));
        Assert.True(motor.IsGrounded);
        SerializationUtility.PopulateRecord(motor, saved, memoryPack);
        motor.RefreshSupport(new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.NoSupport));
        motor.SetLocomotionProfile(profile.CreateForActor());
        Assert.Empty(order);
        Drop(-Fixed64.Two);
        Drop(-Fixed64.FromFraction(17, 8), true);
        Assert.Equal(new[] { "warning", "land", "height" }, order);

        void Drop(Fixed64 y, bool landed = false)
        {
            context.Simulate();
            motor.PrepareFrameMotion(default);
            var pose = new NavigationPose2D(new Vector2d(default, y), default);
            motor.CommitFrameMotion(landed ? Floor(pose) : new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport));
            context.LateSimulate();
        }
    }

    private static TrailblazerWorldContext CreateContext()
    {
        var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)8;
        return context;
    }

    private static NavMotor2D Create(TrailblazerWorldContext context, LocomotionProfile2D profile) =>
        new(context, NavigationMode2D.SideView, new NavigationMotionResult2D(default, NavigationSupportStatus.NoSupport), profile);

    private static NavigationMotionResult2D Floor(NavigationPose2D pose) =>
        new(pose, NavigationSupportStatus.Found, new NavigationSupport2D(pose.Center, Vector2d.Forward, default));

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, TrekRequest2D input = default)
    {
        context.Simulate();
        var target = motor.PrepareFrameMotion(input).Target;
        motor.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
    }
}
