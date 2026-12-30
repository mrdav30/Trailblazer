using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Fact]
    public void LateOrderCannotChangeWhenAShortWaveStarts()
    {
        static int FramesToFirst(bool appendLate)
        {
            using var context = CreateContext(PathAlgorithm.AStar, out var query,
                new NavigationSchedulingSettings(operationStepLimit: 1));
            using var wave = new RepeatedOrders(context, query, 6);
            context.Simulate();
            context.Simulate();
            using var late = appendLate ? Schedule(context, query) : null;
            return Complete(context, wave.Orders[0]);
        }

        Assert.Equal(FramesToFirst(false), FramesToFirst(true));
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void WorldChangeAfterEarlyDeliveryFencesUndiscoveredReaders(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var query,
            new NavigationSchedulingSettings(operationStepLimit: 1));
        using var wave = new RepeatedOrders(context, query, 7);
        var orders = wave.Orders;
        Complete(context, orders[0]);
        Assert.False(orders[^1].InCohort);
        orders[0].Dispose();

        var grid = context.World.ActiveGrids[0];
        Assert.True(grid.TryGetVoxel(new VoxelIndex(1, 0, 0), out var voxel));
        Assert.True(grid.TryAddObstacle(voxel!, context.World.AllocateObstacleToken()));
        for (int i = 0; i < 64 && orders[^1].Status == NavigationGuideStatus.Pending; i++)
            context.Simulate();

        for (int i = 1; i < orders.Length; i++)
            Assert.Equal(NavigationGuideStatus.Stale, orders[i].Status);
        Assert.Equal(1, Diagnostics(context, algorithm).BuildStarts);
    }

    [Fact]
    public void CancellingThePairBeforeAnIncompatibleOrderReleasesTheSearchImmediately()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            new NavigationSchedulingSettings(operationStepLimit: 1, nodeStepLimit: 1),
            limits: CohortLimits(1, reusable: false));
        using var first = Schedule(context, query);
        using var second = Schedule(context, query);
        using var other = Schedule(context, WithAlgorithm(query, PathAlgorithm.FlowField));
        using var rest = new RepeatedOrders(context, query, 4);
        for (int frame = 0; frame < 32 && first.Phase != NavigationGuideRequestPhase.Search; frame++)
            context.Simulate();
        Assert.Equal(NavigationGuideRequestPhase.Search, first.Phase);

        first.Dispose();
        second.Dispose();
        Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(context, query));
        Complete(context, other);
        Assert.Equal(NavigationGuideStatus.Pending, rest.Orders[0].Status);
        Complete(context, rest.Orders[0]);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void FirstGuideCanLeaveBeforeTheScanFinishesWithoutIncludingALateMatch(PathAlgorithm algorithm)
    {
        const int count = 32;
        const int operations = 8;
        using var context = CreateContext(algorithm, out var query,
            new NavigationSchedulingSettings(maxRetainedRequests: count, endpointCandidateStepLimit: 8,
                operationStepLimit: operations), limits: CohortLimits(count, reusable: false));
        using (var wave = new RepeatedOrders(context, query, count))
        {
            var orders = wave.Orders;
            context.Simulate();
            Assert.Equal(NavigationGuideStatus.Success, orders[0].Status);
            Assert.Equal(NavigationGuideStatus.Pending, orders[^1].Status);
            Assert.InRange(context.Guides.Scheduler.LastFrameOperationCount, 1, operations);
            orders[0].Dispose();

            // Reuse the freed ticket capacity while discovery still has a long tail.
            using var late = Schedule(context, query);
            Complete(context, orders[^1]);
            Assert.Equal(count - 1, Diagnostics(context, algorithm).SharedFollowerCheckouts);
            Complete(context, late);
            Assert.Equal(2, Diagnostics(context, algorithm).BuildStarts);
        }
        AssertDrained(context);
    }

    [Fact]
    public void CoverageMissesCannotHideALaterReaderOfTheFirstField()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            new NavigationSchedulingSettings(operationStepLimit: 1, endpointCandidateStepLimit: 8),
            cells: 10, limits: CohortLimits(7, reusable: false));
        PathQuery At(int x) => query.WithStartState(query.Start.Position + new Vector3d(x, 0, 0), TraversalMedium.Solid);

        using var first = Schedule(context, At(6));
        using var farther = Schedule(context, At(3));
        using var farthest = Schedule(context, At(1));
        using var misses = new RepeatedOrders(context, At(3), 3);
        using var covered = Schedule(context, At(7));
        Complete(context, covered);
        Assert.Equal(NavigationGuideStatus.Pending, farther.Status);
        Assert.Equal(NavigationGuideStatus.Pending, farthest.Status);
        Assert.Equal(1, Diagnostics(context, query.Algorithm).BuildStarts);
        Assert.True(covered.TryTakeFlowField(out var result));
        using var field = result!.Value;
        Assert.Equal((Fixed64)2, field.OriginIntegrationCost);
        Complete(context, farthest);
        Assert.Equal(NavigationGuideStatus.Success, farther.Status);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void CancellingTheKnownPairPreservesOnlyAnInterestedTail(PathAlgorithm algorithm, bool cancelTail)
    {
        using var context = CreateContext(algorithm, out var query,
            new NavigationSchedulingSettings(operationStepLimit: 1, nodeStepLimit: 1),
            limits: CohortLimits(1, reusable: false));
        using var wave = new RepeatedOrders(context, query, 7);
        var first = wave.Orders[0];
        var last = wave.Orders[^1];
        for (int frame = 0; frame < 32 && first.Phase != NavigationGuideRequestPhase.Search; frame++)
            context.Simulate();
        Assert.Equal(NavigationGuideRequestPhase.Search, first.Phase);
        Assert.False(last.InCohort);

        for (int i = 0; i < wave.Orders.Length - 1; i++)
            wave.Orders[i].Dispose();
        if (!cancelTail)
        {
            Complete(context, last);
            Assert.Equal(1, Diagnostics(context, algorithm).BuildStarts);
        }
        last.Dispose();
        AssertDrained(context);
        Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(context, query));
    }

    [Fact]
    public void NavigatorDirectOrderSeparatesOtherwiseIdenticalGraphRequests()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            new NavigationSchedulingSettings(operationStepLimit: 1), limits: CohortLimits(8, reusable: false));
        query = new PathQuery(query.Start, query.End, query.Agent, query.AreaPolicy, query.Traversal,
            query.Algorithm, new NavigationWorkBudget(4096, 4096, 4096, 4096, 4096, 0, 0, 0, 4096, 4096, 0), false);
        using var pair = new RepeatedOrders(context, query, 2);
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Scheduler.Schedule(query, out var direct,
            NavigationGuideRequestFlavor.NavigatorDirectFirst));
        using var navigator = direct!;
        using var tail = new RepeatedOrders(context, query, 4);

        Complete(context, navigator);
        Assert.True(navigator.IsDirect);
        Assert.Equal(NavigationGuideStatus.Pending, tail.Orders[0].Status);
        Complete(context, tail.Orders[^1]);
        Assert.Equal(2, Diagnostics(context, query.Algorithm).BuildStarts);
    }

    private sealed class RepeatedOrders : IDisposable
    {
        public NavigationGuideRequest[] Orders { get; }

        public RepeatedOrders(TrailblazerWorldContext context, PathQuery query, int count)
        {
            Orders = new NavigationGuideRequest[count];
            for (int i = 0; i < count; i++)
                Orders[i] = Schedule(context, query);
        }

        public void Dispose()
        {
            foreach (var order in Orders)
                order.Dispose();
        }
    }
}
