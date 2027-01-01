using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedRegionRequiresANamedDestinationWithoutTransitions(bool transitions)
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road);
        var end = transitions ? road.End : new NavigationEndpoint(road.End.Position);
        var query = new PathQuery(road.Start, end, road.Agent, road.AreaPolicy, road.Traversal,
            road.Algorithm, road.Budget, transitions, arrivalRadius: road.ArrivalRadius);
        using var first = Schedule(context, query);
        using var next = Schedule(context, FromCell(query, 1));
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, next);
        Assert.Equal((Fixed64)3, a.Cost);
        Assert.Equal(Fixed64.Two, b.Cost);
        Assert.Equal(10, Diagnostics(context, road.Algorithm).EndpointCandidates);
    }

    [Fact]
    public void SharedRegionRechecksTheStartAndGoalsAfterAReaderSlotOpens()
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road);
        var leases = new RegionReader[context.Settings.QueryLimits.MaxAStarActivePayloadLeases];
        try
        {
            for (int i = 0; i < leases.Length; i++)
                leases[i] = AcquireRegion(context, road, false);

            var scheduler = context.Guides.Scheduler;
            var attempt = new NavigationAdmissionAttempt(null);
            Assert.Equal(NavigationGuideStatus.Pending, scheduler.Schedule(road, out var ticket,
                NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
            using var request = ticket!;
            for (int frame = 0; frame < 64 && request.Phase != NavigationGuideRequestPhase.WaitingForCapacity; frame++)
                context.Simulate();
            Assert.Equal(NavigationGuideRequestPhase.WaitingForCapacity, request.Phase);
            var diagnostics = Diagnostics(context, road.Algorithm);
            long before = diagnostics.EndpointCandidates;
            leases[0].Dispose();
            leases[0] = default;
            using var reader = TakeRegion(context, request);
            Assert.Equal((Fixed64)3, reader.Cost);
            Assert.Equal(5, diagnostics.EndpointCandidates - before);
        }
        finally
        {
            foreach (var lease in leases)
                lease.Dispose();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SharedRegionRescansWhenPublicationOrWorldChangesBetweenStarts(bool changeWorld, bool hole)
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road, hole: hole,
            pacing: new NavigationSchedulingSettings(operationStepLimit: 1));
        using var first = Schedule(context, road);
        using var next = Schedule(context, FromCell(road, 1));
        using var a = TakeRegion(context, first);
        Assert.Equal(NavigationGuideStatus.Pending, next.Status);
        if (changeWorld)
        {
            var layer = new GridConfiguration(new Vector3d(200, 0, 0), new Vector3d(201, 0, 0));
            Assert.True(context.World.TryAddGrid(layer, out _));
        }
        else
            RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));

        using var b = TakeRegion(context, next);
        Assert.Equal(changeWorld || hole ? NavigationGuideStatus.Stale : NavigationGuideStatus.Success, a.Status);
        Assert.Equal(Fixed64.Two, b.Cost);
        Assert.Equal(10, Diagnostics(context, road.Algorithm).EndpointCandidates);
    }

    [Theory]
    [InlineData(2, 64, 5, false)]
    [InlineData(3, 8, 1, false)]
    [InlineData(3, 6, 1, false)]
    [InlineData(3, 6, 1, true)]
    [InlineData(3, 10, 1, false)]
    [InlineData(3, 64, 1, false)]
    [InlineData(3, 6, 1, false, true)]
    [InlineData(3, 6, 1, true, true)]
    public void SharedRegionPreflightsCapacityAndResumesCopies(int pages, int lookups, int candidates, bool publish,
        bool hole = false)
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road, hole: hole);
        var store = context.Pathing.NavigationGraphStore;
        var workspace = new NavigationEndpointWorkspace(2, pages, 2, 8);
        var rays = new NavigationRayWorkspace(2, pages, 2, 16, 16);
        using var admission = new NavigationQueryAdmissionWork(context.World, store, workspace, rays, road.Algorithm);
        var window = new NavigationRegionWindow();
        for (int i = 0; i < 2; i++)
        {
            var query = FromCell(road, i);
            admission.Begin(store.TryAcquire()!, query, TraversalMedium.Solid, TraversalMedia.Solid);
            window.Select(query, 2);
            var slice = new NavigationAcquisitionSlice(i == 0 ? 64 : lookups, 8);
            admission.Advance(ref slice, window.Selected);
            if (i == 1 && lookups < 64)
            {
                Assert.Equal(NavigationQueryAdmissionStatus.Pending, admission.Status);
                int spent = lookups - slice.LookupRemaining;
                if (publish)
                {
                    RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
                    window.CheckPublication(context);
                }
                slice = new NavigationAcquisitionSlice(64, 8);
                admission.Advance(ref slice, window.Selected);
                if (publish)
                {
                    Assert.Equal(NavigationQueryAdmissionStatus.Stale, admission.Status);
                    Assert.Equal(0, store.ActiveLeaseCount);
                    return;
                }
                // Charge each goal, two pages and one component once.
                Assert.Equal(admission.Meter.LookupProbes + (hole ? 6 : 7), spent + 64 - slice.LookupRemaining);
            }
            Assert.Equal(NavigationQueryAdmissionStatus.Success, admission.Status);
            using var result = admission.Result;
            // The reader already touched page zero. A conservative miss still
            // fits two pages after normal first-touch deduplication.
            Assert.Equal(i == 0 ? 5 : candidates, admission.Meter.EndpointCandidates);
            Assert.Equal(hole ? 3 : 4, result.Goals.Count);
            Assert.True(result.RequiresWorldStamp);
            Assert.Equal(hole, result.RequiresGraphVersion);
            for (int goal = 0; goal < result.Goals.Count; goal++)
                Assert.Equal(new NavigationCellAddress("road", new VoxelIndex(63 + goal, 0, 0)), result.Goals[goal].Address);
            Assert.Equal(2, workspace.PageCount);
            Assert.Equal(1, workspace.ComponentCount);
            admission.Dispose();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void SharedRegionWithAMissingSlotKeepsEachGuideBoundToTheGraph(PathAlgorithm algorithm, bool sparse)
    {
        using var context = CreateRegionWorld(algorithm, out var road, hole: true, sparse: sparse);
        // Start beyond the first field and change the budget so the second
        // build must carry its own dependencies, even for Flow.
        var follower = new PathQuery(FromCell(road, -1).Start, road.End, road.Agent, road.AreaPolicy,
            road.Traversal, algorithm, new NavigationWorkBudget(4095, 128, 128, 1024, 128, 0, 0, 0, 256, 256, 0),
            false, arrivalRadius: road.ArrivalRadius);
        using var first = Schedule(context, road);
        using var next = Schedule(context, follower);
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, next);
        Assert.Equal((Fixed64)3, a.Cost);
        Assert.Equal((Fixed64)4, b.Cost);
        var work = Diagnostics(context, algorithm);
        Assert.Equal(2, work.BuildStarts);
        Assert.Equal(6, work.EndpointCandidates);

        RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
        Assert.Equal(NavigationGuideStatus.Stale, a.Status);
        Assert.Equal(NavigationGuideStatus.Stale, b.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedRegionRechecksMissingSlotsWhenTheMapChanges(bool insert)
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road, hole: true,
            pacing: new NavigationSchedulingSettings(operationStepLimit: 1));
        using var first = Schedule(context, road);
        using var next = Schedule(context, FromCell(road, insert ? 6 : 1));
        using var a = TakeRegion(context, first);
        Assert.Equal(NavigationGuideStatus.Pending, next.Status);
        RegionEdit(context, "road", insert
            ? NavigationCellOverlayOperation.Set(new VoxelIndex(66, 0, 0), GuidedPathTestScene.Cell(TraversalMedia.Solid))
            : NavigationCellOverlayOperation.Suppress(new VoxelIndex(63, 0, 0)));
        Assert.Equal(NavigationGuideStatus.Stale, a.Status);
        for (int frame = 0; frame < 64 && next.Status == NavigationGuideStatus.Pending; frame++)
            context.Simulate();
        Assert.Equal(insert ? NavigationGuideStatus.Success : NavigationGuideStatus.NoPath, next.Status);
        Assert.Equal(10, Diagnostics(context, road.Algorithm).EndpointCandidates);
        if (insert)
        {
            using var b = TakeRegion(context, next);
            Assert.Equal(Fixed64.Zero, b.Cost);
        }
    }

    [Fact]
    public void SharedRegionSkipsLayeredScans()
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road);
        var layer = new GridConfiguration(new Vector3d(200, 0, 0), new Vector3d(201, 0, 0));
        Assert.True(context.World.TryRegisterGrid(new GridRegistrationDefinition(layer, "lower", 1), out _));
        Assert.True(context.World.TryRegisterGrid(new GridRegistrationDefinition(layer, "upper", 2), out _));
        context.Simulate();
        context.LateSimulate();
        using var first = Schedule(context, road);
        using var next = Schedule(context, FromCell(road, 1));
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, next);
        Assert.Equal(10, Diagnostics(context, road.Algorithm).EndpointCandidates);
        Assert.Equal(Fixed64.Two, b.Cost);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(32)]
    public void SharedRegionDoesNotSpendTheLastLookupOnAnOutputThatMustWait(int slice)
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road, hole: true,
            pacing: new NavigationSchedulingSettings(endpointCandidateStepLimit: slice));
        using var first = Schedule(context, Single(road.End, 4096));
        using var second = Schedule(context, Single(road.End, 4096));
        // Eight probes cover policy, two generation lookups per endpoint,
        // the start and two end addresses. Cell 66 has no map slot.
        var hole = new NavigationEndpoint(road.End.Position + new Vector3d(1, 0, 0), "road");
        using var next = Schedule(context, Single(hole, 8));
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, second);
        for (int frame = 0; frame < 64 && next.Status == NavigationGuideStatus.Pending; frame++)
            context.Simulate();
        Assert.Equal(NavigationGuideStatus.InvalidEnd, next.Status);

        PathQuery Single(NavigationEndpoint end, int lookups) => new(road.Start, end, road.Agent, road.AreaPolicy,
            road.Traversal, road.Algorithm, new NavigationWorkBudget(lookups, 8, 128, 1024, 128, 0, 0, 0, 256, 256, 0),
            false, arrivalRadius: Fixed64.Quarter);
    }

    [Theory]
    [InlineData(HexOrientation.PointyTop, 1)]
    [InlineData(HexOrientation.FlatTop, 1)]
    [InlineData(HexOrientation.PointyTop, 34)]
    [InlineData(HexOrientation.FlatTop, 34)]
    [InlineData(HexOrientation.PointyTop, 512, true)]
    [InlineData(HexOrientation.FlatTop, 512, true)]
    public void SharedRegionPreservesTightHexProbeLimits(HexOrientation orientation, int lookups, bool wide = false)
    {
        using var context = TrailblazerWorldContext.CreateOwned(settings:
            PlanarSchedulingTestSettings.Create(new NavigationSchedulingSettings(lookupStepLimit: lookups)));
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(16, 2, 16),
            topologyKind: GridTopologyKind.HexPrism, topologyMetrics: GridTopologyMetrics.Hex(
                Fixed64.Two, Fixed64.Two, orientation));
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var index = new VoxelIndex(binding.Width / 2, 0, binding.Length / 2);
        var builder = new NavigationMapBuilder("hex", binding)
            .AddCell(index, GuidedPathTestScene.Cell(TraversalMedia.Solid));
        var policy = new NavigationAreaPolicyKey("walk", 1);
        GuidedPathTestScene.PublishMapAndPolicy(context, builder.Build(), 1, OverlayReplacementPolicy.Clear,
            1, new NavigationAreaPolicy(policy, [new NavigationAreaRule(true, Fixed64.Zero)]), 2);
        var agent = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var end = new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, index), "hex");
        // The wider box visits seven columns on two layers. Only the
        // center on the lower layer has a slot. Each reader pays one start.
        int required = wide ? 15 : 2;
        using var leader = Schedule(context, Query(16));
        using var tight = Schedule(context, Query(required));
        using var reader = Schedule(context, Query(wide ? 32 : 8));
        using var a = TakeRegion(context, leader);
        using var b = TakeRegion(context, tight);
        using var c = TakeRegion(context, reader);
        Assert.Equal(Fixed64.Zero, a.Cost);
        Assert.Equal(a.Cost, b.Cost);
        Assert.Equal(a.Cost, c.Cost);
        // Neither an exact candidate budget nor a frame boundary
        // prevents completing the trailing, non-output hex probes.
        Assert.Equal(lookups == 1 ? required * 3 : required + 2, Diagnostics(context, PathAlgorithm.AStar).EndpointCandidates);

        PathQuery Query(int candidates) => new(end, end, agent, policy,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
            new NavigationWorkBudget(512, candidates, 128, 1024, 128, 0, 0, 0, 256, 256, 0), false,
            arrivalRadius: wide ? (Fixed64)3 : Fixed64.Quarter);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SharedRegionKeepsOppositeApproachesIndependentAndExpiresAtIdle(PathAlgorithm algorithm)
    {
        using var context = CreateRegionWorld(algorithm, out var road,
            pacing: new NavigationSchedulingSettings(endpointCandidateStepLimit: 1));
        var center = new NavigationEndpoint(road.End.Position - new Vector3d(2, 0, 0), "road");
        var region = new PathQuery(road.Start, center, road.Agent, road.AreaPolicy, road.Traversal,
            algorithm, road.Budget, false, arrivalRadius: Fixed64.One);
        var diagnostics = Diagnostics(context, algorithm);

        for (int wave = 0; wave < 2; wave++)
        {
            long before = diagnostics.EndpointCandidates;
            using var left = Schedule(context, FromCell(region, -1));
            using var right = Schedule(context, FromCell(region, 6));
            using var first = TakeRegion(context, left);
            using var second = TakeRegion(context, right);
            // Each actor proves its own start. Only one scan visits the three goals at 62, 63 and 64.
            Assert.Equal(5, diagnostics.EndpointCandidates - before);
            Assert.Equal((Fixed64)3, first.Cost);
            Assert.Equal(Fixed64.Two, second.Cost);
            if (wave == 1)
            {
                RegionEdit(context, "road", NavigationCellOverlayOperation.Suppress(new VoxelIndex(62, 0, 0)));
                Assert.Equal(NavigationGuideStatus.Stale, first.Status);
                Assert.Equal(NavigationGuideStatus.Stale, second.Status);
            }
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SharedRegionKeepsRejectedReadsAfterItsLeaderIsAbandoned(PathAlgorithm algorithm)
    {
        using var context = CreateRegionWorld(algorithm, out var road, lowCeiling: true,
            pacing: new NavigationSchedulingSettings(operationStepLimit: 1));
        using var leader = Schedule(context, road);
        using var follower = Schedule(context, FromCell(road, 1));
        Complete(context, leader);
        Assert.Equal(NavigationGuideStatus.Pending, follower.Status);
        leader.Dispose();

        // A second world's identically named map admits 66. Its scan must neither borrow
        // the first world's low ceiling nor evict the proof still needed by the follower.
        using var other = CreateRegionWorld(algorithm, out var open);
        using var visitor = AcquireRegion(other, FromCell(open, 6), true);
        Assert.Equal(Fixed64.Zero, visitor.Cost);
        Assert.Equal(5, Diagnostics(other, algorithm).EndpointCandidates);
        using var reader = TakeRegion(context, follower);
        Assert.Equal(Fixed64.Two, reader.Cost);
        Assert.Equal(6, Diagnostics(context, algorithm).EndpointCandidates);

        // Both routes stop at 63, but the next page was read to reject the low ceiling.
        RegionEdit(context, "road", NavigationCellOverlayOperation.Set(new VoxelIndex(64, 0, 0),
            GuidedPathTestScene.Cell(TraversalMedia.Solid)));
        Assert.Equal(NavigationGuideStatus.Stale, reader.Status);
        Assert.Equal(NavigationGuideStatus.Success, visitor.Status);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void SharedRegionChargesTheFullLogicalBudgetOfEachOrder(PathAlgorithm algorithm, bool hole)
    {
        using var context = CreateRegionWorld(algorithm, out var query, hole: hole);
        // One start and the four in-bounds destination addresses (63 through 66).
        using var leader = Schedule(context, query);
        using var shortScan = Schedule(context, Limited(4096, 4));
        // One policy lookup, two for each generation (discovery and binding), five addresses.
        const int admissionLookups = 1 + 2 * 2 + 5;
        using var shortLookup = Schedule(context, Limited(admissionLookups - 1, 5));
        using var enough = Schedule(context, Limited(4096, 5));
        using var first = TakeRegion(context, leader);
        using var last = TakeRegion(context, enough);
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, shortScan.Status);
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, shortLookup.Status);
        Assert.Equal((Fixed64)3, first.Cost);
        Assert.Equal(first.Cost, last.Cost);

        PathQuery Limited(int lookups, int candidates) =>
            new(query.Start, query.End, query.Agent, query.AreaPolicy, query.Traversal, algorithm,
                new NavigationWorkBudget(lookups, candidates, 128, 1024, 128, 0, 0, 0, 256, 256, 0),
                false, arrivalRadius: query.ArrivalRadius);
    }

    [Fact]
    public void SharedRegionExpiresForALateFollowerEvenWhenItJoinsTheNextCohort()
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road,
            pacing: new NavigationSchedulingSettings(operationStepLimit: 1));
        var nearer = FromCell(road, 1);
        using var first = Schedule(context, road);
        using var next = Schedule(context, nearer);
        using var a = TakeRegion(context, first);
        Assert.Equal(NavigationGuideStatus.Pending, next.Status);

        // Both nearer walkers join the same A* build. Only the first was in the
        // original destination scan's frozen queue when that scan was captured.
        using var late = Schedule(context, nearer);
        using var last = Schedule(context, FromCell(road, 2));
        using var b = TakeRegion(context, next);
        using var c = TakeRegion(context, late);
        using var d = TakeRegion(context, last);
        Assert.Equal((Fixed64)3, a.Cost);
        Assert.Equal(Fixed64.Two, b.Cost);
        Assert.Equal(b.Cost, c.Cost);
        var work = Diagnostics(context, road.Algorithm);
        Assert.Equal(1, work.SharedFollowerCheckouts);
        Assert.Equal(Fixed64.One, d.Cost);
        Assert.Equal(4 + 4 + 4 + 4, work.EndpointCandidates);
    }

    [Fact]
    public void AlternatingRegionRadiiReuseSeparateScansWithoutSharingAWinner()
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var wide,
            pacing: new NavigationSchedulingSettings(operationStepLimit: 1));
        var narrow = new PathQuery(wide.Start, wide.End, wide.Agent, wide.AreaPolicy, wide.Traversal,
            wide.Algorithm, wide.Budget, false, arrivalRadius: Fixed64.One);
        using var first = Schedule(context, wide);
        using var second = Schedule(context, narrow);
        using var third = Schedule(context, FromCell(wide, 1));
        using var fourth = Schedule(context, FromCell(narrow, 1));
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, second);
        using var c = TakeRegion(context, third);
        context.Simulate();
        using var d = TakeRegion(context, fourth);
        Assert.Equal((Fixed64)3, a.Cost);
        Assert.Equal((Fixed64)4, b.Cost);
        Assert.Equal(Fixed64.Two, c.Cost);
        Assert.Equal((Fixed64)3, d.Cost);
        Assert.Equal(4 + 4 + 3, Diagnostics(context, wide.Algorithm).EndpointCandidates);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SharedRegionSurvivesAnExactOrderAndAnotherWorldsQueue(PathAlgorithm algorithm)
    {
        var pacing = new NavigationSchedulingSettings(operationStepLimit: 1);
        using var context = CreateRegionWorld(algorithm, out var road, pacing: pacing);
        using var other = CreateRegionWorld(algorithm, out var sameRoad, pacing: pacing);
        var exact = new PathQuery(road.Start, road.End, road.Agent, road.AreaPolicy, road.Traversal,
            algorithm, road.Budget, false);
        using var first = Schedule(context, road);
        using var middle = Schedule(context, exact);
        using var last = Schedule(context, FromCell(road, 1));
        using (var leader = TakeRegion(context, first))
            Assert.Equal((Fixed64)3, leader.Cost);
        Assert.Equal(NavigationGuideStatus.Pending, middle.Status);

        // Identical map IDs and orders. This world must build and drain its own window.
        using var left = Schedule(other, sameRoad);
        using var right = Schedule(other, FromCell(sameRoad, 6));
        using (var a = TakeRegion(other, left))
        using (var b = TakeRegion(other, right))
        {
            Assert.Equal((Fixed64)3, a.Cost);
            Assert.Equal(Fixed64.Zero, b.Cost);
        }
        Assert.Equal(6, Diagnostics(other, algorithm).EndpointCandidates);
        AssertDrained(other);

        using (var precise = TakeRegion(context, middle))
            Assert.Equal((Fixed64)5, precise.Cost);
        Assert.Equal(NavigationGuideStatus.Pending, last.Status);
        using (var follower = TakeRegion(context, last))
            Assert.Equal(Fixed64.Two, follower.Cost);
        Assert.Equal(6 + 2, Diagnostics(context, algorithm).EndpointCandidates);
        AssertDrained(context);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void InterruptedRadiusKeepsOnlyACurrentCompletedScan(PathAlgorithm algorithm, bool publish)
    {
        using var context = CreateRegionWorld(algorithm, out var wide,
            pacing: new NavigationSchedulingSettings(endpointCandidateStepLimit: 1, operationStepLimit: 1));
        var narrow = new PathQuery(wide.Start, wide.End, wide.Agent, wide.AreaPolicy, wide.Traversal,
            algorithm, wide.Budget, false, arrivalRadius: Fixed64.One);
        using var first = Schedule(context, wide);
        using var interrupted = Schedule(context, narrow);
        using var last = Schedule(context, FromCell(wide, 1));
        using (var leader = TakeRegion(context, first))
            Assert.Equal((Fixed64)3, leader.Cost);
        for (int i = 0; i < 64 && interrupted.Phase != NavigationGuideRequestPhase.Admission; i++)
            context.Simulate();
        context.Simulate();
        context.Simulate();
        Assert.Equal(NavigationGuideRequestPhase.Admission, interrupted.Phase);
        if (publish)
        {
            RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
            for (int i = 0; i < 64 && interrupted.Status == NavigationGuideStatus.Pending; i++)
                context.Simulate();
            Assert.Equal(NavigationGuideStatus.Stale, interrupted.Status);
        }
        interrupted.Dispose();
        long before = Diagnostics(context, algorithm).EndpointCandidates;
        using (var follower = TakeRegion(context, last))
            Assert.Equal(Fixed64.Two, follower.Cost);
        // Cancellation leaves the wide scan intact. Publication invalidates both buffers.
        Assert.Equal(publish ? 5 : 1, Diagnostics(context, algorithm).EndpointCandidates - before);
        AssertDrained(context);
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(9, false)]
    [InlineData(8, true)]
    [InlineData(9, true)]
    public void SharedRegionFallsBackWhenTheEvidenceDoesNotFit(int count, bool pages)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        int last = pages ? (count - 1) * NavigationSemanticPage.SlotCount : 2 * count;
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(last, 0, 0));
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var builder = new NavigationMapBuilder("islands", binding);
        // The first three cells form the approach. After that, rejected Gas cells
        // either fill whole pages or separate the remaining Solid goals into islands.
        for (int x = 0; x <= last; x++)
        {
            bool walkable = x <= 2 || (!pages && x % 2 == 0);
            builder.AddCell(new VoxelIndex(x, 0, 0), GuidedPathTestScene.Cell(
                walkable ? TraversalMedia.Solid : TraversalMedia.Gas));
        }
        var policy = new NavigationAreaPolicyKey("walk", 1);
        GuidedPathTestScene.PublishMapAndPolicy(context, builder.Build(), 1, OverlayReplacementPolicy.Clear,
            1, new NavigationAreaPolicy(policy, [new NavigationAreaRule(true, Fixed64.Zero)]), 2);
        var agent = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var start = GuidedPathTestScene.Anchor(binding, default);
        var end = GuidedPathTestScene.Anchor(binding, new VoxelIndex(last, 0, 0));
        var road = new PathQuery(new NavigationEndpoint(start, "islands"), new NavigationEndpoint(end, "islands"),
            agent, policy, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
            new NavigationWorkBudget(4096, 1024, 128, 1024, 128, 0, 0, 0, 256, 256, 0), false,
            arrivalRadius: (Fixed64)(last - 2));
        using var first = Schedule(context, road);
        using var second = Schedule(context, FromCell(road, 1));
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, second);
        Assert.Equal(Fixed64.Two, a.Cost);
        Assert.Equal(Fixed64.One, b.Cost);
        int scans = count == 8 ? 1 : 2;
        Assert.Equal(2 + scans * (last - 1), Diagnostics(context, road.Algorithm).EndpointCandidates);
    }

    [Theory]
    [InlineData(30, 34)]
    [InlineData(31, 68)]
    public void SharedRegionNeverReplaysATruncatedGoalList(int radius, int visits)
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var road);
        // With the center at 65 and the map ending at 66 these regions hold 32 and 33 legal goals.
        var query = new PathQuery(road.Start, road.End, road.Agent, road.AreaPolicy,
            road.Traversal, road.Algorithm, road.Budget, false, arrivalRadius: (Fixed64)radius);
        using var first = Schedule(context, FromCell(query, -60));
        using var second = Schedule(context, FromCell(query, -59));
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, second);
        Assert.Equal((Fixed64)(65 - radius), a.Cost);
        Assert.Equal((Fixed64)(64 - radius), b.Cost);
        Assert.Equal(visits, Diagnostics(context, query.Algorithm).EndpointCandidates);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SharedRegionFallsBackUnderSingleLookupSlices(PathAlgorithm algorithm)
    {
        using var context = CreateRegionWorld(algorithm, out var query,
            pacing: new NavigationSchedulingSettings(lookupStepLimit: 1));
        using var first = Schedule(context, query);
        using var next = Schedule(context, FromCell(query, 1));
        using var a = TakeRegion(context, first);
        using var b = TakeRegion(context, next);
        Assert.Equal((Fixed64)3, a.Cost);
        Assert.Equal(Fixed64.Two, b.Cost);
        Assert.Equal(10, Diagnostics(context, algorithm).EndpointCandidates);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SharedRegionCannotReplayACancelledPartialScan(PathAlgorithm algorithm)
    {
        using var context = CreateRegionWorld(algorithm, out var query,
            pacing: new NavigationSchedulingSettings(endpointCandidateStepLimit: 1));
        using var leader = Schedule(context, query);
        using var follower = Schedule(context, FromCell(query, 6));
        for (int i = 0; i < 64 && leader.Phase != NavigationGuideRequestPhase.Admission; i++)
            context.Simulate();
        context.Simulate();
        context.Simulate();
        Assert.Equal(NavigationGuideRequestPhase.Admission, leader.Phase);
        leader.Dispose();
        Assert.Equal(NavigationGuideStatus.Cancelled, leader.Status);
        // The follower is already on 66, the last candidate in the interrupted scan.
        using (var survivor = TakeRegion(context, follower))
            Assert.Equal(Fixed64.Zero, survivor.Cost);
        AssertDrained(context);
    }

    private static RegionReader TakeRegion(TrailblazerWorldContext context, NavigationGuideRequest request)
    {
        Complete(context, request);
        if (request.Algorithm == PathAlgorithm.AStar)
        {
            Assert.True(request.TryTakeGuide(out var guide));
            return new RegionReader(guide, null);
        }
        Assert.True(request.TryTakeFlowField(out var flow));
        return new RegionReader(null, flow);
    }
}
