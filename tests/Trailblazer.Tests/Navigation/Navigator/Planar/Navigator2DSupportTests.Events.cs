using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Fact]
    public void EnteringWaterWithoutSpendingALaunchDoesNotReportAJump()
    {
        using var context = Scene();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Ground),
            new LocomotionProfile2D(Settings).WithWater());
        int starts = 0;
        motor.Events.OnStartJump = _ => starts++;
        context.Simulate();
        var pose = motor.PrepareFrameMotion(new TrekRequest2D(null, true)).Target;
        Assert.True(pose.Center.Y > Fixed64.Zero);
        motor.CommitFrameMotion(new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport,
            water: NavigationWaterContact2D.SideView(pose.Center.Y)));
        context.LateSimulate();
        Assert.True(motor.IsInLiquid);
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.Equal(0, starts);
    }

    [Fact]
    public void LandingEndsTheSpentJumpAndResetDoesNotSynthesizeAnotherStop()
    {
        using var context = Scene();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Ground));
        int stops = 0;
        motor.Events.OnStopJump = () =>
        {
            Assert.True(motor.IsGrounded);
            stops++;
        };
        var jump = new TrekRequest2D(null, true);
        context.Simulate();
        motor.PrepareFrameMotion(jump);
        motor.AbortFrameMotion();
        context.LateSimulate();
        context.Simulate();
        var pose = motor.PrepareFrameMotion(jump).Target;
        motor.CommitFrameMotion(new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Ground));
        context.LateSimulate();
        Assert.Equal(1, stops);
        context.Reset();
        motor.RefreshSupport(new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Ground));
        Assert.Equal(1, stops);
    }

    [Fact]
    public void OnlyAcceptedLaunchesNotifyTheirOwnActorAfterPublication()
    {
        using var context = Scene();
        var profile = new LocomotionProfile2D(Settings);
        using var host = new Host(profile.CreateForActor(), context);
        host.Sample(Ground);
        host.RefreshSupport();
        var direct = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Ground), profile.CreateForActor());
        var input = new TrekRequest2D(null, true);
        int free = 0, clipped = 0;
        var failure = new InvalidOperationException("Observer failed");
        host.Motor.Events.OnStartJump += delay =>
        {
            Assert.Equal(JumpLocomotion.DefaultAvoidGroundingTimer, delay);
            Assert.False(host.Motor.HasPreparedMotion);
            Assert.Equal(host.Request.Target, host.Pose);
            Assert.Equal(1, host.Motor.Handler.JumpCount);
            Assert.True(host.Motor.IsInGas);
            Assert.Throws<InvalidOperationException>(host.CommitFrameMotion);
            Assert.Throws<InvalidOperationException>(() => host.PrepareFrameMotion(input));
            free++;
            throw failure;
        };
        direct.Events.OnStartJump += _ =>
        {
            Assert.False(direct.HasPreparedMotion);
            Assert.Equal(1, direct.Handler.JumpCount);
            Assert.True(direct.IsInGas);
            Assert.Throws<InvalidOperationException>(direct.AbortFrameMotion);
            clipped++;
        };

        context.Simulate();
        direct.PrepareFrameMotion(input);
        host.PrepareFrameMotion(input);
        host.Accept(host.Request.Target.Center, null);
        direct.CommitFrameMotion(new NavigationMotionResult2D(default, NavigationSupportStatus.Found, Ground));
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(host.CommitFrameMotion));
        Assert.Throws<InvalidOperationException>(host.CommitFrameMotion);
        context.LateSimulate();
        Assert.Equal((1, 0), (free, clipped));

        context.Simulate();
        var retry = direct.PrepareFrameMotion(input);
        direct.CommitFrameMotion(new NavigationMotionResult2D(retry.Target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        Assert.Equal((1, 1), (free, clipped));
        Assert.Equal(host.Pose, direct.Pose);
    }
}
