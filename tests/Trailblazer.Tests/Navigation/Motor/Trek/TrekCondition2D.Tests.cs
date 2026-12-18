using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class TrekCondition2DTests
{
    [Fact]
    public void WetFloorPreservesTheWitnessWhileWaterControlsMotion()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var floor = new NavigationSupport2D(default, Vector2d.Forward, Fixed64.Half);
        var water = NavigationWaterContact2D.SideView(Fixed64.One);
        var wetFloor = new TrekCondition2D(NavigationSupportStatus.Found, floor, water);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(Fixed64.One)).WithWater();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(default, wetFloor), profile, TraversalCapability.Swim);
        var handler = motor.Handler;
        Assert.Equal(floor, motor.CurrentState.Support);
        Assert.Equal(water, motor.CurrentState.WaterContact);
        Assert.False(motor.CurrentState.IsGrounded);

        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(motor.Pose, wetFloor));
        context.LateSimulate();
        Assert.Equal(context.DeltaTime, handler.Water!.UnderwaterTimer);

        // Losing the probe gives no evidence that the actor surfaced.
        var missing = new TrekCondition2D(NavigationSupportStatus.Unavailable);
        motor.RefreshSupport(new NavigationMotionResult2D(motor.Pose, missing));
        Assert.Equal(NavigationSupportStatus.Unavailable, motor.CurrentState.SupportStatus);
        Assert.Null(motor.CurrentState.Support);
        Assert.Null(motor.CurrentState.WaterContact);
        Assert.Equal(context.DeltaTime, handler.Water.UnderwaterTimer);

        var dryFloor = new TrekCondition2D(NavigationSupportStatus.Found, floor, NavigationWaterContact2D.Dry);
        motor.RefreshSupport(new NavigationMotionResult2D(motor.Pose, dryFloor));
        Assert.True(motor.CurrentState.IsGrounded);
        Assert.Equal(Fixed64.Zero, handler.Water.UnderwaterTimer);
    }

    [Fact]
    public void MismatchedConditionsRejectBeforeReplacingAcceptedEvidence()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var pool = NavigationWaterContact2D.TopDown(submerged: true);
        var condition = new TrekCondition2D(NavigationSupportStatus.NotApplicable, water: pool);
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, condition));

        Assert.Throws<ArgumentException>(() => new TrekCondition2D(NavigationSupportStatus.NoSupport, water: pool));
        Assert.Throws<ArgumentException>(() => new TrekCondition2D(NavigationSupportStatus.Found));
        var side = new TrekCondition2D(NavigationSupportStatus.NoSupport);
        Assert.Throws<ArgumentException>(() => motor.RefreshSupport(new NavigationMotionResult2D(motor.Pose, side)));
        Assert.Equal(NavigationSupportStatus.NotApplicable, motor.CurrentState.SupportStatus);
        Assert.Equal(pool, motor.CurrentState.WaterContact);
    }
}
