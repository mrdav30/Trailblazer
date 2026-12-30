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
    public void ProofLargerThanActiveEnvelope_IsImpossibleEvenWhenEveryOtherReservationReturns()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query);
        using var ticket = Schedule(context, query);
        var cache = new NavigationAStarPayloadCache(context.World, 0, maxSinglePayloadBytes: 16,
            maxActivePayloadBytes: 19, maxActiveLeases: 2);
        Assert.True(cache.TryReservePayload(16, out var payload));
        Assert.True(cache.TryReservePayload(1, out var other));
        var pressure = new NavigationPayloadShortfall { Controller = ticket, PayloadBytes = 16 };
        Assert.False(cache.TryReserveEndpointProof(4, ref pressure));
        Assert.Equal(NavigationPayloadShortfall.Impossible, pressure.BlockedReservation);
        Assert.False(cache.TryReserveEndpointProof(3, ref pressure));
        Assert.Equal(19, pressure.BlockedReservation);
        cache.ReleasePayloadReservation(ref payload);
        Assert.False(cache.CanReservePayload(pressure.BlockedReservation, out var hasSlot));
        Assert.True(hasSlot);
        cache.ReleasePayloadReservation(ref other);
        Assert.True(cache.CanReservePayload(pressure.BlockedReservation, out _));
        Assert.Equal(NavigationPayloadShortfall.Impossible, cache.GetPayloadShortfall(19));
    }

    [Fact]
    public void DeniedReservation_WhenProofDoesNotFit_CanReadmitWithoutLosingItsTicket()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query,
            new NavigationSchedulingSettings(maxRetainedDescriptorBytes: NavigationFlowAdmissionProof.Reservation - 1),
            limits: CohortLimits(1));
        using var ticket = Schedule(context, query);
        var cache = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        Assert.True(cache.TryReservePayload(1, out var other));
        try
        {
            Assert.True(DenyReservation(context, ticket) > 0);
            Assert.Null(ticket.FlowProof);
            Assert.Equal(0, context.Pathing.NavigationGraphStore.ActiveLeaseCount);
        }
        finally { cache.ReleasePayloadReservation(ref other); }
        Complete(context, ticket);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void DeniedReservation_ReplaysOnlySingleGoalAdmissionsAndOnlyOnTheSameWorld(
        PathAlgorithm algorithm, bool region)
    {
        using var context = CreateContext(algorithm, out var query, limits: CohortLimits(1));
        if (region)
            query = new PathQuery(query.Start, query.End, query.Agent, query.AreaPolicy, query.Traversal,
                algorithm, query.Budget, query.AllowTransitions, arrivalRadius: Fixed64.One);
        using var ticket = Schedule(context, query);
        var aStar = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        var flow = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        Assert.True(aStar.TryReservePayload(1, out var route));
        Assert.True(flow.TryReservePayload(1, out var field));
        try
        {
            long bytes = DenyReservation(context, ticket);
            Assert.True(bytes > 0);
            Assert.False(algorithm == PathAlgorithm.AStar ? aStar.CanReservePayload(bytes, out _) : flow.CanResume(bytes));
            Assert.Equal(region, ticket.FlowProof == null);
            var proof = ticket.FlowProof;
            Assert.Equal(bytes, DenyReservation(context, ticket));
            Assert.Same(proof, ticket.FlowProof);
            var grid = context.World.ActiveGrids[0];
            Assert.True(grid.TryGetVoxel(new VoxelIndex(1, 0, 0), out var voxel));
            Assert.True(grid.TryAddObstacle(voxel!, context.World.AllocateObstacleToken()));
            if (algorithm == PathAlgorithm.AStar)
            {
                context.Pathing.NavigationAStarAdmissionGate.Begin(query, out var fresh, controller: ticket);
                using (fresh) Assert.Equal(0, fresh.BlockedPayloadBytes);
            }
            else
            {
                context.Pathing.NavigationFlowAdmissionGate.Begin(query, out var fresh, controller: ticket);
                using (fresh) Assert.Equal(0, fresh.BlockedReservation);
            }
            Assert.Null(ticket.FlowProof);
            Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
            Assert.Equal(0, context.Pathing.NavigationGraphStore.ActiveLeaseCount);
        }
        finally
        {
            aStar.ReleasePayloadReservation(ref route);
            flow.ReleasePayloadReservation(ref field);
        }
    }

    [Fact]
    public void CachedFlow_AlreadyLiveNeedsOnlyAReaderAndDoesNotChargeThePayloadTwice()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query, limits: CohortLimits(1));
        var cache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        using var ticket = Schedule(context, query);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(query, out var reader));
        long version;
        using (reader)
        {
            version = DenyReservation(context, ticket);
            Assert.True(version > 0);
            Assert.False(cache.CanResume(version));
            Assert.Equal(1, cache.ActiveLeaseCount);
        }
        Assert.True(cache.CanResume(version));
        Complete(context, ticket);
        Assert.Equal(1, cache.AcquisitionDiagnostics.BuildStarts);
    }

    [Fact]
    public void ColdFlow_AnotherOriginPublishesCoverageWithoutReturningAnyBytes()
    {
        using var fixture = NavigationFlowFieldCacheTestHarness.CreateLine(Fixed64.Zero);
        var field = fixture.Far;
        long bytes = field.RetainedBytes;
        using var cache = new NavigationFlowFieldPayloadCache(fixture.World, 1, bytes, bytes, bytes,
            2, 1, NavigationFlowFieldCacheTestHarness.CreateImmediateRayWorkspace());
        Assert.True(cache.TryReservePayload(bytes, out var build));
        Assert.False(cache.TryReservePayload(bytes, out _, out long version));
        Assert.False(cache.CanResume(version));
        Assert.Equal(NavigationFlowFieldStatus.Success, cache.TryPublishOrPromote(fixture.Store,
            field, fixture.FarOrigin, ref build, out var publisher));
        using (publisher)
        {
            Assert.True(cache.CanResume(version));
            Assert.Equal(NavigationFlowFieldStatus.Success, cache.TryCheckout(fixture.Store,
                fixture.Graph, field.Key, fixture.NearOrigin, out var follower, out _));
            using (follower)
            {
                Assert.Equal(bytes, cache.LeasedBytes);
                Assert.Equal(2, cache.ActiveLeaseCount);
            }
        }
    }

    [Fact]
    public void ControllerLeader_CanTransferTheOnlyAffordableAStarProof()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query);
        var store = context.Pathing.NavigationGraphStore;
        var gate = context.Pathing.NavigationAStarAdmissionGate;
        var cache = gate.PayloadCache;
        gate.Begin(query, out var seed);
        using var source = new NavigationCohortSource();
        using (seed)
        {
            seed.AdvanceAdmission(4096, 4096);
            seed.AdvanceSearch(0, 4096, 4096, 4096, 4096);
            seed.PublishReadyPrefix(1);
            source.AStar = seed.TakeResult(0);
        }
        var payload = source.AStar.Payload;
        long reserved = payload.Dependencies.RetainedBytes;
        Assert.True(cache.TryReserveEndpointProof(reserved));
        Assert.True(cache.TryAttachEndpointProof(source.AStar, payload.Dependencies, ref reserved));
        long held = context.Settings.QueryLimits.MaxAStarActivePayloadBytes - cache.LeasedBytes;
        Assert.True(cache.TryReserveEndpointProof(held));
        try
        {
            Assert.Equal(NavigationAStarQueryStatus.CapacityExceeded, cache.TryCheckoutShared(
                store, store.Current, payload.Key, source, null, out _, preserveSourceProof: true));
            Assert.Equal(NavigationAStarQueryStatus.Success, cache.TryCheckoutShared(
                store, store.Current, payload.Key, source, null, out var sole,
                preserveSourceProof: true, transferIfProofFull: true));
            using (sole)
            {
                Assert.True(source.IsEmpty);
                Assert.Same(payload.Dependencies, sole!.EndpointProof);
                Assert.Equal(1, cache.ActiveLeaseCount);
            }
        }
        finally { cache.ReleaseEndpointProof(ref held); }
        Assert.Equal(0, cache.LeasedBytes);
    }

    [Fact]
    public void ControllerLeader_CanTransferTheOnlyAffordableFlowProofAndReleasingItWakesWaiters()
    {
        using var fixture = NavigationFlowFieldCacheTestHarness.CreateLine(Fixed64.Zero);
        var field = fixture.Far;
        var proof = field.Dependencies;
        using var cache = new NavigationFlowFieldPayloadCache(fixture.World, 0, 0, field.RetainedBytes,
            field.RetainedBytes + proof.RetainedBytes, 2, 1, NavigationFlowFieldCacheTestHarness.CreateImmediateRayWorkspace());
        using var source = new NavigationCohortSource();
        Assert.True(cache.TryReservePayload(field.RetainedBytes, out var reservation));
        Assert.Equal(NavigationFlowFieldStatus.Success, cache.TryPublishOrPromote(fixture.Store,
            field, fixture.FarOrigin, ref reservation, out source.Flow));
        source.HasFlow = true;
        long reserved = proof.RetainedBytes;
        Assert.True(cache.TryReserveEndpointProof(reserved));
        Assert.True(cache.TryAttachEndpointProof(source.Flow, proof, ref reserved));
        Assert.False(cache.TryReservePayload(1, out _, out long version));
        Assert.Equal(NavigationFlowFieldStatus.Success, cache.TryCheckoutShared(
            fixture.Store, fixture.Graph, field.Key, fixture.FarOrigin, source, null, out var sole, out _,
            preserveSourceProof: true, transferIfProofFull: true));
        Assert.True(source.IsEmpty);
        Assert.False(cache.CanResume(version));
        Assert.Equal(field.RetainedBytes + proof.RetainedBytes, cache.LeasedBytes);
        using var next = new NavigationCohortSource { Flow = sole, HasFlow = true, Transfer = true };
        Assert.Equal(NavigationFlowFieldStatus.Success, cache.TryCheckoutShared(
            fixture.Store, fixture.Graph, field.Key, fixture.FarOrigin, next, null, out var reader, out _));
        using (reader)
        {
            Assert.True(cache.CanResume(version));
            Assert.Equal(field.RetainedBytes, cache.LeasedBytes);
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SharedReader_WithAdditionalEndpointReads_MustWaitForPayloadAndProof(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var query);
        using var ticket = Schedule(context, query);
        using var source = new NavigationCohortSource();
        var store = context.Pathing.NavigationGraphStore;
        var limits = context.Settings.QueryLimits;
        // Model a pin whose route is still current, but whose evidence does
        // not certify the follower's additional endpoint reads.
        var reads = new GraphDependencyStamp(query.AreaPolicy,
            Array.Empty<GraphComponentDependency>(), Array.Empty<GraphPageDependency>());
        if (algorithm == PathAlgorithm.AStar)
        {
            var gate = context.Pathing.NavigationAStarAdmissionGate;
            var cache = gate.PayloadCache;
            gate.Begin(query, out var seed);
            using (seed)
            {
                seed.AdvanceAdmission(4096, 4096);
                seed.AdvanceSearch(0, 4096, 4096, 4096, 4096);
                seed.PublishReadyPrefix(1);
                using var lease = seed.TakeResult(0);
                var original = lease.Payload;
                cache.RemoveExact(original);
                var payload = new NavigationAStarPayload(original.Key, original.GuidePoints,
                    original.TransitionInstructions, original.Cost, reads, original.WorldChangeSequence,
                    original.Status, original.CompositionReadSequence);
                Assert.True(cache.TryReservePayload(payload.RetainedBytes, out var reservation));
                Assert.True(cache.TryPublish(payload, store, ref reservation, out var pin));
                source.AStar = pin;
            }
            long held = limits.MaxAStarActivePayloadBytes - cache.LeasedBytes;
            Assert.True(cache.TryReserveEndpointProof(held));
            try
            {
                long blocked = DenyReservation(context, ticket, source);
                Assert.True(blocked > cache.LeasedBytes);
                Assert.False(cache.CanReservePayload(blocked, out _));
            }
            finally { cache.ReleaseEndpointProof(ref held); }
        }
        else
        {
            var gate = context.Pathing.NavigationFlowAdmissionGate;
            var cache = gate.PayloadCache;
            gate.Begin(query, out var seed);
            using (seed)
            {
                seed.AdvanceAdmission(4096, 4096);
                seed.AdvanceSearch(0, 4096, 4096, 4096, 4096);
                seed.PublishReadyPrefix(1);
                using var lease = seed.TakeResult(0);
                Assert.Equal(NavigationFlowFieldStatus.Success, lease.PayloadLease.TryGetPayload(out var original));
                cache.RemoveExact(original);
                var payload = new NavigationFlowFieldPayload(original.Key, original.Nodes, original.AddressLookupOrdinals,
                    original.TransitionInstructions, reads, original.FirstExcludedCost, original.WorldChangeSequence,
                    original.CompositionReadSequence);
                Assert.True(cache.TryReservePayload(payload.RetainedBytes, out var reservation));
                Assert.Equal(NavigationFlowFieldStatus.Success, cache.TryPublishOrPromote(store, payload,
                    lease.ResolvedOrigin, ref reservation, out source.Flow));
                source.HasFlow = true;
            }
            long held = limits.MaxFlowActivePayloadBytes - cache.LeasedBytes;
            Assert.True(cache.TryReserveEndpointProof(held));
            try
            {
                long blocked = DenyReservation(context, ticket, source);
                Assert.True(blocked > 0);
                Assert.False(cache.CanResume(blocked));
                long ownCheckout = DenyReservation(context, ticket);
                Assert.False(cache.CanResume(ownCheckout));
                Assert.False(cache.CanResume(blocked));
            }
            finally { cache.ReleaseEndpointProof(ref held); }
        }
        Assert.Null(ticket.FlowProof);
        Assert.Equal(0, store.ActiveLeaseCount);
        source.Dispose();
        Complete(context, ticket);
    }

    private static long DenyReservation(TrailblazerWorldContext context, NavigationGuideRequest ticket,
        NavigationCohortSource? source = null)
    {
        if (ticket.Algorithm == PathAlgorithm.AStar)
        {
            var gate = context.Pathing.NavigationAStarAdmissionGate;
            Assert.Equal(NavigationAStarQueryStatus.Pending, gate.Begin(ticket.Query, out var work, source, ticket));
            using (work)
            {
                for (int i = 0; i < 4096 && !work.IsAdmissionComplete; i++) work.AdvanceAdmission(1, 1);
                work.PublishReadyPrefix(1);
                Assert.Equal(NavigationAStarQueryStatus.CapacityExceeded, work.GetStatus(0));
                return work.BlockedPayloadBytes;
            }
        }
        else
        {
            var gate = context.Pathing.NavigationFlowAdmissionGate;
            Assert.Equal(NavigationFlowQueryStatus.Pending, gate.Begin(ticket.Query, out var work,
                scheduled: true, sharedSource: source, controller: ticket));
            using (work)
            {
                for (int i = 0; i < 4096 && !work.IsAdmissionComplete; i++) work.AdvanceAdmission(1, 1);
                work.PublishReadyPrefix(1);
                Assert.Equal(NavigationFlowQueryStatus.CapacityExceeded, work.GetStatus(0));
                return work.BlockedReservation;
            }
        }
    }
}
