using System;
using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class SpatialRecoveryTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SpatialFormationRecordRequiresAnActiveExactGroupTrek(bool memoryPack)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: true);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, route.Start.Position, route.Agent,
            modules: NavigatorModules.Steering);
        try
        {
            var idle = SerializationUtility.SetPayloadValue(WithOffset(), memoryPack, 9, "Steering", "MovementGroupId");
            actor.ApplyGuidedTrekRequest(route);
            var solo = WithOffset();
            actor.ApplyGuidedTrekRequest(route, groupId: 9);
            var regional = SerializationUtility.SetPayloadValue(WithOffset(), memoryPack, Fixed64.One,
                "PathSession", "ArrivalRadius");
            Step();
            var position = actor.Position;
            Assert.Equal(route.Start.Position + Vector3d.Right * Fixed64.Quarter, position);
            foreach (var payload in new[] { idle, solo, regional })
            {
                Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(actor, payload, memoryPack));
                Assert.Equal(position, actor.Position);
                Assert.Equal(9, actor.Steering!.MovementGroupID);
                Assert.True(actor.Steering.HasLineOfSightPath);
            }
            Step();
            Assert.Equal(position + Vector3d.Right * Fixed64.Quarter, actor.Position);
        }
        finally
        {
            actor.Reset();
        }

        object WithOffset() => SerializationUtility.SetPayloadValue<Vector3d?>(
            SerializationUtility.SerializeRecord(actor, memoryPack), memoryPack, Vector3d.Left, "Steering", "FormationOffset");

        void Step()
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            actor.AcceptPosition(actor.RequestedFramePosition);
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    public void DirectOrderRechecksEveryStepAcrossOpenFaces(PathAlgorithm algorithm, NavigationAcquisitionMode mode)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(algorithm, out var lane, neutral: true);
        var start = lane.Start.Position + Vector3d.Right * Fixed64.FromFraction(3, 4);
        var shape = new KinematicBodyShape(Fixed64.FromFraction(3, 8), Fixed64.One, Fixed64.Zero);
        var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, start, profile, modules: NavigatorModules.Steering);
        try
        {
            var steering = actor.Steering!;
            steering.ConfigureAcquisitionMode(mode);
            steering.ConfigurePathRechecks(1);
            steering.WaypointTolerance = Fixed64.Zero;
            actor.ApplyGuidedTrekRequest(new PathQuery(new NavigationEndpoint(start, "acquisition"), lane.End,
                profile, lane.AreaPolicy, lane.Traversal, algorithm, lane.Budget, allowTransitions: false));
            for (int frame = 0; frame < 32 && !steering.IsAtDestination; frame++)
            {
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                if (!steering.IsAwaitingGuidance && !steering.IsAtDestination)
                {
                    Assert.True(steering.HasLineOfSightPath);
                    Assert.Equal(actor.Position + Vector3d.Right * Fixed64.Eighth, actor.RequestedFramePosition);
                }
                actor.AcceptPosition(actor.RequestedFramePosition);
                context.LateSimulate();
            }
            Assert.True(steering.IsAtDestination);
            Assert.Equal(lane.End.Position, actor.Position);
        }
        finally
        {
            actor.Reset();
        }
    }

    [Fact]
    public void ChangingIdleProfilesCannotCreateFormationIntent()
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var lane, neutral: true);
        var first = new TestNavigator(context);
        var second = new TestNavigator(context);
        try
        {
            Replace(first, 1, lane.Start.Position);
            Replace(second, 2, lane.Start.Position + Vector3d.Right);
            var saved = SerializationUtility.SerializeRecord(first, false);
            SerializationUtility.PopulateRecord(first, saved, false);
            Assert.Equal(7, first.Steering!.MovementGroupID);
            Assert.Null(first.Steering.CurrentQuery);
            Assert.False(first.Steering.ShouldMove);
        }
        finally
        {
            first.Reset();
            second.Reset();
        }

        void Replace(TestNavigator actor, int id, Vector3d foot)
        {
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, foot, lane.Agent,
                globalId: new Guid(id, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
            actor.Steering!.AddToMovementGroup(7);
            var shape = new KinematicBodyShape(default, Fixed64.One, Fixed64.Half);
            var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
            Assert.Equal(NavigationProfileReplacementStatus.Applied, actor.TryReplaceNavigationProfile(profile));
        }
    }

    [Fact]
    public void AVisibleSpatialLegCannotBeReusedAfterAPushOffTheLane()
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: true);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, route.Start.Position, route.Agent,
            modules: NavigatorModules.Steering);
        try
        {
            actor.Steering!.ConfigurePathRechecks(64);
            actor.ApplyGuidedTrekRequest(route);
            var start = actor.Position;
            var offLane = start + Vector3d.Forward;
            Assert.Equal(start + Vector3d.Right * Fixed64.Quarter, Step(offLane));
            Assert.Equal(NavigationStepOutcome.Deflected, actor.LastStepOutcome);
            Assert.Equal(offLane, Step(offLane));
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, actor.Steering.LastMovementStatus);
        }
        finally
        {
            actor.Reset();
        }

        Vector3d Step(Vector3d accepted)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            var proposal = actor.RequestedFramePosition;
            actor.AcceptPosition(accepted);
            context.LateSimulate();
            Assert.Equal(accepted, actor.Position);
            Assert.False(actor.Steering!.IsAtDestination);
            return proposal;
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void StationaryCommitsDisableNavigatorSpeedRecoveryWithoutCancellingTheRoute(PathAlgorithm algorithm)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(algorithm, out var route, neutral: true);
        context.SetFrameRate(8);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, route.Start.Position, route.Agent,
            modules: NavigatorModules.Steering);
        try
        {
            var steering = actor.Steering!;
            steering.CanPathfind = false;
            var events = "";
            steering.Events.OnIsStuck += () => events += "stuck";
            steering.Events.OnStopMove += () => events += "stop";
            steering.Events.OnArrive += () => events += "arrive";
            actor.ApplyGuidedTrekRequest(route);
            Step(blocked: false);
            var wall = actor.Position;
            Step(blocked: true);
            Assert.True(actor.StuckThresholdSpeed > Fixed64.Zero);
            // At 8 Hz a fixed positive threshold would stop after 2 slow samples,
            // 4 retries and a final check. A stationary Navigator instead measures zero.
            for (int i = 0; i < 8; i++)
            {
                Step(blocked: true);
                Assert.Equal(Fixed64.Zero, actor.StuckThresholdSpeed);
                Assert.Equal(wall, actor.Position);
                Assert.True(steering.ShouldMove);
                Assert.False(steering.IsStuck);
                Assert.False(steering.IsAtDestination);
            }
            Step(blocked: false);
            Assert.Equal(wall + Vector3d.Right * Fixed64.Quarter, actor.Position);
            Assert.Empty(events);
        }
        finally
        {
            actor.Reset();
        }

        void Step(bool blocked)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            Assert.Equal(actor.Position + Vector3d.Right * Fixed64.Quarter, actor.RequestedFramePosition);
            actor.AcceptPosition(blocked ? actor.Position : actor.RequestedFramePosition);
            Assert.Equal(blocked ? NavigationStepOutcome.Blocked : NavigationStepOutcome.Accepted, actor.LastStepOutcome);
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredFormationReprovesTheDirectLegFromAcrossAnOpenCellFace(bool memoryPack)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var lane, neutral: true);
        context.SetFrameRate(32);
        var shape = new KinematicBodyShape(Fixed64.FromFraction(3, 8), Fixed64.One, Fixed64.Zero);
        var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
        var start = lane.Start.Position;
        var goal = start + Vector3d.Right * Fixed64.Two;
        var target = goal - Vector3d.Right * Fixed64.FromFraction(7, 16);
        var actor = Join(1, start);
        var peer = Join(2, start + Vector3d.Right * Fixed64.FromFraction(7, 8));
        try
        {
            actor.PrewarmMovementGroup();
            peer.PrewarmMovementGroup();
            for (int frame = 1; frame <= 10; frame++)
            {
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                peer.Simulate(Fixed64.Eighth);
                actor.AcceptPosition(frame <= 4 ? actor.Position : actor.RequestedFramePosition);
                peer.AcceptPosition(peer.RequestedFramePosition);
                context.LateSimulate();
            }

            // At X 3/4 the foot is in cell 1 but the body still overlaps cell 0.
            Assert.Equal(start + Vector3d.Right * Fixed64.FromFraction(3, 4), actor.Position);
            Assert.Equal(target, actor.Steering!.ApproachTarget);
            Assert.True(peer.Steering!.IsAtDestination);
            var checkpoint = SerializationUtility.SerializeRecord(actor, memoryPack);
            var uninterrupted = Finish();
            Assert.Equal(8, uninterrupted.Count);
            Assert.Equal(target, actor.Position);
            SerializationUtility.PopulateRecord(actor, checkpoint, memoryPack);
            actor.PrewarmMovementGroup();
            Assert.False(actor.Steering.HasLineOfSightPath);
            Assert.Equal(uninterrupted, Finish());
        }
        finally
        {
            actor.Reset();
            peer.Reset();
        }

        TestNavigator Join(int id, Vector3d foot)
        {
            var member = new TestNavigator(context);
            member.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, foot, profile,
                globalId: new Guid(id, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
            member.Steering!.ConfigurePathRechecks(64);
            member.Steering.WaypointTolerance = Fixed64.Zero;
            member.Steering.BehaviorWeights = default;
            var query = new PathQuery(new NavigationEndpoint(foot, "acquisition"),
                new NavigationEndpoint(goal, "acquisition"), profile, lane.AreaPolicy,
                lane.Traversal, PathAlgorithm.AStar, lane.Budget, allowTransitions: false);
            member.ApplyGuidedTrekRequest(query, groupId: 9);
            return member;
        }

        List<Vector3d> Finish()
        {
            var trace = new List<Vector3d>();
            for (int i = 0; i < 16 && actor.Steering!.ShouldMove; i++)
            {
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                actor.AcceptPosition(actor.RequestedFramePosition);
                context.LateSimulate();
                trace.Add(actor.Position);
            }
            Assert.True(actor.Steering!.IsAtDestination);
            return trace;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void SpatialFormationReplaysAfterOnlyOneMemberCanMove(bool memoryPack, bool peerArrived)
    {
        var uninterrupted = Run(false);
        Assert.Equal(Fixed64.FromFraction(11, 8), uninterrupted[^1].Left.X);
        Assert.Equal(Fixed64.FromFraction(21, 8), uninterrupted[^1].Right.X);
        Assert.Equal(uninterrupted, Run(true));
        if (peerArrived)
            Assert.Equal(Fixed64.Two, Run(true, closeOffset: true)[^1].Right.X);

        List<(Vector3d Left, Vector3d Right, bool LeftDone, bool RightDone)> Run(bool restore, bool closeOffset = false)
        {
            using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: true);
            var goal = route.Start.Position + Vector3d.Right * Fixed64.Two;
            var left = Join(1, route.Start.Position);
            var right = Join(2, route.Start.Position + Vector3d.Right * Fixed64.FromFraction(5, 4));
            var trace = new List<(Vector3d, Vector3d, bool, bool)>();
            try
            {
                Frame(blockRight: true);
                Assert.Equal(Fixed64.Quarter, left.Position.X);
                Assert.Equal(NavigationStepOutcome.Blocked, right.LastStepOutcome);
                // The gap shrank from 5/4 to one. Re-centering now would replace
                // the promised 5/8 offsets by 1/2 even after a stable prewarm.
                if (peerArrived)
                {
                    // A finished peer has left the group. The survivor still has a selected leg.
                    for (int i = 0; i < 8 && left.Steering!.ShouldMove; i++)
                        Frame(blockRight: true);
                    Assert.True(left.Steering!.IsAtDestination);
                    Assert.Equal(goal + Vector3d.Right * Fixed64.FromFraction(5, 8), right.Steering!.ApproachTarget);
                }
                if (restore)
                {
                    var first = SerializationUtility.SerializeRecord(left, memoryPack);
                    var second = SerializationUtility.SerializeRecord(right, memoryPack);
                    left.Steering!.StopMove();
                    right.Steering!.StopMove();
                    if (closeOffset)
                    {
                        // Only the chosen endpoint lies in cell 3. The common goal in cell 2 remains legal.
                        var delta = new NavigationMapOverlayDelta("acquisition", cells: new[]
                            { NavigationCellOverlayOperation.Suppress(new VoxelIndex(3, 0, 0)) });
                        var change = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
                            new NavigationOverlayTransaction(new[] { delta })), 3, context.FrameCount + 1);
                        Assert.True(context.Pathing.Admit(change));
                        GuidedPathTestScene.AdvanceUntilApplied(context, change.Receipt);
                    }
                    SerializationUtility.PopulateRecord(left, first, memoryPack);
                    SerializationUtility.PopulateRecord(right, second, memoryPack);
                    left.PrewarmMovementGroup();
                    right.PrewarmMovementGroup();
                    Assert.False(right.Steering.HasLineOfSightPath);
                    Assert.Null(right.Steering.ApproachTarget);
                }
                Assert.Equal(peerArrived ? -1 : 9, left.Steering!.MovementGroupID);
                Assert.Equal(9, right.Steering!.MovementGroupID);
                Assert.Equal(goal, right.Steering.CurrentQuery!.Value.End.Position);
                for (int i = 0; i < 16 && (left.Steering.ShouldMove || right.Steering.ShouldMove); i++)
                    Frame(blockRight: false);
                Assert.True(left.Steering.IsAtDestination && right.Steering.IsAtDestination);
                return trace;
            }
            finally
            {
                left.Reset();
                right.Reset();
            }

            TestNavigator Join(int id, Vector3d position)
            {
                var actor = new TestNavigator(context);
                actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, position, route.Agent,
                    globalId: new Guid(id, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
                actor.Steering!.ConfigurePathRechecks(64);
                actor.Steering.WaypointTolerance = Fixed64.Zero;
                var query = new PathQuery(new NavigationEndpoint(position, "acquisition"),
                    new NavigationEndpoint(goal, "acquisition"), route.Agent, route.AreaPolicy,
                    route.Traversal, PathAlgorithm.AStar, route.Budget, allowTransitions: false);
                actor.ApplyGuidedTrekRequest(query, groupId: 9);
                return actor;
            }

            void Frame(bool blockRight)
            {
                context.Simulate();
                left.Simulate(Fixed64.Quarter);
                right.Simulate(Fixed64.Quarter);
                left.AcceptPosition(left.RequestedFramePosition);
                right.AcceptPosition(blockRight ? right.Position : right.RequestedFramePosition);
                context.LateSimulate();
                trace.Add((left.Position, right.Position, left.Steering!.IsAtDestination, right.Steering!.IsAtDestination));
            }
        }
    }
}
