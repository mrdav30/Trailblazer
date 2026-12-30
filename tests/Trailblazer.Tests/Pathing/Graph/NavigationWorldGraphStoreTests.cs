using System;
using FluentAssertions;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed class NavigationWorldGraphStoreTests
{
    [Fact]
    public void TryPublish_ShouldRejectNonMonotonicGraphVersions()
    {
        using var store = CreateStore();
        store.TryPublish(NavigationWorldGraph.CreateEmpty(2))
            .Should().Be(NavigationCandidatePublication.Published);

        Action publishSame = () => store.TryPublish(NavigationWorldGraph.CreateEmpty(2));
        Action publishOlder = () => store.TryPublish(NavigationWorldGraph.CreateEmpty(1));

        publishSame.Should().Throw<InvalidOperationException>();
        publishOlder.Should().Throw<InvalidOperationException>();
        store.Current.GraphVersion.Should().Be(2);
    }

    [Theory]
    [InlineData(0, 1_000_000)]
    [InlineData(2, 0)]
    [InlineData(0, 0)]
    public void DisabledRetirement_ShouldAllowReadersAndBlockPublicationUntilReturn(
        int maxRetiredSnapshots,
        long maxRetiredBytes)
    {
        using var store = CreateStore(maxRetiredSnapshots, maxRetiredBytes);
        NavigationWorldGraphLease lease = store.TryAcquire()!;

        lease.Should().NotBeNull();
        store.CanPublish.Should().BeFalse();
        store.TryPublish(NavigationWorldGraph.CreateEmpty(1))
            .Should().Be(NavigationCandidatePublication.Deferred);

        lease.Dispose();
        store.CanPublish.Should().BeTrue();
        store.TryPublish(NavigationWorldGraph.CreateEmpty(1))
            .Should().Be(NavigationCandidatePublication.Published);
    }

    [Fact]
    public void GraphStore_ShouldBoundConcurrentLeasesAndCloseAdmissionOnDispose()
    {
        var store = CreateStore(maxConcurrentLeases: 2);
        NavigationWorldGraphLease first = store.TryAcquire()!;
        NavigationWorldGraphLease second = store.TryAcquire()!;

        first.Should().NotBeNull();
        second.Should().NotBeNull();
        store.ActiveLeaseCount.Should().Be(2);
        store.TryAcquire().Should().BeNull();

        first.Dispose();
        using NavigationWorldGraphLease replacement = store.TryAcquire()!;
        replacement.Should().NotBeNull();

        store.Dispose();
        store.TryAcquire().Should().BeNull();
        second.Dispose();
        store.ActiveLeaseCount.Should().Be(1);
    }

    [Fact]
    public void PendingSafety_ShouldBlockRawSnapshotLeaseUntilCatchupCompletes()
    {
        using var store = CreateStore(maxConcurrentLeases: 2);

        store.MarkSafetyPending();
        store.TryAcquire().Should().BeNull();

        store.ClearSafetyPending();
        using NavigationWorldGraphLease lease = store.TryAcquire()!;
        lease.Should().NotBeNull();
    }

    [Fact]
    public void NestedCheckoutsKeepDistinctSlotsAcrossPublicationAndOutOfOrderReturns()
    {
        using var store = CreateStore(maxConcurrentLeases: 3);
        var readers = new NavigationWorldGraphLease?[2];
        store.TryAcquirePrefix(readers).Should().Be(2);
        using var held = readers[1]!;
        readers[0]!.Dispose();
        store.TryPublish(NavigationWorldGraph.CreateEmpty(1)).Should().Be(NavigationCandidatePublication.Published);
        using var reused = store.TryAcquire()!;
        using var nested = store.TryAcquire()!;
        new[] { held.Slot, reused.Slot, nested.Slot }.Should().BeEquivalentTo(new[] { 0, 1, 2 });
        held.Graph.Should().NotBeSameAs(reused.Graph);
        store.TryAcquire().Should().BeNull();
    }

    [Fact]
    public void TryAcquirePrefix_ShouldReturnOneRootAndCapacitySuffix()
    {
        using var store = CreateStore(maxConcurrentLeases: 2);
        var leases = new NavigationWorldGraphLease?[3];

        store.TryAcquirePrefix(leases).Should().Be(2);
        leases[0].Should().NotBeNull();
        leases[1].Should().NotBeNull();
        leases[2].Should().BeNull();
        leases[0]!.Graph.Should().BeSameAs(leases[1]!.Graph);
        store.ActiveLeaseCount.Should().Be(2);

        leases[0]!.Dispose();
        leases[1]!.Dispose();
        store.ActiveLeaseCount.Should().Be(0);
        using NavigationWorldGraphLease recovered = store.TryAcquire()!;
        recovered.Should().NotBeNull();
    }

    [Fact]
    public void TryAcquirePrefix_ShouldRejectAReaderThatWouldConsumeTheLastRetirementSlot()
    {
        using var store = CreateStore(maxRetiredSnapshots: 1);
        using NavigationWorldGraphLease retired = store.TryAcquire()!;
        store.TryPublish(NavigationWorldGraph.CreateEmpty(1))
            .Should().Be(NavigationCandidatePublication.Published);
        var leases = new NavigationWorldGraphLease?[2];

        store.TryAcquirePrefix(leases).Should().Be(0);

        leases.Should().OnlyContain(lease => lease == null);
        store.ActiveLeaseCount.Should().Be(1);
        store.RetiredGenerationCount.Should().Be(1);
    }

    [Fact]
    public void Publication_ShouldAccountForEveryLeasedRetiredGeneration()
    {
        using var store = CreateStore(maxRetiredSnapshots: 2);
        using NavigationWorldGraphLease oldest = store.TryAcquire()!;
        store.TryPublish(NavigationWorldGraph.CreateEmpty(1))
            .Should().Be(NavigationCandidatePublication.Published);
        using NavigationWorldGraphLease prior = store.TryAcquire()!;

        store.TryPublish(NavigationWorldGraph.CreateEmpty(2))
            .Should().Be(NavigationCandidatePublication.Published);

        store.RetiredGenerationCount.Should().Be(2);
        store.RetiredBytes.Should().Be(oldest.Graph.RetainedBytes + prior.Graph.RetainedBytes);
        store.CanPublish.Should().BeTrue(
            "an unleased current root does not require another retirement slot");
    }

    [Fact]
    public void GraphAccounting_ShouldIncludeCatalogAndStructuralRoots()
    {
        NavigationAreaCatalog emptyCatalog = NavigationAreaCatalog.Empty;
        var policy = new NavigationAreaPolicy(
            new NavigationAreaPolicyKey("safe", 1),
            new[] { default(NavigationAreaRule), default(NavigationAreaRule) });
        emptyCatalog.TryPublish(policy, 8, 2, 8, 8, out NavigationAreaCatalog catalog)
            .Should().Be(NavigationOperationRejection.None);

        var graph = new NavigationWorldGraph(1, Array.Empty<NavigationMapInstance>(), catalog);

        graph.RetainedBytes.Should().Be(
            NavigationWorldGraph.BaseRetainedBytes
            + NavigationInstanceDirectory.Create(Array.Empty<NavigationMapInstance>()).RetainedBytes
            + NavigationWorldGraph.EmptyMapIndexRetainedBytes
            + NavigationWorldGraph.EmptyClosedStructuralComponentsRetainedBytes
            + NavigationSurfaceComponentIndex.Empty.RetainedBytes
            + NavigationExplicitConnectionIndex.Empty.RetainedBytes
            + NavigationAutomaticSeamIndex.Empty.RetainedBytes
            + NavigationTransitionPageRoot.Empty.RetainedBytes
            + NavigationTransitionRuleTable.Empty.RetainedBytes
            + catalog.RetainedBytes);
        graph.PersistentPageCount.Should().Be(
            NavigationInstanceDirectory.Create(Array.Empty<NavigationMapInstance>()).PersistentPageCount
            + NavigationWorldGraph.EmptyMapIndexPersistentPageCount
            + NavigationWorldGraph.EmptyClosedStructuralComponentsPersistentPageCount
            + NavigationSurfaceComponentIndex.Empty.PersistentPageCount
            + NavigationExplicitConnectionIndex.Empty.PersistentPageCount
            + NavigationAutomaticSeamIndex.Empty.PersistentPageCount
            + NavigationTransitionPageRoot.Empty.PersistentPageCount
            + NavigationTransitionRuleTable.Empty.PersistentPageCount
            + catalog.PersistentPageCount);
    }

    private static NavigationWorldGraphStore CreateStore(
        int maxRetiredSnapshots = 2,
        long maxRetiredBytes = 1_000_000,
        int maxConcurrentLeases = 2) => new(
            maxActiveSnapshots: 3,
            maxRetiredSnapshots,
            maxRetiredBytes,
            maxActiveBytes: 1_000_000,
            maxPersistentPages: 1_000,
            maxConcurrentLeases);
}
