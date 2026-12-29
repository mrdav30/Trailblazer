using System.Collections.Generic;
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

public sealed partial class NavigationSurfaceAStarTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void EqualDetours_ShouldKeepTheSelectedSideRegardlessOfAuthoringOrder(int rays)
    {
        // Both sides of the missing center cost four. The lower Z address wins the tie.
        VoxelIndex[] ring =
        {
            new(0, 0, 1), new(0, 0, 2), new(1, 0, 2), new(2, 0, 2),
            new(2, 0, 1), new(2, 0, 0), new(1, 0, 0), new(0, 0, 0)
        };
        NavigationAStarGuidePoint[] Route()
        {
            using var world = new GridWorld();
            GridConfiguration grid = new(Vector3d.Zero, new Vector3d(2, 2, 2),
                topologyKind: GridTopologyKind.RectangularPrism,
                topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One, (Fixed64)2, Fixed64.One),
                layout: new GridLayout(GridStorageKind.Sparse));
            var fixture = NavigationAStarExitTestHarness.CreateSingleMap(world, grid, ring, "ring");
            var query = CreateSimplificationQuery(fixture, new(0, 0, 1), new(2, 0, 1), rays);
            var result = NavigationAStarExitTestHarness.RunAStar(world, fixture.Graph, query);
            result.Status.Should().Be(NavigationSurfaceAStarStatus.Success);
            result.Cost.Should().Be((Fixed64)4);
            return result.Payload!.GuidePoints;
        }

        var forward = Route();
        forward.Should().Contain(point => point.Address.Index == new VoxelIndex(1, 0, 0));
        forward.Should().NotContain(point => point.Address.Index.z == 2);
        System.Array.Reverse(ring);
        Route().Should().Equal(forward);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Detour_ShouldResumeBothScansWithoutRepeatingAProbe(bool transpose)
    {
        using var world = new GridWorld();
        var fixture = CreateWall(world, transpose);
        using var store = CreateStore(fixture.Graph);
        VoxelIndex end = transpose ? new(5, 0, 9) : new(9, 0, 5);
        var query = CreateSimplificationQuery(fixture, new(1, 0, 1), end, 4, coveredVoxelIntervals: 185);

        (NavigationAStarPayload Route, int Nodes, int Lookups) Replay(bool sliced)
        {
            var workspace = new NavigationAStarWorkspace(1, 16, 18, 128, 128, 128, 128);
            using var admission = new NavigationQueryAdmissionWork(world, store, workspace.EndpointWorkspace,
                workspace.RayWorkspace, PathAlgorithm.AStar);
            admission.Begin(store.TryAcquire()!, query, TraversalMedium.Solid, TraversalMedia.Solid);
            admission.Advance(64, 16).Should().Be(NavigationQueryAdmissionStatus.Success);
            using var search = new NavigationSurfaceAStarWork(
                world, store, admission.Result, workspace, admission.RayWork, long.MaxValue);
            var meter = admission.Meter;
            int nodes = 0;
            int probes = 0;
            for (int i = 0; i < 512 && search.Status == NavigationSurfaceAStarStatus.Pending; i++)
            {
                if (sliced && (meter.SimplificationRays == 1 && probes < 4
                    || meter.SimplificationRays == 2 && probes < 9))
                {
                    // Pause before each probe or copied point. The second scan follows
                    // the two raw points across the lip of the opening.
                    int rays = meter.SimplificationRays;
                    var pause = new NavigationAcquisitionSlice(512);
                    search.Advance(ref pause).Should().Be(NavigationSurfaceAStarStatus.Pending);
                    pause.LookupRemaining.Should().Be(512);
                    var probe = new NavigationAcquisitionSlice(0, nodeStepLimit: 1);
                    search.Advance(ref probe).Should().Be(NavigationSurfaceAStarStatus.Pending);
                    meter.SimplificationRays.Should().Be(rays);
                    probe.NodeRemaining.Should().Be(0);
                    nodes++;
                    probes++;
                    continue;
                }
                int count = sliced ? 1 : 512;
                var slice = new NavigationAcquisitionSlice(512, 0, count, 512, 512);
                search.Advance(ref slice);
                nodes += count - slice.NodeRemaining;
            }
            search.Status.Should().Be(NavigationSurfaceAStarStatus.Success);
            meter.SimplificationRays.Should().Be(4);
            meter.CoveredVoxelIntervals.Should().Be(185);
            return (search.Result, nodes, meter.LookupProbes);
        }

        var whole = Replay(false);
        var resumed = Replay(true);
        resumed.Nodes.Should().Be(whole.Nodes);
        resumed.Lookups.Should().Be(whole.Lookups);
        resumed.Route.GuidePoints.Should().Equal(whole.Route.GuidePoints);
        resumed.Route.GuidePoints.Should().HaveCount(6);
        resumed.Route.Cost.Should().Be((Fixed64)20);
    }

    [Theory]
    [InlineData(0, 400, 41)]
    [InlineData(1, 400, 41)]
    [InlineData(2, 400, 22)]
    [InlineData(3, 400, 17)]
    [InlineData(4, 184, 17)]
    [InlineData(4, 185, 6)]
    [InlineData(4, 4096, 6)]
    [InlineData(64, 4096, 6)]
    public void Detour_ShouldPreserveAnUnprovedSuffix(int rays, int covered, int points)
    {
        // Four rays need exactly 185 covered addresses. More budget should
        // leave the chosen bends alone once both straight legs are proved.
        using var world = new GridWorld();
        var fixture = CreateWall(world);
        var query = CreateSimplificationQuery(fixture, new(1, 0, 1), new(9, 0, 5), rays,
            coveredVoxelIntervals: covered);
        var route = NavigationAStarExitTestHarness.RunAStar(world, fixture.Graph, query).Payload!;
        route.GuidePoints.Should().HaveCount(points);
        route.GuidePoints[^1].Address.Index.Should().Be(new VoxelIndex(9, 0, 5));
        route.Cost.Should().Be((Fixed64)20);
    }

    [Fact]
    public void Detour_ShouldRejectABlockedApproachToTheBend()
    {
        using var world = new GridWorld();
        var fixture = CreateWall(world, blockApproach: true);
        var query = CreateSimplificationQuery(fixture, new(1, 0, 1), new(9, 0, 5), 2, coveredVoxelIntervals: 400);
        var raw = CreateSimplificationQuery(fixture, new(1, 0, 1), new(9, 0, 5), 0, coveredVoxelIntervals: 400);
        var expected = NavigationAStarExitTestHarness.RunAStar(world, fixture.Graph, raw).Payload!;
        var actual = NavigationAStarExitTestHarness.RunAStar(world, fixture.Graph, query).Payload!;
        actual.GuidePoints.Should().Equal(expected.GuidePoints);
    }

    [Fact]
    public void Detour_ShouldAbandonTheScanWhenTheOpeningCloses()
    {
        using var world = new GridWorld();
        var fixture = CreateWall(world);
        using var store = CreateStore(fixture.Graph);
        var query = CreateSimplificationQuery(fixture, new(1, 0, 1), new(9, 0, 5), 4, coveredVoxelIntervals: 400);
        var workspace = new NavigationAStarWorkspace(1, 16, 18, 128, 128, 128, 128);
        using var admission = new NavigationQueryAdmissionWork(world, store, workspace.EndpointWorkspace,
            workspace.RayWorkspace, PathAlgorithm.AStar);
        admission.Begin(store.TryAcquire()!, query, TraversalMedium.Solid, TraversalMedia.Solid);
        admission.Advance(64, 16).Should().Be(NavigationQueryAdmissionStatus.Success);
        using var search = new NavigationSurfaceAStarWork(
            world, store, admission.Result, workspace, admission.RayWork, long.MaxValue);
        search.Advance(512, 512, 512, 512).Should().Be(NavigationSurfaceAStarStatus.Pending);
        admission.Meter.SimplificationRays.Should().Be(1);
        search.Advance(512, 1, 512, 512).Should().Be(NavigationSurfaceAStarStatus.Pending);

        var grid = world.ActiveGrids[fixture.Graph.GetInstance(0).GridIdentity.GridIndex];
        grid.TryGetVoxel(new VoxelIndex(4, 0, 9), out var gate).Should().BeTrue();
        grid.TryAddObstacle(gate!, world.AllocateObstacleToken()).Should().BeTrue();
        search.Advance(512, 512, 512, 512).Should().Be(NavigationSurfaceAStarStatus.Stale);
        admission.Meter.SimplificationRays.Should().Be(1);
    }

    [Theory]
    [InlineData(HexOrientation.FlatTop)]
    [InlineData(HexOrientation.PointyTop)]
    public void Detour_HexRouteShouldStillProveAnOrdinaryShortcut(HexOrientation orientation)
    {
        using var world = new GridWorld();
        VoxelIndex[] cells = { new(1, 0, 1), new(2, 0, 1), new(3, 0, 1) };
        GridConfiguration grid = new(Vector3d.Zero, new Vector3d(32, 2, 32),
            topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex((Fixed64)2, (Fixed64)2, orientation));
        var fixture = NavigationAStarExitTestHarness.CreateSingleMap(world, grid, cells, "hex");
        var query = CreateSimplificationQuery(fixture, cells[0], cells[2], 4);
        var result = NavigationAStarExitTestHarness.RunAStar(world, fixture.Graph, query);
        result.Status.Should().Be(NavigationSurfaceAStarStatus.Success);
        result.Payload!.GuidePoints.Should().HaveCount(2);
        result.Payload.GuidePoints[^1].Address.Index.Should().Be(cells[2]);
    }

    [Fact]
    public void Detour_SeamShouldKeepTheAddressOfEachEnd()
    {
        using var seam = NavigationAStarExitTestHarness.CreateAutomaticSeam(stacked: false);
        var raw = seam.CreateQuery(seam.DefaultProfile);
        var query = new PathQuery(raw.Start, raw.End, raw.Agent, raw.AreaPolicy, raw.Traversal,
            PathAlgorithm.AStar, new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 0, 0, 0, 128, 128, 4),
            allowTransitions: false);
        var result = NavigationAStarExitTestHarness.RunAStar(seam.Context.World, seam.Graph, query);
        result.Status.Should().Be(NavigationSurfaceAStarStatus.Success);
        result.Payload!.GuidePoints[0].Address.Should().Be(new NavigationCellAddress("source", default));
        result.Payload.GuidePoints[^1].Address.Should().Be(new NavigationCellAddress("target", default));
    }

    private static NavigationAStarExitTestHarness.GraphFixture CreateWall(
        GridWorld world, bool transpose = false, bool blockApproach = false)
    {
        var cells = new List<VoxelIndex>();
        for (int x = 0; x <= 10; x++)
        {
            for (int z = 0; z <= 10; z++)
            {
                if ((x >= 4 && x <= 6 && z < 9) || (blockApproach && x == 2 && z == 5))
                    continue;
                cells.Add(transpose ? new(z, 0, x) : new(x, 0, z));
            }
        }
        GridConfiguration grid = new(Vector3d.Zero, new Vector3d(10, 2, 10),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One, (Fixed64)2, Fixed64.One),
            layout: new GridLayout(GridStorageKind.Sparse));
        return NavigationAStarExitTestHarness.CreateSingleMap(world, grid, cells.ToArray(), "wall");
    }
}
