using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DTests
{
    [Fact]
    public void ResetRetiresOldEffectsWithoutErasingANewEffectBeforeTheFirstFrame()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var first = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        var second = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        first.SpeedMultiplier = second.SpeedMultiplier = Fixed64.Two;
        context.Reset();
        context.SetFrameRate(16);
        second.SpeedMultiplier = Fixed64.Half;
        var input = new TrekRequest2D(Vector2d.Right, false);
        context.Simulate();
        var full = first.Simulate(input);
        var half = second.Simulate(input);
        first.LateSimulate(TopDown(full.Target.Center));
        second.LateSimulate(TopDown(half.Target.Center));
        context.LateSimulate();
        Assert.Equal(Vector2d.Right, first.Velocity);
        Assert.Equal(Vector2d.Right * Fixed64.Half, second.Velocity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumericSpeedCapsBeforeActorEffectsAndChangesOnlyBetweenProposals(bool gradual)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var settings = NavigationMotorSettings2D.TopDown((Fixed64)8);
        var profile = new LocomotionProfile2D(settings);
        if (gradual)
            profile = profile.WithMove(new MoveLocomotion2D((Fixed64)256, Fixed64.One));
        var actor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        var peer = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile.CreateForActor());
        var order = new TrekRequest2D(Vector2d.Right * Fixed64.Half, false)
            .WithSpeed(TrekSpeed.FromUnitsPerSecond((Fixed64)90));
        actor.SpeedMultiplier = Fixed64.FromFraction(3, 2);
        Assert.Throws<ArgumentException>(() => actor.SpeedMultiplier = -Fixed64.One);
        context.Simulate();
        var proposal = actor.Simulate(order).Target;
        Assert.Equal(Fixed64.FromFraction(6, 16), proposal.Center.X);
        Assert.Throws<InvalidOperationException>(() => actor.SpeedMultiplier = Fixed64.One);
        actor.AbortFrameMotion();
        Assert.Equal(Fixed64.FromFraction(3, 2), actor.SpeedMultiplier);
        var other = peer.Simulate(order).Target;
        Assert.Equal(Fixed64.Quarter, other.Center.X);
        peer.LateSimulate(TopDown(other.Center));
        context.LateSimulate();

        actor.SetLocomotionProfile(profile.CreateForActor());
        context.Simulate();
        Assert.Equal(proposal, actor.Simulate(order).Target);
        actor.LateSimulate(TopDown(proposal.Center * Fixed64.Half));
        context.LateSimulate();
        Assert.Equal((Fixed64)3, actor.Velocity.X);
        Assert.Equal((Fixed64)4, peer.Velocity.X);
        context.Simulate();
        var stop = actor.Simulate(order.WithSpeed(TrekSpeed.FromUnitsPerSecond(Fixed64.Zero)));
        Assert.Equal(actor.Pose, stop.Target);
        actor.LateSimulate(TopDown(stop.Target.Center));
        context.LateSimulate();
        Assert.Equal(Vector2d.Zero, actor.Velocity);
    }

    [Fact]
    public void MotorAloneHoldsRotationAndCommitsHostAimWithoutAWorldGuide()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        var input = new TrekRequest2D(Vector2d.Right, false, Vector2d.Forward);
        context.Simulate();
        var request = motor.Simulate(input);
        Assert.Equal(Vector2d.Right, motor.PreparedTravelHeading);
        Assert.Null(motor.PreparedGripFacing);
        Assert.Equal(Fixed64.Zero, request.Target.RotationRadians);
        var resolved = new NavigationMotionResult2D(new NavigationPose2D(default, Fixed64.One),
            NavigationSupportStatus.NotApplicable);
        Assert.Throws<ArgumentException>(() => motor.LateSimulate(resolved, Vector2d.Right));
        motor.LateSimulate(resolved);
        Assert.Equal(Vector2d.Zero, motor.PreparedTravelHeading);
        context.LateSimulate();

        context.Simulate();
        Assert.Equal(Fixed64.One, motor.Simulate(input).Target.RotationRadians);
        motor.AbortFrameMotion();
        Assert.Equal(Vector2d.Zero, motor.PreparedTravelHeading);
        context.LateSimulate();
    }

    [Fact]
    public void AbortedFrameAimLeavesBothIndependentRequestsForRetry()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        var turn = new NavTurning2D(context, motor.Mode) { Settings = TurnSettings.Immediate };
        turn.RetargetTurnDirection(Fixed64.Zero, Vector2d.Forward);
        turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Right);
        context.Simulate();
        motor.Simulate(default);
        Assert.Equal(Fixed64.Zero, turn.Simulate(motor.Pose.RotationRadians, Vector2d.Right));
        motor.AbortFrameMotion();
        turn.AbortTurn();
        context.LateSimulate();

        foreach (bool blocked in new[] { true, false })
        {
            context.Simulate();
            var request = motor.Simulate(new TrekRequest2D(Vector2d.Right, false));
            var proposed = turn.Simulate(motor.Pose.RotationRadians, null, motor.PreparedTravelHeading);
            Assert.Equal(FixedMath.Atan2(Fixed64.One, Fixed64.Zero), proposed);
            var pose = new NavigationPose2D(request.Target.Center, blocked ? Fixed64.Zero : proposed);
            turn.LateSimulate(pose.RotationRadians);
            motor.LateSimulate(new NavigationMotionResult2D(pose, NavigationSupportStatus.NotApplicable));
            Assert.Equal(!blocked, turn.TargetReached);
            Assert.True(turn.HasPendingTurn);
            context.LateSimulate();
        }
    }

    [Fact]
    public void DeflectionOfAnAlignedLockOnRetriesTheActualAim()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        var direction = new Vector2d(Fixed64.One, Fixed64.FromFraction(1, 10000));
        var turn = new NavTurning2D(context, motor.Mode) { Settings = TurnSettings.Immediate };
        context.Simulate();
        motor.Simulate(default);
        Assert.Equal(Fixed64.Zero, turn.Simulate(motor.Pose.RotationRadians, direction));
        var deflected = new NavigationPose2D(default, Fixed64.One);
        turn.LateSimulate(deflected.RotationRadians);
        motor.LateSimulate(new NavigationMotionResult2D(deflected, NavigationSupportStatus.NotApplicable));
        context.LateSimulate();
        Assert.False(turn.TargetReached);
        context.Simulate();
        var retry = turn.Simulate(motor.Pose.RotationRadians);
        Assert.Equal(FixedMath.Atan2(direction.Y, direction.X), retry);
        turn.LateSimulate(retry);
        context.LateSimulate();
        Assert.True(turn.TargetReached);
    }

    [Fact]
    public void StaleTravelAndBrakingNeverStartATurnAfterEnablingRotation()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.Two))
            .WithMove(new MoveLocomotion2D((Fixed64)8, Fixed64.One, maxGroundBraking: Fixed64.One));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        var turn = new NavTurning2D(context, motor.Mode);
        bool faceMovement = true;
        Frame(new TrekRequest2D(Vector2d.Forward, false));
        Assert.True(turn.TargetReached);
        turn.Settings = TurnSettings.Immediate;
        Frame(default);
        Assert.True(motor.Velocity.Y > Fixed64.Zero);
        Assert.Equal(Fixed64.Zero, motor.Pose.RotationRadians);
        faceMovement = false;
        Frame(new TrekRequest2D(Vector2d.Forward, false));
        Assert.Equal(Fixed64.Zero, motor.Pose.RotationRadians);
        Frame(new TrekRequest2D(Vector2d.Forward, false, -Vector2d.Forward));
        Assert.True(motor.Pose.RotationRadians < Fixed64.Zero);
        Assert.True(motor.Velocity.Y > Fixed64.Zero);

        void Frame(TrekRequest2D input)
        {
            context.Simulate();
            var request = motor.Simulate(input);
            var angle = turn.Simulate(motor.Pose.RotationRadians, input.Facing,
                faceMovement ? motor.PreparedTravelHeading : default);
            var pose = new NavigationPose2D(request.Target.Center, angle);
            turn.LateSimulate(angle);
            motor.LateSimulate(new NavigationMotionResult2D(pose, NavigationSupportStatus.NotApplicable));
            context.LateSimulate();
        }
    }

    [Fact]
    public void OpposingInputUsesBrakingUntilVelocityChangesDirection()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown((Fixed64)8))
            .WithMove(new MoveLocomotion2D((Fixed64)32, Fixed64.One, maxGroundBraking: (Fixed64)16));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        Step(Vector2d.Right, 2);
        Step(-Vector2d.Right, 1);
        Step(-Vector2d.Right, 0);
        Step(-Vector2d.Right, -2);

        void Step(Vector2d direction, int expected)
        {
            context.Simulate();
            var request = motor.Simulate(new TrekRequest2D(direction, false));
            motor.LateSimulate(TopDown(request.Target.Center));
            context.LateSimulate();
            motor.Velocity.X.Should().Be((Fixed64)expected);
        }
    }

    [Fact]
    public void MoveRequiresPositiveRatesAndANonnegativeAirCap()
    {
        var one = Fixed64.One;
        Assert.Throws<ArgumentException>(() => new MoveLocomotion2D(default, one));
        Assert.Throws<ArgumentException>(() => new MoveLocomotion2D(one, default));
        Assert.Throws<ArgumentException>(() => new MoveLocomotion2D(one, one, Fixed64.Zero));
        Assert.Throws<ArgumentException>(() => new MoveLocomotion2D(one, one, one, -one));
        Assert.Throws<ArgumentException>(() => new MoveLocomotion2D(one, one, maxAirSpeed: -one));
    }

    [Fact]
    public void TopDownMoveBoundsTheWholeVectorAndIgnoresExternalDisplacement()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var settings = NavigationMotorSettings2D.TopDown((Fixed64)10);
        var profile = new LocomotionProfile2D(settings).WithMove(new MoveLocomotion2D((Fixed64)20, Fixed64.One));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        var turn = new NavTurning2D(context, motor.Mode) { Settings = TurnSettings.AngularSpeed(Fixed64.One) };
        var diagonal = new TrekRequest2D(new Vector2d(Fixed64.FromFraction(3, 8), Fixed64.Half), false);
        context.Simulate();
        var request = motor.Simulate(diagonal);
        turn.Simulate(motor.Pose.RotationRadians, null, motor.PreparedTravelHeading).Should().Be(Fixed64.Quarter);
        request.Target.Center.Should().Be(new Vector2d(Fixed64.FromFraction(3, 4), Fixed64.One));
        var result = TopDown(new Vector2d(-Fixed64.One, Fixed64.Two));
        turn.LateSimulate(result.Accepted.RotationRadians);
        motor.LateSimulate(result);
        context.LateSimulate();
        motor.Velocity.Should().Be(new Vector2d(-4, 8));
        motor.Handler.MoveVelocity.Should().Be(new Vector2d(0, 4));

        context.Simulate();
        motor.Simulate(diagonal);
        motor.AbortFrameMotion();
        context.LateSimulate();
        motor.Handler.MoveVelocity.Should().Be(new Vector2d(0, 4));
        context.Reset();
        context.Simulate();
        var stop = motor.Simulate(default);
        stop.Target.Center.Should().Be(motor.Pose.Center);
        motor.LateSimulate(TopDown(stop.Target.Center + Vector2d.Right));
        context.LateSimulate();
        motor.Handler.MoveVelocity.Should().Be(Vector2d.Zero);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrepresentableMoveChangeRejectsBeforePublishing(bool reverse)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(1);
        var settings = NavigationMotorSettings2D.TopDown(Fixed64.MaxValue);
        var profile = new LocomotionProfile2D(settings).WithMove(new MoveLocomotion2D(Fixed64.MaxValue, Fixed64.One));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        context.Simulate();
        var step = motor.Simulate(new TrekRequest2D(Vector2d.Right, false));
        motor.LateSimulate(TopDown(step.Target.Center));
        context.LateSimulate();
        context.Simulate();
        var turn = new TrekRequest2D(reverse ? -Vector2d.Right : Vector2d.Forward, false);
        Assert.Throws<OverflowException>(() => motor.Simulate(turn));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Handler.MoveVelocity.X.Should().Be(Fixed64.MaxValue);
        motor.Pose.Center.Should().Be(step.Target.Center);
        context.LateSimulate();
    }

    [Fact]
    public void DefaultMoveCanReverseInOneStepWhenTheVelocityChangeFits()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.One))
            .WithMove();
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        Step(Vector2d.Right);
        motor.Velocity.Should().Be(Vector2d.Right);
        Step(-Vector2d.Right);
        motor.Velocity.Should().Be(-Vector2d.Right);
        motor.Pose.Center.Should().Be(Vector2d.Zero);
        motor.SetLocomotionProfile(profile.WithMove(new MoveLocomotion2D(
            (Fixed64)16, Fixed64.One, Fixed64.MinIncrement)));
        Step(null);
        motor.Handler.MoveVelocity.X.Should().Be(-Fixed64.One + Fixed64.MinIncrement);

        void Step(Vector2d? move)
        {
            context.Simulate();
            var request = motor.Simulate(new TrekRequest2D(move, false));
            motor.LateSimulate(TopDown(request.Target.Center));
            context.LateSimulate();
        }
    }

    [Fact]
    public void TopDownCommitsClippedMotionUsingThePreparedTimestep()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.Two));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile);
        var turn = new NavTurning2D(context, motor.Mode) { Settings = TurnSettings.AngularSpeed(Fixed64.Two) };
        var input = new TrekRequest2D(Vector2d.Forward, false);
        Assert.Throws<InvalidOperationException>(() => motor.Simulate(input));

        context.Simulate();
        var request = motor.Simulate(input);
        request.Target.Center.Should().Be(Vector2d.Forward * Fixed64.Half);
        turn.Simulate(motor.Pose.RotationRadians, null, motor.PreparedTravelHeading).Should().Be(Fixed64.Half);
        motor.Pose.Should().Be(default(NavigationPose2D));
        Assert.Throws<InvalidOperationException>(() => motor.Simulate(input));
        Assert.Throws<InvalidOperationException>(() => motor.SetLocomotionProfile(profile));
        context.SetFrameRate(8);
        var result = TopDown(Vector2d.Forward * Fixed64.FromFraction(1, 8));
        turn.LateSimulate(result.Accepted.RotationRadians);
        motor.LateSimulate(result);
        motor.Pose.RotationRadians.Should().Be(Fixed64.Zero);
        motor.Velocity.Should().Be(Vector2d.Forward * Fixed64.Half);
        Assert.Throws<InvalidOperationException>(() => motor.LateSimulate(TopDown(default)));
        Assert.Throws<InvalidOperationException>(() => motor.Simulate(input));
        Assert.Throws<InvalidOperationException>(() => motor.SetLocomotionProfile(profile));
        context.LateSimulate();

        var faster = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown((Fixed64)4));
        motor.SetLocomotionProfile(faster);
        context.Simulate();
        var next = motor.Simulate(input);
        (next.Target.Center - motor.Pose.Center).Should().Be(Vector2d.Forward * Fixed64.Half);
        motor.AbortFrameMotion();
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(Vector2d.Forward * Fixed64.FromFraction(1, 8));
        Assert.Throws<InvalidOperationException>(() => motor.Simulate(input));
        context.LateSimulate();
    }

    [Fact]
    public void SideViewCarriesTheAcceptedActorOnceAndRequiresSupportForCarry()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, OnCarrier(default));
        motor.IsGrounded.Should().BeTrue();
        var carry = new Vector2d(-Fixed64.Quarter, Fixed64.Half);
        context.Simulate();
        var request = motor.Simulate(default, carry);
        request.Target.Center.Should().Be(carry);
        motor.LateSimulate(OnCarrier(carry));
        motor.Pose.Center.Should().Be(carry);
        motor.Facing.Should().Be(Vector2d.Right);
        motor.Velocity.Should().Be(carry * context.InvDeltaTime);
        context.LateSimulate();

        var grounded = new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.Found,
            new NavigationSupport2D(carry, Vector2d.Forward, default));
        motor.RefreshSupport(grounded);
        context.Simulate();
        Assert.Throws<ArgumentException>(() => motor.Simulate(default, carry));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Simulate(default).Target.Center.Should().Be(carry);
        motor.AbortFrameMotion();
        context.LateSimulate();

        var missing = new NavigationMotionResult2D(motor.Pose, NavigationSupportStatus.NoSupport);
        motor.RefreshSupport(missing);
        motor.IsGrounded.Should().BeFalse();
        motor.CurrentState.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        Assert.Throws<ArgumentException>(() => motor.RefreshSupport(OnCarrier(default)));
        context.Simulate();
        Assert.Throws<ArgumentException>(() => motor.Simulate(default, carry));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(carry);
        motor.Simulate(default).Target.Center.Y.Should().BeLessThan(carry.Y);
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
        motor.Simulate(default);
        context.LateSimulate();

        if (resetWorld)
            context.World.Reset();
        else
        {
            if (resetClock)
                context.Reset();
            context.Simulate();
        }

        Assert.Throws<InvalidOperationException>(() => motor.LateSimulate(OnCarrier(Vector2d.Right)));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(Vector2d.Zero);
        motor.Velocity.Should().Be(Vector2d.Zero);
        if (resetWorld)
            context.Simulate();
        var fresh = motor.Simulate(default);
        if (resetWorld || resetClock)
            fresh.Target.Center.Y.Should().BeLessThan(Fixed64.Zero);
        motor.AbortFrameMotion();
        context.LateSimulate();
    }

    [Fact]
    public void ZeroInstantInputHasNoPropulsionToScale()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.Two));
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default), profile)
        {
            SpeedMultiplier = Fixed64.MaxValue
        };

        context.Simulate();
        Assert.Throws<OverflowException>(() => motor.Simulate(new TrekRequest2D(Vector2d.Right, false)));
        Assert.False(motor.HasPreparedMotion);
        context.LateSimulate();

        context.Simulate();
        var step = motor.Simulate(new TrekRequest2D(Vector2d.Zero, false));
        Assert.Equal(Vector2d.Zero, step.Target.Center);
        motor.LateSimulate(TopDown(default));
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
        motor.Simulate(default);
        Assert.Throws<ArgumentException>(() => motor.LateSimulate(OnCarrier(Vector2d.Right)));
        motor.HasPreparedMotion.Should().BeFalse();
        motor.Pose.Center.Should().Be(Vector2d.Zero);
        context.LateSimulate();
    }

    [Fact]
    public void DescentScalesSpeedBeforeRoundingTravelAndAddingTheWorldPosition()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(2);
        context.Forces.GravityForce = Fixed64.Two;
        var settings = NavigationMotorSettings2D.SideView(Fixed64.FromRaw(3));
        var profile = new LocomotionProfile2D(settings)
            .WithControlledDescent(Fixed64.One, Fixed64.One, Fixed64.FromFraction(3, 4));
        var start = new NavigationPose2D(new Vector2d(Fixed64.MaxValue - Fixed64.MinIncrement, default), default);
        var motor = new NavMotor2D(context, NavigationMode2D.SideView,
            new NavigationMotionResult2D(start, NavigationSupportStatus.NoSupport), profile);
        context.Simulate();
        var fall = motor.Simulate(default);
        motor.LateSimulate(new NavigationMotionResult2D(fall.Target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();

        // Three raw speed units round to two at 3/4 control, then one unit of travel at 2 Hz.
        context.Simulate();
        var steer = new TrekRequest2D(Vector2d.Right, false).WithControlledDescent();
        var request = motor.Simulate(steer);
        request.Target.Center.X.Should().Be(Fixed64.MaxValue);
        motor.LateSimulate(new NavigationMotionResult2D(request.Target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        motor.SetLocomotionProfile(profile.WithControlledDescent(Fixed64.One, Fixed64.One, Fixed64.Zero));
        context.Simulate();
        motor.Simulate(steer).Target.Center.X.Should().Be(Fixed64.MaxValue);
        motor.AbortFrameMotion();
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void WarmStandaloneStepAllocatesNothing(bool descending, bool gradual)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.Forces.GravityForce = Fixed64.One;
        var status = descending ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.NotApplicable;
        var motor = descending
            ? new NavMotor2D(context, NavigationMode2D.SideView, new NavigationMotionResult2D(default, status),
                new LocomotionProfile2D(NavigationMotorSettings2D.SideView(Fixed64.One))
                    .WithControlledDescent(Fixed64.One, Fixed64.One, Fixed64.Half))
            : new NavMotor2D(context, NavigationMode2D.TopDown, TopDown(default));
        var walk = new TrekRequest2D(Vector2d.Right, false);
        if (gradual)
            motor.SetLocomotionProfile(motor.Handler.Profile.WithMove(new MoveLocomotion2D((Fixed64)128, (Fixed64)128)));
        var input = descending ? walk.WithControlledDescent() : walk;
        Action step = () =>
        {
            var request = motor.Simulate(input);
            motor.LateSimulate(new NavigationMotionResult2D(request.Target, status));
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
