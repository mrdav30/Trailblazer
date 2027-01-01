using System.Threading.Tasks;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

[Collection("PathingCollection")]
public sealed class NavigationMixedBatchTests
{
    private const string Map = "flight-corridor";
    private const int Budget = 65_536;
    private static readonly NavigationAreaPolicyKey Policy = new(Map, 1);
    private static readonly NavigationCellAddress Origin = new(Map, default);
    private static readonly NavigationCellAddress Bend = new(Map, new VoxelIndex(1, 0, 0));

    [Fact]
    public void OppositePrefixes_ShouldShareOnlyMutuallyExclusiveSlots()
    {
        const int count = 4;
        var coordinator = new NavigationQueryAdmissionCoordinator(count);
        var limits = NavigationQueryLimits.Default;
        for (int i = 0; i < count; i++)
        {
            var a = coordinator.GetRayBuffers(PathAlgorithm.AStar, i, limits);
            var f = coordinator.GetRayBuffers(PathAlgorithm.FlowField, count - 1 - i, limits);
            f.TraceScratch.Should().BeSameAs(a.TraceScratch);
            f.TraceIntervals.Should().BeSameAs(a.TraceIntervals);
            f.BodyTraceScratch.Should().BeSameAs(a.BodyTraceScratch);
            f.BodyTraceCells.Should().BeSameAs(a.BodyTraceCells);
            f.ChainRecords.Should().BeSameAs(a.ChainRecords);

            // Every earlier Flow worker can run at the same time as A* worker i.
            for (int j = 0; j < count - 1 - i; j++)
            {
                var active = coordinator.GetRayBuffers(PathAlgorithm.FlowField, j, limits);
                active.TraceScratch.Should().NotBeSameAs(a.TraceScratch);
                active.TraceIntervals.Should().NotBeSameAs(a.TraceIntervals);
                active.BodyTraceScratch.Should().NotBeSameAs(a.BodyTraceScratch);
                active.BodyTraceCells.Should().NotBeSameAs(a.BodyTraceCells);
                active.ChainRecords.Should().NotBeSameAs(a.ChainRecords);
            }
        }
    }

    [Fact]
    public void OverlappingBatches_ShouldKeepDistinctRoutesWhenTrimmedSlotsChangeAlgorithms()
    {
        var settings = PlanarSchedulingTestSettings.Create(NavigationSchedulingSettings.Default, concurrentQueries: 8);
        using var context = TrailblazerWorldContext.CreateOwned(settings: settings);
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(1, 0, 8),
            layout: new GridLayout(GridStorageKind.Sparse));
        var cells = new VoxelIndex[10];
        for (int z = 0; z <= 8; z++)
            cells[z + 1] = new VoxelIndex(1, 0, z);
        context.World.TryAddGrid(grid, cells, out _).Should().BeTrue();

        // Missing corner voxels rule out diagonal flight. Every path must pay
        // the half-unit enter cost at the bend, then travel z more unit edges.
        var map = new NavigationMapBuilder(Map, grid);
        foreach (var cell in cells)
            map.AddCell(cell, new NavigationCell(TraversalMedia.Gas, TraversalCapability.Fly, default,
                cell == Bend.Index ? Fixed64.Half : Fixed64.Zero, Fixed64.One, Fixed64.One));
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 2,
            new NavigationAreaPolicy(Policy, [new NavigationAreaRule(true, Fixed64.Zero)]), 1);

        // Swap destinations so the second use of every slot needs a fresh search.
        RunBatches(context.Pathing, flowGoals: [1, 2, 3], aStarGoals: [4, 5, 6, 7, 8]);
        RunBatches(context.Pathing, flowGoals: [4, 5, 6, 7, 8], aStarGoals: [1, 2, 3]);
    }

    private static void RunBatches(TrailblazerPathingService pathing, int[] flowGoals, int[] aStarGoals)
    {
        var store = pathing.NavigationGraphStore;
        var pins = new NavigationWorldGraphLease?[aStarGoals.Length];
        NavigationFlowBatchWork flowBatch;
        try
        {
            // Force Flow to trim its reservation after asking for all eight slots.
            store.TryAcquirePrefix(pins).Should().Be(pins.Length);
            var batch = Batch(PathAlgorithm.FlowField, [.. flowGoals, .. aStarGoals]);
            pathing.NavigationFlowAdmissionGate.Begin(batch, out flowBatch)
                .Should().Be(NavigationFlowQueryStatus.Pending);
        }
        finally
        {
            foreach (var pin in pins)
                pin?.Dispose();
        }
        using var flow = flowBatch;
        flow.AdmittedCount.Should().Be(flowGoals.Length);
        flow.GetStatus(flowGoals.Length).Should().Be(NavigationFlowQueryStatus.CapacityExceeded);
        pathing.NavigationAStarAdmissionGate.Begin(Batch(PathAlgorithm.AStar, aStarGoals), out var aStarBatch)
            .Should().Be(NavigationAStarQueryStatus.Pending);
        using var aStar = aStarBatch;
        aStar.AdmittedCount.Should().Be(aStarGoals.Length);
        store.ActiveLeaseCount.Should().Be(flowGoals.Length + aStarGoals.Length);

        for (int pass = 0; pass < 64 && !flow.IsAdmissionComplete; pass++)
            flow.AdvanceAdmission(Budget, Budget);
        for (int pass = 0; pass < 64 && !aStar.IsAdmissionComplete; pass++)
            aStar.AdvanceAdmission(Budget, Budget);
        flow.IsAdmissionComplete.Should().BeTrue();
        aStar.IsAdmissionComplete.Should().BeTrue();
        var options = new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken };
        Parallel.For(0, flowGoals.Length + aStarGoals.Length, options, worker =>
        {
            if (worker < flowGoals.Length)
                flow.AdvanceSearch(worker, Budget, Budget, Budget, Budget);
            else
                aStar.AdvanceSearch(worker - flowGoals.Length, Budget, Budget, Budget, Budget);
        });

        flow.PublishReadyPrefix(flowGoals.Length).Should().Be(flowGoals.Length);
        aStar.PublishReadyPrefix(aStarGoals.Length).Should().Be(aStarGoals.Length);
        for (int i = 0; i < flowGoals.Length; i++)
        {
            flow.GetStatus(i).Should().Be(NavigationFlowQueryStatus.Success);
            using var result = flow.TakeResult(i);
            result.ResolvedOrigin.Should().Be(Origin);
            result.PayloadLease.TryGetPayload(out var field).Should().Be(NavigationFlowFieldStatus.Success);
            field.Key.DestinationAddress.Should().Be(new NavigationCellAddress(Map, new VoxelIndex(1, 0, flowGoals[i])));
            field.TryGetNode(Origin, TraversalMedium.Gas, out var node).Should().BeTrue();
            node.SelectedEdge.Target.Should().Be(Bend);
            node.IntegrationCost.Should().Be((Fixed64)(1 + flowGoals[i]) + Fixed64.Half);
        }
        for (int i = 0; i < aStarGoals.Length; i++)
        {
            aStar.GetStatus(i).Should().Be(NavigationAStarQueryStatus.Success);
            using var result = aStar.TakeResult(i);
            var points = result.Payload.GuidePoints;
            points[0].Address.Should().Be(Origin);
            points[1].Address.Should().Be(Bend);
            points[^1].Address.Should().Be(new NavigationCellAddress(Map, new VoxelIndex(1, 0, aStarGoals[i])));
            result.Payload.Cost.Should().Be((Fixed64)(1 + aStarGoals[i]) + Fixed64.Half);
        }
    }

    private static PathQueryBatch Batch(PathAlgorithm algorithm, int[] goals)
    {
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Gas, TraversalCapability.Fly);
        var budget = new NavigationWorkBudget(Budget, Budget, Budget, Budget, Budget, 0, 0, 0, Budget, Budget, 0);
        var start = new NavigationEndpoint(Vector3d.Zero - Vector3d.Up * Fixed64.Quarter, Map);
        var items = new PathQueryBatchItem[goals.Length];
        for (int i = 0; i < goals.Length; i++)
        {
            var end = new NavigationEndpoint(new Vector3d(1, 0, goals[i]) - Vector3d.Up * Fixed64.Quarter, Map);
            items[i] = new PathQueryBatchItem(i, new PathQuery(start, end, profile, Policy,
                new TraversalIntent(TraversalMedium.Gas, TraversalMedia.Gas), algorithm, budget, allowTransitions: false));
        }
        return new PathQueryBatch(items, items.Length);
    }
}
