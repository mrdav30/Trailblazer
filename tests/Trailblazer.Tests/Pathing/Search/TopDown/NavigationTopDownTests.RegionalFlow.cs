using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationTopDownTests
{
    [Theory]
    [InlineData(0, 17)]
    [InlineData(1, 42)]
    public void ScheduledRegionalFlow_SkipsOnlyKnownMismatchesWithRoomForEveryCenter(int shortfall, int visits)
    {
        const int nodes = 16;
        long limit = NavigationPlanarGuidePayload.MeasureBytes(nodes) + NavigationPlanarRegionGuidePayload.GoalCenterBytes;
        using var context = RegionalContext(limit - shortfall);
        var budget = RouteBudget(nodes: nodes);
        using var first = QueueFlow(context, 3, budget, Fixed64.One);
        using var second = QueueFlow(context, 2, budget, Fixed64.One);
        using var third = QueueFlow(context, 1, budget, Fixed64.One);
        using var last = QueueFlow(context, 0, budget, Fixed64.One);
        using var duplicate = QueueFlow(context, 0, budget, Fixed64.One);

        int candidates = 0;
        for (int frame = 0; frame < 4096 && duplicate.Status == NavigationGuideStatus.Pending; frame++)
        {
            SimulateScheduled(context);
            candidates += context.Guides.Scheduler.LastFrameCountedWork.EndpointCandidateRemaining;
        }
        foreach (var (ticket, start) in new[] { (first, 3), (second, 2), (third, 1), (last, 0), (duplicate, 0) })
        {
            ticket.TryTakeTopDownGuide(out var guide).Should().BeTrue();
            using (guide)
            {
                guide.TotalCost.Should().Be((Fixed64)(3 - start));
                guide.TryGetCurrentStep(out var origin, out _).Should().Be(NavigationGuideStatus.Success);
                origin.Should().Be(ScheduledCell(start));
            }
        }
        // Five initial starts, three promotions and one matching pin. Only
        // four builders enumerate two goals. Without headroom, every
        // ordinary admission (5 + 4 + 3 + 2) visits all three candidates.
        candidates.Should().Be(visits);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ScheduledRegion_SteeringChecksOnePointAndTheCenterBeforeSearching(PathAlgorithm algorithm)
    {
        using var context = RegionalContext(NavigationPlanarGuidePayload.MeasureBytes(1, regional: true) - 1);
        var query = new NavigationPlanarRouteRequest(ScheduledCell(3), ScheduledCell(4), Fixed64.Quarter, Policy.Key,
            TraversalMedium.Solid, TraversalCapability.None, RouteBudget(), arrivalRadius: Fixed64.One);
        var attempt = new NavigationAdmissionAttempt(null);
        var scheduler = context.Guides.Scheduler;
        scheduler.SchedulePlanar(query, algorithm, out var request, default, ref attempt)
            .Should().Be(NavigationGuideStatus.Pending);
        using var ticket = TestRequire.NotNull(request);
        for (int frame = 0; frame < 128 && ticket.Status == NavigationGuideStatus.Pending; frame++)
        {
            SimulateScheduled(context);
            scheduler.LastFrameCountedWork.NodeRemaining.Should().Be(0);
        }
        ticket.Status.Should().Be(NavigationGuideStatus.CapacityExceeded);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ScheduledRegion_ReusesOnlyTheGoalEnumerationForASparseDestination(PathAlgorithm algorithm)
    {
        using var context = CreateContext();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(4, 1, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        var builder = TopDown("plane", grid);
        for (int x = 0; x < 4; x++)
            builder.AddCell(ScheduledCell(x).Index, Open);
        Publish(context, builder.Build(), 2);

        NavigationTopDownGuideRequest Schedule(int candidates)
        {
            context.Guides.ScheduleTopDownGuide(ScheduledCell(3), ScheduledCell(4), Fixed64.Quarter, Policy.Key,
                TraversalMedium.Solid, TraversalCapability.None, algorithm, RouteBudget(candidates: candidates),
                out var ticket, arrivalRadius: Fixed64.One).Should().Be(NavigationGuideStatus.Pending);
            return TestRequire.NotNull(ticket);
        }

        using var first = Schedule(3);
        using var duplicate = Schedule(3);
        using var oneShort = Schedule(2);
        SimulateScheduled(context);
        first.Status.Should().Be(NavigationGuideStatus.Success);
        duplicate.TryTakeTopDownGuide(out var selected).Should().BeTrue();
        using (selected)
            selected.TotalCost.Should().Be(Fixed64.Zero);
        oneShort.Status.Should().Be(NavigationGuideStatus.BudgetExceeded);
        // The final address is missing but still spends a candidate.
        context.Guides.Scheduler.LastFrameCountedWork.EndpointCandidateRemaining.Should().Be(3 + 1 + 2);
    }

    [Fact]
    public void ScheduledRegionalFlow_DifferentEmbeddingFailsBeforeTheNextPinMatch()
    {
        using var context = CreateContext();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(4, 1, 0));
        var other = new GridConfiguration(new Vector3d(5, 0, 0), new Vector3d(5, 0, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        context.World.TryAddGrid(other, out _).Should().BeTrue();
        Publish(context, TopDown("plane", grid).SetDefaultCell(Open).Build(), 2);
        Publish(context, new NavigationMapBuilder("other", other).SetDefaultCell(Open)
            .SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Zero).Build(), 3);
        using var first = QueueFlow(context, 0, RouteBudget(), Fixed64.One);
        context.Guides.ScheduleTopDownGuide(new NavigationCellAddress("other", default), ScheduledCell(4),
            Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, PathAlgorithm.FlowField,
            RouteBudget(), out var request, arrivalRadius: Fixed64.One).Should().Be(NavigationGuideStatus.Pending);
        using var mismatch = TestRequire.NotNull(request);
        using var duplicate = QueueFlow(context, 0, RouteBudget(), Fixed64.One);
        CompleteScheduled(context, duplicate);
        first.Status.Should().Be(NavigationGuideStatus.Success);
        mismatch.Status.Should().Be(NavigationGuideStatus.NoPath);
    }

    [Fact]
    public void ScheduledRegionalFlow_RechecksTheFollowerAfterPublication()
    {
        using var context = CreateScheduledPlanarContext(new NavigationSchedulingSettings(operationStepLimit: 1));
        using var first = QueueFlow(context, 0, RouteBudget(), Fixed64.One);
        using var follower = QueueFlow(context, 1, RouteBudget(), Fixed64.One);
        CompleteScheduled(context, first);
        RouteOverlay(context, NavigationCellOverlayOperation.Suppress(ScheduledCell(1).Index), 3);
        for (int i = 0; i < 256 && follower.Status == NavigationGuideStatus.Pending; i++)
            SimulateScheduled(context);
        follower.Status.Should().Be(NavigationGuideStatus.InvalidStart);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScheduledRegionalFlow_AFreshBuilderSharesOnlyAfterRecheckingDeferredStarts(bool useDefault)
    {
        var settings = PlanarSchedulingTestSettings.Create(new NavigationSchedulingSettings(operationStepLimit: 1));
        using var context = TrailblazerWorldContext.CreateOwned(settings: settings);
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, context.FrameCount + 1))
            .Should().BeTrue();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(4, 1, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        var map = TopDown("plane", grid);
        if (useDefault)
            map.SetDefaultCell(Open);
        else
            for (int x = 0; x <= 4; x++)
                map.AddCell(ScheduledCell(x).Index, Open);
        Publish(context, map.Build(), 2);
        var budget = RouteBudget();
        using var original = QueueFlow(context, 3, budget, Fixed64.One);
        using var builder = QueueFlow(context, 2, budget, Fixed64.One);
        using var removed = QueueFlow(context, 0, budget, Fixed64.One);
        using var different = QueueFlow(context, 1, budget, Fixed64.One);
        using var duplicate = QueueFlow(context, 2, budget, Fixed64.One);

        // All four followers have valid starts but cannot take the first route.
        CompleteScheduled(context, original);
        for (int i = 0; i < 256 && duplicate.Phase != NavigationGuideRequestPhase.Publication; i++)
            SimulateScheduled(context);
        duplicate.Phase.Should().Be(NavigationGuideRequestPhase.Publication);
        SimulateScheduled(context);
        RouteOverlay(context, NavigationCellOverlayOperation.Suppress(ScheduledCell(0).Index), 3);
        CompleteScheduled(context, builder);

        int visits = 0;
        for (int i = 0; i < 256 && duplicate.Status == NavigationGuideStatus.Pending; i++)
        {
            SimulateScheduled(context);
            visits += context.Guides.Scheduler.LastFrameCountedWork.EndpointCandidateRemaining;
        }
        removed.Status.Should().Be(NavigationGuideStatus.InvalidStart);
        different.Status.Should().Be(NavigationGuideStatus.Pending);
        duplicate.TryTakeTopDownGuide(out var guide).Should().BeTrue();
        using (guide)
            guide.TotalCost.Should().Be(Fixed64.One);

        // Each start is checked again. The new builder has already proved both goals.
        visits.Should().Be(3);
        CompleteScheduled(context, different);
        different.TryTakeTopDownGuide(out var other).Should().BeTrue();
        using (other)
            other.TotalCost.Should().Be(Fixed64.Two);
    }

    private static TrailblazerWorldContext RegionalContext(long singlePayloadBytes)
    {
        var context = TrailblazerWorldContext.CreateOwned(settings:
            PlanarSchedulingTestSettings.Create(singlePayloadBytes: singlePayloadBytes));
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, context.FrameCount + 1))
            .Should().BeTrue();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(4, 1, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        Publish(context, TopDown("plane", grid).SetDefaultCell(Open).Build(), 2);
        return context;
    }
}
