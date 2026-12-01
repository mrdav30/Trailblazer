using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationAutomaticSeamTests
{
    [Fact]
    public void UnequalPortalCertificate_ShouldRequireTwoDeepEnoughRectanglesAndALateralOpening()
    {
        var rectangle = new GridConfiguration(Vector3d.Zero, Vector3d.Zero);
        var hex = new GridConfiguration(Vector3d.Zero, Vector3d.Zero, topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One));
        rectangle.TryNormalize(out var boxGrid).Should().BeTrue();
        hex.TryNormalize(out var hexGrid).Should().BeTrue();
        boxGrid.TryGetCellPrism(default, out var box).Should().BeTrue();
        hexGrid.TryGetCellPrism(default, out var honeycomb).Should().BeTrue();
        bool CanUse(GridCellPrism source, GridCellPrism target, Fixed64 radius,
            VoxelContactFaceKind face = VoxelContactFaceKind.Vertical, bool mixed = true) =>
            NavigationVolumeAnchorEvaluator.CanCertifyRectangularPortal(mixed, face, source, target, radius);
        CanUse(box, box, Fixed64.Half).Should().BeTrue();
        CanUse(box, box, Fixed64.Half, mixed: false).Should().BeFalse();
        CanUse(box, box, Fixed64.Half, VoxelContactFaceKind.Horizontal).Should().BeFalse();
        CanUse(honeycomb, box, Fixed64.Quarter).Should().BeFalse();
        CanUse(box, honeycomb, Fixed64.Quarter).Should().BeFalse();
        CanUse(box, box, Fixed64.Half + Fixed64.MinIncrement).Should().BeFalse();
    }

    [Fact]
    public void SurfaceRoute_ShouldPreserveTheProviderArithmeticOverflowResult()
    {
        var status = NavigationVolumeAnchorEvaluator.ClassifyTraceStatus(
            GridNavigationBodyTraceStatus.ArithmeticOverflow, 1, 1, 1, 1);
        NavigationSurfaceEdgeRouteWork.MapSurfaceProofFailure(status).Should().Be(NavigationSurfaceEdgeRouteStatus.CostOverflow);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("lookup")]
    [InlineData("capacity")]
    [InlineData("stale")]
    public void ComposedNativeEdge_ShouldReportTheActualSurfaceProofOutcome(string scenario)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var line = new GridConfiguration(Vector3d.Zero, Vector3d.Right);
        context.World.TryRegisterGrid(new GridRegistrationDefinition(line, "floor", 2), out ushort slot).Should().BeTrue();
        context.World.TryRegisterGrid(new GridRegistrationDefinition(line, "under"), out _).Should().BeTrue();
        var install = AdmitMap(context, new NavigationMapBuilder("route", line).BindGridName("floor").SetDefaultCell(SeamCell).Build(), 1);
        SimulateUntilTerminal(context, install.Receipt);
        AwaitMaterialization(context, "route", context.World.ActiveGrids[slot].SpawnToken);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        lease.Graph.TryGetMediumStateRef(new NavigationCellAddress("route", default), TraversalMedium.Solid, out var source)
            .Should().BeTrue();
        var workspace = new NavigationRayWorkspace(scenario == "capacity" ? 1 : 8, 64, 64, 128, 64);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var dispatcher = new NavigationTraversalEdgeEnumerator(context.World, lease.Graph, source, profile,
            NavigationAStarExitTestHarness.Policy, workspace, allowTransitions: false, emittedSurfaceOrdinal: -1);
        var meter = new NavigationWorkMeter(new NavigationWorkBudget(scenario == "lookup" ? 1 : 256,
            0, 0, 64, 64, 0, 0, 0, 64, 128, 0));
        if (scenario == "stale")
        {
            var grid = context.World.ActiveGrids[slot];
            grid.TryGetVoxel(default(VoxelIndex), out var voxel).Should().BeTrue();
            grid.TryAddObstacle(voxel!, context.World.AllocateObstacleToken()).Should().BeTrue();
        }
        int edges = 64, legs = 64;
        NavigationTraversalEdgeAdvanceStatus status;
        do
        {
            status = dispatcher.AdvanceOne(meter, workspace.Dependencies, ref edges, ref legs);
        } while (status == NavigationTraversalEdgeAdvanceStatus.Pending);
        status.Should().Be(scenario switch
        {
            "open" => NavigationTraversalEdgeAdvanceStatus.Edge,
            "lookup" => NavigationTraversalEdgeAdvanceStatus.BudgetExceeded,
            "capacity" => NavigationTraversalEdgeAdvanceStatus.CapacityExceeded,
            _ => NavigationTraversalEdgeAdvanceStatus.Stale
        });
    }
}
