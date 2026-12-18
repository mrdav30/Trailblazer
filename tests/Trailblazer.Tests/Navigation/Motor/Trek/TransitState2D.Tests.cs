using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class TransitState2DTests
{
    private static readonly NavigationSupport2D Floor = new(default, Vector2d.Forward, Fixed64.One);
    private static readonly NavigationMotionResult2D Ground = new(default, NavigationSupportStatus.Found, Floor,
        NavigationWaterContact2D.Dry);

    [Fact]
    public void AClippedLaunchAdvancesHistoryOnlyOnAcceptance()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Ground);
        var state = motor.CurrentState;
        var jump = new TrekRequest2D(null, true);
        Assert.Null(state.PreviousState);
        Assert.Equal(TraversalMedium.Unknown, state.PreviousMedium);
        Assert.False(motor.StateChanged);
        Assert.True(state.IsGrounded);
        Assert.True(motor.IsOnSolid);
        Assert.Equal(Fixed64.Zero, state.SlopeAngle);

        context.Simulate();
        Assert.True(motor.PrepareFrameMotion(jump).Target.Center.Y > Fixed64.Zero);
        motor.AbortFrameMotion();
        context.LateSimulate();
        Assert.Null(state.PreviousState);

        context.Simulate();
        motor.PrepareFrameMotion(jump);
        Assert.Throws<ArgumentException>(() => motor.CommitFrameMotion(default));
        Assert.Null(state.PreviousState);
        Assert.Equal(Ground.Condition, state.ToTrekCondition());
        context.LateSimulate();

        context.Simulate();
        Assert.True(motor.PrepareFrameMotion(jump).Target.Center.Y > Fixed64.Zero);
        Assert.Null(state.PreviousState);
        motor.CommitFrameMotion(Ground);
        context.LateSimulate();
        Assert.True(state.WasGrounded);
        Assert.True(state.IsGrounded);
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.Equal(Ground.Condition, state.PreviousState);

        context.Simulate();
        var accepted = motor.PrepareFrameMotion(jump).Target;
        motor.CommitFrameMotion(new NavigationMotionResult2D(accepted, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        Assert.Equal(TraversalMedium.Gas, state.Medium);
        Assert.True(motor.IsInGas);
        Assert.True(motor.WasOnSolid);
        Assert.True(motor.StateChanged);
        Assert.True(state.WasGrounded);
        Assert.False(state.IsGrounded);
        Assert.Equal(TraversalMedium.Solid, state.PreviousMedium);
        Assert.Null(state.Support);
        Assert.Equal(Fixed64.Zero, state.SlopeAngle);

        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(accepted, NavigationSupportStatus.Unavailable));
        context.LateSimulate();
        Assert.True(motor.WasInGas);
        motor.RefreshSupport(new NavigationMotionResult2D(accepted, NavigationSupportStatus.Unavailable));
        Assert.Equal(TraversalMedium.Unknown, state.Medium);
        Assert.False(motor.StateChanged);
        Assert.Equal(NavigationSupportStatus.NoSupport, state.PreviousState?.SupportStatus);
    }

    [Fact]
    public void PhysicalImmersionDoesNotRequireAWaterModuleOrProveFlight()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var pool = NavigationWaterContact2D.TopDown(submerged: true);
        var wet = new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable, water: pool);
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, wet);
        var state = motor.CurrentState;
        Assert.Null(motor.Handler.Water);
        Assert.True(motor.IsInLiquid);
        Assert.True(state.IsSubmerged);
        Assert.Equal(TraversalMedium.Liquid, state.Medium);
        Assert.False(motor.IsGrounded);
        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable,
            water: NavigationWaterContact2D.Dry));
        context.LateSimulate();
        Assert.True(state.WasSubmerged);
        Assert.True(motor.WasInLiquid);
        Assert.False(state.IsSubmerged);
        Assert.Equal(TraversalMedium.Unknown, state.Medium);
        Assert.Equal(wet.Condition, state.PreviousState);
        Assert.False(motor.StateChanged);
        var profile = motor.Handler.Profile.WithWater();
        motor.SetLocomotionProfile(profile);
        Assert.Same(state, motor.CurrentState);
        Assert.Equal(wet.Condition, state.PreviousState);
        Assert.Equal(NavigationWaterContact2D.Dry, state.WaterContact);
    }
}
