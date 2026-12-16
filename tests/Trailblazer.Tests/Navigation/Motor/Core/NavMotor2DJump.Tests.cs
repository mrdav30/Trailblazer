using System;
using Chronicler.Timing;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DJumpTests
{
    private static readonly NavigationInput2D Launch = new(null, true);
    private static readonly NavigationInput2D Hold = default(NavigationInput2D).WithJumpHeld();
    private static readonly NavigationMotorSettings2D Settings = new(Fixed64.Two, default, (Fixed64)8, (Fixed64)4);

    [Theory]
    [InlineData(false, 17)]
    [InlineData(true, 33)]
    public void TunedJumpMatchesTheSpatialArc(bool held, int peakSixteenths)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(32);
        var motor = Create(context, new JumpLocomotion2D(Fixed64.One, Fixed64.Zero, Fixed64.Zero));
        Step(context, motor, Launch);
        motor.Velocity.Y.Should().Be((Fixed64)4);
        Fixed64 peak = motor.Pose.Center.Y;
        for (int frame = 0; frame < 64 && !motor.Locomotion.IsGrounded; frame++)
        {
            Step(context, motor, held ? Hold : default);
            peak = FixedMath.Max(peak, motor.Pose.Center.Y);
        }

        peak.Should().Be(Fixed64.FromFraction(peakSixteenths, 16));
        motor.Locomotion.IsGrounded.Should().BeTrue();
        motor.Locomotion.JumpCount.Should().Be(0);
    }

    [Fact]
    public void RejectingOnlyTheExtraImpulseDoesNotSpendTheSecondLaunch()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = new NavigationMotorSettings2D(default, default, (Fixed64)16, (Fixed64)4, 2);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default),
            new LocomotionProfile2D(settings).WithJump());
        Step(context, motor, Launch);
        context.Simulate();
        var step = motor.PrepareFrameMotion(Launch);
        step.Target.Center.Y.Should().Be(Fixed64.FromFraction(11, 16));
        // The host accepts exactly the remaining upward motion after gravity.
        var pose = new NavigationPose2D(Vector2d.Forward * Fixed64.FromFraction(7, 16), default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        motor.Locomotion.JumpCount.Should().Be(1);
        motor.Locomotion.IsCoolingDown.Should().BeFalse();
        motor.Locomotion.IsHoldingJump.Should().BeFalse();
        Step(context, motor, Launch);
        motor.Velocity.Y.Should().Be((Fixed64)6);
        motor.Locomotion.JumpCount.Should().Be(2);
    }

    [Fact]
    public void RetuningDuringAscentCannotStretchTheLaunchedHoldWindow()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var jump = new JumpLocomotion2D(Fixed64.One, Fixed64.Half, default);
        var motor = Create(context, jump);
        Step(context, motor, Launch);
        var slower = new NavigationMotorSettings2D(default, default, (Fixed64)8, Fixed64.One);
        motor.SetLocomotionProfile(new LocomotionProfile2D(slower).WithJump(jump));
        for (int i = 0; i < 4; i++)
            Step(context, motor, Hold);
        motor.Velocity.Y.Should().Be((Fixed64)4);
        Step(context, motor, Hold);
        motor.Velocity.Y.Should().Be(Fixed64.FromFraction(7, 2));
    }

    [Fact]
    public void JumpTuningRequiresSideViewSpeedNonnegativeTimesAndAnAngularFraction()
    {
        Assert.Throws<ArgumentException>(() => new JumpLocomotion2D(-Fixed64.One, default, default));
        Assert.Throws<ArgumentException>(() => new JumpLocomotion2D(default, -Fixed64.One, default));
        Assert.Throws<ArgumentException>(() => new JumpLocomotion2D(default, default, -Fixed64.MinIncrement));
        Assert.Throws<ArgumentException>(() => new JumpLocomotion2D(default, default, Fixed64.Two));
        Assert.Throws<ArgumentException>(() => new LocomotionProfile2D(Settings).WithoutJump().WithJump());
        var profile = new LocomotionProfile2D(Settings).WithJump().WithMove().WithoutControlledDescent();
        profile.Jump.Should().BeSameAs(JumpLocomotion2D.Default);
        profile.WithJump(null).JumpEnabled.Should().BeTrue();
        profile.WithoutJump().Jump.Should().BeNull();
        Hold.WithControlledDescent().JumpHeld.Should().BeTrue();
        default(NavigationInput2D).WithControlledDescent().WithJumpHeld().ControlledDescentRequested.Should().BeTrue();
    }

    [Fact]
    public void LaunchBelowOnePositionIncrementCannotSpendAnAllowance()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var tiny = new NavigationMotorSettings2D(default, default, Fixed64.One, Fixed64.MinIncrement);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), new LocomotionProfile2D(tiny).WithJump());
        Step(context, motor, Launch);
        motor.Pose.Center.Should().Be(Vector2d.Zero);
        motor.Locomotion.JumpCount.Should().Be(0);
        motor.Locomotion.IsCoolingDown.Should().BeFalse();
    }

    [Fact]
    public void EnablingImpulseTuningInAirUsesUpForTheUnspentLaunch()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = new NavigationMotorSettings2D(default, default, (Fixed64)16, (Fixed64)4, 2);
        var profile = new LocomotionProfile2D(settings);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, motor, Launch);
        motor.SetLocomotionProfile(profile.WithJump());
        Step(context, motor, Launch);
        motor.Velocity.Should().Be(new Vector2d(0, 6));
    }

    [Fact]
    public void DirectedLaunchAndSecondImpulseKeepTheirAxisAndRespectHorizontalClipping()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = new NavigationMotorSettings2D((Fixed64)4, default, (Fixed64)16, (Fixed64)5, 2);
        var profile = new LocomotionProfile2D(settings).WithMove()
            .WithJump(new JumpLocomotion2D(default, Fixed64.Half, Fixed64.One));
        var normal = new Vector2d(Fixed64.FromFraction(-3, 5), Fixed64.FromFraction(4, 5));
        var start = new NavigationMotionResult2D(default, NavigationSupportStatus.Found,
            new NavigationSupport2D(default, normal, default));
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, start, profile);
        Step(context, motor, Launch);
        motor.Velocity.Should().Be(new Vector2d(-3, 4));
        motor.Locomotion.MoveVelocity.Should().Be(Vector2d.Zero);
        context.Simulate();
        var target = motor.PrepareFrameMotion(Launch).Target;
        (target.Center - motor.Pose.Center).Should().Be(new Vector2d(-6, 7) * context.DeltaTime);
        var clipped = new NavigationPose2D(new Vector2d(motor.Pose.Center.X, target.Center.Y), default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(clipped, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        Step(context, motor, default);
        motor.Velocity.Should().Be(new Vector2d(0, 6));
    }

    [Fact]
    public void CooldownStartsOnFirstFallAfterAJumperLeavesAnUnusedLaunch()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = new NavigationMotorSettings2D(default, default, (Fixed64)16, (Fixed64)4, 2);
        var profile = new LocomotionProfile2D(settings).WithJump(new JumpLocomotion2D(default, Fixed64.Half, default));
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, motor, Launch);
        for (int i = 0; i < 4; i++)
            Step(context, motor, default);
        motor.Locomotion.IsCoolingDown.Should().BeFalse();
        Step(context, motor, default);
        motor.Locomotion.IsCoolingDown.Should().BeTrue();
        var falling = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.NoSupport), profile);
        Step(context, falling, default);
        falling.Locomotion.IsCoolingDown.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, -1)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, 1)]
    [InlineData(true, -1)]
#endif
    public void WideClockSlopeHoldRestoresOnlyAfterCompleteValidation(bool memoryPack, int sign)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        TimingTestUtility.SetTime(context, int.MaxValue, new ChronicleTimestamp(3155760000L, 0x80000000u));
        var normal = new Vector2d(Fixed64.FromFraction(sign * 3, 5), Fixed64.FromFraction(4, 5));
        var start = new NavigationMotionResult2D(default, NavigationSupportStatus.Found,
            new NavigationSupport2D(default, normal, default));
        var profile = new LocomotionProfile2D(Settings).WithJump();
        var source = new NavMotor2D(context, NavigationMode2D.SideView, start, profile);
        var target = new NavMotor2D(context, NavigationMode2D.SideView, start, profile);
        Step(context, source, Launch);
        var direction = Vector3d.Slerp(Vector3d.Up, new Vector3d(normal.X, normal.Y, default), Fixed64.Half);
        source.Pose.Center.Should().Be(new Vector2d(direction.X, direction.Y) * Fixed64.Quarter);
        var payload = SerializationUtility.SerializeRecord(source, memoryPack);
        foreach (string field in new[] { "ExtraJumpHeight", "PerpendicularJumpAmount", "CooldownTime",
            "JumpCooldownTimer", "JumpStartTime", "JumpHorizontalSpeed", "JumpHoldDuration", "FrameJumpDirection" })
            Reject(SerializationUtility.RemovePayloadEntry(payload, memoryPack, field));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, -Vector2d.Forward, "FrameJumpDirection"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, Vector2d.Forward, "FrameJumpDirection"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, (Fixed64)(-sign), "JumpHorizontalSpeed"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.Zero, "JumpHoldDuration"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, 3155760001L, "JumpStartTime", "WholeSeconds"));
        SerializationUtility.PopulateRecord(target, payload, memoryPack);

        context.SetFrameRate(4);
        for (int i = 1; i <= 3; i++)
        {
            context.Simulate();
            var expected = source.PrepareFrameMotion(Hold).Target;
            var actual = target.PrepareFrameMotion(Hold).Target;
            actual.Should().Be(expected);
            var result = new NavigationMotionResult2D(actual, NavigationSupportStatus.NoSupport);
            source.CommitFrameMotion(result);
            target.CommitFrameMotion(result);
            context.LateSimulate();
            target.Locomotion.IsHoldingJump.Should().Be(i <= 2);
            target.Pose.Should().Be(source.Pose);
        }

        void Reject(object damaged)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, damaged, memoryPack));
            target.Pose.Should().Be(default(NavigationPose2D));
            target.Locomotion.IsGrounded.Should().BeTrue();
        }
    }

    [Fact]
    public void UnrepresentableExtraImpulseKeepsTheGravityStep()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), Profile(Fixed64.Half));
        Step(context, motor, Launch);
        motor.SetLocomotionProfile(Profile(Fixed64.MinIncrement));
        Step(context, motor, Launch);
        motor.Velocity.Y.Should().Be(-Fixed64.Half);
        motor.Locomotion.IsGrounded.Should().BeTrue();

        static LocomotionProfile2D Profile(Fixed64 speed) =>
            new LocomotionProfile2D(new NavigationMotorSettings2D(default, default, (Fixed64)16, speed, 2)).WithJump();
    }

    [Fact]
    public void IdleAndAbortedJumpsDoNotPublishCooldownOrLaunchVelocity()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = Create(context, JumpLocomotion2D.Default);
        context.Simulate();
        motor.PrepareFrameMotion(Launch);
        motor.AbortFrameMotion();
        context.LateSimulate();
        motor.Locomotion.IsCoolingDown.Should().BeFalse();
        motor.Locomotion.IsHoldingJump.Should().BeFalse();
        var payload = SerializationUtility.SerializeRecord(motor, false);
        var invalid = SerializationUtility.SetPayloadValue(payload, false, (Fixed64)100, "JumpHorizontalSpeed");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, invalid, false));
        SerializationUtility.PopulateRecord(motor, payload, false);
        motor.RefreshSupport(Floor(default));
        Step(context, motor, Launch);
        motor.Locomotion.IsCoolingDown.Should().BeTrue();
        context.Reset();
        motor.RefreshSupport(Floor(motor.Pose.Center));
        motor.Locomotion.IsCoolingDown.Should().BeFalse();
        motor.Locomotion.IsHoldingJump.Should().BeFalse();
    }

    [Fact]
    public void RepeatedLaunchAndHoldStepsAllocateNothingAfterWarmup()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var motor = Create(context, new JumpLocomotion2D(Fixed64.One, Fixed64.Zero, Fixed64.Half));
        Action arc = () =>
        {
            Step(context, motor, Launch);
            for (int frame = 0; frame < 24 && !motor.Locomotion.IsGrounded; frame++)
                Step(context, motor, Hold);
        };
        for (int i = 0; i < 8; i++)
            arc();
        AllocationTestUtility.MeasureAllocatedBytes(arc).Should().Be(0);
        motor.Locomotion.IsGrounded.Should().BeTrue();
    }

    private static NavMotor2D Create(TrailblazerWorldContext context, JumpLocomotion2D jump) =>
        new(context, NavigationMode2D.SideView, Floor(default), new LocomotionProfile2D(Settings).WithJump(jump));

    private static NavigationMotionResult2D Floor(Vector2d center) =>
        new(new NavigationPose2D(center, default), NavigationSupportStatus.Found,
            new NavigationSupport2D(center, Vector2d.Forward, default));

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, NavigationInput2D input)
    {
        context.Simulate();
        var target = motor.PrepareFrameMotion(input).Target;
        motor.CommitFrameMotion(target.Center.Y <= Fixed64.Zero
            ? Floor(new Vector2d(target.Center.X, Fixed64.Zero))
            : new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
    }
}
