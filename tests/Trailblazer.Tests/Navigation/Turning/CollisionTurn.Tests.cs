using System;
using FixedMathSharp;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public sealed class CollisionTurnTests
{
    [Fact]
    public void SpatialCollisionThresholdDistinguishesOneRawBit()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(64);
        var turn = new NavTurning(context, Fixed64.One);
        Assert.Equal(Fixed64.One, turn.CollisionRadius);
        var threshold = Fixed64.One / 128;
        int checks = 0;
        turn.CanTurnOnCollision = () => { checks++; return true; };
        turn.NotifyCollision();
        Evaluate(threshold - Fixed64.FromRaw(1));
        Assert.Equal(0, checks);
        Assert.False(turn.HasPendingTurn);
        Evaluate(threshold);
        Assert.Equal(1, checks);
        Assert.True(turn.HasPendingTurn);

        void Evaluate(Fixed64 distance) => Assert.False(turn.TrySimulateTurn(
            Vector3d.Right * distance, default, Vector3d.Forward, FixedQuaternion.Identity, out _));
    }

    [Theory]
    [InlineData(-3, 3, 0)]
    [InlineData(-3, 4, 1)]
    public void DiagonalPushUsesTheExactCombinedDistance(int x, int y, int expectedChecks)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(32);
        // Five raw units. Rounding the individual squares would lose the entire push.
        var radius = Fixed64.FromRaw(320);
        var planar = new NavTurning2D(context, NavigationMode2D.TopDown, radius) { Settings = TurnSettings.Immediate };
        var spatial = new NavTurning(context, radius) { Settings = TurnSettings.Immediate };
        int checks = 0;
        planar.CanTurnOnCollision = spatial.CanTurnOnCollision = () => { checks++; return false; };

        planar.NotifyCollision(new Vector2d(Fixed64.FromRaw(x), Fixed64.FromRaw(y)));
        Assert.False(planar.TrySimulateTurn(Fixed64.Zero, out _));
        Assert.Equal(expectedChecks, checks);

        checks = 0;
        spatial.NotifyCollision(new Vector3d(Fixed64.FromRaw(x), default, Fixed64.FromRaw(y)));
        Assert.False(spatial.TrySimulateTurn(default, default, Vector3d.Forward, FixedQuaternion.Identity, out _));
        Assert.Equal(expectedChecks, checks);
    }

    [Fact]
    public void SpatialVetoRechecksAllThreeAxesAndTheLiveFrameRate()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(32);
        var turn = new NavTurning(context, Fixed64.FromRaw(448));
        int calls = 0;
        turn.CanTurnOnCollision = () => ++calls == 2;
        // The three components reach exactly seven raw units together.
        turn.NotifyCollision(new Vector3d(Fixed64.FromRaw(-2), Fixed64.FromRaw(-3), Fixed64.FromRaw(-6)));
        Step();
        Assert.Equal(1, calls);
        Assert.False(turn.HasPendingTurn);
        context.SetFrameRate(16);
        Step();
        Assert.Equal(1, calls);
        context.SetFrameRate(32);
        Step();
        Assert.Equal(2, calls);
        Assert.True(turn.HasPendingTurn);

        void Step() => Assert.False(turn.TrySimulateTurn(default, default, Vector3d.Forward,
            FixedQuaternion.Identity, out _));
    }

    [Fact]
    public void PlanarCollisionReadsTheLiveThresholdAndOnlyCommitConsumesIt()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(32);
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown, Fixed64.One)
        {
            Settings = TurnSettings.Immediate
        };
        int calls = 0;
        turn.CanTurnOnCollision = () => { calls++; return true; };
        Assert.NotNull(turn.CanTurnOnCollision);
        var minimum = Fixed64.One / 128;
        turn.NotifyCollision(Vector2d.Forward * minimum);
        Assert.False(turn.TrySimulateTurn(Fixed64.Zero, out _));
        Assert.Equal(0, calls);
        context.SetFrameRate(64);
        Assert.Equal(Fixed64.Zero, turn.Simulate(Fixed64.Zero));
        Assert.Throws<InvalidOperationException>(() => turn.NotifyCollision(-Vector2d.Right));
        turn.AbortTurn();
        Assert.Equal(1, calls);
        Assert.False(turn.HasPendingTurn);
        Assert.False(turn.TrySimulateTurn(Fixed64.Zero, out _));
        Assert.Equal(2, calls);
        Assert.True(turn.HasPendingTurn);
        Assert.True(turn.TrySimulateTurn(Fixed64.Zero, out var applied));
        Assert.Equal(Fixed64.HalfPi, applied);

        turn.NotifyCollision(Vector2d.Forward);
        Assert.False(turn.TrySimulateTurn(applied, out _));
        Assert.False(turn.HasPendingTurn);
        turn.NotifyCollision(Vector2d.Right * (minimum - Fixed64.FromRaw(1)));
        Assert.False(turn.TrySimulateTurn(applied, out _));
        Assert.Equal(3, calls);
    }

    [Fact]
    public void CollisionTurnWaitsAtZeroRateAndForNonzeroStandaloneSnapshots()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning(context, Fixed64.Zero) { Settings = TurnSettings.AngularSpeed(default) };
        turn.NotifyCollision();
        Assert.False(turn.TrySimulateTurn(Vector3d.Right, default, Vector3d.Forward, FixedQuaternion.Identity, out _));
        Assert.False(turn.HasPendingTurn);
        turn.Settings = TurnSettings.Immediate;
        Assert.False(turn.TrySimulateTurn(default, default, Vector3d.Forward, FixedQuaternion.Identity, out _));
        Assert.False(turn.HasPendingTurn);
        Assert.False(turn.TrySimulateTurn(Vector3d.Right, default, Vector3d.Forward, FixedQuaternion.Identity, out _));
        Assert.True(turn.HasPendingTurn);
    }

    [Fact]
    public void SideViewOnlyAdmitsHorizontalTravelAndCoalescesRepeatedReports()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.SideView, Fixed64.One);
        int checks = 0;
        turn.CanTurnOnCollision = () => { checks++; return true; };
        var right = Vector2d.Right;
        turn.NotifyCollision(right);
        Assert.False(turn.TrySimulateTurn(right, out _));
        Assert.False(turn.HasPendingTurn);
        Assert.Equal(1, checks);
        checks = 0;
        turn.NotifyCollision(-Vector2d.Forward);
        turn.NotifyCollision(new Vector2d(-Fixed64.FromRaw(1), (Fixed64)100));
        Assert.False(turn.TrySimulateTurn(right, out _));
        Assert.Equal(0, checks);
        turn.NotifyCollision(right);
        turn.NotifyCollision(-right);
        turn.NotifyCollision(-right);
        turn.CanTurn = false;
        Assert.False(turn.TrySimulateTurn(right, out _));
        Assert.Equal(0, checks);
        turn.CanTurn = true;
        Assert.False(turn.TrySimulateTurn(right, out var held));
        Assert.Equal(right, held);
        Assert.True(turn.HasPendingTurn);
        Assert.True(turn.TrySimulateTurn(held, out var flipped));
        Assert.Equal(-right, flipped);
        Assert.False(turn.TrySimulateTurn(flipped, out _));
        Assert.Equal(1, checks);
    }

    [Fact]
    public void ExplicitAimEvenWhenAlreadyAlignedSupersedesDeferredTravelOnlyOnCommit()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.SideView);
        var right = Vector2d.Right;
        turn.NotifyCollision(-right);
        Assert.Equal(right, turn.Simulate(right, right));
        turn.AbortTurn();
        Assert.False(turn.TrySimulateTurn(right, out _));
        Assert.True(turn.HasPendingTurn);
        turn.CancelTurn();

        turn.NotifyCollision(-right);
        turn.LateSimulate(turn.Simulate(right, right));
        Assert.False(turn.TrySimulateTurn(right, out _));
        Assert.False(turn.HasPendingTurn);
        turn.NotifyCollision(-right);
        turn.RetargetTurnDirection(right, right);
        Assert.False(turn.TrySimulateTurn(right, out _));
        Assert.False(turn.HasPendingTurn);
    }

    [Fact]
    public void VoluntaryTravelTakesTheFreeSlotBeforeTheCollisionInBothDimensions()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var planar = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.Immediate };
        var spatial = new NavTurning(context, Fixed64.One) { Settings = TurnSettings.Immediate };
        planar.NotifyCollision(-Vector2d.Right);
        spatial.NotifyCollision(Vector3d.Left);
        var angle = planar.Simulate(Fixed64.Zero, null, Vector2d.Forward);
        var orientation = spatial.Simulate(default, default, Vector3d.Forward,
            FixedQuaternion.Identity, null, Vector3d.Right);
        planar.LateSimulate(angle);
        spatial.LateSimulate(orientation);
        Assert.Equal(Fixed64.HalfPi, angle);
        Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Right), orientation);
        Assert.False(planar.HasPendingTurn);
        Assert.False(spatial.HasPendingTurn);
        Assert.False(planar.TrySimulateTurn(angle, out _));
        Assert.False(spatial.TrySimulateTurn(default, default, Vector3d.Right, orientation, out _));
        Assert.True(planar.HasPendingTurn);
        Assert.True(spatial.HasPendingTurn);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NearAlignedAimSpendsTheReportButRetriesAHostDeflection(bool deflect)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.Immediate };
        turn.NotifyCollision(-Vector2d.Forward);
        var near = Fixed64.FromFraction(1, 10000);
        Assert.Equal(near, turn.Simulate(near, Vector2d.Right));
        turn.LateSimulate(deflect ? Fixed64.Quarter : near);
        Assert.Equal(!deflect, turn.TargetReached);
        Assert.Equal(deflect, turn.TrySimulateTurn(deflect ? Fixed64.Quarter : near, out _));
        Assert.False(turn.HasPendingTurn);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("cancel")]
    [InlineData("request")]
    [InlineData("retarget")]
    [InlineData("reset")]
    [InlineData("throw")]
    public void PlanarPredicateRechecksStateAndDoesNotAllowNestedSteps(string action)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var turn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.Immediate };
        turn.NotifyCollision(Vector2d.Forward);
        turn.CanTurnOnCollision = () =>
        {
            Assert.Throws<InvalidOperationException>(() => turn.Simulate(Fixed64.Zero));
            Assert.Throws<InvalidOperationException>(turn.AbortTurn);
            Assert.Throws<InvalidOperationException>(() => turn.NotifyCollision(Vector2d.Right));
            switch (action)
            {
                case "cancel": turn.CancelTurn(); break;
                case "pause": turn.CanTurn = false; break;
                case "request": turn.RequestTurnDirection(Fixed64.Zero, -Vector2d.Right); break;
                case "retarget": turn.RetargetTurnDirection(Fixed64.Zero, -Vector2d.Right); break;
                case "reset": context.Reset(); break;
                case "throw": throw new InvalidOperationException();
            }
            return true;
        };
        if (action is "reset" or "throw")
            Assert.Throws<InvalidOperationException>(() => turn.Simulate(Fixed64.Zero));
        else
            Assert.False(turn.TrySimulateTurn(Fixed64.Zero, out _));
        Assert.False(turn.IsTurnPrepared);
        turn.CanTurnOnCollision = null;
        turn.CanTurn = true;
        if (action is "request" or "retarget")
        {
            Assert.True(turn.TrySimulateTurn(Fixed64.Zero, out var applied));
            Assert.Equal(-Fixed64.Pi, applied);
        }
        else
        {
            Assert.False(turn.TrySimulateTurn(Fixed64.Zero, out _));
            Assert.Equal(action != "cancel", turn.HasPendingTurn);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void VetoedDisplacementsSurviveRestoreAndIgnoreUnrelatedMotion(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var top = NavigationMode2D.TopDown;
        var planar = new NavTurning2D(context, top) { Settings = TurnSettings.Immediate, CanTurnOnCollision = () => false };
        var spatial = new NavTurning(context, Fixed64.One) { Settings = TurnSettings.Immediate, CanTurnOnCollision = () => false };
        planar.NotifyCollision(Vector2d.Forward);
        spatial.NotifyCollision(Vector3d.Right);
        spatial.NotifyCollision(Vector3d.Zero);
        var pose = FixedQuaternion.Identity;
        Assert.False(planar.TrySimulateTurn(Fixed64.Zero, out _));
        Assert.False(spatial.TrySimulateTurn(default, default, Vector3d.Forward, pose, out _));
        var a = SerializationUtility.SerializeRecord(planar, memoryPack);
        var b = SerializationUtility.SerializeRecord(spatial, memoryPack);
        int checks = 0;
        bool Allow() { checks++; return true; }
        var restoredPlanar = new NavTurning2D(context, top) { CanTurnOnCollision = Allow };
        var restoredSpatial = new NavTurning(context, Fixed64.One) { CanTurnOnCollision = Allow };
        SerializationUtility.PopulateRecord(restoredPlanar, a, memoryPack);
        SerializationUtility.PopulateRecord(restoredSpatial, b, memoryPack);
        planar.CanTurnOnCollision = spatial.CanTurnOnCollision = null;
        foreach (var turn in new[] { planar, restoredPlanar })
        {
            Assert.False(turn.TrySimulateTurn(Fixed64.Zero, out _));
            Assert.True(turn.TrySimulateTurn(Fixed64.Zero, out var applied));
            Assert.Equal(Fixed64.HalfPi, applied);
        }
        foreach (var turn in new[] { spatial, restoredSpatial })
        {
            Assert.False(turn.TrySimulateTurn(Vector3d.Left, default, Vector3d.Forward, pose, out _));
            Assert.True(turn.TrySimulateTurn(default, default, Vector3d.Forward, pose, out var applied));
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Right), applied);
        }
        Assert.Equal(2, checks);
    }

    [Fact]
    public void InvalidCollisionEvidenceCannotReplaceLiveTurns()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        Assert.Throws<ArgumentException>(() => new NavTurning(context, -Fixed64.One));
        Assert.Throws<ArgumentException>(() => new NavTurning2D(context, NavigationMode2D.SideView, -Fixed64.One));
        var side = new NavTurning2D(context, NavigationMode2D.SideView);
        var spatial = new NavTurning(context, Fixed64.One);
        var a = SerializationUtility.SerializeRecord(side, false);
        var b = SerializationUtility.SerializeRecord(spatial, false);
        side.RequestTurnDirection(Vector2d.Right, -Vector2d.Right);
        spatial.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(side,
            SerializationUtility.SetPayloadValue(a, false, Vector2d.Forward, "CollisionTravel"), false));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(spatial,
            SerializationUtility.SetPayloadValue(b, false, Vector3d.Right, "CollisionTravel"), false));
        Assert.True(side.HasPendingTurn);
        Assert.True(spatial.HasPendingTurn);
    }
}
