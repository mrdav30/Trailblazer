using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Turning;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks which accepted frame supplies the collision heading.</content>
public partial class NavigatorTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CollisionTurnExcludesOnlyTheCarryAcceptedInTheReportedFrame(bool carryOnly)
    {
        var context = TestWorld.Context;
        var actor = new TestNavigator();
        actor.Activate(context, Flat(), default, PathTestFactory.DefaultNavigationProfile, modules: NavigatorModules.Turning);
        try
        {
            var turn = actor.Turning!;
            turn.Settings = TurnSettings.Immediate;
            actor.FaceMovement = false;
            context.Simulate();
            if (carryOnly)
                actor.AddPositionDelta(Vector3d.Right);
            actor.Simulate();
            actor.AcceptPosition(Vector3d.Right);
            actor.NotifyCollision();
            context.LateSimulate();

            context.Simulate();
            if (!carryOnly)
                actor.AddPositionDelta(Vector3d.Right);
            actor.Simulate();
            actor.CommitFrameMotion();
            context.LateSimulate();
            Assert.Equal(!carryOnly, turn.HasPendingTurn);

            context.Simulate();
            actor.Simulate();
            actor.CommitFrameMotion();
            context.LateSimulate();
            Assert.Equal(carryOnly ? FixedQuaternion.Identity : FixedQuaternion.FromDirection(Vector3d.Right), actor.Rotation);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void CollisionTurnAcceptsExplicitPushAndDiscardsVerticalEvidenceOnFoot()
    {
        var actor = CreateNavigator(default);
        try
        {
            var context = TestWorld.Context;
            var turn = actor.Turning!;
            Assert.Throws<InvalidOperationException>(turn.NotifyCollision);
            actor.NotifyCollision(Vector3d.Up);
            turn.CanTurnOnCollision = () => throw new InvalidOperationException();
            Step();
            Assert.False(turn.HasPendingTurn);
            turn.CanTurnOnCollision = null;
            actor.NotifyCollision(Vector3d.Left);
            Step();
            Assert.True(turn.HasPendingTurn);

            void Step()
            {
                context.Simulate();
                actor.Simulate();
                actor.CommitFrameMotion();
                context.LateSimulate();
            }
        }
        finally { actor.Reset(); }
    }
}
