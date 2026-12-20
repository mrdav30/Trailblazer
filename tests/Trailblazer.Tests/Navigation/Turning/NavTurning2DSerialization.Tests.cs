using System;
using FixedMathSharp;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public class NavTurning2DSerializationTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void PausedTopDownTurnResumesAtItsOwnRateBeforeTheFasterSuccessor(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var source = new NavTurning2D(context, NavigationMode2D.TopDown)
        {
            Settings = TurnSettings.Interpolated(Fixed64.One)
        };
        source.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward, (Fixed64)8);
        Assert.True(source.TrySimulateTurn(Fixed64.Zero, out var rotation));
        Assert.Equal(Fixed64.Half, rotation);
        source.RequestTurnDirection(rotation, -Vector2d.Right, (Fixed64)64);
        source.CanTurn = false;
        object saved = SerializationUtility.SerializeRecord(source, memoryPack);
        var restored = new NavTurning2D(context, NavigationMode2D.TopDown);
        SerializationUtility.PopulateRecord(restored, saved, memoryPack);

        Assert.Equal(TurnSettings.Interpolated(Fixed64.One), restored.Settings);
        Assert.False(restored.CanTurn);
        Assert.False(restored.TrySimulateTurn(rotation, out _));
        Assert.False(restored.TargetReached);
        Assert.True(restored.HasPendingTurn);
        Assert.Equal(Fixed64.HalfPi, restored.TargetRotationRadians);

        source.CanTurn = restored.CanTurn = true;
        foreach (var expected in new[] { Fixed64.One, Fixed64.One + Fixed64.Half, Fixed64.HalfPi, -Fixed64.Pi })
        {
            context.Simulate();
            Assert.True(source.TrySimulateTurn(rotation, out var uninterrupted));
            Assert.True(restored.TrySimulateTurn(rotation, out var replay));
            Assert.Equal(expected, uninterrupted);
            Assert.Equal(uninterrupted, replay);
            Assert.Equal(source.TargetReached, restored.TargetReached);
            Assert.Equal(expected != -Fixed64.Pi, restored.HasPendingTurn);
            rotation = replay;
            context.LateSimulate();
        }
        Assert.True(restored.TargetReached);
        Assert.False(restored.TrySimulateTurn(rotation, out _));

        // The two angular speed overrides are spent. A fresh request must
        // follow the saved interpolation setting again.
        restored.RequestTurnDirection(rotation, -Vector2d.Forward);
        Assert.True(restored.TrySimulateTurn(rotation, out var next));
        Assert.Equal(rotation + Fixed64.HalfPi * context.DeltaTime, next);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RejectedFlipRetriesAfterRestore(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var source = new NavTurning2D(context, NavigationMode2D.SideView);
        var right = Vector2d.Right;
        source.RequestTurnDirection(right, -right);
        Assert.Equal(-right, source.PrepareTurn(right));
        source.CommitTurn(right);
        object saved = SerializationUtility.SerializeRecord(source, memoryPack);
        var restored = new NavTurning2D(context, NavigationMode2D.SideView) { CanTurn = false };
        restored.RequestTurnDirection(-right, right);
        SerializationUtility.PopulateRecord(restored, saved, memoryPack);

        foreach (var turn in new[] { source, restored })
        {
            Assert.False(turn.TargetReached);
            Assert.Equal(-right, turn.TargetFacing);
            Assert.True(turn.TrySimulateTurn(right, out var first));
            Assert.Equal(-right, first);
            Assert.False(turn.HasPendingTurn);
            Assert.True(turn.TargetReached);
            Assert.False(turn.TrySimulateTurn(first, out _));
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RecordsCannotCrossDimensionsOrReplaceAPreparedTurn(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var spatial = new NavTurning(context, Fixed64.One);
        var planar = new NavTurning2D(context, NavigationMode2D.SideView);
        var spatialSave = SerializationUtility.SerializeRecord(spatial, memoryPack);
        var planarSave = SerializationUtility.SerializeRecord(planar, memoryPack);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(spatial, planarSave, memoryPack));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(planar, spatialSave, memoryPack));

        planar.RequestTurnDirection(Vector2d.Right, -Vector2d.Right);
        var proposed = planar.PrepareTurn(Vector2d.Right);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.SerializeRecord(planar, memoryPack));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(planar, planarSave, memoryPack));
        planar.CommitTurn(proposed);
        Assert.Equal(-Vector2d.Right, planar.TargetFacing);
        Assert.True(planar.TargetReached);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void InvalidRecordsCannotMutateLiveIntentOrTuning(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var topDown = new NavTurning2D(context, NavigationMode2D.TopDown) { CanTurn = false };
        var sideView = new NavTurning2D(context, NavigationMode2D.SideView);
        object top = SerializationUtility.SerializeRecord(topDown, memoryPack);
        object side = SerializationUtility.SerializeRecord(sideView, memoryPack);
        topDown.CanTurn = true;
        topDown.Settings = TurnSettings.Interpolated(Fixed64.One);
        topDown.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward, (Fixed64)128);
        sideView.RequestTurnDirection(Vector2d.Right, -Vector2d.Right);

        void Reject(NavTurning2D target, object invalid) =>
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, invalid, memoryPack));

        Reject(topDown, side);
        Reject(sideView, top);
        Reject(topDown, SerializationUtility.RemovePayloadEntry(top, memoryPack, "PlanarTurnSchemaVersion"));
        Reject(topDown, SerializationUtility.SetPayloadValue(top, memoryPack, 1, "PlanarTurnSchemaVersion"));
        Reject(topDown, SerializationUtility.RemovePayloadEntry(top, memoryPack, "TurnRate"));
        Reject(topDown, SerializationUtility.SetPayloadValue(top, memoryPack, (TurnMode)255, "TurnMode"));
        Reject(topDown, SerializationUtility.RemovePayloadEntry(top, memoryPack, "Target"));
        Reject(topDown, SerializationUtility.SetPayloadValue(top, memoryPack, Fixed64.Pi, "Target"));
        Reject(topDown, SerializationUtility.SetPayloadValue<Fixed64?>(top, memoryPack, -Fixed64.Pi - Fixed64.One, "BufferedTarget"));
        Reject(topDown, SerializationUtility.SetPayloadValue(top, memoryPack, -Fixed64.One, "TurnRate"));
        Reject(topDown, SerializationUtility.SetPayloadValue(top, memoryPack, -Fixed64.One, "ActiveRateRadians"));
        Reject(topDown, SerializationUtility.SetPayloadValue(top, memoryPack, Fixed64.One, "ActiveRateRadians"));
        Reject(topDown, SerializationUtility.SetPayloadValue(top, memoryPack, Fixed64.One, "BufferedRateRadians"));
        Reject(sideView, SerializationUtility.SetPayloadValue(side, memoryPack, Fixed64.Zero, "Target"));
        Reject(sideView, SerializationUtility.SetPayloadValue<Fixed64?>(side, memoryPack, Fixed64.Two, "BufferedTarget"));
        Reject(sideView, SerializationUtility.SetPayloadValue(side, memoryPack, Fixed64.One, "TurnRate"));
        Reject(sideView, SerializationUtility.SetPayloadValue(side, memoryPack, TurnMode.AngularSpeed, "TurnMode"));

        Assert.True(topDown.CanTurn);
        Assert.Equal(TurnSettings.Interpolated(Fixed64.One), topDown.Settings);
        Assert.True(topDown.TrySimulateTurn(Fixed64.Zero, out var angle));
        Assert.Equal(Fixed64.HalfPi, angle);
        Assert.True(sideView.TrySimulateTurn(Vector2d.Right, out var facing));
        Assert.Equal(-Vector2d.Right, facing);
    }
}
