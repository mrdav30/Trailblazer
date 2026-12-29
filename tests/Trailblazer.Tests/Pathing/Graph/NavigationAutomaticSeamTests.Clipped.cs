using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationAutomaticSeamTests
{
    [Theory]
    [InlineData(true, 1, false)]
    [InlineData(false, 1, false)]
    [InlineData(true, 3, false)]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, true)]
    [InlineData(false, 3, true)]
    public void ComposedRayAdmitsOnlyItsDesignatedExteriorEndpoint(bool startOutside, int length, bool explicitPortal)
    {
        using var world = new GridWorld();
        GridConfiguration line = NavigationAStarExitTestHarness.RectangularLine(length);
        VoxelIndex[] cells = length == 1
            ? new VoxelIndex[] { default }
            : new VoxelIndex[] { default, new(1, 0, 0), new(2, 0, 0) };
        VoxelIndex source = startOutside ? cells[0] : cells[^1];
        VoxelIndex target = startOutside ? cells[^1] : cells[0];
        var fixture = explicitPortal
            ? NavigationAStarExitTestHarness.CreateExplicitMap(world, line, cells, "floor",
                new[] { new NavigationAStarExitTestHarness.ExplicitEdgeSpec("straight", source, target, Fixed64.One,
                    Fixed64.One, witnesses: new[] { cells[1] }) })
            : NavigationAStarExitTestHarness.CreateSingleMap(world, line, cells, "floor");
        world.TryRegisterGrid(new GridRegistrationDefinition(line, "underlay", -1), out _).Should().BeTrue();
        using var store = NavigationAStarExitTestHarness.CreateStore(fixture.Graph, 2);
        Vector3d outside = NavigationAStarExitTestHarness.GetFoot(fixture.Binding, cells[0]) - Vector3d.Right;
        Vector3d inside = NavigationAStarExitTestHarness.GetFoot(fixture.Binding, cells[^1]);
        var sourceAddress = new NavigationCellAddress(fixture.MapId, source);
        var targetAddress = new NavigationCellAddress(fixture.MapId, target);
        var constraint = startOutside
            ? NavigationRayChainConstraint.SeedAt(sourceAddress)
            : NavigationRayChainConstraint.FinishAt(targetAddress);
        if (explicitPortal)
        {
            fixture.Graph.TryGetNodeRef(sourceAddress, out var node).Should().BeTrue();
            var edges = fixture.Graph.EnumerateSurfaceEdges(node);
            int explicitOrdinal = -1;
            while (edges.MoveNext())
            {
                if (edges.Current.Kind == NavigationGraphEdgeKind.Explicit)
                {
                    explicitOrdinal = edges.CurrentOrdinal;
                    break;
                }
            }
            explicitOrdinal.Should().BeGreaterThanOrEqualTo(0);
            constraint = NavigationRayChainConstraint.SelectedEdge(sourceAddress, targetAddress, explicitOrdinal);
        }
        var allowance = startOutside ? NavigationRayEndpointAllowance.StartPrefix : NavigationRayEndpointAllowance.DestinationSuffix;
        Run(allowance).Should().Be(NavigationRayStatus.Success);
        Run(NavigationRayEndpointAllowance.None).Should().Be(NavigationRayStatus.Blocked);

        // Allow an unconstrained nearest ray to choose an inner cell. A mask covering the
        // mapped outer cell still belongs to the spatial corridor, in either direction.
        if (length > 1 && !explicitPortal)
        {
            var edge = new GridConfiguration(Vector3d.Zero, Vector3d.Zero, topologyMetrics: line.TopologyMetrics,
                layout: new GridLayout(GridStorageKind.Sparse));
            world.TryRegisterGrid(new GridRegistrationDefinition(edge, "edge-mask", 1), out ushort slot).Should().BeTrue();
            Run(allowance, default(NavigationRayChainConstraint)).Should().Be(NavigationRayStatus.Blocked,
                "a masked spatial cell cannot become part of the exterior prefix or suffix");
            Vector3d sharedFace = NavigationAStarExitTestHarness.GetFoot(fixture.Binding, cells[0]) + Vector3d.Right * Fixed64.Half;
            Run(allowance, default(NavigationRayChainConstraint), sharedFace, Fixed64.Zero)
                .Should().Be(NavigationRayStatus.Success, "a point agent can start or finish on the surviving side of the shared face");
            Run(allowance, default(NavigationRayChainConstraint), sharedFace, Fixed64.Quarter)
                .Should().Be(NavigationRayStatus.Blocked, "a finite footprint on the face requires the adjoining masked spatial cell");
            world.TryRemoveGrid(slot).Should().BeTrue();
        }

        Vector3d maskedCenter = length == 1 ? Vector3d.Zero : Vector3d.Right;
        var hole = new GridConfiguration(maskedCenter, maskedCenter,
            topologyMetrics: line.TopologyMetrics, layout: new GridLayout(GridStorageKind.Sparse));
        world.TryRegisterGrid(new GridRegistrationDefinition(hole, "unmapped-mask", 1), out _).Should().BeTrue();
        Run(allowance).Should().Be(NavigationRayStatus.Blocked);

        NavigationRayStatus Run(NavigationRayEndpointAllowance endpointAllowance, NavigationRayChainConstraint? required = null,
            Vector3d? exteriorPoint = null, Fixed64? radius = null)
        {
            Vector3d endpoint = exteriorPoint ?? outside;
            var profile = new NavigationAgentProfile(new KinematicBodyShape(radius ?? Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
                Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
            var work = new NavigationRayWork(new NavigationRayWorkspace(4, 16, 16, 64, 64));
            work.Begin(new NavigationRayRequest(world, store, fixture.Graph, profile, NavigationAStarExitTestHarness.Policy,
                TraversalMedium.Solid, startOutside ? endpoint : inside, startOutside ? inside : endpoint, endpointAllowance, required ?? constraint));
            return work.Advance(new NavigationWorkMeter(new NavigationWorkBudget(4096, 0, 0, 512, 512, 0, 0, 0, 64, 1024, 0)));
        }
    }
}
