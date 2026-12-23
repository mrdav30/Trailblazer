using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DSlideTests
{
    private static readonly NavigationMotorSettings2D Settings = NavigationMotorSettings2D.SideView(Fixed64.Two, (Fixed64)4);
    private static readonly Fixed64 Threshold = Fixed64.FromFraction(3, 4);
    private static readonly NavigationSupport2D Floor = new(default, Vector2d.Forward, default);

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void SlideUsesDownhillTangentAndBrakesWithoutReversing(int direction)
    {
        using var context = CreateContext();
        var ramp = Ramp(direction);
        var profile = Profile().WithMove().WithJump().WithControlledDescent(Fixed64.One, Fixed64.Two);
        var motor = Create(context, profile, ramp);
        var downhill = Vector2d.Right * (Fixed64)direction;
        var input = new TrekRequest2D(downhill, true).WithControlledDescent();
        Assert.True(profile.Slide!.IsSliding);
        Assert.False(motor.IsGrounded);
        Assert.Equal(TraversalMedium.Solid, motor.CurrentState.Medium);
        Assert.Equal(ramp, motor.CurrentState.Support);
        Assert.InRange(motor.CurrentState.SlopeAngle.m_rawValue, ((Fixed64)53).m_rawValue, ((Fixed64)54).m_rawValue);
        Step(context, motor, ramp);
        AssertVelocity(motor, new Vector2d(3 * direction, -4));
        Assert.Equal(Vector2d.Right, motor.Facing);
        Step(context, motor, ramp, input.WithSpeed(TrekSpeed.Stationary));
        AssertVelocity(motor, new Vector2d(3 * direction, -4));
        Step(context, motor, ramp, input);
        AssertVelocity(motor, new Vector2d(3 * direction, -4) * (Fixed64.One + Fixed64.Half));
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.False(profile.Fall!.IsControlledDescending);
        Assert.Equal(Vector2d.Zero, motor.Handler.MoveVelocity);
        var turn = new NavTurning2D(context, motor.Mode);
        context.Simulate();
        var target = motor.Simulate(new TrekRequest2D(-downhill, false)).Target;
        var facing = turn.Simulate(motor.Facing, null, motor.PreparedTravelHeading);
        turn.LateSimulate(facing);
        motor.LateSimulate(Result(target, ramp), facing);
        context.LateSimulate();
        AssertVelocity(motor, new Vector2d(3 * direction, -4) * Fixed64.Half);
        Assert.Equal(-downhill, motor.Facing);
        profile.Move.IsEnabled = false;
        Step(context, motor, ramp, input);
        AssertVelocity(motor, new Vector2d(3 * direction, -4));
        profile.Move.IsEnabled = true;
        motor.SetLocomotionProfile(profile.WithSlide(new SlideLocomotion2D((Fixed64)5, Fixed64.One)));
        Step(context, motor, ramp, new TrekRequest2D(-downhill, false));
        Assert.Equal(Vector2d.Zero, motor.Velocity);
    }

    [Fact]
    public void VoluntarySlideControlScalesToTheSelectedFractionAndSaturatesAtFullInput()
    {
        using var context = CreateContext();
        var ramp = Ramp(1);
        var motor = Create(context, Profile(), ramp);
        var input = new TrekRequest2D(Vector2d.Right, false).WithSpeed(TrekSpeed.FromUnitsPerSecond(Fixed64.One));
        var downhill = new Vector2d(3, -4);
        motor.SpeedMultiplier = Fixed64.Half;
        Step(context, motor, ramp, input);
        AssertVelocity(motor, downhill * Fixed64.FromFraction(9, 8));
        motor.SpeedMultiplier = (Fixed64)3;
        Step(context, motor, ramp, input);
        AssertVelocity(motor, downhill * Fixed64.FromFraction(3, 2));
        motor.SpeedMultiplier = Fixed64.Zero;
        Step(context, motor, ramp, input);
        AssertVelocity(motor, downhill);
        motor.SpeedMultiplier = Fixed64.One;
        var stopped = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(default))
            .WithSlide(new SlideLocomotion2D((Fixed64)5));
        motor.SetLocomotionProfile(stopped);
        Step(context, motor, ramp, input);
        AssertVelocity(motor, downhill);
    }

    [Fact]
    public void OnlyFreshSteepUpwardEvidenceSelectsSlide()
    {
        using var context = CreateContext();
        var ramp = Ramp(1);
        var profile = Profile();
        var motor = Create(context, profile, ramp);
        var slide = profile.Slide!;
        foreach (var normal in new[] { Vector2d.Right, -Vector2d.Forward, -ramp.Normal })
        {
            motor.RefreshSupport(Result(motor.Pose, new NavigationSupport2D(default, normal, default)));
            Assert.False(slide.IsSliding);
            Assert.False(motor.IsGrounded);
        }
        var almostFlat = new NavigationSupport2D(default, Vector2d.Forward * (Fixed64.One - Fixed64.MinIncrement), default);
        var flat = Create(context, profile.CreateForActor(), almostFlat, Fixed64.One);
        Assert.False(flat.Handler.Slide!.IsSliding);
        var boundary = Create(context, profile.CreateForActor(), ramp, ramp.Normal.Y);
        Assert.True(boundary.IsGrounded);
        Assert.False(boundary.Handler.Slide!.IsSliding);
        motor.RefreshSupport(Result(motor.Pose, ramp));
        Assert.True(slide.IsSliding);
        motor.RefreshSupport(new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.Unavailable));
        Assert.False(slide.IsSliding);
        Step(context, motor, ramp);
        Assert.Equal(-Vector2d.Forward, motor.Velocity);
        Assert.True(slide.IsSliding);
        context.Reset();
        Step(context, motor, null);
        Assert.False(slide.IsSliding);
        Assert.Equal(Fixed64.Zero, motor.Velocity.X);
    }

    [Fact]
    public void AClippedExitCarriesOnlyAcceptedDownwardSpeedAndNoStoredMove()
    {
        using var context = CreateContext();
        var ramp = Ramp(1);
        var motor = Create(context, Profile().WithMove(), Floor);
        var right = new TrekRequest2D(Vector2d.Right, false);
        Step(context, motor, ramp, right);
        Assert.True(motor.Handler.MoveVelocity.X > Fixed64.Zero);
        context.Simulate();
        var prior = motor.Pose.Center;
        var target = motor.Simulate(default).Target;
        motor.LateSimulate(Result(new NavigationPose2D((target.Center + prior) * Fixed64.Half, default), null));
        context.LateSimulate();
        AssertVelocity(motor, new Vector2d(3, -4) * Fixed64.Half);
        Assert.False(motor.Handler.Slide!.IsSliding);
        Assert.Equal(Vector2d.Zero, motor.Handler.MoveVelocity);
        Step(context, motor, null);
        AssertVelocity(motor, new Vector2d(0, -3));
        Step(context, motor, Floor);
        Assert.True(motor.IsGrounded);
        Step(context, motor, Floor);
        Assert.Equal(Vector2d.Zero, motor.Velocity);
    }

    [Fact]
    public void BlockedSlideDoesNotAddEnergyWhenSupportDisappears()
    {
        using var context = CreateContext();
        var motor = Create(context, Profile(), Ramp(1));
        context.Simulate();
        motor.Simulate(default);
        motor.LateSimulate(Result(motor.Pose, null));
        context.LateSimulate();
        Assert.Equal(Vector2d.Zero, motor.Velocity);
        Step(context, motor, null);
        Assert.Equal(-Vector2d.Forward, motor.Velocity);
    }

    [Fact]
    public void AscendingPastASlopeDoesNotAttachOrRefillJumpAllowance()
    {
        using var context = CreateContext();
        var carrier = new NavigationCarrier2D(3, 4, default, default);
        var ramp = new NavigationSupport2D(default, Ramp(1).Normal, default, carrier);
        var profile = Profile().WithPlatform();
        var motor = Create(context, profile, new NavigationSupport2D(default, Floor.Normal, default, carrier));
        var jump = new TrekRequest2D(null, true);
        context.Simulate();
        var launch = motor.Simulate(jump, Vector2d.Right * Fixed64.Quarter);
        motor.LateSimulate(Result(launch.Target, ramp));
        context.LateSimulate();
        var slide = profile.Slide!;
        Assert.False(slide.IsSliding);
        Assert.Equal(1, motor.Handler.JumpCount);
        for (int i = 0; i < 3; i++)
            Step(context, motor, ramp);
        Assert.True(slide.IsSliding);
        Assert.False(motor.IsGrounded);
        context.Simulate();
        Assert.Throws<ArgumentException>(() => motor.Simulate(default, Vector2d.Right));
        var request = motor.Simulate(jump);
        motor.LateSimulate(Result(request.Target, ramp));
        context.LateSimulate();
        AssertVelocity(motor, new Vector2d(3, -4));
        Assert.Equal(Fixed64.Zero, profile.Platform!.FramePlatformVelocity);
        Assert.Equal(1, motor.Handler.JumpCount);
        Step(context, motor, Floor);
        Assert.False(slide.IsSliding);
        Assert.Equal(0, motor.Handler.JumpCount);
    }

    [Fact]
    public void ProfileOwnershipDisableAndRemovalRespectTheCommittedWitness()
    {
        using var context = CreateContext();
        var ramp = Ramp(1);
        var profile = new LocomotionProfile2D(Settings).WithSlide().WithMove().WithFall().WithPlatform().WithoutJump();
        var motor = Create(context, profile, ramp);
        var slide = motor.Handler.Require<SlideLocomotion2D>();
        Assert.Equal(SlideLocomotion.DefaultSlidingSpeed, slide.SlidingSpeed);
        Assert.Equal(SlideLocomotion.DefaultSpeedControl, slide.SpeedControl);
        Assert.Equal(LocomotionKind.Core | LocomotionKind.Slide, motor.Handler.InstalledKinds);
        Assert.Equal(new ILocomotion[] { profile.Move, profile.Platform!, profile.Fall!, slide },
            motor.Handler.GetLocomotions());
        var copy = profile.CreateForActor();
        var other = Create(context, copy, null);
        Assert.False(copy.Slide!.IsSliding);
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(copy.WithMove().WithSlide(slide)));
        Assert.Same(copy.Move, other.Handler.Move);
        context.Simulate();
        motor.Simulate(default);
        Assert.Throws<InvalidOperationException>(() => slide.IsEnabled = false);
        motor.AbortFrameMotion();
        context.LateSimulate();
        Assert.True(slide.IsSliding);
        Assert.Equal(Vector2d.Zero, motor.Pose.Center);
        slide.IsEnabled = false;
        Assert.False(slide.IsSliding);
        Step(context, motor, ramp);
        Assert.Equal(-Vector2d.Forward, motor.Velocity);
        slide.IsEnabled = true;
        Assert.True(slide.IsSliding);
        motor.SetLocomotionProfile(profile.WithoutSlide());
        Assert.False(slide.IsSliding);
        Assert.False(motor.Handler.Has<SlideLocomotion2D>());
        Step(context, motor, ramp);
        Assert.Equal(-Vector2d.Forward * Fixed64.Two, motor.Velocity);
        other.SetLocomotionProfile(copy.WithSlide(slide));
        Assert.Same(slide, other.Handler.Slide);
    }

    [Fact]
    public void InvalidTuningAndUnrepresentableSpeedFailBeforePublishing()
    {
        using var context = CreateContext();
        var top = new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable));
        Assert.Throws<ArgumentException>(() => top.SetLocomotionProfile(top.Handler.Profile.WithSlide()));
        Assert.Throws<ArgumentException>(() => new SlideLocomotion2D(default));
        Assert.Throws<ArgumentException>(() => new SlideLocomotion2D(Fixed64.One, -Fixed64.MinIncrement));
        Assert.Throws<ArgumentException>(() => new SlideLocomotion2D(Fixed64.One, Fixed64.One + Fixed64.MinIncrement));
        var motor = Create(context, Profile().WithSlide(new SlideLocomotion2D(Fixed64.MaxValue)), Ramp(1));
        context.Simulate();
        Assert.Throws<OverflowException>(() => motor.Simulate(new TrekRequest2D(Vector2d.Right, false)));
        Assert.False(motor.HasPreparedMotion);
        Assert.Equal(Vector2d.Zero, motor.Pose.Center);
        context.LateSimulate();
        var sticky = new NavigationSupport2D(default, Ramp(1).Normal, Fixed64.MaxValue);
        motor.RefreshSupport(Result(motor.Pose, sticky));
        Step(context, motor, sticky);
        AssertVelocity(motor, new Vector2d(3, -4) / (Fixed64)5);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoreRequiresMatchingSlideAndFreshEvidence(bool memoryPack)
    {
        using var context = CreateContext();
        var ramp = Ramp(-1);
        var profile = Profile();
        var source = Create(context, profile, ramp);
        Step(context, source, ramp);
        var payload = SerializationUtility.SerializeRecord(source, memoryPack);
        var target = Create(context, profile.CreateForActor(), Floor);
        var slide = target.Handler.Slide!;
        slide.IsEnabled = false;
        var ordinary = Create(context, profile.CreateForActor().WithoutSlide(), null);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(ordinary, payload, memoryPack));
        foreach (var invalid in new[]
        {
            SerializationUtility.SerializeRecord(ordinary, memoryPack),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "InstalledKinds"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Slide"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Slide", "SpeedControl"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.One, "Slide", "SlidingSpeed")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, invalid, memoryPack));
            Assert.Equal(Vector2d.Zero, target.Pose.Center);
            Assert.True(target.IsGrounded);
            Assert.False(slide.IsEnabled);
        }
        SerializationUtility.PopulateRecord(target, payload, memoryPack);
        Assert.True(slide.IsEnabled);
        Assert.False(slide.IsSliding);
        Assert.Equal(source.Pose, target.Pose);
        target.RefreshSupport(Result(target.Pose, ramp));
        Assert.True(slide.IsSliding);
        Step(context, target, null);
        Step(context, source, null);
        Assert.Equal(source.Pose, target.Pose);
        Assert.Equal(source.Velocity, target.Velocity);
    }

    [Fact]
    public void WarmSteepStepsAllocateNothing()
    {
        using var context = CreateContext();
        var ramp = Ramp(1);
        var motor = Create(context, Profile(), ramp);
        Action step = () => Step(context, motor, ramp);
        for (int i = 0; i < 32; i++)
            step();
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(step));
        AssertVelocity(motor, new Vector2d(3, -4));
    }

    private static void AssertVelocity(NavMotor2D motor, Vector2d expected) =>
        Assert.True((motor.Velocity - expected).Magnitude <= Fixed64.Epsilon, $"Expected {expected}, got {motor.Velocity}.");

    private static NavigationSupport2D Ramp(int direction) =>
        new(default, new Vector2d(Fixed64.FromFraction(4 * direction, 5), Fixed64.FromFraction(3, 5)), default);

    private static LocomotionProfile2D Profile() =>
        new LocomotionProfile2D(Settings).WithSlide(new SlideLocomotion2D((Fixed64)5));

    private static TrailblazerWorldContext CreateContext()
    {
        var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)16;
        return context;
    }

    private static NavMotor2D Create(TrailblazerWorldContext context, LocomotionProfile2D profile,
        NavigationSupport2D? support, Fixed64? threshold = null) =>
        new(context, NavigationMode2D.SideView, Result(default, support), profile, minimumSupportNormalDot: threshold ?? Threshold);

    private static NavigationMotionResult2D Result(NavigationPose2D pose, NavigationSupport2D? sample) =>
        new(pose, sample.HasValue ? NavigationSupportStatus.Found : NavigationSupportStatus.NoSupport, sample);

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, NavigationSupport2D? sample,
        TrekRequest2D input = default)
    {
        context.Simulate();
        var target = motor.Simulate(input).Target;
        motor.LateSimulate(Result(target, sample));
        context.LateSimulate();
    }
}
