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

    private enum Load { None, Rejected, Valid }

    private readonly record struct Sample(Vector3d Position, Vector3d? Target, bool Guided,
        bool Direct, NavigationGuideStatus? Acquisition, NavigationGuideStatus? Movement, bool Arrived);
}
