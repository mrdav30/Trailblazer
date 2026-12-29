using System;
using System.Collections.Generic;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Trailblazer.Tests.Navigation.Steering;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <summary>Checks durable orders and transient route decisions across a mid-trip load.</summary>
public sealed class RouteCheckpointTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, true, false)]
    [InlineData(PathAlgorithm.AStar, false, false)]
    [InlineData(PathAlgorithm.FlowField, false, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(PathAlgorithm.AStar, true, true)]
    [InlineData(PathAlgorithm.AStar, false, true)]
    [InlineData(PathAlgorithm.FlowField, false, true)]
#endif
    public void RestoreReprovesTheRouteFromTheAcceptedFoot(PathAlgorithm algorithm, bool shortcut, bool memoryPack)
    {
        foreach (var mode in new[] { NavigationAcquisitionMode.Immediate, NavigationAcquisitionMode.Scheduled })
        {
            var uninterrupted = Replay(mode, Load.None);
            Assert.Equal(uninterrupted, Replay(mode, Load.Rejected));
            // A successful load reacquires its own route and may wait again.
            Assert.Equal(Replay(mode, Load.Valid), Replay(mode, Load.Valid));
        }

        List<Sample> Replay(NavigationAcquisitionMode mode, Load load)
        {
            using var context = algorithm == PathAlgorithm.AStar
                ? AStarReturnTests.CreateBend(out var route)
                : SpatialRecoveryTests.CreateFlowLane(2, true, out route);
            var query = shortcut
                ? new PathQuery(route.Start, route.End, route.Agent, route.AreaPolicy, route.Traversal, algorithm,
                    route.Budget, allowTransitions: false)
                : route;
            var actor = new TestNavigator(context);
            var group = shortcut ? 42 : -1;
            int arrivals = 0;
            try
            {
                actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid },
                    query.Start.Position + Vector3d.Up * Fixed64.Half, query.Agent,
                    globalId: new Guid(1, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
                var steering = actor.Steering!;
                steering.BrakingPower = (Fixed64)65536;
                steering.ConfigureAcquisitionMode(mode);
                steering.ConfigurePathRechecks(1);
                steering.Events.OnArrive += () => arrivals++;
                actor.ApplyGuidedTrekRequest(query, groupId: group);
                for (int i = 0; i < 32 && !steering.HasNavigationGuidance; i++)
                    Step(actor.Position);
                Assert.True(steering.HasNavigationGuidance);

                if (shortcut)
                {
                    for (int i = 0; i < 96 && !steering.HasLineOfSightPath; i++)
                        Step();
                    Assert.True(steering.HasLineOfSightPath);
                    Assert.False(steering.HasNavigationGuidance);
                }
                else if (algorithm == PathAlgorithm.AStar)
                {
                    var bay = new Vector3d(9, 0, 6) - Vector3d.Forward / 16;
                    Step(bay);
                    Step();
                    Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, steering.LastMovementStatus);
                    Step();
                    Assert.Equal(bay - Vector3d.Right - Vector3d.Up * Fixed64.Half, steering.ApproachTarget);
                }
                else
                {
                    var anchor = Vector3d.Right * 2;
                    Step(anchor + Vector3d.Forward * Fixed64.FromFraction(3, 8));
                    Step();
                    Assert.Equal(anchor - Vector3d.Up * Fixed64.Half, steering.ApproachTarget);
                }

                var foot = actor.FootPosition;
                Assert.NotEqual(query.Start.Position, foot);
                Assert.NotEqual(foot, steering.ApproachTarget);
                var checkpoint = SerializationUtility.SerializeRecord(actor, memoryPack);
                if (load == Load.Rejected)
                {
                    var liveQuery = steering.CurrentQuery;
                    var invalid = SerializationUtility.SetPayloadValue(checkpoint, memoryPack,
                        -1, "PathSession", "MaxLookupProbes");
                    Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(actor, invalid, memoryPack));
                    Assert.Equal(shortcut, steering.HasLineOfSightPath);
                    Assert.Equal(!shortcut, steering.HasNavigationGuidance);
                    Assert.Equal(liveQuery, steering.CurrentQuery);
                }
                else if (load == Load.Valid)
                {
                    SerializationUtility.PopulateRecord(actor, checkpoint, memoryPack);
                    Assert.False(steering.HasLineOfSightPath);
                    Assert.False(steering.HasNavigationGuidance);
                    Assert.Equal(query.WithStartState(foot, TraversalMedium.Solid), steering.CurrentQuery);
                    Assert.Equal(mode, steering.AcquisitionMode);
                    Assert.Equal(group, steering.MovementGroupID);
                }
                Assert.Equal(foot, actor.FootPosition);
                Assert.Equal(0, arrivals);

                var trace = new List<Sample>();
                for (int i = 0; i < 128 && !steering.IsAtDestination; i++)
                {
                    Step();
                    Assert.True(actor.LastCommittedCell.HasValue);
                    trace.Add(new Sample(actor.Position, steering.ApproachTarget, steering.HasNavigationGuidance,
                        steering.HasLineOfSightPath, steering.LastAcquisitionStatus, steering.LastMovementStatus,
                        steering.IsAtDestination));
                }
                Assert.True(steering.IsAtDestination);
                Assert.True((actor.FootPosition - query.End.Position).Magnitude <= (query.ArrivalRadius ?? Fixed64.Zero));
                Step();
                Assert.Equal(1, arrivals);
                return trace;
            }
            finally
            {
                actor.Reset();
            }

            void Step(Vector3d? accepted = null)
            {
                context.Simulate();
                actor.Simulate(Fixed64.Eighth);
                if (!accepted.HasValue && actor.RequestedFramePosition != actor.Position)
                    Assert.Equal(NavigationGuideStatus.Success, actor.Steering!.LastMovementStatus);
                actor.AcceptPosition(accepted ?? actor.RequestedFramePosition);
                context.LateSimulate();
            }
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
#endif
    public void RestoredOrderReacquiresFromTheReceivingWorld(PathAlgorithm algorithm, bool memoryPack)
    {
        foreach (var mode in new[] { NavigationAcquisitionMode.Immediate, NavigationAcquisitionMode.Scheduled })
        {
            using var source = CreateWorld(out var query);
            var actor = Activate(source, query);
            object saved;
            try
            {
                actor.Steering!.ConfigureAcquisitionMode(mode);
                actor.ApplyGuidedTrekRequest(query);
                // Hold the accepted foot fixed so the original cache key stays eligible.
                FirstProposal(source, actor);
                Assert.True(actor.Steering.HasNavigationGuidance);
                saved = SerializationUtility.SerializeRecord(actor, memoryPack);
            }
            finally
            {
                actor.Reset();
            }

            var warm = Restore(source, true);
            using var first = CreateWorld(out _);
            using var second = CreateWorld(out _);
            var cold = Restore(first, false);
            Assert.Equal(cold, Restore(second, false));
            Assert.Equal(warm.Proposal, cold.Proposal);

            (int Frames, Vector3d Proposal) Restore(TrailblazerWorldContext world, bool warmCache)
            {
                var shell = Activate(world, query);
                try
                {
                    var astar = world.Pathing.NavigationAStarAdmissionGate.PayloadCache;
                    var flow = world.Pathing.NavigationFlowAdmissionGate.PayloadCache;
                    var diagnostics = algorithm == PathAlgorithm.AStar ? astar.AcquisitionDiagnostics : flow.AcquisitionDiagnostics;
                    long builds = diagnostics.BuildStarts;
                    long hits = diagnostics.CacheCheckoutHits;
                    SerializationUtility.PopulateRecord(shell, saved, memoryPack);
                    Assert.Equal(warmCache ? 1 : 0, astar.Count + flow.Count);
                    Assert.Equal(0, astar.ActiveLeaseCount + flow.ActiveLeaseCount);
                    Assert.Equal(0, world.Guides.Scheduler.RetainedRequestCount);
                    Assert.False(shell.Steering!.HasNavigationGuidance);
                    Assert.Equal(mode, shell.Steering.AcquisitionMode);
                    Assert.Equal(query.Start.Position, shell.FootPosition);
                    var result = FirstProposal(world, shell);
                    Assert.Equal(warmCache ? 0L : 1L, diagnostics.BuildStarts - builds);
                    Assert.Equal(warmCache ? 1L : 0L, diagnostics.CacheCheckoutHits - hits);
                    return result;
                }
                finally
                {
                    shell.Reset();
                }
            }
        }

        TrailblazerWorldContext CreateWorld(out PathQuery route) => algorithm == PathAlgorithm.AStar
            ? AStarReturnTests.CreateBend(out route)
            : SpatialRecoveryTests.CreateFlowLane(2, true, out route);

        static TestNavigator Activate(TrailblazerWorldContext world, PathQuery query)
        {
            var actor = new TestNavigator(world);
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid },
                query.Start.Position + Vector3d.Up * Fixed64.Half, query.Agent,
                globalId: new Guid(1, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
            actor.Steering!.BrakingPower = (Fixed64)65536;
            return actor;
        }

        static (int Frames, Vector3d Proposal) FirstProposal(TrailblazerWorldContext world, TestNavigator actor)
        {
            for (int frame = 1; frame <= 32; frame++)
            {
                world.Simulate();
                actor.Simulate(Fixed64.Eighth);
                var proposal = actor.RequestedFramePosition;
                actor.AcceptPosition(actor.Position);
                world.LateSimulate();
                if (proposal != actor.Position)
                    return (frame, proposal);
            }
            throw new InvalidOperationException("The order never proposed movement.");
        }
    }

    private enum Load { None, Rejected, Valid }

    private readonly record struct Sample(Vector3d Position, Vector3d? Target, bool Guided,
        bool Direct, NavigationGuideStatus? Acquisition, NavigationGuideStatus? Movement, bool Arrived);
}
