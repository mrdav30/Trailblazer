using System;
using System.Collections.Generic;
using System.Linq;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Generation;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Trailblazer.Tests.Pathing.Graph.GeneratedGrid;
using Xunit;
using Xunit.Sdk;

namespace Trailblazer.Tests.Pathing.Graph;

[Collection("PathingCollection")]
public sealed class GeneratedGridNavigationTests(ITestOutputHelper output)
{
    private const int PublicationFrames = 120;
    private static readonly KinematicBodyShape StandingShape = new(Fixed64.One - Fixed64.Quarter,
        Fixed64.One + Fixed64.Half, Fixed64.Zero);
    private static readonly NavigationAreaPolicyKey Policy = new("generated-volume", 1);
    private static readonly NavigationWorkBudget QueryBudget = new(16_777_216, 65_536, 65_536, 65_536,
        65_536, 0, 0, 0, 65_536, 16_777_216, 0);
    private static readonly GuideSampleWorkBudget SampleBudget = new(65_536, 4096, 512, 4096, 8192, 8192, 64);

    [Fact]
    public void GeneratedColumnSupportsAscendingAndDescendingInBothMedia()
    {
        Assert.True(RectangularWalker.AlgorithmVersion == 1, "The smoke fixture requires walker v1.");
        var status = RectangularWalker.Generate(42, 0, 5, 5, new VoxelIndex(2, 0, 2), 9, 4096,
            WalkerExits.None, out var floor, out var moves);
        Assert.True(status == WalkerStatus.Complete && floor.Length == 9 && moves == 17,
            $"Unexpected smoke floor: {status}, {floor.Length} cells, {moves} moves.");
        var volume = new VoxelIndex[floor.Length * 3];
        for (int i = 0; i < floor.Length; i++)
            for (int y = 0; y < 3; y++)
                volume[i * 3 + y] = new VoxelIndex(floor[i].x, y, floor[i].z);

        var shape = new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Zero);
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(4, 2, 4),
            layout: new GridLayout(GridStorageKind.Sparse));
        const string mapId = "column";
        var bottom = new VoxelIndex(2, 0, 2);
        var top = new VoxelIndex(2, 2, 2);
        foreach (var medium in new[] { TraversalMedium.Gas, TraversalMedium.Liquid })
        {
            using var world = new GridWorld();
            using var context = TrailblazerWorldContext.Attach(world);
            var region = new GeneratedRegion(mapId, configuration, volume);
            Register(world, region);
            Publish(context, [region], medium);
            foreach (var (from, to) in new[] { (bottom, top), (top, bottom) })
            {
                var query = Query(region, from, region, to, shape, medium, PathAlgorithm.AStar);
                var aStar = FollowAStar(context, query);
                var flow = FollowFlow(context, Query(region, from, region, to, shape, medium, PathAlgorithm.FlowField), [region]);
                Assert.True(aStar[0].Index == from && aStar[^1].Index == to &&
                    flow[0].Index == from && flow[^1].Index == to, "Smoke route reached the wrong layer.");
                output.WriteLine($"Smoke {medium} Y={from.y}->{to.y}: A* {aStar.Count - 1} legs, Flow {flow.Count - 1} legs, arrived.");
            }

            FollowNavigator(context, Query(region, bottom, region, top, shape, medium, PathAlgorithm.AStar));
        }
    }

    [Fact]
    public void GeneratedSectorsCrossBothSeamsAndReacquireAfterReload()
    {
        foreach (var medium in new[] { TraversalMedium.Gas, TraversalMedium.Liquid })
        {
            var forward = TraverseSectors(medium, reverseRegistration: false);
            var reversed = TraverseSectors(medium, reverseRegistration: true);
            for (int i = 0; i < forward.Count; i++)
                Assert.True(forward[i].SequenceEqual(reversed[i]), $"{medium} replay {i} changed under reversed registration.");
            output.WriteLine($"Sectors {medium}: identical logical replays under reversed registration.");
        }
    }

    private List<List<NavigationCellAddress>> TraverseSectors(TraversalMedium medium, bool reverseRegistration)
    {
        using var world = new GridWorld();
        // This 1.5-unit body spans several voxel columns even on a short step.
        // Give Navigator the same finite sampling allowance as the direct Flow host.
        using var context = TrailblazerWorldContext.Attach(world,
            settings: PlanarSchedulingTestSettings.Create(guideSampleBudget: SampleBudget));
        GeneratedRegion[] regions = [SectorRecipe.Generate(0), SectorRecipe.Generate(1), SectorRecipe.Generate(2)];
        ushort middleSlot = 0;
        foreach (int index in reverseRegistration ? new[] { 2, 1, 0 } : new[] { 0, 1, 2 })
        {
            ushort slot = Register(world, regions[index]);
            if (index == SectorRecipe.Middle)
                middleSlot = slot;
        }

        Publish(context, regions, medium);
        var replay = new List<List<NavigationCellAddress>>();
        foreach (var (from, to) in new[] { (regions[0], regions[2]), (regions[2], regions[0]) })
        {
            var aStar = SectorQuery(from, to, medium, PathAlgorithm.AStar);
            var aStarRoute = FollowAStar(context, aStar);
            CheckSectorRoute(aStarRoute, from, regions[1], to);
            output.WriteLine($"Sectors {medium} {from.MapId}->{to.MapId}: A* {aStarRoute.Count - 1} legs, arrived.");
            replay.Add(aStarRoute);
            var flow = SectorQuery(from, to, medium, PathAlgorithm.FlowField);
            var flowRoute = FollowFlow(context, flow, regions);
            CheckSectorRoute(flowRoute, from, regions[1], to);
            output.WriteLine($"Sectors {medium} {from.MapId}->{to.MapId}: Flow {flowRoute.Count - 1} legs, arrived.");
            replay.Add(flowRoute);
        }

        if (medium == TraversalMedium.Gas && !reverseRegistration)
        {
            var aStar = SectorQuery(regions[0], regions[2], medium, PathAlgorithm.AStar);
            ReloadMiddle(context, regions, middleSlot, medium);
            FollowNavigator(context, aStar, regions);
        }

        return replay;
    }

    [Fact]
    public void GeneratedSectorsAreDisconnectedAfterClosingTheNorthOpening()
    {
        using var world = new GridWorld();
        using var context = TrailblazerWorldContext.Attach(world);
        GeneratedRegion[] regions = [SectorRecipe.Generate(0), SectorRecipe.Generate(1, blockNorthOpening: true), SectorRecipe.Generate(2)];
        foreach (var region in regions)
            Register(world, region);
        Publish(context, regions, TraversalMedium.Gas);
        var aStar = SectorQuery(regions[0], regions[2], TraversalMedium.Gas, PathAlgorithm.AStar);
        var flow = SectorQuery(regions[0], regions[2], TraversalMedium.Gas, PathAlgorithm.FlowField);
        var aStarStatus = context.Guides.RequestGuide(aStar, out var guide);
        var flowStatus = context.Guides.RequestFlowField(flow, out var field);
        using var unexpectedGuide = guide.GetValueOrDefault();
        using var unexpectedField = field.GetValueOrDefault();
        Assert.True(aStarStatus == NavigationGuideStatus.NoPath && !guide.HasValue &&
            flowStatus == NavigationGuideStatus.NoPath && !field.HasValue,
            $"A blocked opening must disconnect both searches. A*: {aStarStatus}, Flow: {flowStatus}.");
    }

    [Fact]
    public void StandingFlowSamplesAtItsResolvedStartFoot()
    {
        using var world = new GridWorld();
        using var context = TrailblazerWorldContext.Attach(world,
            settings: PlanarSchedulingTestSettings.Create(guideSampleBudget: SampleBudget));
        var cells = new List<VoxelIndex>(36);
        for (int x = 0; x < 4; x++)
            for (int y = 0; y < 3; y++)
                for (int z = 0; z < 3; z++)
                    cells.Add(new VoxelIndex(x, y, z));
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(3, 2, 2),
            layout: new GridLayout(GridStorageKind.Sparse));
        var region = new GeneratedRegion("flow-lane", configuration, cells.ToArray());
        Register(world, region);
        Publish(context, [region], TraversalMedium.Gas);
        var start = new VoxelIndex(1, 1, 1);
        var end = new VoxelIndex(2, 1, 1);
        var shortShape = new KinematicBodyShape(StandingShape.Radius, Fixed64.Half, Fixed64.Zero);
        var control = Query(region, start, region, end, shortShape, TraversalMedium.Gas,
            PathAlgorithm.FlowField, Fixed64.Half, useNearest: true);
        FollowFlow(context, control, [region]);
        output.WriteLine("Flow lane height 1/2: arrived.");

        var standing = Query(region, start, region, end, StandingShape, TraversalMedium.Gas,
            PathAlgorithm.FlowField, Fixed64.Half, useNearest: true);
        var acquisition = context.Guides.RequestFlowField(standing, out var result);
        using var field = result.GetValueOrDefault();
        Assert.Equal(NavigationGuideStatus.Success, acquisition);
        Assert.True(result.HasValue, "Successful Flow acquisition must produce a lease.");

        var foot = standing.Start.Position;
        var status = field.TrySample(foot, SampleBudget, out var sample);
        Assert.True(status == NavigationGuideStatus.Success, $"Flow sample 0 at {foot} returned {status}.");
        Assert.Equal(TraversalMedium.Gas, sample.Medium);
        Assert.False(sample.HasTransition);
        Assert.False(sample.IsGoalReached);
        Assert.NotEqual(foot, sample.Target);
        var extremeFoot = new Vector3d(foot.X, Fixed64.MaxValue, foot.Z);
        Assert.Equal(NavigationGuideStatus.CostOverflow, field.TrySample(extremeFoot, SampleBudget, out _));

        // This foot is in layer zero. Its body center is already inside the layer-one goal prism.
        var nearGoal = standing.End.Position - Vector3d.Right * Fixed64.Quarter;
        Assert.Equal(NavigationGuideStatus.Success, field.TrySample(nearGoal, SampleBudget, out var arrival));
        Assert.True(arrival.IsGoalReached);
        Assert.Equal(Vector3d.Zero, arrival.Heading);

        Assert.Equal(NavigationGuideStatus.Success, field.TrySample(standing.End.Position, SampleBudget, out var terminal));
        Assert.True(terminal.IsGoalReached);

        var aStar = Query(region, start, region, end, StandingShape, TraversalMedium.Gas,
            PathAlgorithm.AStar, Fixed64.Half, useNearest: true);
        var goal = new NavigationGuideStep(new NavigationCellAddress(region.MapId, end), aStar.End.Position,
            TraversalMedium.Gas, default, hasTransition: false);
        Assert.True(context.Guides.IsAStarGoalFootValid(aStar, goal, nearGoal));
        Assert.False(context.Guides.IsAStarGoalFootValid(aStar, goal, foot));

        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(aStar, out var acquiredGuide));
        using var aStarGuide = acquiredGuide!.Value;
        var movedFoot = aStar.Start.Position + Vector3d.Right * Fixed64.Quarter;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.TryProveAStarConnector(aStar, movedFoot, aStarGuide));
        Assert.Equal(NavigationGuideStatus.Success, aStarGuide.TryGetCurrentStep(movedFoot, out var anchor));
        Assert.Equal(new NavigationCellAddress(region.MapId, start), anchor.Address);
        Assert.Equal(aStar.Start.Position, anchor.Position);
    }

    private void ReloadMiddle(TrailblazerWorldContext context, GeneratedRegion[] regions, ushort slot,
        TraversalMedium medium)
    {
        var middle = regions[SectorRecipe.Middle];
        var aStar = SectorQuery(regions[0], regions[2], medium, PathAlgorithm.AStar);
        var flow = SectorQuery(regions[0], regions[2], medium, PathAlgorithm.FlowField);
        var aStarStatus = context.Guides.RequestGuide(aStar, out var aStarResult);
        var flowStatus = context.Guides.RequestFlowField(flow, out var flowResult);
        using (var guide = aStarResult.GetValueOrDefault())
        using (var field = flowResult.GetValueOrDefault())
        {
            Assert.True(aStarStatus == NavigationGuideStatus.Success && aStarResult.HasValue &&
                flowStatus == NavigationGuideStatus.Success && flowResult.HasValue &&
                guide.Status == NavigationGuideStatus.Success && field.Status == NavigationGuideStatus.Success,
                $"Could not retain both routes for unloading. A*: {aStarStatus}, Flow: {flowStatus}.");
            Assert.True(context.World.TryRemoveGrid(slot), "Middle-sector unload failed.");
            Advance(context, diagnostics => diagnostics.Maps.Any(map => map.MapId == middle.MapId && !map.IsMaterialized),
                "middle map dematerialization");
            Assert.True(guide.TryGetCurrentStep(out _) == NavigationGuideStatus.Stale &&
                field.TrySample(flow.Start.Position, SampleBudget, out _) == NavigationGuideStatus.Stale,
                "Held routes must report Stale on use after unloading the middle sector.");
        }

        var replacement = SectorRecipe.Generate(SectorRecipe.Middle);
        Assert.True(middle.Cells.SequenceEqual(replacement.Cells), "Regeneration changed the middle-sector physical cells.");
        Assert.True(Register(context.World, replacement) == slot && replacement.Generation != middle.Generation,
            "Expected the same grid slot with a different generation after reload.");
        Advance(context, diagnostics => IsReady(diagnostics, replacement), "middle map rematerialization");
        regions[SectorRecipe.Middle] = replacement;
        CheckSectorRoute(FollowAStar(context, aStar), regions[0], replacement, regions[2]);
        var replacementFlowStatus = context.Guides.RequestFlowField(flow, out var replacementFlow);
        if (replacementFlowStatus == NavigationGuideStatus.Stale)
        {
            // Checkout can retire the stale cache entry on the first request after publication.
            replacementFlowStatus = context.Guides.RequestFlowField(flow, out replacementFlow);
        }
        using var freshField = replacementFlow.GetValueOrDefault();
        Assert.True(replacementFlowStatus == NavigationGuideStatus.Success && replacementFlow.HasValue,
            $"Fresh Flow acquisition returned {replacementFlowStatus}.");
        CheckSectorRoute(FollowFlow(freshField, flow, regions), regions[0], replacement, regions[2]);
        output.WriteLine("Middle sector: held leases became Stale, regenerated cells matched, fresh guides arrived.");
    }

    private static PathQuery SectorQuery(GeneratedRegion from, GeneratedRegion to, TraversalMedium medium,
        PathAlgorithm algorithm) => Query(from, SectorRecipe.StandingAnchor, to, SectorRecipe.StandingAnchor,
            StandingShape, medium, algorithm, algorithm == PathAlgorithm.FlowField ? Fixed64.Half : Fixed64.Zero, useNearest: true);

    private static void CheckSectorRoute(List<NavigationCellAddress> route, GeneratedRegion from, GeneratedRegion middle,
        GeneratedRegion to)
    {
        Assert.True(route[0] == new NavigationCellAddress(from.MapId, SectorRecipe.StandingAnchor) &&
            route[^1] == new NavigationCellAddress(to.MapId, SectorRecipe.StandingAnchor), "Wrong sector endpoint.");
        var crossings = route.Where((step, index) => index == 0 || step.MapId != route[index - 1].MapId)
            .Select(step => step.MapId);
        Assert.True(crossings.SequenceEqual(new[] { from.MapId, middle.MapId, to.MapId }), "Route did not cross both face seams in order.");
        Assert.True(route.Max(step => step.Index.y) >= 5, "Route did not climb to the north/south seam and descend again.");
    }

    private static ushort Register(GridWorld world, GeneratedRegion region)
    {
        Assert.True(world.TryAddGrid(region.Configuration, region.Cells, out ushort grid), $"Registration failed for {region.MapId}.");
        Assert.True(world.TryGetGrid(grid, out var registered), $"Registration disappeared for {region.MapId}.");
        region.Generation = registered!.SpawnToken;
        return grid;
    }

    private static void Publish(TrailblazerWorldContext context, GeneratedRegion[] regions, TraversalMedium medium)
    {
        var policy = new NavigationAreaPolicy(Policy, [new NavigationAreaRule(true, Fixed64.Zero)]);
        long effectiveFrame = context.FrameCount + 1;
        var policyOperation = new NavigationAreaPolicyCommitOperation(policy, 1, effectiveFrame);
        Assert.True(context.Pathing.Admit(policyOperation), $"Policy admission failed: {policyOperation.Receipt.Rejection}.");
        var receipts = new List<NavigationOperationReceipt> { policyOperation.Receipt };
        for (int i = 0; i < regions.Length; i++)
        {
            var region = regions[i];
            // The host chooses the semantic media and clearance. GridForge still supplies physical coverage.
            var media = medium == TraversalMedium.Gas ? TraversalMedia.Gas : TraversalMedia.Liquid;
            var capability = medium == TraversalMedium.Gas ? TraversalCapability.Fly : TraversalCapability.Swim;
            var defaultCell = new NavigationCell(media, capability, default, Fixed64.Zero, Fixed64.One, Fixed64.Two);
            var map = new NavigationMapBuilder(region.MapId, region.Configuration).SetDefaultCell(defaultCell).Build();
            var operation = new NavigationMapCommitOperation(new PreparedNavigationMap(map, 1),
                OverlayReplacementPolicy.Clear, i + 2, effectiveFrame);
            Assert.True(context.Pathing.Admit(operation), $"Map admission failed for {region.MapId}: {operation.Receipt.Rejection}.");
            receipts.Add(operation.Receipt);
        }

        Advance(context, diagnostics =>
        {
            foreach (var receipt in receipts)
                Assert.True(receipt.Status != NavigationOperationStatus.Rejected,
                    $"Publication rejected operation {receipt.OperationSequence}: {receipt.Rejection}.");
            return receipts.All(receipt => receipt.Status == NavigationOperationStatus.Applied) &&
                regions.All(region => IsReady(diagnostics, region));
        }, "map and policy publication");
    }

    private static bool IsReady(NavigationGraphDiagnosticsSnapshot diagnostics, GeneratedRegion region) =>
        diagnostics.Maps.Any(map => map.MapId == region.MapId && map.IsMaterialized &&
            map.GridSpawnToken == region.Generation && map.ConfigurationKey.Equals(region.Configuration.ToGridKey()) &&
            map.DynamicSlotCount == region.Cells.Length);

    private static void Advance(TrailblazerWorldContext context,
        Func<NavigationGraphDiagnosticsSnapshot, bool> ready, string operation)
    {
        for (int frame = 0; frame < PublicationFrames; frame++)
        {
            context.Simulate();
            if (ready(context.Pathing.GetNavigationGraphDiagnostics()))
                return;
        }

        throw new XunitException($"Timed out after {PublicationFrames} fixed frames waiting for {operation}.");
    }

    private static PathQuery Query(GeneratedRegion from, VoxelIndex start, GeneratedRegion to, VoxelIndex end,
        KinematicBodyShape shape, TraversalMedium medium, PathAlgorithm algorithm, Fixed64 arrivalRadius = default,
        bool useNearest = false)
    {
        var allowed = medium == TraversalMedium.Gas ? TraversalMedia.Gas : TraversalMedia.Liquid;
        var capability = medium == TraversalMedium.Gas ? TraversalCapability.Fly : TraversalCapability.Swim;
        var agent = new NavigationAgentProfile(shape, Fixed64.Zero, Fixed64.Zero, allowed, capability);
        var endpointPolicy = useNearest ? EndpointResolutionPolicy.NearestNavigable : EndpointResolutionPolicy.Strict;
        var distance = useNearest ? Fixed64.Half : Fixed64.Zero;
        return new PathQuery(new NavigationEndpoint(from.Foot(start, shape), from.MapId, endpointPolicy, distance),
            new NavigationEndpoint(to.Foot(end, shape), to.MapId, endpointPolicy, distance), agent, Policy,
            new TraversalIntent(medium, allowed), algorithm, QueryBudget, allowTransitions: false, arrivalRadius: arrivalRadius);
    }

    private static List<NavigationCellAddress> FollowAStar(TrailblazerWorldContext context, PathQuery query)
    {
        var status = context.Guides.RequestGuide(query, out var result);
        using var guide = result.GetValueOrDefault();
        Assert.True(status == NavigationGuideStatus.Success && result.HasValue, $"A* acquisition returned {status}.");
        var route = new List<NavigationCellAddress>(guide.StepCount);
        for (int stepIndex = 0; stepIndex < guide.StepCount; stepIndex++)
        {
            status = guide.TryGetCurrentStep(out var step);
            Assert.True(status == NavigationGuideStatus.Success && !step.HasTransition &&
                step.Medium == query.Traversal.StartMedium, $"A* step {stepIndex} returned {status} or changed medium.");
            if (stepIndex == 0)
                Assert.True(step.Position == query.Start.Position, $"A* began at {step.Position}, expected {query.Start.Position}.");
            if (stepIndex == guide.StepCount - 1)
                Assert.True(step.Position == query.End.Position, $"A* ended at {step.Position}, expected {query.End.Position}.");
            route.Add(step.Address);
            if (stepIndex + 1 < guide.StepCount)
                Assert.True(guide.TryAdvanceStep() == NavigationGuideStatus.Success, "A* could not advance an ordinary step.");
        }

        return route;
    }

    private static List<NavigationCellAddress> FollowFlow(TrailblazerWorldContext context, PathQuery query,
        GeneratedRegion[] regions)
    {
        var status = context.Guides.RequestFlowField(query, out var result);
        using var field = result.GetValueOrDefault();
        Assert.True(status == NavigationGuideStatus.Success && result.HasValue, $"Flow acquisition returned {status}.");
        return FollowFlow(field, query, regions);
    }

    private static List<NavigationCellAddress> FollowFlow(NavigationFlowFieldLease field, PathQuery query,
        GeneratedRegion[] regions)
    {
        Vector3d foot = query.Start.Position;
        var route = new List<NavigationCellAddress>();
        // Same-medium positive-cost guidance has no valid reason to visit more anchors than there are cells.
        int maxSamples = regions.Sum(region => region.Cells.Length);
        for (int i = 0; i < maxSamples; i++)
        {
            route.Add(FindAnchor(regions, foot, query.Agent.Shape));
            var status = field.TrySample(foot, SampleBudget, out var sample);
            Assert.True(status == NavigationGuideStatus.Success && !sample.HasTransition &&
                sample.Medium == query.Traversal.StartMedium, $"Flow sample {i} at {foot} returned {status} or changed medium.");
            if (sample.IsGoalReached)
            {
                Assert.True(foot == query.End.Position, $"Flow arrived at {foot}, expected {query.End.Position}.");
                return route;
            }

            Assert.True(sample.Target != foot, $"Flow stalled at {foot}.");
            foot = sample.Target;
        }

        throw new XunitException("Flow did not arrive within the available anchor count.");
    }

    private static NavigationCellAddress FindAnchor(GeneratedRegion[] regions, Vector3d foot, KinematicBodyShape shape)
    {
        // Volume foot anchors are centered around the body's half-height, which can put the foot in a lower voxel.
        Vector3d center = foot + Vector3d.Up * (shape.Height * Fixed64.Half);
        foreach (var region in regions)
        {
            var offset = center - region.Configuration.BoundsMin;
            var index = new VoxelIndex((int)offset.X, (int)offset.Y, (int)offset.Z);
            if (region.Foot(index, shape) == foot && Array.IndexOf(region.Cells, index) >= 0)
                return new NavigationCellAddress(region.MapId, index);
        }

        throw new XunitException($"Flow anchor {foot} is outside the published fixture.");
    }

    private void FollowNavigator(TrailblazerWorldContext context, PathQuery query,
        GeneratedRegion[]? sectors = null)
    {
        var navigator = new VolumeNavigator(context);
        var medium = query.Traversal.StartMedium;
        navigator.Activate(new TrekCondition { Medium = medium }, query.Start.Position, query.Agent);
        try
        {
            navigator.ApplyGuidedTrekRequest(query, speed: TrekSpeed.Moderate, isRequestingFlight: medium == TraversalMedium.Gas,
                isRequestingSwim: medium == TraversalMedium.Liquid);
            // The longest route is about 50 units and the stock flight speed is at most 1.5 units per second.
            const int maxFrames = 4800;
            var tolerance = Fixed64.One / (Fixed64)16;
            navigator.Steering!.WaypointTolerance = tolerance;
            var highestFoot = navigator.FootPosition.Y;
            bool crossedEast = false;
            bool crossedNorth = false;
            for (int frame = 1; frame <= maxFrames; frame++)
            {
                context.Simulate();
                navigator.Simulate();
                navigator.LateSimulate();
                context.LateSimulate();
                Assert.True(navigator.Motor!.CurrentState.Medium == medium, "Navigator changed medium.");
                Vector3d foot = navigator.FootPosition;
                if (sectors != null)
                {
                    crossedEast |= foot.X >= sectors[0].Configuration.BoundsMax.X + Fixed64.Half;
                    if (foot.Z >= sectors[1].Configuration.BoundsMax.Z + Fixed64.Half)
                    {
                        Assert.True(crossedEast, "Navigator reached the north seam before the east seam.");
                        crossedNorth = true;
                    }

                    highestFoot = FixedMath.Max(highestFoot, foot.Y);
                }

                if ((foot - query.End.Position).Magnitude <= tolerance)
                {
                    if (sectors != null)
                        Assert.True(crossedEast && crossedNorth && highestFoot >= (Fixed64)4,
                            "Navigator did not cross both sector boundaries or climb to the upper passage.");
                    output.WriteLine($"Navigator {medium} accepted {foot} within 1/16 of the target after {frame} fixed frames.");
                    return;
                }
            }

            throw new XunitException($"Navigator stopped at {navigator.FootPosition}, expected {query.End.Position}. Last movement: {navigator.Steering!.LastMovementStatus}.");
        }
        finally
        {
            navigator.Reset();
        }
    }

    private sealed class VolumeNavigator(TrailblazerWorldContext context) : Navigator(context)
    {
        // The headless host assigns one medium for the whole route and has no external support contacts.
        public override void CheckTrekCondition() { }
    }
}
