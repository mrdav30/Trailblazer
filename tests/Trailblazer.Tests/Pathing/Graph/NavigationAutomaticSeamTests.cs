using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Trailblazer.Tests.Navigation;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

[Collection("PathingCollection")]
public sealed partial class NavigationAutomaticSeamTests
{
    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, false, true)]
    [InlineData(true, false, false, true, false)]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, false, false, true, true)]
    [InlineData(false, false, true, true, false)]
    public void ChangedPairFiltering_ShouldSeparateGeometryDependenciesFromActiveRows(
        bool dependencyRow,
        bool geometryChanged,
        bool sourceActive,
        bool finalActive,
        bool expected)
    {
        NavigationAutomaticSeamRefreshWork.ShouldFilterChangedPair(
                dependencyRow,
                geometryChanged,
                sourceActive,
                finalActive)
            .Should().Be(expected);
    }

    private static readonly NavigationCell SeamCell = new(
        TraversalMedia.Solid,
        TraversalCapability.None,
        default,
        Fixed64.Zero,
        (Fixed64)4,
        (Fixed64)4);

    [Fact]
    public void SeamPairRetainedSize_ShouldMatchOneSharedPortalPayload()
    {
        Unsafe.SizeOf<NavigationCellAddress>().Should().Be(24);
        Unsafe.SizeOf<GridNavigationPortal>().Should().Be(GridNavigationPortal.SizeInBytes);
        NavigationAutomaticSeamPair.RetainedSize.Should().Be(
            16L
            + (2L * Unsafe.SizeOf<NavigationCellAddress>())
            + Unsafe.SizeOf<GridNavigationPortal>());
        NavigationAutomaticSeamPairRecord.RetainedSize.Should().Be(32L);
    }

    [Fact]
    public void SeamRefreshFixedRetainedAccounting_ShouldCoverItsExactConstructorAllocations()
    {
        using var world = new GridWorld();
        NavigationOperationFrameChange[] changes = Array.Empty<NavigationOperationFrameChange>();
        NavigationAutomaticSeamRefreshWork? last = null;
        for (int i = 0; i < 512; i++)
        {
            last = new NavigationAutomaticSeamRefreshWork(
                world,
                NavigationWorldGraph.Empty,
                NavigationWorldGraph.Empty,
                changes,
                0);
        }
        const int Iterations = 256;
        for (int i = 0; i < Iterations; i++)
        {
            last = new NavigationAutomaticSeamRefreshWork(
                world,
                NavigationWorldGraph.Empty,
                NavigationWorldGraph.Empty,
                changes,
                0);
        }
        GC.KeepAlive(last);
        long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
        {
            for (int i = 0; i < Iterations; i++)
            {
                last = new NavigationAutomaticSeamRefreshWork(
                    world,
                    NavigationWorldGraph.Empty,
                    NavigationWorldGraph.Empty,
                    changes,
                    0);
            }
        });
        GC.KeepAlive(last);

        long expected = NavigationAutomaticSeamRefreshWork.FixedRetainedBytes * Iterations;
        allocated.Should().BeInRange(expected, expected + Iterations - 1,
            "any per-instance allocation drift must exceed the tolerated one-time counter noise");
        last!.RetainedBytes.Should().Be(NavigationAutomaticSeamRefreshWork.FixedRetainedBytes,
            "empty static roots and unattached payloads are not work-owned allocations");
        last.PersistentPageCount.Should().Be(4,
            "the work, two cursors, and one contact array are the fixed WIP objects");
    }

    [Fact]
    public void SeamLifecycleFixedRetainedAccounting_ShouldCoverItsExactConstructorAllocations()
    {
        using var world = new GridWorld();
        NavigationGridChange[] events = Array.Empty<NavigationGridChange>();
        NavigationAutomaticSeamLifecycleWork? last = null;
        for (int i = 0; i < 512; i++)
        {
            last = new NavigationAutomaticSeamLifecycleWork(
                world,
                NavigationWorldGraph.Empty,
                events,
                0);
        }
        const int Iterations = 256;
        for (int i = 0; i < Iterations; i++)
        {
            last = new NavigationAutomaticSeamLifecycleWork(
                world,
                NavigationWorldGraph.Empty,
                events,
                0);
        }
        GC.KeepAlive(last);
        long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
        {
            for (int i = 0; i < Iterations; i++)
            {
                last = new NavigationAutomaticSeamLifecycleWork(
                    world,
                    NavigationWorldGraph.Empty,
                    events,
                    0);
            }
        });
        GC.KeepAlive(last);

        long expectedPerWork =
            NavigationAutomaticSeamLifecycleWork.BaseRetainedBytes
            + NavigationAutomaticSeamRefreshWork.FixedRetainedBytes;
        long expected = expectedPerWork * Iterations;
        allocated.Should().BeInRange(expected, expected + Iterations - 1,
            "any per-instance allocation drift must exceed the tolerated one-time counter noise");
        last!.RetainedBytes.Should().Be(expectedPerWork);
        last.PersistentPageCount.Should().Be(5);
    }

    [Fact]
    public void SeamLifecycleCapacity_ShouldAcceptExactMinimumAndRejectOneByteBelow()
    {
        using var world = new GridWorld();
        NavigationGridChange[] events = Array.Empty<NavigationGridChange>();
        long exactBytes = NavigationAutomaticSeamLifecycleWork.BaseRetainedBytes
            + NavigationAutomaticSeamRefreshWork.FixedRetainedBytes;
        var exact = new NavigationAutomaticSeamLifecycleWork(
            world,
            NavigationWorldGraph.Empty,
            events,
            0);
        var below = new NavigationAutomaticSeamLifecycleWork(
            world,
            NavigationWorldGraph.Empty,
            events,
            0);

        exact.AdvanceOne(
                new MaintenanceWorkMeter(
                    TrailblazerWorldContextSettings.Default.MaintenanceBudget),
                exactBytes,
                maximumPersistentPages: 5)
            .Should().NotBe(AdvanceStatus.CapacityExceeded);
        below.AdvanceOne(
                new MaintenanceWorkMeter(
                    TrailblazerWorldContextSettings.Default.MaintenanceBudget),
                exactBytes - 1,
                maximumPersistentPages: 5)
            .Should().Be(AdvanceStatus.CapacityExceeded);
    }

    [Fact]
    public void SeamLifecycleCapacity_ShouldRejectComponentWorkAddedAfterRefresh()
    {
        using var world = new GridWorld();
        var work = new NavigationAutomaticSeamLifecycleWork(
            world,
            NavigationWorldGraph.Empty,
            Array.Empty<NavigationGridChange>(),
            0);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        work.AdvanceOne(meter, long.MaxValue, int.MaxValue)
            .Should().Be(AdvanceStatus.Progressed);
        long refreshBytes = work.RetainedBytes;
        int refreshPages = work.PersistentPageCount;
        meter.Reset();

        work.AdvanceOne(meter, refreshBytes, refreshPages)
            .Should().Be(AdvanceStatus.CapacityExceeded,
                "the exact refresh-only ceiling cannot retain the subsequent component rebuild");
        work.RetainedBytes.Should().BeGreaterThan(refreshBytes);
        work.PersistentPageCount.Should().BeGreaterThan(refreshPages);
    }

    [Fact]
    public void SeamLifecycleCapacity_ShouldRejectAffectedEndpointRootAddedAfterRefresh()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        CreateOneToManyScenario(context);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationGridChange[] events = Array.Empty<NavigationGridChange>();
        var refresh = new NavigationAutomaticSeamRefreshWork(
            context.World,
            lease.Graph,
            lease.Graph,
            events,
            0,
            fullRebuild: true);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        int refreshSteps = 0;
        while (!refresh.IsComplete && refreshSteps < 4_096)
        {
            refresh.AdvanceOne(meter);
            meter.Reset();
            refreshSteps++;
        }
        refresh.IsComplete.Should().BeTrue();
        refresh.ChangedStructuralEndpointCount.Should().BePositive(
            "a full rebuild must expose the retained seam endpoints to component repair");
        var lifecycle = new NavigationAutomaticSeamLifecycleWork(
            context.World,
            lease.Graph,
            events,
            0,
            fullRebuild: true);
        for (int step = 0; step < refreshSteps; step++)
        {
            lifecycle.AdvanceOne(meter, long.MaxValue, int.MaxValue)
                .Should().NotBe(AdvanceStatus.CapacityExceeded);
            meter.Reset();
        }
        long refreshOnlyBytes = lifecycle.RetainedBytes;
        int refreshOnlyPages = lifecycle.PersistentPageCount;

        lifecycle.AdvanceOne(meter, refreshOnlyBytes, int.MaxValue)
            .Should().Be(AdvanceStatus.CapacityExceeded,
                "the refresh-only ceiling cannot retain the first affected endpoint root");
        lifecycle.RetainedBytes.Should().BeGreaterThan(refreshOnlyBytes);
        lifecycle.PersistentPageCount.Should().BeGreaterThan(refreshOnlyPages);
        meter.DependencyEntries.Should().BePositive(
            "endpoint capture is charged before capacity rejects its retained root");
    }

    [Fact]
    public void SeamRefreshBudgets_ShouldRetryTheExactUnconsumedMapAndOverlayWork()
    {
        MaintenanceWorkBudget budget = TrailblazerWorldContextSettings.Default.MaintenanceBudget;
        using var world = new GridWorld();
        NavigationOperationFrameChange[] removeChanges =
        {
            NavigationOperationFrameChange.MapRemove("map", operationSequence: 1)
        };
        var removeWork = new NavigationAutomaticSeamRefreshWork(
            world,
            NavigationWorldGraph.Empty,
            NavigationWorldGraph.Empty,
            removeChanges,
            removeChanges.Length);
        var removeMeter = new MaintenanceWorkMeter(budget);
        removeMeter.TryConsumeComponentNodes(budget.MaxComponentNodes).Should().BeTrue();

        removeWork.AdvanceOne(removeMeter).Should().Be(
            SeamAdvanceStatus.Blocked);
        removeWork.IsComplete.Should().BeFalse();
        removeMeter.ComponentNodes.Should().Be(budget.MaxComponentNodes);

        removeMeter.Reset();
        for (int step = 0; step < 32 && !removeWork.IsComplete; step++)
        {
            removeWork.AdvanceOne(removeMeter);
            removeMeter.Reset();
        }
        removeWork.IsComplete.Should().BeTrue(
            "a component-budget stop must retry rather than drop the pending map removal");

        var delta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Set(default, SeamCell) });
        var prepared = new PreparedNavigationOverlay(new NavigationOverlayTransaction(
            new[] { delta }));
        NavigationOperationFrameChange[] overlayChanges =
        {
            NavigationOperationFrameChange.Overlay(prepared, operationSequence: 2)
        };
        var overlayWork = new NavigationAutomaticSeamRefreshWork(
            world,
            NavigationWorldGraph.Empty,
            NavigationWorldGraph.Empty,
            overlayChanges,
            overlayChanges.Length);
        var overlayMeter = new MaintenanceWorkMeter(budget);
        overlayMeter.TryConsumeDependencyEntries(budget.MaxDependencyEntries).Should().BeTrue();

        overlayWork.AdvanceOne(overlayMeter).Should().Be(
            SeamAdvanceStatus.Blocked);
        overlayWork.IsComplete.Should().BeFalse();
        overlayMeter.ComponentNodes.Should().Be(1,
            "the map inspection is retained even when its first cell cannot debit dependency work");

        overlayMeter.Reset();
        for (int step = 0; step < 32 && !overlayWork.IsComplete; step++)
        {
            overlayWork.AdvanceOne(overlayMeter);
            overlayMeter.Reset();
        }
        overlayWork.IsComplete.Should().BeTrue(
            "the same overlay cell must resume after the dependency budget is restored");
    }

    [Fact]
    public void CompletedSeamRefresh_ShouldRevalidateItsWorldCursorBeforeReuse()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        CreateOneToManyScenario(context);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        PersistentStringMap<bool> discovery =
            PersistentStringMap<bool>.Empty.Set("source", true);
        var work = new NavigationAutomaticSeamRefreshWork(
            context.World,
            lease.Graph,
            lease.Graph,
            discovery);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        for (int step = 0; step < 4096 && !work.IsComplete; step++)
        {
            work.AdvanceOne(meter);
            meter.Reset();
        }

        work.IsComplete.Should().BeTrue();
        work.AdvanceOne(meter).Should().Be(
            SeamAdvanceStatus.Complete,
            "an unchanged completed cursor is idempotently reusable");
        lease.Graph.TryGetMap("source", out NavigationMapInstance? source).Should().BeTrue();
        context.World.TryRemoveGrid(source!.GridIdentity.GridIndex).Should().BeTrue();

        work.AdvanceOne(meter).Should().Be(
            SeamAdvanceStatus.Blocked,
            "a completed seam result cannot survive removal of its validated grid generation");
        work.IsComplete.Should().BeFalse();
        work.Revision.Should().Be(1);
        work.Result.Should().BeSameAs(lease.Graph.AutomaticSeams,
            "stale work must discard every unpublished journal before retrying");
    }

    [Fact]
    public void CompletedEmptyDiscovery_ShouldRevalidateBeforeSealingAfterGridRemoval()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration configuration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration binding = AddDenseGrid(context, configuration);
        NavigationMapCommitOperation install = AdmitMap(
            context,
            "only",
            binding,
            new[] { default(VoxelIndex) },
            1);
        SimulateUntilTerminal(context, install.Receipt);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        PersistentStringMap<bool> discovery =
            PersistentStringMap<bool>.Empty.Set("only", true);
        var work = new NavigationAutomaticSeamRefreshWork(
            context.World,
            lease.Graph,
            lease.Graph,
            discovery);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        bool completedEmptyProbe = false;
        for (int step = 0; step < 256 && !completedEmptyProbe; step++)
        {
            SeamAdvanceStatus status =
                work.AdvanceOne(meter);
            completedEmptyProbe = status
                    == SeamAdvanceStatus.Progressed
                && meter.SeamCandidateProbes > 0;
            if (!completedEmptyProbe)
                meter.Reset();
        }
        completedEmptyProbe.Should().BeTrue();
        lease.Graph.TryGetMap("only", out NavigationMapInstance? only).Should().BeTrue();
        context.World.TryRemoveGrid(only!.GridIdentity.GridIndex).Should().BeTrue();
        meter.Reset();

        work.AdvanceOne(meter).Should().Be(
            SeamAdvanceStatus.Blocked,
            "the completed zero-contact cursor must be revalidated before an empty result seals");
        work.Revision.Should().Be(1);
        work.IsComplete.Should().BeFalse();
        work.Result.Should().BeSameAs(lease.Graph.AutomaticSeams);
    }

    [Fact]
    public void QueuedDiscovery_ShouldRevalidateTheCompletedPriorCursorBeforeBeginning()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration firstConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var secondCenter = new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration secondConfiguration = CreateConfiguration(
            secondCenter,
            secondCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration first = AddDenseGrid(context, firstConfiguration);
        NormalizedGridConfiguration second = AddDenseGrid(context, secondConfiguration);
        AdmitMap(context, "first", first, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation secondOperation =
            AdmitMap(context, "second", second, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, secondOperation.Receipt);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        PersistentStringMap<bool> discovery = PersistentStringMap<bool>.Empty
            .Set("first", true)
            .Set("second", true);
        var work = new NavigationAutomaticSeamRefreshWork(
            context.World,
            lease.Graph,
            lease.Graph,
            discovery);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        bool completedFirstDiscovery = false;
        for (int step = 0; step < 64 && !completedFirstDiscovery; step++)
        {
            meter.Reset();
            SeamAdvanceStatus status =
                work.AdvanceOne(meter);
            status.Should().NotBe(SeamAdvanceStatus.Complete);
            completedFirstDiscovery = meter.SeamCandidateProbes > 0;
        }
        completedFirstDiscovery.Should().BeTrue(
            "the first discovery must begin consuming its world-generation cursor");
        bool heldBeforeSecondMap = false;
        MaintenanceWorkBudget budget =
            TrailblazerWorldContextSettings.Default.MaintenanceBudget;
        for (int step = 0; step < 64 && !heldBeforeSecondMap; step++)
        {
            meter.Reset();
            meter.TryConsumeComponentNodes(budget.MaxComponentNodes).Should().BeTrue();
            SeamAdvanceStatus status =
                work.AdvanceOne(meter);
            heldBeforeSecondMap =
                status == SeamAdvanceStatus.Blocked
                && meter.SeamCandidateProbes == 0;
        }
        heldBeforeSecondMap.Should().BeTrue(
            "component pressure must hold the queued map after the first cursor completes");
        lease.Graph.TryGetMap("first", out NavigationMapInstance? firstMap).Should().BeTrue();
        context.World.TryRemoveGrid(firstMap!.GridIdentity.GridIndex).Should().BeTrue();
        lease.Graph.TryGetMap("second", out NavigationMapInstance? secondMap).Should().BeTrue();
        context.World.TryRemoveGrid(secondMap!.GridIdentity.GridIndex).Should().BeTrue();

        bool restartedBeforeSecondDiscovery = false;
        SeamAdvanceStatus lastStatus = default;
        for (int step = 0; step < 64 && !restartedBeforeSecondDiscovery; step++)
        {
            meter.Reset();
            lastStatus = work.AdvanceOne(meter);
            restartedBeforeSecondDiscovery =
                lastStatus == SeamAdvanceStatus.Blocked
                && work.Revision == 1
                && meter.SeamCandidateProbes == 0;
        }
        restartedBeforeSecondDiscovery.Should().BeTrue(
            "the stale prior cursor must restart before a new cursor begins; final status {0}, revision {1}, probes {2}",
            lastStatus,
            work.Revision,
            meter.SeamCandidateProbes);

        work.Revision.Should().Be(1);
        work.IsComplete.Should().BeFalse();
        meter.SeamCandidateProbes.Should().Be(0,
            "pre-begin staleness is detected without debiting a probe against the next map");
        work.Result.Should().BeSameAs(lease.Graph.AutomaticSeams);
    }

    [Theory]
    [InlineData(false, false, false, true, false, 1)]
    [InlineData(false, true, false, true, true, 0)]
    [InlineData(true, true, true, false, false, 1)]
    [InlineData(true, true, false, true, false, 1, false)]
    public void DiscoveryCursorStart_ShouldApplyExactMissingAndStaleEffects(
        bool began,
        bool completedCursorCurrent,
        bool hadRunStamp,
        bool runStampMatches,
        bool expectedProgress,
        int expectedRevision,
        bool scopeCurrent = true)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridConfiguration configuration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            GridTopologyMetrics.Rectangular(Fixed64.One),
            GridStorageKind.Dense);
        NormalizedGridConfiguration binding = AddDenseGrid(context, configuration);
        NavigationMapCommitOperation install = AdmitMap(
            context,
            "map",
            binding,
            new[] { default(VoxelIndex) },
            1);
        SimulateUntilTerminal(context, install.Receipt);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        lease.Graph.TryGetMap("map", out NavigationMapInstance? instance).Should().BeTrue();
        NavigationOperationFrameChange[] changes =
        {
            NavigationOperationFrameChange.MapCommit(
                new PreparedNavigationMap(instance!.Map, instance.BakeVersion),
                OverlayReplacementPolicy.Clear,
                operationSequence: 2)
        };
        var work = new NavigationAutomaticSeamRefreshWork(
            context.World,
            NavigationWorldGraph.Empty,
            lease.Graph,
            changes,
            changes.Length);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        work.AdvanceOne(meter).Should().Be(
            SeamAdvanceStatus.Progressed,
            "the map commit first enters its discovery mode");
        meter.Reset();

        work.AdvanceDiscoveryAfterCursorStart(
                meter,
                began,
                completedCursorCurrent,
                hadRunStamp,
                runStampMatches,
                scopeCurrent)
            .Should().Be(expectedProgress);

        work.Revision.Should().Be(expectedRevision);
        work.IsComplete.Should().BeFalse();
        meter.SeamCandidateProbes.Should().Be(0,
            "a missing grid or stale start is resolved before candidate enumeration");
        work.Result.Should().BeSameAs(NavigationAutomaticSeamIndex.Empty);
    }

    [Fact]
    public void FullSeamRebuild_ShouldPreserveExactLinkCountsWhenRemovalAndDiscoveryCancel()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        CreateOneToManyScenario(context);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        var work = new NavigationAutomaticSeamRefreshWork(
            context.World,
            lease.Graph,
            lease.Graph,
            Array.Empty<NavigationGridChange>(),
            gridEventCount: 0,
            fullRebuild: true);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        for (int step = 0; step < 8192 && !work.IsComplete; step++)
        {
            work.AdvanceOne(meter);
            meter.Reset();
        }

        work.IsComplete.Should().BeTrue();
        work.Result.PairCount.Should().Be(lease.Graph.AutomaticSeams.PairCount);
        NavigationPagedSequence<NavigationStructuralLink> priorLinks =
            lease.Graph.AutomaticSeams.GetStructuralLinks("source");
        NavigationPagedSequence<NavigationStructuralLink> rebuiltLinks =
            work.Result.GetStructuralLinks("source");
        rebuiltLinks.Count.Should().Be(priorLinks.Count);
        NavigationPagedSequence<NavigationStructuralLink>.Enumerator prior =
            priorLinks.GetEnumerator();
        NavigationPagedSequence<NavigationStructuralLink>.Enumerator rebuilt =
            rebuiltLinks.GetEnumerator();
        while (prior.MoveNext())
        {
            rebuilt.MoveNext().Should().BeTrue();
            rebuilt.Current.Should().Be(prior.Current,
                "remove-then-rediscover must coalesce to the exact original directed link count");
        }
        rebuilt.MoveNext().Should().BeFalse();
    }

    [Fact]
    public void SeamCandidateProbeBudget_ShouldDebitIndependentlyFromAcceptedEdges()
    {
        var budget = new MaintenanceWorkBudget(
            maxConsumedEnvelopes: 1,
            maxBaselineAddresses: 1,
            maxOverlaySlots: 1,
            maxComponentNodes: 1,
            maxSeamCandidateProbes: 2,
            maxExplicitEdges: 3,
            maxDependencyEntries: 4);
        var meter = new MaintenanceWorkMeter(budget);

        TrailblazerWorldContextSettings.Default.MaintenanceBudget.MaxSeamCandidateProbes
            .Should().BeGreaterThan(0);
        meter.TryConsumeSeamCandidateProbes(2).Should().BeTrue();
        meter.TryConsumeSeamCandidateProbes(1).Should().BeFalse();
        meter.SeamCandidateProbes.Should().Be(2);
        meter.RemainingSeamCandidateProbes.Should().Be(0);
        meter.ExplicitEdges.Should().Be(0,
            "rejected seam candidates cannot consume the accepted-edge budget");
    }

    [Fact]
    public void PositiveAreaOneToManySeams_ShouldPublishEveryDirectedContactCanonically()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        SeamScenario scenario = CreateOneToManyScenario(context);

        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            GetCrossMapTargets(lease.Graph, scenario.Source, "target").Should().Equal(
                scenario.FirstTarget,
                scenario.SecondTarget);
            GetIncomingSources(lease.Graph, scenario.Source, "target").Should().Equal(
                scenario.FirstTarget,
                scenario.SecondTarget);
            lease.Graph.AreInSameSurfaceComponent(
                    scenario.Source,
                    TraversalMedium.Solid,
                    scenario.FirstTarget,
                    TraversalMedium.Solid)
                .Should().BeTrue(
                    "an active automatic seam joins its endpoint nodes in weak membership");
        }

        var remove = new NavigationMapRemoveOperation(
            "target",
            operationSequence: 3,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(remove).Should().BeTrue();
        SimulateUntilTerminal(context, remove.Receipt);
        remove.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        using NavigationWorldGraphLease removed = context.Pathing.TryAcquireNavigationGraph()!;
        GetCrossMapTargets(removed.Graph, scenario.Source, "target").Should().BeEmpty(
            "map removal must invalidate every durable seam incidence row");
    }

    [Theory]
    [InlineData(4, 4, 4)]
    [InlineData(4, 4, 0)]
    [InlineData(2, 0, 0)]
    public void NonFaceContacts_ShouldNeverMaterializeAutomaticEdges(
        int targetXHalves,
        int targetYHalves,
        int targetZHalves)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics sourceMetrics = GridTopologyMetrics.Rectangular((Fixed64)2);
        GridTopologyMetrics targetMetrics = GridTopologyMetrics.Rectangular((Fixed64)2);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            sourceMetrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(
            (Fixed64)targetXHalves / (Fixed64)2,
            (Fixed64)targetYHalves / (Fixed64)2,
            (Fixed64)targetZHalves / (Fixed64)2);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            targetMetrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddDenseGrid(context, targetConfiguration);
        GridCellGeometry.TryCreateNavigationPortal(
                GetPrism(source, default),
                GetPrism(target, default),
                out _)
            .Should().BeFalse("point, edge, and volume contacts are not navigation faces");
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);

        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        GetCrossMapTargets(
                lease.Graph,
                new NavigationCellAddress("source", default),
                "target")
            .Should().BeEmpty();
    }

    [Fact]
    public void NamedDefaultMaps_ShouldTrackIndependentPhysicalGenerationsAcrossSlotReuse()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var geometry = new GridConfiguration(Vector3d.Zero, Vector3d.Right,
            layout: new GridLayout(GridStorageKind.Sparse));
        var otherGeometry = new GridConfiguration(Vector3d.Right, Vector3d.Right,
            layout: new GridLayout(GridStorageKind.Sparse));
        var left = new VoxelIndex(0, 0, 0);
        var right = new VoxelIndex(1, 0, 0);
        var red = new GridRegistrationDefinition(geometry, "red", 3);
        var blue = new GridRegistrationDefinition(geometry, "blue", 4);
        context.World.TryRegisterGrid(red, new[] { left }, out ushort originalSlot).Should().BeTrue();
        context.World.TryRegisterGrid(blue, new[] { right }, out _).Should().BeTrue();
        var first = new NavigationMapBuilder("first", geometry).BindGridName("red").SetDefaultCell(SeamCell).Build();
        var second = new NavigationMapBuilder("second", geometry).BindGridName("blue").SetDefaultCell(SeamCell).Build();
        AdmitMap(context, first, 1);
        var install = AdmitMap(context, second, 2);
        SimulateUntilTerminal(context, install.Receipt);
        install.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        AwaitMaterialization(context, "first", context.World.ActiveGrids[originalSlot].SpawnToken);
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            lease.Graph.TryGetMap("first", out NavigationMapInstance a).Should().BeTrue();
            lease.Graph.TryGetMap("second", out NavigationMapInstance b).Should().BeTrue();
            a.IsPhysicallyPresent(left).Should().BeTrue();
            a.IsPhysicallyPresent(right).Should().BeFalse();
            b.IsPhysicallyPresent(left).Should().BeFalse();
            b.IsPhysicallyPresent(right).Should().BeTrue();
        }

        long oldGeneration = context.World.ActiveGrids[originalSlot].SpawnToken;
        context.World.TryRemoveGrid(originalSlot).Should().BeTrue();
        context.World.TryRegisterGrid(new GridRegistrationDefinition(otherGeometry, "red"), new[] { left }, out ushort wrong).Should().BeTrue();
        AwaitMaterialization(context, "first", null);
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            lease.Graph.TryGetMap("first", out NavigationMapInstance a).Should().BeTrue();
            a.IsMaterialized.Should().BeFalse();
            lease.Graph.TryGetMap("second", out NavigationMapInstance b).Should().BeTrue();
            b.IsPhysicallyPresent(right).Should().BeTrue();
        }
        context.World.TryRemoveGrid(wrong).Should().BeTrue();
        context.World.TryRegisterGrid(red, new[] { right }, out ushort replacementSlot).Should().BeTrue();
        replacementSlot.Should().Be(originalSlot);
        AwaitMaterialization(context, "first", context.World.ActiveGrids[replacementSlot].SpawnToken);
        using NavigationWorldGraphLease restored = context.Pathing.TryAcquireNavigationGraph()!;
        restored.Graph.TryGetMap("first", out NavigationMapInstance live).Should().BeTrue();
        live.IsPhysicallyPresent(right).Should().BeTrue();
        restored.Graph.TryGetMapId(first.GridBinding.Key, replacementSlot, oldGeneration, out _).Should().BeFalse();
        restored.Graph.TryGetMapId(first.GridBinding.Key, replacementSlot, live.GridIdentity.GridSpawnToken, out string id).Should().BeTrue();
        id.Should().Be("first");
        var discovery = new NavigationAutomaticSeamRefreshWork(context.World, restored.Graph, restored.Graph,
            Array.Empty<NavigationOperationFrameChange>(), 0);
        discovery.TryResolveContactMap(new WorldVoxelIndex(context.World.SpawnToken, replacementSlot, oldGeneration, right), out _)
            .Should().BeFalse();
    }

    [Fact]
    public void NamedDirectory_ShouldPreserveBothOwnersWhenMapsExchangeResidentSlots()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var geometry = new GridConfiguration(Vector3d.Zero, Vector3d.Zero);
        var red = new GridRegistrationDefinition(geometry, "red");
        var blue = new GridRegistrationDefinition(geometry, "blue");
        context.World.TryRegisterGrid(red, out ushort firstSlot).Should().BeTrue();
        context.World.TryRegisterGrid(blue, out ushort secondSlot).Should().BeTrue();
        AdmitMap(context, new NavigationMapBuilder("first", geometry).BindGridName("red").SetDefaultCell(SeamCell).Build(), 1);
        var install = AdmitMap(context, new NavigationMapBuilder("second", geometry).BindGridName("blue").SetDefaultCell(SeamCell).Build(), 2);
        SimulateUntilTerminal(context, install.Receipt);
        AwaitMaterialization(context, "first", context.World.ActiveGrids[firstSlot].SpawnToken);
        AwaitMaterialization(context, "second", context.World.ActiveGrids[secondSlot].SpawnToken);
        using NavigationWorldGraphLease prior = context.Pathing.TryAcquireNavigationGraph()!;
        prior.Graph.TryGetMap("first", out var oldFirst).Should().BeTrue();
        prior.Graph.TryGetMap("second", out var oldSecond).Should().BeTrue();
        var directory = NavigationInstanceDirectory.Create(new[] { oldFirst, oldSecond });

        context.World.TryRemoveGrid(firstSlot).Should().BeTrue();
        context.World.TryRegisterGrid(new GridRegistrationDefinition(geometry, "temporary"), out ushort temporary).Should().BeTrue();
        context.World.TryRemoveGrid(secondSlot).Should().BeTrue();
        context.World.TryRegisterGrid(red, out ushort newRed).Should().BeTrue();
        context.World.TryRemoveGrid(temporary).Should().BeTrue();
        context.World.TryRegisterGrid(blue, out ushort newBlue).Should().BeTrue();
        newRed.Should().Be(secondSlot);
        newBlue.Should().Be(firstSlot);
        AwaitMaterialization(context, "first", context.World.ActiveGrids[newRed].SpawnToken);
        AwaitMaterialization(context, "second", context.World.ActiveGrids[newBlue].SpawnToken);
        using NavigationWorldGraphLease next = context.Pathing.TryAcquireNavigationGraph()!;
        next.Graph.TryGetMap("first", out var newFirst).Should().BeTrue();
        next.Graph.TryGetMap("second", out var newSecond).Should().BeTrue();
        // Fold the same pair of snapshots directly, including the intermediate recycled slot.
        directory = directory.Set("first", newFirst, oldFirst, out _, out _);
        directory = directory.Set("second", newSecond, oldSecond, out _, out _);
        directory.TryGetNamedMapId(newRed, out string first).Should().BeTrue();
        first.Should().Be("first");
        directory.TryGetNamedMapId(newBlue, out string second).Should().BeTrue();
        second.Should().Be("second");
    }

    [Fact]
    public void NamedBindingAdmission_ShouldRejectAmbiguousMapOwnersAndPreserveLegacyRebinding()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var geometry = new GridConfiguration(Vector3d.Zero, Vector3d.Zero);
        var named = new GridRegistrationDefinition(geometry, "A");
        var peer = new GridRegistrationDefinition(geometry, "B");
        context.World.TryRegisterGrid(named, out ushort firstSlot).Should().BeTrue();
        var legacy = new NavigationMapBuilder("legacy", geometry).AddCell(default, SeamCell).Build();
        var first = new NavigationMapBuilder("first", geometry).BindGridName("A").AddCell(default, SeamCell).Build();
        var second = new NavigationMapBuilder("second", geometry).BindGridName("B").AddCell(default, SeamCell).Build();
        var alias = new NavigationMapBuilder("alias", geometry).BindGridName("A").AddCell(default, SeamCell).Build();
        var duplicate = new NavigationMapBuilder("first", geometry).BindGridName("A").AddCell(default, SeamCell).Build();
        first.Equals(duplicate).Should().BeTrue();
        first.GetHashCode().Should().Be(duplicate.GetHashCode());
        NavigationMapCommitOperation original = AdmitMap(context, legacy, 1);
        SimulateUntilTerminal(context, original.Receipt);
        long initialSpawn = context.World.ActiveGrids[firstSlot].SpawnToken;
        AwaitMaterialization(context, "legacy", initialSpawn);
        var mixed = AdmitMap(context, first, 2);
        SimulateUntilTerminal(context, mixed.Receipt);
        mixed.Receipt.Rejection.Should().Be(NavigationOperationRejection.ValidationFailed);
        context.World.TryRegisterGrid(peer, out ushort peerSlot).Should().BeTrue();
        AwaitMaterialization(context, "legacy", null);
        context.World.TryRemoveGrid(peerSlot).Should().BeTrue();
        AwaitMaterialization(context, "legacy", initialSpawn);
        var remove = new NavigationMapRemoveOperation("legacy", 3, context.FrameCount + 1);
        context.Pathing.Admit(remove).Should().BeTrue();
        SimulateUntilTerminal(context, remove.Receipt);

        AdmitMap(context, first, 4);
        var peers = AdmitMap(context, second, 5);
        SimulateUntilTerminal(context, peers.Receipt);
        var sameName = AdmitMap(context, alias, 6);
        SimulateUntilTerminal(context, sameName.Receipt);
        sameName.Receipt.Rejection.Should().Be(NavigationOperationRejection.ValidationFailed);
        var allNames = AdmitMap(context, new NavigationMapBuilder("ambiguous", geometry).Build(), 7);
        SimulateUntilTerminal(context, allNames.Receipt);
        allNames.Receipt.Rejection.Should().Be(NavigationOperationRejection.ValidationFailed);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        lease.Graph.GetMapBindingRange(first.GridBinding.Key, out int start, out int end);
        (end - start).Should().Be(2);
        lease.Graph.TryGetMap("first", out var active).Should().BeTrue();
        NavigationGraphRuntime.RequiresOverlapSeamRebuild(lease.Graph, ReadOnlySpan<NavigationGridChange>.Empty,
            overlaps: true, previousOverlap: false, blockAll: false, blockedScopes: 1).Should().BeTrue();
        NavigationGraphRuntime.RequiresOverlapSeamRebuild(lease.Graph, ReadOnlySpan<NavigationGridChange>.Empty,
            overlaps: true, previousOverlap: true, blockAll: true, blockedScopes: 0).Should().BeTrue();
        var directory = NavigationInstanceDirectory.Create(new[] { active });
        directory.TryGetNamedMapId(firstSlot, out string found).Should().BeTrue();
        found.Should().Be("first");
        var removeLast = new NavigationMapRemoveOperation("first", 8, context.FrameCount + 1);
        context.Pathing.Admit(removeLast).Should().BeTrue();
        SimulateUntilTerminal(context, removeLast.Receipt);
        using NavigationWorldGraphLease afterRemoval = context.Pathing.TryAcquireNavigationGraph()!;
        afterRemoval.Graph.GetMapBindingRange(first.GridBinding.Key, out start, out end);
        (end - start).Should().Be(1);
        afterRemoval.Graph.TryGetMap("second", out var survivor).Should().BeTrue();
        survivor.Map.Should().Be(second);
    }

    [Fact]
    public void IncompatibleOverlappingRegistrationShouldWithdrawPreviouslyCertifiedSeams()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var left = new GridConfiguration(Vector3d.Zero, Vector3d.Zero);
        var right = new GridConfiguration(Vector3d.Right, Vector3d.Right);
        var bank = new NavigationCellAddress("banks", default);
        var deck = new NavigationCellAddress("crossing", default);
        context.World.TryAddGrid(left, out _).Should().BeTrue();
        context.World.TryAddGrid(right, out _).Should().BeTrue();
        AdmitMap(context, new NavigationMapBuilder("banks", left).AddCell(default, SeamCell).Build(), 1);
        var install = AdmitMap(context, new NavigationMapBuilder("crossing", right).AddCell(default, SeamCell).Build(), 2);
        SimulateUntilTerminal(context, install.Receipt);
        GetCrossMapTargets(context, bank, "crossing").Should().Equal(deck);
        var partial = new GridConfiguration(Vector3d.Right, Vector3d.Right,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.Half));
        context.World.TryRegisterGrid(new GridRegistrationDefinition(partial, "misaligned", 5), out ushort slot).Should().BeTrue();
        AwaitPublishedCrossings(context, bank, 0);
        context.World.TryRemoveGrid(slot).Should().BeTrue();
        AwaitPublishedCrossings(context, bank, 1);
    }

    [Fact]
    public void RebindingAMapToItsOwnRegistration_ShouldPreserveOrdinalIdentityThroughReplacement()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var grid = new GridConfiguration(Vector3d.Zero, Vector3d.Zero);
        context.World.TryRegisterGrid(new GridRegistrationDefinition(grid, "only"), out ushort slot).Should().BeTrue();
        var first = AdmitMap(context, new NavigationMapBuilder("nav", grid).AddCell(default, SeamCell).Build(), 1);
        SimulateUntilTerminal(context, first.Receipt);
        var map = new NavigationMapBuilder("nav", grid).BindGridName("only").AddCell(default, SeamCell).Build();
        for (int revision = 2; revision <= 3; revision++)
        {
            var replace = new NavigationMapCommitOperation(new PreparedNavigationMap(map, revision),
                OverlayReplacementPolicy.Clear, revision, context.FrameCount + 1);
            context.Pathing.Admit(replace).Should().BeTrue();
            SimulateUntilTerminal(context, replace.Receipt);
            replace.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        }
        AwaitMaterialization(context, "nav", context.World.ActiveGrids[slot].SpawnToken);
    }

    private static void AwaitMaterialization(TrailblazerWorldContext context, string mapId, long? generation)
    {
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
            if (!lease.Graph.HasClosedStructuralScope && lease.Graph.TryGetMap(mapId, out NavigationMapInstance instance)
                && (generation.HasValue ? instance.GridIdentity.GridSpawnToken == generation.Value : !instance.IsMaterialized))
                return;
        }
        throw new Xunit.Sdk.XunitException($"The named map {mapId} did not reach the requested generation.");
    }

    private static void AwaitPublishedCrossings(TrailblazerWorldContext context, NavigationCellAddress bank, int count)
    {
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
            if (!lease.Graph.HasClosedStructuralScope && GetCrossMapTargets(lease.Graph, bank, "crossing").Count == count)
                return;
        }
        throw new Xunit.Sdk.XunitException("The bridge publication did not settle.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NamedBridge_ShouldCarryAutomaticRoutesUntilTheWinningDeckDisappears(bool bridgeFirst)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var banks = new GridConfiguration(Vector3d.Zero, Vector3d.Right * (Fixed64)2,
            layout: new GridLayout(GridStorageKind.Sparse));
        var span = new GridConfiguration(Vector3d.Right, Vector3d.Right);
        var shore = new GridRegistrationDefinition(banks, "shore");
        var sparseDeck = new GridConfiguration(Vector3d.Right, Vector3d.Right,
            layout: new GridLayout(GridStorageKind.Sparse));
        var bridge = new GridRegistrationDefinition(sparseDeck, "deck", 5);
        var underlay = new GridRegistrationDefinition(span, "debris", -1);
        var left = new VoxelIndex(0, 0, 0);
        var right = new VoxelIndex(2, 0, 0);
        if (bridgeFirst)
            context.World.TryRegisterGrid(bridge, new[] { default(VoxelIndex) }, out _).Should().BeTrue();
        context.World.TryRegisterGrid(shore, new[] { left, right }, out _).Should().BeTrue();
        context.World.TryRegisterGrid(underlay, out _).Should().BeTrue();
        if (!bridgeFirst)
            context.World.TryRegisterGrid(bridge, new[] { default(VoxelIndex) }, out _).Should().BeTrue();
        var shoreMap = new NavigationMapBuilder("banks", banks).BindGridName("shore")
            .AddCell(left, SeamCell).AddCell(right, SeamCell).Build();
        var deckMap = new NavigationMapBuilder("crossing", span).BindGridName("deck").AddCell(default, SeamCell).Build();
        var debrisMap = new NavigationMapBuilder("lower", span).BindGridName("debris").AddCell(default, SeamCell).Build();
        AdmitMap(context, shoreMap, 1);
        AdmitMap(context, debrisMap, 2);
        NavigationMapCommitOperation publish = AdmitMap(context, deckMap, 3);
        SimulateUntilTerminal(context, publish.Receipt);
        publish.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        var west = new NavigationCellAddress("banks", left);
        var east = new NavigationCellAddress("banks", right);
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            GetCrossMapTargets(lease.Graph, new NavigationCellAddress("crossing", default), "banks").Should().Equal(west, east);
            GetCrossMapTargets(lease.Graph, west, "lower").Should().BeEmpty();
            lease.Graph.TryGetMap("lower", out NavigationMapInstance lower).Should().BeTrue();
            lower.IsMaterialized.Should().BeTrue();
        }

        var policy = new NavigationAreaPolicyCommitOperation(NavigationAStarExitTestHarness.Policy, 4, context.FrameCount + 1);
        context.Pathing.Admit(policy).Should().BeTrue();
        SimulateUntilTerminal(context, policy.Receipt);
        policy.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var budget = new NavigationWorkBudget(8192, 128, 128, 1024, 1024, 0, 0, 1024, 1024, 1024, 0);
        var query = new PathQuery(new NavigationEndpoint(NavigationAStarExitTestHarness.GetFoot(shoreMap.GridBinding, left)),
            new NavigationEndpoint(NavigationAStarExitTestHarness.GetFoot(shoreMap.GridBinding, right)), profile,
            NavigationAStarExitTestHarness.Policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar, budget, allowTransitions: false);
        context.Guides.RequestGuide(query, out NavigationGuideLease? acquired).Should().Be(NavigationGuideStatus.Success);
        using NavigationGuideLease retained = acquired!.Value;
        context.Guides.Schedule(query, out NavigationGuideRequest? scheduled).Should().Be(NavigationGuideStatus.Pending);
        using (NavigationGuideRequest request = scheduled!)
        {
            for (int i = 0; i < 512 && request.Status == NavigationGuideStatus.Pending; i++)
                context.Simulate();
            request.TryTakeGuide(out NavigationGuideLease? completed).Should().BeTrue();
            using NavigationGuideLease result = completed!.Value;
            result.TotalCost.Should().Be(retained.TotalCost);
            var walker = new TestNavigator(context);
            Vector3d startFoot = NavigationAStarExitTestHarness.GetFoot(shoreMap.GridBinding, left);
            walker.Activate(new TrekCondition { Medium = TraversalMedium.Solid, SurfaceLevel = startFoot.Y,
                GroundState = new GroundCondition() }, startFoot, profile);
            var steps = new List<NavigationCellAddress>();
            var occupied = new List<NavigationCellAddress>();
            walker.LateSimulate();
            walker.LastCommittedCell!.Value.Address.Should().Be(west);
            for (int i = 0; i < result.StepCount; i++)
            {
                result.TryGetCurrentStep(out NavigationGuideStep step).Should().Be(NavigationGuideStatus.Success);
                steps.Add(step.Address);
                walker.AddPositionDelta(step.Position - walker.Position);
                walker.LateSimulate();
                occupied.Add(walker.LastCommittedCell!.Value.Address);
                var registrations = GridOccupantManager.GetOccupiedIndices(context.World, walker);
                registrations.Should().Equal(walker.Occupancy.Index!.Value);
                GridOccupantManager.TryGetOccupancyTicket(context.World, walker, walker.Occupancy.Index.Value, out var ticket)
                    .Should().BeTrue();
                ticket.IsValid.Should().BeTrue();
                result.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
            }
            steps.Should().Contain(new NavigationCellAddress("crossing", default));
            steps.Should().Contain(east);
            occupied.Should().Contain(new NavigationCellAddress("crossing", default));
            occupied[^1].Should().Be(east);
            walker.Reset();
        }

        // Even an unmapped, empty winning registration removes the visible seam.
        var hole = new GridConfiguration(Vector3d.Right, Vector3d.Right,
            layout: new GridLayout(GridStorageKind.Sparse));
        context.World.TryRegisterGrid(new GridRegistrationDefinition(hole, "mask", 9), Array.Empty<VoxelIndex>(), out ushort mask).Should().BeTrue();
        AwaitPublishedCrossings(context, west, 0);
        CountCrossMapTargets(context, west, "crossing").Should().Be(0);
        retained.TryGetCurrentStep(out _).Should().Be(NavigationGuideStatus.Stale);
        context.Guides.RequestGuide(query, out NavigationGuideLease? masked).Should().Be(NavigationGuideStatus.NoPath);
        masked.Should().BeNull();
        context.World.TryRemoveGrid(mask).Should().BeTrue();
        AwaitPublishedCrossings(context, west, 1);
        CountCrossMapTargets(context, west, "crossing").Should().Be(1);
        context.World.TryGetNamedGrid("deck", out VoxelGrid? deck).Should().BeTrue();
        deck!.TryRemoveVoxel(default).Should().BeTrue();
        AwaitPublishedCrossings(context, west, 0);
        deck.TryAddVoxel(default, out Voxel? plank).Should().BeTrue();
        AwaitPublishedCrossings(context, west, 1);
        var blocker = context.World.AllocateObstacleToken();
        deck.TryAddObstacle(plank!, blocker).Should().BeTrue();
        context.Simulate();
        context.Guides.RequestGuide(query, out NavigationGuideLease? blocked).Should().Be(NavigationGuideStatus.NoPath);
        blocked.Should().BeNull();
        deck.TryRemoveObstacle(plank!, blocker).Should().BeTrue();
        context.Simulate();
        context.Guides.RequestGuide(query, out NavigationGuideLease? reopened).Should().Be(NavigationGuideStatus.Success);
        reopened!.Value.Dispose();
        context.World.TryRemoveGrid(deck.GridIndex).Should().BeTrue();
        AwaitPublishedCrossings(context, west, 0);
        CountCrossMapTargets(context, west, "crossing").Should().Be(0);
        context.Guides.RequestGuide(query, out NavigationGuideLease? removed).Should().Be(NavigationGuideStatus.NoPath);
        removed.Should().BeNull();
        // The lower sparse grid still owns the gap over the negative-priority registration.
        CountCrossMapTargets(context, west, "lower").Should().Be(0);
    }

    [Fact]
    public void SparsePhysicalPresence_ShouldDormantRemoveAndRestartExactSeams()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Sparse);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddSparseGrid(
            context,
            targetConfiguration,
            Array.Empty<VoxelIndex>(),
            out VoxelGrid targetGrid);
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);
        var sourceAddress = new NavigationCellAddress("source", default);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(0);
        long dormantComponentVersion;
        using (NavigationWorldGraphLease dormant = context.Pathing.TryAcquireNavigationGraph()!)
        {
            dormant.Graph.SurfaceComponents.TryGet(
                    sourceAddress,
                    TraversalMedium.Solid,
                    out NavigationSurfaceComponent sourceComponent)
                .Should().BeTrue();
            dormant.Graph.SurfaceComponents.TryGet(
                    new NavigationCellAddress("target", default),
                    TraversalMedium.Solid,
                    out NavigationSurfaceComponent targetComponent)
                .Should().BeTrue();
            sourceComponent.Key.Should().Be(targetComponent.Key,
                "physical absence makes the durable seam dormant, not structurally nonexistent");
            dormantComponentVersion = sourceComponent.Version;
        }

        targetGrid.TryAddVoxel(default, out _).Should().BeTrue();
        SimulateUntilCrossMapCount(context, sourceAddress, "target", 1);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(1);
        long activeComponentVersion;
        using (NavigationWorldGraphLease active = context.Pathing.TryAcquireNavigationGraph()!)
        {
            active.Graph.SurfaceComponents.TryGet(
                    sourceAddress,
                    TraversalMedium.Solid,
                    out NavigationSurfaceComponent activeComponent)
                .Should().BeTrue();
            activeComponentVersion = activeComponent.Version;
            activeComponentVersion.Should().Be(dormantComponentVersion,
                "physical presence is runtime traversal state and must not rebuild structural components");
        }

        targetGrid.TryRemoveVoxel(default).Should().BeTrue();
        SimulateUntilCrossMapCount(context, sourceAddress, "target", 0);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(0);
        using (NavigationWorldGraphLease dormantAgain = context.Pathing.TryAcquireNavigationGraph()!)
        {
            dormantAgain.Graph.SurfaceComponents.TryGet(
                    sourceAddress,
                    TraversalMedium.Solid,
                    out NavigationSurfaceComponent dormantAgainComponent)
                .Should().BeTrue();
            dormantAgainComponent.Version.Should().Be(activeComponentVersion);
        }

        targetGrid.TryAddVoxel(default, out _).Should().BeTrue();
        SimulateUntilCrossMapCount(context, sourceAddress, "target", 1);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(1,
            "a grid last-change sequence advance must restart from a fresh cursor generation");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnauthoredBoundaryCellSet_ShouldActivateRetainedGeometryWithoutSeamProbe(
        bool omitSource)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddDenseGrid(context, targetConfiguration);
        AdmitMap(
            context,
            "source",
            source,
            omitSource ? Array.Empty<VoxelIndex>() : new[] { default(VoxelIndex) },
            1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(
                context,
                "target",
                target,
                omitSource ? new[] { default(VoxelIndex) } : Array.Empty<VoxelIndex>(),
                2);
        SimulateUntilTerminal(context, targetOperation.Receipt);
        var sourceAddress = new NavigationCellAddress("source", default);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(0);

        string omittedMapId = omitSource ? "source" : "target";

        var activate = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[]
                    {
                        new NavigationMapOverlayDelta(
                            omittedMapId,
                            new[] { NavigationCellOverlayOperation.Set(default, SeamCell) })
                    })),
            operationSequence: 3,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(activate).Should().BeTrue();
        for (int frame = 0;
            frame < 512 && activate.Receipt.Status == NavigationOperationStatus.Pending;
            frame++)
        {
            context.Simulate();
            context.Pathing.NavigationMaintenanceMeter.SeamCandidateProbes.Should().Be(0,
                "semantic activation must use retained address dependency incidence");
        }

        activate.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(1);
    }

    [Fact]
    public void SuppressAndRevert_ShouldToggleRetainedSeamWithoutCandidateProbe()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddDenseGrid(context, targetConfiguration);
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);
        var sourceAddress = new NavigationCellAddress("source", default);

        NavigationOverlayCommitOperation suppress = AdmitCellOverlay(
            context,
            "target",
            NavigationCellOverlayOperation.Suppress(default),
            sequence: 3);
        SimulateOverlayWithNoSeamProbes(context, suppress);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(0);

        NavigationOverlayCommitOperation revert = AdmitCellOverlay(
            context,
            "target",
            NavigationCellOverlayOperation.RevertToBake(default),
            sequence: 4);
        SimulateOverlayWithNoSeamProbes(context, revert);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(1,
            "revert must reactivate the same retained durable geometry pair");
    }

    [Fact]
    public void SameMapSeamSwap_ShouldPreserveItsExactStructuralLinkCount()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        SeamScenario scenario = CreateOneToManyScenario(context);
        NavigationOverlayCommitOperation firstSuppression = AdmitCellOverlay(
            context,
            scenario.SecondTarget.MapId,
            NavigationCellOverlayOperation.Suppress(scenario.SecondTarget.Index),
            sequence: 3);
        SimulateOverlayWithNoSeamProbes(context, firstSuppression);
        GetCrossMapTargets(context, scenario.Source, "target").Should().Equal(
            scenario.FirstTarget);

        var swap = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[]
                    {
                        new NavigationMapOverlayDelta(
                            scenario.FirstTarget.MapId,
                            new[]
                            {
                                NavigationCellOverlayOperation.Suppress(
                                    scenario.FirstTarget.Index),
                                NavigationCellOverlayOperation.RevertToBake(
                                    scenario.SecondTarget.Index)
                            })
                    })),
            operationSequence: 4,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(swap).Should().BeTrue();

        SimulateOverlayWithNoSeamProbes(context, swap);

        GetCrossMapTargets(context, scenario.Source, "target").Should().Equal(
            new[] { scenario.SecondTarget },
            "the replacement pair must atomically supersede the suppressed pair");
        using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationPagedSequence<NavigationStructuralLink> links =
            published.Graph.AutomaticSeams.GetStructuralLinks(scenario.Source.MapId);
        links.Count.Should().Be(1);
        links[0].Count.Should().Be(1,
            "opposite pair deltas for one map link must cancel instead of retaining a zero delta");
    }

    [Fact]
    public void TwoNewMapsInOneBatch_ShouldResolveExactParticipantsAndSuppressDuplicateDiscovery()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddDenseGrid(context, targetConfiguration);
        NavigationMapCommitOperation sourceOperation =
            AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);

        SimulateUntilTerminal(context, targetOperation.Receipt);
        sourceOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        var sourceAddress = new NavigationCellAddress("source", default);
        var targetAddress = new NavigationCellAddress("target", default);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(1);
        CountCrossMapTargets(context, targetAddress, "source").Should().Be(1,
            "the two incident filtered scans must converge on one durable pair");
    }

    [Fact]
    public void MixedMappedAndUnmappedGridLifecycleBatches_ShouldRefreshOnlyTheMappedConfiguration()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateTinyBudgetSettings());
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration mappedConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        GridConfiguration unmappedConfiguration = CreateConfiguration(
            new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero),
            new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Dense);
        mappedConfiguration.TryNormalize(out NormalizedGridConfiguration mapped).Should().BeTrue();
        NavigationMapCommitOperation dormant =
            AdmitMap(context, "mapped", mapped, new[] { default(VoxelIndex) }, 1);
        SimulateUntilTerminal(context, dormant.Receipt);
        dormant.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        context.Pathing.TryGetNavigationGraphCellState(
                "mapped",
                default,
                out NavigationGraphCellState dormantState)
            .Should().BeTrue();
        dormantState.IsMaterialized.Should().BeFalse();
        long dormantVersion;
        using (NavigationWorldGraphLease dormantGraph = context.Pathing.TryAcquireNavigationGraph()!)
            dormantVersion = dormantGraph.Graph.GraphVersion;

        context.World.TryAddGrid(mappedConfiguration, out ushort mappedGridIndex).Should().BeTrue();
        context.World.TryAddGrid(unmappedConfiguration, out ushort unmappedGridIndex).Should().BeTrue();
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            if (context.Pathing.RetainedCompositionWorkCount == 0
                && context.Pathing.TryGetNavigationGraphCellState(
                    "mapped",
                    default,
                    out NavigationGraphCellState candidate)
                && candidate.IsMaterialized)
            {
                break;
            }
        }

        context.Pathing.TryGetNavigationGraphCellState(
                "mapped",
                default,
                out NavigationGraphCellState materialized)
            .Should().BeTrue();
        materialized.IsMaterialized.Should().BeTrue(
            "the mapped GridAdded event must refresh its dormant navigation cell");
        long materializedVersion;
        using (NavigationWorldGraphLease materializedGraph =
            context.Pathing.TryAcquireNavigationGraph()!)
        {
            materializedGraph.Graph.AutomaticSeams.PairCount.Should().Be(0,
                "the unrelated unmapped grid cannot contribute seam geometry");
            materializedVersion = materializedGraph.Graph.GraphVersion;
        }
        materializedVersion.Should().BeGreaterThan(dormantVersion);

        context.World.TryRemoveGrid(mappedGridIndex).Should().BeTrue();
        context.World.TryRemoveGrid(unmappedGridIndex).Should().BeTrue();
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            if (context.Pathing.RetainedCompositionWorkCount == 0
                && context.Pathing.TryGetNavigationGraphCellState(
                    "mapped",
                    default,
                    out NavigationGraphCellState candidate)
                && !candidate.IsMaterialized)
            {
                break;
            }
        }

        context.Pathing.TryGetNavigationGraphCellState(
                "mapped",
                default,
                out NavigationGraphCellState removed)
            .Should().BeTrue();
        removed.IsMaterialized.Should().BeFalse(
            "the mapped GridRemoved event must retire its physical generation");
        context.Pathing.RetainedCompositionWorkCount.Should().Be(0);
        using NavigationWorldGraphLease removedGraph = context.Pathing.TryAcquireNavigationGraph()!;
        removedGraph.Graph.GraphVersion.Should().BeGreaterThan(materializedVersion);
        removedGraph.Graph.AutomaticSeams.PairCount.Should().Be(0);
    }

    [Fact]
    public void GridRemoveAndRespawn_ShouldRemoveThenRecompileIncidentSeamGeometry()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Dense);
        context.World.TryAddGrid(sourceConfiguration, out _).Should().BeTrue();
        context.World.TryAddGrid(targetConfiguration, out ushort targetGridIndex).Should().BeTrue();
        sourceConfiguration.TryNormalize(out NormalizedGridConfiguration source).Should().BeTrue();
        targetConfiguration.TryNormalize(out NormalizedGridConfiguration target).Should().BeTrue();
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);
        var sourceAddress = new NavigationCellAddress("source", default);

        context.World.TryRemoveGrid(targetGridIndex).Should().BeTrue();
        SimulateUntilCrossMapCount(context, sourceAddress, "target", 0);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(0);

        context.World.TryAddGrid(targetConfiguration, out _).Should().BeTrue();
        bool observedRespawnProbe = false;
        for (int frame = 0;
            frame < 512 && CountCrossMapTargets(context, sourceAddress, "target") == 0;
            frame++)
        {
            context.Simulate();
            observedRespawnProbe |=
                context.Pathing.NavigationMaintenanceMeter.SeamCandidateProbes > 0;
        }
        observedRespawnProbe.Should().BeTrue(
            "a respawned grid generation requires a fresh filtered geometry query");
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(1);
    }

    [Fact]
    public void GridRemovalLifecycle_ShouldStayAllClosedUntilTinyBudgetPublication()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateTinyBudgetSettings());
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        GridConfiguration targetConfiguration = CreateConfiguration(
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Dense);
        GridConfiguration unrelatedConfiguration = CreateConfiguration(
            new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero),
            new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        context.World.TryAddGrid(targetConfiguration, out ushort targetGridIndex).Should().BeTrue();
        targetConfiguration.TryNormalize(out NormalizedGridConfiguration target).Should().BeTrue();
        NormalizedGridConfiguration unrelated = AddDenseGrid(context, unrelatedConfiguration);
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        AdmitMap(context, "unrelated", unrelated, new[] { default(VoxelIndex) }, 2);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 3);
        SimulateUntilTerminal(context, targetOperation.Receipt);

        context.World.TryRemoveGrid(targetGridIndex).Should().BeTrue();
        context.Simulate();

        context.Pathing.RetainedCompositionWorkCount.Should().Be(1);
        using (NavigationWorldGraphLease pending = context.Pathing.TryAcquireNavigationGraph()!)
        {
            pending.Graph.HasClosedStructuralScope.Should().BeTrue();
            pending.Graph.AreAllStructuralComponentsClosed.Should().BeTrue(
                "unknown lifecycle scope must fail closed before bounded incidence finishes");
            pending.Graph.AutomaticSeams.PairCount.Should().Be(1,
                "the old pair remains private to the closed published source until atomic replacement");
            NavigationGraphDiagnosticsSnapshot diagnostics =
                context.Pathing.GetNavigationGraphDiagnostics();
            diagnostics.ActiveSnapshotBytes.Should().BeGreaterThan(
                pending.Graph.RetainedBytes,
                "the retained lifecycle owns bounded work in addition to its closed graph root");
            diagnostics.PersistentGraphPageCount.Should().BeGreaterThan(
                pending.Graph.PersistentPageCount,
                "every retained lifecycle page must participate in the configured page ceiling");
        }

        for (int frame = 0;
            frame < 512 && context.Pathing.RetainedCompositionWorkCount != 0;
            frame++)
        {
            context.Simulate();
        }

        context.Pathing.RetainedCompositionWorkCount.Should().Be(0);
        using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
        published.Graph.HasClosedStructuralScope.Should().BeFalse();
        published.Graph.AutomaticSeams.PairCount.Should().Be(0);
        published.Graph.AreAllStructuralComponentsClosed.Should().BeFalse();
    }

    [Fact]
    public void LifecycleWithoutStructuralLinkChange_ShouldAdvanceGraphVersion()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateTinyBudgetSettings());
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration configuration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        context.World.TryAddGrid(configuration, out ushort gridIndex).Should().BeTrue();
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMapCommitOperation operation =
            AdmitMap(context, "only", binding, new[] { default(VoxelIndex) }, 1);
        SimulateUntilTerminal(context, operation.Receipt);
        long priorVersion;
        using (NavigationWorldGraphLease prior = context.Pathing.TryAcquireNavigationGraph()!)
            priorVersion = prior.Graph.GraphVersion;

        context.World.TryRemoveGrid(gridIndex).Should().BeTrue();
        context.Simulate();
        for (int frame = 0;
            frame < 512 && context.Pathing.RetainedCompositionWorkCount != 0;
            frame++)
        {
            context.Simulate();
        }

        using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
        published.Graph.AutomaticSeams.PairCount.Should().Be(0);
        published.Graph.GraphVersion.Should().BeGreaterThan(priorVersion,
            "lifecycle publication advances dependency time even without component recompute");
    }

    [Fact]
    public void WorldResetWithMappedZeroPairGraph_ShouldAdvanceGraphVersion()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateTinyBudgetSettings());
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration configuration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration binding = AddDenseGrid(context, configuration);
        NavigationMapCommitOperation operation =
            AdmitMap(context, "only", binding, new[] { default(VoxelIndex) }, 1);
        SimulateUntilTerminal(context, operation.Receipt);
        long priorVersion;
        using (NavigationWorldGraphLease prior = context.Pathing.TryAcquireNavigationGraph()!)
        {
            prior.Graph.AutomaticSeams.PairCount.Should().Be(0);
            priorVersion = prior.Graph.GraphVersion;
        }

        context.World.Reset();
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            if (context.Pathing.RetainedCompositionWorkCount != 0)
                continue;
            NavigationWorldGraphLease? probe = context.Pathing.TryAcquireNavigationGraph();
            if (probe == null)
                continue;
            bool complete = !probe.Graph.HasClosedStructuralScope
                && probe.Graph.GraphVersion > priorVersion;
            probe.Dispose();
            if (complete)
                break;
        }

        using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
        published.Graph.HasClosedStructuralScope.Should().BeFalse();
        published.Graph.GraphVersion.Should().BeGreaterThan(priorVersion);
    }

    [Fact]
    public void RespawnLifecycle_ShouldRequeueWholePrefixWhenCompletedProbeBecomesStale()
    {
        const int CandidateProbeBudget = 64;
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateSeamBudgetSettings(
                maxSeamCandidateProbes: CandidateProbeBudget,
                maxExplicitEdges: 16,
                maxDependencyEntries: 3));
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        GridConfiguration targetConfiguration = CreateConfiguration(
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Sparse);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddSparseGrid(
            context,
            targetConfiguration,
            new[] { default(VoxelIndex) },
            out VoxelGrid initialTarget);
        ushort targetGridIndex = initialTarget.GridIndex;
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);
        context.World.TryRemoveGrid(targetGridIndex).Should().BeTrue();
        for (int frame = 0;
            frame < 512 && context.Pathing.RetainedCompositionWorkCount != 0;
            frame++)
        {
            context.Simulate();
        }
        context.World.TryAddGrid(
                targetConfiguration,
                new[] { default(VoxelIndex) },
                out ushort respawnedIndex)
            .Should().BeTrue();
        context.World.TryGetGrid(respawnedIndex, out VoxelGrid? respawned).Should().BeTrue();

        bool invalidatedCompletedProbe = false;
        bool observedRestartedProbe = false;
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            MaintenanceWorkMeter meter = context.Pathing.NavigationMaintenanceMeter;
            if (!invalidatedCompletedProbe
                && context.Pathing.RetainedCompositionWorkCount != 0
                && meter.SeamCandidateProbes > 0
                && meter.ExplicitEdges >= 2)
            {
                invalidatedCompletedProbe = true;
                respawned!.TryRemoveVoxel(default).Should().BeTrue();
                continue;
            }
            if (invalidatedCompletedProbe && meter.SeamCandidateProbes > 0)
                observedRestartedProbe = true;
            if (invalidatedCompletedProbe
                && observedRestartedProbe
                && context.Pathing.RetainedCompositionWorkCount == 0)
            {
                break;
            }
        }

        GC.KeepAlive(initialTarget);
        invalidatedCompletedProbe.Should().BeTrue();
        observedRestartedProbe.Should().BeTrue(
            "stale work must requeue its GridAdded prefix and restart with later ingress");
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        lease.Graph.HasClosedStructuralScope.Should().BeFalse();
        lease.Graph.AutomaticSeams.PairCount.Should().Be(1,
            "the restarted discovery retains dormant geometry for a physically absent sparse cell");
        CountCrossMapTargets(
                context,
                new NavigationCellAddress("source", default),
                "target")
            .Should().Be(0);
    }

    [Fact]
    public void BlockedLifecycle_ShouldPreservePrefixUntilOverflowRestartsFullRebuild()
    {
        TrailblazerWorldContextSettings budgeted = CreateSeamBudgetSettings(
            maxSeamCandidateProbes: 64,
            maxExplicitEdges: 16,
            maxDependencyEntries: 3);
        var settings = new TrailblazerWorldContextSettings(
            budgeted.OperationLimits,
            budgeted.MaintenanceBudget,
            budgeted.GuideSampleBudget,
            budgeted.MovementGroupPadding,
            maxIngressEntries: 1,
            budgeted.MaxIngressBytes,
            budgeted.MaxActiveSnapshots,
            budgeted.MaxActiveSnapshotBytes,
            maxRetiredSnapshots: 0,
            budgeted.MaxRetiredSnapshotBytes,
            budgeted.MaxPersistentGraphPages,
            budgeted.MaxDynamicCellSlotsPerMap,
            budgeted.MaxDynamicCellSlots,
            budgeted.NavigationAreaCount,
            budgeted.MaxAreaPolicies,
            budgeted.MaxAreaRulesPerPolicy,
            budgeted.MaxAreaRules,
            budgeted.MaxConcurrentSnapshotLeases,
            budgeted.QueryLimits);
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: settings);
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        GridConfiguration targetConfiguration = CreateConfiguration(
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Sparse);
        context.World.TryAddGrid(sourceConfiguration, out ushort sourceGridIndex).Should().BeTrue();
        context.World.TryGetGrid(sourceGridIndex, out VoxelGrid? sourceGrid).Should().BeTrue();
        sourceConfiguration.TryNormalize(out NormalizedGridConfiguration source).Should().BeTrue();
        NormalizedGridConfiguration target = AddSparseGrid(
            context,
            targetConfiguration,
            new[] { default(VoxelIndex) },
            out VoxelGrid initialTarget);
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);

        context.World.TryRemoveGrid(initialTarget.GridIndex).Should().BeTrue();
        context.Simulate();
        for (int frame = 0;
            frame < 512 && context.Pathing.RetainedCompositionWorkCount != 0;
            frame++)
        {
            context.Simulate();
        }
        context.Pathing.RetainedCompositionWorkCount.Should().Be(0);
        using (NavigationWorldGraphLease removed = context.Pathing.TryAcquireNavigationGraph()!)
            removed.Graph.AutomaticSeams.PairCount.Should().Be(0);
        context.World.TryAddGrid(
                targetConfiguration,
                new[] { default(VoxelIndex) },
                out ushort respawnedIndex)
            .Should().BeTrue();
        context.World.TryGetGrid(respawnedIndex, out VoxelGrid? respawned).Should().BeTrue();

        NavigationWorldGraphLease? blockedLease = null;
        for (int frame = 0; frame < 512 && blockedLease == null; frame++)
        {
            context.Simulate();
            MaintenanceWorkMeter meter = context.Pathing.NavigationMaintenanceMeter;
            if (context.Pathing.RetainedCompositionWorkCount != 0
                && meter.SeamCandidateProbes > 0
                && meter.ExplicitEdges >= 2)
            {
                blockedLease = context.Pathing.TryAcquireNavigationGraph();
            }
        }

        blockedLease.Should().NotBeNull();
        blockedLease!.Graph.HasClosedStructuralScope.Should().BeTrue();
        respawned!.TryRemoveVoxel(default).Should().BeTrue();
        context.Simulate();
        VoxelGrid activeSourceGrid = sourceGrid!;
        activeSourceGrid.TryGetVoxel(default(VoxelIndex), out Voxel? sourceVoxel).Should().BeTrue();
        activeSourceGrid.TryAddObstacle(sourceVoxel!, context.World.AllocateObstacleToken()).Should().BeTrue();
        context.Simulate();
        context.Pathing.RetainedCompositionWorkCount.Should().Be(1,
            "publication pressure may not discard or overwrite retained lifecycle work");
        context.Pathing.RetainedOperationWorkCount.Should().Be(0);
        NavigationGraphDiagnosticsSnapshot retained =
            context.Pathing.GetNavigationGraphDiagnostics();
        retained.GraphVersion.Should().Be(blockedLease.Graph.GraphVersion,
            "the checked-out current generation is the lifecycle's published safety owner");
        long lifecycleBytes = checked(
            retained.ActiveSnapshotBytes
            - blockedLease.Graph.RetainedBytes
            - retained.BaselineRebuildBytes
            - retained.PendingAreaPolicyBytes);
        int lifecyclePages = checked(
            retained.PersistentGraphPageCount
            - blockedLease.Graph.PersistentPageCount
            - retained.BaselineRebuildPageCount
            - retained.PendingAreaPolicyCount);
        lifecycleBytes.Should().BeGreaterThanOrEqualTo(
            NavigationAutomaticSeamLifecycleWork.BaseRetainedBytes
            + NavigationAutomaticSeamRefreshWork.FixedRetainedBytes,
            "the diagnostic total must charge the retained lifecycle and its refresh owner");
        lifecyclePages.Should().BeGreaterThanOrEqualTo(5,
            "the lifecycle, refresh work, two cursors, and contact array remain retained");
        blockedLease.Dispose();

        bool observedRestartedProbe = false;
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            observedRestartedProbe |=
                context.Pathing.NavigationMaintenanceMeter.SeamCandidateProbes > 0;
            if (context.Pathing.RetainedCompositionWorkCount != 0)
                continue;
            NavigationWorldGraphLease? probe = context.Pathing.TryAcquireNavigationGraph();
            if (probe == null)
                continue;
            bool complete = !probe.Graph.HasClosedStructuralScope
                && probe.Graph.AutomaticSeams.PairCount == 1;
            probe.Dispose();
            if (complete)
                break;
        }

        observedRestartedProbe.Should().BeTrue();
        using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
        published.Graph.HasClosedStructuralScope.Should().BeFalse();
        published.Graph.AutomaticSeams.PairCount.Should().Be(1,
            "the retained GridAdded prefix must arm a full rebuild after ingress overflow");
        GetCrossMapTargets(
                published.Graph,
                new NavigationCellAddress("source", default),
                "target")
            .Should().BeEmpty(
                "the rebuilt seam stays dormant while the respawned sparse cell is absent");
    }

    [Fact]
    public void GridLifecycleDrainedUnderSnapshotPressure_ShouldRebuildSeamsAfterLeaseRelease()
    {
        TrailblazerWorldContextSettings defaults = TrailblazerWorldContextSettings.Default;
        var settings = new TrailblazerWorldContextSettings(
            defaults.OperationLimits,
            defaults.MaintenanceBudget,
            defaults.GuideSampleBudget,
            defaults.MovementGroupPadding,
            defaults.MaxIngressEntries,
            defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots,
            defaults.MaxActiveSnapshotBytes,
            maxRetiredSnapshots: 0,
            maxRetiredSnapshotBytes: 1_000_000,
            defaults.MaxPersistentGraphPages,
            defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots,
            navigationAreaCount: 1,
            maxAreaPolicies: 1,
            maxAreaRulesPerPolicy: 1,
            maxAreaRules: 1,
            defaults.MaxConcurrentSnapshotLeases,
            defaults.QueryLimits);
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(settings: settings);
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        GridConfiguration targetConfiguration = CreateConfiguration(
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Dense);
        context.World.TryAddGrid(sourceConfiguration, out _).Should().BeTrue();
        context.World.TryAddGrid(targetConfiguration, out ushort targetGridIndex).Should().BeTrue();
        sourceConfiguration.TryNormalize(out NormalizedGridConfiguration source).Should().BeTrue();
        targetConfiguration.TryNormalize(out NormalizedGridConfiguration target).Should().BeTrue();
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);

        NavigationWorldGraphLease pressureLease = context.Pathing.TryAcquireNavigationGraph()!;
        context.World.TryRemoveGrid(targetGridIndex).Should().BeTrue();
        context.Simulate();
        context.Pathing.TryAcquireNavigationGraph().Should().BeNull(
            "the leased current generation must force the lifecycle event through the pressure drain");
        pressureLease.Dispose();
        for (int frame = 0; frame < 512; frame++)
        {
            context.Simulate();
            if (context.Pathing.RetainedCompositionWorkCount == 0
                && context.Pathing.TryAcquireNavigationGraph() is NavigationWorldGraphLease probe)
            {
                probe.Dispose();
                break;
            }
        }

        using NavigationWorldGraphLease recovered = context.Pathing.TryAcquireNavigationGraph()!;
        recovered.Graph.HasClosedStructuralScope.Should().BeFalse();
        recovered.Graph.AutomaticSeams.PairCount.Should().Be(0,
            "pressure-drained GridRemoved must trigger a final-world seam rebuild, not only a physical resnapshot");
    }

    [Fact]
    public void GridRemovalDuringRetainedComposition_ShouldStayAllClosedUntilFullRebuild()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateTinyBudgetSettings());
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        GridConfiguration targetConfiguration = CreateConfiguration(
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Dense);
        GridConfiguration unrelatedConfiguration = CreateConfiguration(
            new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero),
            new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        context.World.TryAddGrid(targetConfiguration, out ushort targetGridIndex).Should().BeTrue();
        targetConfiguration.TryNormalize(out NormalizedGridConfiguration target).Should().BeTrue();
        NormalizedGridConfiguration unrelated = AddDenseGrid(context, unrelatedConfiguration);
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);

        NavigationMapCommitOperation unrelatedOperation =
            AdmitMap(context, "unrelated", unrelated, new[] { default(VoxelIndex) }, 3);
        context.Simulate();
        unrelatedOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Pending);
        context.Pathing.RetainedCompositionWorkCount.Should().BeGreaterThan(0);

        context.World.TryRemoveGrid(targetGridIndex).Should().BeTrue();
        context.Simulate();
        context.Pathing.NavigationMaintenanceMeter.ConsumedEnvelopes.Should().BeGreaterThan(0,
            "the retained composition path must consume the generation event under test");
        using (NavigationWorldGraphLease pending = context.Pathing.TryAcquireNavigationGraph()!)
        {
            pending.Graph.HasClosedStructuralScope.Should().BeTrue();
            pending.Graph.AreAllStructuralComponentsClosed.Should().BeTrue(
                "a consumed generation event must widen retained operation safety to all-close");
        }

        for (int frame = 0; frame < 1024; frame++)
        {
            context.Simulate();
            if (unrelatedOperation.Receipt.Status == NavigationOperationStatus.Pending
                || context.Pathing.RetainedCompositionWorkCount != 0)
            {
                continue;
            }
            NavigationWorldGraphLease? probe = context.Pathing.TryAcquireNavigationGraph();
            if (probe == null)
                continue;
            bool complete = !probe.Graph.HasClosedStructuralScope
                && probe.Graph.AutomaticSeams.PairCount == 0;
            probe.Dispose();
            if (complete)
                break;
        }

        unrelatedOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        context.Pathing.RetainedCompositionWorkCount.Should().Be(0);
        using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
        published.Graph.HasClosedStructuralScope.Should().BeFalse();
        published.Graph.AutomaticSeams.PairCount.Should().Be(0,
            "the post-operation idle lifecycle must remove the consumed GridRemoved seam");
    }

    [Fact]
    public void SeamEvaluation_ShouldApplyExactPortalCapacityInclusively()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(
            (Fixed64)2,
            (Fixed64)2,
            (Fixed64)2);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d((Fixed64)2, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration sourceBinding = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration targetBinding = AddDenseGrid(context, targetConfiguration);
        GridCellGeometry.TryCreateNavigationPortal(
                GetPrism(sourceBinding, default),
                GetPrism(targetBinding, default),
                out GridNavigationPortal expectedPortal)
            .Should().BeTrue();
        AdmitMap(context, "source", sourceBinding, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", targetBinding, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, targetOperation.Receipt);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        var sourceAddress = new NavigationCellAddress("source", default);
        lease.Graph.SurfaceComponents.TryGet(
                sourceAddress,
                TraversalMedium.Solid,
                out NavigationSurfaceComponent sourceComponent)
            .Should().BeTrue();
        sourceComponent.AllSurfaceEdgesEuclideanCertified.Should().BeTrue();
        NavigationGraphEdge edge = FindCrossMapEdge(lease.Graph, sourceAddress, "target");
        lease.Graph.TryGetNodeRef(sourceAddress, out NavigationNodeRef sourceNode).Should().BeTrue();
        var policy = new NavigationAreaPolicy(
            new NavigationAreaPolicyKey("seam", 1),
            new[] { new NavigationAreaRule(isAllowed: true, additionalEnterCost: Fixed64.Zero) });

        CreateEvaluator(
                lease.Graph,
                expectedPortal.MaximumHorizontalRadius,
                expectedPortal.MaximumBodyHeight,
                policy)
            .EvaluateEdge(sourceNode, edge, out _)
            .Should().Be(TraversalEvaluationStatus.Passable);
        CreateEvaluator(
                lease.Graph,
                expectedPortal.MaximumHorizontalRadius + Fixed64.MinIncrement,
                expectedPortal.MaximumBodyHeight,
                policy)
            .EvaluateEdge(sourceNode, edge, out _)
            .Should().Be(TraversalEvaluationStatus.Impassable);
    }

    [Fact]
    public void HorizontalSeamReverseEvaluation_ShouldSwapCanonicalPortalFeet()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(
            (Fixed64)2,
            (Fixed64)2,
            (Fixed64)2);
        GridConfiguration lowerConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var upperCenter = new Vector3d(Fixed64.Zero, (Fixed64)2, Fixed64.Zero);
        GridConfiguration upperConfiguration = CreateConfiguration(
            upperCenter,
            upperCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration lower = AddDenseGrid(context, lowerConfiguration);
        NormalizedGridConfiguration upper = AddDenseGrid(context, upperConfiguration);
        GridCellGeometry.TryCreateNavigationPortal(
                GetPrism(lower, default),
                GetPrism(upper, default),
                out GridNavigationPortal portal)
            .Should().BeTrue();
        portal.TryResolveProfile(
                Fixed64.Zero,
                Fixed64.One,
                out Vector3d lowerPortalFoot,
                out Vector3d upperPortalFoot)
            .Should().BeTrue();
        lowerPortalFoot.Y.Should().Be(Fixed64.Zero);
        upperPortalFoot.Y.Should().Be(Fixed64.One);
        AdmitMap(context, "lower", lower, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation upperOperation =
            AdmitMap(context, "upper", upper, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, upperOperation.Receipt);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        lease.Graph.SurfaceComponents.TryGet(
                new NavigationCellAddress("lower", default),
                TraversalMedium.Solid,
                out NavigationSurfaceComponent lowerComponent)
            .Should().BeTrue();
        lowerComponent.AllSurfaceEdgesEuclideanCertified.Should().BeFalse(
                "horizontal seam evaluation omits the portal-foot vertical span");
        var lowerAddress = new NavigationCellAddress("lower", default);
        var upperAddress = new NavigationCellAddress("upper", default);
        NavigationGraphEdge up = FindCrossMapEdge(lease.Graph, lowerAddress, "upper");
        NavigationGraphEdge down = FindCrossMapEdge(lease.Graph, upperAddress, "lower");
        lease.Graph.TryGetNodeRef(lowerAddress, out NavigationNodeRef lowerNode).Should().BeTrue();
        lease.Graph.TryGetNodeRef(upperAddress, out NavigationNodeRef upperNode).Should().BeTrue();
        var policy = new NavigationAreaPolicy(
            new NavigationAreaPolicyKey("seam-reverse", 1),
            new[] { new NavigationAreaRule(isAllowed: true, additionalEnterCost: Fixed64.Zero) });
        var evaluator = new TraversalEvaluator(
            lease.Graph,
            new NavigationAgentProfile(
                new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
                maxStepUp: (Fixed64)2,
                maxDropDown: (Fixed64)2,
                allowedMedia: TraversalMedia.Solid,
                capabilities: TraversalCapability.None),
            policy,
            TraversalMedium.Solid);

        evaluator.EvaluateEdge(lowerNode, up, out TraversalEdgeEvidence upEvidence)
            .Should().Be(TraversalEvaluationStatus.Passable);
        evaluator.EvaluateEdge(upperNode, down, out TraversalEdgeEvidence downEvidence)
            .Should().Be(TraversalEvaluationStatus.Passable);
        upEvidence.Cost.Should().Be(Fixed64.One);
        downEvidence.Cost.Should().Be(upEvidence.Cost,
            "reverse traversal must swap the one canonical portal's resolved feet");
    }

    [Fact]
    public void ActiveSeamGeometryReplacement_ShouldRebuildCertificationWithoutCountChange()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(
            (Fixed64)2,
            (Fixed64)2,
            (Fixed64)2);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var rightCenter = new Vector3d((Fixed64)2, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration rightConfiguration = CreateConfiguration(
            rightCenter,
            rightCenter,
            metrics,
            GridStorageKind.Dense);
        var upperCenter = new Vector3d(Fixed64.Zero, (Fixed64)2, Fixed64.Zero);
        GridConfiguration upperConfiguration = CreateConfiguration(
            upperCenter,
            upperCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration right = AddDenseGrid(context, rightConfiguration);
        NormalizedGridConfiguration upper = AddDenseGrid(context, upperConfiguration);
        AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation install =
            AdmitMap(context, "target", right, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, install.Receipt);
        using (NavigationWorldGraphLease vertical = context.Pathing.TryAcquireNavigationGraph()!)
        {
            vertical.Graph.AutomaticSeams.PairCount.Should().Be(1);
            vertical.Graph.SurfaceComponents.TryGet(
                    new NavigationCellAddress("source", default),
                    TraversalMedium.Solid,
                    out NavigationSurfaceComponent component)
                .Should().BeTrue();
            component.AllSurfaceEdgesEuclideanCertified.Should().BeTrue();
        }

        NavigationMap replacementMap = new NavigationMapBuilder("target", upper)
            .AddCell(default, SeamCell)
            .Build();
        var replace = new NavigationMapCommitOperation(
            new PreparedNavigationMap(replacementMap, bakeVersion: 2),
            OverlayReplacementPolicy.Clear,
            operationSequence: 3,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(replace).Should().BeTrue();
        SimulateUntilTerminal(context, replace.Receipt);
        replace.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);

        using NavigationWorldGraphLease horizontal = context.Pathing.TryAcquireNavigationGraph()!;
        horizontal.Graph.TryGetMap("target", out NavigationMapInstance? targetInstance)
            .Should().BeTrue();
        targetInstance!.Map.GridBinding.Key.Should().Be(upper.Key);
        horizontal.Graph.AutomaticSeams.PairCount.Should().Be(1,
            "the durable endpoint pair remains active across the geometry-only replacement");
        horizontal.Graph.AutomaticSeams.TryGetPair(
                new NavigationCellAddress("source", default),
                new NavigationCellAddress("target", default),
                out NavigationAutomaticSeamPair horizontalPair)
            .Should().BeTrue();
        horizontalPair.Portal.FaceKind.Should().Be(VoxelContactFaceKind.Horizontal);
        NavigationPagedSequence<NavigationStructuralLink>.Enumerator links =
            horizontal.Graph.AutomaticSeams.GetStructuralLinks("source").GetEnumerator();
        links.MoveNext().Should().BeTrue();
        links.Current.UncertifiedCount.Should().Be(1);
        horizontal.Graph.SurfaceComponents.TryGet(
                new NavigationCellAddress("source", default),
                TraversalMedium.Solid,
                out NavigationSurfaceComponent horizontalComponent)
            .Should().BeTrue();
        horizontalComponent.AllSurfaceEdgesEuclideanCertified.Should().BeFalse();
    }

    [Fact]
    public void SurfaceEnumeration_ShouldThreeWayMergeExplicitSeamAndNativeByDurableEndpoint()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        var explicitCenter = new Vector3d((Fixed64)(-1), Fixed64.Zero, Fixed64.Zero);
        GridConfiguration explicitConfiguration = CreateConfiguration(
            explicitCenter,
            explicitCenter,
            metrics,
            GridStorageKind.Dense);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            new Vector3d(Fixed64.Zero, Fixed64.Zero, Fixed64.One),
            metrics,
            GridStorageKind.Dense);
        var seamCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration seamConfiguration = CreateConfiguration(
            seamCenter,
            seamCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration explicitBinding = AddDenseGrid(context, explicitConfiguration);
        NormalizedGridConfiguration sourceBinding = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration seamBinding = AddDenseGrid(context, seamConfiguration);
        VoxelIndex sourceIndex = default;
        VoxelIndex nativeIndex = new(0, 0, 1);
        var explicitAddress = new NavigationCellAddress("a-explicit", default);
        var seamAddress = new NavigationCellAddress("b-seam", default);
        var nativeAddress = new NavigationCellAddress("z-source", nativeIndex);
        GridCellPrism sourcePrism = GetPrism(sourceBinding, sourceIndex);
        GridCellPrism explicitPrism = GetPrism(explicitBinding, default);
        var connection = new NavigationConnection(
            "authored",
            sourceIndex,
            explicitAddress,
            new Vector3d(sourcePrism.Center.X, sourcePrism.VerticalMin, sourcePrism.Center.Z),
            new Vector3d(explicitPrism.Center.X, explicitPrism.VerticalMin, explicitPrism.Center.Z),
            Fixed64.Zero,
            Fixed64.One);
        NavigationMapCommitOperation explicitOperation = AdmitMap(
            context,
            new NavigationMapBuilder("a-explicit", explicitBinding)
                .AddCell(default, SeamCell)
                .Build(),
            1);
        NavigationMapCommitOperation sourceOperation = AdmitMap(
            context,
            new NavigationMapBuilder("z-source", sourceBinding)
                .AddCell(sourceIndex, SeamCell)
                .AddCell(nativeIndex, SeamCell)
                .AddConnection(connection)
                .Build(),
            2);
        NavigationMapCommitOperation seamOperation = AdmitMap(
            context,
            new NavigationMapBuilder("b-seam", seamBinding)
                .AddCell(default, SeamCell)
                .Build(),
            3);
        SimulateUntilTerminal(context, seamOperation.Receipt);
        explicitOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        sourceOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        seamOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        lease.Graph.TryGetNodeRef(
                new NavigationCellAddress("z-source", sourceIndex),
                out NavigationNodeRef sourceNode)
            .Should().BeTrue();
        var endpoints = new List<NavigationCellAddress>();
        var kinds = new List<NavigationGraphEdgeKind>();
        NavigationSurfaceEdgeEnumerator edges = lease.Graph.EnumerateSurfaceEdges(sourceNode);
        while (edges.MoveNext())
        {
            lease.Graph.TryGetNodeAddress(edges.Current.Target, out NavigationCellAddress endpoint)
                .Should().BeTrue();
            endpoints.Add(endpoint);
            kinds.Add(edges.Current.Kind);
        }

        endpoints.Should().Equal(explicitAddress, explicitAddress, seamAddress, nativeAddress);
        kinds.Should().HaveCount(4);
        kinds[0].Should().Be(NavigationGraphEdgeKind.Explicit);
        ((byte)kinds[1]).Should().Be(2, "automatic seams own the third canonical edge kind");
        ((byte)kinds[2]).Should().Be(2);
        kinds[3].Should().Be(NavigationGraphEdgeKind.Native);
    }

    [Fact]
    public void UnrelatedGridSlotOrder_ShouldNotChangeSeamOrderOrCompletionFrame()
    {
        (int firstFrames, List<NavigationCellAddress> firstEdges) =
            RunUnrelatedGridOrderingScenario(addUnrelatedFirst: true);
        (int lastFrames, List<NavigationCellAddress> lastEdges) =
            RunUnrelatedGridOrderingScenario(addUnrelatedFirst: false);

        firstEdges.Should().Equal(new NavigationCellAddress("target", default));
        lastEdges.Should().Equal(firstEdges);
        lastFrames.Should().Be(firstFrames,
            "filtered seam work cannot depend on unrelated GridForge slot order");
    }

    [Fact]
    public void TinyBudgetSeamComposition_ShouldCarryAndPublishAllRowsAtomically()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateTinyBudgetSettings());
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddDenseGrid(context, targetConfiguration);
        NavigationMapCommitOperation sourceOperation =
            AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        SimulateUntilTerminal(context, sourceOperation.Receipt);
        var targetOperation = AdmitMap(
            context,
            "target",
            target,
            new[] { default(VoxelIndex) },
            2);
        var sourceAddress = new NavigationCellAddress("source", default);
        var targetAddress = new NavigationCellAddress("target", default);
        bool observedCarryover = false;
        for (int frame = 0;
            frame < 512 && targetOperation.Receipt.Status == NavigationOperationStatus.Pending;
            frame++)
        {
            context.Simulate();
            context.Pathing.NavigationMaintenanceMeter.ExplicitEdges.Should().BeLessThanOrEqualTo(1);
            context.Pathing.NavigationMaintenanceMeter.DependencyEntries.Should().BeLessThanOrEqualTo(3);
            if (targetOperation.Receipt.Status != NavigationOperationStatus.Pending)
                break;
            observedCarryover = true;
            using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
            int forward = GetCrossMapTargets(lease.Graph, sourceAddress, "target").Count;
            int reverse = GetCrossMapTargets(lease.Graph, targetAddress, "source").Count;
            forward.Should().Be(reverse,
                "an unpublished cursor may not expose one directed seam row ahead of its pair");
            forward.Should().Be(0);
        }

        observedCarryover.Should().BeTrue();
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(1);
        CountCrossMapTargets(context, targetAddress, "source").Should().Be(1);
    }

    [Fact]
    public void CompletedSeamProbe_ShouldRestartWhenGridForgeChangesBeforePublication()
    {
        const int CandidateProbeBudget = 64;
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateSeamBudgetSettings(
                maxSeamCandidateProbes: CandidateProbeBudget,
                maxExplicitEdges: 16,
                maxDependencyEntries: 3));
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Sparse);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddSparseGrid(
            context,
            targetConfiguration,
            new[] { default(VoxelIndex) },
            out VoxelGrid targetGrid);
        NavigationMapCommitOperation sourceOperation =
            AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        SimulateUntilTerminal(context, sourceOperation.Receipt);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        bool observedCompletedUnpublishedProbe = false;
        for (int frame = 0;
            frame < 512 && targetOperation.Receipt.Status == NavigationOperationStatus.Pending;
            frame++)
        {
            context.Simulate();
            MaintenanceWorkMeter meter = context.Pathing.NavigationMaintenanceMeter;
            meter.SeamCandidateProbes.Should().BeLessThanOrEqualTo(CandidateProbeBudget);
            if (targetOperation.Receipt.Status == NavigationOperationStatus.Pending
                && meter.SeamCandidateProbes > 0
                && meter.ExplicitEdges >= 2)
            {
                observedCompletedUnpublishedProbe = true;
                targetGrid.TryRemoveVoxel(default).Should().BeTrue();
                break;
            }
        }

        observedCompletedUnpublishedProbe.Should().BeTrue(
            "the complete cursor must remain retained while bounded incidence work carries");
        SimulateUntilTerminal(context, targetOperation.Receipt);
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        var sourceAddress = new NavigationCellAddress("source", default);
        var targetAddress = new NavigationCellAddress("target", default);
        CountCrossMapTargets(context, sourceAddress, "target").Should().Be(0);
        CountCrossMapTargets(context, targetAddress, "source").Should().Be(0,
            "stale completed output must be discarded and restarted at candidate ordinal zero");
    }

    [Fact]
    public void StaleSeamBeforeAffectedClosure_ShouldRepublishAllClosedBeforeRestart()
    {
        int framesUntilAffectedClosure = 0;
        using (TrailblazerWorldContext probe = CreatePreAffectedClosureScenario(
            out NavigationMapCommitOperation probeOperation,
            out _))
        {
            for (int frame = 1;
                 frame <= 512 && probeOperation.Receipt.Status == NavigationOperationStatus.Pending;
                 frame++)
            {
                probe.Simulate();
                using NavigationWorldGraphLease published = probe.Pathing.TryAcquireNavigationGraph()!;
                if (published.Graph.HasClosedStructuralScope
                    && !published.Graph.AreAllStructuralComponentsClosed)
                {
                    framesUntilAffectedClosure = frame;
                    break;
                }
            }
        }

        framesUntilAffectedClosure.Should().BeGreaterThan(1,
            "the affected closure must publish on a deterministic later maintenance frame");
        using TrailblazerWorldContext context = CreatePreAffectedClosureScenario(
            out NavigationMapCommitOperation targetOperation,
            out VoxelGrid targetGrid);
        for (int frame = 1; frame < framesUntilAffectedClosure; frame++)
            context.Simulate();
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Pending);
        context.Pathing.RetainedCompositionWorkCount.Should().Be(1);
        long allClosedVersion;
        using (NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!)
        {
            published.Graph.AreAllStructuralComponentsClosed.Should().BeTrue(
                "the measured predecessor owns completed seam capture before affected closure publication");
            allClosedVersion = published.Graph.GraphVersion;
        }
        context.World.TryRemoveGrid(targetGrid.GridIndex).Should().BeTrue();

        bool observedAllCloseRepublication = false;
        for (int frame = 0; frame < 1024; frame++)
        {
            context.Simulate();
            using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
            observedAllCloseRepublication |= published.Graph.GraphVersion > allClosedVersion
                && published.Graph.AreAllStructuralComponentsClosed
                && targetOperation.Receipt.Status == NavigationOperationStatus.Pending
                && context.Pathing.RetainedCompositionWorkCount == 1;
            if (targetOperation.Receipt.Status != NavigationOperationStatus.Pending
                && context.Pathing.RetainedCompositionWorkCount == 0
                && !published.Graph.HasClosedStructuralScope)
            {
                break;
            }
        }

        observedAllCloseRepublication.Should().BeTrue(
            "stale affected-closure ownership must republish all closed before restarting the seam cursor");
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        CountCrossMapTargets(
            context,
            new NavigationCellAddress("source", new VoxelIndex(1, 0, 0)),
            "target").Should().Be(0);
    }

    [Fact]
    public void StaleSeamAfterAffectedClosure_ShouldRepublishAllClosedBeforeRestart()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateSeamBudgetSettings(
                maxSeamCandidateProbes: 64,
                maxExplicitEdges: 64,
                maxDependencyEntries: 64));
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Sparse);
        var targetCenter = new Vector3d((Fixed64)2, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Sparse);
        NormalizedGridConfiguration source = AddSparseGrid(
            context,
            sourceConfiguration,
            new[] { default(VoxelIndex), new VoxelIndex(1, 0, 0) },
            out VoxelGrid sourceGrid);
        NormalizedGridConfiguration target = AddSparseGrid(
            context,
            targetConfiguration,
            new[] { default(VoxelIndex) },
            out VoxelGrid targetGrid);
        NavigationMapCommitOperation sourceOperation = AdmitMap(
            context,
            "source",
            source,
            new[] { default(VoxelIndex), new VoxelIndex(1, 0, 0) },
            1);
        SimulateUntilTerminal(context, sourceOperation.Receipt);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(
                context,
                "target",
                target,
                new[] { default(VoxelIndex) },
                2);
        bool observedAffectedClosure = false;
        for (int frame = 0;
             frame < 512 && targetOperation.Receipt.Status == NavigationOperationStatus.Pending;
             frame++)
        {
            context.Simulate();
            using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
            if (!published.Graph.HasClosedStructuralScope
                || published.Graph.AreAllStructuralComponentsClosed)
            {
                continue;
            }
            observedAffectedClosure = true;
            targetGrid.TryRemoveVoxel(default).Should().BeTrue();
            sourceGrid.TryRemoveVoxel(default).Should().BeTrue();
            break;
        }

        observedAffectedClosure.Should().BeTrue(
            "the exact affected scope must publish before bounded component rebuilding finishes");
        bool observedAllCloseRepublish = false;
        for (int frame = 0; frame < 1024; frame++)
        {
            context.Simulate();
            using NavigationWorldGraphLease published = context.Pathing.TryAcquireNavigationGraph()!;
            observedAllCloseRepublish |= published.Graph.AreAllStructuralComponentsClosed
                && targetOperation.Receipt.Status == NavigationOperationStatus.Pending
                && context.Pathing.RetainedCompositionWorkCount == 1;
            if (targetOperation.Receipt.Status != NavigationOperationStatus.Pending
                && context.Pathing.RetainedCompositionWorkCount == 0
                && !published.Graph.HasClosedStructuralScope)
            {
                break;
            }
        }

        observedAllCloseRepublish.Should().BeTrue(
            "a stale seam after exact closure must widen safety before restarting composition; " +
            $"status={targetOperation.Receipt.Status}, composition={context.Pathing.RetainedCompositionWorkCount}, " +
            $"operation={context.Pathing.RetainedOperationWorkCount}");
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        CountCrossMapTargets(
            context,
            new NavigationCellAddress("source", new VoxelIndex(1, 0, 0)),
            "target").Should().Be(0);
    }

    [Theory]
    [InlineData("a-existing", "z-new", "a-existing", "z-new")]
    [InlineData("z-existing", "a-new", "a-new", "z-existing")]
    public void ExistingAndAddedSeamRows_ShouldMergeInCanonicalOrder(
        string existingMapId,
        string newMapId,
        string firstExpectedMapId,
        string secondExpectedMapId)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        NormalizedGridConfiguration source = AddDenseGrid(
            context,
            CreateConfiguration(
                Vector3d.Zero,
                Vector3d.Zero,
                metrics,
                GridStorageKind.Dense));
        NormalizedGridConfiguration existing = AddDenseGrid(
            context,
            CreateConfiguration(
                new Vector3d(-Fixed64.One, Fixed64.Zero, Fixed64.Zero),
                new Vector3d(-Fixed64.One, Fixed64.Zero, Fixed64.Zero),
                metrics,
                GridStorageKind.Dense));
        NormalizedGridConfiguration added = AddDenseGrid(
            context,
            CreateConfiguration(
                new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
                new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
                metrics,
                GridStorageKind.Dense));
        NavigationMapCommitOperation sourceOperation =
            AdmitMap(context, "m-source", source, new[] { default(VoxelIndex) }, 1);
        NavigationMapCommitOperation existingOperation =
            AdmitMap(context, existingMapId, existing, new[] { default(VoxelIndex) }, 2);
        SimulateUntilTerminal(context, existingOperation.Receipt);
        sourceOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        existingOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);

        NavigationMapCommitOperation addedOperation =
            AdmitMap(context, newMapId, added, new[] { default(VoxelIndex) }, 3);
        SimulateUntilTerminal(context, addedOperation.Receipt);

        addedOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        var sourceAddress = new NavigationCellAddress("m-source", default);
        lease.Graph.TryGetNodeRef(sourceAddress, out NavigationNodeRef sourceNode).Should().BeTrue();
        var targets = new List<NavigationCellAddress>();
        NavigationSurfaceEdgeEnumerator edges = lease.Graph.EnumerateSurfaceEdges(sourceNode);
        while (edges.MoveNext())
        {
            if (edges.Current.Kind != NavigationGraphEdgeKind.Seam)
                continue;
            lease.Graph.TryGetNodeAddress(
                    edges.Current.Target,
                    out NavigationCellAddress target)
                .Should().BeTrue();
            targets.Add(target);
        }
        targets.Should().Equal(
            new NavigationCellAddress(firstExpectedMapId, default),
            new NavigationCellAddress(secondExpectedMapId, default));
    }

    private static SeamScenario CreateOneToManyScenario(TrailblazerWorldContext context)
    {
        GridTopologyMetrics sourceMetrics = GridTopologyMetrics.Rectangular((Fixed64)2);
        GridTopologyMetrics targetMetrics = GridTopologyMetrics.Rectangular(
            (Fixed64)2,
            (Fixed64)2,
            Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            sourceMetrics,
            GridStorageKind.Dense);
        var targetMinimum = new Vector3d((Fixed64)2, Fixed64.Zero, -Fixed64.One);
        var targetMaximum = new Vector3d((Fixed64)2, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetMinimum,
            targetMaximum,
            targetMetrics,
            GridStorageKind.Dense);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddDenseGrid(context, targetConfiguration);
        var sourceAddress = new NavigationCellAddress("source", default);
        var firstTarget = new NavigationCellAddress("target", default);
        var secondTarget = new NavigationCellAddress("target", new VoxelIndex(0, 0, 1));
        GridCellGeometry.TryCreateNavigationPortal(
            GetPrism(source, sourceAddress.Index),
            GetPrism(target, firstTarget.Index),
            out _).Should().BeTrue();
        GridCellGeometry.TryCreateNavigationPortal(
            GetPrism(source, sourceAddress.Index),
            GetPrism(target, secondTarget.Index),
            out _).Should().BeTrue();
        AdmitMap(context, "source", source, new[] { sourceAddress.Index }, 1);
        NavigationMapCommitOperation targetOperation = AdmitMap(
            context,
            "target",
            target,
            new[] { firstTarget.Index, secondTarget.Index },
            2);
        SimulateUntilTerminal(context, targetOperation.Receipt);
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        return new SeamScenario(sourceAddress, firstTarget, secondTarget);
    }

    private static (int Frames, List<NavigationCellAddress> Edges)
        RunUnrelatedGridOrderingScenario(bool addUnrelatedFirst)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateSeamBudgetSettings(
                maxSeamCandidateProbes: 1,
                maxExplicitEdges: 2,
                maxDependencyEntries: 4));
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            Vector3d.Zero,
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Dense);
        var unrelatedCenter = new Vector3d((Fixed64)100, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration unrelatedConfiguration = CreateConfiguration(
            unrelatedCenter,
            unrelatedCenter,
            metrics,
            GridStorageKind.Dense);
        if (addUnrelatedFirst)
            AddDenseGrid(context, unrelatedConfiguration);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddDenseGrid(context, targetConfiguration);
        if (!addUnrelatedFirst)
            AddDenseGrid(context, unrelatedConfiguration);
        NavigationMapCommitOperation sourceOperation =
            AdmitMap(context, "source", source, new[] { default(VoxelIndex) }, 1);
        SimulateUntilTerminal(context, sourceOperation.Receipt);
        NavigationMapCommitOperation targetOperation =
            AdmitMap(context, "target", target, new[] { default(VoxelIndex) }, 2);
        int frames = 0;
        while (frames < 512 && targetOperation.Receipt.Status == NavigationOperationStatus.Pending)
        {
            context.Simulate();
            frames++;
        }
        targetOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        return (
            frames,
            GetCrossMapTargets(
                lease.Graph,
                new NavigationCellAddress("source", default),
                "target"));
    }

    private static GridConfiguration CreateConfiguration(
        Vector3d minimum,
        Vector3d maximum,
        GridTopologyMetrics metrics,
        GridStorageKind storage) => new(
            minimum,
            maximum,
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: metrics,
            layout: new GridLayout(storage));

    private static NormalizedGridConfiguration AddDenseGrid(
        TrailblazerWorldContext context,
        GridConfiguration configuration)
    {
        context.World.TryAddGrid(configuration, out _).Should().BeTrue();
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        return binding;
    }

    private static NormalizedGridConfiguration AddSparseGrid(
        TrailblazerWorldContext context,
        GridConfiguration configuration,
        VoxelIndex[] physical,
        out VoxelGrid grid)
    {
        context.World.TryAddGrid(configuration, physical, out ushort gridIndex).Should().BeTrue();
        context.World.TryGetGrid(gridIndex, out VoxelGrid? resolved).Should().BeTrue();
        grid = resolved!;
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        return binding;
    }

    private static NavigationMapCommitOperation AdmitMap(
        TrailblazerWorldContext context,
        string mapId,
        NormalizedGridConfiguration binding,
        VoxelIndex[] cells,
        long sequence)
    {
        var builder = new NavigationMapBuilder(mapId, binding);
        for (int i = 0; i < cells.Length; i++)
            builder.AddCell(cells[i], SeamCell);
        var operation = new NavigationMapCommitOperation(
            new PreparedNavigationMap(builder.Build(), bakeVersion: 1),
            OverlayReplacementPolicy.Clear,
            sequence,
            context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        return operation;
    }

    private static NavigationMapCommitOperation AdmitMap(
        TrailblazerWorldContext context,
        NavigationMap map,
        long sequence)
    {
        var operation = new NavigationMapCommitOperation(
            new PreparedNavigationMap(map, bakeVersion: 1),
            OverlayReplacementPolicy.Clear,
            sequence,
            context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        return operation;
    }

    private static NavigationOverlayCommitOperation AdmitCellOverlay(
        TrailblazerWorldContext context,
        string mapId,
        NavigationCellOverlayOperation cell,
        long sequence)
    {
        var operation = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[] { new NavigationMapOverlayDelta(mapId, new[] { cell }) })),
            operationSequence: sequence,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        return operation;
    }

    private static void SimulateOverlayWithNoSeamProbes(
        TrailblazerWorldContext context,
        NavigationOverlayCommitOperation operation)
    {
        for (int frame = 0;
            frame < 512 && operation.Receipt.Status == NavigationOperationStatus.Pending;
            frame++)
        {
            context.Simulate();
            context.Pathing.NavigationMaintenanceMeter.SeamCandidateProbes.Should().Be(0,
                "same-binding semantic changes must use retained seam dependencies");
        }
        operation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
    }

    private static GridCellPrism GetPrism(
        NormalizedGridConfiguration binding,
        VoxelIndex index)
    {
        binding.TryGetCellPrism(index, out GridCellPrism prism).Should().BeTrue();
        return prism;
    }

    private static List<NavigationCellAddress> GetCrossMapTargets(
        NavigationWorldGraph graph,
        NavigationCellAddress source,
        string targetMapId)
    {
        var result = new List<NavigationCellAddress>();
        if (!graph.TryGetNodeRef(source, out NavigationNodeRef sourceNode))
            return result;
        NavigationSurfaceEdgeEnumerator edges = graph.EnumerateSurfaceEdges(sourceNode);
        while (edges.MoveNext())
        {
            if (graph.TryGetNodeAddress(edges.Current.Target, out NavigationCellAddress target)
                && string.Equals(target.MapId, targetMapId, StringComparison.Ordinal))
            {
                result.Add(target);
            }
        }
        return result;
    }

    private static List<NavigationCellAddress> GetIncomingSources(
        NavigationWorldGraph graph,
        NavigationCellAddress destination,
        string sourceMapId)
    {
        var result = new List<NavigationCellAddress>();
        if (!graph.TryGetNodeRef(destination, out NavigationNodeRef destinationNode))
            return result;
        var edges = new NavigationSurfaceEdgeEnumerator(
            graph,
            destinationNode,
            incoming: true,
            includeNative: false,
            includeAutomaticSeams: true);
        while (edges.MoveNext())
        {
            if (graph.TryGetNodeAddress(edges.Current.Target, out NavigationCellAddress source)
                && string.Equals(source.MapId, sourceMapId, StringComparison.Ordinal))
            {
                result.Add(source);
            }
        }
        return result;
    }

    private static NavigationGraphEdge FindCrossMapEdge(
        NavigationWorldGraph graph,
        NavigationCellAddress source,
        string targetMapId)
    {
        graph.TryGetNodeRef(source, out NavigationNodeRef sourceNode).Should().BeTrue();
        NavigationSurfaceEdgeEnumerator edges = graph.EnumerateSurfaceEdges(sourceNode);
        while (edges.MoveNext())
        {
            if (graph.TryGetNodeAddress(edges.Current.Target, out NavigationCellAddress target)
                && string.Equals(target.MapId, targetMapId, StringComparison.Ordinal))
            {
                return edges.Current;
            }
        }
        throw new Xunit.Sdk.XunitException("Expected a cross-grid automatic seam edge.");
    }

    private static int CountCrossMapTargets(
        TrailblazerWorldContext context,
        NavigationCellAddress source,
        string targetMapId)
    {
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        return GetCrossMapTargets(lease.Graph, source, targetMapId).Count;
    }

    private static List<NavigationCellAddress> GetCrossMapTargets(
        TrailblazerWorldContext context,
        NavigationCellAddress source,
        string targetMapId)
    {
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        return GetCrossMapTargets(lease.Graph, source, targetMapId);
    }

    private static void SimulateUntilCrossMapCount(
        TrailblazerWorldContext context,
        NavigationCellAddress source,
        string targetMapId,
        int count)
    {
        for (int frame = 0;
            frame < 512 && CountCrossMapTargets(context, source, targetMapId) != count;
            frame++)
        {
            context.Simulate();
        }
    }

    private static void SimulateUntilTerminal(
        TrailblazerWorldContext context,
        NavigationOperationReceipt receipt)
    {
        for (int frame = 0;
            frame < 512 && receipt.Status == NavigationOperationStatus.Pending;
            frame++)
        {
            context.Simulate();
        }
    }

    private static TraversalEvaluator CreateEvaluator(
        NavigationWorldGraph graph,
        Fixed64 radius,
        Fixed64 height,
        NavigationAreaPolicy policy) => new(
            graph,
            new NavigationAgentProfile(
                new KinematicBodyShape(radius, height, Fixed64.Zero),
                maxStepUp: Fixed64.Zero,
                maxDropDown: Fixed64.Zero,
                allowedMedia: TraversalMedia.Solid,
                capabilities: TraversalCapability.None),
            policy,
            TraversalMedium.Solid);

    private static TrailblazerWorldContext CreatePreAffectedClosureScenario(
        out NavigationMapCommitOperation targetOperation,
        out VoxelGrid targetGrid)
    {
        TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateSeamBudgetSettings(
                maxSeamCandidateProbes: 64,
                maxExplicitEdges: 64,
                maxDependencyEntries: 64));
        GridTopologyMetrics metrics = GridTopologyMetrics.Rectangular(Fixed64.One);
        GridConfiguration sourceConfiguration = CreateConfiguration(
            Vector3d.Zero,
            new Vector3d(Fixed64.One, Fixed64.Zero, Fixed64.Zero),
            metrics,
            GridStorageKind.Dense);
        var targetCenter = new Vector3d((Fixed64)2, Fixed64.Zero, Fixed64.Zero);
        GridConfiguration targetConfiguration = CreateConfiguration(
            targetCenter,
            targetCenter,
            metrics,
            GridStorageKind.Sparse);
        NormalizedGridConfiguration source = AddDenseGrid(context, sourceConfiguration);
        NormalizedGridConfiguration target = AddSparseGrid(
            context,
            targetConfiguration,
            new[] { default(VoxelIndex) },
            out targetGrid);
        NavigationMapCommitOperation sourceOperation = AdmitMap(
            context,
            "source",
            source,
            new[] { default(VoxelIndex), new VoxelIndex(1, 0, 0) },
            1);
        SimulateUntilTerminal(context, sourceOperation.Receipt);
        sourceOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        targetOperation = AdmitMap(
            context,
            "target",
            target,
            new[] { default(VoxelIndex) },
            2);
        return context;
    }

    private static TrailblazerWorldContextSettings CreateTinyBudgetSettings()
        => CreateSeamBudgetSettings(
            maxSeamCandidateProbes: 1,
            maxExplicitEdges: 1,
            maxDependencyEntries: 3);

    private static TrailblazerWorldContextSettings CreatePersistentPageSettings(
        int maximumPersistentGraphPages)
    {
        TrailblazerWorldContextSettings defaults = TrailblazerWorldContextSettings.Default;
        return new TrailblazerWorldContextSettings(
            defaults.OperationLimits,
            defaults.MaintenanceBudget,
            defaults.GuideSampleBudget,
            defaults.MovementGroupPadding,
            defaults.MaxIngressEntries,
            defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots,
            defaults.MaxActiveSnapshotBytes,
            defaults.MaxRetiredSnapshots,
            defaults.MaxRetiredSnapshotBytes,
            maximumPersistentGraphPages,
            defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots,
            navigationAreaCount: 1,
            maxAreaPolicies: 1,
            maxAreaRulesPerPolicy: 1,
            maxAreaRules: 1,
            defaults.MaxConcurrentSnapshotLeases,
            defaults.QueryLimits);
    }

    private static TrailblazerWorldContextSettings CreateSeamBudgetSettings(
        int maxSeamCandidateProbes,
        int maxExplicitEdges,
        int maxDependencyEntries)
    {
        TrailblazerWorldContextSettings defaults = TrailblazerWorldContextSettings.Default;
        var budget = new MaintenanceWorkBudget(
            defaults.MaintenanceBudget.MaxConsumedEnvelopes,
            defaults.MaintenanceBudget.MaxBaselineAddresses,
            defaults.MaintenanceBudget.MaxOverlaySlots,
            maxComponentNodes: 1,
            maxSeamCandidateProbes: maxSeamCandidateProbes,
            maxExplicitEdges: maxExplicitEdges,
            maxDependencyEntries: maxDependencyEntries);
        return new TrailblazerWorldContextSettings(
            defaults.OperationLimits,
            budget,
            defaults.GuideSampleBudget,
            defaults.MovementGroupPadding,
            defaults.MaxIngressEntries,
            defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots,
            defaults.MaxActiveSnapshotBytes,
            defaults.MaxRetiredSnapshots,
            defaults.MaxRetiredSnapshotBytes,
            defaults.MaxPersistentGraphPages,
            defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots,
            navigationAreaCount: 1,
            maxAreaPolicies: 1,
            maxAreaRulesPerPolicy: 1,
            maxAreaRules: 1,
            defaults.MaxConcurrentSnapshotLeases,
            defaults.QueryLimits);
    }

    private readonly struct SeamScenario
    {
        internal SeamScenario(
            NavigationCellAddress source,
            NavigationCellAddress firstTarget,
            NavigationCellAddress secondTarget)
        {
            Source = source;
            FirstTarget = firstTarget;
            SecondTarget = secondTarget;
        }

        internal NavigationCellAddress Source { get; }

        internal NavigationCellAddress FirstTarget { get; }

        internal NavigationCellAddress SecondTarget { get; }
    }
}
