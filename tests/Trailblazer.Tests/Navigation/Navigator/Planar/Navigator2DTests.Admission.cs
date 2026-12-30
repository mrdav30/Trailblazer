using FixedMathSharp;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Exercises scheduled top-down journeys before and after a ticket becomes available.</content>
public sealed partial class Navigator2DTests
{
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
                Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestTopDownGuide(Cell(0, 0), Cell(1, 0),
                    Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, PathAlgorithm.AStar, Budget, out leases[i]));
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
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    public void ScheduledPlanarFixedBufferLimitEndsTheOrder(PathAlgorithm algorithm, bool region)
    {
        using var context = CreateScene(false, settings: PlanarSchedulingTestSettings.Create(goalNodeCapacity: 1));
        using var actor = new Host(context, default, Fixed64.Quarter);
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        Assert.Equal(NavigationGuideStatus.Pending, actor.ApplyGuidedTrekRequest(Cell(4, 0), Policy.Key, algorithm,
            Budget, 7, arrivalRadius: region ? Fixed64.One : null));
        for (int frame = 0; frame < 128 && actor.MovementGroupId >= 0; frame++)
            Step(context, actor);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.GuidanceStatus);
        Assert.False(actor.Steering!.IsAwaitingGuidance);
        Assert.Equal(-1, actor.MovementGroupId);
        Assert.False(actor.HasArrived);
    }
}
