using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Turning;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Replays a deferred collision behind a blocked turn and its successor.</content>
public partial class NavigatorTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredTurnExcludesCarryEvenWhenTheCollisionIsReportedAfterLoading(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        using var replay = TrailblazerWorldContext.CreateOwned();
        var source = new TestNavigator();
        var restored = new TestNavigator();
        try
        {
            source.Activate(world, Flat(), default, PathTestFactory.DefaultNavigationProfile, modules: NavigatorModules.Turning);
            restored.Activate(replay, Flat(), default, source.NavigationProfile, modules: NavigatorModules.Turning);
            var turn = source.Turning!;
            turn.Settings = TurnSettings.Immediate;
            turn.RetargetTurnDirection(source.Forward, Vector3d.Left);
            turn.RequestTurnDirection(source.Forward, Vector3d.Right);

            // The deck carried the actor right. Only the forward push should steer it.
            world.Simulate();
            source.AddPositionDelta(Vector3d.Right);
            source.AddLocomotionDisplacement(Vector3d.Forward);
            source.Simulate();
            source.AcceptRotation(FixedQuaternion.Identity);
            world.LateSimulate();
            replay.Simulate();
            replay.LateSimulate();
            Restore();
            source.NotifyCollision();
            restored.NotifyCollision();
            turn.CanTurnOnCollision = restored.Turning!.CanTurnOnCollision = () => false;
            Step(Vector3d.Left, pending: true);
            Step(Vector3d.Right, pending: false);
            Step(Vector3d.Right, pending: false); // Veto after both voluntary turns.

            restored.Turning.CancelTurn();
            int retries = 0;
            restored.Turning.CanTurnOnCollision = () => ++retries == 1;
            Restore();
            turn.CanTurnOnCollision = null;
            Step(Vector3d.Right, pending: true);
            Step(Vector3d.Forward, pending: false);
            Step(Vector3d.Forward, pending: false);
            Assert.Equal(1, retries);
        }
        finally
        {
            source.Reset();
            restored.Reset();
        }

        void Restore() => SerializationUtility.PopulateRecord(restored,
            SerializationUtility.SerializeRecord(source, memoryPack), memoryPack);

        void Step(Vector3d expected, bool pending)
        {
            world.Simulate();
            replay.Simulate();
            source.Simulate();
            restored.Simulate();
            source.CommitFrameMotion();
            restored.CommitFrameMotion();
            world.LateSimulate();
            replay.LateSimulate();
            Assert.Equal(FixedQuaternion.FromDirection(expected), source.Rotation);
            Assert.Equal(source.Rotation, restored.Rotation);
            Assert.Equal(source.Position, restored.Position);
            Assert.Equal(pending, source.Turning!.HasPendingTurn);
            Assert.Equal(pending, restored.Turning!.HasPendingTurn);
        }
    }
}
