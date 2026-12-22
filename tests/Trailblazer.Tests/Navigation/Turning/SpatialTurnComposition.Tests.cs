using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Turning;

public sealed class SpatialTurnCompositionTests
{
    [Fact]
    public void AcceptingAnEncodedStepRetiresOnlyTheFinalProposal()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var actor = new TestNavigator(context);
        actor.Setup(default, PathTestFactory.DefaultNavigationProfile);
        actor.Initialize(GroundOn(Fixed4x4.Identity), NavigatorModules.Turning);
        try
        {
            var turn = actor.Turning!;
            var direct = new NavTurning(context, actor.NavigationProfile.Shape.Radius);
            foreach (var module in new[] { turn, direct })
            {
                module.Settings = TurnSettings.Interpolated((Fixed64)8);
                module.RetargetTurnDirection(actor.Forward, Vector3d.Right);
                module.RequestTurnDirection(actor.Forward, Vector3d.Left);
            }
            Step(final: false);
            turn.Settings = direct.Settings = TurnSettings.Immediate;
            Step(final: true);

            void Step(bool final)
            {
                context.Simulate();
                actor.Simulate();
                // The host stores Y with eight fewer fractional bits and reconstructs positive W.
                var proposal = actor.ProposedRotation;
                Assert.Equal(proposal, direct.PrepareTurn(actor.Position, actor.LastPosition, actor.Forward, actor.Rotation));
                var y = Fixed64.FromRaw(proposal.Y.m_rawValue & ~255L);
                var encoded = new FixedQuaternion(default, y, default, FixedMath.Sqrt(Fixed64.One - y * y));
                Assert.NotEqual(proposal, encoded);
                direct.CommitTurn(encoded, acceptedTurnProposal: true);
                actor.AcceptRotation(encoded, acceptedTurnProposal: true);
                context.LateSimulate();
                Assert.Equal(encoded, actor.Rotation);
                Assert.Equal(final, turn.TargetReached);
                Assert.True(turn.HasPendingTurn);
                Assert.Equal(final, direct.TargetReached);
                Assert.True(direct.HasPendingTurn);
            }
        }
        finally { actor.Reset(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectAndIntegratedRidersJudgeTheWorldGoalAfterCarry(bool deckReachesGoal)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var profile = PathTestFactory.DefaultNavigationProfile;
        var origin = Vector3d.Right;
        var foot = origin - Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var condition = GroundOn(Fixed4x4.Identity);
        var motor = new NavMotor(context, condition);
        var turn = new NavTurning(context, profile.Shape.Radius);
        var actor = new TestNavigator(context);
        actor.Setup(origin, profile);
        actor.Initialize(condition);
        try
        {
            var goal = deckReachesGoal ? Vector3d.Backward : Vector3d.Up;
            foreach (var module in new[] { turn, actor.Turning! })
            {
                // Hold an active turn still so only the deck can reach its goal.
                module.Settings = deckReachesGoal ? TurnSettings.AngularSpeed(Fixed64.Zero) : TurnSettings.Immediate;
                module.RetargetTurnDirection(Vector3d.Forward, goal);
                module.RequestTurnDirection(Vector3d.Forward, Vector3d.Right);
            }

            context.Simulate();
            var halfTurn = new FixedQuaternion(Fixed64.Zero, Fixed64.One, Fixed64.Zero, Fixed64.Zero);
            var moved = GroundOn(Fixed4x4.CreateTransform(Vector3d.Forward, halfTurn, Vector3d.One));
            motor.SyncTraversalState(moved);
            var input = new TrekRequest { Origin = origin, FootPosition = foot, Rate = TrekRate.Stationary };
            Assert.True(motor.TryTraversal(input, out var move, out var carry, out var delta));
            var voluntary = turn.PrepareTurn(origin, origin, Vector3d.Forward, input.Rotation,
                input.FacingDirection, input.Direction);
            var combined = voluntary * delta;
            var position = origin + move + carry;
            Assert.Equal(Vector3d.Left + Vector3d.Forward, origin + carry);
            Assert.Equal(halfTurn, delta);
            if (!deckReachesGoal)
                Assert.NotEqual(delta * voluntary, combined);

            actor.SetGroundContact(Fixed64.Zero, Vector3d.Up, moved.GroundState!.Value.Platform, updateMotorState: true);
            actor.Simulate();
            Assert.Equal(position, actor.RequestedFramePosition);
            Assert.Equal(combined, actor.ProposedRotation);

            // Accept the entire motion with the other sign of the same orientation.
            turn.CommitTurn(-combined);
            motor.FinalizeTraversal(position, origin, -combined, moved, foot + move + carry, carry);
            actor.AcceptRotation(-combined);
            context.LateSimulate();
            Assert.Equal(position, actor.Position);
            Assert.Equal(-combined, actor.Rotation);
            Assert.Equal(deckReachesGoal, turn.TargetReached);
            Assert.Equal(turn.TargetReached, actor.Turning!.TargetReached);
            Assert.True(turn.HasPendingTurn);
            Assert.True(actor.Turning.HasPendingTurn);
            Assert.Equal(motor.Handler.Platform.ScoutLocalRotation, actor.Motor!.Handler.Platform.ScoutLocalRotation);
        }
        finally { actor.Reset(); }
    }

    private static TrekCondition GroundOn(Fixed4x4 transform) => new()
    {
        Medium = TraversalMedium.Solid,
        GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up, Platform = new PlatformSnapshot(7, transform) }
    };
}
