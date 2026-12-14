using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DTests
{
    [Fact]
    public void TopDownCommitsClippedMotionUsingThePreparedTimestep()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var profile = new LocomotionProfile2D(new NavigationMotorSettings2D(Fixed64.Two, Fixed64.Two, default, default));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        var input = new NavigationInput2D(Vector2d.Forward, false);
        Assert.Throws<InvalidOperationException>(() => motor.PrepareFrameMotion(input));

        context.Simulate();
        var request = motor.PrepareFrameMotion(input);
        request.Target.Center.Should().Be(Vector2d.Forward * Fixed64.Half);
        request.Target.RotationRadians.Should().Be(Fixed64.Half);
        motor.Pose.Should().Be(default(NavigationPose2D));
        Assert.Throws<InvalidOperationException>(() => motor.PrepareFrameMotion(input));
        Assert.Throws<InvalidOperationException>(() => motor.SetLocomotionProfile(profile));
        context.SetFrameRate(8);
        motor.CommitFrameMotion(TopDown(Vector2d.Forward * Fixed64.FromFraction(1, 8)));
        motor.Pose.RotationRadians.Should().Be(Fixed64.Zero);
        motor.Velocity.Should().Be(Vector2d.Forward * Fixed64.Half);
        Assert.Throws<InvalidOperationException>(() => motor.CommitFrameMotion(TopDown(default)));
        Assert.Throws<InvalidOperationException>(() => motor.PrepareFrameMotion(input));
        Assert.Throws<InvalidOperationException>(() => motor.SetLocomotionProfile(profile));
        context.LateSimulate();

        var faster = new LocomotionProfile2D(new NavigationMotorSettings2D((Fixed64)4, Fixed64.Two, default, default));
        motor.SetLocomotionProfile(faster);
        context.Simulate();
        var next = motor.PrepareFrameMotion(input);
        (next.Target.Center - motor.Pose.Center).Should().Be(Vector2d.Forward * Fixed64.Half);
        motor.AbortFrameMotion();
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(Vector2d.Forward * Fixed64.FromFraction(1, 8));
        Assert.Throws<InvalidOperationException>(() => motor.PrepareFrameMotion(input));
        context.LateSimulate();
    }

    [Fact]
    public void SideViewCarriesTheAcceptedActorOnceAndRequiresSupportForCarry()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, OnCarrier(default));
        motor.Locomotion.IsGrounded.Should().BeTrue();
        var carry = new Vector2d(Fixed64.Quarter, Fixed64.Half);
        context.Simulate();
        var request = motor.PrepareFrameMotion(default, carry);
        request.Target.Center.Should().Be(carry);
        motor.CommitFrameMotion(OnCarrier(carry));
        motor.Pose.Center.Should().Be(carry);
        motor.Velocity.Should().Be(carry * context.InvDeltaTime);
        context.LateSimulate();

        var grounded = new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.Found,
            new NavigationSupport2D(carry, Vector2d.Forward, default));
        motor.RefreshSupport(grounded);
        context.Simulate();
        Assert.Throws<ArgumentException>(() => motor.PrepareFrameMotion(default, carry));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.PrepareFrameMotion(default).Target.Center.Should().Be(carry);
        motor.AbortFrameMotion();
        context.LateSimulate();

        var missing = new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.NoSupport);
        motor.RefreshSupport(missing);
        motor.Locomotion.IsGrounded.Should().BeFalse();
        motor.Locomotion.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        Assert.Throws<ArgumentException>(() => motor.RefreshSupport(OnCarrier(default)));
        context.Simulate();
        Assert.Throws<ArgumentException>(() => motor.PrepareFrameMotion(default, carry));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(carry);
        motor.PrepareFrameMotion(default).Target.Center.Y.Should().BeLessThan(carry.Y);
        motor.AbortFrameMotion();
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void StaleCommitIsConsumedWithoutPublishingAcceptedMotion(bool resetWorld, bool resetClock)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, OnCarrier(default));
        context.Simulate();
        motor.PrepareFrameMotion(default);
        context.LateSimulate();

        if (resetWorld)
            context.World.Reset();
        else
        {
            if (resetClock)
                context.Reset();
            context.Simulate();
        }

        Assert.Throws<InvalidOperationException>(() => motor.CommitFrameMotion(OnCarrier(Vector2d.Right)));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(Vector2d.Zero);
        motor.Velocity.Should().Be(Vector2d.Zero);
        if (resetWorld)
            context.Simulate();
        var fresh = motor.PrepareFrameMotion(default);
        if (resetWorld || resetClock)
            fresh.Target.Center.Y.Should().BeLessThan(Fixed64.Zero);
        motor.AbortFrameMotion();
        context.LateSimulate();
    }

    [Fact]
    public void PublicMotorRejectsIncompatibleSetupAndConsumesInvalidAcceptance()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        Assert.Throws<ArgumentException>(() => new NavMotor2D(context, (NavigationMode2D)byte.MaxValue, TopDown(default)));
        Assert.Throws<ArgumentException>(() => new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default),
            capabilities: (TraversalCapability)ushort.MaxValue));
        Assert.Throws<ArgumentException>(() => new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default),
            minimumSupportNormalDot: Fixed64.Half));
        Assert.Throws<ArgumentException>(() => new NavMotor2D(context, NavigationMode2D.SideView, OnCarrier(default),
            minimumSupportNormalDot: Fixed64.Zero));
        Assert.Throws<ArgumentException>(() => new NavMotor2D(context, NavigationMode2D.SideView, OnCarrier(default),
            minimumSupportNormalDot: Fixed64.Two));
        Assert.Throws<ArgumentException>(() => new NavMotor2D(context, NavigationMode2D.SideView, TopDown(default)));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        context.Simulate();
        motor.PrepareFrameMotion(default);
        Assert.Throws<ArgumentException>(() => motor.CommitFrameMotion(OnCarrier(Vector2d.Right)));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(Vector2d.Zero);
        context.LateSimulate();
    }

    [Fact]
    public void DescentScalesSpeedBeforeRoundingTravelAndAddingTheWorldPosition()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(2);
        var settings = new NavigationMotorSettings2D(Fixed64.FromRaw(3), default, Fixed64.Two, default);
        var profile = new LocomotionProfile2D(settings)
            .WithControlledDescent(Fixed64.One, Fixed64.One, Fixed64.FromFraction(3, 4));
        var start = new NavigationPose2D(new Vector2d(Fixed64.MaxValue - Fixed64.MinIncrement, default), default);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(start, NavigationSupportStatus.NoSupport), profile);
        context.Simulate();
        var fall = motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(fall.Target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();

        // Three raw speed units round to two at 3/4 control, then one unit of travel at 2 Hz.
        context.Simulate();
        var steer = new NavigationInput2D(Vector2d.Right, false).WithControlledDescent();
        var request = motor.PrepareFrameMotion(steer);
        request.Target.Center.X.Should().Be(Fixed64.MaxValue);
        motor.CommitFrameMotion(new NavigationMotionResult2D(request.Target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        motor.SetLocomotionProfile(profile.WithControlledDescent(Fixed64.One, Fixed64.One, Fixed64.Zero));
        context.Simulate();
        motor.PrepareFrameMotion(steer).Target.Center.X.Should().Be(Fixed64.MaxValue);
        motor.AbortFrameMotion();
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmStandaloneStepAllocatesNothing(bool descending)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var status = descending ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.NotApplicable;
        var motor = descending
            ? new NavMotor2D(context, NavigationMode2D.SideView, new NavigationMotionResult2D(default, status),
                new LocomotionProfile2D(new NavigationMotorSettings2D(Fixed64.One, default, Fixed64.One, default))
                    .WithControlledDescent(Fixed64.One, Fixed64.One, Fixed64.Half))
            : new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        var walk = new NavigationInput2D(Vector2d.Right, false);
        var input = descending ? walk.WithControlledDescent() : walk;
        Action step = () =>
        {
            var request = motor.PrepareFrameMotion(input);
            motor.CommitFrameMotion(new NavigationMotionResult2D(request.Target, status));
        };
        for (int i = 0; i < 8; i++)
        {
            context.Simulate();
            step();
            context.LateSimulate();
        }

        context.Simulate();
        AllocationTestUtility.MeasureAllocatedBytes(step).Should().Be(0);
        if (descending)
            motor.Pose.Center.X.Should().Be(context.DeltaTime + (Fixed64)8 * (Fixed64.Half * context.DeltaTime));
        else
            motor.Pose.Center.Should().Be(Vector2d.Right * ((Fixed64)9 * context.DeltaTime));
        context.LateSimulate();
    }

    private static NavigationMotionResult2D TopDown(Vector2d center) =>
        new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);

    private static NavigationMotionResult2D OnCarrier(Vector2d center)
    {
        var pose = new NavigationPose2D(center, default);
        var carrier = new NavigationCarrier2D(1, 1, pose, Vector2d.Zero);
        return new NavigationMotionResult2D(pose, NavigationSupportStatus.Found,
            new NavigationSupport2D(center, Vector2d.Forward, default, carrier));
    }
}
