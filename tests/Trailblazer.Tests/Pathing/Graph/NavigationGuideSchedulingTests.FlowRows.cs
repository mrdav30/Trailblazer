using System;
using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Fact]
    public void PublishedFlowRowsCannotReplaceTransitionInstructionsWithAPrivateTail()
    {
        using var fixture = NavigationFlowFieldCacheTestHarness.CreateLine(Fixed64.Zero);
        var complete = fixture.Complete;
        Assert.Throws<ArgumentException>(() => new NavigationFlowFieldPayload(
            complete.Key, complete.Nodes[1..], complete.AddressLookupOrdinals,
            new NavigationTransitionInstruction[1], complete.Dependencies,
            complete.FirstExcludedCost, complete.WorldChangeSequence, prefix: complete.Nodes[..1]));
    }

    [Theory]
    [InlineData(false, 20, false)]
    [InlineData(true, 20, false)]
    [InlineData(false, 19, false)]
    [InlineData(false, 20, true)]
    public void PublishedFlowRowsKeepCompleteIndependentIndexesThroughEviction(
        bool reverse, int maxExpanded, bool allowTransitions)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(lookupStepLimit: 1, operationStepLimit: 1, nodeStepLimit: 1,
                maxRetainedDescriptorBytes: 1_048_576), cells: 19, limits: CohortLimits(8, entries: 1));
        var cache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        var goal = reverse ? line.Start : line.End;
        var heading = reverse ? -Vector3d.Right : Vector3d.Right;
        var budget = new NavigationWorkBudget(4096, 4096, maxExpanded, 4096, 4096, 0, 0, 0, 0, 0, 0);
        PathQuery From(int distance) => new(
            new NavigationEndpoint(goal.Position - heading * (Fixed64)distance, goal.MapId),
            goal, line.Agent, line.AreaPolicy, line.Traversal, line.Algorithm, budget, allowTransitions);

        // First extend by a dense run, then a single new address. Reversing
        // the line inserts the new ordinals at the opposite end of the index.
        using var first = Schedule(context, From(2));
        using var second = Schedule(context, From(17));
        using var third = Schedule(context, From(18));
        Complete(context, first);
        var earliest = cache.PeekStorageCandidate(3)!;
        Complete(context, second);
        var middle = cache.PeekStorageCandidate(18)!;
        Complete(context, third);
        var latest = cache.PeekStorageCandidate(19)!;
        Assert.NotSame(earliest.AddressLookupOrdinals, middle.AddressLookupOrdinals);
        Assert.NotSame(middle.AddressLookupOrdinals, latest.AddressLookupOrdinals);
        CheckIndex(earliest, 3, split: false);
        CheckIndex(middle, 18, split: !allowTransitions);
        CheckIndex(latest, 19, split: !allowTransitions && maxExpanded > 19);

        // Replace the only reusable entry and overwrite the search workspace.
        var away = new PathQuery(goal, From(18).Start, line.Agent, line.AreaPolicy,
            line.Traversal, line.Algorithm, budget, false);
        Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(context, away));
        CheckLease(first, 2);
        CheckLease(second, 17);
        CheckLease(third, 18);
        AssertDrained(context);

        void CheckIndex(NavigationFlowFieldPayload payload, int count, bool split)
        {
            if (split)
                Assert.Same(earliest.Nodes, payload.Nodes);
            else
                Assert.Equal(count, payload.Nodes.Length);
            Assert.Equal(count, payload.AddressLookupOrdinals.Length);
            Assert.Equal(NavigationFlowFieldPayload.GetRetainedBytes(count, 0, payload.Dependencies) + (split ? 24 : 0),
                payload.RetainedBytes);
            for (int i = 0; i < count; i++)
            {
                int x = reverse ? i : 18 - i;
                var address = new NavigationCellAddress(goal.MapId!, new VoxelIndex(x, 0, 0));
                Assert.True(payload.TryGetNode(address, TraversalMedium.Solid, out var node));
                Assert.Equal((Fixed64)i, node.IntegrationCost);
            }
        }

        void CheckLease(NavigationGuideRequest ticket, int distance)
        {
            Assert.True(ticket.TryTakeFlowField(out var result));
            using var field = result!.Value;
            Assert.Equal((Fixed64)distance, field.OriginIntegrationCost);
            for (int i = distance; i > 0; i--)
            {
                Assert.Equal(NavigationGuideStatus.Success, field.TrySample(From(i).Start.Position,
                    context.Settings.GuideSampleBudget, out var sample));
                Assert.Equal(heading, sample.Heading);
            }
        }
    }
}
