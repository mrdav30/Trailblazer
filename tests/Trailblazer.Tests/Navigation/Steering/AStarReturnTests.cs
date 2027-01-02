using System;
using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class AStarReturnTests
{
    private static readonly Vector3d Bay = new Vector3d(9, 0, 6) - Vector3d.Forward / 16;

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.AStar)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.FlowField)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField)]
    public void RequestingAReplacementReleasesThePreviousLease(NavigationAcquisitionMode mode, PathAlgorithm algorithm)
    {
        using var context = CreateBend(out var route);
        var query = new PathQuery(route.Start, route.End, route.Agent, route.AreaPolicy, route.Traversal,
            algorithm, route.Budget, false, arrivalRadius: route.ArrivalRadius);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new RedirectedSteering(context) { BrakingPower = (Fixed64)65536 };
        steering.ConfigureAcquisitionMode(mode);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            for (int i = 0; i < 32 && body.Position.X == Fixed64.Two; i++)
                StepWalker(context, steering, body);
            var restart = body.Position.X;
            Assert.Equal(Fixed64.Two + Fixed64.Quarter, restart);
            Assert.Equal(1, Readers());

            steering.RequestReplacement();
            StepWalker(context, steering, body);
            for (int i = 0; i < 32 && steering.IsAwaitingGuidance; i++)
                StepWalker(context, steering, body);
            Assert.False(steering.IsAwaitingGuidance);
            Assert.Equal(restart, steering.CurrentQuery!.Value.Start.Position.X);
            Assert.Equal(1, Readers());
        }
        finally
        {
            steering.StopMove();
        }
        Assert.Equal(0, Readers());

        int Readers() => context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount
            + context.Pathing.NavigationFlowAdmissionGate.PayloadCache.ActiveLeaseCount;
    }

    [Fact]
    public void BusySnapshotsCannotEraseProgressBeforeReadingTheEdit()
    {
        using var context = CreateBend(out var query);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new NavSteering(context);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            StepWalker(context, steering, body);
            Assert.Equal(Fixed64.Two + Fixed64.Quarter, body.Position.X);
            ChangeCost(context, 3, Fixed64.Two);
            context.Simulate();
            var snapshots = new NavigationWorldGraphLease?[context.Settings.MaxConcurrentSnapshotLeases];
            try
            {
                for (int i = 0; i < snapshots.Length; i++)
                    snapshots[i] = context.Pathing.TryAcquireNavigationGraph();
                Assert.Equal(Vector3d.Zero, steering.Simulate(body, out _));
                Assert.Equal(NavigationGuideStatus.CapacityExceeded, steering.LastAcquisitionStatus);
            }
            finally
            {
                foreach (var snapshot in snapshots)
                    snapshot?.Dispose();
            }
            context.LateSimulate();
            body.Velocity = Vector3d.Zero;
            StepWalker(context, steering, body);
            Assert.Equal(Fixed64.Two + Fixed64.Half, body.Position.X);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.AStar)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.FlowField)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField)]
    public void BlockingTheCorridorAllowsReturningToTheTurn(NavigationAcquisitionMode mode, PathAlgorithm algorithm)
    {
        using var context = CreateBend(out var route);
        var query = new PathQuery(route.Start, route.End, route.Agent, route.AreaPolicy, route.Traversal,
            algorithm, route.Budget, false, arrivalRadius: route.ArrivalRadius);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new NavSteering(context) { WaypointTolerance = Fixed64.Zero, BrakingPower = (Fixed64)65536 };
        steering.ConfigureAcquisitionMode(mode);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            for (int i = 0; i < 32 && body.Position.X < Fixed64.Three + Fixed64.Quarter; i++)
                StepWalker(context, steering, body);
            Assert.Equal(Fixed64.Three + Fixed64.Quarter, body.Position.X);

            // Close the east corridor and open a route north from the start.
            var changes = new List<NavigationCellOverlayOperation>
                { NavigationCellOverlayOperation.Suppress(new VoxelIndex(6, 1, 3)) };
            var floor = GuidedPathTestScene.Cell(TraversalMedia.Solid);
            for (int z = 4; z <= 11; z++)
                changes.Add(NavigationCellOverlayOperation.Set(new VoxelIndex(3, 1, z), floor));
            for (int x = 4; x <= 8; x++)
                changes.Add(NavigationCellOverlayOperation.Set(new VoxelIndex(x, 1, 11), floor));
            var delta = new NavigationMapOverlayDelta("bend", cells: changes.ToArray());
            Assert.True(context.Pathing.Admit(new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(new[] { delta })), 3, context.FrameCount + 1)));
            for (int i = 0; i < 32 && body.Position.X > Fixed64.Two; i++)
                StepWalker(context, steering, body);
            Assert.Equal(new Vector3d(2, 0, 2), body.Position);
            for (int i = 0; i < 128 && steering.ShouldMove; i++)
                StepWalker(context, steering, body);
            Assert.True(steering.IsAtDestination);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WaitingForFreshGuidancePreservesOnlyStationaryProgress(bool moved, bool restore)
    {
        using var context = CreateBend(out var query);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new NavSteering(context) { WaypointTolerance = Fixed64.Zero };
        steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            for (int i = 0; i < 32 && body.Position.X == Fixed64.Two; i++)
                StepWalker(context, steering, body);
            Assert.Equal(Fixed64.Two + Fixed64.Quarter, body.Position.X);
            ChangeCost(context, 3, Fixed64.Two);
            StepWalker(context, steering, body);
            Assert.True(steering.IsAwaitingGuidance);

            // Let a second publication invalidate the unclaimed result.
            for (int i = 0; i < 8; i++)
            {
                context.Simulate();
                context.LateSimulate();
            }
            ChangeCost(context, 4, Fixed64.Three);
            if (moved)
                body.Position += Vector3d.Right * Fixed64.Eighth;
            if (restore)
            {
                var checkpoint = SerializationUtility.SerializeRecord(steering, false);
                SerializationUtility.PopulateRecord(steering, checkpoint, false);
            }
            var waiting = body.Position;
            for (int i = 0; i < 32 && body.Position == waiting; i++)
                StepWalker(context, steering, body);
            Assert.Equal(moved ? -Fixed64.Quarter : Fixed64.Quarter, body.Position.X - waiting.X);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoringAfterAcceptingAPushDuringRetryChecksTheNewSource(bool pushed)
    {
        using var context = CreateBend(out var query);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, new Vector3d(2, 0, 2),
            query.Agent, modules: NavigatorModules.Steering);
        try
        {
            var steering = actor.Steering!;
            steering.WaypointTolerance = Fixed64.Zero;
            steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
            actor.ApplyGuidedTrekRequest(query);
            for (int i = 0; i < 32 && actor.Position.X == Fixed64.Two; i++)
                Step();
            Assert.Equal(Fixed64.Two + Fixed64.Quarter, actor.Position.X);

            ChangeCost(context, 3, Fixed64.Two);
            var waiting = pushed ? actor.Position + Vector3d.Right * Fixed64.Eighth : actor.Position;
            Step(waiting);
            Assert.True(steering.IsAwaitingGuidance);
            // The accepted push is visible to the Navigator before the next steering sample.
            var checkpoint = SerializationUtility.SerializeRecord(actor, false);
            SerializationUtility.PopulateRecord(actor, checkpoint, false);
            Assert.Equal(waiting, actor.Position);
            for (int i = 0; i < 32 && actor.Position == waiting; i++)
                Step();
            Assert.Equal(pushed ? -Fixed64.Quarter : Fixed64.Quarter, actor.Position.X - waiting.X);
        }
        finally
        {
            actor.Reset();
        }

        void Step(Vector3d? accepted = null)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            actor.AcceptPosition(accepted ?? actor.RequestedFramePosition);
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar, false)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.AStar, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.AStar, true)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.FlowField, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField, true)]
    public void ReplacingTheGuideMidStrideKeepsForwardProgress(
        NavigationAcquisitionMode mode, PathAlgorithm algorithm, bool regional)
    {
        foreach (var progress in new[] { Fixed64.Quarter, Fixed64.Half, Fixed64.One - Fixed64.Quarter })
        {
            using var context = CreateBend(out var route);
            var query = new PathQuery(route.Start, route.End, route.Agent, route.AreaPolicy, route.Traversal,
                algorithm, route.Budget, false, arrivalRadius: regional ? Fixed64.One : null);
            var actor = new TestNavigator(context);
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, new Vector3d(2, 0, 2),
                query.Agent, modules: NavigatorModules.Steering);
            try
            {
                var steering = actor.Steering!;
                steering.ConfigureAcquisitionMode(mode);
                steering.BrakingPower = (Fixed64)65536;
                if (regional)
                    steering.WaypointTolerance = Fixed64.Zero;
                actor.ApplyGuidedTrekRequest(query);
                for (int i = 0; i < 32 && actor.Position.X < Fixed64.Two + progress; i++)
                    Step();
                Assert.Equal(Fixed64.Two + progress, actor.Position.X);

                // Change a cost past the blind corner. The first corridor is still clear.
                ChangeCost(context, 3, Fixed64.Two);
                for (int i = 0; i < 128 && steering.ShouldMove; i++)
                {
                    var before = actor.Position;
                    Step();
                    if (before.X < (Fixed64)7)
                        Assert.True(actor.Position.X >= before.X, $"Reversed from {before} to {actor.Position}");
                }
                Assert.True(steering.IsAtDestination);
            }
            finally
            {
                actor.Reset();
            }

            void Step()
            {
                context.Simulate();
                actor.Simulate(Fixed64.Quarter);
                actor.AcceptPosition(actor.RequestedFramePosition);
                context.LateSimulate();
            }
        }
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.AStar, false)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.FlowField, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.AStar, true)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.FlowField, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField, true)]
#endif
    public void RestoringMidStrideKeepsForwardProgress(
        NavigationAcquisitionMode mode, PathAlgorithm algorithm, bool memoryPack)
    {
        foreach (bool standalone in new[] { false, true })
        {
            // The bend prevents direct travel from concealing a return to the source.
            using var context = CreateBend(out var route);
            var query = new PathQuery(route.Start, route.End, route.Agent, route.AreaPolicy,
                route.Traversal, algorithm, route.Budget, allowTransitions: false);
            var start = new Vector3d(2, 0, 2);
            var body = new MockSteerAgent(start) { NavigationProfile = query.Agent };
            var actor = new TestNavigator(context);
            if (!standalone)
                actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, start,
                    query.Agent, modules: NavigatorModules.Steering);
            var steering = standalone ? new NavSteering(context) : actor.Steering!;
            try
            {
                steering.ConfigureAcquisitionMode(mode);
                steering.BrakingPower = (Fixed64)65536;
                steering.WaypointTolerance = Fixed64.Zero;
                if (standalone)
                    steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
                else
                    actor.ApplyGuidedTrekRequest(query);
                for (int i = 0; i < 32 && body.Position == start; i++)
                    Step();
                var saved = start + Vector3d.Right * Fixed64.Quarter;
                Assert.Equal(saved, body.Position);
                Assert.True(steering.HasNavigationGuidance);
                Chronicler.IRecordable session = standalone ? steering : actor;
                var record = SerializationUtility.SerializeRecord(session, memoryPack);
                if (standalone && algorithm == PathAlgorithm.FlowField)
                {
                    var invalid = SerializationUtility.SetPayloadValue(record, memoryPack, (byte)2, "ResumeLeg");
                    Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(session, invalid, memoryPack));
                    Assert.True(steering.HasNavigationGuidance);
                }
                SerializationUtility.PopulateRecord(session, record, memoryPack);
                Assert.False(steering.HasNavigationGuidance);
                // Saving again before the first heading must preserve the chance to resume.
                var second = SerializationUtility.SerializeRecord(session, memoryPack);
                SerializationUtility.PopulateRecord(session, second, memoryPack);
                for (int i = 0; i < 32 && body.Position == saved; i++)
                    Step();
                Assert.Equal(saved + Vector3d.Right * Fixed64.Quarter, body.Position);
            }
            finally
            {
                if (standalone)
                    steering.StopMove();
                else
                    actor.Reset();
            }

            void Step()
            {
                if (standalone)
                {
                    StepWalker(context, steering, body);
                    return;
                }
                context.Simulate();
                actor.Simulate(Fixed64.Quarter);
                actor.AcceptPosition(actor.RequestedFramePosition);
                body.Position = actor.Position;
                context.LateSimulate();
            }
        }
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate)]
    [InlineData(NavigationAcquisitionMode.Scheduled)]
    public void RestoringBeforeAcceptingTheSourceKeepsTheReturn(NavigationAcquisitionMode mode)
    {
        using var context = CreateBend(out var route);
        var offset = Vector3d.Right * Fixed64.Quarter;
        var start = new Vector3d(2, 0, 2);
        var body = new MockSteerAgent(start + offset) { NavigationProfile = route.Agent };
        var query = new PathQuery(new NavigationEndpoint(route.Start.Position + offset, "bend"),
            route.End, route.Agent, route.AreaPolicy, route.Traversal, PathAlgorithm.AStar,
            route.Budget, allowTransitions: false);
        var steering = new NavSteering(context) { WaypointTolerance = Fixed64.Zero };
        steering.ConfigureAcquisitionMode(mode);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            // This foot coincides with the mid-stride checkpoint, but the host has
            // rejected every proposal to reach the first anchor of this new order.
            for (int i = 0; i < 32 && !steering.HasNavigationGuidance; i++)
            {
                context.Simulate();
                steering.Simulate(body, out _);
                context.LateSimulate();
            }
            Assert.Equal(route.Start.Position, steering.ApproachTarget);
            var record = SerializationUtility.SerializeRecord(steering, false);
            SerializationUtility.PopulateRecord(steering, record, false);
            for (int i = 0; i < 32 && body.Position == start + offset; i++)
                StepWalker(context, steering, body);
            Assert.Equal(start, body.Position);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, false)]
    [InlineData(NavigationAcquisitionMode.Immediate, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, true)]
    public void RejoinPastBlockedBendUsesAcceptedFoot(NavigationAcquisitionMode mode, bool standalone)
    {
        using var context = CreateBend(out var query);
        var profile = query.Agent;
        var down = Vector3d.Down * Fixed64.Half;
        var start = query.Start.Position - down;
        var end = query.End.Position - down;
        var body = new MockSteerAgent(start) { NavigationProfile = profile };
        var actor = new TestNavigator(context);
        if (!standalone)
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, start, profile, modules: NavigatorModules.Steering);
        var steering = standalone ? new NavSteering(context) : actor.Steering!;
        try
        {
            steering.ConfigureAcquisitionMode(mode);
            steering.BrakingPower = (Fixed64)65536;
            if (standalone)
                steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            else
                actor.ApplyGuidedTrekRequest(query);
            for (int i = 0; i < 32 && !steering.HasNavigationGuidance; i++)
                Step(start);
            var bend = new Vector3d(8, 0, 2);
            Assert.Equal(bend + down, steering.ApproachTarget);

            // A push into the side bay leaves the old bend behind a wall.
            var pushed = Bay;
            Step(pushed);
            Step();
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
            var join = pushed - Vector3d.Right;
            Step(pushed);
            Assert.Equal(join + down, steering.ApproachTarget);
            Step(pushed - Vector3d.Right / 16);
            Assert.Equal(join + down, steering.ApproachTarget);
            for (int i = 0; i < 8 && body.Position != join; i++)
            {
                Step();
                Assert.Equal(pushed.Z, body.Position.Z);
            }
            Assert.Equal(join, body.Position);
            Step();
            Assert.Equal(end + down, steering.ApproachTarget);
            Assert.Equal(query.Start.Position, steering.CurrentQuery!.Value.Start.Position);
            for (int i = 0; i < 48 && !steering.IsAtDestination; i++)
                Step();
            Assert.True(steering.IsAtDestination);
        }
        finally
        {
            if (standalone)
                steering.StopMove();
            else
                actor.Reset();
        }

        void Step(Vector3d? accepted = null)
        {
            context.Simulate();
            if (standalone)
            {
                steering.Simulate(body, out _);
                var proposal = body.Position + steering.SuggestDisplacement(Fixed64.Eighth);
                var pose = accepted ?? proposal;
                body.Velocity = (pose - body.Position) * context.InvDeltaTime;
                body.Position = pose;
            }
            else
            {
                actor.Simulate(Fixed64.Eighth);
                actor.AcceptPosition(accepted ?? actor.RequestedFramePosition);
                body.Position = actor.Position;
            }
            context.LateSimulate();
        }
    }

    [Fact]
    public void PreviewSharesOneBudgetAndLeavesBothCursorsAlone()
    {
        using var context = CreateBend(out var query);
        var guides = context.Guides;
        Assert.Equal(NavigationGuideStatus.Success, guides.RequestGuide(query, out var first));
        using var guide = first!.Value;
        Assert.Equal(NavigationGuideStatus.Success, guides.RequestGuide(query, out var second));
        using var peer = second!.Value;
        Assert.Equal(NavigationGuideStatus.Success, guide.TryAdvanceStep());
        var foot = Bay + Vector3d.Down * Fixed64.Half;

        Assert.Equal(NavigationGuideStatus.Success, guides.FindAStarReturn(query, guide, foot, out var target, out var past));
        Assert.True(past);
        Assert.Equal(foot - Vector3d.Right, target);
        int used = context.Pathing.ImmediateRayWorkspace.WorkMeter.TraceIntervals;
        Assert.True(used > 1);
        Assert.Equal(NavigationGuideStatus.Success, Preview(used));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, Preview(used - 1));
        Assert.Equal(NavigationGuideStatus.Stale, Preview(used, new NavigationAreaPolicyKey("road", 2)));

        // The same foot can lose its map or end up on a disconnected island.
        Assert.Equal(NavigationGuideStatus.Success, guides.FindAStarReturn(query, guide, query.End.Position,
            out var exact, out bool atEnd));
        Assert.True(atEnd);
        Assert.Equal(query.End.Position, exact);
        var island = new Vector3d(2, 0, 9) + Vector3d.Down * Fixed64.Half;
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, guides.FindAStarReturn(query, guide, island, out _, out _));
        Assert.Equal(NavigationGuideStatus.InvalidStart, guides.FindAStarReturn(query, guide, island + Vector3d.Left, out _, out _));

        Assert.Equal(NavigationGuideStatus.Success, guide.GetCurrentStage(out var before, out var bend));
        Assert.True(guide.TryGetNextOrdinaryPoint(out var next));
        var pins = new List<NavigationWorldGraphLease>();
        try
        {
            for (int i = 0; i < context.Settings.MaxConcurrentSnapshotLeases; i++)
            {
                var pin = context.Pathing.NavigationGraphStore.TryAcquire();
                if (pin == null)
                    break;
                pins.Add(pin);
            }
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, guides.FindSurfaceReturn(query, before,
                bend, next, foot, out _, out _));
        }
        finally
        {
            foreach (var pin in pins)
                pin.Dispose();
        }
        Assert.Equal(1, guide.CurrentStepIndex);
        Assert.Equal(0, peer.CurrentStepIndex);
        guide.Dispose();
        Assert.Equal(NavigationGuideStatus.Stale, Preview(used));
        Assert.Equal(NavigationGuideStatus.Success, peer.Status);

        NavigationGuideStatus Preview(int intervals, NavigationAreaPolicyKey? key = null)
        {
            var limited = new PathQuery(query.Start, query.End, query.Agent, key ?? query.AreaPolicy,
                query.Traversal, query.Algorithm, new NavigationWorkBudget(65536, 256, 256, 4096, 4096,
                    0, 0, 0, intervals, 4096, 64), false, arrivalRadius: query.ArrivalRadius);
            return guides.FindAStarReturn(limited, guide, foot, out _, out _);
        }
    }

    [Fact]
    public void AnEqualPositionOnAnotherMapCannotBridgeTwoTraces()
    {
        var a = new NavigationCellAddress("a", default);
        var b = new NavigationCellAddress("b", default);
        var first = Ray(a, a);
        Assert.Equal(NavigationRayStatus.Success, TrailblazerGuideService.ResolveJoin(first, Ray(a, a), a));
        Assert.Equal(NavigationRayStatus.Blocked, TrailblazerGuideService.ResolveJoin(first, Ray(b, a), a));
        Assert.Equal(NavigationRayStatus.Blocked, TrailblazerGuideService.ResolveJoin(Ray(b, a), Ray(a, a), a));
        Assert.Equal(NavigationRayStatus.Blocked, TrailblazerGuideService.ResolveJoin(Ray(a, b), Ray(b, a), a));

        static NavigationRayResult Ray(NavigationCellAddress start, NavigationCellAddress end) =>
            new(NavigationRayStatus.Success, start, end, default, true);
    }

    [Fact]
    public void CostlyLegCannotBeSkippedByALocalReturn()
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var query);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(query, out var result));
        using var guide = result!.Value;
        Assert.Equal(NavigationGuideStatus.Success, guide.TryAdvanceStep());
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired,
            context.Guides.FindAStarReturn(query, guide, query.Start.Position, out _, out _));
        Assert.Equal(1, guide.CurrentStepIndex);
    }

    [Fact]
    public void ChangedPolicyWaitsForATurnAndAnOverrideCannotClaimTheJoin()
    {
        using var context = CreateBend(out var query);
        var body = new MockSteerAgent(query.Start.Position + Vector3d.Up * Fixed64.Half) { NavigationProfile = query.Agent };
        var steering = new RedirectedSteering(context);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            Step();
            body.Position = Bay;
            Step();
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
            steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
            int checks = steering.StuckChecks;
            Step();
            Assert.True(steering.IsAwaitingGuidance);
            Assert.Equal(checks, steering.StuckChecks);

            steering.Origin = Bay - Vector3d.Right + Vector3d.Down * Fixed64.Half;
            Step();
            Assert.Equal(NavigationGuideStatus.Stale, steering.LastMovementStatus);
            Assert.Null(steering.ApproachTarget);
            steering.Origin = null;
            steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
            Step();
            Assert.Equal(Bay - Vector3d.Right + Vector3d.Down * Fixed64.Half, steering.ApproachTarget);
            Assert.Equal(0, context.Guides.Scheduler.LastFrameOperationCount);

            // Physical displacement to a disconnected, valid floor requires a new route.
            body.Position = new Vector3d(2, 0, 9);
            Step();
            Assert.False(steering.HasNavigationGuidance);
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
        }
        finally
        {
            steering.StopMove();
        }

        void Step()
        {
            context.Simulate();
            steering.Simulate(body, out _);
            steering.SuggestDisplacement(Fixed64.Eighth);
            context.LateSimulate();
        }
    }

    private sealed class RedirectedSteering(TrailblazerWorldContext context) : NavSteering(context)
    {
        internal Vector3d? Origin { get; set; }
        internal int StuckChecks { get; private set; }

        internal void RequestReplacement() => _shouldRequestPathThisFrame = true;

        protected override Vector3d FindTargetDirection(Vector3d position, out NavigationTransitionInstruction? pending) =>
            base.FindTargetDirection(Origin ?? position, out pending);

        protected override bool CheckStuckStatus(Vector3d position, Fixed64 speed, Fixed64 threshold)
        {
            StuckChecks++;
            return base.CheckStuckStatus(position, speed, threshold);
        }
    }

    private static PathQuery Flight(PathQuery ground)
    {
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Quarter),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Gas, TraversalCapability.Fly);
        var start = ground.Start.Position + Vector3d.Up / 4;
        return new PathQuery(new NavigationEndpoint(start, "bend"),
            new NavigationEndpoint(start + Vector3d.Right * 2, "bend"), profile, ground.AreaPolicy,
            new TraversalIntent(TraversalMedium.Gas, TraversalMedia.Gas), PathAlgorithm.AStar, ground.Budget, false,
            arrivalRadius: ground.ArrivalRadius);
    }

    [Fact]
    public void ChangingMediumBeforeSavingDropsWalkingProgress()
    {
        using var context = CreateBend(out var ground);
        var profile = new NavigationAgentProfile(ground.Agent.Shape, Fixed64.One, Fixed64.One,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Fly);
        var query = new PathQuery(ground.Start, ground.End, profile, ground.AreaPolicy, ground.Traversal,
            PathAlgorithm.AStar, ground.Budget, allowTransitions: false);
        var actor = new TestNavigator(context);
        actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, new Vector3d(2, 0, 2),
            profile, modules: NavigatorModules.Steering);
        try
        {
            actor.ApplyGuidedTrekRequest(query);
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            actor.AcceptPosition(actor.RequestedFramePosition);
            context.LateSimulate();
            Assert.Equal(Fixed64.Two + Fixed64.Quarter, actor.Position.X);
            actor.SetTrekCondition(medium: TraversalMedium.Gas);
            Assert.True(actor.Steering!.HasNavigationGuidance);
            var checkpoint = SerializationUtility.SerializeRecord(actor, false);
            SerializationUtility.PopulateRecord(actor, checkpoint, false);
            Assert.Equal(TraversalMedium.Gas, actor.Steering.CurrentQuery!.Value.Traversal.StartMedium);
        }
        finally
        {
            actor.Reset();
        }
    }

    [Fact]
    public void SavingAnInterruptedFlightDoesNotRequestAWalkingResume()
    {
        using var context = CreateBend(out var ground, media: TraversalMedia.Gas);
        var query = Flight(ground);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new NavSteering(context) { WaypointTolerance = Fixed64.Zero };
        steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Gas);
            for (int i = 0; i < 32 && body.Position.X == Fixed64.Two; i++)
                StepWalker(context, steering, body);
            Assert.Equal(Fixed64.Two + Fixed64.Quarter, body.Position.X);
            ChangeCost(context, 3, Fixed64.Two, flight: true);
            StepWalker(context, steering, body);
            Assert.True(steering.IsAwaitingGuidance);

            var checkpoint = SerializationUtility.SerializeRecord(steering, false);
            var invalid = SerializationUtility.SetPayloadValue(checkpoint, false, (byte)2, "ResumeLeg");
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(steering, invalid, false));
            Assert.True(steering.IsAwaitingGuidance);
            SerializationUtility.PopulateRecord(steering, checkpoint, false);
            for (int i = 0; i < 32 && steering.IsAwaitingGuidance; i++)
                StepWalker(context, steering, body);
            Assert.True(steering.HasNavigationGuidance);
            Assert.Equal(TraversalMedium.Gas, steering.CurrentQuery!.Value.Traversal.StartMedium);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Fact]
    public void ARefusedFlightStepDoesNotScheduleAWalkingProjection()
    {
        using var context = CreateBend(out var ground, media: TraversalMedia.Gas);
        var query = Flight(ground);
        var profile = query.Agent;
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = profile, Velocity = Vector3d.Right };
        var peer = new MockSteerAgent(body.Position + Vector3d.Right * Fixed64.Half) { NavigationProfile = profile };
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(peer));
        var steering = new NavSteering(context);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Gas);
            context.Simulate();
            steering.Simulate(body, out _);
            Assert.True(steering.HasNavigationGuidance, steering.LastAcquisitionStatus.ToString());
            // One trace interval fits the flight step alone. A walking return would exhaust it.
            var step = steering.SuggestDisplacement(Fixed64.Eighth);
            Assert.True(step.Z > Fixed64.Zero);
            Assert.Equal(NavigationGuideStatus.Success, steering.LastMovementStatus);
            var meter = new GuideSampleWorkMeter(new GuideSampleWorkBudget(256, 128, 8, 32, 32, 1, 1));
            Assert.True(steering.CheckStep(step, ref meter, out _));
            context.LateSimulate();

            // The host held the flyer in place. Now refuse a step out of the volume.
            body.Velocity = default;
            context.Simulate();
            steering.Simulate(body, out _);
            steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
            var travel = steering.Travel;
            Assert.False(travel.Allows(Vector3d.Forward, out _));
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
            context.LateSimulate();
            Assert.Equal(0, context.Guides.Scheduler.RetainedValidationInterestCount);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Fact]
    public void ATransitionLandingCanReturnOnlyToItsOwnOrdinaryWaypoint()
    {
        using var context = CreateBend(out var query);
        var foot = query.Start.Position;
        var here = new NavigationCellAddress("bend", new VoxelIndex(3, 1, 3));
        var landing = new NavigationAStarGuidePoint(here, foot, TraversalMedium.Solid);
        var takeoff = new NavigationAStarGuidePoint(here, foot - Vector3d.Right, TraversalMedium.Solid, 0);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindSurfaceReturn(query, takeoff, landing,
            default, foot + Vector3d.Right, out var target, out bool passed));
        Assert.False(passed);
        Assert.Equal(foot, target);
    }

    [Fact]
    public void AShortBlockedProjectionDoesNotOvershootTheWaypoint()
    {
        using var context = CreateBend(out var query);
        var address = new NavigationCellAddress("bend", new VoxelIndex(9, 1, 3));
        var bend = new NavigationAStarGuidePoint(address, query.Start.Position + Vector3d.Right * 6, TraversalMedium.Solid);
        var start = new NavigationAStarGuidePoint(new NavigationCellAddress("bend", new VoxelIndex(3, 1, 3)),
            query.Start.Position, TraversalMedium.Solid);
        var foot = bend.Position - Vector3d.Right / 8 + Vector3d.Forward * 6;
        Assert.Equal(NavigationGuideStatus.InvalidStart, context.Guides.FindSurfaceReturn(query, start, bend,
            default, foot - Vector3d.Forward * 10, out _, out _));
    }

    [Fact]
    public void RecoveryUsesOneRadiusAheadWhenTheProjectionWouldCrossACostlyCell()
    {
        using var context = CreateBend(out var query, toll: true);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(query, out var result));
        using var guide = result!.Value;
        Assert.Equal(NavigationGuideStatus.Success, guide.TryAdvanceStep());
        var foot = new Vector3d(10, 0, 5) + Vector3d.Down / 2 + Vector3d.Forward * Fixed64.FromFraction(31, 64);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindAStarReturn(query, guide, foot,
            out var target, out bool passed));
        Assert.True(passed);
        Assert.Equal(foot - Vector3d.Right * 2 + Vector3d.Forward * query.Agent.Shape.Radius, target);
        Assert.Equal(1, guide.CurrentStepIndex);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WalkerJustShortOfABendCanLineUpBeforePassingThePost(bool alongX)
    {
        using var context = CreateBend(out var route);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var query = new PathQuery(route.Start, route.End, profile, route.AreaPolicy,
            route.Traversal, route.Algorithm, route.Budget, false);
        var corner = new Vector3d(8, 0, 2) + Vector3d.Down / 2;
        var forward = alongX ? Vector3d.Left : Vector3d.Forward;
        var side = alongX ? Vector3d.Forward : Vector3d.Left;
        var from = new NavigationAStarGuidePoint(new NavigationCellAddress("bend", new VoxelIndex(9, 1, 3)),
            corner + forward / 2, TraversalMedium.Solid);
        var end = new NavigationAStarGuidePoint(new NavigationCellAddress("bend",
            alongX ? new VoxelIndex(8, 1, 3) : new VoxelIndex(9, 1, 4)), corner + forward, TraversalMedium.Solid);
        var alignment = corner + forward / 4;
        var foot = alignment + side * Fixed64.FromFraction(3, 8);

        // The diagonal to the endpoint clips the missing cell at (7, 3).
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindSurfaceReturn(query, from, end, default,
            foot, out var target, out bool passed));
        Assert.False(passed);
        Assert.Equal(foot + (from.Position - foot) / 4, target);

        CheckOneIntervalShort(from, foot);

        // Accepting part of the correction does not count as passing the bend.
        var clipped = foot + (target - foot) / 8;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindSurfaceReturn(query, from, end, default,
            clipped, out target, out passed));
        Assert.False(passed);
        Assert.Equal(clipped + (from.Position - clipped) / 4, target);
        var join = target;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindSurfaceReturn(query, from, end, default,
            join, out target, out passed));
        Assert.False(passed);
        Assert.Equal(end.Position, target);

        // Already tangent to the post, even the short diagonal penetrates it.
        var tangent = alignment + side / 2;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindSurfaceReturn(query, from, end, default,
            tangent, out target, out passed));
        Assert.Equal(alignment, target);
        Assert.False(passed);
        CheckOneIntervalShort(from, tangent);

        // Level with the start, only the perpendicular approach is distinct.
        var level = new NavigationAStarGuidePoint(from.Address, alignment, TraversalMedium.Solid);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindSurfaceReturn(query, level, end, default,
            foot, out target, out passed));
        Assert.Equal(alignment, target);
        Assert.False(passed);
        CheckOneIntervalShort(level, foot);

        void CheckOneIntervalShort(NavigationAStarGuidePoint source, Vector3d position)
        {
            int intervals = context.Pathing.ImmediateRayWorkspace.WorkMeter.TraceIntervals;
            var limited = new PathQuery(route.Start, route.End, profile, route.AreaPolicy,
                route.Traversal, route.Algorithm, new NavigationWorkBudget(65536, 256, 256, 4096, 4096,
                    0, 0, 0, intervals - 1, 4096, 64), false);
            Assert.Equal(NavigationGuideStatus.BudgetExceeded, context.Guides.FindSurfaceReturn(limited, source, end,
                default, position, out _, out _));
        }
    }

    [Fact]
    public void AlignmentBeforeALegIsLocalAndCannotBypassAnAction()
    {
        var start = new NavigationAStarGuidePoint(default, Vector3d.Zero, TraversalMedium.Solid);
        var end = new NavigationAStarGuidePoint(default, Vector3d.Right, TraversalMedium.Solid);
        var diagonal = new NavigationAStarGuidePoint(default, Vector3d.Forward + Vector3d.Right, TraversalMedium.Solid);
        var action = new NavigationAStarGuidePoint(default, default, TraversalMedium.Solid, 0);
        var foot = Vector3d.Left + Vector3d.Forward;
        var tick = Fixed64.FromRaw(1);
        Assert.False(TrailblazerGuideService.TryApproachCorner(Vector3d.Forward, Vector3d.Right * tick, out _));
        Assert.False(TrailblazerGuideService.TryApproachCorner(Vector3d.Right, Vector3d.Forward * tick, out _));
        Assert.False(TrailblazerGuideService.TryApproachCorner(Vector3d.Right * tick, Vector3d.Forward, out _));
        Assert.False(TrailblazerGuideService.TryApproachCorner(Vector3d.Forward * tick, Vector3d.Right, out _));
        Assert.True(CanAlign(foot, start, end));
        Assert.False(CanAlign(foot + Vector3d.Left * tick, start, end));
        Assert.False(CanAlign(foot + Vector3d.Forward * tick, start, end));
        Assert.False(CanAlign(Vector3d.Left, start, end));
        Assert.False(CanAlign(Vector3d.Forward + Vector3d.Right * tick, start, end));
        Assert.False(CanAlign(foot, start, start));
        Assert.False(CanAlign(foot, action, end));
        Assert.False(CanAlign(foot, start, diagonal));

        static bool CanAlign(Vector3d position, NavigationAStarGuidePoint from, NavigationAStarGuidePoint to) =>
            TrailblazerGuideService.TryAlignBeforeLeg(position, from, to, Fixed64.Half, out _);
    }

    [Fact]
    public void PointBodySpendsTheRemainingBudgetOnTheWaypoint()
    {
        using var context = CreateBend(out var query, toll: true);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var point = new PathQuery(query.Start, query.End, profile, query.AreaPolicy,
            query.Traversal, query.Algorithm, new NavigationWorkBudget(65536, 256, 256, 4096, 4096,
                0, 0, 0, 22, 4096, 64), false);
        var bend = new NavigationAStarGuidePoint(new NavigationCellAddress("bend", new VoxelIndex(9, 1, 3)),
            query.Start.Position + Vector3d.Right * 6, TraversalMedium.Solid);
        var next = new NavigationAStarGuidePoint(new NavigationCellAddress("bend", new VoxelIndex(9, 1, 11)),
            query.End.Position, TraversalMedium.Solid);
        var foot = new Vector3d(10, 0, 5) + Vector3d.Down / 2 + Vector3d.Forward / 8;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.FindSurfaceReturn(point, default, bend, next,
            foot, out var target, out bool passed));
        Assert.True(passed);
        Assert.Equal(next.Position, target);
        // Six intervals to reject the toll and sixteen for the diagonal to the waypoint.
        Assert.Equal(22, context.Pathing.ImmediateRayWorkspace.WorkMeter.TraceIntervals);
    }

    [Fact]
    public void AnExhaustedReturnBudgetDefersFreshWork()
    {
        using var context = CreateBend(out var query);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new NavSteering(context);
        var unsimplified = new PathQuery(query.Start, query.End, query.Agent, query.AreaPolicy,
            query.Traversal, query.Algorithm, new NavigationWorkBudget(65536, 256, 256, 4096, 4096,
                0, 0, 0, 1, 4096, 0), false, arrivalRadius: query.ArrivalRadius);
        try
        {
            steering.ApplyGuidedTrekRequest(unsimplified, body, TraversalMedium.Solid);
            Step();
            Assert.True(steering.HasNavigationGuidance);
            body.Position = Bay;
            Step();
            Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
            Step();
            Assert.Equal(NavigationGuideStatus.BudgetExceeded, steering.LastMovementStatus);
            Assert.False(steering.HasNavigationGuidance);
            Assert.Equal(query.Start.Position, steering.CurrentQuery!.Value.Start.Position);
            Step();
            Assert.Equal(Bay + Vector3d.Down / 2, steering.CurrentQuery!.Value.Start.Position);
        }
        finally
        {
            steering.StopMove();
        }

        void Step()
        {
            context.Simulate();
            steering.Simulate(body, out _);
            steering.SuggestDisplacement(Fixed64.Eighth);
            context.LateSimulate();
        }
    }

    [Fact]
    public void LocalCorrectionIsLimitedToTheInteriorOfAnOrdinaryAxialLeg()
    {
        var start = new NavigationAStarGuidePoint(default, Vector3d.Zero, TraversalMedium.Solid);
        var end = new NavigationAStarGuidePoint(default, Vector3d.Right * 2, TraversalMedium.Solid);
        var foot = Vector3d.Right + Vector3d.Forward;
        Assert.True(TrailblazerGuideService.TryLocalReturn(foot, start, end, Fixed64.Half, out var target));
        Assert.Equal(Vector3d.Right, target);
        Assert.False(TrailblazerGuideService.TryLocalReturn(foot, start, end, Fixed64.Quarter, out _));
        Assert.False(TrailblazerGuideService.TryLocalReturn(start.Position, start, end, Fixed64.Half, out _));
        Assert.False(TrailblazerGuideService.TryLocalReturn(end.Position, start, end, Fixed64.Half, out _));

        var diagonal = new NavigationAStarGuidePoint(default, foot, TraversalMedium.Solid);
        var action = new NavigationAStarGuidePoint(default, default, TraversalMedium.Solid, 0);
        var flight = new NavigationAStarGuidePoint(default, end.Position, TraversalMedium.Gas);
        Assert.False(TrailblazerGuideService.TryLocalReturn(foot, start, diagonal, Fixed64.Half, out _));
        Assert.False(TrailblazerGuideService.TryLocalReturn(foot, action, end, Fixed64.Half, out _));
        Assert.False(TrailblazerGuideService.TryLocalReturn(foot, start, flight, Fixed64.Half, out _));
    }

    [Fact]
    public void LateralOverlapIsExactEvenWhenTheDiameterExceedsFixed64()
    {
        var origin = new Vector3d(Fixed64.MinValue, Fixed64.Zero, Fixed64.Zero);
        var from = new NavigationAStarGuidePoint(default, origin, TraversalMedium.Solid);
        var to = new NavigationAStarGuidePoint(default, origin + Vector3d.Forward * 2, TraversalMedium.Solid);
        var foot = new Vector3d(Fixed64.MaxValue, Fixed64.Zero, Fixed64.One);

        // The two extreme coordinates are one raw unit farther apart than twice MaxValue.
        Assert.False(TrailblazerGuideService.TryLocalReturn(foot, from, to, Fixed64.MaxValue, out _));
        foot -= Vector3d.Right * Fixed64.FromRaw(1);
        Assert.True(TrailblazerGuideService.TryLocalReturn(foot, from, to, Fixed64.MaxValue, out var join));
        Assert.Equal(origin + Vector3d.Forward, join);
    }

    [Fact]
    public void ARefusedCorrectionEscalatesOnceAndNeverAdvancesTheCursor()
    {
        using var context = CreateBend(out var query);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new NavSteering(context);
        try
        {
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            Sample(body.Position);
            Sample(new Vector3d(8, 0, 2));
            var pushed = Bay - Vector3d.Right * Fixed64.FromFraction(3, 8);
            var join = pushed - Vector3d.Right * Fixed64.FromFraction(5, 8) + Vector3d.Down / 2;
            Sample(pushed, refuse: true);
            Assert.Equal(query.End.Position, steering.ApproachTarget);
            Sample(pushed, refuse: true);
            Assert.Equal(join, steering.ApproachTarget);
            Sample(pushed, refuse: true);
            Assert.Equal(join, steering.ApproachTarget);
            Sample(pushed);
            Assert.Equal(query.End.Position, steering.ApproachTarget);
            Assert.False(steering.IsAtDestination);
        }
        finally
        {
            steering.StopMove();
        }

        void Sample(Vector3d root, bool refuse = false)
        {
            body.Position = root;
            context.Simulate();
            steering.Simulate(body, out _);
            if (refuse)
            {
                // Residual velocity can carry a motor into the lip of the bay.
                var travel = steering.Travel;
                Assert.False(travel.Allows(-Vector3d.Forward / 8, out var retry));
                Assert.Equal(Vector3d.Zero, retry);
                Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
            }
            context.LateSimulate();
        }
    }

    private static void StepWalker(TrailblazerWorldContext context, NavSteering steering, MockSteerAgent body)
    {
        context.Simulate();
        steering.Simulate(body, out _);
        var step = steering.SuggestDisplacement(Fixed64.Quarter);
        body.Position += step;
        body.Velocity = step * context.InvDeltaTime;
        context.LateSimulate();
    }

    private static void ChangeCost(TrailblazerWorldContext context, int sequence, Fixed64 cost, bool flight = false)
    {
        var cell = new NavigationCell(flight ? TraversalMedia.Gas : TraversalMedia.Solid, TraversalCapability.None, default,
            cost, Fixed64.One, Fixed64.One);
        var delta = new NavigationMapOverlayDelta("bend", cells: new[]
            { NavigationCellOverlayOperation.Set(flight ? new VoxelIndex(4, 1, 3) : new VoxelIndex(9, 1, 10), cell) });
        Assert.True(context.Pathing.Admit(new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
            new NavigationOverlayTransaction(new[] { delta })), sequence, context.FrameCount + 1)));
    }

    internal static TrailblazerWorldContext CreateBend(out PathQuery query, bool toll = false,
        TraversalMedia media = TraversalMedia.Solid)
    {
        var context = PathTestFactory.CreateContextWithGrid(new Vector3d(-1, -1, -1), new Vector3d(14, 3, 14));
        context.SetFrameRate(128);
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        var map = new NavigationMapBuilder("bend", grid!.Configuration);
        var floor = GuidedPathTestScene.Cell(media);
        for (int x = 2; x <= 9; x++)
            for (int z = 2; z <= 10; z++)
                if ((z == 2 && x <= 8) || x == 8 || (x == 9 && z >= 6) || (x == 2 && z == 9))
                    map.AddCell(new VoxelIndex(x + 1, 1, z + 1), floor);
        if (toll)
        {
            map.AddCell(new VoxelIndex(10, 1, 6), new NavigationCell(TraversalMedia.Solid, TraversalCapability.None,
                default, Fixed64.One, Fixed64.One, Fixed64.One));
            for (int z = 4; z <= 6; z++)
                map.AddCell(new VoxelIndex(11, 1, z + 1), floor);
        }
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();

        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.FromFraction(3, 8), Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var down = Vector3d.Down * Fixed64.Half;
        var start = new Vector3d(2, 0, 2);
        var end = new Vector3d(8, 0, 10);
        query = new PathQuery(new NavigationEndpoint(start + down, "bend"), new NavigationEndpoint(end + down, "bend"),
            profile, policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
            new NavigationWorkBudget(65536, 256, 256, 4096, 4096, 0, 0, 0, 1024, 4096, 64),
            allowTransitions: false, arrivalRadius: Fixed64.Eighth);
        return context;
    }
}
