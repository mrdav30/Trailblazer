using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DFallTests
{
    private static readonly NavigationMotorSettings2D Settings = new(Fixed64.Two, default, (Fixed64)8, (Fixed64)4);
    private static readonly NavigationInput2D Deploy = default(NavigationInput2D).WithControlledDescent();

    [Fact]
    public void TopDownOmitsFallAndRejectsEvenDisabledTuning()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var profile = new LocomotionProfile2D(default);
        var top = new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable), profile);
        Assert.Null(top.Locomotion.Fall);
        Assert.False(top.Locomotion.Has<FallLocomotion2D>());
        Assert.Equal(LocomotionKind.Move, top.Locomotion.InstalledKinds);
        Assert.Single(top.Locomotion.GetLocomotions());
        Assert.Equal(Fixed64.Zero, profile.ControlledDescentTerminalSpeed);
        Assert.Equal(Fixed64.Zero, profile.ControlledDescentDeceleration);
        Assert.Equal(Fixed64.Zero, profile.ControlledDescentControlMultiplier);
        top.SetLocomotionProfile(profile.WithoutControlledDescent());
        top.SetLocomotionProfile(profile.WithControlledDescent(Fixed64.One, Fixed64.Two).WithoutControlledDescent());

        var capped = profile.WithFall(Fixed64.One);
        capped.Fall!.IsEnabled = false;
        Assert.Throws<ArgumentException>(() => top.SetLocomotionProfile(capped.WithoutControlledDescent()));
        Assert.Throws<ArgumentException>(() => profile.WithFall(Fixed64.Zero));
        Assert.Throws<ArgumentException>(() => new FallLocomotion2D(-Fixed64.MinIncrement));
    }

    [Fact]
    public void FallTuningAndStateBelongToOneActor()
    {
        using var context = CreateContext();
        var template = new LocomotionProfile2D(Settings).WithControlledDescent(Fixed64.Half, (Fixed64)8).WithFall();
        Assert.Equal(GlobalEnvironmentForces.DefaultTerminalVelocity, template.Fall!.TerminalSpeed);
        Assert.Equal(template.Fall.TerminalSpeed, FallLocomotion2D.Default.TerminalSpeed);
        var motor = Create(context, template.WithFall(Fixed64.One).WithoutJump());
        var fall = motor.Locomotion.Require<FallLocomotion2D>();
        Assert.Equal(LocomotionKind.Move | LocomotionKind.Fall, motor.Locomotion.InstalledKinds);
        Assert.True(fall.CanControlDescent);
        Assert.False(fall.IsFalling);
        Step(context, motor);
        Step(context, motor);
        Step(context, motor, Deploy);
        Assert.True(fall.IsFalling);
        Assert.True(fall.IsControlledDescending);

        var copy = motor.Locomotion.Profile.CreateForActor();
        var other = Create(context, copy);
        var original = other.Locomotion.Fall!;
        Assert.False(original.IsFalling);
        Assert.False(original.IsControlledDescending);
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(copy.WithMove().WithFall(fall)));
        Assert.Same(copy.Move, other.Locomotion.Move);
        Assert.Same(original, other.Locomotion.Fall);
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
        motor.SetLocomotionProfile(motor.Locomotion.Profile.WithFall(Fixed64.Two));
        Assert.False(fall.IsControlledDescending);
        var replacement = motor.Locomotion.Fall!;
        Assert.True(replacement.IsControlledDescending);
        replacement.IsEnabled = false;
        Assert.False(replacement.IsFalling);
        Assert.False(replacement.IsControlledDescending);
        Assert.False(motor.Locomotion.Profile.ControlledDescentEnabled);
        for (int i = 0; i < 4; i++)
            Step(context, motor, Deploy);
        Assert.Equal(-Fixed64.Two, motor.Velocity.Y);
        replacement.IsEnabled = true;
        Assert.True(replacement.IsFalling);
        motor.SetLocomotionProfile(motor.Locomotion.Profile.WithFall(null));
        Assert.Null(motor.Locomotion.Fall!.TerminalSpeed);
        Assert.False(motor.Locomotion.Profile.ControlledDescentEnabled);
        Step(context, motor);
        Assert.Equal(Fixed64.FromFraction(-5, 2), motor.Velocity.Y);
    }

    [Fact]
    public void OrdinaryAndControlledSpeedsFollowTheSameTraceAsSpatialFall()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(Settings).WithFall(Fixed64.FromFraction(5, 4))
            .WithControlledDescent(Fixed64.Half, (Fixed64)8);
        var motor = Create(context, profile);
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
        Assert.True(motor.Locomotion.IsGrounded);
        Assert.False(fall.IsFalling);
        Assert.False(fall.IsControlledDescending);
    }

    [Fact]
    public void CappedFallPreservesSubStepVelocityAndFusedTies()
    {
        using var context = CreateContext();
        context.SetFrameRate(2);
        var motor = Create(context, Falling(Fixed64.FromRaw(2)));
        Step(context, motor);
        Assert.Equal(Fixed64.Zero, motor.Velocity.Y);
        Assert.True(motor.Locomotion.Fall!.IsFalling);

        // Raw speed -1 minus half an increment rounds to -2, so the next step travels one increment.
        motor.SetLocomotionProfile(Falling(Fixed64.MinIncrement));
        Step(context, motor);
        Assert.Equal(-Fixed64.MinIncrement, motor.Pose.Center.Y);

        static LocomotionProfile2D Falling(Fixed64 gravity) =>
            new LocomotionProfile2D(new NavigationMotorSettings2D(default, default, gravity, default)).WithFall();
    }

    [Fact]
    public void TighteningLimitCanBoundAnOtherwiseUnrepresentableGravityStep()
    {
        using var context = CreateContext();
        context.SetFrameRate(1);
        var profile = new LocomotionProfile2D(new NavigationMotorSettings2D(default, default, Fixed64.MaxValue, default));
        var motor = Create(context, profile);
        context.Simulate();
        motor.PrepareFrameMotion(default);
        // An unsupported obstruction stops body travel but leaves the downward motor continuation intact.
        motor.CommitFrameMotion(new NavigationMotionResult2D(default, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        motor.SetLocomotionProfile(profile.WithFall(Fixed64.Two));
        Step(context, motor);
        Assert.Equal(-Fixed64.Two, motor.Velocity.Y);
    }

    [Fact]
    public void ClampAfterHoldCompensationPreservesLaunchSpeedEvenWhenGravityExceedsIt()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(new NavigationMotorSettings2D(default, default, (Fixed64)128, Fixed64.One))
            .WithJump().WithFall(Fixed64.Two);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, motor, new NavigationInput2D(null, true));
        Assert.Equal(Fixed64.One, motor.Velocity.Y);
        Step(context, motor, default(NavigationInput2D).WithJumpHeld());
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
        var retuned = profile.WithFall(Fixed64.Half);
        motor.SetLocomotionProfile(retuned);
        object payload = SerializationUtility.SerializeRecord(motor, memoryPack);
        var other = Create(context, retuned.CreateForActor());
        var fall = other.Locomotion.Fall!;
        fall.IsEnabled = false;
        foreach (var malformed in new[]
        {
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "VerticalVelocity"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Fall", "TerminalSpeed"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Fall", "IsControlledDescending"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.One, "Fall", "TerminalSpeed"),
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
        }
        SerializationUtility.PopulateRecord(other, payload, memoryPack);
        Assert.Same(fall, other.Locomotion.Fall);
        Assert.True(fall.IsFalling);
        Assert.Equal(-Fixed64.One, other.Velocity.Y);
        Step(context, other);
        Assert.Equal(-Fixed64.Half, other.Velocity.Y);
    }

    private static TrailblazerWorldContext CreateContext()
    {
        var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        return context;
    }

    private static NavMotor2D Create(TrailblazerWorldContext context, LocomotionProfile2D profile) =>
        new(context, NavigationMode2D.SideView, new NavigationMotionResult2D(default, NavigationSupportStatus.NoSupport), profile);

    private static NavigationMotionResult2D Floor(NavigationPose2D pose) =>
        new(pose, NavigationSupportStatus.Found, new NavigationSupport2D(pose.Center, Vector2d.Forward, default));

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, NavigationInput2D input = default)
    {
        context.Simulate();
        var target = motor.PrepareFrameMotion(input).Target;
        motor.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
    }
}
