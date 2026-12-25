using System;
using System.Collections.Generic;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TopDownFormationRecordMustMatchItsGroupAndDestinationLayer(bool memoryPack)
    {
        using var context = CreateScene(portal: false);
        using var left = new Host(context, new Vector2d(0, 1), Fixed64.Quarter);
        using var right = new Host(context, new Vector2d(2, 1), Fixed64.Quarter, alternateId: true);
        foreach (var actor in new[] { left, right })
            Assert.Equal(NavigationGuideStatus.Success,
                actor.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, PathAlgorithm.AStar, Budget, groupId: 9));
        var record = SerializationUtility.SerializeRecord(right, memoryPack);
        Step(context, right);
        Step(context, right);
        var position = right.Pose.Center;
        Assert.True(position.X > Fixed64.Two);
        object[] invalid =
        [
            SerializationUtility.SetPayloadValue(record, memoryPack, -1, "Trek", "MovementGroupId"),
            SerializationUtility.SetPayloadValue(record, memoryPack, Fixed64.One, "Trek", "ArrivalRadius"),
            SerializationUtility.SetPayloadValue(record, memoryPack, "elsewhere", "FormationMap"),
            SerializationUtility.SetPayloadValue(record, memoryPack, 2, "FormationY")
        ];
        foreach (var payload in invalid)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(right, payload, memoryPack));
            Assert.Equal(position, right.Pose.Center);
            Assert.Equal(9, right.MovementGroupId);
            Assert.Equal(NavigationGuideStatus.Success, right.GuidanceStatus);
        }
        CompleteJourneys(context, left, right, frameLimit: 20);
        Assert.Equal(Cell(4, 1), right.LastCommittedCell!.Value.Address);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void TopDownBlockedLegCannotBeReusedAfterAPushIntoAHole(PathAlgorithm algorithm)
    {
        using var context = CreateScene(portal: false);
        var start = new Vector2d(2, 1);
        var hole = new Vector2d(2, 0);
        using var actor = new Host(context, start, Fixed64.Quarter, modules: NavigatorModules.Steering);
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, algorithm, Budget));
        Assert.Equal(start, Step(start)); // Consume the source.
        var target = start + Vector2d.Right * Fixed64.Quarter;
        Assert.Equal(target, Step(start));
        Assert.Equal(NavigationStepOutcome.Blocked, actor.LastStepOutcome);
        Assert.Equal(target, Step(hole));
        Assert.Equal(NavigationStepOutcome.Deflected, actor.LastStepOutcome);
        Assert.Equal(hole, Step(hole));

        Vector2d Step(Vector2d accepted)
        {
            context.Simulate();
            actor.Simulate(Fixed64.Quarter);
            var proposal = actor.Request.Target.Center;
            actor.Accept(accepted);
            actor.LateSimulate();
            context.LateSimulate();
            Assert.Equal(accepted, actor.Pose.Center);
            Assert.False(actor.HasArrived);
            return proposal;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void TopDownFormationReplaysAfterOnlyOneMemberCanMove(bool memoryPack, bool resize)
    {
        var uninterrupted = Run(false);
        Assert.Equal(new Vector2d(2, 1), uninterrupted[^1].Left);
        Assert.Equal(new Vector2d(4, 1), uninterrupted[^1].Right);
        Assert.Equal(uninterrupted, Run(true));

        List<(Vector2d Left, Vector2d Right, bool LeftDone, bool RightDone)> Run(bool restore)
        {
            using var context = CreateScene(portal: false);
            using var left = new Host(context, new Vector2d(0, 1), Fixed64.Quarter, modules: NavigatorModules.Steering);
            using var right = new Host(context, new Vector2d(2, 1), Fixed64.Quarter, alternateId: true,
                modules: NavigatorModules.Steering);
            var trace = new List<(Vector2d, Vector2d, bool, bool)>();
            Assert.Equal(NavigationGuideStatus.Success,
                left.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, PathAlgorithm.AStar, Budget, groupId: 9));
            Assert.Equal(NavigationGuideStatus.Success,
                right.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, PathAlgorithm.FlowField, Budget, groupId: 9));
            for (int i = 0; i < 12 && left.Pose.Center.X < Fixed64.One; i++)
                Frame(blockRight: true);
            // Both are on cell centers, but their separation is now half the original.
            Assert.Equal(Fixed64.One, left.Pose.Center.X);
            Assert.Equal(NavigationStepOutcome.Blocked, right.LastStepOutcome);
            if (restore)
            {
                var first = SerializationUtility.SerializeRecord(left, memoryPack);
                var second = SerializationUtility.SerializeRecord(right, memoryPack);
                left.CancelGuidance();
                right.CancelGuidance();
                SerializationUtility.PopulateRecord(left, first, memoryPack);
                SerializationUtility.PopulateRecord(right, second, memoryPack);
                left.PrewarmMovementGroup();
                right.PrewarmMovementGroup();
            }
            Assert.Equal(9, left.MovementGroupId);
            Assert.Equal(9, right.MovementGroupId);
            if (resize)
            {
                var smaller = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Eighth,
                    default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);
                Assert.Equal(NavigationProfileReplacementStatus.Applied, right.AcceptProfile(smaller));
            }
            // Keep the gate closed for one more frame while restored guides acquire their source.
            Frame(blockRight: true, blockLeft: true);
            for (int i = 0; i < 20 && (!left.HasArrived || !right.HasArrived); i++)
                Frame(blockRight: false);
            Assert.True(left.HasArrived && right.HasArrived);
            return trace;

            void Frame(bool blockRight, bool blockLeft = false)
            {
                context.Simulate();
                left.Simulate(Fixed64.Quarter);
                right.Simulate(Fixed64.Quarter);
                left.Accept(blockLeft ? left.Pose.Center : left.Request.Target.Center);
                right.Accept(blockRight ? right.Pose.Center : right.Request.Target.Center);
                left.LateSimulate();
                right.LateSimulate();
                context.LateSimulate();
                trace.Add((left.Pose.Center, right.Pose.Center, left.HasArrived, right.HasArrived));
            }
        }
    }
}
