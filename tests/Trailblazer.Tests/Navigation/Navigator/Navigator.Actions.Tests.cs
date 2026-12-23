using System;
using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public partial class NavigatorTests
{
    [Theory]
    [InlineData(NavigatorModules.All, PathAlgorithm.AStar)]
    [InlineData(NavigatorModules.Steering, PathAlgorithm.FlowField)]
    public void ActionChecksDepartureOnceAndCommitsOnlyTheAcceptedLanding(NavigatorModules modules, PathAlgorithm algorithm)
    {
        var context = TestWorld.Context;
        var (start, end, _) = PublishTransitionGraph();
        var actor = new TestNavigator();
        try
        {
            var action = HoldAction(actor, start, end, modules, algorithm);
            var target = end + Vector3d.Up * actor.NavigationProfile.Shape.RootToFootOffsetY;
            var origin = actor.Position;
            bool host = actor.Motor == null;
            if (host)
                actor.SelectHostDisplacement = _ => throw new InvalidOperationException("An action already supplies its target.");
            actor.Turning?.RequestTurnDirection(actor.Forward, Vector3d.Right);

            context.Simulate();
            Assert.Equal(NavigationGuideStatus.Stale, actor.Simulate(default, target));
            if (host)
                Assert.Equal(NavigationGuideStatus.InvalidStart, actor.Simulate(action, target));
            var unreachable = new Vector3d(default, origin.Y < Fixed64.Zero ? Fixed64.MaxValue : Fixed64.MinValue, default);
            Assert.Throws<OverflowException>(() => actor.Simulate(action, unreachable, host));
            Assert.False(actor.HasPreparedFrame);
            Assert.Equal(NavigationGuideStatus.Success, actor.Simulate(action, target, host));
            Assert.Throws<InvalidOperationException>(() => actor.Simulate(action, target, host));
            Assert.Equal(target, actor.RequestedFramePosition);
            Assert.Equal(origin, actor.Position);
            actor.AbortFrameMotion();
            context.LateSimulate();

            context.Simulate();
            actor.SetGroundContact(start.Y, Vector3d.Zero);
            Assert.Equal(NavigationGuideStatus.InvalidStart, actor.Simulate(action, target, true));
            actor.SetAirborne();
            Assert.Equal(NavigationGuideStatus.InvalidStart, actor.Simulate(action, target, true));
            actor.SetGroundContact(start.Y, Vector3d.Up);
            Assert.Equal(NavigationGuideStatus.Success, actor.Simulate(action, target, host));
            actor.AcceptPosition(origin);
            context.LateSimulate();

            context.Simulate();
            actor.SetGroundContact(start.Y, Vector3d.Zero);
            Assert.Equal(NavigationGuideStatus.InvalidStart, actor.Simulate(action, target, host));
            actor.SetGroundContact(start.Y, Vector3d.Up);
            Assert.Equal(NavigationGuideStatus.Success, actor.Simulate(action, target, host));
            var halfway = (origin + target) * Fixed64.Half;
            actor.SetAirborne();
            actor.AcceptPosition(halfway);
            context.LateSimulate();
            Assert.Equal(NavigationStepOutcome.Clipped, actor.LastStepOutcome);
            Assert.Equal(halfway, actor.Position);
            Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.CompletePendingTransition(action, true));

            context.Simulate();
            Assert.Equal(NavigationGuideStatus.Success, actor.Simulate(action, target));
            Assert.Equal(NavigationGuideStatus.InvalidEnd, actor.CompletePendingTransition(action, true));
            Assert.Equal(target, actor.RequestedFramePosition);
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(end, actor.FootPosition);
            Assert.Equal(NavigationStepOutcome.Accepted, actor.LastStepOutcome);
            if (actor.Turning != null)
                Assert.True(actor.Turning.HasPendingTurn);
            Assert.Equal(NavigationGuideStatus.Success, actor.CompletePendingTransition(action, host));
            Assert.Null(actor.PendingTransition);
            Assert.Equal(NavigationGuideStatus.Stale, actor.Simulate(action, target));
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void ActionRechecksItsSourceAndGuideBeforeSubmittingMotion()
    {
        var context = TestWorld.Context;
        var (start, end, _) = PublishTransitionGraph();
        var actor = new TestNavigator();
        try
        {
            var action = HoldAction(actor, start, end, NavigatorModules.Steering, PathAlgorithm.AStar);
            context.Simulate();
            actor.Simulate();
            actor.AcceptPosition(actor.Position + Vector3d.Right * Fixed64.Quarter);
            context.LateSimulate();
            Assert.Equal(NavigationGuideStatus.InvalidStart, actor.Simulate(action, actor.Position, true));

            var overlay = new NavigationOverlayCommitOperation(
                new PreparedNavigationOverlay(new NavigationOverlayTransaction(new[]
                {
                    new NavigationMapOverlayDelta("navigator-transition",
                        cells: new[] { NavigationCellOverlayOperation.Suppress(new VoxelIndex(4, 4, 4)) })
                })), operationSequence: 3, effectiveFrame: context.FrameCount + 1);
            Assert.True(context.Pathing.Admit(overlay));
            GuidedPathTestScene.AdvanceUntilApplied(context, overlay.Receipt);
            Assert.Equal(NavigationGuideStatus.Stale, actor.Simulate(action, actor.Position, true));
            Assert.False(actor.HasPreparedFrame);
            Assert.Null(actor.PendingTransition);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void RepeatedManualFacingCancelsAHeldActionOnceWhileTurningIsPaused()
    {
        var context = TestWorld.Context;
        var (start, end, _) = PublishTransitionGraph();
        var actor = new TestNavigator();
        try
        {
            var action = HoldAction(actor, start, end, NavigatorModules.All, PathAlgorithm.AStar);
            actor.ConstrainTestMotionToSurface(start.Y);
            actor.Turning!.CanTurn = false;
            var rotation = actor.Rotation;
            var steering = actor.Steering!;
            Assert.NotNull(steering.CurrentQuery);
            int stops = 0;
            steering.Events.OnStopMove += () =>
            {
                Assert.Null(steering.CurrentQuery);
                Assert.Null(actor.PendingTransition);
                stops++;
            };

            foreach (var facing in new[] { Vector3d.Right, Vector3d.Left })
            {
                context.Simulate();
                actor.ApplyInputTrekRequest(facingDirection: facing);
                Assert.Equal(1, stops);
                Assert.Equal(NavigationGuideStatus.Stale, actor.CompletePendingTransition(action));
                actor.Simulate();
                actor.LateSimulate();
                context.LateSimulate();
                Assert.Equal(rotation, actor.Rotation);
                Assert.Equal(start, actor.FootPosition);
            }
        }
        finally { actor.Reset(); }
    }

    private static NavigationTransitionInstruction HoldAction(TestNavigator actor, Vector3d start, Vector3d end,
        NavigatorModules modules, PathAlgorithm algorithm)
    {
        var context = TestWorld.Context;
        var profile = PathTestFactory.DefaultNavigationProfile;
        var root = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        actor.Activate(context, Flat(start.Y), root, profile, modules: modules);
        actor.ApplyGuidedTrekRequest(new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"), new NavigationEndpoint(end, "navigator-transition"),
            profile, new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas), algorithm,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true));
        context.Simulate();
        actor.Simulate();
        actor.AcceptPosition(root);
        context.LateSimulate();
        return actor.PendingTransition!.Value;
    }
}
