using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(NavigationMode2D.TopDown, false)]
    [InlineData(NavigationMode2D.SideView, true)]
    public void ManualTravelPreservesAnalogInputAndAppliesRateOnce(NavigationMode2D mode, bool gradual)
    {
        using var context = Scene(mode);
        bool side = mode == NavigationMode2D.SideView;
        var condition = side ? new TrekCondition2D(NavigationSupportStatus.Found, Ground)
            : new TrekCondition2D(NavigationSupportStatus.NotApplicable);
        var settings = side ? Settings : NavigationMotorSettings2D.TopDown((Fixed64)4);
        var profile = new LocomotionProfile2D(settings);
        if (gradual)
            profile = profile.WithMove(new MoveLocomotion2D((Fixed64)128, (Fixed64)128));
        var motor = new NavMotor2D(context, mode, new NavigationMotionResult2D(default, condition), profile);
        var input = new TrekRequest2D(Vector2d.Right * Fixed64.Half, false);
        Assert.False(input.WithJumpHeld().WithControlledDescent().WithClimb(default)
            .WithFlightPermission(false).WithFlight(Vector2d.Zero, false).WithSwim(default).HasSpeed);
        Assert.True(input.WithSpeed(TrekSpeed.Fast).HasSpeed);
        var slower = input.WithSpeed(TrekSpeed.Moderate);
        input.Speed.Should().Be(TrekSpeed.Fast);
        slower.WithJumpHeld().WithControlledDescent().WithClimb(default)
            .WithFlightPermission(false).WithFlight(Vector2d.Zero, false).WithSwim(default)
            .Speed.Should().Be(TrekSpeed.Moderate);
        Travel(input, Fixed64.Two);
        Travel(slower, Fixed64.One);
        Travel(input.WithSpeed(TrekSpeed.Stationary), Fixed64.Zero);
        Travel(input.WithSpeed(TrekSpeed.Slow), Fixed64.FromFraction(1, 10) * (Fixed64)4);

        var speeds = new TrekSpeeds(Fixed64.Two, (Fixed64)5, (Fixed64)9);
        var custom = side
            ? NavigationMotorSettings2D.SideViewWithSpeeds(speeds, (Fixed64)4, maxJumpCount: 2)
            : NavigationMotorSettings2D.TopDownWithSpeeds(speeds);
        var replacement = new LocomotionProfile2D(custom).WithoutJump();
        if (gradual)
            replacement = replacement.WithMove(new MoveLocomotion2D((Fixed64)128, (Fixed64)128));
        motor.SetLocomotionProfile(replacement.CreateForActor());
        var installed = motor.Handler.Profile.Settings;
        Assert.Equal(speeds, installed.Speeds);
        Assert.Equal(speeds.Fast, installed.MoveSpeed);
        Assert.Equal(custom.MaxJumpCount, installed.MaxJumpCount);
        Assert.Null(motor.Handler.Jump);
        Travel(input.WithSpeed(TrekSpeed.Slow), Fixed64.One);
        Travel(slower, Fixed64.FromFraction(5, 2));
        Travel(input, Fixed64.FromFraction(9, 2));

        void Travel(TrekRequest2D request, Fixed64 speed)
        {
            context.Simulate();
            var next = motor.Simulate(request);
            var distance = next.Target.Center.X - motor.Pose.Center.X;
            distance.Should().Be(speed * context.DeltaTime);
            motor.LateSimulate(new NavigationMotionResult2D(next.Target, condition));
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void RateChangesPreserveGuidanceUntilAnExplicitStop(PathAlgorithm algorithm, bool gradual)
    {
        using var context = GuidedStepScene(flat: true);
        var profile = new LocomotionProfile2D(Settings);
        if (gradual)
            profile = profile.WithMove(new MoveLocomotion2D((Fixed64)128, (Fixed64)128));
        using var host = new Host(profile, context);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host, algorithm: algorithm).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        Step(context, host, default(TrekRequest2D).WithSpeed(TrekSpeed.Stationary));
        host.Pose.Center.Should().Be(Vector2d.Zero);
        Step(context, host, default(TrekRequest2D).WithSpeed(TrekSpeed.Moderate));
        var first = Vector2d.Right * Fixed64.FromFraction(1, 8);
        host.Pose.Center.Should().Be(first);
        Step(context, host, default);
        host.Pose.Center.Should().Be(first + Vector2d.Right * Fixed64.Quarter);
        Step(context, host, new TrekRequest2D(Vector2d.Zero, false));
        host.GuidanceStatus.Should().BeNull();
    }

    [Fact]
    public void SideViewCommitsFacingDespiteBlockedTravelAndLossOfSupport()
    {
        using var context = Scene();
        using var host = new Host(context);
        host.Sample(Ground);
        host.RefreshSupport();
        var motor = new NavMotor2D(context, Profile.Mode, host.Result, host.Motor!.Handler.Profile.CreateForActor());
        var turn = new NavTurning2D(context, motor.Mode);
        foreach (var module in new[] { turn, host.Turning! })
            module.RequestTurnDirection(Vector2d.Right, -Vector2d.Right);

        Frame(new TrekRequest2D(-Vector2d.Right, false, Vector2d.Right), Vector2d.Right);
        Assert.False(host.Turning!.HasPendingTurn);
        foreach (var module in new[] { turn, host.Turning! })
            module.RetargetTurnDirection(Vector2d.Right, -Vector2d.Right);
        Frame(new TrekRequest2D(null, false, Vector2d.Right), Vector2d.Right);
        Assert.True(host.Turning.TargetReached);
        Frame(new TrekRequest2D(Vector2d.Right, false, -Vector2d.Right), -Vector2d.Right);
        host.Turning.CanTurn = turn.CanTurn = false;
        Frame(new TrekRequest2D(Vector2d.Right, false), -Vector2d.Right);

        void Frame(TrekRequest2D input, Vector2d expected)
        {
            context.Simulate();
            var request = motor.Simulate(input);
            var facing = turn.Simulate(motor.Facing, input.Facing, motor.PreparedTravelHeading);
            host.Simulate(input);
            Assert.Equal(request.Target, host.Request.Target);
            Assert.Equal(Fixed64.Zero, request.Target.RotationRadians);
            Assert.Equal(motor.Facing, host.Facing);
            host.Accept(Vector2d.Zero, null);
            host.LateSimulate();
            motor.LateSimulate(host.Result, facing);
            turn.LateSimulate(motor.Facing);
            Assert.False(host.IsGrounded);
            Assert.Equal(expected, host.Facing);
            Assert.Equal(expected, motor.Facing);
            context.LateSimulate();
        }
    }

    [Fact]
    public void ComposedMotorCannotBypassTheNavigatorFrame()
    {
        using var context = Scene();
        using var host = new Host(context);
        var motor = host.Motor!;
        var floor = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.Found, Ground);
        var saved = SerializationUtility.SerializeRecord(motor, false);
        Assert.Throws<InvalidOperationException>(() => motor.SetLocomotionProfile(new LocomotionProfile2D(Settings)));
        Assert.Throws<InvalidOperationException>(() => motor.RefreshSupport(floor));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, saved, false));
        host.Sample(Ground);
        host.RefreshSupport();
        context.Simulate();
        Assert.Throws<InvalidOperationException>(() => motor.Simulate(default));
        host.Simulate(Vector2d.Right);
        Assert.Throws<InvalidOperationException>(motor.AbortFrameMotion);
        Assert.Throws<InvalidOperationException>(() => motor.LateSimulate(floor));
        motor.HasPreparedMotion.Should().BeTrue();
        host.Accept(host.Request.Target.Center, Ground);
        host.LateSimulate();
        context.LateSimulate();
        motor.Pose.Center.Should().Be(Vector2d.Right * Fixed64.Quarter);
        motor.IsGrounded.Should().BeTrue();
        motor.HasPreparedMotion.Should().BeFalse();
    }
}
