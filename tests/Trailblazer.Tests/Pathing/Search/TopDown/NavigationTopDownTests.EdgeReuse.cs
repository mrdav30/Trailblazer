using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationTopDownTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void Route_RequiresFreshClearanceAfterLosingPermissionOrClosingThePass(PathAlgorithm algorithm)
    {
        using var context = CreateContext();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(2, 1, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        var start = new NavigationCellAddress("plane", new VoxelIndex(0, 1, 0));
        var pass = new VoxelIndex(1, 1, 0);
        var end = new NavigationCellAddress("plane", new VoxelIndex(2, 1, 0));
        var gate = new NavigationCell(TraversalMedia.Solid, TraversalCapability.Jump, default,
            Fixed64.Quarter, Fixed64.Two, Fixed64.Zero);
        Publish(context, TopDown("plane", grid).AddCell(start.Index, Open).AddCell(pass, gate)
            .AddCell(end.Index, Open).Build(), 2);

        var output = new NavigationCellAddress[3];
        Find(TraversalCapability.Jump, out var cold).Should().Be(NavigationGuideStatus.Success);
        cold.Should().Be(Fixed64.Two + Fixed64.Quarter);
        Find(TraversalCapability.Jump, out var warm).Should().Be(NavigationGuideStatus.Success);
        warm.Should().Be(cold);
        Find(TraversalCapability.None, out _).Should().Be(NavigationGuideStatus.NoPath);
        Find(TraversalCapability.Jump, out _).Should().Be(NavigationGuideStatus.Success);
        RouteOverlay(context, NavigationCellOverlayOperation.Suppress(pass), 3);
        Find(TraversalCapability.Jump, out _).Should().Be(NavigationGuideStatus.NoPath);

        NavigationGuideStatus Find(TraversalCapability capabilities, out Fixed64 cost) =>
            context.Pathing.FindTopDownRoute(start, end, Fixed64.Quarter, Policy.Key, TraversalMedium.Solid,
                capabilities, algorithm, RouteBudget(), output, out _, out cost);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("sequence")]
    [InlineData("map")]
    [InlineData("medium")]
    [InlineData("policy")]
    [InlineData("capabilities")]
    [InlineData("radius")]
    [InlineData("axis")]
    public void EdgeReuse_SeparatesPublicationsLayersAndProfiles(string change)
    {
        var cache = new NavigationPlanarEdgeCache();
        var start = RouteCell(0, 0);
        var end = RouteCell(1, 0);
        var meter = new NavigationWorkMeter(RouteBudget());
        var request = new NavigationPlanarRouteRequest(start, end, Fixed64.Quarter, Policy.Key,
            TraversalMedium.Gas, TraversalCapability.None, RouteBudget());
        cache.Bind(1, 2, 0, request, Fixed64.Zero);
        cache.Remember(17, 3, Fixed64.One);
        cache.Bind(1, 2, 0, request, Fixed64.Zero);
        cache.TryReplay(17, 3, meter, out _).Should().BeTrue();

        var next = new NavigationPlanarRouteRequest(start, end,
            change == "radius" ? Fixed64.Half : Fixed64.Quarter,
            change == "policy" ? new NavigationAreaPolicyKey("other", 1) : Policy.Key,
            change == "medium" ? TraversalMedium.Liquid : TraversalMedium.Gas,
            change == "capabilities" ? TraversalCapability.Jump : TraversalCapability.None, RouteBudget());
        cache.Bind(change == "version" ? 2 : 1, change == "sequence" ? 3UL : 2UL,
            change == "map" ? 1 : 0, next, change == "axis" ? Fixed64.One : Fixed64.Zero);
        cache.TryReplay(17, 3, meter, out _).Should().BeFalse();
    }

    [Fact]
    public void EdgeReuse_ChargesOnlyCompleteHitsAndEvictsCollidingPages()
    {
        var cache = new NavigationPlanarEdgeCache();
        var exact = new NavigationWorkMeter(RouteBudget(lookups: 1, covered: 2));
        var shortLookup = new NavigationWorkMeter(RouteBudget(lookups: 0, covered: 2));
        var shortCoverage = new NavigationWorkMeter(RouteBudget(lookups: 1, covered: 1));
        cache.Remember(0, 1, Fixed64.One);
        cache.TryReplay(0, 1, shortLookup, out _).Should().BeFalse();
        shortLookup.CoveredVoxelIntervals.Should().Be(0);
        cache.TryReplay(0, 1, shortCoverage, out _).Should().BeFalse();
        shortCoverage.LookupProbes.Should().Be(0);
        cache.TryReplay(0, 2, exact, out _).Should().BeFalse();
        cache.TryReplay(1024, 1, exact, out _).Should().BeFalse();
        cache.Remember(1025, 2, Fixed64.One);
        cache.TryReplay(1024, 1, exact, out _).Should().BeFalse();
        cache.TryReplay(0, 1, exact, out _).Should().BeFalse();
        cache.Remember(1026, 2, Fixed64.One + Fixed64.MinIncrement);
        cache.TryReplay(1026, 2, exact, out _).Should().BeFalse();
        cache.TryReplay(1025, 2, exact, out var length).Should().BeTrue();
        length.Should().Be(Fixed64.One);
        exact.LookupProbes.Should().Be(1);
        exact.CoveredVoxelIntervals.Should().Be(2);
    }
}
