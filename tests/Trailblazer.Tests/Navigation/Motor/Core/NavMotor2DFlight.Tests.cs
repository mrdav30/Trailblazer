using System;
using FixedMathSharp;
using Trailblazer.Navigation.Turning;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed partial class NavMotor2DFlightTests
{
    private static readonly NavigationMotionResult2D Top = new(default, NavigationSupportStatus.NotApplicable);
    private static readonly NavigationMotionResult2D Air = new(default, NavigationSupportStatus.NoSupport);
    private static readonly NavigationMotorSettings2D SideSettings = NavigationMotorSettings2D.SideView((Fixed64)4, (Fixed64)4);
    private const TraversalCapability Capabilities = TraversalCapability.Fly | TraversalCapability.Jump;

    [Fact]
    public void AcceptedTurnIsVisibleWhenAFlightObserverThrowsAfterPublication()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(default).WithFly();
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, Top, profile, Capabilities);
        var turn = new NavTurning2D(context, motor.Mode) { Settings = TurnSettings.Immediate };
        motor.Events.OnStartFlight = () =>
        {
            Assert.False(turn.IsTurnPrepared);
            Assert.Equal(turn.TargetRotationRadians, motor.Pose.RotationRadians);
            throw new ApplicationException();
        };
        context.Simulate();
        var motion = motor.PrepareFrameMotion(Fly(Vector2d.Forward));
        var yaw = turn.PrepareTurn(motor.Pose.RotationRadians, null, motor.PreparedTravelHeading);
        var accepted = new NavigationPose2D(motion.Target.Center, yaw);
        Assert.True(yaw > Fixed64.One);
        turn.CommitTurn(yaw);
        var result = new NavigationMotionResult2D(accepted, NavigationSupportStatus.NotApplicable);
        Assert.Throws<ApplicationException>(() => motor.CommitFrameMotion(result));
        Assert.Equal(accepted, motor.Pose);
        Assert.False(motor.HasPreparedMotion);
        context.LateSimulate();
    }

    [Fact]
    public void TopDownFlightBoundsTheRoundedStepAtTinyScales()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(default).WithFly(new FlyLocomotion2D(Fixed64.FromRaw(32), Fixed64.One));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, Top, profile, Capabilities);
        var diagonal = new Vector2d(Fixed64.FromFraction(9, 16), Fixed64.FromFraction(13, 16));
        Step(context, motor, Fly(diagonal));
        Assert.NotEqual(Vector2d.Zero, motor.Pose.Center);
        Assert.True(Vector2d.CompareMagnitudeSquared(motor.Pose.Center, Vector2d.Right * Fixed64.FromRaw(2)) <= 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HoverBrakesFromAcceptedTravelAndResetClearsFlight(bool gradual)
    {
        using var context = CreateContext();
        var settings = NavigationMotorSettings2D.TopDown((Fixed64)4);
        var profile = new LocomotionProfile2D(settings).WithFly(new FlyLocomotion2D((Fixed64)4, (Fixed64)16));
        if (gradual)
            profile = profile.WithMove(new MoveLocomotion2D((Fixed64)64, Fixed64.One));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, Top, profile, Capabilities);
        Step(context, motor, new TrekRequest2D(Vector2d.Right, false));
        Assert.Equal((Fixed64)4, motor.Velocity.X);
        Step(context, motor, Fly(default));
        Assert.Equal((Fixed64)3, motor.Velocity.X);
        Assert.Equal(Vector2d.Zero, motor.Handler.MoveVelocity);
        context.Reset();
        Step(context, motor, Fly(default));
        Assert.Equal(Vector2d.Zero, motor.Velocity);
        Assert.True(profile.Fly!.IsFlying);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(0, -1)]
    [InlineData(-1, -5)]
    public void SideViewAndSpatialUseTheSameVerticalTargetsAndResidualGravity(int input, int expectedHalves)
    {
        using var context = CreateContext();
        var tuning = new FlyLocomotion2D((Fixed64)4, (Fixed64)128, (Fixed64)3, Fixed64.Two, Fixed64.Half);
        var profile = new LocomotionProfile2D(SideSettings).WithFly(tuning).WithJump().WithControlledDescent(Fixed64.One, Fixed64.One);
        var planar = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile, Capabilities);
        profile.Move.IsEnabled = false;
        var direction = new Vector2d(-1, input);
        var command = new TrekRequest2D(Vector2d.Right, true).WithFlight(direction, true).WithJumpHeld().WithControlledDescent();
        var turn = new NavTurning2D(context, planar.Mode);
        context.Simulate();
        var target = planar.PrepareFrameMotion(command).Target;
        var facing = turn.PrepareTurn(planar.Facing, command.Facing, planar.PreparedTravelHeading);
        turn.CommitTurn(facing);
        planar.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport), facing);
        context.LateSimulate();
        Assert.Equal(new Vector2d((Fixed64)(-4), Fixed64.FromFraction(expectedHalves, 2)), planar.Velocity);
        Assert.Equal(-Vector2d.Right, planar.Facing);
        Assert.False(profile.Fall!.IsFalling);
        Assert.False(profile.Fall.IsControlledDescending);
        Assert.Equal(0, planar.Handler.JumpCount);

        var gas = new TrekCondition { Medium = TraversalMedium.Gas };
        var spatial = new NavMotor(context, gas);
        var fly = spatial.Handler.Fly!;
        fly.MaxAscendSpeed = tuning.MaxAscendSpeed;
        fly.MaxDescendSpeed = tuning.MaxDescendSpeed;
        fly.GravityCompensation = tuning.GravityCompensation;
        fly.MaxFlyAcceleration = tuning.MaxFlyAcceleration;
        context.Simulate();
        var request = new TrekRequest
        {
            IsRequestingFlight = true, Rate = TrekRate.Fast,
            Direction = Vector3d.Up * (Fixed64)input, Rotation = FixedQuaternion.Identity
        };
        Assert.True(spatial.TryTraversal(request, out var motion, out _, out _));
        spatial.FinalizeTraversal(motion, Vector3d.Zero, request.Rotation, gas);
        context.LateSimulate();
        Assert.True(spatial.IsFlying);
        Assert.Equal(planar.Velocity.Y, spatial.Handler.Move.FrameVelocity.Y);
    }

    [Fact]
    public void FlightDenialKeepsOrdinaryCommandsAndInvalidAxesNeverOpenAFrame()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(SideSettings).WithFly();
        var denied = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile);
        var absent = new NavMotor2D(context, NavigationMode2D.SideView, Air, new LocomotionProfile2D(SideSettings), Capabilities);
        var top = new NavMotor2D(context, NavigationMode2D.TopDown, Top, new LocomotionProfile2D(default).WithFly(), Capabilities);
        context.Simulate();
        Assert.Throws<ArgumentException>(() => top.PrepareFrameMotion(Fly(new Vector2d(1, 1))));
        Assert.Throws<ArgumentException>(() => denied.PrepareFrameMotion(Fly(new Vector2d(2, 0))));
        Assert.Throws<ArgumentException>(() => denied.PrepareFrameMotion(Fly(new Vector2d(0, -2))));
        Assert.Throws<ArgumentException>(() => denied.PrepareFrameMotion(new TrekRequest2D(Vector2d.Forward, false)
            .WithFlight(default, true)));
        context.LateSimulate();
        var input = new TrekRequest2D(Vector2d.Right, false).WithFlight(Vector2d.Forward, true);
        Step(context, denied, input);
        Step(context, absent, input);
        Assert.Equal(new Vector2d(4, -1), denied.Velocity);
        Assert.Equal(denied.Velocity, absent.Velocity);
        Assert.False(profile.Fly!.IsFlying);
    }

    [Fact]
    public void ClippedDescentAndAbortPreserveOnlyTheAcceptedVelocityForGrantLoss()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(SideSettings).WithFly(new FlyLocomotion2D(
            (Fixed64)4, (Fixed64)128, maxDescendSpeed: (Fixed64)4));
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile, Capabilities);
        context.Simulate();
        var descent = motor.PrepareFrameMotion(Fly(-Vector2d.Forward));
        Assert.False(profile.Fly!.IsFlying);
        var clipped = new NavigationPose2D(descent.Target.Center * Fixed64.Half, default);
        motor.CommitFrameMotion(new NavigationMotionResult2D(clipped, NavigationSupportStatus.NoSupport));
        context.LateSimulate();

        context.Simulate();
        motor.PrepareFrameMotion(default);
        motor.AbortFrameMotion();
        context.LateSimulate();
        Assert.True(profile.Fly.IsFlying);
        Assert.Equal(new Vector2d(0, -2), profile.Fly.FrameVelocity);
        Step(context, motor, default(TrekRequest2D).WithFlight(Vector2d.Forward, null));
        Assert.False(profile.Fly.IsFlying);
        Assert.True(profile.Fall!.IsFalling);
        Assert.Equal(new Vector2d(0, -3), motor.Velocity);
    }

    [Fact]
    public void SteepContactWaitsForReleaseBeforeSelectingSlide()
    {
        using var context = CreateContext();
        var ramp = new NavigationSupport2D(default, new Vector2d(Fixed64.FromFraction(4, 5), Fixed64.FromFraction(3, 5)), default);
        var profile = new LocomotionProfile2D(SideSettings).WithSlide().WithFly();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile, Capabilities, Fixed64.FromFraction(3, 4));
        context.Simulate();
        var hover = motor.PrepareFrameMotion(Fly(default));
        motor.CommitFrameMotion(new NavigationMotionResult2D(hover.Target, NavigationSupportStatus.Found, ramp));
        context.LateSimulate();
        Assert.True(profile.Fly!.IsFlying);
        Assert.False(profile.Slide!.IsSliding);
        Step(context, motor, default);
        Assert.True((motor.Velocity - new Vector2d(18, -24)).Magnitude <= Fixed64.Epsilon);
        Assert.False(profile.Fly.IsFlying);
    }

    [Fact]
    public void UnrepresentableFlightCannotPublishMotion()
    {
        using var context = CreateContext();
        context.SetFrameRate(1);
        context.Forces.GravityForce = Fixed64.MaxValue;
        var settings = NavigationMotorSettings2D.SideView(default);
        var profile = new LocomotionProfile2D(settings).WithFly(new FlyLocomotion2D(
            Fixed64.MaxValue, Fixed64.MaxValue, gravityCompensation: Fixed64.Zero));
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, Air, profile, Capabilities);
        context.Simulate();
        Assert.Throws<OverflowException>(() => motor.PrepareFrameMotion(Fly(Vector2d.Right)));
        Assert.False(motor.HasPreparedMotion);
        Assert.False(profile.Fly!.IsFlying);
        context.LateSimulate();
    }

    private static TrekRequest2D Fly(Vector2d direction) => default(TrekRequest2D).WithFlight(direction, true);

    private static TrailblazerWorldContext CreateContext(int gravity = 16)
    {
        var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)gravity;
        return context;
    }

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, TrekRequest2D input)
    {
        context.Simulate();
        var target = motor.PrepareFrameMotion(input).Target;
        var status = motor.Mode == NavigationMode2D.TopDown ? NavigationSupportStatus.NotApplicable : NavigationSupportStatus.NoSupport;
        motor.CommitFrameMotion(new NavigationMotionResult2D(target, status));
        context.LateSimulate();
    }
}
