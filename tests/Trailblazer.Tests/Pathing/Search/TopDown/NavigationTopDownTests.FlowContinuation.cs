using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationTopDownTests
{
    [Fact]
    public void ScheduledFlow_ExtractingAnEarlierStartLeavesTheOuterFrontierIntact()
    {
        using var context = CreateScheduledPlanarContext();
        using var first = SchedulePlanar(context, PathAlgorithm.FlowField, 3);
        using var outer = SchedulePlanar(context, PathAlgorithm.FlowField, 1);
        using var inner = SchedulePlanar(context, PathAlgorithm.FlowField, 2);
        using var last = SchedulePlanar(context, PathAlgorithm.FlowField, 0);

        int nodes = 0;
        int admissions = 0;
        foreach (var (ticket, start) in new[] { (first, 3), (outer, 1), (inner, 2), (last, 0) })
        {
            for (int i = 0; i < 1024 && ticket.Status == NavigationGuideStatus.Pending; i++)
            {
                SimulateScheduled(context);
                var work = context.Guides.Scheduler.LastFrameCountedWork;
                work.NodeRemaining.Should().BeInRange(0, 1);
                nodes += work.NodeRemaining;
                admissions += work.EndpointCandidateRemaining;
            }
            ticket.TryTakeTopDownGuide(out var acquired).Should().BeTrue();
            using var guide = acquired;
            guide.TotalCost.Should().Be((Fixed64)(4 - start));
            for (int x = start; x <= 4; x++)
            {
                guide.TryGetCurrentStep(out var address, out _).Should().Be(NavigationGuideStatus.Success);
                address.Should().Be(ScheduledCell(x));
                guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
            }
        }
        // Five settlements and five clears. Each route reads and writes every point.
        nodes.Should().Be(5 + 5 + 2 * (2 + 4 + 3 + 5));
        admissions.Should().Be(2 * (4 + 3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScheduledFlow_CancellationSkipsAnInvalidReaderButKeepsAnExactDuplicate(bool duplicate)
    {
        using var context = CreateScheduledPlanarContext();
        using var first = SchedulePlanar(context, PathAlgorithm.FlowField, 3);
        using var publisher = SchedulePlanar(context, PathAlgorithm.FlowField, 0);
        using var other = SchedulePlanar(context, PathAlgorithm.FlowField, duplicate ? 3 : 5);
        int start = duplicate ? 0 : 2;
        using var survivor = SchedulePlanar(context, PathAlgorithm.FlowField, start);
        for (int i = 0; i < 256 && publisher.Phase != NavigationGuideRequestPhase.Search; i++)
            SimulateScheduled(context);
        publisher.Phase.Should().Be(NavigationGuideRequestPhase.Search);
        other.Status.Should().Be(duplicate ? NavigationGuideStatus.Success : NavigationGuideStatus.InvalidStart);
        publisher.Dispose();

        int nodes = 0;
        for (int i = 0; i < 256 && survivor.Status == NavigationGuideStatus.Pending; i++)
        {
            SimulateScheduled(context);
            nodes += context.Guides.Scheduler.LastFrameCountedWork.NodeRemaining;
        }
        survivor.TryTakeTopDownGuide(out var result).Should().BeTrue();
        using var guide = result;
        guide.TotalCost.Should().Be((Fixed64)(4 - start));
        // No second extraction of the cancelled route. A duplicate uses the original pin.
        nodes.Should().BeLessThanOrEqualTo(duplicate ? 18 : 10);
    }

    [Theory]
    [InlineData(false, PathAlgorithm.FlowField)]
    [InlineData(true, PathAlgorithm.FlowField)]
    [InlineData(false, PathAlgorithm.AStar)]
    public void ScheduledFlow_ResumeChecksTheWorkspaceAndPublicationAgain(bool edit, PathAlgorithm intervening)
    {
        // With one slot, A* overwrites the ray buffers but must leave the Flow frontier intact.
        using var context = CreateScheduledPlanarContext(new NavigationSchedulingSettings(operationStepLimit: 1),
            concurrentQueries: intervening == PathAlgorithm.AStar ? 1 : null);
        using var leader = SchedulePlanar(context, PathAlgorithm.FlowField, 2);
        using var follower = SchedulePlanar(context, PathAlgorithm.FlowField, 0);
        CompleteScheduled(context, leader);
        if (edit)
        {
            RouteOverlay(context, NavigationCellOverlayOperation.Suppress(ScheduledCell(0).Index), 3);
            for (int i = 0; i < 256 && follower.Status == NavigationGuideStatus.Pending; i++)
                SimulateScheduled(context);
            follower.Status.Should().Be(NavigationGuideStatus.InvalidStart);
            return;
        }

        context.Guides.RequestTopDownGuide(ScheduledCell(4), ScheduledCell(0), Fixed64.Quarter, Policy.Key,
            TraversalMedium.Solid, TraversalCapability.None, intervening, RouteBudget(), out var reverse)
            .Should().Be(NavigationGuideStatus.Success);
        using (reverse)
        {
            int nodes = 0;
            for (int frame = 0; frame < 1024 && follower.Status == NavigationGuideStatus.Pending; frame++)
            {
                SimulateScheduled(context);
                nodes += context.Guides.Scheduler.LastFrameCountedWork.NodeRemaining;
            }
            follower.Status.Should().Be(NavigationGuideStatus.Success);
            if (intervening == PathAlgorithm.AStar)
            {
                // Only two new settlements, plus five reads, writes and clears.
                nodes.Should().Be(2 + 3 * 5);
            }
            follower.TryTakeTopDownGuide(out var result).Should().BeTrue();
            using var guide = result;
            guide.TotalCost.Should().Be((Fixed64)4);
            guide.TryGetCurrentStep(out var origin, out _).Should().Be(NavigationGuideStatus.Success);
            origin.Should().Be(ScheduledCell(0));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScheduledFlow_IdleClearingStopsWhenAnotherSearchClaimsTheLane(bool reuse)
    {
        using var context = CreateScheduledPlanarContext(new NavigationSchedulingSettings(
            nodeStepLimit: 1, operationStepLimit: 1));
        using var first = SchedulePlanar(context, PathAlgorithm.FlowField, 0);
        using var other = SchedulePlanar(context, PathAlgorithm.FlowField, 1);
        CompleteScheduled(context, first);
        other.Dispose();
        first.Dispose();
        if (reuse)
        {
            context.Guides.RequestTopDownGuide(ScheduledCell(4), ScheduledCell(0), Fixed64.Quarter, Policy.Key,
                TraversalMedium.Solid, TraversalCapability.None, PathAlgorithm.FlowField, RouteBudget(), out var reverse)
                .Should().Be(NavigationGuideStatus.Success);
            reverse.Dispose();
        }
        for (int i = 0; i < 6; i++)
        {
            SimulateScheduled(context);
            context.Guides.Scheduler.LastFrameCountedWork.NodeRemaining.Should().Be(!reuse && i < 5 ? 1 : 0);
            context.Pathing.NavigationGraphStore.ActiveLeaseCount.Should().Be(0);
        }
    }

    [Theory]
    [InlineData(0, NavigationGuideStatus.BudgetExceeded)]
    [InlineData(1, NavigationGuideStatus.Success)]
    public void ScheduledFlow_AnExhaustedBuildLeavesNoStopForTheNextReader(int nodes, NavigationGuideStatus atGoal)
    {
        using var context = CreateScheduledPlanarContext();
        using var first = QueueFlow(context, 0, RouteBudget(nodes: nodes));
        using var second = QueueFlow(context, 4, RouteBudget(nodes: nodes));
        for (int i = 0; i < 128 && second.Status == NavigationGuideStatus.Pending; i++)
            SimulateScheduled(context);
        first.Status.Should().Be(NavigationGuideStatus.BudgetExceeded);
        second.Status.Should().Be(atGoal);
    }

    [Fact]
    public void ScheduledFlow_RegionReadersStillResolveTheirOwnGoal()
    {
        using var context = CreateScheduledPlanarContext();
        using var first = QueueFlow(context, 3, RouteBudget(), Fixed64.One);
        using var second = QueueFlow(context, 0, RouteBudget(), Fixed64.One);
        using var third = QueueFlow(context, 1, RouteBudget(), Fixed64.One);
        CompleteScheduled(context, first);
        CompleteScheduled(context, second);
        CompleteScheduled(context, third);
        second.TryTakeTopDownGuide(out var guide).Should().BeTrue();
        using (guide)
            guide.TotalCost.Should().Be((Fixed64)3);
    }

    [Fact]
    public void ScheduledFlow_CancellingDuringFinalClearLeavesOnlyTheUnfinishedSlots()
    {
        using var context = CreateScheduledPlanarContext(new NavigationSchedulingSettings(nodeStepLimit: 1));
        using var near = SchedulePlanar(context, PathAlgorithm.FlowField, 3);
        using var far = SchedulePlanar(context, PathAlgorithm.FlowField, 0);
        for (int i = 0; i < 64 && far.Phase != NavigationGuideRequestPhase.Publication; i++)
            SimulateScheduled(context);
        far.Phase.Should().Be(NavigationGuideRequestPhase.Publication);
        // Write the five points and clear one record, then release the lane.
        for (int i = 0; i < 6; i++)
            SimulateScheduled(context);
        far.Dispose();
        far.Status.Should().Be(NavigationGuideStatus.Cancelled);
        var gate = context.Pathing.NavigationFlowAdmissionGate;
        var query = new NavigationPlanarRouteRequest(ScheduledCell(0), ScheduledCell(4), Fixed64.Quarter,
            Policy.Key, TraversalMedium.Solid, TraversalCapability.None, RouteBudget());
        using (TestRequire.NotNull(gate.BeginScheduledPlanar(context.World, query, out _)))
        {
            SimulateScheduled(context);
            context.Guides.Scheduler.LastFrameCountedWork.NodeRemaining.Should().Be(0);
        }
        for (int i = 0; i < 5; i++)
        {
            SimulateScheduled(context);
            context.Guides.Scheduler.LastFrameCountedWork.NodeRemaining.Should().Be(i < 4 ? 1 : 0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScheduledFlow_SingleOperationHandoffChecksEveryRemainingStart(bool cancelDuplicate)
    {
        using var context = CreateScheduledPlanarContext(new NavigationSchedulingSettings(
            operationStepLimit: 1, nodeStepLimit: 1));
        using var first = SchedulePlanar(context, PathAlgorithm.FlowField, 3);
        using var publisher = SchedulePlanar(context, PathAlgorithm.FlowField, 0);
        using var remaining = SchedulePlanar(context, PathAlgorithm.FlowField, 2);
        using var duplicate = SchedulePlanar(context, PathAlgorithm.FlowField, 0);
        using var last = SchedulePlanar(context, PathAlgorithm.FlowField, 1);
        for (int i = 0; i < 128 && publisher.Phase != NavigationGuideRequestPhase.Search; i++)
            SimulateScheduled(context);
        publisher.Phase.Should().Be(NavigationGuideRequestPhase.Search);
        if (cancelDuplicate)
            duplicate.Dispose();
        publisher.Dispose();
        SimulateScheduled(context);
        context.Guides.Scheduler.LastFrameOperationCount.Should().Be(1);
        context.Guides.Scheduler.LastFrameCountedWork.NodeRemaining.Should().Be(0);
        CompleteScheduled(context, remaining);
        duplicate.Status.Should().Be(cancelDuplicate ? NavigationGuideStatus.Cancelled : NavigationGuideStatus.Success);
        CompleteScheduled(context, last);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ScheduledFlow_AnOpenNeighborStillNeedsASettlementBeforeExtraction(int nodes)
    {
        using var context = CreateContext();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(5, 1, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        Publish(context, TopDown("plane", grid).SetDefaultCell(Open).Build(), 2);
        using var left = QueueFlow(context, 3, RouteBudget(nodes: nodes));
        using var right = QueueFlow(context, 5, RouteBudget(nodes: nodes));
        CompleteScheduled(context, left);
        if (nodes == 2)
        {
            for (int i = 0; i < 128 && right.Status == NavigationGuideStatus.Pending; i++)
                SimulateScheduled(context);
            right.Status.Should().Be(NavigationGuideStatus.BudgetExceeded);
            return;
        }
        CompleteScheduled(context, right);
        right.TryTakeTopDownGuide(out var result).Should().BeTrue();
        using var guide = result;
        guide.TotalCost.Should().Be(Fixed64.One);
        guide.TryGetCurrentStep(out var origin, out _).Should().Be(NavigationGuideStatus.Success);
        origin.Should().Be(ScheduledCell(5));
    }

    [Fact]
    public void ScheduledFlow_TightLookupAllowanceRetriesASettledReaderFromTheGoal()
    {
        using var context = CreateScheduledPlanarContext(new NavigationSchedulingSettings(lookupStepLimit: 65536));
        // Spend exactly the one-leg route's allowance. The whole prefix
        // plus two possible extraction probes would exceed it.
        int probes = 0;
        using (var single = SchedulePlanar(context, PathAlgorithm.FlowField, 3))
        {
            for (int i = 0; i < 128 && single.Status == NavigationGuideStatus.Pending; i++)
            {
                SimulateScheduled(context);
                probes += context.Guides.Scheduler.LastFrameCountedWork.LookupRemaining;
            }
            single.Status.Should().Be(NavigationGuideStatus.Success);
        }

        using var leader = QueueFlow(context, 3, RouteBudget(lookups: probes));
        using var goal = QueueFlow(context, 4, RouteBudget(lookups: probes));
        int nodes = 0;
        for (int i = 0; i < 128 && goal.Status == NavigationGuideStatus.Pending; i++)
        {
            SimulateScheduled(context);
            nodes += context.Guides.Scheduler.LastFrameCountedWork.NodeRemaining;
        }
        leader.Status.Should().Be(NavigationGuideStatus.Success);
        // Three settlements, reads, writes and clears across two searches.
        nodes.Should().Be(12);
        goal.TryTakeTopDownGuide(out var result).Should().BeTrue();
        using var guide = result;
        guide.TotalCost.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void ScheduledFlow_KeepsAdmissionPacingWhenHeldReadersAndPinFillThePool()
    {
        using var context = CreateScheduledPlanarContext();
        using var held = SchedulePlanar(context, PathAlgorithm.FlowField, 3);
        using var promoted = SchedulePlanar(context, PathAlgorithm.FlowField, 2);
        using var next = SchedulePlanar(context, PathAlgorithm.FlowField, 1);
        using var last = SchedulePlanar(context, PathAlgorithm.FlowField, 0);
        var leases = new NavigationTopDownGuideLease[context.Settings.QueryLimits.MaxAStarActivePayloadLeases - 4];
        try
        {
            for (int i = 0; i < leases.Length; i++)
                context.Guides.RequestTopDownGuide(ScheduledCell(1), ScheduledCell(2), Fixed64.Quarter, Policy.Key,
                    TraversalMedium.Solid, TraversalCapability.None, PathAlgorithm.AStar, RouteBudget(), out leases[i])
                    .Should().Be(NavigationGuideStatus.Success);
            CompleteScheduled(context, promoted);
            int candidates = 0;
            for (int i = 0; i < 256 && next.Status == NavigationGuideStatus.Pending; i++)
            {
                SimulateScheduled(context);
                candidates += context.Guides.Scheduler.LastFrameCountedWork.EndpointCandidateRemaining;
            }
            // Recheck the two misses, then promote and admit the next start.
            candidates.Should().Be(6);
            CompleteScheduled(context, last);
        }
        finally
        {
            foreach (var lease in leases)
                lease.Dispose();
        }
    }

    private static NavigationTopDownGuideRequest QueueFlow(TrailblazerWorldContext context, int start,
        NavigationWorkBudget budget, Fixed64? radius = null)
    {
        context.Guides.ScheduleTopDownGuide(ScheduledCell(start), ScheduledCell(4), Fixed64.Quarter, Policy.Key,
            TraversalMedium.Solid, TraversalCapability.None, PathAlgorithm.FlowField, budget, out var ticket,
            arrivalRadius: radius).Should().Be(NavigationGuideStatus.Pending);
        return TestRequire.NotNull(ticket);
    }
}
