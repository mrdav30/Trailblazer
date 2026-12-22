using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Accepted turning through guided travel, host failures and reset.</content>
public sealed partial class Navigator2DTests
{
    [Fact]
    public void FailedSubmissionAbortAndBadReadNeverSpendTheActiveOrBufferedTurn()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var turn = host.Turning;
        Assert.Throws<InvalidOperationException>(() => turn.BindContext(context));
        Assert.Throws<InvalidOperationException>(() => turn.TrySimulateTurn(Fixed64.Zero, out _));
        Assert.Throws<InvalidOperationException>(() => turn.CommitTurn(Fixed64.Zero));
        Assert.Throws<InvalidOperationException>(turn.AbortTurn);
        turn.Settings = TurnSettings.Immediate;
        turn.RetargetTurnDirection(Fixed64.Zero, Vector2d.Forward);
        turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Right);
        var aim = new TrekRequest2D(null, false, Vector2d.Right);

        context.Simulate();
        host.OnSubmit = () =>
        {
            Assert.True(turn.IsTurnPrepared);
            Assert.Throws<InvalidOperationException>(turn.CancelTurn);
            Assert.Throws<InvalidOperationException>(host.AbortFrameMotion);
            throw new ApplicationException();
        };
        Assert.Throws<ApplicationException>(() => host.PrepareFrameMotion(aim));
        Assert.False(turn.IsTurnPrepared);
        host.OnSubmit = null;
        context.LateSimulate();

        context.Simulate();
        host.PrepareFrameMotion(aim);
        host.AbortFrameMotion();
        Assert.Throws<InvalidOperationException>(host.CommitFrameMotion);
        context.LateSimulate();

        context.Simulate();
        host.PrepareFrameMotion(aim);
        host.OnRead = () => throw new ApplicationException();
        Assert.Throws<ApplicationException>(host.CommitFrameMotion);
        host.OnRead = null;
        context.LateSimulate();
        Assert.False(turn.IsTurnPrepared);
        Assert.True(turn.HasPendingTurn);
        Assert.False(turn.TargetReached);

        context.Simulate();
        host.PrepareFrameMotion(Vector2d.Right);
        Assert.Equal(turn.TargetRotationRadians, host.Request.Target.RotationRadians);
        host.Accept(host.Request.Target.Center, Fixed64.Zero);
        host.CommitFrameMotion();
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        context.LateSimulate();

        context.Simulate();
        host.PrepareFrameMotion(aim);
        host.Accept(host.Pose.Center);
        host.CommitFrameMotion();
        context.LateSimulate();
        Assert.True(turn.TargetReached);
        Assert.False(turn.HasPendingTurn);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LosingTheContextOrWorldDuringSubmissionDiscardsTheTurn(bool disposeContext)
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        host.Turning.Settings = TurnSettings.Immediate;
        host.OnSubmit = disposeContext ? context.Dispose : context.World.Dispose;

        context.Simulate();
        var aim = new TrekRequest2D(null, false, Vector2d.Forward);
        Assert.Throws<InvalidOperationException>(() => host.PrepareFrameMotion(aim));
        Assert.False(host.Turning.IsTurnPrepared);
        Assert.False(host.Motor.HasPreparedMotion);
        Assert.Equal(Fixed64.Zero, host.Pose.RotationRadians);
    }

    [Fact]
    public void GuidedHeadingSurvivesStationaryRateAndExplicitFacingWinsDuringTravel()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        host.Turning.Settings = TurnSettings.Immediate;
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        var look = new TrekRequest2D(null, false, Vector2d.Forward);
        Frame(look.WithRate(TrekRate.Stationary));
        Assert.True(host.Pose.RotationRadians > Fixed64.One);
        Frame(default(TrekRequest2D).WithRate(TrekRate.Stationary));
        Assert.Equal(default, host.Pose);
        Frame(look);
        Assert.True(host.Pose.Center.X > Fixed64.Zero);
        Assert.True(host.Pose.RotationRadians > Fixed64.One);

        void Frame(TrekRequest2D input)
        {
            context.Simulate();
            host.PrepareFrameMotion(input);
            host.Accept(host.Request.Target.Center);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    [Fact]
    public void OnlyExactHostRepresentationOfTheFinalStepCompletesTheTurn()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var turn = host.Turning;
        var direct = new NavTurning2D(context, NavigationMode2D.TopDown);
        turn.Settings = direct.Settings = TurnSettings.AngularSpeed(Fixed64.One);
        turn.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
        direct.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
        Frame();
        Assert.False(turn.TargetReached);
        turn.Settings = direct.Settings = TurnSettings.Immediate;
        Frame();
        Assert.True(turn.TargetReached);
        Assert.Equal(turn.TargetRotationRadians - Fixed64.MinIncrement, host.Pose.RotationRadians);

        void Frame()
        {
            context.Simulate();
            host.PrepareFrameMotion();
            Assert.Equal(host.Request.Target.RotationRadians, direct.PrepareTurn(host.Pose.RotationRadians));
            var projected = host.Request.Target.RotationRadians - Fixed64.MinIncrement;
            host.RepresentedRotation = projected;
            host.Accept(host.Pose.Center, projected);
            direct.CommitTurn(projected, acceptedTurnProposal: true);
            host.CommitFrameMotion();
            context.LateSimulate();
            Assert.Equal(turn.TargetReached, direct.TargetReached);
        }
    }

    [Fact]
    public void AnEncodedAlignedHoldKeepsTheBodyAngleWithoutStartingACorrection()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter) { DetectClipping = true };
        var direct = new NavTurning2D(context, NavigationMode2D.TopDown);
        direct.Settings = host.Turning.Settings = TurnSettings.Immediate;
        var aim = new Vector2d(Fixed64.One, Fixed64.FromFraction(1, 10000));
        context.Simulate();
        host.PrepareFrameMotion(new TrekRequest2D(null, false, aim));
        Assert.Equal(Fixed64.Zero, host.Request.Target.RotationRadians);
        Assert.Equal(Fixed64.Zero, direct.PrepareTurn(Fixed64.Zero, aim));
        var encoded = Fixed64.MinIncrement;
        host.RepresentedRotation = encoded;
        host.Accept(host.Pose.Center, encoded);
        host.CommitFrameMotion();
        direct.CommitTurn(encoded, acceptedTurnProposal: true);
        context.LateSimulate();
        Assert.Equal(encoded, host.Pose.RotationRadians);
        Assert.True(host.Turning.TargetRotationRadians > encoded);
        Assert.Equal(host.Turning.TargetRotationRadians, direct.TargetRotationRadians);
        Assert.True(host.Turning.TargetReached);
        Assert.True(direct.TargetReached);
    }

    [Fact]
    public void ResetClearsOldTurnsAndTheNextRequestCanTurnWithMoveDisabled()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var turn = host.Turning;
        turn.Settings = TurnSettings.Immediate;
        turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Right);
        context.Reset();
        Assert.False(turn.HasPendingTurn);
        host.Motor.Handler.Move.IsEnabled = false;
        host.FaceMovement = false;
        turn.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
        context.Simulate();
        host.PrepareFrameMotion(Vector2d.Right);
        Assert.Equal(Vector2d.Zero, host.Request.Target.Center);
        Assert.True(host.Request.Target.RotationRadians > Fixed64.One);
        host.Accept(host.Request.Target.Center);
        host.CommitFrameMotion();
        context.LateSimulate();
        Assert.True(turn.TargetReached);
        Assert.False(turn.HasPendingTurn);
        Assert.False(host.FaceMovement);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void CollisionTurnUsesTheMotorlessHostsAcceptedPushAfterVetoAndRestore(bool memoryPack)
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Turning);
        var turn = host.Turning;
        Assert.Equal(Fixed64.Quarter, turn.CollisionRadius);
        turn.Settings = TurnSettings.Immediate;
        turn.CanTurn = false;
        turn.CanTurnOnCollision = () => false;
        Frame(Vector2d.Forward * Fixed64.Quarter);
        host.NotifyCollision();
        Frame(Vector2d.Right);
        turn.CanTurn = true;
        Frame(Vector2d.Right);
        Assert.False(turn.HasPendingTurn);
        var record = SerializationUtility.SerializeRecord(host, memoryPack);
        turn.CancelTurn();
        turn.CanTurnOnCollision = () => true;
        SerializationUtility.PopulateRecord(host, record, memoryPack);
        Frame(Vector2d.Right);
        Assert.True(turn.HasPendingTurn);
        Frame(Vector2d.Right);
        Assert.Equal(Fixed64.HalfPi, host.Pose.RotationRadians);

        void Frame(Vector2d center)
        {
            context.Simulate();
            host.PrepareFrameMotion();
            Assert.Throws<InvalidOperationException>(host.NotifyCollision);
            host.Accept(center);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Motor)]
    public void CollisionReportExposesNoGoalUntilTheBufferedFrame(NavigatorModules modules)
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter, modules: modules);
        bool installed = modules == NavigatorModules.Turning;
        if (installed)
            host.Turning.Settings = TurnSettings.Immediate;
        host.NotifyCollision(Vector2d.Forward);

        Frame();
        Assert.Null(host.SubmittedTurnGoal);
        Assert.Equal(Fixed64.Zero, host.Pose.RotationRadians);
        Frame();
        Assert.Equal(installed ? Fixed64.HalfPi : (Fixed64?)null, host.SubmittedTurnGoal);
        Assert.Equal(installed ? Fixed64.HalfPi : Fixed64.Zero, host.Pose.RotationRadians);

        void Frame()
        {
            context.Simulate();
            host.PrepareFrameMotion();
            host.Accept(host.Request.Target.Center);
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    [Fact]
    public void CollisionTurnRejectsStaleVetoAndOmittedTurningIgnoresReports()
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter);
        using var omitted = new Host(context, default, Fixed64.Quarter, alternateId: true, modules: NavigatorModules.Motor);
        omitted.NotifyCollision();
        omitted.NotifyCollision(Vector2d.Forward);
        host.Turning.Settings = TurnSettings.Immediate;
        host.NotifyCollision(Vector2d.Forward);
        host.Turning.CanTurnOnCollision = () =>
        {
            Assert.Throws<InvalidOperationException>(host.AbortFrameMotion);
            context.Reset();
            return true;
        };
        context.Simulate();
        Assert.Throws<InvalidOperationException>(() => host.PrepareFrameMotion());
        Assert.False(host.Turning.IsTurnPrepared);
        Assert.False(host.HasPreparedFrame);
        Assert.False(host.Turning.HasPendingTurn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollisionTurnDetectsPhysicalDeflectionButIgnoresRoundTripConversion(bool deflect)
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter) { DetectClipping = true, FaceMovement = false };
        host.Turning.Settings = TurnSettings.Immediate;
        int checks = 0;
        host.Turning.CanTurnOnCollision = () => { checks++; return true; };
        context.Simulate();
        host.PrepareFrameMotion(Vector2d.Forward);
        host.RepresentedRotation = Fixed64.MinIncrement;
        host.Accept(host.Request.Target.Center, deflect ? Fixed64.Quarter : Fixed64.MinIncrement);
        host.CommitFrameMotion();
        context.LateSimulate();
        context.Simulate();
        host.PrepareFrameMotion();
        host.Accept(host.Request.Target.Center);
        host.CommitFrameMotion();
        context.LateSimulate();
        Assert.Equal(deflect ? 1 : 0, checks);
        Assert.Equal(deflect, host.Turning.HasPendingTurn);
    }
}
