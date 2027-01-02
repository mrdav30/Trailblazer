using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.MovementGroups;

/// <summary>Assigns work on a raised floor before splitting a shared spatial approach.</summary>
public sealed class SpatialStationAssignmentTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, true, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, true, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, false, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, false, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.AStar, false, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, false, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, true, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, true, NavigationAcquisitionMode.Scheduled)]
    public void OnlyTheWorkerWhoCanCrossTheGateTakesTheFarStation(
        PathAlgorithm algorithm, bool restrictedArea, NavigationAcquisitionMode mode)
    {
        using var context = TrailblazerWorldContext.CreateOwned(settings: TwoAreas());
        const string mapId = "workshop";
        var grid = new GridConfiguration(new Vector3d(0, 2, 0), new Vector3d(7, 2, 0));
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));

        // Both stations are open. Only the intervening gate limits access, by policy or width.
        var gate = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, new NavigationAreaId(1),
            Fixed64.Zero, restrictedArea ? Fixed64.One : Fixed64.Quarter, Fixed64.One);
        var floor = Cell(TraversalMedia.Solid);
        var map = new NavigationMapBuilder(mapId, binding);
        for (int x = 0; x <= 6; x++)
            map.AddCell(new VoxelIndex(x, 0, 0), x == 5 ? gate : floor);
        map.AddCell(new VoxelIndex(7, 0, 0), Cell(TraversalMedia.Gas));
        var open = new NavigationAreaRule(true, Fixed64.Zero);
        var staff = new NavigationAreaPolicyKey("staff", 1);
        var visitor = new NavigationAreaPolicyKey("visitor", 1);
        Assert.True(context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(
            new NavigationAreaPolicy(staff, [open, open]), 1, 1)));
        Assert.True(context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(
            new NavigationAreaPolicy(visitor, [open, new NavigationAreaRule(!restrictedArea, Fixed64.Zero)]), 2, 1)));
        Assert.True(context.Pathing.Admit(new NavigationMapCommitOperation(new PreparedNavigationMap(map.Build(), 1),
            OverlayReplacementPolicy.Clear, 3, 1)));
        context.Simulate();
        context.LateSimulate();

        var stations = new[] { Foot(4), Foot(6) };
        var workers = new[] { new Worker(context), new Worker(context) };
        var policies = new[] { staff, visitor };
        var budget = new NavigationWorkBudget(65536, 128, 128, 1024, 512, 0, 0, 0, 8192, 16384, 0);
        try
        {
            Start(0, Foot(1), Fixed64.Quarter);
            Start(1, Foot(0), Fixed64.Half);
            Assert.Equal(NavigationGuideStatus.InvalidEnd, Probe(Query(0, Foot(7), budget)));
            Assert.Equal(NavigationGuideStatus.BudgetExceeded, Probe(Query(0, stations[0], default)));
            Assert.Equal(NavigationGuideStatus.Success, Probe(Query(0, stations[0], budget)));
            Assert.Equal(NavigationGuideStatus.NoPath, Probe(Query(1, stations[1], budget)));

            int[] assigned = StationOrder.Assign(workers.Length, stations.Length, routeLimit: 4,
                (actor, place) => Probe(Query(actor, stations[place], budget)));
            Assert.Equal(new[] { 1, 0 }, assigned);

            // Travel together first. The host holds the assignments outside the group.
            for (int i = 0; i < workers.Length; i++)
                workers[i].ApplyGuidedTrekRequest(Query(i, Foot(3), budget, Fixed64.Quarter), groupId: 7);
            foreach (var worker in workers)
                worker.PrewarmMovementGroup();
            for (int frame = 0; frame < 16 && (workers[0].FootPosition.X <= Fixed64.One
                || workers[1].FootPosition.X <= Fixed64.Zero); frame++)
                Step();

            // Issue exact, ungrouped legs from accepted feet. No group offset may move a station.
            for (int i = 0; i < workers.Length; i++)
            {
                Assert.True(workers[i].FootPosition.X > Foot(1 - i).X);
                Assert.True(workers[i].Steering!.IsInGroup);
                workers[i].ApplyGuidedTrekRequest(Query(i, stations[assigned[i]], budget));
                Assert.False(workers[i].Steering!.IsInGroup);
            }
            for (int frame = 0; frame < 64 && !Array.TrueForAll(workers, w => w.Steering!.IsAtDestination); frame++)
                Step();
            Assert.All(workers, worker => Assert.True(worker.Steering!.IsAtDestination));
            Assert.Equal(stations[1], workers[0].FootPosition);
            Assert.Equal(stations[0], workers[1].FootPosition);
            Assert.Equal(new NavigationCellAddress(mapId, new VoxelIndex(6, 0, 0)), workers[0].LastCommittedCell!.Value.Address);
            Assert.Equal(new NavigationCellAddress(mapId, new VoxelIndex(4, 0, 0)), workers[1].LastCommittedCell!.Value.Address);
        }
        finally
        {
            foreach (var worker in workers)
                worker.Reset();
        }

        static NavigationCell Cell(TraversalMedia media) =>
            new(media, TraversalCapability.None, default, Fixed64.Zero, Fixed64.One, Fixed64.One);

        Vector3d Foot(int x)
        {
            Assert.True(binding.TryGetCellPrism(new VoxelIndex(x, 0, 0), out var prism));
            return new Vector3d(prism.Center.X, prism.VerticalMin, prism.Center.Z);
        }

        void Start(int actor, Vector3d foot, Fixed64 radius)
        {
            var worker = workers[actor];
            var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.One, Fixed64.Half),
                Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
            worker.Setup(foot + Vector3d.Up * profile.Shape.RootToFootOffsetY, profile,
                globalId: new Guid(actor + 1, 0, 0, new byte[8]));
            worker.Initialize(new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                SurfaceLevel = foot.Y,
                GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
            }, NavigatorModules.Steering);
            worker.Steering!.ConfigureAcquisitionMode(mode);
            worker.Steering.BehaviorWeights = default;
            worker.Steering.WaypointTolerance = Fixed64.Zero;
        }

        PathQuery Query(int actor, Vector3d station, NavigationWorkBudget limits, Fixed64? radius = null) => new(
            new NavigationEndpoint(workers[actor].FootPosition, mapId), new NavigationEndpoint(station, mapId),
            workers[actor].NavigationProfile, policies[actor], new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            algorithm, limits, allowTransitions: false, arrivalRadius: radius);

        NavigationGuideStatus Probe(PathQuery query)
        {
            if (algorithm == PathAlgorithm.AStar)
            {
                var status = context.Guides.RequestGuide(query, out var route);
                route?.Dispose();
                return status;
            }
            var result = context.Guides.RequestFlowField(query, out var field);
            field?.Dispose();
            return result;
        }

        void Step()
        {
            context.Simulate();
            foreach (var worker in workers)
                worker.Simulate(Fixed64.Quarter);
            foreach (var worker in workers)
                worker.LateSimulate();
            context.LateSimulate();
        }
    }

    private sealed class Worker(TrailblazerWorldContext world) : Navigator(world)
    {
        public override void CheckTrekCondition() => SetGroundContact(FootPosition.Y, Vector3d.Up);
    }

    private static TrailblazerWorldContextSettings TwoAreas()
    {
        var d = TrailblazerWorldContextSettings.Default;
        return new(d.OperationLimits, d.MaintenanceBudget, d.GuideSampleBudget, d.MovementGroupPadding,
            d.MaxIngressEntries, d.MaxIngressBytes, d.MaxActiveSnapshots, d.MaxActiveSnapshotBytes,
            d.MaxRetiredSnapshots, d.MaxRetiredSnapshotBytes, d.MaxPersistentGraphPages, d.MaxDynamicCellSlotsPerMap,
            d.MaxDynamicCellSlots, navigationAreaCount: 2, d.MaxAreaPolicies, d.MaxAreaRulesPerPolicy, d.MaxAreaRules,
            d.MaxConcurrentSnapshotLeases, d.QueryLimits);
    }
}
