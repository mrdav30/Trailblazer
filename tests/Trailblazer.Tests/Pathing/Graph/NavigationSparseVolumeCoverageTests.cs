using System.Collections.Generic;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

[Collection("PathingCollection")]
public sealed class NavigationSparseVolumeCoverageTests
{
    private const string Map = "sparse-volume";
    private static readonly NavigationAreaPolicyKey PolicyKey = new(Map, 1);
    private static readonly NavigationWorkBudget Budget = new(65_536, 65_536, 65_536, 65_536,
        65_536, 0, 0, 0, 65_536, 65_536, 0);

    [Theory]
    [InlineData(TraversalMedium.Gas, false)]
    [InlineData(TraversalMedium.Liquid, false)]
    [InlineData(TraversalMedium.Gas, true)]
    [InlineData(TraversalMedium.Liquid, true)]
    public void BentColumnSearchDistinguishesSparseHolesFromDisconnection(TraversalMedium medium, bool cutMiddleLayer)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(4, 2, 4),
            layout: new GridLayout(GridStorageKind.Sparse));
        var cells = new List<VoxelIndex>();
        for (int y = 0; y <= 2; y++)
        {
            if (cutMiddleLayer && y == 1)
                continue;
            cells.Add(new VoxelIndex(2, y, 2));
            cells.Add(new VoxelIndex(3, y, 2));
            cells.Add(new VoxelIndex(3, y, 3));
        }
        context.World.TryAddGrid(configuration, cells, out _).Should().BeTrue();
        TraversalMedia media = NavigationCell.ToMedia(medium);
        TraversalCapability capability = medium == TraversalMedium.Gas ? TraversalCapability.Fly : TraversalCapability.Swim;
        PublishDefault(context, configuration, media, capability);
        WaitForDefaultSlots(context, cells.Count);

        var bottom = new Vector3d(Fixed64.Two, -Fixed64.Quarter, Fixed64.Two);
        var top = new Vector3d(Fixed64.Two, Fixed64.Two - Fixed64.Quarter, Fixed64.Two);
        var expected = cutMiddleLayer ? NavigationGuideStatus.NoPath : NavigationGuideStatus.Success;

        AssertRoute(bottom, top);
        AssertRoute(top, bottom);

        void AssertRoute(Vector3d from, Vector3d to)
        {
            var aStar = Query(from, to, medium, capability, PathAlgorithm.AStar);
            var flow = Query(from, to, medium, capability, PathAlgorithm.FlowField);
            var aStarStatus = context.Guides.RequestGuide(aStar, out var aStarResult);
            using var aStarLease = aStarResult;
            var flowStatus = context.Guides.RequestFlowField(flow, out var flowResult);
            using var flowLease = flowResult;
            (aStarStatus, flowStatus).Should().Be((expected, expected));
        }
    }

    [Fact]
    public void FillingSparseCornerInvalidatesDetourAndEnablesShorterGuidance()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(1, 0, 1),
            layout: new GridLayout(GridStorageKind.Sparse));
        VoxelIndex[] cells = [default, new(1, 0, 0), new(1, 0, 1)];
        context.World.TryAddGrid(configuration, cells, out ushort grid).Should().BeTrue();
        PublishDefault(context, configuration, TraversalMedia.Gas, TraversalCapability.Fly);
        WaitForDefaultSlots(context, 3);
        var from = Vector3d.Zero - Vector3d.Up * Fixed64.Quarter;
        var to = new Vector3d(1, 0, 1) - Vector3d.Up * Fixed64.Quarter;
        var aStar = Query(from, to, TraversalMedium.Gas, TraversalCapability.Fly, PathAlgorithm.AStar);
        var flow = Query(from, to, TraversalMedium.Gas, TraversalCapability.Fly, PathAlgorithm.FlowField);
        context.Guides.RequestGuide(aStar, out var aStarResult).Should().Be(NavigationGuideStatus.Success);
        using var oldGuide = aStarResult!.Value;
        context.Guides.RequestFlowField(flow, out var flowResult).Should().Be(NavigationGuideStatus.Success);
        using var oldFlow = flowResult!.Value;
        oldGuide.TotalCost.Should().Be(Fixed64.Two);
        oldFlow.OriginIntegrationCost.Should().Be(Fixed64.Two);

        TestRequire.Grid(context, grid).TryAddVoxel(new VoxelIndex(0, 0, 1), out _).Should().BeTrue();
        WaitForDefaultSlots(context, 4);
        oldGuide.Status.Should().Be(NavigationGuideStatus.Stale);
        oldFlow.Status.Should().Be(NavigationGuideStatus.Stale);

        context.Guides.RequestGuide(aStar, out var newGuideResult).Should().Be(NavigationGuideStatus.Success);
        using var newGuide = newGuideResult!.Value;
        // A different goal builds a fresh field independently of the checked-out stale field.
        var reverseFlow = Query(to, from, TraversalMedium.Gas, TraversalCapability.Fly, PathAlgorithm.FlowField);
        context.Guides.RequestFlowField(reverseFlow, out var newFlowResult).Should().Be(NavigationGuideStatus.Success);
        using var newFlow = newFlowResult!.Value;
        Fixed64 diagonalCost = (to - from).Magnitude;
        newGuide.TotalCost.Should().Be(diagonalCost);
        newFlow.OriginIntegrationCost.Should().Be(diagonalCost);
    }

    [Fact]
    public void DefaultOverlayPreservesTheUneditedPartOfASparseCorridor()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(4, 0, 0),
            layout: new GridLayout(GridStorageKind.Sparse));
        VoxelIndex[] cells = [default, new(1, 0, 0), new(2, 0, 0), new(3, 0, 0), new(4, 0, 0)];
        context.World.TryAddGrid(configuration, cells, out _).Should().BeTrue();
        PublishDefault(context, configuration, TraversalMedia.Gas, TraversalCapability.Fly);
        WaitForDefaultSlots(context, cells.Length);
        var start = Vector3d.Zero - Vector3d.Up * Fixed64.Quarter;
        var end = start + Vector3d.Right * (Fixed64)4;
        var full = Query(start, end, TraversalMedium.Gas, TraversalCapability.Fly, PathAlgorithm.AStar);
        context.Guides.RequestGuide(full, out var initial).Should().Be(NavigationGuideStatus.Success);
        using var original = initial!.Value;

        Apply(NavigationCellOverlayOperation.Suppress(cells[1]), 3);
        original.Status.Should().Be(NavigationGuideStatus.Stale);
        var suffix = Query(start + Vector3d.Right * Fixed64.Two, end, TraversalMedium.Gas,
            TraversalCapability.Fly, PathAlgorithm.FlowField);
        context.Guides.RequestFlowField(suffix, out var remaining).Should().Be(NavigationGuideStatus.Success);
        using var field = remaining!.Value;
        field.OriginIntegrationCost.Should().Be(Fixed64.Two);
        context.Guides.RequestGuide(full, out var blocked).Should().Be(NavigationGuideStatus.NoPath);
        blocked.Should().BeNull();

        Apply(NavigationCellOverlayOperation.RevertToBake(cells[1]), 4);
        context.Guides.RequestGuide(full, out var restored).Should().Be(NavigationGuideStatus.Success);
        using var reopened = restored!.Value;
        reopened.TotalCost.Should().Be((Fixed64)4);
        original.Status.Should().Be(NavigationGuideStatus.Stale);

        void Apply(NavigationCellOverlayOperation change, long sequence)
        {
            var delta = new NavigationMapOverlayDelta(Map, cells: [change]);
            var operation = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
                new NavigationOverlayTransaction([delta])), sequence, context.FrameCount + 1);
            context.Pathing.Admit(operation).Should().BeTrue();
            GuidedPathTestScene.AdvanceUntilApplied(context, operation.Receipt);
        }
    }

    [Fact]
    public void AddingAnUnslottedCellInvalidatesTheCoverageStampWithoutChangingTheCellPage()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var configuration = new GridConfiguration(Vector3d.Zero, Vector3d.Right,
            layout: new GridLayout(GridStorageKind.Sparse));
        context.World.TryAddGrid(configuration, new[] { default(VoxelIndex) }, out ushort grid).Should().BeTrue();
        Publish(context, new NavigationMapBuilder(Map, configuration).AddCell(default,
            GuidedPathTestScene.Cell(TraversalMedia.Gas)).Build());

        using var before = context.Pathing.TryAcquireNavigationGraph()!;
        var ordinary = new GraphPageDependencyAddress(Map, 0);
        var unslotted = new GraphPageDependencyAddress(Map, GraphPageDependencyAddress.UnslottedCoveragePage);
        before.Graph.TryGetDependencyStamp(PolicyKey, [], [ordinary], out var cellProof).Should().BeTrue();
        before.Graph.TryGetDependencyStamp(PolicyKey, [], [unslotted], out var coverageProof).Should().BeTrue();
        var gap = new VoxelIndex(1, 0, 0);
        before.Graph.TryGetNodeRef(new NavigationCellAddress(Map, gap), out _).Should().BeFalse();

        TestRequire.Grid(context, grid).TryAddVoxel(gap, out _).Should().BeTrue();
        context.Simulate();

        using var updated = context.Pathing.TryAcquireNavigationGraph()!;
        updated.Graph.TryGetNodeRef(new NavigationCellAddress(Map, gap), out _).Should().BeFalse(
            "explicit-only publication does not allocate a semantic slot when an unauthored voxel appears");
        updated.Graph.IsDependencyCurrent(cellProof).Should().BeTrue();
        updated.Graph.IsDependencyCurrent(coverageProof).Should().BeFalse();
    }

    private static PathQuery Query(Vector3d from, Vector3d to, TraversalMedium medium, TraversalCapability capability,
        PathAlgorithm algorithm)
    {
        TraversalMedia media = NavigationCell.ToMedia(medium);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, media, capability);
        return new PathQuery(new NavigationEndpoint(from, Map), new NavigationEndpoint(to, Map), profile, PolicyKey,
            new TraversalIntent(medium, media), algorithm, Budget, allowTransitions: false, arrivalRadius: Fixed64.Zero);
    }

    private static void PublishDefault(TrailblazerWorldContext context, GridConfiguration configuration,
        TraversalMedia media, TraversalCapability capability)
    {
        var cell = new NavigationCell(media, capability, default, Fixed64.Zero, Fixed64.One, Fixed64.One);
        Publish(context, new NavigationMapBuilder(Map, configuration).SetDefaultCell(cell).Build());
    }

    private static void Publish(TrailblazerWorldContext context, NavigationMap map) =>
        GuidedPathTestScene.PublishMapAndPolicy(context, map, 1, OverlayReplacementPolicy.Clear, 2,
            new NavigationAreaPolicy(PolicyKey, [new NavigationAreaRule(true, Fixed64.Zero)]), 1);

    private static void WaitForDefaultSlots(TrailblazerWorldContext context, int count)
    {
        for (int frame = 0; frame < 16 && !IsReady(); frame++)
            context.Simulate();
        IsReady().Should().BeTrue();

        bool IsReady()
        {
            var map = context.Pathing.GetNavigationGraphDiagnostics().Maps[0];
            return map.IsMaterialized && map.DynamicSlotCount == count;
        }
    }
}
