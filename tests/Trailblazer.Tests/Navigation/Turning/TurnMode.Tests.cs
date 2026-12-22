using System;
using FixedMathSharp;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public class TurnModeTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(8L << 32)] // Half the remaining angle per step at 16 Hz.
    public void PlanarFinalBitWaitsForAnEnabledAcceptedStepBeforeTheSuccessor(long rawRate)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.Immediate };
        var close = Fixed64.HalfPi - Fixed64.FromRaw(1);
        turn.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
        turn.PrepareTurn(Fixed64.Zero);
        turn.CommitTurn(close);
        turn.RequestTurnDirection(close, Vector2d.Right, Fixed64.Pi * 16);
        turn.Settings = TurnSettings.Interpolated(Fixed64.FromRaw(rawRate));
        bool enabled = rawRate >= 16;
        Assert.Equal(enabled ? Fixed64.HalfPi : close, turn.PrepareTurn(close));
        turn.CommitTurn(close);
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        turn.TrySimulateTurn(close, out var next);
        Assert.Equal(enabled, turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        turn.TrySimulateTurn(next, out next);
        Assert.Equal(enabled ? Fixed64.Zero : close, next);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(8L << 32)]
    public void SpatialFinalBitWaitsForAnEnabledAcceptedStepBeforeTheSuccessor(long rawRate)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var turn = new NavTurning(context, Fixed64.One) { Settings = TurnSettings.Immediate };
        var close = new FixedQuaternion(default, Fixed64.FromRaw(1), default, Fixed64.One);
        var forward = close.Rotate(Vector3d.Forward);
        turn.RequestTurnDirection(Vector3d.Right, Vector3d.Forward);
        turn.PrepareTurn(default, default, Vector3d.Right, FixedQuaternion.FromDirection(Vector3d.Right));
        turn.CommitTurn(close);
        turn.RequestTurnDirection(forward, Vector3d.Left, Fixed64.One);
        turn.Settings = TurnSettings.Interpolated(Fixed64.FromRaw(rawRate));
        bool enabled = rawRate >= 16;
        Assert.Equal(enabled ? FixedQuaternion.Identity : close, turn.PrepareTurn(default, default, forward, close));
        turn.CommitTurn(close);
        Assert.False(turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        turn.TrySimulateTurn(default, default, forward, close, out var next);
        Assert.Equal(enabled, turn.TargetReached);
        Assert.True(turn.HasPendingTurn);
        turn.TrySimulateTurn(default, default, next.Rotate(Vector3d.Forward), next, out next);
        Assert.Equal(enabled ? FixedQuaternion.FromDirection(Vector3d.Left) : close, next);
    }

    [Fact]
    public void SmallRepresentableFractionAdvancesWithoutSnappingADistantGoal()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.One);
        var heading = Vector3d.Forward;
        turn.RequestTurnDirection(heading, Vector3d.Right, Fixed64.FromFraction(1, 10000));
        var next = turn.PrepareTurn(default, default, heading, FixedQuaternion.Identity);
        turn.CommitTurn(next);
        Assert.True(next.Rotate(heading).X > Fixed64.Zero);
        Assert.False(turn.TargetReached);
    }

    [Fact]
    public void HalfTurnTieIsIndependentOfModeAndQuaternionSign()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        foreach (var settings in new[] { TurnSettings.Interpolated((Fixed64)8), TurnSettings.AngularSpeed(Fixed64.HalfPi * 16) })
        {
            var turn = new NavTurning(context, Fixed64.One) { Settings = settings };
            foreach (var sign in new[] { Fixed64.One, -Fixed64.One })
            {
                var rotation = new FixedQuaternion(Fixed64.Zero, sign, Fixed64.Zero, Fixed64.Zero);
                turn.RetargetTurnDirection(Vector3d.Backward, Vector3d.Forward);
                turn.TrySimulateTurn(default, default, Vector3d.Backward, rotation, out var result);
                Assert.True(NavTurning.IsAligned(result.Rotate(Vector3d.Forward), Vector3d.Right));
            }
        }
    }

    [Fact]
    public void NearMissDoesNotConsumeAnAngularTurnForEitherQuaternionSign()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        foreach (var negate in new[] { false, true })
        {
            var turn = new NavTurning(context, Fixed64.One)
            {
                Settings = TurnSettings.AngularSpeed((Fixed64.HalfPi - Fixed64.FromRaw(5000)) * 16)
            };
            turn.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);
            var next = turn.PrepareTurn(default, default, Vector3d.Forward, FixedQuaternion.Identity);
            turn.CommitTurn(negate ? -next : next);
            Assert.False(turn.TargetReached);
            var final = turn.PrepareTurn(default, default, next.Rotate(Vector3d.Forward), next);
            Assert.Equal(turn.TargetRotation, final);
            turn.CommitTurn(next);
            Assert.False(turn.TargetReached);
            turn.PrepareTurn(default, default, next.Rotate(Vector3d.Forward), next);
            turn.CommitTurn(-final);
            Assert.True(turn.TargetReached);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    public void ZeroAndUnrepresentableStepsHoldTheExactPose(int rawRate)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var rate = Fixed64.FromRaw(rawRate);
        foreach (var settings in new[] { TurnSettings.AngularSpeed(rate), TurnSettings.Interpolated(rate) })
        {
            var turn = new NavTurning(context, Fixed64.One) { Settings = settings };
            var pose = FixedQuaternion.Identity;
            turn.RequestTurnDirection(Vector3d.Forward, new Vector3d(1, 0, 1));
            Assert.True(turn.TrySimulateTurn(default, default, Vector3d.Forward, pose, out var next));
            Assert.Equal(pose, next);
            Assert.False(turn.TargetReached);
            var planar = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = settings };
            planar.RequestTurnDirection(Fixed64.Zero, new Vector2d(4, 1));
            planar.TrySimulateTurn(Fixed64.Zero, out var angle);
            Assert.Equal(settings.Mode == TurnMode.AngularSpeed ? rate * context.DeltaTime : Fixed64.Zero, angle);
            Assert.False(planar.TargetReached);
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(60)]
    public void QuarterTurnHasTheSamePhysicalSpeedAndDuration(int hz)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(hz);
        var settings = TurnSettings.AngularSpeed(Fixed64.HalfPi);
        var planar = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = settings };
        var spatial = new NavTurning(context, Fixed64.One) { Settings = settings };
        var pose = FixedQuaternion.Identity;
        var angle = Fixed64.Zero;
        planar.RequestTurnDirection(angle, Vector2d.Forward);
        spatial.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);
        for (int frame = 1; frame <= hz; frame++)
        {
            context.Simulate();
            Assert.True(planar.TrySimulateTurn(angle, out angle));
            Assert.True(spatial.TrySimulateTurn(default, default, pose.Rotate(Vector3d.Forward), pose, out pose));
            var expected = Fixed64.HalfPi * frame / hz;
            var tolerance = Fixed64.FromFraction(1, 1000000);
            Assert.True(FixedMath.Abs(angle - expected) <= tolerance);
            // Measure the small error directly. Subtracting large angles would
            // also measure Atan2 approximation error far from zero.
            var reference = FixedQuaternion.FromAxisAngle(Vector3d.Up, expected);
            Assert.True(FixedMath.DegToRad(FixedQuaternion.Angle(reference, pose)) <= tolerance);
            context.LateSimulate();
        }

        // Rounding the fixed timestep can leave a final representable remainder.
        context.Simulate();
        if (!planar.TargetReached)
            planar.TrySimulateTurn(angle, out angle);
        if (!spatial.TargetReached)
            spatial.TrySimulateTurn(default, default, pose.Rotate(Vector3d.Forward), pose, out pose);
        context.LateSimulate();
        Assert.Equal(Fixed64.HalfPi, angle);
        Assert.Equal(spatial.TargetRotation, pose);
        Assert.True(planar.TargetReached);
        Assert.True(spatial.TargetReached);
    }

    [Fact]
    public void LiveSettingsChangeTheNextProposalAndKeepOverridesLocal()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var planar = new NavTurning2D(context, NavigationMode2D.TopDown);
        var spatial = new NavTurning(context, Fixed64.One);
        Assert.Equal(TurnSettings.AngularSpeed(Fixed64.Zero), planar.Settings);
        Assert.Equal(TurnSettings.Interpolated(Fixed64.One / 8), spatial.Settings);
        var rotation = FixedQuaternion.Identity;
        planar.Settings = spatial.Settings = TurnSettings.Interpolated(Fixed64.Two);
        planar.RetargetTurnDirection(Fixed64.Zero, -Vector2d.Right);
        spatial.RetargetTurnDirection(Vector3d.Forward, Vector3d.Right);
        planar.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward, Fixed64.One);
        spatial.RequestTurnDirection(Vector3d.Forward, Vector3d.Left, Fixed64.Half);
        var angle = planar.PrepareTurn(Fixed64.Zero);
        var next = spatial.PrepareTurn(default, default, Vector3d.Forward, rotation);
        Assert.Equal(-Fixed64.HalfPi, angle);
        Assert.Equal(FixedQuaternion.Slerp(rotation, spatial.TargetRotation, Fixed64.Half), next);
        spatial.Settings = planar.Settings = TurnSettings.Immediate;
        planar.CommitTurn(angle);
        spatial.CommitTurn(next);
        Assert.False(planar.TargetReached);
        Assert.False(spatial.TargetReached);
        Assert.Equal(-Fixed64.Pi, planar.PrepareTurn(angle));
        Assert.Equal(spatial.TargetRotation, spatial.PrepareTurn(default, default, next.Rotate(Vector3d.Forward), next));
        planar.CommitTurn(angle);
        spatial.CommitTurn(next);
        Assert.False(planar.TargetReached);
        Assert.False(spatial.TargetReached);
        Assert.True(planar.HasPendingTurn);
        Assert.True(spatial.HasPendingTurn);
        planar.TrySimulateTurn(angle, out angle);
        spatial.TrySimulateTurn(default, default, next.Rotate(Vector3d.Forward), next, out rotation);
        Assert.True(planar.TargetReached);
        Assert.True(spatial.TargetReached);
        planar.TrySimulateTurn(angle, out angle);
        spatial.TrySimulateTurn(default, default, rotation.Rotate(Vector3d.Forward), rotation, out rotation);
        Assert.Equal(Fixed64.Pi - Fixed64.Quarter, angle);
        Assert.False(spatial.TargetReached);
    }

    [Fact]
    public void InterpolationRoundsToTheTargetAcrossTheSeamButOnlyOnAcceptance()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(2);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown)
        {
            Settings = TurnSettings.Interpolated(Fixed64.One)
        };
        var start = Fixed64.Pi - Fixed64.Half;
        turn.RequestTurnDirection(start, -Vector2d.Right);
        var angle = turn.PrepareTurn(start);
        Assert.Equal(Fixed64.Pi - Fixed64.Quarter, angle);
        var close = Fixed64.Pi - Fixed64.FromRaw(128);
        turn.CommitTurn(close);
        Assert.Equal(-Fixed64.Pi, turn.PrepareTurn(close));
        turn.CommitTurn(close);
        Assert.False(turn.TargetReached);
        turn.TrySimulateTurn(close, out var end);
        Assert.Equal(-Fixed64.Pi, end);
        Assert.True(turn.TargetReached);
    }

    [Fact]
    public void RatesValidateAtTheBoundaryAndLargeRatesCannotOvershoot()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(1);
        var planar = new NavTurning2D(context, NavigationMode2D.TopDown);
        var spatial = new NavTurning(context, Fixed64.One);
        Assert.Throws<ArgumentException>(() => TurnSettings.Interpolated(-Fixed64.One));
        Assert.Throws<ArgumentException>(() => spatial.RequestTurnDirection(Vector3d.Forward, Vector3d.Right, Fixed64.Zero));
        Assert.Throws<ArgumentException>(() => spatial.RetargetTurnDirection(Vector3d.Forward, Vector3d.Right, -Fixed64.One));
        foreach (var settings in new[] { TurnSettings.Interpolated(Fixed64.MaxValue), TurnSettings.AngularSpeed(Fixed64.MaxValue) })
        {
            planar.Settings = spatial.Settings = settings;
            planar.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);
            spatial.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);
            planar.TrySimulateTurn(Fixed64.Zero, out var angle);
            spatial.TrySimulateTurn(default, default, Vector3d.Forward, FixedQuaternion.Identity, out var rotation);
            Assert.Equal(Fixed64.HalfPi, angle);
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Right), rotation);
            Assert.True(planar.TargetReached);
            Assert.True(spatial.TargetReached);
        }
    }

    [Fact]
    public void AngularSpeedCrossesTheSeamAndRemovesRollAlongTheShortestArc()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        var turn = new NavTurning(context, Fixed64.One) { Settings = TurnSettings.AngularSpeed(Fixed64.HalfPi) };
        var pose = FixedQuaternion.AngleAxis((Fixed64)150, Vector3d.Up);
        var target = FixedQuaternion.AngleAxis((Fixed64)(-150), Vector3d.Up);
        turn.RequestTurnDirection(pose.Rotate(Vector3d.Forward), target.Rotate(Vector3d.Forward));
        turn.TrySimulateTurn(default, default, pose.Rotate(Vector3d.Forward), pose, out var next);
        Assert.True(FixedQuaternion.Angle(next, FixedQuaternion.AngleAxis(Fixed64.FromFraction(345, 2), Vector3d.Up))
            < Fixed64.FromFraction(1, 1000));

        turn.RetargetTurnDirection(Vector3d.Forward, Vector3d.Up);
        var rolled = new FixedQuaternion(Fixed64.Zero, Fixed64.Zero, Fixed64.One, Fixed64.Zero);
        var proposal = turn.PrepareTurn(default, default, Vector3d.Forward, rolled);
        turn.AbortTurn();
        Assert.Equal(proposal, turn.PrepareTurn(default, default, Vector3d.Forward, -rolled));
        Assert.True(FixedQuaternion.Angle(proposal, turn.TargetRotation) < (Fixed64)180);
        turn.CommitTurn(proposal);
    }

    [Fact]
    public void HoldingAnExternallyReachedOrientationRetiresItsRequestForEitherSign()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.One) { Settings = TurnSettings.Interpolated(Fixed64.Zero) };
        turn.RequestTurnDirection(Vector3d.Right, Vector3d.Forward);
        var pose = -FixedQuaternion.Identity;
        Assert.Equal(pose, turn.PrepareTurn(default, default, Vector3d.Forward, pose));
        turn.CommitTurn(pose);
        Assert.True(turn.TargetReached);
    }
}
