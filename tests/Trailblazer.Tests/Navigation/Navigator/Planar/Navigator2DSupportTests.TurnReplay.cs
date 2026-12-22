using FixedMathSharp;
using Trailblazer.Navigation;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Replays horizontal collision evidence through a paused flip.</content>
public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredFlipPrecedesACollisionReportedAfterLoading(bool memoryPack)
    {
        using var world = Scene();
        using var replay = Scene();
        using var source = new Host(world, modules: NavigatorModules.Turning);
        using var restored = new Host(replay, modules: NavigatorModules.Turning);
        var right = Vector2d.Right;
        source.Turning.CanTurn = false;
        source.Turning.RequestTurnDirection(right, -right);
        world.Simulate();
        source.PrepareFrameMotion();
        source.Accept(right * Fixed64.Quarter, null);
        source.CommitFrameMotion();
        world.LateSimulate();
        replay.Simulate();
        replay.LateSimulate();
        Restore();
        source.NotifyCollision();
        restored.NotifyCollision();
        Step(right, pending: true);

        source.Turning.CanTurn = restored.Turning.CanTurn = true;
        source.Turning.CanTurnOnCollision = restored.Turning.CanTurnOnCollision = () => false;
        Step(-right, pending: false);
        Step(-right, pending: false); // Veto while stationary and facing left.
        restored.Turning.CancelTurn();
        int retries = 0;
        restored.Turning.CanTurnOnCollision = () => ++retries == 1;
        Restore();
        source.Turning.CanTurnOnCollision = null;
        Step(-right, pending: true);
        Step(right, pending: false);
        Step(right, pending: false);
        Assert.Equal(1, retries);

        void Restore()
        {
            restored.Accept(source.Pose.Center, null);
            SerializationUtility.PopulateRecord(restored, SerializationUtility.SerializeRecord(source, memoryPack), memoryPack);
            restored.RefreshSupport();
        }

        void Step(Vector2d expected, bool pending)
        {
            Navigator2DSupportTests.Step(world, source, default);
            Navigator2DSupportTests.Step(replay, restored, default);
            Assert.Equal(expected, source.Facing);
            Assert.Equal(source.Facing, restored.Facing);
            Assert.Equal(source.Pose, restored.Pose);
            Assert.Equal(Fixed64.Zero, restored.Pose.RotationRadians);
            Assert.Equal(pending, source.Turning.HasPendingTurn);
            Assert.Equal(pending, restored.Turning.HasPendingTurn);
        }
    }
}
