using FixedMathSharp;
using GridForge.Configuration;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks top-down admission under ticket and guide pressure.</content>
public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void ImmediatePlanarWaitsWithoutRebuildingUntilReleaseOrPublication(PathAlgorithm algorithm, bool edit)
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(activeReaders: 1));
        using var actor = new Host(context, new Vector2d(0, 1), Fixed64.Quarter);
        using var reader = HoldReader(context);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, algorithm, Budget));
        // A refused replacement cannot erase the wait or mask its own search failure.
        var tiny = new NavigationWorkBudget(8192, 128, 1, 512, 512, 128, 128, 128, 1024, 4096, 0);
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, actor.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, algorithm, tiny));
        for (int i = 0; i < 8; i++)
            Step(context, actor);
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(() => Step(context, actor)));
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.GuidanceStatus);
        Assert.True(actor.Steering!.IsAwaitingGuidance);
        Assert.Equal(new Vector2d(0, 1), actor.Pose.Center);

        if (edit)
        {
            var delta = new NavigationMapOverlayDelta("plane", [NavigationCellOverlayOperation.Suppress(Cell(2, 1).Index)]);
            Assert.True(context.Pathing.Admit(new NavigationOverlayCommitOperation(
                new PreparedNavigationOverlay(new NavigationOverlayTransaction([delta])), 3, context.FrameCount + 1)));
            Step(context, actor);
            Assert.Equal(NavigationGuideStatus.NoPath, actor.GuidanceStatus);
            Assert.False(actor.Steering.IsAwaitingGuidance);
        }
        else
        {
            reader.Dispose();
            Step(context, actor);
            Assert.Equal(NavigationGuideStatus.Success, actor.GuidanceStatus);
            for (int i = 0; i < 64 && !actor.HasArrived; i++)
                Step(context, actor);
            Assert.True(actor.HasArrived);
            Assert.Equal(new Vector2d(4, 1), actor.Pose.Center);
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ImmediatePlanarWaitEndsWhenNoReaderReleaseCanHelp(PathAlgorithm algorithm)
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(
            singlePayloadBytes: NavigationPlanarGuidePayload.MeasureBytes(2)));
        using var actor = new Host(context, default, Fixed64.Quarter);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, algorithm, Budget, 7));
        Assert.False(actor.Steering!.IsAwaitingGuidance);
        Assert.Equal(-1, actor.MovementGroupId);
        Step(context, actor);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.GuidanceStatus);

        Assert.Equal(NavigationGuideStatus.Success, actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, algorithm, Budget));
        for (int step = 0; step < 32 && !actor.HasArrived; step++)
            Step(context, actor);
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ImmediatePlanarWaitRechecksTheAcceptedStartUnderPressure(PathAlgorithm algorithm)
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(activeReaders: 1));
        using var actor = new Host(context, default, Fixed64.Quarter);
        using var reader = HoldReader(context);
        var shortTrip = new NavigationWorkBudget(8192, 128, 4, 512, 512, 128, 128, 128, 1024, 4096, 0);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, shortTrip));
        context.Simulate();
        actor.Simulate();
        actor.Accept(new Vector2d(4, 1));
        actor.LateSimulate();
        context.LateSimulate();
        Step(context, actor);
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, actor.GuidanceStatus);
        Assert.False(actor.Steering!.IsAwaitingGuidance);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ImmediatePlanarWaitRequiresEnoughBytesForTheWholeRoute(PathAlgorithm algorithm)
    {
        long bytes = NavigationPlanarGuidePayload.MeasureBytes(5);
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(
            singlePayloadBytes: bytes, activePayloadBytes: bytes));
        using var actor = new Host(context, new Vector2d(0, 1), Fixed64.Quarter);
        var cache = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        Assert.True(cache.TryReservePayload(1, out var reservation));
        try
        {
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, algorithm, Budget));
            Step(context, actor);
            // A raw edit precedes publication. Recheck the route against the
            // live world even while its last byte is unavailable.
            context.Simulate();
            var graph = context.Pathing.NavigationGraphStore.Current;
            Assert.True(context.World.TryAddGrid(new GridConfiguration(new Vector3d(10, 0, 10), new Vector3d(12, 1, 12)), out _));
            actor.Simulate();
            actor.Accept(actor.Request.Target.Center);
            actor.LateSimulate();
            Assert.Same(graph, context.Pathing.NavigationGraphStore.Current);
            context.LateSimulate();
            for (int i = 0; i < 8; i++)
                Step(context, actor);
            Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(() => Step(context, actor)));
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.GuidanceStatus);
            Assert.True(actor.Steering!.IsAwaitingGuidance);
        }
        finally
        {
            cache.ReleasePayloadReservation(ref reservation);
        }
        Step(context, actor);
        Assert.Equal(NavigationGuideStatus.Success, actor.GuidanceStatus);
        Assert.Equal(bytes, cache.LeasedBytes);
    }

    [Fact]
    public void ImmediatePlanarWaitForASnapshotStillReportsTheFirstSearchFailure()
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(activeReaders: 1));
        using var actor = new Host(context, default, Fixed64.Quarter);
        using var reader = HoldReader(context);
        var store = context.Pathing.NavigationGraphStore;
        try
        {
            store.MarkSafetyPending();
            var tiny = new NavigationWorkBudget(8192, 128, 1, 512, 512, 128, 128, 128, 1024, 4096, 0);
            Assert.Equal(NavigationGuideStatus.CapacityExceeded,
                actor.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, PathAlgorithm.AStar, tiny));
        }
        finally
        {
            store.ClearSafetyPending();
        }
        Step(context, actor);
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, actor.GuidanceStatus);
        Assert.False(actor.Steering!.IsAwaitingGuidance);
    }

    private static NavigationTopDownGuideLease HoldReader(TrailblazerWorldContext context)
    {
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestTopDownGuide(Cell(0, 0), Cell(1, 0),
            Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, PathAlgorithm.AStar, Budget, out var lease));
        return lease;
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ScheduledPlanarRetargetingCannotTakeTheOnlyTicketFromAnOlderOrder(PathAlgorithm algorithm)
    {
        using var context = SingleTicketScene();
        using var changing = new Host(context, new Vector2d(3, 1), Fixed64.Quarter);
        using var steady = new Host(context, default, Fixed64.Quarter, alternateId: true);
        changing.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        steady.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending, changing.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, algorithm, Budget));
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, steady.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));
        Assert.True(steady.Steering!.IsAwaitingGuidance);
        // The first order can wait. A refused replacement cannot change its destination or take its turn.
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, steady.ApplyGuidedTrekRequest(Cell(0, 1), Policy.Key, algorithm, Budget));

        for (int frame = 0; frame < 128 && !steady.HasArrived; frame++)
        {
            // Cancel before the context step, then submit before the steady actor every frame.
            changing.CancelGuidance();
            context.Simulate();
            changing.ApplyGuidedTrekRequest(Cell(4, frame % 2), Policy.Key, algorithm, Budget);
            changing.Simulate();
            steady.Simulate();
            changing.Accept(changing.Request.Target.Center);
            steady.Accept(steady.Request.Target.Center);
            changing.LateSimulate();
            steady.LateSimulate();
            context.LateSimulate();
        }
        Assert.True(steady.HasArrived);
        Assert.False(steady.Steering!.IsAwaitingGuidance);
        Assert.Equal(Vector2d.Right, steady.Pose.Center);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScheduledPlanarPausedWaiterCannotBlockAPeerAndCanResume(bool cancelAndReissue)
    {
        using var context = SingleTicketScene();
        using var paused = new Host(context, new Vector2d(3, 1), Fixed64.Quarter);
        using var active = new Host(context, default, Fixed64.Quarter, alternateId: true);
        paused.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        active.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        using (HoldTicket(context))
        {
            Assert.Equal(NavigationGuideStatus.CapacityExceeded,
                paused.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, PathAlgorithm.AStar, Budget));
            if (cancelAndReissue)
            {
                paused.CancelGuidance();
                Assert.Equal(NavigationGuideStatus.CapacityExceeded,
                    paused.ApplyGuidedTrekRequest(Cell(3, 0), Policy.Key, PathAlgorithm.AStar, Budget));
            }
        }

        // A seat just opened. The older order gets the first offer, even after a cancel and reissue.
        Assert.Equal(NavigationGuideStatus.CapacityExceeded,
            active.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.FlowField, Budget));
        for (int frame = 0; frame < 128 && !active.HasArrived; frame++)
            Step(context, active);
        Assert.True(active.HasArrived);
        Assert.Equal(Vector2d.Right, active.Pose.Center);
        for (int frame = 0; frame < 128 && !paused.HasArrived; frame++)
            Step(context, paused);
        Assert.True(paused.HasArrived);
        Assert.Equal(cancelAndReissue ? new Vector2d(3, 0) : new Vector2d(4, 1), paused.Pose.Center);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScheduledPlanarLeavingTheQueueMakesTheNextTicketImmediatelyAvailable(bool immediate)
    {
        using var context = SingleTicketScene();
        using var waiting = new Host(context, default, Fixed64.Quarter);
        using var next = new Host(context, new Vector2d(3, 1), Fixed64.Quarter, alternateId: true);
        waiting.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        next.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        using (HoldTicket(context))
        {
            Assert.Equal(NavigationGuideStatus.CapacityExceeded,
                waiting.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
            if (immediate)
                waiting.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
            else
                waiting.CancelGuidance();
        }
        Assert.Equal(NavigationGuideStatus.Pending, next.ApplyGuidedTrekRequest(Cell(4, 1), Policy.Key, PathAlgorithm.FlowField, Budget));
        for (int frame = 0; frame < 16; frame++)
            Step(context, waiting);
        Assert.Equal(immediate, waiting.HasArrived);
        Assert.Equal(immediate ? Vector2d.Right : Vector2d.Zero, waiting.Pose.Center);
    }

    [Theory]
    [InlineData(PathAlgorithm.FlowField)]
    [InlineData(PathAlgorithm.AStar)]
    public void ScheduledPlanarWaitsForTheSharedPayloadPoolWithoutGivingUpItsTicket(PathAlgorithm algorithm)
    {
        using var context = SingleTicketScene();
        using var actor = new Host(context, default, Fixed64.Quarter);
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var leases = new NavigationTopDownGuideLease[context.Settings.QueryLimits.MaxAStarActivePayloadLeases];
        try
        {
            for (int i = 0; i < leases.Length; i++)
                leases[i] = HoldReader(context);
            Assert.Equal(NavigationGuideStatus.Pending, actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));
            for (int frame = 0; frame < 128 && actor.GuidanceStatus == NavigationGuideStatus.Pending; frame++)
                Step(context, actor);
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.GuidanceStatus);
            Assert.True(actor.Steering!.IsAwaitingGuidance);
            Assert.Equal(Vector2d.Zero, actor.Pose.Center);
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, context.Guides.ScheduleTopDownGuide(Cell(0, 0), Cell(1, 0),
                Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, algorithm, Budget, out var refused));
            Assert.Null(refused);
            leases[0].Dispose();
            for (int frame = 0; frame < 128 && !actor.HasArrived; frame++)
                Step(context, actor);
            Assert.True(actor.HasArrived);
            Assert.Equal(Vector2d.Right, actor.Pose.Center);
        }
        finally
        {
            foreach (var lease in leases)
                lease.Dispose();
        }
    }

    [Fact]
    public void ScheduledPlanarImpossibleTicketSizeEndsTheOrderAndLeavesTheGroup()
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(
            new NavigationSchedulingSettings(maxRetainedDescriptorBytes: 1)));
        using var actor = new Host(context, default, Fixed64.Quarter);
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget, 7));
        Assert.False(actor.Steering!.IsAwaitingGuidance);
        Assert.Equal(-1, actor.MovementGroupId);
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
        Step(context, actor);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.GuidanceStatus);
        Assert.False(actor.HasArrived);
    }

    private static TrailblazerWorldContext SingleTicketScene() =>
        CreateScene(false, settings: PlanarSchedulingTestSettings.Create(
            new NavigationSchedulingSettings(maxRetainedRequests: 1, operationStepLimit: 1)));

    private static NavigationTopDownGuideRequest HoldTicket(TrailblazerWorldContext context)
    {
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.ScheduleTopDownGuide(Cell(0, 0), Cell(1, 0),
            Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, PathAlgorithm.AStar, Budget, out var ticket));
        return TestRequire.NotNull(ticket);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, true, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, true, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.AStar, false, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, false, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.AStar, true, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, true, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, false, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, false, NavigationAcquisitionMode.Immediate)]
    public void PlanarFixedBufferLimitEndsTheOrder(PathAlgorithm algorithm, bool region, NavigationAcquisitionMode mode)
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(goalNodeCapacity: 1));
        using var actor = new Host(context, default, Fixed64.Quarter);
        actor.ConfigureAcquisitionMode(mode);
        var expected = mode == NavigationAcquisitionMode.Scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.CapacityExceeded;
        Assert.Equal(expected, actor.ApplyGuidedTrekRequest(Cell(4, 0), Policy.Key, algorithm,
            Budget, 7, arrivalRadius: region ? Fixed64.One : null));
        for (int frame = 0; frame < 128 && actor.MovementGroupId >= 0; frame++)
            Step(context, actor);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.GuidanceStatus);
        Assert.False(actor.Steering!.IsAwaitingGuidance);
        Assert.Equal(-1, actor.MovementGroupId);
        Assert.False(actor.HasArrived);
    }
}
