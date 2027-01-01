using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed class NavigationMapStateOwnershipTests
{
    private static readonly NavigationCell Cell = new(
        TraversalMedia.Solid,
        TraversalCapability.None,
        default,
        Fixed64.Zero,
        Fixed64.Zero,
        Fixed64.One);

    [Fact]
    public void ShrinkingReplacement_ShouldOwnTheEntireNewMapPayload()
    {
        PreparedNavigationMap large = PrepareMap("map", cellCount: 32, bakeVersion: 1);
        PreparedNavigationMap small = PrepareMap("map", cellCount: 1, bakeVersion: 2);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            large).Candidate;
        published.ResetWorkCopiedPersistentOwnership();

        NavigationMapFoldWork replacement = FoldMap(published, small);

        replacement.Candidate.RetainedBytes.Should().BeLessThan(published.RetainedBytes);
        replacement.Candidate.WorkOwnedMapStatePayloadBytes.Should().Be(small.RetainedBytes);
        replacement.Candidate.WorkOwnedMapStatePayloadPages.Should().Be(0);
        replacement.DisplacedMapStatePayloadBytes.Should().Be(0);
        replacement.DisplacedMapStatePayloadPages.Should().Be(0);
    }

    [Fact]
    public void SecondReplacement_ShouldRetainTheDisplacedFoldSourceUntilAccepted()
    {
        PreparedNavigationMap original = PrepareMap("map", cellCount: 4, bakeVersion: 1);
        PreparedNavigationMap firstMap = PrepareMap("map", cellCount: 3, bakeVersion: 2);
        PreparedNavigationMap secondMap = PrepareMap("map", cellCount: 2, bakeVersion: 3);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            original).Candidate;
        published.ResetWorkCopiedPersistentOwnership();
        NavigationMapFoldWork first = FoldMap(published, firstMap);

        NavigationMapFoldWork second = FoldMap(first.Candidate, secondMap);

        first.DisplacedMapStatePayloadBytes.Should().Be(0);
        second.DisplacedMapStatePayloadBytes.Should().Be(firstMap.RetainedBytes);
        second.DisplacedMapStatePayloadPages.Should().Be(0);
        second.Candidate.WorkOwnedMapStatePayloadBytes.Should().Be(secondMap.RetainedBytes);
        second.Candidate.WorkOwnedMapStatePayloadPages.Should().Be(0);
    }

    [Fact]
    public void RemovingOneOfTwoIncomingSources_ShouldPreserveTheRemainingDependency()
    {
        var candidate = new NavigationOperationCandidate(navigationAreaCount: 1);
        candidate.UpdateIncomingSourceForWork("destination", "source-b", remove: false);
        candidate.UpdateIncomingSourceForWork("destination", "source-a", remove: false);

        candidate.UpdateIncomingSourceForWork("destination", "source-a", remove: true);

        candidate.GetIncomingSourceCount("destination").Should().Be(1);
        candidate.GetIncomingSource("destination", 0).Should().Be("source-b");
    }

    [Fact]
    public void MapFold_ShouldResumeDefaultCellValidationAfterSharedOverlayBudgetResets()
    {
        GridConfiguration configuration = new(
            Vector3d.Zero,
            new Vector3d(1, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        PreparedNavigationMap prepared = new(
            new NavigationMapBuilder("map", binding).SetDefaultCell(Cell).Build(),
            bakeVersion: 1);
        TrailblazerWorldContextSettings settings = TrailblazerWorldContextSettings.Default;
        int corridorCapacity = settings.OperationLimits.MaxCorridorCells;
        var work = new NavigationMapFoldWork(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            prepared,
            OverlayReplacementPolicy.Clear,
            settings.OperationLimits,
            new GridCellPrism[corridorCapacity],
            new Vector3d[(corridorCapacity * 2) - 2],
            new NavigationCellAddress[corridorCapacity],
            new NavigationAddressStampSet(corridorCapacity));
        var meter = new MaintenanceWorkMeter(settings.MaintenanceBudget);
        meter.TryConsumeOverlaySlots(settings.MaintenanceBudget.MaxOverlaySlots)
            .Should().BeTrue();

        work.Advance(meter, out NavigationOperationRejection blockedRejection)
            .Should().BeFalse();

        blockedRejection.Should().Be(NavigationOperationRejection.None);
        work.Candidate.MapCount.Should().Be(0,
            "default-cell validation must finish before the folded map becomes visible");
        meter.Reset();
        for (int frame = 0; frame < 32; frame++)
        {
            if (work.Advance(meter, out NavigationOperationRejection rejection))
            {
                rejection.Should().Be(NavigationOperationRejection.None);
                break;
            }
            meter.Reset();
        }
        work.Candidate.TryGetMap("map", out NavigationMap result).Should().BeTrue();
        result.DefaultCell.Should().Be(Cell);
    }

    [Fact]
    public void OverlayFold_ShouldNotRewriteTransitionDependenciesAfterSharedBudgetIsSpent()
    {
        GridConfiguration configuration = new(
            Vector3d.Zero,
            new Vector3d(1, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding)
            .AddCell(default, Cell)
            .AddCell(new VoxelIndex(1, 0, 0), Cell)
            .AddTransition(new TraversalTransitionDefinition(
                "step",
                TraversalTransitionType.Custom,
                default,
                TraversalMedium.Solid,
                new NavigationCellAddress("map", new VoxelIndex(1, 0, 0)),
                TraversalMedium.Solid))
            .Build();
        NavigationOperationCandidate source = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            new PreparedNavigationMap(map, 1)).Candidate;
        NavigationCell changed = new(
            TraversalMedia.Solid,
            TraversalCapability.None,
            default,
            Fixed64.One,
            Fixed64.Zero,
            Fixed64.One);
        var transaction = new NavigationOverlayTransaction(new[]
        {
            new NavigationMapOverlayDelta(
                "map",
                new[] { NavigationCellOverlayOperation.Set(default, changed) })
        });
        TrailblazerWorldContextSettings settings = TrailblazerWorldContextSettings.Default;
        int corridorCapacity = settings.OperationLimits.MaxCorridorCells;
        var work = new NavigationOverlayFoldWork(
            source,
            transaction,
            operationSequence: 2,
            settings.OperationLimits,
            new GridCellPrism[corridorCapacity],
            new Vector3d[(corridorCapacity * 2) - 2],
            new NavigationCellAddress[corridorCapacity],
            new NavigationAddressStampSet(corridorCapacity));
        var meter = new MaintenanceWorkMeter(settings.MaintenanceBudget);
        meter.TryConsumeDependencyEntries(settings.MaintenanceBudget.MaxDependencyEntries)
            .Should().BeTrue();

        work.Advance(meter, out NavigationOperationRejection blockedRejection)
            .Should().BeFalse();

        blockedRejection.Should().Be(NavigationOperationRejection.None);
        source.GetIncomingSourceCount("map").Should().Be(1);
        source.TryGetOverlay("map", out NavigationMapOverlayState published).Should().BeTrue();
        published.CellCount.Should().Be(0,
            "the source candidate must remain immutable while dependency work is deferred");
        meter.Reset();
        for (int frame = 0; frame < 64; frame++)
        {
            if (work.Advance(meter, out NavigationOperationRejection rejection))
            {
                rejection.Should().Be(NavigationOperationRejection.None);
                break;
            }
            meter.Reset();
        }
        work.Candidate.GetIncomingSourceCount("map").Should().Be(1);
        work.Candidate.TryGetOverlay("map", out NavigationMapOverlayState folded).Should().BeTrue();
        folded.TryGetCell(default, out NavigationCellOverlayOperation operation).Should().BeTrue();
        operation.Cell.Should().Be(changed);
    }

    [Fact]
    public void PreservedOverlayOutsideReplacementBinding_ShouldRejectWithoutMutatingSource()
    {
        PreparedNavigationMap original = PrepareMap("map", cellCount: 2, bakeVersion: 1);
        PreparedNavigationMap replacement = PrepareMap("map", cellCount: 1, bakeVersion: 2);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            original).Candidate;
        var retainedIndex = new VoxelIndex(1, 0, 0);
        NavigationOperationCandidate source = FoldOverlay(
            published,
            new NavigationOverlayTransaction(new[]
            {
                new NavigationMapOverlayDelta(
                    "map",
                    new[] { NavigationCellOverlayOperation.Set(retainedIndex, Cell) })
            }),
            operationSequence: 2).Candidate;
        TrailblazerWorldContextSettings settings = TrailblazerWorldContextSettings.Default;
        int corridorCapacity = settings.OperationLimits.MaxCorridorCells;
        var work = new NavigationMapFoldWork(
            source,
            replacement,
            OverlayReplacementPolicy.PreserveAndRevalidate,
            settings.OperationLimits,
            new GridCellPrism[corridorCapacity],
            new Vector3d[(corridorCapacity * 2) - 2],
            new NavigationCellAddress[corridorCapacity],
            new NavigationAddressStampSet(corridorCapacity));
        var meter = new MaintenanceWorkMeter(settings.MaintenanceBudget);
        NavigationOperationRejection rejection = NavigationOperationRejection.None;
        bool complete = false;

        for (int frame = 0; frame < 64 && !complete; frame++)
        {
            complete = work.Advance(meter, out rejection);
            meter.Reset();
        }

        complete.Should().BeTrue();
        rejection.Should().Be(NavigationOperationRejection.ValidationFailed);
        source.TryGetState("map", out NavigationOperationCandidate.MapState? sourceState)
            .Should().BeTrue();
        sourceState!.Map.CellSpan.Length.Should().Be(2);
        sourceState.Overlay.TryGetCell(retainedIndex, out NavigationCellOverlayOperation retained)
            .Should().BeTrue();
        retained.Kind.Should().Be(NavigationCellOverlayOperationKind.Set);
    }

    [Fact]
    public void ShrinkingReplacementPreflight_ShouldChargeTheFullPendingPayload()
    {
        PreparedNavigationMap large = PrepareMap("map", cellCount: 32, bakeVersion: 1);
        PreparedNavigationMap small = PrepareMap("map", cellCount: 1, bakeVersion: 2);
        long exactPreflightBytes = 144L + small.RetainedBytes;

        NavigationMapCommitOperation accepted = ProcessShrinkingReplacement(
            large,
            small,
            exactPreflightBytes,
            out long acceptedPreflightBytes);
        NavigationMapCommitOperation rejected = ProcessShrinkingReplacement(
            large,
            small,
            exactPreflightBytes - 1,
            out long rejectedPreflightBytes);

        acceptedPreflightBytes.Should().Be(exactPreflightBytes);
        rejectedPreflightBytes.Should().Be(exactPreflightBytes);
        accepted.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        rejected.Receipt.Status.Should().Be(NavigationOperationStatus.Rejected);
        rejected.Receipt.Rejection.Should().Be(NavigationOperationRejection.CapacityExceeded);
    }

    [Fact]
    public void CompletedShrinkingFold_ShouldChargeOwnedAndDisplacedPayloadsExactly()
    {
        PreparedNavigationMap large = PrepareMap("map", cellCount: 32, bakeVersion: 1);
        PreparedNavigationMap small = PrepareMap("map", cellCount: 1, bakeVersion: 2);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            large).Candidate;
        published.ResetWorkCopiedPersistentOwnership();
        NavigationMapFoldWork work = FoldMap(published, small);
        NavigationOperationCandidate candidate = work.Candidate;
        long exactCompletedBytes = checked(
            work.RetainedBytes
            + System.Math.Max(
                0L,
                candidate.NonPayloadRetainedBytes - published.NonPayloadRetainedBytes)
            + candidate.WorkOwnedExplicitPayloadBytes
            + candidate.WorkOwnedMapStatePayloadBytes
            + work.DisplacedExplicitPayloadBytes
            + work.DisplacedMapStatePayloadBytes);

        NavigationMapCommitOperation accepted = ProcessShrinkingReplacement(
            large,
            small,
            exactCompletedBytes,
            guardedCall: 2,
            out long acceptedCompletedBytes);
        NavigationMapCommitOperation rejected = ProcessShrinkingReplacement(
            large,
            small,
            exactCompletedBytes - 1,
            guardedCall: 2,
            out long rejectedCompletedBytes);

        acceptedCompletedBytes.Should().Be(exactCompletedBytes);
        rejectedCompletedBytes.Should().Be(exactCompletedBytes);
        accepted.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        rejected.Receipt.Status.Should().Be(NavigationOperationStatus.Rejected);
        rejected.Receipt.Rejection.Should().Be(NavigationOperationRejection.CapacityExceeded);
    }

    [Fact]
    public void ComposeWork_ShouldExcludeCandidateOwnedStatePayload()
    {
        PreparedNavigationMap prepared = PrepareMap("map", cellCount: 1, bakeVersion: 1);
        var normal = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            NavigationMapOverlayState.Empty,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        var inflatedDescriptor = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes + 100_000,
            NavigationMapOverlayState.Empty,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        var normalWork = new NavigationMapInstance.ComposeWork(normal, previous: null, version: 1);
        var inflatedWork = new NavigationMapInstance.ComposeWork(
            inflatedDescriptor,
            previous: null,
            version: 1);

        inflatedWork.AdditionalExclusiveRetainedBytes
            .Should().Be(normalWork.AdditionalExclusiveRetainedBytes);
        inflatedWork.AdditionalExclusivePersistentPages
            .Should().Be(normalWork.AdditionalExclusivePersistentPages);
        inflatedWork.RetainedBytes.Should().Be(
            96L + inflatedWork.AdditionalExclusiveRetainedBytes);
        inflatedWork.PersistentPageCount.Should().Be(
            1 + inflatedWork.AdditionalExclusivePersistentPages);
    }

    [Fact]
    public void OverlayCompose_ShouldOwnChangedRootWrapperAtConstantLogicalSize()
    {
        PreparedNavigationMap prepared = PrepareMap("map", cellCount: 1, bakeVersion: 1);
        var initialDelta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Set(default, Cell) });
        NavigationMapOverlayState initialOverlay = NavigationMapOverlayState.Empty.Apply(
            initialDelta,
            operationSequence: 1);
        var initialState = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            initialOverlay,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        NavigationMapInstance previous = NavigationMapInstanceTestFactory.ComposeDetached(
            initialState,
            previous: null,
            instanceVersion: 1);
        NavigationCell changedCell = new(
            TraversalMedia.Solid,
            TraversalCapability.None,
            default,
            Fixed64.One,
            Fixed64.Zero,
            Fixed64.One);
        var delta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Set(default, changedCell) });
        NavigationMapOverlayState nextOverlay = initialOverlay.Apply(delta, operationSequence: 2);
        var nextState = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            nextOverlay,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        var work = new NavigationMapInstance.ComposeWork(nextState, previous, delta, version: 2);
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        work.Advance(meter).Should().BeTrue();

        work.AdditionalExclusiveRetainedBytes.Should().Be(200L + 32L + 72L + 4_400L);
        work.AdditionalExclusivePersistentPages.Should().Be(6 + 1 + 1);
    }

    [Theory]
    [InlineData(NavigationCellOverlayOperationKind.Set, false, true)]
    [InlineData(NavigationCellOverlayOperationKind.Set, true, true)]
    [InlineData(NavigationCellOverlayOperationKind.Suppress, false, false)]
    [InlineData(NavigationCellOverlayOperationKind.Suppress, true, true)]
    [InlineData(NavigationCellOverlayOperationKind.RevertToBake, false, false)]
    [InlineData(NavigationCellOverlayOperationKind.RevertToBake, true, false)]
    public void DynamicSlotAllocationPolicy_ShouldMatchOverlayAndDefaultSemantics(
        NavigationCellOverlayOperationKind kind,
        bool hasDefaultCell,
        bool expected)
    {
        NavigationOperationCandidate.MapState.RequiresSlot(kind, hasDefaultCell)
            .Should().Be(expected);
    }

    [Fact]
    public void OverlayCompose_ShouldTreatCleanRevertsAsStableNoOps()
    {
        PreparedNavigationMap prepared = PrepareMap("map", cellCount: 1, bakeVersion: 1);
        var sourceState = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            NavigationMapOverlayState.Empty,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        NavigationMapInstance previous = NavigationMapInstanceTestFactory.ComposeDetached(
            sourceState,
            previous: null,
            instanceVersion: 1);
        var delta = new NavigationMapOverlayDelta(
            "map",
            new[]
            {
                NavigationCellOverlayOperation.RevertToBake(default),
                NavigationCellOverlayOperation.RevertToBake(new VoxelIndex(10, 0, 0))
            });
        var work = new NavigationMapInstance.ComposeWork(
            sourceState,
            previous,
            delta,
            version: 2);
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        work.Advance(meter).Should().BeTrue();
        NavigationMapInstance result = work.Result!;
        work.Advance(meter).Should().BeTrue("completed work is idempotent");

        result.DynamicSlotCount.Should().Be(0,
            "reverting an unauthored address must not allocate a dynamic slot");
        result.AddressCount.Should().Be(previous.AddressCount);
        result.PersistentPageCount.Should().Be(previous.PersistentPageCount);
        result.TryGetSemanticState(
                default,
                out NavigationCellSemanticSource source,
                out bool hasCell,
                out NavigationCell effective)
            .Should().BeTrue();
        source.Should().Be(NavigationCellSemanticSource.Baked);
        hasCell.Should().BeTrue();
        effective.Should().Be(Cell);
    }

    [Fact]
    public void OverlayCompose_ShouldIgnoreSuppressionWithoutBakedOrDefaultSemantic()
    {
        GridConfiguration configuration = new(
            Vector3d.Zero,
            new Vector3d(1, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding)
            .AddCell(default, Cell)
            .Build();
        var prepared = new PreparedNavigationMap(map, bakeVersion: 1);
        var sourceState = new NavigationOperationCandidate.MapState(
            map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            NavigationMapOverlayState.Empty,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        NavigationMapInstance previous = NavigationMapInstanceTestFactory.ComposeDetached(
            sourceState,
            previous: null,
            instanceVersion: 1);
        var unauthored = new VoxelIndex(1, 0, 0);
        var delta = new NavigationMapOverlayDelta(
            map.MapId,
            new[] { NavigationCellOverlayOperation.Suppress(unauthored) });
        NavigationMapOverlayState overlay = NavigationMapOverlayState.Empty.Apply(
            delta,
            operationSequence: 2);
        var targetState = new NavigationOperationCandidate.MapState(
            map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            overlay,
            dynamicSlotGeneration: 1,
            PersistentVoxelIndexMap<byte>.Empty,
            prepared.BakedCellLookup);
        var work = new NavigationMapInstance.ComposeWork(
            targetState,
            previous,
            delta,
            version: 2);

        work.Advance(new MaintenanceWorkMeter(
                TrailblazerWorldContextSettings.Default.MaintenanceBudget))
            .Should().BeTrue();

        NavigationMapInstance result = work.Result;
        result.DynamicSlotCount.Should().Be(0,
            "without inherited default semantics there is nothing for suppression to mask");
        result.AddressCount.Should().Be(previous.AddressCount);
        result.LastCopiedSemanticPages.Should().Be(0);
        result.TryGetSemanticState(unauthored, out _, out _, out _).Should().BeFalse(
            "the no-op suppression must not publish a phantom semantic address");
    }

    [Fact]
    public void DefaultCellSuppression_ShouldAllocateOnceAndRevertToInheritedSemantic()
    {
        GridConfiguration configuration = new(
            Vector3d.Zero,
            new Vector3d(4, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding)
            .SetDefaultCell(Cell)
            .Build();
        var prepared = new PreparedNavigationMap(map, bakeVersion: 1);
        var sourceState = new NavigationOperationCandidate.MapState(
            map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            NavigationMapOverlayState.Empty,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        NavigationMapInstance source = NavigationMapInstanceTestFactory.ComposeDetached(
            sourceState,
            previous: null,
            instanceVersion: 1);
        var dynamic = new VoxelIndex(1, 0, 0);
        PersistentVoxelIndexMap<byte> dynamicAddresses =
            PersistentVoxelIndexMap<byte>.Empty.Set(dynamic, 0);
        var overrideDelta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Set(dynamic, Cell) });
        NavigationMapOverlayState overrideOverlay = NavigationMapOverlayState.Empty.Apply(
            overrideDelta,
            operationSequence: 2);
        var overrideState = new NavigationOperationCandidate.MapState(
            map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            overrideOverlay,
            dynamicSlotGeneration: 1,
            dynamicAddresses,
            prepared.BakedCellLookup);
        var overrideWork = new NavigationMapInstance.ComposeWork(
            overrideState,
            source,
            overrideDelta,
            version: 2);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        overrideWork.Advance(meter).Should().BeTrue();
        overrideWork.Result.TryGetDefaultBaselineSeedSlot(
                ordinal: 0,
                out NavigationDynamicCellSlot overrideSeed,
                out bool retainOverrideSeed)
            .Should().BeTrue();
        overrideSeed.Index.Should().Be(dynamic);
        retainOverrideSeed.Should().BeTrue(
            "an explicit override owns the dynamic semantic slot independently of the default cell");

        var suppressDelta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Suppress(dynamic) });
        NavigationMapOverlayState suppressedOverlay = NavigationMapOverlayState.Empty.Apply(
            suppressDelta,
            operationSequence: 2);
        var suppressedState = new NavigationOperationCandidate.MapState(
            map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            suppressedOverlay,
            dynamicSlotGeneration: 1,
            dynamicAddresses,
            prepared.BakedCellLookup);
        var suppress = new NavigationMapInstance.ComposeWork(
            suppressedState,
            source,
            suppressDelta,
            version: 2);
        meter.Reset();
        suppress.Advance(meter).Should().BeTrue();
        NavigationMapInstance suppressed = suppress.Result;
        suppressed.DynamicSlotCount.Should().Be(1);
        suppressed.TryGetSemanticState(
                dynamic,
                out NavigationCellSemanticSource suppressedSource,
                out bool suppressedHasCell,
                out _)
            .Should().BeTrue();
        suppressedSource.Should().Be(NavigationCellSemanticSource.OverlaySuppressed);
        suppressedHasCell.Should().BeFalse();
        suppressed.TryGetDefaultBaselineSeedSlot(
                ordinal: 0,
                out NavigationDynamicCellSlot suppressedSeed,
                out bool retainSuppressedSeed)
            .Should().BeTrue();
        suppressed.TryGetDynamicSlot(dynamic, out NavigationDynamicCellSlot dynamicSlot)
            .Should().BeTrue();
        suppressedSeed.Should().Be(dynamicSlot);
        retainSuppressedSeed.Should().BeTrue(
            "a suppression still owns the dynamic semantic slot needed to mask the inherited default");

        var repeated = new NavigationMapInstance.ComposeWork(
            suppressedState,
            suppressed,
            suppressDelta,
            version: 3);
        meter.Reset();
        repeated.Advance(meter).Should().BeTrue();
        repeated.Result.LastCopiedSemanticPages.Should().Be(0,
            "repeating an exact suppression must not rewrite its semantic page");

        var revertDelta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.RevertToBake(dynamic) });
        NavigationMapOverlayState revertedOverlay = suppressedOverlay.Apply(
            revertDelta,
            operationSequence: 3);
        var revertedState = new NavigationOperationCandidate.MapState(
            map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            revertedOverlay,
            dynamicSlotGeneration: 2,
            PersistentVoxelIndexMap<byte>.Empty,
            prepared.BakedCellLookup);
        var revert = new NavigationMapInstance.ComposeWork(
            revertedState,
            repeated.Result,
            revertDelta,
            version: 4);
        meter.Reset();

        revert.Advance(meter).Should().BeTrue();
        revert.Result.TryGetSemanticState(
                dynamic,
                out NavigationCellSemanticSource revertedSource,
                out bool revertedHasCell,
                out NavigationCell revertedCell)
            .Should().BeTrue();
        revertedSource.Should().Be(NavigationCellSemanticSource.Baked);
        revertedHasCell.Should().BeTrue();
        revertedCell.Should().Be(Cell);
        revert.Result.TryGetDefaultBaselineSeedSlot(
                ordinal: 0,
                out NavigationDynamicCellSlot revertedSlot,
                out bool retainRevertedSlot)
            .Should().BeTrue();
        revertedSlot.Index.Should().Be(dynamic);
        retainRevertedSlot.Should().BeFalse(
            "a clean revert must not keep an unauthored dynamic slot in the next default baseline");
    }

    [Fact]
    public void PreservedOverlaysAcquireReservationsWhenBakedCellsDisappear()
    {
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(3, 0, 0));
        var removed = new VoxelIndex(1, 0, 0);
        var suppressed = new VoxelIndex(2, 0, 0);
        var reserved = new VoxelIndex(3, 0, 0);
        var original = new NavigationMapBuilder("map", grid).AddCell(default, Cell).AddCell(removed, Cell).Build();
        var installed = FoldMap(new NavigationOperationCandidate(navigationAreaCount: 1),
            new PreparedNavigationMap(original, 1)).Candidate;
        var delta = new NavigationMapOverlayDelta("map", cells:
        [
            NavigationCellOverlayOperation.Set(default, Cell),
            NavigationCellOverlayOperation.Set(removed, Cell),
            NavigationCellOverlayOperation.Suppress(suppressed),
            NavigationCellOverlayOperation.Set(reserved, Cell)
        ]);
        var before = FoldOverlay(installed, new NavigationOverlayTransaction([delta]), 2).Candidate;
        var builder = new NavigationMapBuilder("map", grid).AddCell(default, Cell);
        var replacement = FoldMap(before, new PreparedNavigationMap(builder.Build(), 2),
            OverlayReplacementPolicy.PreserveAndRevalidate).Candidate;
        var defaults = FoldMap(replacement, new PreparedNavigationMap(builder.SetDefaultCell(Cell).Build(), 3),
            OverlayReplacementPolicy.PreserveAndRevalidate).Candidate;

        before.TryGetState("map", out var first).Should().BeTrue();
        replacement.TryGetState("map", out var second).Should().BeTrue();
        defaults.TryGetState("map", out var third).Should().BeTrue();
        first!.DynamicAddresses.Count.Should().Be(1);
        second!.DynamicAddresses.Count.Should().Be(2);
        third!.DynamicAddresses.Count.Should().Be(3);
        defaults.TryGetSemanticState(new NavigationCellAddress("map", removed), out var source, out _, out _)
            .Should().BeTrue();
        source.Should().Be(NavigationCellSemanticSource.DynamicOverlaySet);
        third.DynamicAddresses.TryGetValue(suppressed, out _).Should().BeTrue();
    }

    [Fact]
    public void ReplacementResumesReservedAddressesEvenWhenTheOverlayRowsHaveReverted()
    {
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(2, 0, 0));
        var map = new NavigationMapBuilder("map", grid).AddCell(default, Cell).Build();
        var candidate = FoldMap(new NavigationOperationCandidate(navigationAreaCount: 1),
            new PreparedNavigationMap(map, 1)).Candidate;
        var first = new VoxelIndex(2, 0, 0);
        var second = new VoxelIndex(1, 0, 0);
        NavigationOperationCandidate Change(NavigationCellOverlayOperation cell, long sequence) =>
            FoldOverlay(candidate, new NavigationOverlayTransaction(
                [new NavigationMapOverlayDelta("map", [cell])]), sequence).Candidate;

        candidate = Change(NavigationCellOverlayOperation.Set(first, Cell), 2);
        candidate.TryGetState("map", out var initial).Should().BeTrue();
        var previous = NavigationMapInstanceTestFactory.ComposeDetached(initial!, null, 1);
        previous.TryGetSlot(first, out int priorSlot).Should().BeTrue();

        candidate = Change(NavigationCellOverlayOperation.RevertToBake(first), 3);
        candidate = Change(NavigationCellOverlayOperation.Set(second, Cell), 4);
        candidate = Change(NavigationCellOverlayOperation.RevertToBake(second), 5);
        candidate = FoldMap(candidate, new PreparedNavigationMap(map, 2),
            OverlayReplacementPolicy.PreserveAndRevalidate).Candidate;
        candidate.TryGetState("map", out var next).Should().BeTrue();
        next!.Overlay.CellCount.Should().Be(0);
        var work = new NavigationMapInstance.ComposeWork(next, previous, 2);
        var budget = TrailblazerWorldContextSettings.Default.MaintenanceBudget;
        var meter = new MaintenanceWorkMeter(budget);
        meter.TryConsumeOverlaySlots(budget.MaxOverlaySlots - 1).Should().BeTrue();
        work.Advance(meter).Should().BeFalse();
        meter.Reset();
        meter.TryConsumeOverlaySlots(budget.MaxOverlaySlots - 1).Should().BeTrue();
        work.Advance(meter).Should().BeTrue();
        work.Result.TryGetSlot(first, out int retained).Should().BeTrue();
        retained.Should().Be(priorSlot);
        work.Result.TryGetSlot(second, out int added).Should().BeTrue();
        added.Should().Be(priorSlot + 1);
        previous.TryGetSlot(second, out _).Should().BeFalse();
    }

    [Fact]
    public void OverlayFold_ShouldReserveEveryDynamicallyAuthoredAddressPermanently()
    {
        GridConfiguration configuration = new(
            Vector3d.Zero,
            new Vector3d(2, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap defaultMap = new NavigationMapBuilder("default-map", binding)
            .SetDefaultCell(Cell)
            .Build();
        NavigationOperationCandidate installed = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            new PreparedNavigationMap(defaultMap, bakeVersion: 1)).Candidate;
        var dynamic = new VoxelIndex(1, 0, 0);

        NavigationOperationCandidate suppressed = FoldOverlay(
            installed,
            new NavigationOverlayTransaction(new[]
            {
                new NavigationMapOverlayDelta(
                    "default-map",
                    new[] { NavigationCellOverlayOperation.Suppress(dynamic) })
            }),
            operationSequence: 2).Candidate;
        suppressed.TryGetState(
                "default-map",
                out NavigationOperationCandidate.MapState? suppressedState)
            .Should().BeTrue();
        suppressedState!.DynamicAddresses.TryGetValue(dynamic, out _).Should().BeTrue(
            "a tombstone must own the dynamic address that masks inherited default semantics");

        NavigationOperationCandidate reverted = FoldOverlay(
            suppressed,
            new NavigationOverlayTransaction(new[]
            {
                new NavigationMapOverlayDelta(
                    "default-map",
                    new[] { NavigationCellOverlayOperation.RevertToBake(dynamic) })
            }),
            operationSequence: 3).Candidate;
        reverted.TryGetState(
                "default-map",
                out NavigationOperationCandidate.MapState? revertedState)
            .Should().BeTrue();
        revertedState!.DynamicAddresses.TryGetValue(dynamic, out _).Should().BeTrue(
            "reversion must not release a stable dynamic slot identity once assigned");

        NavigationMap explicitOnlyMap = new NavigationMapBuilder("explicit-map", binding)
            .Build();
        NavigationOperationCandidate explicitInstalled = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            new PreparedNavigationMap(explicitOnlyMap, bakeVersion: 1)).Candidate;
        NavigationOperationCandidate set = FoldOverlay(
            explicitInstalled,
            new NavigationOverlayTransaction(new[]
            {
                new NavigationMapOverlayDelta(
                    "explicit-map",
                    new[] { NavigationCellOverlayOperation.Set(dynamic, Cell) })
            }),
            operationSequence: 2).Candidate;
        NavigationOperationCandidate removed = FoldOverlay(
            set,
            new NavigationOverlayTransaction(new[]
            {
                new NavigationMapOverlayDelta(
                    "explicit-map",
                    new[] { NavigationCellOverlayOperation.Suppress(dynamic) })
            }),
            operationSequence: 3).Candidate;
        removed.TryGetState(
                "explicit-map",
                out NavigationOperationCandidate.MapState? removedState)
            .Should().BeTrue();
        removedState!.DynamicAddresses.TryGetValue(dynamic, out _).Should().BeTrue(
            "later suppression must not release a stable dynamic slot identity once assigned");
    }

    [Fact]
    public void MixedOperationSequenceCompose_ShouldMeterEveryChangeAndOnlyOverlayLookups()
    {
        PreparedNavigationMap prepared = PrepareMap("map", cellCount: 1, bakeVersion: 1);
        var sourceState = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            NavigationMapOverlayState.Empty,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        NavigationMapInstance previous = NavigationMapInstanceTestFactory.ComposeDetached(
            sourceState,
            previous: null,
            instanceVersion: 1);
        var targetDelta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Set(default, Cell) });
        NavigationMapOverlayState targetOverlay = sourceState.Overlay.Apply(
            targetDelta,
            operationSequence: 5);
        var targetState = new NavigationOperationCandidate.MapState(
            prepared.Map,
            prepared.BakeVersion,
            prepared.RetainedBytes,
            targetOverlay,
            dynamicSlotGeneration: 0,
            bakedCellLookup: prepared.BakedCellLookup);
        var changes = new NavigationOperationFrameChange[5];
        PreparedNavigationMap unrelated = PrepareMap("unrelated", cellCount: 1, bakeVersion: 1);
        changes[0] = NavigationOperationFrameChange.MapCommit(
            unrelated,
            OverlayReplacementPolicy.Clear,
            operationSequence: 1);
        for (int changeIndex = 1; changeIndex < changes.Length - 1; changeIndex++)
        {
            var maps = new NavigationMapOverlayDelta[8];
            for (int mapIndex = 0; mapIndex < maps.Length; mapIndex++)
                maps[mapIndex] = new NavigationMapOverlayDelta(
                    $"other-{changeIndex:D2}-{mapIndex:D2}",
                    new[] { NavigationCellOverlayOperation.Set(default, Cell) });
            changes[changeIndex] = NavigationOperationFrameChange.Overlay(
                new PreparedNavigationOverlay(new NavigationOverlayTransaction(maps)),
                operationSequence: changeIndex + 1);
        }
        changes[^1] = NavigationOperationFrameChange.Overlay(
            new PreparedNavigationOverlay(new NavigationOverlayTransaction(new[] { targetDelta })),
            operationSequence: 5);
        var work = new NavigationMapInstance.ComposeWork(
            targetState,
            previous,
            changes,
            changes.Length,
            "map",
            version: 2);
        var meter = new MaintenanceWorkMeter(new MaintenanceWorkBudget(1, 1, 1, 1, 1, 1, 1));
        int componentUnits = 0;
        int dependencyUnits = 0;
        int overlayUnits = 0;
        for (int frame = 0; frame < 32; frame++)
        {
            bool complete = work.Advance(meter);
            meter.ComponentNodes.Should().BeLessThanOrEqualTo(1);
            meter.DependencyEntries.Should().BeLessThanOrEqualTo(1);
            meter.OverlaySlots.Should().BeLessThanOrEqualTo(1);
            componentUnits += meter.ComponentNodes;
            dependencyUnits += meter.DependencyEntries;
            overlayUnits += meter.OverlaySlots;
            if (complete)
                break;
            meter.Reset();
        }

        work.Result.Should().NotBeNull();
        componentUnits.Should().Be(changes.Length);
        dependencyUnits.Should().Be(changes.Length - 1,
            "map commits advance the shared batch cursor without an overlay map lookup");
        overlayUnits.Should().Be(1);
    }

    [Fact]
    public void StructuralPreparation_ShouldCountCandidateSharedPayloadOnlyOnce()
    {
        PreparedNavigationMap original = PrepareMap("map", cellCount: 4, bakeVersion: 1);
        PreparedNavigationMap replacement = PrepareMap("map", cellCount: 4, bakeVersion: 2);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            original).Candidate;
        published.ResetWorkCopiedPersistentOwnership();
        published.TryGetState("map", out NavigationOperationCandidate.MapState? originalState)
            .Should().BeTrue();
        NavigationMapInstance prior = NavigationMapInstanceTestFactory.ComposeDetached(
            originalState!,
            previous: null,
            instanceVersion: 1);
        var source = new NavigationWorldGraph(1, new[] { prior });
        NavigationOperationCandidate candidate = FoldMap(published, replacement).Candidate;
        candidate.TryGetState("map", out NavigationOperationCandidate.MapState? nextState)
            .Should().BeTrue();
        var compose = new NavigationMapInstance.ComposeWork(nextState!, prior, version: 2);
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        while (!compose.Advance(meter))
            meter.Reset();
        var changes = new[]
        {
            NavigationOperationFrameChange.MapCommit(
                replacement,
                OverlayReplacementPolicy.Clear,
                operationSequence: 2)
        };
        var preparation = new NavigationWorldGraph.StructuralPreparationWork(
            source,
            candidate,
            changes,
            changeCount: 1,
            PersistentStringMap<bool>.Empty.Set("map", true),
            version: 2);
        meter.Reset();
        while (!preparation.Advance(meter))
            meter.Reset();

        candidate.WorkOwnedMapStatePayloadBytes.Should().Be(replacement.RetainedBytes);
        preparation.RetainedBytes.Should().Be(
            192L + compose.AdditionalExclusiveRetainedBytes + 64L + PersistentGridConfigurationMap<string>.NodeBytes + 664L);
        preparation.PersistentPageCount.Should().Be(
            1 + compose.AdditionalExclusivePersistentPages + 4);
    }

    [Fact]
    public void StructuralPreparation_ShouldPreserveUnchangedWitnessSourceInstance()
    {
        PreparedNavigationMap prepared = PrepareMap("map", cellCount: 1, bakeVersion: 1);
        NavigationOperationCandidate candidate = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            prepared).Candidate;
        candidate.ResetWorkCopiedPersistentOwnership();
        candidate.TryGetState("map", out NavigationOperationCandidate.MapState? state)
            .Should().BeTrue();
        NavigationMapInstance instance = NavigationMapInstanceTestFactory.ComposeDetached(
            state!,
            previous: null,
            instanceVersion: 1);
        var source = new NavigationWorldGraph(1, new[] { instance });
        var work = new NavigationWorldGraph.StructuralPreparationWork(
            source,
            candidate,
            Array.Empty<NavigationOperationFrameChange>(),
            changeCount: 0,
            PersistentStringMap<bool>.Empty.Set("map", true),
            version: 2);
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        work.Advance(meter).Should().BeTrue();

        work.Result.TryGetMap("map", out NavigationMapInstance? result).Should().BeTrue();
        result.Should().BeSameAs(instance);
        result!.InstanceVersion.Should().Be(1);
    }

    [Fact]
    public void StructuralRemoval_ShouldWaitForItsDirectoryNodeBudget()
    {
        PreparedNavigationMap prepared = PrepareMap("map", cellCount: 1, bakeVersion: 1);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            prepared).Candidate;
        published.ResetWorkCopiedPersistentOwnership();
        published.TryGetState("map", out NavigationOperationCandidate.MapState? state)
            .Should().BeTrue();
        NavigationMapInstance instance = NavigationMapInstanceTestFactory.ComposeDetached(
            state!,
            previous: null,
            instanceVersion: 1);
        var source = new NavigationWorldGraph(1, new[] { instance });
        TrailblazerWorldContextSettings settings = TrailblazerWorldContextSettings.Default;
        int corridorCapacity = settings.OperationLimits.MaxCorridorCells;
        var removal = new NavigationMapFoldWork(
            published,
            "map",
            new GridCellPrism[corridorCapacity],
            new Vector3d[(corridorCapacity * 2) - 2],
            new NavigationCellAddress[corridorCapacity],
            new NavigationAddressStampSet(corridorCapacity));
        var meter = new MaintenanceWorkMeter(settings.MaintenanceBudget);
        while (!removal.Advance(meter, out NavigationOperationRejection rejection))
        {
            rejection.Should().Be(NavigationOperationRejection.None);
            meter.Reset();
        }
        var changes = new[]
        {
            NavigationOperationFrameChange.MapRemove("map", operationSequence: 2)
        };
        var preparation = new NavigationWorldGraph.StructuralPreparationWork(
            source,
            removal.Candidate,
            changes,
            changeCount: 1,
            PersistentStringMap<bool>.Empty.Set("map", true),
            version: 2);
        meter.Reset();
        meter.TryConsumeComponentNodes(settings.MaintenanceBudget.MaxComponentNodes)
            .Should().BeTrue();

        preparation.Advance(meter).Should().BeFalse();

        preparation.IsComplete.Should().BeFalse();
        source.TryGetMap("map", out _).Should().BeTrue(
            "a deferred removal must not publish a partially updated directory");
        meter.Reset();
        while (!preparation.Advance(meter))
            meter.Reset();
        preparation.Result.TryGetMap("map", out _).Should().BeFalse();
    }

    [Fact]
    public void StructuralPreparation_ShouldOwnOneFinalInstanceForRepeatedMapChanges()
    {
        PreparedNavigationMap prepared = PrepareMap("map", cellCount: 2, bakeVersion: 1);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            prepared).Candidate;
        published.ResetWorkCopiedPersistentOwnership();
        published.TryGetState("map", out NavigationOperationCandidate.MapState? sourceState)
            .Should().BeTrue();
        NavigationMapInstance sourceInstance = NavigationMapInstanceTestFactory.ComposeDetached(
            sourceState!,
            previous: null,
            instanceVersion: 1);
        var sourceWithoutComponents = new NavigationWorldGraph(
            1,
            new[] { sourceInstance });
        NavigationWorldGraph source = sourceWithoutComponents.WithSurfaceComponents(
            NavigationSurfaceComponentTestFactory.Build(sourceWithoutComponents));
        NavigationCell firstCell = new(
            TraversalMedia.Solid,
            TraversalCapability.None,
            default,
            Fixed64.One,
            Fixed64.Zero,
            Fixed64.One);
        NavigationCell secondCell = new(
            TraversalMedia.Solid,
            TraversalCapability.None,
            default,
            Fixed64.Zero,
            Fixed64.One,
            Fixed64.One);
        var firstDelta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Set(default, firstCell) });
        var secondDelta = new NavigationMapOverlayDelta(
            "map",
            new[] { NavigationCellOverlayOperation.Set(new VoxelIndex(1, 0, 0), secondCell) });
        var firstTransaction = new NavigationOverlayTransaction(new[] { firstDelta });
        var secondTransaction = new NavigationOverlayTransaction(new[] { secondDelta });
        var combinedTransaction = new NavigationOverlayTransaction(new[]
        {
            new NavigationMapOverlayDelta(
                "map",
                new[]
                {
                    NavigationCellOverlayOperation.Set(default, firstCell),
                    NavigationCellOverlayOperation.Set(new VoxelIndex(1, 0, 0), secondCell)
                })
        });
        NavigationOperationCandidate sequentialCandidate = FoldOverlay(
            FoldOverlay(published, firstTransaction, operationSequence: 2).Candidate,
            secondTransaction,
            operationSequence: 3).Candidate;
        NavigationOperationCandidate combinedCandidate = FoldOverlay(
            published,
            combinedTransaction,
            operationSequence: 3).Candidate;
        var sequentialChanges = new[]
        {
            NavigationOperationFrameChange.Overlay(
                new PreparedNavigationOverlay(firstTransaction),
                operationSequence: 2),
            NavigationOperationFrameChange.Overlay(
                new PreparedNavigationOverlay(secondTransaction),
                operationSequence: 3)
        };
        var combinedChanges = new[]
        {
            NavigationOperationFrameChange.Overlay(
                new PreparedNavigationOverlay(combinedTransaction),
                operationSequence: 3)
        };

        NavigationWorldGraph.StructuralPreparationWork sequential = PrepareStructural(
            source,
            sequentialCandidate,
            sequentialChanges);
        NavigationWorldGraph.StructuralPreparationWork combined = PrepareStructural(
            source,
            combinedCandidate,
            combinedChanges);

        sequential.RetainedBytes.Should().Be(5_920L);
        combined.RetainedBytes.Should().Be(5_920L);
        sequential.PersistentPageCount.Should().Be(combined.PersistentPageCount);
    }

    [Fact]
    public void RuntimeShrinkingReplacement_ShouldApplyAtExactPeakAndRollbackAtOneByteLess()
    {
        long initializationPeak;
        using (var probeWorld = new GridWorld())
        using (NavigationGraphRuntime probe = CreateShrinkingRuntimeScenario(
            probeWorld,
            maximumActiveBytes: null,
            out NavigationMapCommitOperation probeReplacement,
            out initializationPeak))
        {
            SimulateUntilTerminal(probe, probeReplacement);
            probeReplacement.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        }
        long lower = initializationPeak;
        long upper = TrailblazerWorldContextSettings.Default.MaxActiveSnapshotBytes;
        while (lower < upper)
        {
            long middle = lower + ((upper - lower) >> 1);
            using var calibrationWorld = new GridWorld();
            using NavigationGraphRuntime calibration = CreateShrinkingRuntimeScenario(
                calibrationWorld,
                middle,
                out NavigationMapCommitOperation operation,
                out _);
            SimulateUntilTerminal(calibration, operation);
            operation.Receipt.Status.Should().NotBe(NavigationOperationStatus.Pending);
            if (operation.Receipt.Status == NavigationOperationStatus.Applied)
                upper = middle;
            else
                lower = middle + 1;
        }
        long replacementPeak = lower;
        replacementPeak.Should().BeGreaterThan(initializationPeak,
            "the exact replacement ceiling must also admit the published source root");

        using (var exactWorld = new GridWorld())
        using (NavigationGraphRuntime exact = CreateShrinkingRuntimeScenario(
            exactWorld,
            replacementPeak,
            out NavigationMapCommitOperation accepted,
            out _))
        {
            SimulateUntilTerminal(exact, accepted);
            accepted.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        }

        using var belowWorld = new GridWorld();
        using NavigationGraphRuntime below = CreateShrinkingRuntimeScenario(
            belowWorld,
            replacementPeak - 1,
            out NavigationMapCommitOperation rejected,
            out _);
        SimulateUntilTerminal(below, rejected);
        rejected.Receipt.Status.Should().Be(NavigationOperationStatus.Rejected);
        rejected.Receipt.Rejection.Should().Be(NavigationOperationRejection.CapacityExceeded);
        for (int frame = 0; frame < 16 && !GetMapCell(below).IsMaterialized; frame++)
            below.Maintain(frame + 129);
        GetMapCell(below).IsMaterialized.Should().BeTrue();
        below.RetainedOperationWorkCount.Should().Be(0);
        below.RetainedCompositionWorkCount.Should().Be(0);
    }

    private static NavigationGraphRuntime CreateShrinkingRuntimeScenario(
        GridWorld world,
        long? maximumActiveBytes,
        out NavigationMapCommitOperation replacement,
        out long initializationPeak)
    {
        TrailblazerWorldContextSettings defaults = TrailblazerWorldContextSettings.Default;
        var maintenanceBudget = new MaintenanceWorkBudget(
            defaults.MaintenanceBudget.MaxConsumedEnvelopes,
            defaults.MaintenanceBudget.MaxBaselineAddresses,
            maxOverlaySlots: 1,
            maxComponentNodes: 1,
            maxSeamCandidateProbes: 1,
            maxExplicitEdges: 1,
            defaults.MaintenanceBudget.MaxDependencyEntries);
        var settings = new TrailblazerWorldContextSettings(
            defaults.OperationLimits,
            maintenanceBudget,
            defaults.GuideSampleBudget,
            defaults.MovementGroupPadding,
            defaults.MaxIngressEntries,
            defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots,
            maximumActiveBytes ?? defaults.MaxActiveSnapshotBytes,
            defaults.MaxRetiredSnapshots,
            defaults.MaxRetiredSnapshotBytes,
            defaults.MaxPersistentGraphPages,
            defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots,
            defaults.NavigationAreaCount,
            defaults.MaxAreaPolicies,
            defaults.MaxAreaRulesPerPolicy,
            defaults.MaxAreaRules,
            defaults.MaxConcurrentSnapshotLeases,
            defaults.QueryLimits);
        var configuration = new GridConfiguration(
            Vector3d.Zero,
            new Vector3d(63, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        world.TryAddGrid(configuration, out _).Should().BeTrue();
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        var originalBuilder = new NavigationMapBuilder("map", binding);
        for (int x = 0; x < 64; x++)
            originalBuilder.AddCell(new VoxelIndex(x, 0, 0), Cell);
        PreparedNavigationMap original = new(originalBuilder.Build(), 1);
        NavigationOperationCandidate published = FoldMap(
            new NavigationOperationCandidate(navigationAreaCount: 1),
            original).Candidate;
        published.ResetWorkCopiedPersistentOwnership();
        published.TryGetState("map", out NavigationOperationCandidate.MapState? sourceState)
            .Should().BeTrue();
        NavigationMapInstance sourceInstance = NavigationMapInstanceTestFactory.Compose(
            world,
            sourceState!,
            previous: null,
            instanceVersion: 1);
        var source = new NavigationWorldGraph(1, new[] { sourceInstance });
        var runtime = new NavigationGraphRuntime(world, settings);
        try
        {
            runtime.Store.TryPublish(source).Should().Be(NavigationCandidatePublication.Published);
            initializationPeak = GetActiveBytes(runtime);
            var smallerBuilder = new NavigationMapBuilder("map", binding);
            for (int x = 0; x < 63; x++)
                smallerBuilder.AddCell(new VoxelIndex(x, 0, 0), Cell);
            NavigationMap smaller = smallerBuilder.Build();
            replacement = new NavigationMapCommitOperation(
                new PreparedNavigationMap(smaller, 2),
                OverlayReplacementPolicy.Clear,
                operationSequence: 2,
                effectiveFrame: 1);
            runtime.Admit(replacement).Should().BeTrue();
            return runtime;
        }
        catch
        {
            runtime.Dispose();
            throw;
        }
    }

    private static void SimulateUntilTerminal(
        NavigationGraphRuntime runtime,
        NavigationMapCommitOperation operation)
    {
        for (int frame = 0;
             frame < 512 && operation.Receipt.Status == NavigationOperationStatus.Pending;
             frame++)
        {
            runtime.Maintain(frame + 1);
        }
    }

    private static NavigationGraphCellState GetMapCell(NavigationGraphRuntime runtime)
    {
        runtime.TryGetCellState("map", default, out NavigationGraphCellState state)
            .Should().BeTrue();
        return state;
    }

    private static long GetActiveBytes(NavigationGraphRuntime runtime) => checked(
        runtime.Current.RetainedBytes
        + runtime.RetainedCompositionWorkBytes
        + runtime.RetainedOperationWorkBytes);

    private static NavigationMapCommitOperation ProcessShrinkingReplacement(
        PreparedNavigationMap large,
        PreparedNavigationMap small,
        long firstGuardLimit,
        out long firstGuardBytes)
    {
        var processor = new NavigationOperationProcessor(
            TrailblazerWorldContextSettings.Default.OperationLimits);
        var install = new NavigationMapCommitOperation(
            large,
            OverlayReplacementPolicy.Clear,
            operationSequence: 1,
            effectiveFrame: 1);
        processor.Admit(install).Should().BeTrue();
        AdvanceProcessor(processor, install, startFrame: 1);
        install.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        var replacement = new NavigationMapCommitOperation(
            small,
            OverlayReplacementPolicy.Clear,
            operationSequence: 2,
            effectiveFrame: 32);
        processor.Admit(replacement).Should().BeTrue();
        long captured = -1;
        bool first = true;
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        for (int frame = 32; frame < 64 && replacement.Receipt.Status == NavigationOperationStatus.Pending; frame++)
        {
            processor.ProcessFrame(
                frame,
                static (_, _, _, _) => NavigationCandidatePublication.Published,
                meter,
                (bytes, _) =>
                {
                    if (!first)
                        return true;
                    first = false;
                    captured = bytes;
                    return bytes <= firstGuardLimit;
                });
            meter.Reset();
        }
        firstGuardBytes = captured;
        return replacement;
    }

    private static NavigationMapCommitOperation ProcessShrinkingReplacement(
        PreparedNavigationMap large,
        PreparedNavigationMap small,
        long guardedLimit,
        int guardedCall,
        out long guardedBytes)
    {
        var processor = new NavigationOperationProcessor(
            TrailblazerWorldContextSettings.Default.OperationLimits);
        var install = new NavigationMapCommitOperation(
            large,
            OverlayReplacementPolicy.Clear,
            operationSequence: 1,
            effectiveFrame: 1);
        processor.Admit(install).Should().BeTrue();
        AdvanceProcessor(processor, install, startFrame: 1);
        var replacement = new NavigationMapCommitOperation(
            small,
            OverlayReplacementPolicy.Clear,
            operationSequence: 2,
            effectiveFrame: 32);
        processor.Admit(replacement).Should().BeTrue();
        long captured = -1;
        int call = 0;
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        for (int frame = 32; frame < 64 && replacement.Receipt.Status == NavigationOperationStatus.Pending; frame++)
        {
            processor.ProcessFrame(
                frame,
                static (_, _, _, _) => NavigationCandidatePublication.Published,
                meter,
                (bytes, _) =>
                {
                    call++;
                    if (call != guardedCall)
                        return true;
                    captured = bytes;
                    return bytes <= guardedLimit;
                });
            meter.Reset();
        }
        guardedBytes = captured;
        return replacement;
    }

    private static void AdvanceProcessor(
        NavigationOperationProcessor processor,
        NavigationMapCommitOperation operation,
        int startFrame)
    {
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        for (int frame = startFrame;
             frame < startFrame + 31 && operation.Receipt.Status == NavigationOperationStatus.Pending;
             frame++)
        {
            processor.ProcessFrame(
                frame,
                static (_, _, _, _) => NavigationCandidatePublication.Published,
                meter);
            meter.Reset();
        }
    }

    private static NavigationMapFoldWork FoldMap(
        NavigationOperationCandidate source,
        PreparedNavigationMap prepared,
        OverlayReplacementPolicy policy = OverlayReplacementPolicy.Clear)
    {
        TrailblazerWorldContextSettings settings = TrailblazerWorldContextSettings.Default;
        int corridorCapacity = settings.OperationLimits.MaxCorridorCells;
        var work = new NavigationMapFoldWork(
            source,
            prepared,
            policy,
            settings.OperationLimits,
            new GridCellPrism[corridorCapacity],
            new Vector3d[(corridorCapacity * 2) - 2],
            new NavigationCellAddress[corridorCapacity],
            new NavigationAddressStampSet(corridorCapacity));
        var meter = new MaintenanceWorkMeter(settings.MaintenanceBudget);
        for (int frame = 0; frame < 4_096; frame++)
        {
            if (work.Advance(meter, out NavigationOperationRejection rejection))
            {
                rejection.Should().Be(NavigationOperationRejection.None);
                return work;
            }
            rejection.Should().Be(NavigationOperationRejection.None);
            meter.Reset();
        }
        throw new Xunit.Sdk.XunitException("Map fold did not complete.");
    }

    private static NavigationOverlayFoldWork FoldOverlay(
        NavigationOperationCandidate source,
        NavigationOverlayTransaction transaction,
        long operationSequence)
    {
        TrailblazerWorldContextSettings settings = TrailblazerWorldContextSettings.Default;
        int corridorCapacity = settings.OperationLimits.MaxCorridorCells;
        var work = new NavigationOverlayFoldWork(
            source,
            transaction,
            operationSequence,
            settings.OperationLimits,
            new GridCellPrism[corridorCapacity],
            new Vector3d[(corridorCapacity * 2) - 2],
            new NavigationCellAddress[corridorCapacity],
            new NavigationAddressStampSet(corridorCapacity));
        var meter = new MaintenanceWorkMeter(settings.MaintenanceBudget);
        for (int frame = 0; frame < 4_096; frame++)
        {
            if (work.Advance(meter, out NavigationOperationRejection rejection))
            {
                rejection.Should().Be(NavigationOperationRejection.None);
                return work;
            }
            rejection.Should().Be(NavigationOperationRejection.None);
            meter.Reset();
        }
        throw new Xunit.Sdk.XunitException("Overlay fold did not complete.");
    }

    private static NavigationWorldGraph.StructuralPreparationWork PrepareStructural(
        NavigationWorldGraph source,
        NavigationOperationCandidate candidate,
        NavigationOperationFrameChange[] changes)
    {
        var work = new NavigationWorldGraph.StructuralPreparationWork(
            source,
            candidate,
            changes,
            changes.Length,
            PersistentStringMap<bool>.Empty.Set("map", true),
            version: source.GraphVersion + 1);
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        while (!work.Advance(meter))
            meter.Reset();
        return work;
    }

    private static PreparedNavigationMap PrepareMap(
        string mapId,
        int cellCount,
        long bakeVersion)
    {
        var configuration = new GridConfiguration(
            Vector3d.Zero,
            new Vector3d(cellCount - 1, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        var builder = new NavigationMapBuilder(mapId, binding);
        for (int x = 0; x < cellCount; x++)
            builder.AddCell(new VoxelIndex(x, 0, 0), Cell);
        return new PreparedNavigationMap(builder.Build(), bakeVersion);
    }
}
