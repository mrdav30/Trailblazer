using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Tests.Navigation.Steering.NavSteeringAcquisitionTests;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class ScheduledSteeringAdmissionTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void RetargetingEveryFrameCannotStarveAnOlderOrder(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var query,
            scheduling: new NavigationSchedulingSettings(maxRetainedRequests: 1, operationStepLimit: 1));
        var changing = Start(context, query);
        var steady = Start(context, query);
        var first = Agent(query);
        var second = Agent(query);
        for (int frame = 0; frame < 128 && !steady.HasNavigationGuidance; frame++)
        {
            context.Simulate();
            Assert.InRange(context.Guides.Scheduler.LastFrameOperationCount, 0, 1);
            changing.ApplyPathQuery(query);
            Assert.Equal(Vector3d.Zero, changing.Simulate(first, out _));
            steady.Simulate(second, out _);
            context.LateSimulate();
        }

        Assert.True(steady.HasNavigationGuidance);
        changing.StopMove();
        steady.StopMove();
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    public void FullRayWorkspaceStillAllowsGuidedMovement(PathAlgorithm algorithm, NavigationAcquisitionMode mode)
    {
        using var context = CreateContext(algorithm, out var query, neutral: true, limits: ShortRayLimits());
        var steering = new NavSteering(context);
        steering.ConfigureAcquisitionMode(mode);
        steering.ConfigurePathRechecks(1);
        var actor = Agent(query);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        var heading = Vector3d.Zero;
        for (int frame = 0; frame < 16 && heading == Vector3d.Zero; frame++)
        {
            context.Simulate();
            heading = steering.Simulate(actor, out _);
            context.LateSimulate();
        }
        Assert.Equal(Vector3d.Right, heading);
        Assert.True(steering.HasNavigationGuidance);
        Assert.False(steering.HasLineOfSightPath);
        Assert.Equal(NavigationGuideStatus.Success, steering.LastAcquisitionStatus);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);

        // A failed optional recheck must keep the guide, even if new searches are disabled.
        for (int frame = 0; frame < 2; frame++)
        {
            steering.CanPathfind = frame == 0;
            context.Simulate();
            Assert.Equal(heading, steering.Simulate(actor, out _));
            Assert.Equal(Vector3d.Right * Fixed64.Quarter, steering.SuggestDisplacement(Fixed64.Quarter));
            Assert.True(steering.HasNavigationGuidance);
            context.LateSimulate();
        }
        steering.StopMove();
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate)]
    [InlineData(NavigationAcquisitionMode.Scheduled)]
    public void DirectOnlyOrderStopsOnFullRayWorkspace(NavigationAcquisitionMode mode)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query, neutral: true, limits: ShortRayLimits());
        var steering = new NavSteering(context) { CanPathfind = false };
        steering.ConfigureAcquisitionMode(mode);
        var actor = Agent(query);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        int invalid = 0;
        steering.Events.OnInvalidPath += () => invalid++;
        for (int frame = 0; frame < 8; frame++)
        {
            context.Simulate();
            Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
            context.LateSimulate();
        }
        Assert.Equal(1, invalid);
        Assert.False(steering.ShouldMove);
        Assert.False(steering.IsAwaitingGuidance);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, steering.LastAcquisitionStatus);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullRayWorkspaceAtAdoptionDiscardsTheShorterDirectProof(bool canPathfind)
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query, neutral: true, limits: ShortRayLimits());
        var actor = Agent(query);
        actor.Position += Vector3d.Right * 2;
        var steering = new NavSteering(context) { CanPathfind = canPathfind };
        steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        steering.ApplyGuidedTrekRequest(query.WithStartState(actor.Position, TraversalMedium.Solid), actor, TraversalMedium.Solid);
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
        context.LateSimulate();

        context.Simulate();
        Assert.True(GetTicket(steering)!.IsDirect);
        Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
        context.LateSimulate();

        // Move between publication and the next validation turn.
        actor.Position = query.Start.Position;
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
        context.LateSimulate();
        Assert.Equal(canPathfind, steering.ShouldMove);
        Assert.Equal(canPathfind ? NavigationGuideStatus.LocalRecoveryRequired : NavigationGuideStatus.CapacityExceeded,
            steering.LastAcquisitionStatus);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        if (canPathfind)
        {
            for (int frame = 0; frame < 16 && !steering.HasNavigationGuidance; frame++)
            {
                context.Simulate();
                steering.Simulate(actor, out _);
                context.LateSimulate();
            }
            Assert.True(steering.HasNavigationGuidance);
            Assert.Equal(actor.Position, steering.CurrentQuery!.Value.Start.Position);
            steering.StopMove();
        }
    }

    // The direct leg spans four cells. A single graph step still fits.
    private static NavigationQueryLimits ShortRayLimits() =>
        PlanarSchedulingTestSettings.Create(rayIntervals: 3).QueryLimits;

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void NearWalkerCanFinishWhileTheFartherOrderStillNeedsWork(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var far,
            scheduling: new NavigationSchedulingSettings(nodeStepLimit: 1, edgeStepLimit: 1, operationStepLimit: 1));
        var near = far.WithStartState(far.End.Position - Vector3d.Right, TraversalMedium.Solid);
        var leader = Agent(near);
        var follower = Agent(far);
        var first = new NavSteering(context);
        var second = new NavSteering(context);
        first.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        second.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        first.ApplyGuidedTrekRequest(near, leader, TraversalMedium.Solid);
        second.ApplyGuidedTrekRequest(far, follower, TraversalMedium.Solid);

        // Toll cells require graph travel. Each actor commits only its own checked step.
        bool finishedWhileWaiting = false;
        for (int frame = 0; frame < 256 && !second.IsAtDestination; frame++)
        {
            context.Simulate();
            first.Simulate(leader, out _);
            second.Simulate(follower, out _);
            var earlyStep = first.SuggestDisplacement(Fixed64.Half);
            var laterStep = second.SuggestDisplacement(Fixed64.Half);
            leader.Position += earlyStep;
            follower.Position += laterStep;
            context.LateSimulate();

            Assert.InRange(context.Guides.Scheduler.LastFrameOperationCount, 0, 1);
            if (first.IsAtDestination && second.IsAwaitingGuidance)
            {
                Assert.Equal(near.End.Position, leader.Position);
                Assert.Equal(far.Start.Position, follower.Position);
                finishedWhileWaiting = true;
            }
        }

        Assert.True(finishedWhileWaiting);
        Assert.True(second.IsAtDestination);
        Assert.Equal(far.End.Position, follower.Position);
        first.StopMove();
        second.StopMove();
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
    }

    [Fact]
    public void SmallerOrderFitsBesideASlowCollectorEvenWithAPausedHead()
    {
        const int mapBytes = sizeof(char) * 11; // "acquisition"
        const int large = (int)PathQueryBatchItem.LogicalRetainedBytes + 3 * mapBytes;
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            scheduling: new NavigationSchedulingSettings(2, 2 * large - mapBytes, operationStepLimit: 1));
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(query, out var held));
        using var collector = held!;
        var paused = Start(context, query);
        var peer = Start(context, new PathQuery(query.Start, new NavigationEndpoint(query.End.Position),
            query.Agent, query.AreaPolicy, query.Traversal, query.Algorithm, query.Budget, query.AllowTransitions));
        var actor = Agent(query);
        paused.Simulate(Agent(query), out _);
        peer.Simulate(actor, out _);
        for (int frame = 0; frame < 128 && !peer.HasNavigationGuidance; frame++)
        {
            context.Simulate();
            peer.Simulate(actor, out _);
            context.LateSimulate();
        }
        Assert.True(peer.HasNavigationGuidance);
        Assert.Equal(NavigationGuideStatus.Success, collector.Status);
        paused.StopMove();
        peer.StopMove();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImpossibleDescriptorEndsTheIntent(bool batch)
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            scheduling: new NavigationSchedulingSettings(maxRetainedDescriptorBytes: batch ? 65536 : 1),
            limits: batch ? PlanarSchedulingTestSettings.Create(maxBatchDescriptorBytes: 1).QueryLimits : null);
        var steering = Start(context, query);
        var actor = Agent(query);
        for (int frame = 0; frame < 32 && steering.ShouldMove; frame++)
        {
            context.Simulate();
            steering.Simulate(actor, out _);
            context.LateSimulate();
        }
        Assert.False(steering.ShouldMove);
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, steering.LastAcquisitionStatus);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void IndependentSearchCanPassAnOccupiedPoolAndWaitersResumeInOrder(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var query,
            scheduling: new NavigationSchedulingSettings(operationStepLimit: 1));
        var held = Fill(context, query);
        try
        {
            var oldest = Start(context, query);
            var second = Start(context, query);
            var peer = Start(context, Other(query));
            var a = Agent(query);
            var b = Agent(query);
            var c = Agent(query);
            for (int frame = 0; frame < 128 && !peer.HasNavigationGuidance; frame++)
            {
                context.Simulate();
                Assert.InRange(context.Guides.Scheduler.LastFrameOperationCount, 0, 1);
                oldest.Simulate(a, out _);
                second.Simulate(b, out _);
                peer.Simulate(c, out _);
                context.LateSimulate();
            }
            Assert.True(peer.HasNavigationGuidance);
            peer.StopMove();
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, oldest.LastAcquisitionStatus);
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, second.LastAcquisitionStatus);
            Assert.True(oldest.IsAwaitingGuidance);
            Assert.Equal(2, context.Guides.Scheduler.RetainedRequestCount);
            Assert.Equal(0, context.Pathing.NavigationGraphStore.ActiveLeaseCount);
            held[0].Dispose();
            held[0] = Hold(context, query); // Immediate took the slot before a Scheduled turn.
            context.Simulate();
            Assert.Equal(Vector3d.Zero, oldest.Simulate(a, out _));
            context.LateSimulate();
            held[0].Dispose();
            for (int frame = 0; frame < 128 && !oldest.HasNavigationGuidance; frame++)
            {
                context.Simulate();
                second.Simulate(b, out _);
                oldest.Simulate(a, out _);
                context.LateSimulate();
            }
            Assert.True(oldest.HasNavigationGuidance);
            Assert.False(second.HasNavigationGuidance);
            oldest.StopMove();
            second.StopMove();
            Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
            Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
        }
        finally
        {
            foreach (var lease in held)
                lease.Dispose();
        }
    }

    [Fact]
    public void ResetDropsBothBlockedListsAndUnsubmittedOrders()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            scheduling: new NavigationSchedulingSettings(maxRetainedRequests: 4));
        var held = Fill(context, query);
        var routes = Fill(context, Other(query));
        try
        {
            var waiting = new NavSteering[5];
            for (int i = 0; i < waiting.Length; i++)
            {
                waiting[i] = Start(context, i % 2 == 0 ? query : Other(query));
                waiting[i].Simulate(Agent(query), out _);
            }
            for (int i = 0; i < 16; i++)
                context.Simulate();
            var scheduler = context.Guides.Scheduler;
            Assert.True(scheduler.RetainedFlowProofBytes > 0);
            scheduler.Reset();
            Assert.Equal(0, scheduler.RetainedRequestCount);
            Assert.Equal(0, scheduler.RetainedFlowProofBytes);
            foreach (var steering in waiting)
                steering.StopMove();
        }
        finally
        {
            foreach (var lease in held)
                lease.Dispose();
            foreach (var lease in routes)
                lease.Dispose();
        }
    }

    private static IDisposable[] Fill(TrailblazerWorldContext context, PathQuery query)
    {
        var limits = context.Settings.QueryLimits;
        var leases = new IDisposable[query.Algorithm == PathAlgorithm.AStar
            ? limits.MaxAStarActivePayloadLeases : limits.MaxFlowActivePayloadLeases];
        for (int i = 0; i < leases.Length; i++)
            leases[i] = Hold(context, query);
        return leases;
    }

    private static IDisposable Hold(TrailblazerWorldContext context, PathQuery query)
    {
        if (query.Algorithm == PathAlgorithm.AStar)
        {
            Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(query, out var lease));
            return lease!.Value;
        }
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(query, out var field));
        return field!.Value;
    }

    private static PathQuery Other(PathQuery query) => new(query.Start, query.End, query.Agent, query.AreaPolicy,
        query.Traversal, query.Algorithm == PathAlgorithm.AStar ? PathAlgorithm.FlowField : PathAlgorithm.AStar,
        query.Budget, query.AllowTransitions);

    private static MockSteerAgent Agent(PathQuery query) => new(query.Start.Position) { NavigationProfile = query.Agent };

    private static NavSteering Start(TrailblazerWorldContext context, PathQuery query)
    {
        var steering = new NavSteering(context);
        steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        steering.ApplyPathQuery(query);
        return steering;
    }

    [Fact]
    public void UnusedTurnCannotSurviveAClockReset()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            scheduling: new NavigationSchedulingSettings(maxRetainedRequests: 1));
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(query, out var held));
        var actor = Start(context, query);
        actor.Simulate(Agent(query), out _);
        held!.Dispose();
        context.Simulate();
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, context.Guides.Schedule(query, out _));
        context.LateSimulate();
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(query, out var between));
        between!.Dispose();
        context.Reset();
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(query, out var fresh));
        fresh!.Dispose();
        actor.StopMove();
    }

    [Fact]
    public void AGrantNeverRotatesTheNextOrderPastAPausedActorWhenOnlyOneDescriptorFits()
    {
        const int bytes = (int)PathQueryBatchItem.LogicalRetainedBytes + 3 * sizeof(char) * 11;
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            scheduling: new NavigationSchedulingSettings(2, 2 * bytes - 1));
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(query, out var held));
        var paused = Start(context, query);
        var peer = Start(context, query);
        paused.Simulate(Agent(query), out _);
        var actor = Agent(query);
        peer.Simulate(actor, out _);
        held!.Dispose();
        for (int frame = 0; frame < 16 && !peer.HasNavigationGuidance; frame++)
        {
            context.Simulate();
            peer.Simulate(actor, out _);
            context.LateSimulate();
        }
        Assert.True(peer.HasNavigationGuidance);
        paused.StopMove();
        peer.StopMove();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdmissionOffersLeaveSurplusCapacityForNewOrders(bool replacement)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            scheduling: new NavigationSchedulingSettings(maxRetainedRequests: 2));
        var scheduler = context.Guides.Scheduler;
        context.Guides.Schedule(query, out var first);
        context.Guides.Schedule(query, out var second);
        var paused = Start(context, query);
        paused.Simulate(Agent(query), out _);
        first!.Dispose();
        second!.Dispose();
        context.Simulate();
        var attempt = new NavigationAdmissionAttempt(null, replacement);
        Assert.Equal(NavigationGuideStatus.Pending,
            scheduler.Schedule(query, out var extra, NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
        Assert.Equal(NavigationGuideStatus.CapacityExceeded,
            scheduler.Schedule(query, out _, NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
        paused.Simulate(Agent(query), out _);
        Assert.Equal(2, scheduler.RetainedRequestCount);
        extra!.Dispose();
        paused.StopMove();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SmallerReservationCanPassWhenALargerOneCannotFit(bool cancel)
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query);
        var cache = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        var limits = context.Settings.QueryLimits;
        long small = NavigationAStarPayload.GetMaximumRetainedBytes(limits.AStarWorkspaceGuidePointCapacity, 0,
            limits.AStarWorkspaceComponentCapacity, limits.AStarWorkspaceEndpointPageCapacity);
        Assert.True(small < limits.MaxAStarSinglePayloadBytes);
        var reservations = new NavigationAStarPayloadReservation[limits.MaxAStarActivePayloadLeases];
        try
        {
            long reserve = limits.MaxAStarActivePayloadBytes - small;
            int count = 0;
            while (reserve > 0)
            {
                long chunk = Math.Min(reserve, limits.MaxAStarSinglePayloadBytes);
                Assert.True(cache.TryReservePayload(chunk, out reservations[count++]));
                reserve -= chunk;
            }
            Assert.True(cache.TryReservePayload(1, out reservations[count]));
            var large = Start(context, new PathQuery(query.Start, query.End, query.Agent, query.AreaPolicy,
                query.Traversal, query.Algorithm, query.Budget, allowTransitions: true));
            var peer = Start(context, query);
            var actor = Agent(query);
            large.Simulate(Agent(query), out _);
            peer.Simulate(actor, out _);
            for (int frame = 0; frame < 16 && peer.LastAcquisitionStatus != NavigationGuideStatus.CapacityExceeded; frame++)
            {
                context.Simulate();
                peer.Simulate(actor, out _);
                context.LateSimulate();
            }
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, peer.LastAcquisitionStatus);
            cache.ReleasePayloadReservation(ref reservations[count]);
            if (!cancel)
            {
                for (int frame = 0; frame < 16 && !peer.HasNavigationGuidance; frame++)
                {
                    context.Simulate();
                    peer.Simulate(actor, out _);
                    context.LateSimulate();
                }
                Assert.True(peer.HasNavigationGuidance);
            }
            peer.StopMove();
            large.StopMove();
            Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        }
        finally
        {
            for (int index = 0; index < reservations.Length; index++)
                cache.ReleasePayloadReservation(ref reservations[index]);
        }
    }

    [Fact]
    public void PausedActorDoesNotKeepReceivingOffersUntilItStepsAgain()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            scheduling: new NavigationSchedulingSettings(maxRetainedRequests: 2));
        context.Guides.Schedule(query, out var first);
        context.Guides.Schedule(query, out var second);
        var paused = Start(context, query);
        paused.Simulate(Agent(query), out _);
        first!.Dispose();
        second!.Dispose();
        context.Simulate();
        context.LateSimulate();
        context.Simulate();
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(query, out var a));
        Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(query, out var b));
        a!.Dispose();
        b!.Dispose();
        paused.Simulate(Agent(query), out _);
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        paused.StopMove();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    public void FixedSearchOrPayloadLimitCannotBeRepairedByWaiting(PathAlgorithm algorithm, bool payload)
    {
        var settings = payload ? PlanarSchedulingTestSettings.Create(singlePayloadBytes: 1)
            : PlanarSchedulingTestSettings.Create(goalNodeCapacity: 1);
        using var context = CreateContext(algorithm, out var query, limits: settings.QueryLimits);
        var steering = Start(context, query);
        var actor = Agent(query);
        for (int frame = 0; frame < 32 && steering.ShouldMove; frame++)
        {
            context.Simulate();
            steering.Simulate(actor, out _);
            context.LateSimulate();
        }
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, steering.LastAcquisitionStatus);
        Assert.False(steering.ShouldMove);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Fact]
    public void CapacityWaitRechecksWorldEvenIfNoLeaseReturns()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query);
        var leases = Fill(context, query);
        var steering = Start(context, query);
        var actor = Agent(query);
        try
        {
            for (int frame = 0; frame < 32 && steering.LastAcquisitionStatus != NavigationGuideStatus.CapacityExceeded; frame++)
            {
                context.Simulate();
                steering.Simulate(actor, out _);
                context.LateSimulate();
            }
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, steering.LastAcquisitionStatus);
            var grid = context.World.ActiveGrids[0];
            Assert.True(grid.TryGetVoxel(new VoxelIndex(2, 0, 0), out var voxel));
            Assert.True(grid.TryAddObstacle(voxel!, context.World.AllocateObstacleToken()));
            Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Schedule(Other(query), out var later));
            using (later)
            {
                context.Simulate();
                Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
                Assert.Equal(NavigationGuideStatus.Stale, steering.LastAcquisitionStatus);
                context.LateSimulate();
            }
            Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
        }
        finally
        {
            steering.StopMove();
            foreach (var lease in leases)
                lease.Dispose();
        }
    }

    [Fact]
    public void RepeatedRefusalKeepsOneTurnAndSharesTheFrameWithAnActiveBuild()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            scheduling: new NavigationSchedulingSettings(2, operationStepLimit: 4));
        var scheduler = context.Guides.Scheduler;
        context.Guides.Schedule(query, out var first);
        context.Guides.Schedule(query, out var second);
        using var retained = first!;
        var attempt = new NavigationAdmissionAttempt(null);
        for (int i = 0; i < 2; i++)
            Assert.Equal(NavigationGuideStatus.CapacityExceeded,
                scheduler.Schedule(query, out _, NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
        second!.Dispose();
        context.Simulate();
        Assert.Equal(4, scheduler.LastFrameOperationCount);
        Assert.Equal(NavigationGuideStatus.Pending, scheduler.Schedule(query, out var next,
            NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
        next!.Dispose();
        Assert.Equal(1, scheduler.RetainedRequestCount);
        Assert.Null(attempt.Interest!.Owner);
    }

    [Fact]
    public void CancelledLeaderCannotReturnToTheWaitListAtPublication()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            scheduling: new NavigationSchedulingSettings(operationStepLimit: 1));
        var scheduler = context.Guides.Scheduler;
        var leases = Fill(context, query);
        try
        {
            var attempt = new NavigationAdmissionAttempt(null);
            Assert.Equal(NavigationGuideStatus.Pending, scheduler.Schedule(query, out var first,
                NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
            Assert.Equal(NavigationGuideStatus.Pending, scheduler.Schedule(query, out var second,
                NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
            using var leader = first!;
            using var next = second!;
            for (int i = 0; i < 32 && leader.Phase != NavigationGuideRequestPhase.Publication; i++)
                context.Simulate();
            Assert.Equal(NavigationGuideRequestPhase.Publication, leader.Phase);
            leader.Dispose();
            for (int i = 0; i < 32 && next.Phase != NavigationGuideRequestPhase.WaitingForCapacity; i++)
                context.Simulate();
            Assert.Equal(NavigationGuideStatus.Cancelled, leader.Status);
            Assert.Equal(NavigationGuideRequestPhase.WaitingForCapacity, next.Phase);
            Assert.Equal(1, scheduler.RetainedRequestCount);
            next.Dispose();
            Assert.Equal(0, scheduler.RetainedFlowProofBytes);
        }
        finally
        {
            foreach (var lease in leases)
                lease.Dispose();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void FixedGoalBufferCannotFitTheAdmittedRegion(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var query,
            limits: PlanarSchedulingTestSettings.Create(goalNodeCapacity: 1).QueryLimits);
        var steering = Start(context, new PathQuery(query.Start, query.End, query.Agent, query.AreaPolicy,
            query.Traversal, algorithm, query.Budget, false, arrivalRadius: Fixed64.One));
        var actor = Agent(query);
        for (int frame = 0; frame < 64 && steering.ShouldMove; frame++)
        {
            context.Simulate();
            steering.Simulate(actor, out _);
            context.LateSimulate();
        }
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, steering.LastAcquisitionStatus);
        Assert.False(steering.ShouldMove);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SnapshotPressureDoesNotParkOrEndTheOrder(bool direct)
    {
        // Direct travel needs a snapshot but can succeed without a
        // graph batch. A refused graph snapshot has no payload to wait for.
        using var context = CreateContext(PathAlgorithm.FlowField, out var query, neutral: direct,
            limits: direct ? PlanarSchedulingTestSettings.Create(maxBatchDescriptorBytes: 1).QueryLimits : null);
        if (!direct)
            query = new PathQuery(query.Start, query.End, query.Agent, query.AreaPolicy, query.Traversal,
                query.Algorithm, query.Budget, false, arrivalRadius: Fixed64.Quarter);
        var steering = Start(context, query);
        var actor = Agent(query);
        steering.Simulate(actor, out _);
        var held = new NavigationWorldGraphLease?[context.Settings.MaxConcurrentSnapshotLeases];
        try
        {
            for (int i = 0; i < held.Length; i++)
                held[i] = context.Pathing.NavigationGraphStore.TryAcquire();
            context.Simulate();
            steering.Simulate(actor, out _);
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, steering.LastAcquisitionStatus);
            Assert.True(steering.IsAwaitingGuidance);
            Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
            context.LateSimulate();
        }
        finally
        {
            foreach (var lease in held)
                lease?.Dispose();
        }
        for (int frame = 0; frame < 32 && steering.IsAwaitingGuidance; frame++)
        {
            context.Simulate();
            steering.Simulate(actor, out _);
            context.LateSimulate();
        }
        Assert.True(direct ? steering.HasLineOfSightPath : steering.HasNavigationGuidance);
        steering.StopMove();
    }

    [Fact]
    public void ImmediateRefillsBetweenProbeAndActivationCannotStarveAnotherPool()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            scheduling: new NavigationSchedulingSettings(operationStepLimit: 1));
        var scheduler = context.Guides.Scheduler;
        var held = Fill(context, query);
        try
        {
            var attempt = new NavigationAdmissionAttempt(null);
            scheduler.Schedule(query, out var first, NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt);
            scheduler.Schedule(query, out var second, NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt);
            using var a = first!;
            using var b = second!;
            const NavigationGuideRequestPhase parked = NavigationGuideRequestPhase.WaitingForCapacity;
            for (int frame = 0; frame < 64 && b.Phase != parked; frame++)
                context.Simulate();
            Assert.Equal(parked, a.Phase);
            Assert.Equal(parked, b.Phase);

            context.Guides.Schedule(Other(query), out var later);
            using var independent = later!;
            int refills = 0;
            for (int frame = 0; frame < 128 && independent.Status == NavigationGuideStatus.Pending; frame++)
            {
                bool offer = a.Phase == parked && b.Phase == parked;
                if (offer)
                    held[0].Dispose();
                context.Simulate();
                if (offer)
                {
                    held[0] = Hold(context, query);
                    if (a.Phase != parked || b.Phase != parked)
                        refills++;
                }
            }
            Assert.True(refills > 0);
            Assert.Equal(NavigationGuideStatus.Success, independent.Status);
            Assert.Equal(NavigationGuideStatus.Pending, a.Status);
            Assert.Equal(NavigationGuideStatus.Pending, b.Status);
        }
        finally
        {
            foreach (var lease in held)
                lease.Dispose();
        }
    }
}
