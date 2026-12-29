using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;
using Harness = Trailblazer.Tests.Pathing.Graph.NavigationAStarExitTestHarness;

namespace Trailblazer.Tests.Pathing.Graph;

[Collection("PathingCollection")]
public sealed class NavigationInteriorMotionTests
{
    private static readonly VoxelIndex Center = new(1, 0, 1);
    private static readonly GridConfiguration Ground = new(Vector3d.Zero, new Vector3d(3, 2, 3),
        topologyKind: GridTopologyKind.RectangularPrism, topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One),
        layout: new GridLayout(GridStorageKind.Sparse));

    private static NavigationGuideStatus Move(GridWorld world, NavigationWorldGraphStore store,
        NavigationWorldGraph graph, Vector3d start, Vector3d end, Fixed64? height = null,
        int probes = 1024, int prisms = 128, int intervals = 128, int pages = 32,
        NavigationImmediateRayWorkspace? workspace = null, NavigationRayChainConstraint constraint = default,
        string? preferredMapId = null)
    {
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.FromFraction(3, 8), height ?? Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var meter = new GuideSampleWorkMeter(new GuideSampleWorkBudget(probes, 128, 0, 128, prisms, intervals, 0));
        workspace ??= new NavigationImmediateRayWorkspace(4, pages, 32, 128, 128);
        return workspace.RunRay(world, store, graph, profile, Harness.Policy, TraversalMedium.Solid,
            start, end, constraint, ref meter, NavigationRayEndpointAllowance.Motion, preferredMapId);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    public void ShouldersRequireTheNeighborOnlyBeyondTangency(int dx, int dz)
    {
        using var world = new GridWorld();
        var neighbor = new VoxelIndex(Center.x + dx, Center.y, Center.z + dz);
        var low = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.Half);
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center, neighbor }, "lane", new[] { Harness.Cell, low });
        using var store = Harness.CreateStore(fixture.Graph);
        var start = Harness.GetFoot(fixture.Binding, Center);
        var direction = new Vector3d(dx, 0, dz);
        var tangent = start + direction * Fixed64.Eighth;
        var overhang = tangent + direction * Fixed64.MinIncrement;
        var workspace = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, start, tangent, workspace: workspace));
        Assert.Equal(NavigationGuideStatus.Success,
            Move(world, store, fixture.Graph, tangent, overhang, height: Fixed64.Half, workspace: workspace));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired,
            Move(world, store, fixture.Graph, tangent, overhang, workspace: workspace));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired,
            Move(world, store, fixture.Graph, overhang, tangent, workspace: workspace));
        var lowFoot = Harness.GetFoot(fixture.Binding, neighbor);
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, lowFoot, lowFoot));
    }

    [Fact]
    public void AShortStepStillNeedsTheFootprintLookupsPrismAndTrace()
    {
        using var world = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center, new VoxelIndex(2, 0, 1) }, "lane");
        var graph = fixture.Graph;
        using var store = Harness.CreateStore(graph);
        var start = Harness.GetFoot(fixture.Binding, Center);
        var end = start + Vector3d.Right * Fixed64.Quarter;
        var workspace = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, graph, start, end, workspace: workspace));
        int probes = workspace.WorkMeter.LookupProbes;
        Assert.True(probes > 1);
        Assert.Equal(0, workspace.WorkMeter.CoveredVoxelIntervals);
        Assert.Equal(NavigationGuideStatus.Success,
            Move(world, store, graph, start, end, probes: probes, prisms: 1, intervals: 1, workspace: workspace));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded,
            Move(world, store, graph, start, end, probes: probes - 1, workspace: workspace));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, Move(world, store, graph, start, end, probes: 0));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, Move(world, store, graph, start, end, prisms: 0));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, Move(world, store, graph, start, end, intervals: 0));
        Assert.Equal(NavigationGuideStatus.CapacityExceeded, Move(world, store, graph, start, end, pages: 0));
    }

    [Fact]
    public void RepeatedFloorChecksChargeTheOriginalWorkAndRecheckTheNewShoulder()
    {
        using var world = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "floor");
        using var store = Harness.CreateStore(fixture.Graph);
        var foot = Harness.GetFoot(fixture.Binding, Center);
        var near = foot + Vector3d.Right * Fixed64.Eighth;
        var warm = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, foot, near, workspace: warm));
        int required = warm.WorkMeter.LookupProbes;
        Assert.True(warm.MappingMemo.TryGet(Center, out var slot));
        Assert.Equal(required - 1, slot.VisibilityProbes);

        // Leave room for only part of the visibility query, then for the exact cost.
        for (int probes = required - 1; probes <= required; probes++)
        {
            var fresh = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
            var expected = Move(world, store, fixture.Graph, near, foot, probes: probes, workspace: fresh);
            Assert.Equal(probes == required ? NavigationGuideStatus.Success : NavigationGuideStatus.BudgetExceeded, expected);
            Assert.Equal(expected, Move(world, store, fixture.Graph, near, foot, probes: probes, workspace: warm));
            Assert.Equal(probes, warm.WorkMeter.LookupProbes);
            Assert.Equal(fresh.WorkMeter.TraceIntervals, warm.WorkMeter.TraceIntervals);
        }

        var overhang = near + Vector3d.Right * Fixed64.MinIncrement;
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired,
            Move(world, store, fixture.Graph, foot, overhang, workspace: warm));
    }

    [Fact]
    public void AWorldAtTheSameSequenceCannotBorrowFloorVisibility()
    {
        using var world = new GridWorld();
        using var other = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "floor");
        using var store = Harness.CreateStore(fixture.Graph);
        var foot = Harness.GetFoot(fixture.Binding, Center);
        var warm = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, foot, foot, workspace: warm));
        Assert.True(other.TryAddGrid(Ground, out _));
        Assert.Equal(world.ChangeSequence, other.ChangeSequence);
        Assert.Equal(NavigationGuideStatus.Stale, Move(other, store, fixture.Graph, foot, foot, workspace: warm));
    }

    [Theory]
    [InlineData(65535, 65535)]
    [InlineData(65536, 0)]
    [InlineData(65537, 0)]
    public void VisibilityChargesNeverTruncateToAFittingBudget(int probes, int stored)
    {
        using var world = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "floor");
        var memo = new NavigationRayMappingMemo();
        var graph = fixture.Graph;
        Assert.True(graph.TryGetNodeRef(0, Center, out var node));
        Assert.True(graph.TryGetSurfaceComponent(new NavigationCellAddress("floor", Center),
            TraversalMedium.Solid, out var component, out _));
        memo.Remember(Center, node, component, 0);
        memo.RememberVisibility(Center, probes);
        Assert.True(memo.TryGet(Center, out var slot));
        Assert.Equal(stored, slot.VisibilityProbes);
    }

    [Fact]
    public void NeitherEndpointCanHideAVerticalClearanceFailure()
    {
        using var world = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "floor");
        var graph = fixture.Graph;
        using var store = Harness.CreateStore(graph);
        var foot = Harness.GetFoot(fixture.Binding, Center);
        var raised = foot + Vector3d.Up * Fixed64.Quarter;
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, graph, foot, raised, height: Fixed64.Half));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, graph, foot, raised));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, graph, raised, foot));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired,
            Move(world, store, graph, foot, foot, height: Fixed64.One + Fixed64.MinIncrement));
    }

    [Fact]
    public void AnInteriorHintCannotSkipARequiredStartOrEndCell()
    {
        using var world = new GridWorld();
        var empty = new VoxelIndex(2, 0, 1);
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "sparse");
        using var store = Harness.CreateStore(fixture.Graph);
        var hole = Harness.GetFoot(fixture.Binding, empty);
        var near = Harness.GetFoot(fixture.Binding, Center) + Vector3d.Right * Fixed64.Quarter;
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, hole, hole));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, hole, near));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, near, hole));
        var before = near - Vector3d.Right * Fixed64.Half;
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, before, hole));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, hole, before));
    }

    [Fact]
    public void ARestrictedRayCannotUseTheUnrestrictedInteriorProof()
    {
        using var world = new GridWorld();
        var next = new VoxelIndex(2, 0, 1);
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center, next }, "lane");
        using var store = Harness.CreateStore(fixture.Graph);
        var foot = Harness.GetFoot(fixture.Binding, Center);
        var wrongSource = NavigationRayChainConstraint.SourceOnly(new NavigationCellAddress("lane", next));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired,
            Move(world, store, fixture.Graph, foot, foot, constraint: wrongSource));
    }

    [Fact]
    public void AClosedComponentInvalidatesBothAPinnedAndAFreshRay()
    {
        using var world = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "lane");
        var graph = fixture.Graph;
        using var store = Harness.CreateStore(graph);
        var foot = Harness.GetFoot(fixture.Binding, Center);
        var warm = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, graph, foot, foot, workspace: warm));
        Assert.True(graph.TryGetSurfaceComponent(new NavigationCellAddress("lane", Center),
            TraversalMedium.Solid, out var key, out _));
        var closed = graph.WithClosedStructuralComponents(NavigationSurfaceComponentKeySet.Empty.Add(key),
            false, graph.GraphVersion + 1);
        Assert.Equal(NavigationCandidatePublication.Published, store.TryPublish(closed));
        Assert.Equal(NavigationGuideStatus.Stale, Move(world, store, graph, foot, foot, workspace: warm));
        Assert.Equal(NavigationGuideStatus.Stale, Move(world, store, closed, foot, foot, workspace: warm));
    }

    [Fact]
    public void AnObstacleOrRemovedGridCannotBeClearedByThePublishedMapAlone()
    {
        using var world = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "lane");
        using var store = Harness.CreateStore(fixture.Graph);
        var foot = Harness.GetFoot(fixture.Binding, Center);
        var grid = world.ActiveGrids[0];
        var warm = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, foot, foot, workspace: warm));
        Assert.True(grid.TryGetVoxel(Center, out var voxel));
        Assert.True(grid.TryAddObstacle(voxel!, world.AllocateObstacleToken()));
        Assert.Equal(NavigationGuideStatus.Stale, Move(world, store, fixture.Graph, foot, foot, workspace: warm));
        Assert.True(world.TryRemoveGrid(0));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, foot, foot));
    }

    [Theory]
    [InlineData(HexOrientation.FlatTop)]
    [InlineData(HexOrientation.PointyTop)]
    public void AHexCornerInsideItsBoundingBoxStillRequiresTheActualFootprint(HexOrientation orientation)
    {
        using var world = new GridWorld();
        var grid = new GridConfiguration(Vector3d.Zero, Vector3d.Zero,
            topologyKind: GridTopologyKind.HexPrism, topologyMetrics: GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One, orientation),
            layout: new GridLayout(GridStorageKind.Sparse));
        var fixture = Harness.CreateSingleMap(world, grid, new VoxelIndex[] { default }, "hex");
        using var store = Harness.CreateStore(fixture.Graph);
        var foot = Harness.GetFoot(fixture.Binding, default);
        var corner = foot + new Vector3d(Fixed64.Half, default, Fixed64.Half);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, foot, foot));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, foot, corner));
    }

    [Fact]
    public void AHiddenFloorCannotAuthorizeTravelUnderAnUnmappedRegistration()
    {
        using var world = new GridWorld();
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center }, "lane");
        using var store = Harness.CreateStore(fixture.Graph);
        var foot = Harness.GetFoot(fixture.Binding, Center);
        var warm = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, foot, foot, workspace: warm));
        var center = foot + Vector3d.Up * Fixed64.Half;
        var mask = new GridRegistrationDefinition(new GridConfiguration(center, center), "mask", 1);
        Assert.True(world.TryRegisterGrid(mask, out _));
        Assert.True(world.MayHaveOverlappingRegistrations);
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, foot, foot, workspace: warm));
    }

    [Fact]
    public void ASinglePlanarMapDoesNotSupplySpatialGround()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var grid = context.World.ActiveGrids[0];
        Assert.True(grid.Configuration.TryNormalize(out var binding));
        var foot = Harness.GetFoot(binding, Center);
        var map = new NavigationMapBuilder("plane", binding)
            .SetPlanarLayer(NavigationMode2D.TopDown, 0, foot.Y).AddCell(Center, Harness.Cell).Build();
        GuidedPathTestScene.PublishMapAndPolicy(context, map, 1, OverlayReplacementPolicy.Clear, 1, Harness.Policy, 2);
        var store = context.Pathing.NavigationGraphStore;
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(context.World, store, store.Current, foot, foot));
        context.LateSimulate();
    }

    [Fact]
    public void AVisibleFootCannotAuthorizeAShoulderUnderAnotherGrid()
    {
        using var world = new GridWorld();
        var neighbor = new VoxelIndex(2, 0, 1);
        var fixture = Harness.CreateSingleMap(world, Ground, new[] { Center, neighbor }, "lane");
        using var store = Harness.CreateStore(fixture.Graph);
        var start = Harness.GetFoot(fixture.Binding, Center);
        var end = start + Vector3d.Right * Fixed64.Quarter;
        var center = Harness.GetFoot(fixture.Binding, neighbor) + Vector3d.Up * Fixed64.Half;
        var hole = new GridConfiguration(center, center, layout: new GridLayout(GridStorageKind.Sparse));
        Assert.True(world.TryRegisterGrid(new GridRegistrationDefinition(hole, "underlay", -1), out _));
        var workspace = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, start, end, workspace: workspace));
        Assert.Equal(0, workspace.WorkMeter.CoveredVoxelIntervals);
        int probes = workspace.WorkMeter.LookupProbes;
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, start, end, probes: probes));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, Move(world, store, fixture.Graph, start, end, probes: probes - 1));

        Assert.True(world.TryRegisterGrid(new GridRegistrationDefinition(hole, "mask", 1), out _));
        Assert.Equal(NavigationGuideStatus.Success, Move(world, store, fixture.Graph, start, start));
        Assert.Equal(NavigationGuideStatus.LocalRecoveryRequired, Move(world, store, fixture.Graph, start, end));
    }

    [Fact]
    public void ASecondMapStillAllowsABoundedInteriorProofOnTheNamedFloor()
    {
        using var fixture = Harness.CreateAutomaticSeam(stacked: false);
        using var store = Harness.CreateStore(fixture.Graph);
        var world = fixture.Context.World;
        var start = fixture.End;
        var end = start + Vector3d.Right * Fixed64.Quarter;
        var workspace = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success,
            Move(world, store, fixture.Graph, start, end, workspace: workspace, preferredMapId: "target"));
        Assert.Equal(0, workspace.WorkMeter.CoveredVoxelIntervals);
        int probes = workspace.WorkMeter.LookupProbes;
        Assert.Equal(NavigationGuideStatus.Success,
            Move(world, store, fixture.Graph, start, end, probes: probes, preferredMapId: "target"));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded,
            Move(world, store, fixture.Graph, start, end, probes: probes - 1, preferredMapId: "target"));
        // The admission map may already be behind us. The ordinary trace can still prove the step.
        Assert.Equal(NavigationGuideStatus.Success,
            Move(world, store, fixture.Graph, start, end, preferredMapId: "source"));
    }

    [Fact]
    public void CrossingASeamAboveAnUnderlayStillChecksBothMaps()
    {
        using var fixture = Harness.CreateAutomaticSeam(stacked: false);
        using var store = Harness.CreateStore(fixture.Graph);
        var world = fixture.Context.World;
        var underlay = new GridConfiguration(Vector3d.Zero, Vector3d.Right * 2,
            topologyMetrics: GridTopologyMetrics.Rectangular((Fixed64)2));
        Assert.True(world.TryRegisterGrid(new GridRegistrationDefinition(underlay, "underlay", -1), out _));

        var workspace = new NavigationImmediateRayWorkspace(4, 32, 32, 128, 128);
        Assert.Equal(NavigationGuideStatus.Success,
            Move(world, store, fixture.Graph, fixture.Start, fixture.End, workspace: workspace, preferredMapId: "source"));
        Assert.True(workspace.WorkMeter.VolumeUnionChecks > 0);
    }

    [Fact]
    public void TwoPublishedMapsRequireTheSeamBetweenThem()
    {
        using var fixture = Harness.CreateAutomaticSeam(stacked: false);
        using var store = Harness.CreateStore(fixture.Graph);
        Assert.Equal(NavigationGuideStatus.Success,
            Move(fixture.Context.World, store, fixture.Graph, fixture.Start, fixture.End));
    }
}
