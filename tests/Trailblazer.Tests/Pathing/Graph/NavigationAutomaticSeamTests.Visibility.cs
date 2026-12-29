using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Utility;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationAutomaticSeamTests
{
    [Theory]
    [InlineData(TraversalMedium.Solid, false, EndpointResolutionPolicy.Strict)]
    [InlineData(TraversalMedium.Solid, true, EndpointResolutionPolicy.Strict)]
    [InlineData(TraversalMedium.Solid, false, EndpointResolutionPolicy.NearestNavigable)]
    [InlineData(TraversalMedium.Gas, false, EndpointResolutionPolicy.Strict)]
    [InlineData(TraversalMedium.Liquid, false, EndpointResolutionPolicy.Strict)]
    public void MapQualifiedSpatialEndpointRequiresVisibleBodyEvenWhenNoEdgeIsTraversed(
        TraversalMedium medium, bool maskFlank, EndpointResolutionPolicy resolution)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var floor = new GridConfiguration(new Vector3d(-1, 0, -1), new Vector3d(1, 0, 1));
        context.World.TryRegisterGrid(new GridRegistrationDefinition(floor, "floor"), out ushort slot).Should().BeTrue();
        TraversalMedia media = NavigationCell.ToMedia(medium);
        var cell = new NavigationCell(media, TraversalCapability.None, default, Fixed64.Zero, (Fixed64)4, (Fixed64)4);
        var map = new NavigationMapBuilder("lower", floor).BindGridName("floor").SetDefaultCell(cell).Build();
        var install = AdmitMap(context, map, 1);
        var policy = new NavigationAreaPolicyCommitOperation(NavigationAStarExitTestHarness.Policy, 2, context.FrameCount + 1);
        context.Pathing.Admit(policy).Should().BeTrue();
        SimulateUntilTerminal(context, install.Receipt);
        SimulateUntilTerminal(context, policy.Receipt);
        AwaitMaterialization(context, map.MapId, context.World.ActiveGrids[slot].SpawnToken);

        var foot = Vector3d.Down * (medium == TraversalMedium.Solid ? Fixed64.Half : Fixed64.Quarter);
        var endpoint = new NavigationEndpoint(foot, map.MapId, resolution, Fixed64.Zero);
        Fixed64 radius = maskFlank ? Fixed64.FromFraction(5, 8) : Fixed64.Quarter;
        var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.Half, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, media, TraversalCapability.None);
        var budget = new NavigationWorkBudget(8192, 128, 128, 1024, 1024, 0, 0, 1024, 1024, 1024, 0);
        var query = new PathQuery(endpoint, endpoint, profile, NavigationAStarExitTestHarness.Policy.Key,
            new TraversalIntent(medium, media), PathAlgorithm.AStar, budget, allowTransitions: false);
        context.Guides.RequestGuide(query, out var before).Should().Be(NavigationGuideStatus.Success);
        before!.Value.Dispose();

        Vector3d maskCenter = maskFlank ? Vector3d.Right : Vector3d.Zero;
        var hole = new GridConfiguration(maskCenter, maskCenter, layout: new GridLayout(GridStorageKind.Sparse));
        context.World.TryRegisterGrid(new GridRegistrationDefinition(hole, "mask", 1), Array.Empty<VoxelIndex>(), out _)
            .Should().BeTrue();
        context.Simulate();
        AwaitMaterialization(context, map.MapId, context.World.ActiveGrids[slot].SpawnToken);
        context.Guides.RequestGuide(query, out var masked).Should().Be(NavigationGuideStatus.InvalidStart);
        masked.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StraightRayAcrossUnequalCeilings_UsesTheVisiblePortalWithABuriedUnderlay(bool reverse)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var tall = new GridConfiguration(Vector3d.Zero, Vector3d.Zero,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.Two, (Fixed64)3, Fixed64.Two));
        var beside = new Vector3d(2, -1, 0);
        var shortGrid = new GridConfiguration(beside, beside,
            topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.Two, Fixed64.One, Fixed64.Two));
        context.World.TryRegisterGrid(new GridRegistrationDefinition(tall, "tall", 1), out _).Should().BeTrue();
        context.World.TryRegisterGrid(new GridRegistrationDefinition(shortGrid, "low", 1), out _).Should().BeTrue();
        var first = AdmitMap(context, new NavigationMapBuilder("tall", tall).BindGridName("tall").AddCell(default, SeamCell).Build(), 1);
        var second = AdmitMap(context, new NavigationMapBuilder("low", shortGrid).BindGridName("low").AddCell(default, SeamCell).Build(), 2);
        var policy = new NavigationAreaPolicyCommitOperation(NavigationAStarExitTestHarness.Policy, 3, context.FrameCount + 1);
        context.Pathing.Admit(policy).Should().BeTrue();
        SimulateUntilTerminal(context, first.Receipt);
        SimulateUntilTerminal(context, second.Receipt);
        SimulateUntilTerminal(context, policy.Receipt);
        for (int frame = 0; frame < 512 && context.Pathing.NavigationGraphStore.Current.HasClosedStructuralScope; frame++)
            context.Simulate();
        context.Pathing.NavigationGraphStore.Current.HasClosedStructuralScope.Should().BeFalse();
        tall.TryNormalize(out var tallBinding).Should().BeTrue();
        shortGrid.TryNormalize(out var shortBinding).Should().BeTrue();
        var highFoot = NavigationAStarExitTestHarness.GetFoot(tallBinding, default);
        var lowFoot = NavigationAStarExitTestHarness.GetFoot(shortBinding, default);
        highFoot.Y.Should().Be(lowFoot.Y);
        var from = reverse ? lowFoot : highFoot;
        var to = reverse ? highFoot : lowFoot;
        var shape = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Zero),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var query = new PathQuery(new NavigationEndpoint(from), new NavigationEndpoint(to), shape,
            NavigationAStarExitTestHarness.Policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar, new NavigationWorkBudget(8192, 128, 128, 128, 128, 0, 0, 128, 128, 1024, 0), allowTransitions: false);
        var store = context.Pathing.NavigationGraphStore;
        NavigationRayRequest Step(int start, int end)
        {
            Vector3d At(int part) => from + (to - from) * Fixed64.FromFraction(part, 16);
            return new NavigationRayRequest(context.World, store, store.Current, shape,
                NavigationAStarExitTestHarness.Policy, TraversalMedium.Solid, At(start), At(end), NavigationRayEndpointAllowance.Motion);
        }

        NavigationRayStatus Motion(int start, int end, int pages = 2)
        {
            var ray = new NavigationRayWork(new NavigationRayWorkspace(4, pages, 32, 64, 64));
            ray.Begin(Step(start, end));
            return ray.Advance(new NavigationWorkMeter(query.Budget));
        }

        void AssertCrossing()
        {
            context.Guides.TryGetDirectHeading(query, from, out _).Should().Be(NavigationRayStatus.Success);
            Motion(0, 16).Should().Be(NavigationRayStatus.Success);
            // Slow steps straddle the opening with the body alone before and after the center crosses.
            Motion(6, 7).Should().Be(NavigationRayStatus.Success);
            Motion(9, 10).Should().Be(NavigationRayStatus.Success);
            context.Guides.RequestGuide(query, out var guide).Should().Be(NavigationGuideStatus.Success);
            guide!.Value.Dispose();
        }

        AssertCrossing();
        Motion(6, 7, pages: 1).Should().Be(NavigationRayStatus.CapacityExceeded);
        Motion(-6, -7).Should().Be(NavigationRayStatus.Blocked, "the opposite wall has no opening");
        var sample = new GuideSampleWorkMeter(new GuideSampleWorkBudget(8192, 128, 0, 128, 128, 128, 0));
        var ray = new NavigationRayWork(new NavigationRayWorkspace(4, 2, 32, 64, 64));
        ray.Begin(Step(6, 7));
        ray.Advance(ref sample).Should().Be(NavigationRayStatus.Success);
        int probes = 8192 - sample.GetCurrentNodeLookupAllowance();
        int portals = 128 - sample.GetPortalCheckAllowance();
        int prisms = 128 - sample.GetPrismCheckAllowance();
        NavigationRayStatus Sample(int lookupLimit, int portalLimit, int prismLimit)
        {
            var meter = new GuideSampleWorkMeter(new GuideSampleWorkBudget(lookupLimit, 128, 0, portalLimit, prismLimit, 128, 0));
            ray.Begin(Step(6, 7));
            return ray.Advance(ref meter);
        }
        Sample(probes, portals, prisms).Should().Be(NavigationRayStatus.Success);
        Sample(probes, portals - 1, prisms).Should().Be(NavigationRayStatus.BudgetExceeded);
        Sample(probes, portals, prisms - 1).Should().Be(NavigationRayStatus.BudgetExceeded);
        // The failed union, seam lookup and both visibility checks draw from the same allowance.
        for (int limit = 0; limit < probes; limit++)
            Sample(limit, portals, prisms).Should().Be(NavigationRayStatus.BudgetExceeded, "lookup limit was {0}", limit);

        context.World.TryRegisterGrid(new GridRegistrationDefinition(tall, "underlay", -1), out _).Should().BeTrue();
        AssertCrossing();
        context.World.TryRegisterGrid(new GridRegistrationDefinition(shortGrid, "unmapped", 3), out _).Should().BeTrue();
        context.Guides.TryGetDirectHeading(query, from, out _).Should().Be(NavigationRayStatus.Blocked);
        Motion(reverse ? 9 : 6, reverse ? 10 : 7).Should().Be(NavigationRayStatus.Blocked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturedCoverage_RequiresBudgetAndALiveGenerationWhenMappedByNavigation(bool replace)
    {
        using var world = new GridWorld();
        var lonely = new GridConfiguration(new Vector3d(5, 0, 0), new Vector3d(5, 0, 0));
        world.TryAddGrid(lonely, out ushort slot).Should().BeTrue();
        world.TryGetGrid(slot, out var grid).Should().BeTrue();
        var generation = new GridCoveredAddressGeneration(grid!.Configuration.ToGridKey(), slot, grid.SpawnToken, world.ChangeSequence);
        var layered = new GridConfiguration(Vector3d.Zero, Vector3d.Zero);
        world.TryRegisterGrid(new GridRegistrationDefinition(layered, "first", 1), out _).Should().BeTrue();
        world.TryRegisterGrid(new GridRegistrationDefinition(layered, "second", 2), out _).Should().BeTrue();
        var addressCursor = new GridCoveredAddressCursor(1);
        var addresses = new GridCoveredAddress[1];
        world.TryBeginCoveredAddresses(addressCursor, grid.BoundsMin, grid.BoundsMax, 1).Should().BeTrue();
        world.AdvanceCoveredAddresses(addressCursor, new[] { generation }, addresses, 16, 16, 1, out _, out _, out _, out int count);
        count.Should().Be(1);
        var scratch = new NavigationRayWorkspace(3, 4, 4, 8, 8);
        GridTracer.TraceIntervalsInto(world, grid.BoundsMin, grid.BoundsMax, scratch.TraceIntervals, scratch.TraceScratch,
            3, 8, 8, 32).IntervalCount.Should().Be(1);
        var interval = scratch.TraceIntervals[0];
        using var context = TrailblazerWorldContext.Attach(world);
        using var snapshot = context.Pathing.TryAcquireNavigationGraph()!;
        var graph = snapshot.Graph;
        var store = context.Pathing.NavigationGraphStore;
        var ray = new NavigationRayWork(scratch);
        var endpoint = new NavigationEndpointResolutionWork(world, store,
            new NavigationWorkMeter(new NavigationWorkBudget(replace ? 32 : 0, 1, 1, 1, 1, 0, 0, 1, 1, 1, 0)),
            new NavigationEndpointWorkspace(3, 4, 4), scratch, ray);
        endpoint.Begin(graph, new NavigationEndpoint(grid.BoundsMin), NavigationEndpointRole.Start,
            PathTestFactory.DefaultNavigationProfile, NavigationAStarExitTestHarness.Policy, TraversalMedia.Solid);
        ray.Begin(new NavigationRayRequest(world, store, graph, PathTestFactory.DefaultNavigationProfile,
            NavigationAStarExitTestHarness.Policy, TraversalMedium.Solid, grid.BoundsMin, grid.BoundsMax, NavigationRayEndpointAllowance.None));
        if (replace)
        {
            world.TryRemoveGrid(slot).Should().BeTrue();
            world.TryAddGrid(lonely, out ushort replacement).Should().BeTrue();
            replacement.Should().Be(slot);
        }
        var meter = new NavigationWorkMeter(new NavigationWorkBudget(replace ? 32 : 1, 1, 1, 1, 1, 0, 0, 1, 1, 1, 0));
        GuideSampleWorkMeter unused = default;
        int mapOrdinal = -1;
        ray.MapOne(0, interval, meter, ref unused, false, ref mapOrdinal).Should().Be(replace ? NavigationRayStatus.Stale : NavigationRayStatus.BudgetExceeded);
        endpoint.ConsiderCandidate(addresses[0]).Should().BeFalse();
        endpoint.Status.Should().Be(replace ? NavigationEndpointResolutionStatus.Stale : NavigationEndpointResolutionStatus.BudgetExceeded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RayCannotAcceptAnEndpointOrAnExplicitWitnessMaskedAfterIntervalCapture(bool crossesWitness)
    {
        using var world = new GridWorld();
        var cells = crossesWitness ? new VoxelIndex[] { default, new(1, 0, 0), new(2, 0, 0) } : new VoxelIndex[] { default };
        var floor = NavigationAStarExitTestHarness.RectangularLine(cells.Length);
        var fixture = crossesWitness
            ? NavigationAStarExitTestHarness.CreateExplicitMap(world, floor, cells, "floor",
                new[] { new NavigationAStarExitTestHarness.ExplicitEdgeSpec("bridge", cells[0], cells[^1],
                    Fixed64.One, Fixed64.One, witnesses: new[] { cells[1] }) })
            : NavigationAStarExitTestHarness.CreateSingleMap(world, floor, cells, "floor");
        using var store = NavigationAStarExitTestHarness.CreateStore(fixture.Graph);
        var start = NavigationAStarExitTestHarness.GetFoot(fixture.Binding, cells[0]);
        var end = NavigationAStarExitTestHarness.GetFoot(fixture.Binding, cells[^1]);
        var scratch = new NavigationRayWorkspace(4, 32, 32, 256, 256);
        var work = new NavigationRayWork(scratch);
        var constraint = default(NavigationRayChainConstraint);
        if (crossesWitness)
        {
            var first = new NavigationCellAddress(fixture.MapId, cells[0]);
            var last = new NavigationCellAddress(fixture.MapId, cells[^1]);
            fixture.Graph.TryGetNodeRef(first, out var source).Should().BeTrue();
            var edges = fixture.Graph.EnumerateSurfaceEdges(source);
            while (edges.MoveNext() && edges.Current.Kind != NavigationGraphEdgeKind.Explicit) { }
            edges.Current.Kind.Should().Be(NavigationGraphEdgeKind.Explicit);
            constraint = NavigationRayChainConstraint.SelectedEdge(first, last, edges.CurrentOrdinal);
        }
        work.Begin(new NavigationRayRequest(world, store, fixture.Graph, fixture.DefaultProfile,
            NavigationAStarExitTestHarness.Policy, TraversalMedium.Solid, start, end, NavigationRayEndpointAllowance.None, constraint));
        var report = GridTracer.TraceIntervalsInto(world, start, end, scratch.TraceIntervals, scratch.TraceScratch, 4, 256, 256, 4096);
        report.IntervalCount.Should().Be(cells.Length);
        var meter = new NavigationWorkMeter(new NavigationWorkBudget(4096, 0, 0, 512, 512, 0, 0, 0, 256, 256, 0));
        GuideSampleWorkMeter unused = default;
        int mapOrdinal = -1;
        for (int i = 0; i < report.IntervalCount; i++)
            work.MapOne(i, scratch.TraceIntervals[i], meter, ref unused, false, ref mapOrdinal).Should().Be(NavigationRayStatus.Pending);

        var maskedCenter = crossesWitness ? Vector3d.Right : Vector3d.Zero;
        var mask = new GridConfiguration(maskedCenter, maskedCenter,
            topologyMetrics: floor.TopologyMetrics, layout: new GridLayout(GridStorageKind.Sparse));
        world.TryRegisterGrid(new GridRegistrationDefinition(mask, "mask", 4), Array.Empty<VoxelIndex>(), out _).Should().BeTrue();
        work.EvaluateChain(meter, ref unused, false).Should().Be(NavigationRayStatus.Stale);
        meter.VolumeUnionChecks.Should().BeGreaterThan(0);
    }

    [Fact]
    public void SolidCorridor_ProvesEachRayLegAndRejectsAnUnmappedOpeningAtTheWideActorsFlank()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var floor = new GridConfiguration(new Vector3d(-1, 0, -1), new Vector3d(3, 0, 1));
        context.World.TryAddGrid(floor, out _).Should().BeTrue();
        var map = new NavigationMapBuilder("floor", floor).SetDefaultCell(SeamCell).Build();
        var publish = AdmitMap(context, map, 1);
        var policy = new NavigationAreaPolicyCommitOperation(NavigationAStarExitTestHarness.Policy, 2, context.FrameCount + 1);
        context.Pathing.Admit(policy).Should().BeTrue();
        SimulateUntilTerminal(context, publish.Receipt);
        SimulateUntilTerminal(context, policy.Receipt);
        var side = new Vector3d(1, 0, 1);
        var mask = new GridRegistrationDefinition(
            new GridConfiguration(side, side, layout: new GridLayout(GridStorageKind.Sparse)),
            "side-opening", 7);
        context.World.TryRegisterGrid(mask, Array.Empty<VoxelIndex>(), out ushort sideSlot).Should().BeTrue();
        var start = new NavigationEndpoint(NavigationAStarExitTestHarness.GetFoot(map.GridBinding, new VoxelIndex(1, 0, 1)));
        var end = new NavigationEndpoint(NavigationAStarExitTestHarness.GetFoot(map.GridBinding, new VoxelIndex(3, 0, 1)));

        PathQuery Query(Fixed64 radius, int maxCoveredIntervals = 8192, NavigationEndpoint? destination = null) =>
            new PathQuery(start, destination ?? end,
            new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.Half, Fixed64.Zero),
                Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None),
            NavigationAStarExitTestHarness.Policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar, new NavigationWorkBudget(32768, 256, 256, 4096, 4096, 0, 0, 1024, 4096, maxCoveredIntervals, 0),
            allowTransitions: false);
        // A lower-priority singleton overlaps the center of the ray. Both endpoints and
        // the narrow body remain inside the floor cell, with no edge or portal to cross.
        var underlayAt = new Vector3d(1, 0, 0);
        context.World.TryRegisterGrid(new GridRegistrationDefinition(new GridConfiguration(underlayAt, underlayAt),
            "underlay", -5), out _).Should().BeTrue();
        void FinishGridChanges()
        {
            context.Simulate();
            for (int frame = 0; frame < 512 && context.Pathing.NavigationGraphStore.Current.HasClosedStructuralScope; frame++)
                context.Simulate();
            context.Pathing.NavigationGraphStore.Current.HasClosedStructuralScope.Should().BeFalse();
        }
        FinishGridChanges();
        var middle = NavigationAStarExitTestHarness.GetFoot(map.GridBinding, new VoxelIndex(2, 0, 1));
        var offset = Vector3d.Right * Fixed64.FromFraction(1, 8);
        var shortEnd = new NavigationEndpoint(middle + offset);
        context.Guides.TryGetDirectHeading(Query(Fixed64.Quarter, destination: shortEnd), middle - offset, out _)
            .Should().Be(NavigationRayStatus.Success);
        var meter = context.Pathing.ImmediateRayWorkspace.WorkMeter;
        meter.VolumeUnionChecks.Should().Be(1);
        int allAddresses = meter.CoveredVoxelIntervals;
        context.Guides.TryGetDirectHeading(Query(Fixed64.Quarter, allAddresses - 1, shortEnd), middle - offset, out _)
            .Should().Be(NavigationRayStatus.BudgetExceeded);
        meter.VolumeUnionChecks.Should().Be(1);
        context.Guides.TryGetDirectHeading(Query(Fixed64.Quarter), start.Position, out _).Should().Be(NavigationRayStatus.Success);
        var scratch = new NavigationRayWorkspace(8, 32, 32, 256, 256);
        var ray = new NavigationRayWork(scratch);
        NavigationRayStatus Sample(int limit, out int consumed)
        {
            var sampleMeter = new GuideSampleWorkMeter(new GuideSampleWorkBudget(limit, 4096, 0, 4096, 4096, 4096, 0));
            var store = context.Pathing.NavigationGraphStore;
            ray.Begin(new NavigationRayRequest(context.World, store, store.Current, Query(Fixed64.Quarter).Agent,
                NavigationAStarExitTestHarness.Policy, TraversalMedium.Solid, start.Position, end.Position, NavigationRayEndpointAllowance.None));
            var status = ray.Advance(ref sampleMeter);
            consumed = limit - sampleMeter.GetCurrentNodeLookupAllowance();
            return status;
        }
        Sample(32_768, out int exactProbes).Should().Be(NavigationRayStatus.Success);
        Sample(exactProbes, out _).Should().Be(NavigationRayStatus.Success);
        Sample(exactProbes - 1, out _).Should().Be(NavigationRayStatus.BudgetExceeded);

        NavigationVolumeAnchorStatus Sweep(Fixed64 radius)
        {
            var graph = context.Pathing.NavigationGraphStore.Current;
            graph.TryGetNodeRef(new NavigationCellAddress("floor", new VoxelIndex(1, 0, 1)), out var from).Should().BeTrue();
            graph.TryGetNodeRef(new NavigationCellAddress("floor", new VoxelIndex(2, 0, 1)), out var to).Should().BeTrue();
            var query = Query(radius);
            var body = new NavigationVolumeAnchorEvaluator(context.World, graph, query.Agent, NavigationAStarExitTestHarness.Policy, scratch);
            return body.EvaluateSurfaceSegment(from, to, start.Position, middle, new NavigationWorkMeter(query.Budget), scratch.Dependencies);
        }
        var wide = Fixed64.FromFraction(5, 8);
        Sweep(Fixed64.Quarter).Should().Be(NavigationVolumeAnchorStatus.Success);
        Sweep(wide).Should().Be(NavigationVolumeAnchorStatus.Unavailable);
        context.Guides.TryGetDirectHeading(Query(wide), start.Position, out _).Should().Be(NavigationRayStatus.Blocked);
        context.Guides.RequestGuide(Query(wide), out _).Should().Be(NavigationGuideStatus.NoPath);

        context.World.TryRemoveGrid(sideSlot).Should().BeTrue();
        FinishGridChanges();
        Sweep(wide).Should().Be(NavigationVolumeAnchorStatus.Success);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnmappedMaskAcrossSolidMap_InvalidatesRetainedRoutesAndBlocksBothSearchDirections(bool sparseHole)
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var floor = new GridConfiguration(Vector3d.Zero, Vector3d.Right * (Fixed64)2);
        context.World.TryAddGrid(floor, out _).Should().BeTrue();
        var middle = new VoxelIndex(1, 0, 0);
        var end = new VoxelIndex(2, 0, 0);
        var map = new NavigationMapBuilder("floor", floor)
            .AddCell(default, SeamCell).AddCell(middle, SeamCell).AddCell(end, SeamCell).Build();
        var publish = AdmitMap(context, map, 1);
        var policy = new NavigationAreaPolicyCommitOperation(NavigationAStarExitTestHarness.Policy, 2, context.FrameCount + 1);
        context.Pathing.Admit(policy).Should().BeTrue();
        SimulateUntilTerminal(context, publish.Receipt);
        SimulateUntilTerminal(context, policy.Receipt);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var budget = new NavigationWorkBudget(8192, 128, 128, 1024, 1024, 0, 0, 1024, 1024, 1024, 0);

        PathQuery Query(PathAlgorithm algorithm, VoxelIndex start) => new PathQuery(
            new NavigationEndpoint(NavigationAStarExitTestHarness.GetFoot(map.GridBinding, start)),
            new NavigationEndpoint(NavigationAStarExitTestHarness.GetFoot(map.GridBinding, end)),
            profile, NavigationAStarExitTestHarness.Policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            algorithm, budget, allowTransitions: false);
        var astar = Query(PathAlgorithm.AStar, default);
        var flow = Query(PathAlgorithm.FlowField, default);
        context.Guides.RequestGuide(astar, out var route).Should().Be(NavigationGuideStatus.Success);
        context.Guides.RequestFlowField(flow, out var field).Should().Be(NavigationGuideStatus.Success);
        using var retainedRoute = route!.Value;
        using var retainedField = field!.Value;

        var overlay = new GridRegistrationDefinition(
            new GridConfiguration(Vector3d.Right, Vector3d.Right, layout: new GridLayout(GridStorageKind.Sparse)),
            "overlay", 8);
        context.World.TryRegisterGrid(overlay, sparseHole ? Array.Empty<VoxelIndex>() : new[] { default(VoxelIndex) }, out ushort mask)
            .Should().BeTrue();
        retainedRoute.Status.Should().Be(NavigationGuideStatus.Stale);
        retainedField.Status.Should().Be(NavigationGuideStatus.Stale);
        context.Guides.RequestGuide(astar, out _).Should().Be(NavigationGuideStatus.NoPath);
        context.Guides.RequestFlowField(flow, out _).Should().Be(NavigationGuideStatus.NoPath);
        context.Guides.RequestGuide(Query(PathAlgorithm.AStar, middle), out _).Should().Be(NavigationGuideStatus.InvalidStart);

        context.World.TryRemoveGrid(mask).Should().BeTrue();
        context.Guides.RequestGuide(astar, out var revealed).Should().Be(NavigationGuideStatus.Success);
        revealed!.Value.Dispose();
        retainedRoute.Status.Should().Be(NavigationGuideStatus.Stale);
    }
}
