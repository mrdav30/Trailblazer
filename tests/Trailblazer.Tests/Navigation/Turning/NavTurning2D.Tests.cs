using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public sealed class NavTurning2DTests
{
    [Fact]
    public void AnEncodedIntermediateCanReachTheGoalButANearbyDeflectionStillRetries()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.Immediate };
        turn.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
        var goal = turn.PrepareTurn(Fixed64.Zero);
        var close = goal - Fixed64.MinIncrement;
        turn.CommitTurn(close, acceptedTurnProposal: false);
        Assert.False(turn.TargetReached);

        turn.Settings = TurnSettings.AngularSpeed(Fixed64.Zero);
        Assert.Equal(close, turn.PrepareTurn(close));
        turn.CommitTurn(goal, acceptedTurnProposal: true);
        Assert.True(turn.TargetReached);
        Assert.Equal(goal, turn.PrepareTurn(goal));
        turn.CommitTurn(close, acceptedTurnProposal: true);
        Assert.False(turn.HasPendingTurn);
        Assert.True(turn.TargetReached);
    }

    [Fact]
    public void IdleTurnsAndColliderPosesAgreeAtBothEndsOfTheAngleInterval()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown);
        var pi = Fixed64.Pi;
        var edge = pi - Fixed64.Epsilon;
        foreach (var (input, expected) in new[]
        {
            (-pi, -pi), (pi, -pi), (edge, edge), (-pi - Fixed64.Epsilon, edge),
            (pi + Fixed64.Epsilon, -edge), (-Fixed64.TwoPi * 3 - pi, -pi)
        })
        {
            Assert.Equal(expected, new NavigationPose2D(default, input).RotationRadians);
            Assert.False(turn.TrySimulateTurn(input, out var held));
            Assert.Equal(expected, held);
        }
    }

    [Fact]
    public void ReusingANonCardinalFacingDoesNotQueueAnotherTurn()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.AngularSpeed(Fixed64.MaxValue) };
        var direction = new Vector2d(2, 1);
        turn.RequestTurnDirection(Fixed64.Zero, direction);
        Assert.True(turn.TrySimulateTurn(Fixed64.Zero, out var rotation));
        Assert.True(turn.TargetReached);
        Assert.True(NavTurning2D.IsAligned(rotation, direction, Fixed64.Zero));
        Assert.True(NavTurning2D.IsAligned(rotation, turn.TargetFacing));
        turn.RequestTurnDirection(rotation, turn.TargetFacing);
        Assert.False(turn.HasPendingTurn);
    }

    [Fact]
    public void TurnBeforeMovingUsesTheLastAcceptedAngleEvenWhenTheSixteenthStepIsBlocked()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.AngularSpeed(Fixed64.HalfPi) };
        var rotation = Fixed64.Zero;
        var tolerance = Fixed64.Deg2Rad * 5;
        turn.RequestTurnDirection(rotation, Vector2d.Forward * (Fixed64)7);

        for (int frame = 1; frame <= 18; frame++)
        {
            context.Simulate();
            bool mayMove = NavTurning2D.IsAligned(rotation, Vector2d.Forward, tolerance);
            Assert.Equal(frame == 18, mayMove);
            Assert.Equal(!mayMove, NavTurning2D.NeedsTurn(rotation, Vector2d.Forward, tolerance));
            var proposal = turn.PrepareTurn(rotation);
            if (frame != 16)
                rotation = proposal;
            turn.CommitTurn(rotation);
            context.LateSimulate();
        }
        Assert.Equal(Fixed64.HalfPi, rotation);
        Assert.True(turn.TargetReached);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void StandaloneAndStationaryMotorCrossTheSeamAlongTheSameShortArc(int sign)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(8);
        var angle = sign * (Fixed64.Pi - Fixed64.FromFraction(1, 16));
        var target = new Vector2d(-4, -sign);
        var start = new NavigationPose2D(new Vector2d(4, 7), angle);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.AngularSpeed(Fixed64.One) };
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.One));
        var motor = new NavMotor2D(context, turn.Mode,
            new NavigationMotionResult2D(start, NavigationSupportStatus.NotApplicable), profile);
        var composed = new NavTurning2D(context, motor.Mode) { Settings = turn.Settings };
        var input = new TrekRequest2D(null, false, target).WithRate(TrekRate.Stationary);
        turn.RequestTurnDirection(angle, target);
        for (int frame = 0; frame < 3; frame++)
        {
            context.Simulate();
            var motion = motor.PrepareFrameMotion(input);
            var rotation = composed.PrepareTurn(motor.Pose.RotationRadians, input.Facing, motor.PreparedTravelHeading);
            var proposed = new NavigationPose2D(motion.Target.Center, rotation);
            composed.CommitTurn(rotation);
            Assert.Equal(start.Center, proposed.Center);
            Assert.True(turn.TrySimulateTurn(angle, out angle));
            Assert.Equal(proposed.RotationRadians, angle);
            if (frame == 0)
                Assert.Equal(-start.RotationRadians, angle);
            motor.CommitFrameMotion(new NavigationMotionResult2D(proposed, NavigationSupportStatus.NotApplicable));
            context.LateSimulate();
        }
        Assert.True(turn.TargetReached);
        Assert.Equal(FixedMath.Atan2(target.Y, target.X), angle);
    }

    [Fact]
    public void HalfTurnChoosesNegativeArcAndWrapsAcceptedAnglesBeforeComparing()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.AngularSpeed(Fixed64.One) };
        turn.RetargetTurnDirection(Fixed64.TwoPi, -Vector2d.Right);
        Assert.Equal(-Fixed64.Pi, turn.TargetRotationRadians);
        Assert.Equal(-Fixed64.Quarter, turn.PrepareTurn(Fixed64.Zero));
        turn.CommitTurn(Fixed64.Pi);
        Assert.True(turn.TargetReached);

        turn.RequestTurnDirection(Fixed64.Pi, Vector2d.Right);
        Assert.Equal(Fixed64.Pi - Fixed64.Quarter, turn.PrepareTurn(-Fixed64.Pi));
        turn.CommitTurn(-Fixed64.TwoPi);
        Assert.True(turn.TargetReached);
        Assert.False(turn.TrySimulateTurn(Fixed64.Pi, out var idle));
        Assert.Equal(-Fixed64.Pi, idle);
    }

    [Fact]
    public void ClippingAndRejectingTheFinalStepKeepTheSuccessorWaiting()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.AngularSpeed(Fixed64.Two) };
        turn.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
        Assert.Equal(Fixed64.Half, turn.PrepareTurn(Fixed64.Zero));
        Assert.True(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        Assert.Equal(Fixed64.Zero, turn.TargetRotationRadians);
        turn.AbortTurn();
        Assert.True(turn.HasPendingTurn);
        Assert.Equal(Fixed64.Half, turn.PrepareTurn(Fixed64.Zero));
        turn.CommitTurn(Fixed64.Quarter);
        turn.RequestTurnDirection(Fixed64.Quarter, -Vector2d.Forward, Fixed64.MaxValue);
        turn.RequestTurnDirection(Fixed64.Quarter, -Vector2d.Right, Fixed64.MaxValue);
        Assert.Equal(Fixed64.Quarter + Fixed64.Half, turn.PrepareTurn(Fixed64.Quarter));
        var accepted = Fixed64.HalfPi - Fixed64.Quarter;
        turn.CommitTurn(accepted);
        Assert.Equal(Fixed64.HalfPi, turn.PrepareTurn(accepted));
        turn.CommitTurn(accepted);
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        Assert.True(turn.TrySimulateTurn(accepted, out var last));
        Assert.Equal(Fixed64.HalfPi, last);
        Assert.True(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        Assert.True(turn.TrySimulateTurn(last, out var successor));
        Assert.Equal(-Fixed64.Pi, successor);
        Assert.False(turn.HasPendingTurn);
    }

    [Fact]
    public void BindingTuningAndRequestChangesRespectTheOpenFrame()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        using var replacement = TrailblazerWorldContext.CreateOwned();
        replacement.SetFrameRate(8);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown);
        turn.RetargetTurnDirection(Fixed64.Zero, Vector2d.Forward);
        Assert.Equal(Fixed64.Zero, turn.PrepareTurn(Fixed64.Zero));
        Assert.Throws<InvalidOperationException>(() => turn.PrepareTurn(Fixed64.One));
        Assert.Throws<InvalidOperationException>(() => turn.BindContext(replacement));
        Assert.Throws<InvalidOperationException>(turn.CancelTurn);
        Assert.Throws<InvalidOperationException>(turn.StopTurn);
        Assert.Throws<InvalidOperationException>(() => turn.RetargetTurnDirection(Fixed64.Zero, -Vector2d.Right));
        turn.CommitTurn(Fixed64.Zero);
        Assert.False(turn.TargetReached);
        Assert.Throws<InvalidOperationException>(() => turn.CommitTurn(Fixed64.Zero));

        turn.BindContext(replacement);
        turn.Settings = TurnSettings.AngularSpeed(Fixed64.Two);
        Assert.Equal(Fixed64.Quarter, turn.PrepareTurn(Fixed64.Zero));
        replacement.Reset();
        Assert.Throws<InvalidOperationException>(() => turn.CommitTurn(Fixed64.Quarter));
        turn.AbortTurn();
        replacement.SetFrameRate(8);
        Assert.Equal(Fixed64.Quarter, turn.PrepareTurn(Fixed64.Zero));
        replacement.Simulate();
        Assert.Throws<InvalidOperationException>(() => turn.CommitTurn(Fixed64.Quarter));
        turn.AbortTurn();
        Assert.True(turn.TrySimulateTurn(Fixed64.Zero, out var angle));
        Assert.Equal(Fixed64.Quarter, angle);
        replacement.LateSimulate();
        turn.PrepareTurn(angle);
        replacement.Dispose();
        Assert.Throws<ObjectDisposedException>(() => turn.CommitTurn(angle));
        turn.AbortTurn();
        Assert.False(turn.TargetReached);
    }

    [Fact]
    public void StopLeavesTheNextRequestButCancelAndAlignedRetargetClearIt()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown);
        turn.RetargetTurnDirection(Fixed64.Zero, Vector2d.Forward);
        turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Right, Fixed64.MaxValue);
        turn.StopTurn();
        Assert.True(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        turn.RequestTurnDirection(Fixed64.Zero, Vector2d.Right);
        turn.RetargetTurnDirection(Fixed64.Zero, Vector2d.Zero);
        Assert.True(turn.TrySimulateTurn(Fixed64.Zero, out var angle));
        Assert.Equal(-Fixed64.Pi, angle);
        turn.RetargetTurnDirection(angle, Vector2d.Right);
        turn.RequestTurnDirection(angle, Vector2d.Forward);
        turn.RetargetTurnDirection(angle, -Vector2d.Right);
        Assert.True(turn.TargetReached);
        Assert.False(turn.HasPendingTurn);
        turn.RequestTurnDirection(angle, Vector2d.Forward);
        turn.CancelTurn();
        Assert.False(turn.HasPendingTurn);
    }

    [Fact]
    public void TransientAimRequiresAValidSideViewSignAndTheOriginalWorld()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.SideView);
        var left = -Vector2d.Right;
        Assert.Throws<ArgumentException>(() => turn.PrepareTurn(left, Vector2d.Forward));
        Assert.False(turn.IsTurnPrepared);
        Assert.Equal(left, turn.PrepareTurn(left, null, Vector2d.Forward));
        turn.CommitTurn(left);
        var sign = turn.PrepareTurn(left, Vector2d.Zero, Vector2d.Right);
        Assert.Equal(Vector2d.Right, sign);
        context.World.Reset();
        Assert.Throws<InvalidOperationException>(() => turn.CommitTurn(sign));
        turn.AbortTurn();
        Assert.False(turn.HasPendingTurn);
        Assert.True(turn.TargetReached);
    }

    [Fact]
    public void SideViewFlipsAgainstABlockedStepWithoutRotatingTheCollider()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.SideView);
        var right = Vector2d.Right;
        var left = -right;
        var pose = new NavigationPose2D(new Vector2d(1, 2), Fixed64.Zero);
        var motor = new NavMotor2D(context, turn.Mode, new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport));
        context.Simulate();
        turn.RequestTurnDirection(right * (Fixed64)2, left * (Fixed64)4);
        var proposedFacing = turn.PrepareTurn(right);
        var request = motor.PrepareFrameMotion(new TrekRequest2D(left, false));
        Assert.NotEqual(pose.Center, request.Target.Center);
        Assert.Equal(right, turn.TargetFacing);
        Assert.Equal(Fixed64.Zero, request.Target.RotationRadians);
        turn.CommitTurn(proposedFacing);
        motor.CommitFrameMotion(new NavigationMotionResult2D(pose, NavigationSupportStatus.NoSupport), proposedFacing);
        context.LateSimulate();

        Assert.Equal(pose.Center, motor.Pose.Center);
        Assert.Equal(left, motor.Facing);
        Assert.Equal(motor.Facing, turn.TargetFacing);
        Assert.Equal(Fixed64.Zero, turn.TargetRotationRadians);
        Assert.True(turn.TargetReached);

        // Vertical travel supplies no horizontal intent.
        context.Simulate();
        var vertical = motor.PrepareFrameMotion(new TrekRequest2D(null, false));
        Assert.Equal(pose.Center.X, vertical.Target.Center.X);
        Assert.NotEqual(pose.Center.Y, vertical.Target.Center.Y);
        Assert.False(turn.TrySimulateTurn(left, out var held));
        motor.CommitFrameMotion(new NavigationMotionResult2D(vertical.Target, NavigationSupportStatus.NoSupport));
        Assert.Equal(left, held);
        Assert.Equal(held, motor.Facing);
        context.LateSimulate();
    }

    [Fact]
    public void SideViewRetargetReplacesTheQueueAndAcceptsOnlyHorizontalFacing()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.SideView);
        var right = Vector2d.Right;
        var left = -right;
        turn.RequestTurnDirection(right, left);
        turn.RetargetTurnDirection(right, default);
        turn.RetargetTurnDirection(default, left);
        Assert.True(turn.HasPendingTurn);
        turn.RetargetTurnDirection(right, left * (Fixed64)3);
        Assert.False(turn.HasPendingTurn);
        Assert.False(turn.TargetReached);
        Assert.Equal(left, turn.PrepareTurn(right));
        Assert.Throws<ArgumentException>(() => turn.CommitTurn(Vector2d.Zero));
        Assert.Throws<ArgumentException>(() => turn.CommitTurn(Vector2d.Forward));
        Assert.True(turn.IsTurnPrepared);
        turn.CommitTurn(right);
        Assert.False(turn.TargetReached);
        turn.CanTurn = false;
        Assert.False(turn.TrySimulateTurn(right, out var held));
        Assert.Equal(right, held);
        turn.CanTurn = true;
        Assert.True(turn.TrySimulateTurn(right, out var accepted));
        Assert.Equal(left, accepted);
        turn.RetargetTurnDirection(left, left * (Fixed64)4);
        Assert.True(turn.TargetReached);
        Assert.Throws<ArgumentException>(() => turn.RequestTurnDirection(left, new Vector2d(1, 1)));
        Assert.Throws<ArgumentException>(() => turn.PrepareTurn(Vector2d.Zero));
        Assert.False(turn.IsTurnPrepared);
    }

    [Fact]
    public void AlignmentIsPureAndZeroDirectionsCannotStartOrReplaceATurn()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown);
        var right = Vector2d.Right;
        Assert.False(NavTurning2D.NeedsTurn(Fixed64.Zero, Vector2d.Zero));
        Assert.False(NavTurning2D.IsAligned(Fixed64.Zero, Vector2d.Zero));
        Assert.False(NavTurning2D.IsAligned(Vector2d.Zero, right));
        Assert.False(NavTurning2D.IsAligned(right, Vector2d.Zero));
        Assert.False(NavTurning2D.NeedsTurn(Vector2d.Zero, right));
        Assert.False(NavTurning2D.NeedsTurn(right, Vector2d.Zero));
        Assert.True(NavTurning2D.IsAligned(right * (Fixed64)4, right));
        Assert.False(NavTurning2D.IsAligned(-right, right));
        Assert.True(NavTurning2D.NeedsTurn(-right, right));
        Assert.False(NavTurning2D.NeedsTurn(right * (Fixed64)2, right));
        Assert.Throws<ArgumentException>(() => NavTurning2D.IsAligned(right, Vector2d.Forward));
        Assert.Throws<ArgumentException>(() => NavTurning2D.IsAligned(Fixed64.Zero, right, -Fixed64.One));

        var tiny = Fixed64.FromFraction(1, 100000);
        Assert.True(NavTurning2D.IsAligned(-Fixed64.Pi + tiny, -right));
        Assert.True(NavTurning2D.NeedsTurn(-Fixed64.Pi + tiny, -right, Fixed64.Zero));
        turn.RequestTurnDirection(Fixed64.Pi - tiny, -right);
        Assert.False(turn.HasPendingTurn);
        turn.RequestTurnDirection(Fixed64.Zero, right * Fixed64.Epsilon + Vector2d.Forward);
        Assert.True(turn.HasPendingTurn);
        Assert.True(NavTurning2D.IsAligned(Fixed64.TwoPi, right));
        Assert.True(turn.HasPendingTurn);
    }

    [Fact]
    public void InvalidTuningAndMismatchedOrientationsCannotSpendARequest()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        Assert.Throws<ArgumentException>(() => new NavTurning2D(context, default));
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown);
        var side = new NavTurning2D(context, NavigationMode2D.SideView);
        Assert.Throws<ArgumentException>(() => turn.Settings = TurnSettings.AngularSpeed(-Fixed64.One));
        Assert.Throws<ArgumentException>(() => side.Settings = TurnSettings.AngularSpeed(Fixed64.One));
        Assert.Throws<ArgumentException>(() => turn.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward, Fixed64.Zero));
        Assert.Throws<InvalidOperationException>(() => side.PrepareTurn(Fixed64.Zero));
        Assert.Throws<InvalidOperationException>(() => turn.PrepareTurn(Vector2d.Right));

        turn.Settings = TurnSettings.AngularSpeed(Fixed64.MaxValue);
        turn.RequestTurnDirection(Fixed64.MaxValue, Vector2d.Forward);
        Assert.Equal(Fixed64.HalfPi, turn.PrepareTurn(Fixed64.MinValue));
        Assert.Throws<InvalidOperationException>(() => turn.CommitTurn(Vector2d.Right));
        turn.CommitTurn(Fixed64.HalfPi);
        Assert.True(turn.TargetReached);
    }

    [Fact]
    public void WarmedCompleteFramesAllocateNothingAcrossFlipsAndChangingHeadings()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turret = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.AngularSpeed(Fixed64.MaxValue) };
        var sprite = new NavTurning2D(context, NavigationMode2D.SideView);
        var facing = Vector2d.Right;
        var angle = Fixed64.Zero;

        void Step()
        {
            context.Simulate();
            turret.RetargetTurnDirection(angle, -facing);
            angle = turret.PrepareTurn(angle);
            turret.CommitTurn(angle);
            sprite.RequestTurnDirection(facing, -facing);
            sprite.TrySimulateTurn(facing, out facing);
            context.LateSimulate();
        }

        for (int i = 0; i < 32; i++)
            Step();
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(Step));
        Assert.Equal(-Vector2d.Right, facing);
        Assert.Equal(-Fixed64.Pi, angle);
    }
}
