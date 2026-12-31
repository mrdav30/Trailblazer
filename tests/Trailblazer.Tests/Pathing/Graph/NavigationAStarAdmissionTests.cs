using System;
using System.Reflection;
using System.Threading;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed class NavigationAStarAdmissionTests
{
    [Fact]
    public void EndpointProof_AttachmentMustAccountReplacementAndRejectForeignOrReleasedOwnership()
    {
        using var world = new GridWorld();
        var graph = CreateLineGraph(world, out var start, out var end);
        using var store = CreateStore(graph, 2);
        var cache = new NavigationAStarPayloadCache(world, 0, 0, 100_000, 100_000, 3);
        var foreign = new NavigationAStarPayloadCache(world, 0, 0, 100_000, 100_000, 3);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        using var seed = BeginReservedQuery(world, store, Query(start, end, 2), workspace, cache);
        DrainQuery(seed);
        using var lease = seed.TakeResult();
        var proof = lease.Payload.Dependencies;
        long baseline = cache.LeasedBytes;
        long reservation = 0;
        foreign.TryAttachEndpointProof(lease, proof, ref reservation).Should().BeFalse();
        Action unreserved = () => cache.TryAttachEndpointProof(lease, proof, ref reservation);
        unreserved.Should().Throw<InvalidOperationException>();
        for (int replacement = 0; replacement < 2; replacement++)
        {
            reservation = proof.RetainedBytes;
            cache.TryReserveEndpointProof(reservation).Should().BeTrue();
            cache.TryAttachEndpointProof(lease, proof, ref reservation).Should().BeTrue();
            cache.LeasedBytes.Should().Be(baseline + proof.RetainedBytes);
            cache.ReservedPayloadBytes.Should().Be(0);
        }
        lease.Dispose();
        cache.TryAttachEndpointProof(lease, proof, ref reservation).Should().BeFalse();
        cache.LeasedBytes.Should().Be(0);
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void SharedCheckout_ShouldRecheckReplacementGraphsBeforeAndAfterTakingOwnership()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(world, out Vector3d start, out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, 2);
        var cache = new NavigationAStarPayloadCache(world, 0, 0, 100_000, 100_000, 3);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        using NavigationAStarQueryWork seed = BeginReservedQuery(world, store,
            Query(start, end, maxExpandedNodes: 2), workspace, cache);
        DrainQuery(seed);
        using var source = new NavigationCohortSource { AStar = seed.TakeResult() };
        NavigationAStarPayload payload = source.AStar.Payload;
        // Publishing an unrelated change preserves the route on the new root.
        store.TryPublish(graph.WithGraphVersion(graph.GraphVersion + 1))
            .Should().Be(NavigationCandidatePublication.Published);
        cache.TryCheckoutShared(store, graph, payload.Key, source, null, out var checkout)
            .Should().Be(NavigationAStarQueryStatus.Success);
        cache.ActiveLeaseCount.Should().Be(2);

        // A change after checkout releases only the reader, leaving the pin intact.
        store.TryPublish(graph.WithSurfaceComponents(NavigationSurfaceComponentIndex.Empty)
            .WithGraphVersion(graph.GraphVersion + 2)).Should().Be(NavigationCandidatePublication.Published);
        cache.CompleteSharedCheckoutValidation(store, graph, null, ref checkout)
            .Should().Be(NavigationAStarQueryStatus.Stale);
        checkout.Should().BeNull();

        source.Transfer = true;
        cache.TryCheckoutShared(store, graph, payload.Key, source, null, out var refused)
            .Should().Be(NavigationAStarQueryStatus.Stale);
        refused.Should().BeNull();
        source.AStar!.Payload.Should().BeSameAs(payload);
        cache.ActiveLeaseCount.Should().Be(1);
        cache.LeasedBytes.Should().Be(payload.RetainedBytes);
        source.Dispose();
        cache.ActiveLeaseCount.Should().Be(0);
        cache.LeasedBytes.Should().Be(0);
        cache.ReservedPayloadBytes.Should().Be(0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SharedAStarCheckout_ShouldPreserveSourceProofAcrossCloneAndTransfer(bool transfer, bool staleProof)
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(world, out Vector3d start, out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, 2);
        var cache = new NavigationAStarPayloadCache(world, 0, 0, 100_000, 100_000, 3);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        using NavigationAStarQueryWork seed = BeginReservedQuery(world, store,
            Query(start, end, maxExpandedNodes: 2), workspace, cache);
        DrainQuery(seed);
        using var source = new NavigationCohortSource { AStar = seed.TakeResult(), Transfer = true };
        NavigationAStarPayload payload = source.AStar.Payload;
        GraphDependencyStamp proof = payload.Dependencies;
        cache.TryCheckoutShared(store, graph, payload.Key, source, proof, out var first)
            .Should().Be(NavigationAStarQueryStatus.Success);
        source.AStar = first;
        source.Transfer = transfer;
        long bytes = cache.LeasedBytes;
        GraphDependencyStamp? supplied = staleProof
            ? new GraphDependencyStamp(new NavigationAreaPolicyKey("missing", 1),
                Array.Empty<GraphComponentDependency>(), Array.Empty<GraphPageDependency>()) : null;
        cache.TryCheckoutShared(store, graph, payload.Key, source, supplied, out var second,
            preserveSourceProof: !staleProof).Should().Be(staleProof
                ? NavigationAStarQueryStatus.Stale : NavigationAStarQueryStatus.Success);
        if (staleProof)
        {
            second.Should().BeNull();
            cache.LeasedBytes.Should().Be(bytes);
            cache.ActiveLeaseCount.Should().Be(1);
        }
        else
        {
            cache.LeasedBytes.Should().Be(bytes + (transfer ? 0 : proof.RetainedBytes));
            cache.ActiveLeaseCount.Should().Be(transfer ? 1 : 2);
            second!.EndpointProof.Should().BeSameAs(proof);
            cache.TryCreatePublicGuide(store, second, out var acquired).Should().Be(NavigationGuideStatus.Success);
            using var guide = acquired!.Value;
            source.Dispose();
            guide.Status.Should().Be(NavigationGuideStatus.Success);
            guide.TryGetCurrentStep(out var step).Should().Be(NavigationGuideStatus.Success);
            step.Address.Should().Be(payload.Key.Start);
        }
        source.Dispose();
        cache.ActiveLeaseCount.Should().Be(0);
        cache.LeasedBytes.Should().Be(0);
    }

    [Fact]
    public void SharedAStarAdmission_ReleasedSourceMustFailStaleWithoutStartingAnotherBuild()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(world, out Vector3d start, out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, 2);
        var cache = new NavigationAStarPayloadCache(world, 0, 0, 100_000, 100_000, 2);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        PathQuery query = Query(start, end, maxExpandedNodes: 2);
        using NavigationAStarQueryWork seed = BeginReservedQuery(world, store, query, workspace, cache);
        DrainQuery(seed);
        using var source = new NavigationCohortSource { AStar = seed.TakeResult() };
        seed.Dispose();
        using var follower = new NavigationAStarQueryWork(world, store, workspace, cache);
        NavigationAStarPayloadReservation reservation = default;
        follower.BeginReserved(query, store.TryAcquire()!, ref reservation, source);
        source.Dispose();
        DrainQuery(follower);
        follower.Status.Should().Be(NavigationAStarQueryStatus.Stale);
        cache.AcquisitionDiagnostics.BuildStarts.Should().Be(1);
        cache.AcquisitionDiagnostics.SharedFollowerCheckouts.Should().Be(0);
        cache.ActiveLeaseCount.Should().Be(0);
        cache.LeasedBytes.Should().Be(0);
        cache.ReservedPayloadBytes.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void SharedAStarSource_ExpiredGeneration_ShouldNotCheckoutOrReleaseReplacement()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(world, out Vector3d start, out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, 2);
        var cache = new NavigationAStarPayloadCache(world, 0, 0, 100_000, 100_000, 2);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        using NavigationAStarQueryWork seed = BeginReservedQuery(world, store,
            Query(start, end, maxExpandedNodes: 2), workspace, cache);
        DrainQuery(seed);
        NavigationAStarPayloadLease expired = seed.TakeResult();
        NavigationAStarPayload payload = expired.Payload;
        using var source = new NavigationCohortSource { AStar = expired };
        expired.Dispose();
        cache.TryReservePayload(payload.RetainedBytes, out NavigationAStarPayloadReservation reservation).Should().BeTrue();
        cache.TryPublish(payload, store, ref reservation, out NavigationAStarPayloadLease replacement).Should().BeTrue();
        using (replacement)
        {
            cache.TryCheckoutShared(store, graph, payload.Key, source, null, out _).Should().Be(NavigationAStarQueryStatus.Pending);
            source.Dispose();
            cache.ActiveLeaseCount.Should().Be(1, "the expired source generation does not own the pooled replacement");
            replacement.Payload.Should().BeSameAs(payload);
            cache.TryCheckoutShared(store, graph, payload.Key, source, null, out var afterRelease)
                .Should().Be(NavigationAStarQueryStatus.Pending);
            afterRelease.Should().BeNull();
            cache.ActiveLeaseCount.Should().Be(1);
            cache.LeasedBytes.Should().Be(payload.RetainedBytes);
        }
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    public void SharedAStarCheckout_ShouldChargeProofAndTransferOrCloneDetachedPayload(int slots, int missingBytes)
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(world, out Vector3d start, out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, 2);
        var seedCache = new NavigationAStarPayloadCache(world, 0, 0, 100_000, 100_000, 1);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        using NavigationAStarQueryWork seed = BeginReservedQuery(world, store,
            Query(start, end, maxExpandedNodes: 2), workspace, seedCache);
        DrainQuery(seed);
        using NavigationAStarPayloadLease seedLease = seed.TakeResult();
        NavigationAStarPayload payload = seedLease.Payload;
        GraphDependencyStamp proof = payload.Dependencies;
        var cache = new NavigationAStarPayloadCache(world, 0, 0, payload.RetainedBytes,
            payload.RetainedBytes + proof.RetainedBytes - missingBytes, slots);
        cache.TryReservePayload(payload.RetainedBytes, out NavigationAStarPayloadReservation reservation).Should().BeTrue();
        cache.TryPublish(payload, store, ref reservation, out NavigationAStarPayloadLease pin).Should().BeTrue();
        using var source = new NavigationCohortSource { AStar = pin };
        cache.TryCheckoutShared(store, graph, payload.Key, source, proof, out NavigationAStarPayloadLease? shared)
            .Should().Be(missingBytes == 0 ? NavigationAStarQueryStatus.Success : NavigationAStarQueryStatus.CapacityExceeded);
        if (missingBytes == 0)
        {
            cache.ActiveLeaseCount.Should().Be(slots);
            cache.LeasedBytes.Should().Be(payload.RetainedBytes + proof.RetainedBytes);
            cache.TryCreatePublicGuide(store, shared!, out NavigationGuideLease? result).Should().Be(NavigationGuideStatus.Success);
            using NavigationGuideLease guide = result!.Value;
            source.Dispose();
            guide.Status.Should().Be(NavigationGuideStatus.Success);
            guide.Dispose();
        }
        source.Dispose();
        cache.ActiveLeaseCount.Should().Be(0);
        cache.LeasedBytes.Should().Be(0);
        cache.DetachedBytes.Should().Be(0);
    }

    private static readonly NavigationAreaPolicy Policy = new(
        new NavigationAreaPolicyKey("batch", 1),
        new[] { new NavigationAreaRule(true, Fixed64.Zero) });

    private static readonly NavigationCell Cell = new(
        TraversalMedia.Solid,
        TraversalCapability.None,
        default,
        Fixed64.Zero,
        Fixed64.One,
        Fixed64.One);

    [Fact]
    public void GateDispose_ShouldCancelActiveWorkAndRemainIdempotent()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        NavigationAStarAdmissionGate gate = CreateGate(
            world,
            store,
            CreateLimits(maxBatchItems: 1, maxConcurrentQueries: 1));
        gate.Begin(Query(maxExpandedNodes: 0), out NavigationAStarBatchWork work)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        store.ActiveLeaseCount.Should().Be(1);

        gate.Dispose();
        gate.Dispose();

        store.ActiveLeaseCount.Should().Be(0);
        FluentActions.Invoking(() => work.GetStatus(0))
            .Should().Throw<ObjectDisposedException>();
        gate.Begin(Query(maxExpandedNodes: 0), out NavigationAStarBatchWork rejected)
            .Should().Be(NavigationAStarQueryStatus.CapacityExceeded);
        rejected.Should().Be(default(NavigationAStarBatchWork));
    }

    [Fact]
    public void AdvanceSearch_BeforeSequentialAdmissionCompletes_ShouldRejectPhaseViolation()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        using NavigationAStarAdmissionGate gate = CreateGate(
            world,
            store,
            CreateLimits(maxBatchItems: 1, maxConcurrentQueries: 1));
        gate.Begin(Query(maxExpandedNodes: 0), out NavigationAStarBatchWork work)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        using (work)
        {
            Action advance = () => work.AdvanceSearch(
                inputIndex: 0,
                lookupStepLimit: 1,
                nodeStepLimit: 1,
                edgeStepLimit: 1,
                connectionStepLimit: 1);

            advance.Should().ThrowExactly<InvalidOperationException>();
            work.GetStatus(0).Should().Be(NavigationAStarQueryStatus.Pending);
        }
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void PayloadCache_ShouldRejectNegativeByteCeilings(int ceiling)
    {
        using var world = new GridWorld();
        long maxReusableBytes = ceiling == 0 ? -1 : 0;
        long maxSinglePayloadBytes = ceiling == 1 ? -1 : 0;
        long maxActivePayloadBytes = ceiling == 2 ? -1 : 0;

        Action construct = () => _ = new NavigationAStarPayloadCache(
            world,
            maxEntries: 0,
            maxReusableBytes,
            maxSinglePayloadBytes,
            maxActivePayloadBytes,
            maxActiveLeases: 0);

        construct.Should().ThrowExactly<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void PayloadReservation_ShouldRejectNegativeByteCeiling()
    {
        using var world = new GridWorld();
        var cache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 0,
            maxReusableBytes: 0,
            maxSinglePayloadBytes: 0,
            maxActivePayloadBytes: 0,
            maxActiveLeases: 0);

        Action reserve = () => cache.TryReservePayload(-1, out _);

        reserve.Should().ThrowExactly<ArgumentOutOfRangeException>();
        cache.ReservedLeaseCount.Should().Be(0);
        cache.ReservedPayloadBytes.Should().Be(0);
    }

    [Fact]
    public void QueryWorkBeginReserved_WithoutReservation_ShouldPreserveCallerLease()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        var workspace = new NavigationAStarWorkspace(1, 2, 2, 2, 2, 2, 2);
        var cache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 0,
            maxReusableBytes: 0,
            maxSinglePayloadBytes: 0,
            maxActivePayloadBytes: 0,
            maxActiveLeases: 1);
        using var work = new NavigationAStarQueryWork(world, store, workspace, cache);
        using NavigationWorldGraphLease lease = store.TryAcquire()!;
        NavigationAStarPayloadReservation reservation = default;

        Action begin = () => work.BeginReserved(
            Query(maxExpandedNodes: 0),
            lease,
            ref reservation);

        begin.Should().ThrowExactly<ArgumentException>();
        store.ActiveLeaseCount.Should().Be(1,
            "ownership cannot transfer when the required cache reservation is absent");
        cache.ReservedLeaseCount.Should().Be(0);
        cache.ReservedPayloadBytes.Should().Be(0);
    }

    [Fact]
    public void DefaultLimits_ShouldReserveTheExactCapacityEnvelope()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        NavigationQueryLimits limits = NavigationQueryLimits.Default;
        using var gate = CreateGate(world, store, limits);

        PathQuery disabledQuery = Query(maxExpandedNodes: 0);
        gate.Begin(disabledQuery, out NavigationAStarBatchWork work)
            .Should().Be(NavigationAStarQueryStatus.Pending);

        long disabledMaximumBytes = NavigationAStarPayload.GetMaximumRetainedBytes(
            limits.AStarWorkspaceGuidePointCapacity,
            transitionInstructionCount: 0,
            limits.AStarWorkspaceComponentCapacity,
            limits.AStarWorkspaceEndpointPageCapacity);
        long maximumPayloadBytes = NavigationAStarPayload.GetMaximumRetainedBytes(
            limits.AStarWorkspaceGuidePointCapacity,
            limits.AStarWorkspaceNodeCapacity - 1,
            limits.AStarWorkspaceComponentCapacity,
            limits.AStarWorkspaceEndpointPageCapacity);
        maximumPayloadBytes.Should().Be(limits.MaxAStarSinglePayloadBytes);
        work.AdmittedCount.Should().Be(1);
        gate.PayloadCache.ReservedPayloadBytes.Should().Be(disabledMaximumBytes);
        gate.PayloadCache.ReservedLeaseCount.Should().Be(1);
        work.Dispose();
        gate.PayloadCache.ReservedPayloadBytes.Should().Be(0);
        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);

        var transitionQuery = new PathQuery(
            disabledQuery.Start,
            disabledQuery.End,
            disabledQuery.Agent,
            disabledQuery.AreaPolicy,
            disabledQuery.Traversal,
            disabledQuery.Algorithm,
            disabledQuery.Budget,
            allowTransitions: true);
        gate.Begin(transitionQuery, out NavigationAStarBatchWork transitionWork)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        transitionWork.AdmittedCount.Should().Be(1);
        gate.PayloadCache.ReservedPayloadBytes.Should().Be(maximumPayloadBytes);
        transitionWork.Dispose();

        var oneByteBelow = new NavigationAStarPayloadCache(
            world,
            maxEntries: 0,
            maxReusableBytes: 0,
            maxSinglePayloadBytes: maximumPayloadBytes - 1,
            maxActivePayloadBytes: maximumPayloadBytes - 1);
        oneByteBelow.TryReservePayload(maximumPayloadBytes, out _)
            .Should().BeFalse();
    }

    [Fact]
    public void AggregateCoordinator_ShouldBoundAStarAgainstFlowReservation()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        var coordinator = new NavigationQueryAdmissionCoordinator(1);
        coordinator.TryReservePrefix(
                PathAlgorithm.FlowField,
                requestedCount: 1,
                out NavigationQueryCapacityReservation flow)
            .Should().Be(1);
        using var gate = CreateGate(
            world,
            store,
            CreateLimits(maxBatchItems: 1, maxConcurrentQueries: 1),
            coordinator);

        gate.Begin(Query(maxExpandedNodes: 0), out NavigationAStarBatchWork rejected)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        rejected.AdmittedCount.Should().Be(0);
        rejected.GetStatus(0).Should().Be(NavigationAStarQueryStatus.CapacityExceeded);
        rejected.IsReadyToPublish(0).Should().BeTrue();
        rejected.AdvanceSearch(0, 0, 0, 0, 0)
            .Should().Be(NavigationAStarQueryStatus.CapacityExceeded);
        FluentActions.Invoking(() => rejected.TakeResult(0))
            .Should().Throw<InvalidOperationException>();
        rejected.Dispose();
        store.ActiveLeaseCount.Should().Be(0);

        coordinator.Release(flow);
        gate.Begin(Query(maxExpandedNodes: 0), out NavigationAStarBatchWork admitted)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        admitted.Dispose();
        coordinator.ActiveCount.Should().Be(0);
    }

    [Fact]
    public void PayloadCache_ShouldReserveActiveLeaseSlots()
    {
        using var world = new GridWorld();
        var cache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 1,
            maxReusableBytes: 1_024,
            maxSinglePayloadBytes: 1_024,
            maxActivePayloadBytes: 2_048,
            maxActiveLeases: 1);

        cache.TryReservePayload(1_024, out NavigationAStarPayloadReservation first)
            .Should().BeTrue();
        cache.TryReservePayload(1_024, out NavigationAStarPayloadReservation second)
            .Should().BeFalse();

        cache.ReleasePayloadReservation(ref first);
        cache.TryReservePayload(1_024, out second).Should().BeTrue();
        cache.ReleasePayloadReservation(ref second);
    }

    [Fact]
    public void CopiedReleasedReservation_ShouldNotReleaseItsReplacement()
    {
        using var world = new GridWorld();
        var cache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 1,
            maxReusableBytes: 1_024,
            maxSinglePayloadBytes: 1_024,
            maxActivePayloadBytes: 1_024,
            maxActiveLeases: 1);
        var otherCache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 1,
            maxReusableBytes: 1_024,
            maxSinglePayloadBytes: 1_024,
            maxActivePayloadBytes: 1_024,
            maxActiveLeases: 1);
        cache.TryReservePayload(
                1_024,
                out NavigationAStarPayloadReservation first)
            .Should().BeTrue();
        NavigationAStarPayloadReservation staleCopy = first;
        cache.ReleasePayloadReservation(ref first);
        cache.TryReservePayload(
                1_024,
                out NavigationAStarPayloadReservation replacement)
            .Should().BeTrue();

        otherCache.ReleasePayloadReservation(ref replacement);
        replacement.HasLeaseSlot.Should().BeTrue(
            "a different cache cannot consume the live reservation");
        cache.ReleasePayloadReservation(ref staleCopy);
        cache.ReservedLeaseCount.Should().Be(1,
            "the stale generation cannot consume the rebound slot");
        cache.ReservedPayloadBytes.Should().Be(1_024);
        cache.TryReservePayload(1, out _).Should().BeFalse(
            "the live replacement must continue to own the only slot");

        cache.ReleasePayloadReservation(ref replacement);
        cache.TryReservePayload(
                1_024,
                out NavigationAStarPayloadReservation final)
            .Should().BeTrue();
        cache.ReleasePayloadReservation(ref final);
        cache.ReservedLeaseCount.Should().Be(0);
        cache.ReservedPayloadBytes.Should().Be(0);
    }

    [Fact]
    public void Batch_ShouldRejectOversizeInputBeforeAcquiringAnyResource()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 2);
        using var gate = CreateGate(
            world,
            store,
            CreateLimits(maxBatchItems: 1, maxConcurrentQueries: 2));
        PathQuery query = Query(maxExpandedNodes: 0);
        var batch = new PathQueryBatch(
            new[]
            {
                new PathQueryBatchItem(1, query),
                new PathQueryBatchItem(2, query)
            },
            count: 2);

        gate.Begin(batch, out NavigationAStarBatchWork work)
            .Should().Be(NavigationAStarQueryStatus.CapacityExceeded);

        work.Should().Be(default(NavigationAStarBatchWork));
        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);

        gate.Begin(query, out NavigationAStarBatchWork single)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        single.Dispose();
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void Batch_ShouldRejectDescriptorBytesBeforeAcquiringAnyResource()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        using var gate = CreateGate(
            world,
            store,
            CreateLimits(
                maxBatchItems: 1,
                maxConcurrentQueries: 1,
                maxBatchDescriptorBytes: 257));
        PathQuery query = Query(maxExpandedNodes: 0);
        var batch = new PathQueryBatch(
            new[] { new PathQueryBatchItem(1, query) },
            count: 1);

        gate.Begin(batch, out NavigationAStarBatchWork rejected)
            .Should().Be(NavigationAStarQueryStatus.CapacityExceeded);

        rejected.Should().Be(default(NavigationAStarBatchWork));
        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);
        gate.Begin(query, out NavigationAStarBatchWork rejectedSingle)
            .Should().Be(NavigationAStarQueryStatus.CapacityExceeded,
                "ad-hoc queries share the exact descriptor envelope");
        rejectedSingle.Should().Be(default(NavigationAStarBatchWork));
        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);

        using var acceptedGate = CreateGate(
            world,
            store,
            CreateLimits(
                maxBatchItems: 1,
                maxConcurrentQueries: 1,
                maxBatchDescriptorBytes: 258));
        acceptedGate.Begin(batch, out NavigationAStarBatchWork single)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        single.Dispose();
        acceptedGate.Begin(query, out single)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        single.Dispose();
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void Batch_ShouldRejectEmptyInputWithoutActivatingTheGate()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        using var gate = CreateGate(
            world,
            store,
            CreateLimits(maxBatchItems: 1, maxConcurrentQueries: 1));
        var empty = new PathQueryBatch(Array.Empty<PathQueryBatchItem>(), count: 0);

        gate.Begin(empty, out NavigationAStarBatchWork rejected)
            .Should().Be(NavigationAStarQueryStatus.CapacityExceeded);
        rejected.Should().Be(default(NavigationAStarBatchWork));

        gate.Begin(Query(maxExpandedNodes: 0), out NavigationAStarBatchWork single)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        single.Dispose();
    }

    [Fact]
    public void Batch_ShouldAdmitStableOrdinalPrefixWithoutBackfillingAfterFailure()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 3);
        using var gate = CreateGate(
            world,
            store,
            CreateLimits(
                maxBatchItems: 3,
                maxConcurrentQueries: 3,
                maxSinglePayloadBytes: 472,
                maxActivePayloadBytes: 472,
                maxActivePayloadLeases: 3));
        PathQuery small = Query(maxExpandedNodes: 0);
        PathQuery oversized = Query(maxExpandedNodes: 4);
        var batch = new PathQueryBatch(
            new[]
            {
                new PathQueryBatchItem(30, small),
                new PathQueryBatchItem(10, small),
                new PathQueryBatchItem(20, oversized)
            },
            count: 3);

        gate.Begin(batch, out NavigationAStarBatchWork work)
            .Should().Be(NavigationAStarQueryStatus.Pending);

        NavigationAStarBatchWork admitted = work;
        using (admitted)
        {
            admitted.GetStatus(inputIndex: 1).Should().Be(NavigationAStarQueryStatus.Pending);
            admitted.GetStatus(inputIndex: 2).Should().Be(NavigationAStarQueryStatus.CapacityExceeded);
            admitted.GetStatus(inputIndex: 0).Should().Be(NavigationAStarQueryStatus.CapacityExceeded,
                "a later smaller item cannot backfill after the first ordinal reservation failure");
            gate.PayloadCache.ReservedLeaseCount.Should().Be(1);
            store.ActiveLeaseCount.Should().Be(1);
        }

        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void Batch_ShouldPublishTheSameCanonicalPayloadUnderForwardAndReverseCompletion()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(
            world,
            out Vector3d start,
            out Vector3d end);
        using NavigationWorldGraphStore reverseStore = CreateStore(graph, maxConcurrentLeases: 2);
        NavigationAStarPayload reverse = RunCompletionOrder(
            world,
            reverseStore,
            start,
            end,
            reverseCompletion: true);
        using NavigationWorldGraphStore forwardStore = CreateStore(graph, maxConcurrentLeases: 2);
        NavigationAStarPayload forward = RunCompletionOrder(
            world,
            forwardStore,
            start,
            end,
            reverseCompletion: false);

        reverse.GuidePoints.Should().Equal(forward.GuidePoints);
        reverse.Cost.Should().Be(forward.Cost);
        reverse.Status.Should().Be(forward.Status);
    }

    [Fact]
    public void SingleAndBatchAdmission_ShouldShareOneGateAndReleaseResources()
    {
        using var world = new GridWorld();
        using NavigationWorldGraphStore store = CreateStore(maxConcurrentLeases: 1);
        using var gate = CreateGate(
            world,
            store,
            CreateLimits(maxBatchItems: 1, maxConcurrentQueries: 1));
        PathQuery query = Query(maxExpandedNodes: 0);

        gate.Begin(query, out NavigationAStarBatchWork single)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        gate.Begin(
                new PathQueryBatch(
                    new[] { new PathQueryBatchItem(1, query) },
                    count: 1),
                out NavigationAStarBatchWork overlapping)
            .Should().Be(NavigationAStarQueryStatus.CapacityExceeded);

        overlapping.Should().Be(default(NavigationAStarBatchWork));
        store.ActiveLeaseCount.Should().Be(1);
        single.Dispose();
        store.ActiveLeaseCount.Should().Be(0);

        gate.Begin(query, out NavigationAStarBatchWork replacement)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        replacement.Dispose();
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void ReleasedBatchHandle_ShouldRemainStaleAfterReplacementBegins()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(
            world,
            out Vector3d start,
            out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, maxConcurrentLeases: 1);
        using var gate = CreateGate(
            world,
            store,
            new NavigationQueryLimits(
                maxBatchItems: 1,
                maxBatchDescriptorBytes: 1_024,
                maxConcurrentNavigationQueries: 1,
                aStarWorkspaceMapCapacity: 1,
                aStarWorkspaceEndpointPageCapacity: 2,
                aStarWorkspaceNodeCapacity: 2,
                maxAStarCacheEntries: 1,
                maxAStarReusablePayloadBytes: 2_048,
                maxAStarSinglePayloadBytes: 1_024,
                maxAStarActivePayloadBytes: 1_024,
                maxAStarActivePayloadLeases: 1,
                aStarWorkspaceComponentCapacity: 4,
                flowWorkspaceMapCapacity: 1,
                flowWorkspaceEndpointPageCapacity: 2,
                flowWorkspaceComponentCapacity: 4,
                flowWorkspaceNodeCapacity: 2,
                rayWorkspaceCoveredAddressCapacity: 2,
                rayWorkspaceTraceIntervalCapacity: 2,
                aStarWorkspaceGuidePointCapacity: 3,
                maxFlowCacheEntries: 1,
                maxFlowReusablePayloadBytes: 2_048,
                maxFlowSinglePayloadBytes: 1_024,
                maxFlowActivePayloadBytes: 1_024,
                maxFlowActivePayloadLeases: 1));
        PathQuery query = Query(start, end, maxExpandedNodes: 2);

        gate.Begin(query, out NavigationAStarBatchWork first)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        NavigationAStarBatchWork stale = first;
        stale.Dispose();
        gate.Begin(query, out NavigationAStarBatchWork second)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        NavigationAStarBatchWork replacement = second;

        stale.Dispose();
        Action getStaleStatus = () => stale.GetStatus(inputIndex: 0);
        Action advanceStaleSearch = () => stale.AdvanceSearch(
            inputIndex: 0,
            lookupStepLimit: 1,
            nodeStepLimit: 1,
            edgeStepLimit: 1,
            connectionStepLimit: 1);

        getStaleStatus.Should().Throw<ObjectDisposedException>();
        advanceStaleSearch.Should().Throw<ObjectDisposedException>();
        gate.PayloadCache.ReservedLeaseCount.Should().Be(1);
        store.ActiveLeaseCount.Should().Be(1);

        using (replacement)
        {
            DrainAdmission(replacement);
            DrainSearch(replacement, inputIndex: 0);
            replacement.PublishReadyPrefix(maximumCount: 1).Should().Be(1);
            replacement.GetStatus(inputIndex: 0)
                .Should().Be(NavigationAStarQueryStatus.Success);
            replacement.TakeResult(inputIndex: 0).Dispose();
        }
        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        gate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void ContextReset_ShouldCancelActiveQueryAdmissionBeforeResettingTheGraph()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        NavigationAStarAdmissionGate gate = context.Pathing.NavigationAStarAdmissionGate;

        gate.Begin(Query(maxExpandedNodes: 0), out NavigationAStarBatchWork work)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        gate.PayloadCache.ReservedLeaseCount.Should().Be(1);
        context.Pathing.NavigationGraphStore.ActiveLeaseCount.Should().Be(1);

        context.Reset();

        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        context.Pathing.NavigationGraphStore.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void CancelActive_ShouldDrainExecutingSlotBeforeReusingItsResources()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(
            world,
            out Vector3d start,
            out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, maxConcurrentLeases: 1);
        using var gate = CreateGate(
            world,
            store,
            new NavigationQueryLimits(
                maxBatchItems: 1,
                maxBatchDescriptorBytes: 1_024,
                maxConcurrentNavigationQueries: 1,
                aStarWorkspaceMapCapacity: 1,
                aStarWorkspaceEndpointPageCapacity: 2,
                aStarWorkspaceNodeCapacity: 2,
                maxAStarCacheEntries: 1,
                maxAStarReusablePayloadBytes: 2_048,
                maxAStarSinglePayloadBytes: 1_024,
                maxAStarActivePayloadBytes: 1_024,
                maxAStarActivePayloadLeases: 1,
                aStarWorkspaceComponentCapacity: 4,
                flowWorkspaceMapCapacity: 1,
                flowWorkspaceEndpointPageCapacity: 2,
                flowWorkspaceComponentCapacity: 4,
                flowWorkspaceNodeCapacity: 2,
                rayWorkspaceCoveredAddressCapacity: 2,
                rayWorkspaceTraceIntervalCapacity: 2,
                aStarWorkspaceGuidePointCapacity: 3,
                maxFlowCacheEntries: 1,
                maxFlowReusablePayloadBytes: 2_048,
                maxFlowSinglePayloadBytes: 1_024,
                maxFlowActivePayloadBytes: 1_024,
                maxFlowActivePayloadLeases: 1));
        PathQuery query = Query(start, end, maxExpandedNodes: 2);
        gate.Begin(query, out NavigationAStarBatchWork created)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        NavigationAStarBatchWork work = created;
        DrainAdmission(work);
        work.AdmittedCount.Should().Be(1);

        object sync = typeof(NavigationAStarAdmissionGate)
            .GetField("_sync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(gate)!;
        NavigationAStarQueryWork slot = ((NavigationAStarQueryWork[])typeof(
                NavigationAStarAdmissionGate)
            .GetField("_queries", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(gate)!)[0];
        using var workerStarted = new ManualResetEventSlim();
        using var workerExited = new ManualResetEventSlim();
        using var cancelStarted = new ManualResetEventSlim();
        using var cancelExited = new ManualResetEventSlim();
        Exception? workerFailure = null;
        Exception? cancelFailure = null;
        var worker = new Thread(() =>
        {
            workerStarted.Set();
            try
            {
                work.AdvanceSearch(0, 0, 1, 1, 0);
            }
            catch (Exception exception)
            {
                workerFailure = exception;
            }
            finally
            {
                workerExited.Set();
            }
        });
        var cancel = new Thread(() =>
        {
            cancelStarted.Set();
            try
            {
                gate.CancelActive();
            }
            catch (Exception exception)
            {
                cancelFailure = exception;
            }
            finally
            {
                cancelExited.Set();
            }
        });

        Monitor.Enter(slot);
        try
        {
            worker.Start();
            workerStarted.Wait(5_000, TestContext.Current.CancellationToken)
                .Should().BeTrue();
            bool workerBlockedInGate = false;
            for (int attempt = 0;
                attempt < 50 && !workerExited.IsSet && !workerBlockedInGate;
                attempt++)
            {
                if (worker.Join(millisecondsTimeout: 1))
                    break;
                bool enteredGate = Monitor.TryEnter(sync, millisecondsTimeout: 100);
                if (enteredGate)
                    Monitor.Exit(sync);
                else
                    workerBlockedInGate = true;
            }
            workerFailure.Should().BeNull();
            workerBlockedInGate.Should().BeTrue(
                "the admitted worker must own the gate until it holds its slot monitor");

            cancel.Start();
            cancelStarted.Wait(5_000, TestContext.Current.CancellationToken)
                .Should().BeTrue();
            cancelExited.IsSet.Should().BeFalse(
                "cancellation cannot release a slot while its worker is executing");
        }
        finally
        {
            Monitor.Exit(slot);
            worker.Join(TimeSpan.FromSeconds(5)).Should().BeTrue();
            if (cancel.ThreadState == ThreadState.Unstarted)
                cancel.Start();
            cancel.Join(TimeSpan.FromSeconds(5)).Should().BeTrue();
        }

        workerFailure.Should().BeNull();
        cancelFailure.Should().BeNull();
        workerExited.IsSet.Should().BeTrue();
        cancelExited.IsSet.Should().BeTrue();
        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        gate.PayloadCache.ReservedPayloadBytes.Should().Be(0);
        gate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        gate.PayloadCache.LeasedBytes.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);

        var replacementBatch = new PathQueryBatch(
            new[] { new PathQueryBatchItem(1, query) },
            count: 1);
        gate.Begin(replacementBatch, out NavigationAStarBatchWork replacement)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        NavigationAStarBatchWork replacementWork = replacement;
        using (replacementWork)
        {
            DrainAdmission(replacementWork);
            DrainSearch(replacementWork, inputIndex: 0);
            replacementWork.PublishReadyPrefix(maximumCount: 1).Should().Be(1);
            replacementWork.GetStatus(inputIndex: 0)
                .Should().Be(NavigationAStarQueryStatus.Success);
            replacementWork.TakeResult(inputIndex: 0).Dispose();
        }
        gate.PayloadCache.ReservedLeaseCount.Should().Be(0);
        gate.PayloadCache.ReservedPayloadBytes.Should().Be(0);
        gate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        gate.PayloadCache.LeasedBytes.Should().Be(0);
        store.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void CachedCheckout_ShouldEvictExactPayloadWhenPublicationMakesItStale()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(
            world,
            out Vector3d start,
            out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, maxConcurrentLeases: 1);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        long maximumPayloadBytes = NavigationAStarPayload.GetMaximumRetainedBytes(
            workspace.GuidePoints.Length,
            workspace.PathNodes.Length - 1,
            workspace.EndpointComponents.Length,
            workspace.EndpointPages.Length);
        var cache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 1,
            maxReusableBytes: maximumPayloadBytes,
            maxSinglePayloadBytes: maximumPayloadBytes,
            maxActivePayloadBytes: maximumPayloadBytes,
            maxActiveLeases: 1);
        PathQuery query = Query(start, end, maxExpandedNodes: 2);
        using (NavigationAStarQueryWork seed = BeginReservedQuery(
            world,
            store,
            query,
            workspace,
            cache))
        {
            seed.AdvanceSearch(1, 1, 1, 1)
                .Should().Be(NavigationAStarQueryStatus.Pending);
            cache.ReservedLeaseCount.Should().Be(1,
                "search cannot publish or consume its reservation before endpoint preparation");
            DrainQuery(seed);
            seed.Status.Should().Be(NavigationAStarQueryStatus.Success);
            seed.TakeResult().Dispose();
            seed.PrepareSearchOrCheckout(1, 1)
                .Should().Be(NavigationAStarQueryStatus.Success);
            seed.AdvanceSearch(1, 1, 1, 1)
                .Should().Be(NavigationAStarQueryStatus.Success);
            seed.Publish().Should().Be(NavigationAStarQueryStatus.Success);
            store.ActiveLeaseCount.Should().Be(0,
                "terminal query phases must not reacquire the graph snapshot");
        }
        cache.Count.Should().Be(1);

        using NavigationAStarQueryWork cached = BeginReservedQuery(
            world,
            store,
            query,
            workspace,
            cache);
        for (int step = 0; step < 64 && !cached.IsReadyToPublish; step++)
            cached.PrepareSearchOrCheckout(1, 1);
        cached.IsReadyToPublish.Should().BeTrue();
        NavigationWorldGraph changed = graph
            .WithSurfaceComponents(NavigationSurfaceComponentIndex.Empty)
            .WithGraphVersion(graph.GraphVersion + 1);
        store.TryPublish(changed).Should().Be(NavigationCandidatePublication.Published);

        cached.Publish().Should().Be(NavigationAStarQueryStatus.Stale);
        cache.Count.Should().Be(0,
            "the stale exact hit must not survive for another checkout");
        cache.DetachedBytes.Should().Be(0);
    }

    [Fact]
    public void Publication_ShouldReplaceAStaleIncumbentWithTheCurrentPayload()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(
            world,
            out Vector3d start,
            out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, maxConcurrentLeases: 1);
        var workspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        long maximumPayloadBytes = NavigationAStarPayload.GetMaximumRetainedBytes(
            workspace.GuidePoints.Length,
            workspace.PathNodes.Length - 1,
            workspace.EndpointComponents.Length,
            workspace.EndpointPages.Length);
        var cache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 1,
            maxReusableBytes: maximumPayloadBytes,
            maxSinglePayloadBytes: maximumPayloadBytes,
            maxActivePayloadBytes: maximumPayloadBytes,
            maxActiveLeases: 1);
        PathQuery query = Query(start, end, maxExpandedNodes: 2);
        using (NavigationAStarQueryWork seed = BeginReservedQuery(
            world,
            store,
            query,
            workspace,
            cache))
        {
            DrainQuery(seed);
            seed.Status.Should().Be(NavigationAStarQueryStatus.Success);
            seed.TakeResult().Dispose();
        }
        cache.Count.Should().Be(1);

        NavigationWorldGraph newerBase = graph.WithGraphVersion(graph.GraphVersion + 1);
        NavigationWorldGraph newer = newerBase.WithSurfaceComponents(
            NavigationSurfaceComponentTestFactory.Build(newerBase));
        using NavigationWorldGraphStore newerStore = CreateStore(
            newer,
            maxConcurrentLeases: 1);
        var newerWorkspace = new NavigationAStarWorkspace(1, 2, 4, 2, 2, 2, 3);
        var newerCache = new NavigationAStarPayloadCache(
            world,
            maxEntries: 1,
            maxReusableBytes: maximumPayloadBytes,
            maxSinglePayloadBytes: maximumPayloadBytes,
            maxActivePayloadBytes: maximumPayloadBytes,
            maxActiveLeases: 1);
        NavigationAStarPayload newerPayload;
        using (NavigationAStarQueryWork current = BeginReservedQuery(
            world,
            newerStore,
            query,
            newerWorkspace,
            newerCache))
        {
            DrainQuery(current);
            current.Status.Should().Be(NavigationAStarQueryStatus.Success);
            NavigationAStarPayloadLease result = current.TakeResult();
            newerPayload = result.Payload;
            result.Dispose();
        }
        store.TryPublish(newer).Should().Be(NavigationCandidatePublication.Published);
        cache.TryReservePayload(
                maximumPayloadBytes,
                out NavigationAStarPayloadReservation reservation)
            .Should().BeTrue();

        cache.TryPublish(
                newerPayload,
                store,
                ref reservation,
                out NavigationAStarPayloadLease published)
            .Should().BeTrue();

        published.Payload.Should().BeSameAs(newerPayload,
            "a dependency-stale incumbent must not suppress the current same-key payload");
        cache.Count.Should().Be(1);
        published.Dispose();
    }

    [Fact]
    public void BatchCacheCheckout_ShouldTouchInOrdinalOrderBeforeForcedEviction()
    {
        using var world = new GridWorld();
        NavigationWorldGraph graph = CreateLineGraph(
            world,
            out Vector3d start,
            out Vector3d end);
        using NavigationWorldGraphStore store = CreateStore(graph, maxConcurrentLeases: 2);
        using var gate = CreateGate(
            world,
            store,
            new NavigationQueryLimits(
                maxBatchItems: 2,
                maxBatchDescriptorBytes: 1_024,
                maxConcurrentNavigationQueries: 2,
                aStarWorkspaceMapCapacity: 1,
                aStarWorkspaceEndpointPageCapacity: 2,
                aStarWorkspaceNodeCapacity: 2,
                maxAStarCacheEntries: 2,
                maxAStarReusablePayloadBytes: 4_096,
                maxAStarSinglePayloadBytes: 1_024,
                maxAStarActivePayloadBytes: 2_048,
                maxAStarActivePayloadLeases: 2,
                aStarWorkspaceComponentCapacity: 4,
                flowWorkspaceMapCapacity: 1,
                flowWorkspaceEndpointPageCapacity: 2,
                flowWorkspaceComponentCapacity: 4,
                flowWorkspaceNodeCapacity: 2,
                rayWorkspaceCoveredAddressCapacity: 2,
                rayWorkspaceTraceIntervalCapacity: 2,
                aStarWorkspaceGuidePointCapacity: 3,
                maxFlowCacheEntries: 2,
                maxFlowReusablePayloadBytes: 4_096,
                maxFlowSinglePayloadBytes: 1_024,
                maxFlowActivePayloadBytes: 2_048,
                maxFlowActivePayloadLeases: 2));
        PathQuery queryA = Query(start, end, maxExpandedNodes: 2);
        PathQuery queryB = Query(end, start, maxExpandedNodes: 2);
        PathQuery queryC = Query(start, end, maxExpandedNodes: 2, maxEvaluatedEdges: 7);
        NavigationAStarPayload payloadA = RunSingle(gate, queryA);
        NavigationAStarPayload payloadB = RunSingle(gate, queryB);
        var reversed = new PathQueryBatch(
            new[]
            {
                new PathQueryBatchItem(20, queryB),
                new PathQueryBatchItem(10, queryA)
            },
            count: 2);

        gate.Begin(reversed, out NavigationAStarBatchWork created)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        NavigationAStarBatchWork work = created;
        using (work)
        {
            DrainAdmission(work);
            work.PublishReadyPrefix(maximumCount: 2).Should().Be(2);
            NavigationAStarPayloadLease resultB = work.TakeResult(inputIndex: 0);
            NavigationAStarPayloadLease resultA = work.TakeResult(inputIndex: 1);
            resultA.Payload.Should().BeSameAs(payloadA);
            resultB.Payload.Should().BeSameAs(payloadB);
            resultA.Dispose();
            resultB.Dispose();
        }

        NavigationAStarPayload payloadC = RunSingle(gate, queryC);

        gate.PayloadCache.TryCheckoutReserved(
                payloadA.Key,
                graph,
                payloadA.RetainedBytes,
                out _)
            .Should().BeFalse(
                "ordinal A was touched before B and is the one forced LRU eviction");
        gate.PayloadCache.TryCheckoutReserved(
                payloadB.Key,
                graph,
                payloadB.RetainedBytes,
                out NavigationAStarPayloadLease retainedB)
            .Should().BeTrue();
        retainedB.Dispose();
        gate.PayloadCache.TryCheckoutReserved(
                payloadC.Key,
                graph,
                payloadC.RetainedBytes,
                out NavigationAStarPayloadLease retainedC)
            .Should().BeTrue();
        retainedC.Dispose();
    }

    private static void DrainAdmission(NavigationAStarBatchWork work)
    {
        for (int step = 0; step < 64 && !work.IsAdmissionComplete; step++)
            work.AdvanceAdmission(lookupStepLimit: 1, endpointCandidateStepLimit: 1);
        work.IsAdmissionComplete.Should().BeTrue();
    }

    private static NavigationAStarAdmissionGate CreateGate(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationQueryLimits limits) => new(
            world,
            store,
            limits,
            new NavigationQueryAdmissionCoordinator(
                limits.MaxConcurrentNavigationQueries));

    private static NavigationAStarAdmissionGate CreateGate(
        GridWorld world,
        NavigationWorldGraphStore store,
        NavigationQueryLimits limits,
        NavigationQueryAdmissionCoordinator coordinator) => new(
            world,
            store,
            limits,
            coordinator);

    private static NavigationQueryLimits CreateLimits(
        int maxBatchItems = 8,
        int maxConcurrentQueries = 8,
        long maxBatchDescriptorBytes = 16_384,
        long maxSinglePayloadBytes = 2_048,
        long maxActivePayloadBytes = 16_384,
        int maxActivePayloadLeases = 8) => new(
            maxBatchItems,
            maxBatchDescriptorBytes,
            maxConcurrentNavigationQueries: maxConcurrentQueries,
            aStarWorkspaceMapCapacity: 0,
            aStarWorkspaceEndpointPageCapacity: 0,
            aStarWorkspaceNodeCapacity: 8,
            maxAStarCacheEntries: 8,
            maxAStarReusablePayloadBytes: 16_384,
            maxAStarSinglePayloadBytes: maxSinglePayloadBytes,
            maxAStarActivePayloadBytes: maxActivePayloadBytes,
            maxAStarActivePayloadLeases: maxActivePayloadLeases,
            aStarWorkspaceComponentCapacity: 2,
            flowWorkspaceMapCapacity: 0,
            flowWorkspaceEndpointPageCapacity: 0,
            flowWorkspaceComponentCapacity: 2,
            flowWorkspaceNodeCapacity: 8,
            rayWorkspaceCoveredAddressCapacity: 8,
            rayWorkspaceTraceIntervalCapacity: 8,
            aStarWorkspaceGuidePointCapacity: 8,
            maxFlowCacheEntries: 8,
            maxFlowReusablePayloadBytes: 16_384,
            maxFlowSinglePayloadBytes: maxSinglePayloadBytes,
            maxFlowActivePayloadBytes: maxActivePayloadBytes,
            maxFlowActivePayloadLeases: maxActivePayloadLeases);

    private static PathQuery Query(int maxExpandedNodes) => new(
        new NavigationEndpoint(Vector3d.Zero),
        new NavigationEndpoint(Vector3d.One),
        new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Half, Fixed64.One, Fixed64.Zero),
            maxStepUp: Fixed64.Zero,
            maxDropDown: Fixed64.Zero,
            allowedMedia: TraversalMedia.Solid,
            capabilities: TraversalCapability.None),
        Policy.Key,
        new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
        PathAlgorithm.AStar,
        new NavigationWorkBudget(
            maxLookupProbes: 64,
            maxEndpointCandidates: 4,
            maxExpandedNodes,
            maxEvaluatedEdges: 8,
            maxConnectionLegs: 0,
            maxTransitionCandidates: 0,
            maxTransitionPairs: 0,
            maxStagedLegAttempts: 0,
            maxTraceIntervals: 0,
            maxCoveredVoxelIntervals: 0,
            maxSimplificationRays: 0),
        allowTransitions: false);

    private static NavigationAStarPayload RunCompletionOrder(
        GridWorld world,
        NavigationWorldGraphStore store,
        Vector3d start,
        Vector3d end,
        bool reverseCompletion)
    {
        using var gate = CreateGate(
            world,
            store,
            new NavigationQueryLimits(
                maxBatchItems: 2,
                maxBatchDescriptorBytes: 1_024,
                maxConcurrentNavigationQueries: 2,
                aStarWorkspaceMapCapacity: 1,
                aStarWorkspaceEndpointPageCapacity: 2,
                aStarWorkspaceNodeCapacity: 2,
                maxAStarCacheEntries: 1,
                maxAStarReusablePayloadBytes: 2_048,
                maxAStarSinglePayloadBytes: 1_024,
                maxAStarActivePayloadBytes: 2_048,
                maxAStarActivePayloadLeases: 2,
                aStarWorkspaceComponentCapacity: 4,
                flowWorkspaceMapCapacity: 1,
                flowWorkspaceEndpointPageCapacity: 2,
                flowWorkspaceComponentCapacity: 4,
                flowWorkspaceNodeCapacity: 2,
                rayWorkspaceCoveredAddressCapacity: 2,
                rayWorkspaceTraceIntervalCapacity: 2,
                aStarWorkspaceGuidePointCapacity: 3,
                maxFlowCacheEntries: 1,
                maxFlowReusablePayloadBytes: 4_096,
                maxFlowSinglePayloadBytes: 1_024,
                maxFlowActivePayloadBytes: 2_048,
                maxFlowActivePayloadLeases: 2));
        PathQuery query = Query(start, end, maxExpandedNodes: 2);
        var batch = new PathQueryBatch(
            new[]
            {
                new PathQueryBatchItem(20, query),
                new PathQueryBatchItem(10, query)
            },
            count: 2);
        gate.Begin(batch, out NavigationAStarBatchWork created)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        NavigationAStarBatchWork work = created;
        using (work)
        {
            DrainAdmission(work);
            int firstInput = reverseCompletion ? 0 : 1;
            int secondInput = reverseCompletion ? 1 : 0;
            DrainSearch(work, firstInput);
            if (reverseCompletion)
            {
                work.PublishReadyPrefix(maximumCount: 2).Should().Be(0,
                    "a completed higher ordinal cannot publish before the lower ordinal");
                work.GetStatus(inputIndex: 0).Should().Be(NavigationAStarQueryStatus.Pending);
            }
            else
            {
                work.PublishReadyPrefix(maximumCount: 2).Should().Be(1);
            }
            DrainSearch(work, secondInput);
            work.PublishReadyPrefix(maximumCount: 2).Should().Be(reverseCompletion ? 2 : 1);
            work.GetStatus(inputIndex: 0).Should().Be(NavigationAStarQueryStatus.Success);
            work.GetStatus(inputIndex: 1).Should().Be(NavigationAStarQueryStatus.Success);
            NavigationAStarPayloadLease first = work.TakeResult(inputIndex: 0);
            NavigationAStarPayloadLease second = work.TakeResult(inputIndex: 1);
            try
            {
                ReferenceEquals(first.Payload, second.Payload).Should().BeTrue(
                    "ordinal publication must converge same-key workers on one canonical cache payload");
                return first.Payload;
            }
            finally
            {
                first.Dispose();
                second.Dispose();
            }
        }
    }

    private static NavigationAStarPayload RunSingle(
        NavigationAStarAdmissionGate gate,
        PathQuery query)
    {
        gate.Begin(query, out NavigationAStarBatchWork created)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        NavigationAStarBatchWork work = created;
        using (work)
        {
            DrainAdmission(work);
            if (!work.IsReadyToPublish(inputIndex: 0))
                DrainSearch(work, inputIndex: 0);
            work.PublishReadyPrefix(maximumCount: 1).Should().Be(1);
            work.GetStatus(inputIndex: 0).Should().Be(NavigationAStarQueryStatus.Success);
            NavigationAStarPayloadLease result = work.TakeResult(inputIndex: 0);
            try
            {
                return result.Payload;
            }
            finally
            {
                result.Dispose();
            }
        }
    }

    private static NavigationAStarQueryWork BeginReservedQuery(
        GridWorld world,
        NavigationWorldGraphStore store,
        PathQuery query,
        NavigationAStarWorkspace workspace,
        NavigationAStarPayloadCache cache)
    {
        NavigationWorldGraphLease? lease = store.TryAcquire();
        lease.Should().NotBeNull();
        long maximumBytes = NavigationAStarPayload.GetMaximumRetainedBytes(
            workspace.GuidePoints.Length,
            workspace.PathNodes.Length - 1,
            workspace.EndpointComponents.Length,
            workspace.EndpointPages.Length);
        cache.TryReservePayload(maximumBytes, out NavigationAStarPayloadReservation reservation)
            .Should().BeTrue();
        var work = new NavigationAStarQueryWork(world, store, workspace, cache);
        work.BeginReserved(query, lease!, ref reservation);
        reservation.Should().Be(default(NavigationAStarPayloadReservation));
        return work;
    }

    private static void DrainQuery(NavigationAStarQueryWork work)
    {
        for (int step = 0; step < 64 && !work.IsPrepared; step++)
            work.PrepareSearchOrCheckout(1, 1);
        for (int step = 0; step < 64 && !work.IsReadyToPublish; step++)
            work.AdvanceSearch(1, 1, 1, 1);
        if (work.IsReadyToPublish)
            work.Publish();
    }

    private static void DrainSearch(NavigationAStarBatchWork work, int inputIndex)
    {
        for (int step = 0; step < 64 && !work.IsReadyToPublish(inputIndex); step++)
            work.AdvanceSearch(inputIndex, 1, 1, 1, 1);
        work.IsReadyToPublish(inputIndex).Should().BeTrue();
    }

    private static PathQuery Query(
        Vector3d start,
        Vector3d end,
        int maxExpandedNodes,
        int maxEvaluatedEdges = 8)
    {
        PathQuery template = Query(maxExpandedNodes);
        return new PathQuery(
            new NavigationEndpoint(start),
            new NavigationEndpoint(end),
            template.Agent,
            template.AreaPolicy,
            template.Traversal,
            template.Algorithm,
            new NavigationWorkBudget(
                template.Budget.MaxLookupProbes,
                template.Budget.MaxEndpointCandidates,
                template.Budget.MaxExpandedNodes,
                maxEvaluatedEdges,
                template.Budget.MaxConnectionLegs,
                template.Budget.MaxTransitionCandidates,
                template.Budget.MaxTransitionPairs,
                template.Budget.MaxStagedLegAttempts,
                template.Budget.MaxTraceIntervals,
                template.Budget.MaxCoveredVoxelIntervals,
                template.Budget.MaxSimplificationRays),
            template.AllowTransitions);
    }

    private static NavigationWorldGraph CreateLineGraph(
        GridWorld world,
        out Vector3d start,
        out Vector3d end)
    {
        GridConfiguration configuration = new(
            Vector3d.Zero,
            new Vector3d((Fixed64)4, (Fixed64)2, (Fixed64)2),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(
                (Fixed64)2,
                (Fixed64)2,
                (Fixed64)2),
            layout: new GridLayout(GridStorageKind.Sparse));
        var endIndex = new VoxelIndex(1, 0, 0);
        world.TryAddGrid(configuration, new[] { default(VoxelIndex), endIndex }, out _)
            .Should().BeTrue();
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding)
            .AddCell(default, Cell)
            .AddCell(endIndex, Cell)
            .Build();
        var prepared = new PreparedNavigationMap(map, bakeVersion: 1);
        var state = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            NavigationMapOverlayState.Empty,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        NavigationMapInstance instance = NavigationMapInstanceTestFactory.Compose(
            world,
            state,
            previous: null,
            instanceVersion: 1);
        NavigationAreaCatalog.Empty.TryPublish(
                Policy,
                maxPolicies: 1,
                requiredRuleCount: 1,
                maxRulesPerPolicy: 1,
                maxRules: 1,
                out NavigationAreaCatalog catalog)
            .Should().Be(NavigationOperationRejection.None);
        binding.TryGetCellPrism(default, out GridCellPrism startPrism).Should().BeTrue();
        binding.TryGetCellPrism(endIndex, out GridCellPrism endPrism).Should().BeTrue();
        start = new Vector3d(startPrism.Center.X, startPrism.VerticalMin, startPrism.Center.Z);
        end = new Vector3d(endPrism.Center.X, endPrism.VerticalMin, endPrism.Center.Z);
        var graph = new NavigationWorldGraph(
            1,
            new[] { instance },
            areaCatalog: catalog);
        return graph.WithSurfaceComponents(
            NavigationSurfaceComponentTestFactory.Build(graph));
    }

    private static NavigationWorldGraphStore CreateStore(
        int maxConcurrentLeases) =>
        CreateStore(NavigationWorldGraph.Empty, maxConcurrentLeases);

    private static NavigationWorldGraphStore CreateStore(
        NavigationWorldGraph graph,
        int maxConcurrentLeases)
    {
        var store = new NavigationWorldGraphStore(
            maxActiveSnapshots: 2,
            maxRetiredSnapshots: 1,
            maxRetiredBytes: long.MaxValue,
            maxActiveBytes: long.MaxValue,
            maxPersistentPages: int.MaxValue,
            maxConcurrentLeases);
        if (!ReferenceEquals(graph, NavigationWorldGraph.Empty))
        {
            store.TryPublish(graph)
                .Should().Be(NavigationCandidatePublication.Published);
        }
        return store;
    }
}
