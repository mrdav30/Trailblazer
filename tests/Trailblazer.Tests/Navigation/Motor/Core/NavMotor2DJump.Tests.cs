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

    [Fact]
    public void PlanarModulesHonorDisableThroughTheSameContractAsSpatialModules()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var profile = new LocomotionProfile2D(Settings).WithMove().WithJump();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        var move = Assert.IsAssignableFrom<ILocomotion>(profile.Move);
        var jump = Assert.IsAssignableFrom<ILocomotion>(profile.Jump);
        move.IsEnabled = jump.IsEnabled = false;
        Step(context, motor, new NavigationInput2D(Vector2d.Right, true));
        motor.Pose.Center.Should().Be(Vector2d.Zero);
        move.IsEnabled = jump.IsEnabled = true;
        Step(context, motor, new NavigationInput2D(Vector2d.Right, true));
        motor.Pose.Center.X.Should().BeGreaterThan(Fixed64.Zero);
        motor.Pose.Center.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void SharedConfigurationCreatesIndependentLiveModulesAndProtectsFrameOwnership()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var profile = new LocomotionProfile2D(Settings).WithJump().WithMove();
        var first = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, first, new NavigationInput2D(Vector2d.Right, true));
        var modules = first.Locomotion;
        Assert.Same(profile.Move, modules.Require<MoveLocomotion2D>());
        Assert.True(modules.TryGet(out JumpLocomotion2D? jump));
        Assert.Same(profile.Jump, jump);
        Assert.False(modules.Has<JumpLocomotion>());
        Assert.True(modules.Has(LocomotionKind.Move | LocomotionKind.Jump));
        Assert.Equal(new ILocomotion[] { profile.Move, profile.Platform!, jump, profile.Fall! }, modules.GetLocomotions());
        Assert.Equal(context.ElapsedTime, jump.JumpStartTime);
        Assert.Equal(Vector2d.Forward, jump.FrameJumpDirection);
        Assert.True(jump.IsCoolingDown);
        Assert.True(jump.IsHoldingJump);
        Assert.Equal(Vector2d.Right * Fixed64.Two, profile.Move.FrameVelocity);

        Assert.Throws<InvalidOperationException>(() => new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile));
        var other = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile.CreateForActor());
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(profile.WithMove()));
        Assert.False(other.Locomotion.IsHoldingJump);
        Assert.False(other.Locomotion.IsCoolingDown);
        Assert.Equal(Vector2d.Zero, other.Locomotion.Move.FrameVelocity);
        ILocomotion secondMove = other.Locomotion.Move;
        ILocomotion secondJump = other.Locomotion.Jump!;
        secondMove.SyncTransientState(profile.Move);
        Assert.Equal(profile.Move.FrameVelocity, other.Locomotion.Move.FrameVelocity);
        Assert.Throws<InvalidOperationException>(() => secondJump.SyncTransientState(jump));
        Step(context, other, Launch);
        secondJump.SyncTransientState(jump);
        Assert.Equal(jump.JumpStartTime, other.Locomotion.Jump!.JumpStartTime);
        modules.ClearAllTransientState();
        Assert.False(jump.IsHoldingJump);
        Assert.Equal(Vector2d.Zero, modules.MoveVelocity);
        Assert.True(other.Locomotion.IsHoldingJump);
        Assert.Equal(1, modules.JumpCount);

        context.Simulate();
        other.PrepareFrameMotion(Hold);
        context.LateSimulate();
        Assert.Throws<InvalidOperationException>(() => secondJump.IsEnabled = false);
        Assert.Throws<InvalidOperationException>(() => secondMove.ClearTransientState());
        other.AbortFrameMotion();
        other.Locomotion.ClearTransientState<JumpLocomotion2D>();
        Assert.False(other.Locomotion.IsHoldingJump);
        Assert.Equal(1, other.Locomotion.JumpCount);
    }

    [Fact]
    public void DisabledModulesDoNotRefillLaunchesOrRestoreTransientMotion()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var profile = new LocomotionProfile2D(Settings).WithMove().WithJump();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, motor, Launch);
        Step(context, motor, Hold);
        Assert.Equal(Fixed64.FromFraction(1, 16), profile.Jump!.CooldownTimer);
        var disabled = profile.CreateForActor();
        disabled.Move.IsEnabled = disabled.Jump!.IsEnabled = false;
        Assert.False(disabled.JumpEnabled);
        motor.SetLocomotionProfile(disabled);
        Assert.False(profile.Jump.IsHoldingJump);
        Assert.False(motor.Locomotion.IsHoldingJump);
        Assert.False(motor.Locomotion.IsCoolingDown);
        var snapshot = SerializationUtility.SerializeRecord(motor, false);
        disabled.Move.IsEnabled = disabled.Jump.IsEnabled = true;
        SerializationUtility.PopulateRecord(motor, snapshot, false);
        Assert.False(disabled.Move.IsEnabled);
        Assert.False(disabled.Jump.IsEnabled);
        Step(context, motor, Launch);
        Assert.Equal(Fixed64.FromFraction(7, 2), motor.Velocity.Y);
        for (int i = 0; i < 8; i++)
            Step(context, motor, default);
        Assert.False(motor.Locomotion.IsCoolingDown);
        motor.SetLocomotionProfile(disabled.WithoutJump());
        Assert.False(motor.Locomotion.IsCoolingDown);
        Assert.Equal(new ILocomotion[] { disabled.Move, disabled.Platform!, disabled.Fall! }, motor.Locomotion.GetLocomotions());
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void ModuleRecordsPopulateDetachedInstancesAndRejectPartialMotorRestore(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var profile = new LocomotionProfile2D(Settings).WithMove().WithJump();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, motor, new NavigationInput2D(Vector2d.Right, true));
        var detached = profile.CreateForActor();
        var move = SerializationUtility.SerializeRecord(profile.Move, memoryPack);
        var jump = SerializationUtility.SerializeRecord(profile.Jump!, memoryPack);
        SerializationUtility.PopulateRecord(detached.Move, move, memoryPack);
        SerializationUtility.PopulateRecord(detached.Jump!, jump, memoryPack);
        Assert.Equal(profile.Move.FrameVelocity, detached.Move.FrameVelocity);
        Assert.True(detached.Jump!.IsHoldingJump);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(profile.Move, move, memoryPack));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(profile.Jump!, jump, memoryPack));
        ILocomotion resetMove = detached.Move;
        ILocomotion resetJump = detached.Jump;
        resetMove.ClearTransientState();
        resetJump.ClearTransientState();
        Assert.Equal(Vector2d.Zero, detached.Move.FrameVelocity);
        Assert.False(detached.Jump.IsHoldingJump);
        var missing = SerializationUtility.RemovePayloadEntry(move, memoryPack, "IsEnabled");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(detached.Move, missing, memoryPack));
        Assert.Equal(Vector2d.Zero, detached.Move.FrameVelocity);
    }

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

    [Theory]
    [InlineData(false, 3, 6, 5, 3)]
    [InlineData(true, 4, 11, 7, 6)]
    public void RejectingOnlyTheExtraImpulseDoesNotSpendTheSecondLaunch(
        bool tuned, int firstHeight, int requestedHeight, int acceptedHeight, int retrySpeed)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = new NavigationMotorSettings2D(default, default, (Fixed64)16, (Fixed64)4, 2);
        var profile = new LocomotionProfile2D(settings);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), tuned ? profile.WithJump() : profile);
        Step(context, motor, Launch);
        motor.Pose.Center.Y.Should().Be(Fixed64.FromFraction(firstHeight, 16));
        context.Simulate();
        var step = motor.PrepareFrameMotion(Launch);
        step.Target.Center.Y.Should().Be(Fixed64.FromFraction(requestedHeight, 16));
        // The host accepts exactly the remaining upward motion after gravity.
        var pose = new NavigationPose2D(Vector2d.Forward * Fixed64.FromFraction(acceptedHeight, 16), default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        motor.Locomotion.JumpCount.Should().Be(1);
        motor.Locomotion.IsCoolingDown.Should().BeFalse();
        motor.Locomotion.IsHoldingJump.Should().BeFalse();
        Step(context, motor, Launch);
        motor.Velocity.Y.Should().Be((Fixed64)retrySpeed);
        motor.Locomotion.JumpCount.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SwitchingFromImpulseToASlowerSpeedResetPreservesUnassistedAscentAndRetry(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = new NavigationMotorSettings2D(default, default, (Fixed64)16, (Fixed64)4, 2);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default),
            new LocomotionProfile2D(settings).WithJump());
        Step(context, motor, Launch);
        var slower = new NavigationMotorSettings2D(default, default, (Fixed64)16, (Fixed64)3, 2);
        motor.SetLocomotionProfile(new LocomotionProfile2D(slower));
        Step(context, motor, Launch);
        Assert.Equal((Fixed64)3, motor.Velocity.Y);
        Assert.Equal(1, motor.Locomotion.JumpCount);
        Step(context, motor, Launch);
        Assert.Equal(Fixed64.Two, motor.Velocity.Y);
        Assert.Equal(1, motor.Locomotion.JumpCount);
        var snapshot = SerializationUtility.SerializeRecord(motor, memoryPack);
        Step(context, motor, Launch);
        Assert.Equal(Fixed64.Two, motor.Velocity.Y);
        Assert.Equal(2, motor.Locomotion.JumpCount);
        var accepted = motor.Pose;
        SerializationUtility.PopulateRecord(motor, snapshot, memoryPack);
        Assert.Equal(1, motor.Locomotion.JumpCount);
        Step(context, motor, Launch);
        Assert.Equal(accepted, motor.Pose);
        Assert.Equal(2, motor.Locomotion.JumpCount);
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
        profile.Jump.Should().NotBeSameAs(JumpLocomotion2D.Default);
        profile.Jump!.ExtraJumpHeight.Should().Be(JumpLocomotion.DefaultExtraJumpHeight);
        profile.WithJump(null).JumpEnabled.Should().BeTrue();
        profile.WithoutJump().Jump.Should().BeNull();
        Hold.WithControlledDescent().JumpHeld.Should().BeTrue();
        default(NavigationInput2D).WithControlledDescent().WithJumpHeld().ControlledDescentRequested.Should().BeTrue();
    }

    [Fact]
    public void RemovingJumpBeforeTheApexPreservesAscentWithoutStartingCooldown()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var profile = new LocomotionProfile2D(Settings).WithJump();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), profile);
        Step(context, motor, Launch);
        motor.SetLocomotionProfile(profile.WithoutJump());
        for (int i = 0; i < 9; i++)
            Step(context, motor, Launch);
        Assert.Equal(-Fixed64.Half, motor.Velocity.Y);
        Assert.Equal(1, motor.Locomotion.JumpCount);
        Assert.False(motor.Locomotion.IsCoolingDown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LaunchBelowOnePositionIncrementCannotSpendAnAllowance(bool tuned)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var speed = tuned ? Fixed64.MinIncrement : context.DeltaTime + Fixed64.MinIncrement;
        var tiny = new NavigationMotorSettings2D(default, default, Fixed64.One, speed);
        var profile = new LocomotionProfile2D(tiny);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Floor(default), tuned ? profile.WithJump() : profile);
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
            new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.NoSupport), profile.CreateForActor());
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
        var target = new NavMotor2D(context, NavigationMode2D.SideView, start, profile.CreateForActor());
        Step(context, source, Launch);
        var direction = Vector3d.Slerp(Vector3d.Up, new Vector3d(normal.X, normal.Y, default), Fixed64.Half);
        source.Pose.Center.Should().Be(new Vector2d(direction.X, direction.Y) * Fixed64.Quarter);
        var payload = SerializationUtility.SerializeRecord(source, memoryPack);
        foreach (string field in new[] { "ExtraJumpHeight", "PerpendicularJumpAmount", "CooldownTime",
            "JumpCooldownTimer", "JumpStartTime", "JumpHorizontalSpeed", "JumpHoldDuration", "FrameJumpDirection" })
            Reject(SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Jump", field));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, -Vector2d.Forward, "Jump", "FrameJumpDirection"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, Vector2d.Forward, "Jump", "FrameJumpDirection"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, (Fixed64)(-sign), "Jump", "JumpHorizontalSpeed"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.Zero, "Jump", "JumpHoldDuration"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, 3155760001L, "Jump", "JumpStartTime", "WholeSeconds"));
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
        var invalid = SerializationUtility.SetPayloadValue(payload, false, (Fixed64)100, "Jump", "JumpHorizontalSpeed");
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
