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
            // Equal bodies can still have different permissions.
            Start(1, Foot(0), restrictedArea ? Fixed64.Quarter : Fixed64.Half);
            Assert.Equal(NavigationGuideStatus.InvalidEnd, Probe(Query(0, Foot(7), budget)));
            Assert.Equal(NavigationGuideStatus.BudgetExceeded, Probe(Query(0, stations[0], default)));
            Assert.Equal(NavigationGuideStatus.Success, Probe(Query(0, stations[0], budget)));
            Assert.Equal(NavigationGuideStatus.NoPath, Probe(Query(1, stations[1], budget)));

            var placement = FormationPlacement.ForSpatial(context, [Member(0), Member(1)],
                Array.ConvertAll(stations, foot => new NavigationEndpoint(foot, mapId)), algorithm, budget);
            Assert.Equal(NavigationGuideStatus.Pending, placement.Advance(3));
            Assert.Throws<InvalidOperationException>(() => placement.Assignments.ToArray());
            Assert.Equal(NavigationGuideStatus.Success, placement.Advance(1));
            var assigned = placement.Assignments;
            Assert.Equal(new int?[] { 1, 0 }, assigned.ToArray());

            // A duplicate near station looks free by index. Moving A there
            // would overlap B. The exchange must continue to the far one.
            var near = new NavigationEndpoint(stations[0], mapId);
            var duplicate = FormationPlacement.ForSpatial(context, [Member(0), Member(1)],
                [near, near, new NavigationEndpoint(stations[1], mapId)], algorithm, budget);
            Assert.Equal(NavigationGuideStatus.Pending, duplicate.Advance(restrictedArea ? 4 : 5));
            Assert.Equal(NavigationGuideStatus.Success, duplicate.Advance(1));
            Assert.Equal(new int?[] { 2, 0 }, duplicate.Assignments.ToArray());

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
                workers[i].ApplyGuidedTrekRequest(Query(i, stations[assigned[i]!.Value], budget));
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

        FormationMember Member(int actor) => new(mapId, workers[actor].FootPosition,
            workers[actor].NavigationProfile, policies[actor]);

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

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void Station_MustCoincideWithTheGuideAnchor(PathAlgorithm algorithm)
    {
        using var world = PathTestFactory.CreateContextWithGrid();
        var grid = world.World.ActiveGrids[0];
        Assert.True(grid.Configuration.TryNormalize(out var binding));
        var start = new VoxelIndex(3, 4, 4);
        var end = new VoxelIndex(4, 4, 4);
        var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var map = new NavigationMapBuilder("lane", binding).AddCell(start, ground).AddCell(end, ground).Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1), [new NavigationAreaRule(true, default)]);
        GuidedPathTestScene.PublishMapAndPolicy(world, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        world.LateSimulate();
        var origin = new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, start), "lane");
        var foot = GuidedPathTestScene.Anchor(binding, end);
        var actor = new Steering.MockSteerAgent(origin.Position + Vector3d.Up * Fixed64.Quarter) { Size = Fixed64.Quarter };
        var member = new FormationMember(origin.MapId, origin.Position, actor.NavigationProfile, policy.Key);
        var budget = new NavigationWorkBudget(8192, 128, 128, 1024, 512, 0, 0, 0, 1024, 4096, 0);

        // The first two requested points look well separated. Both guides would
        // still end at the same cell anchor. Even a single raw unit matters.
        NavigationEndpoint[] stations =
        [
            new(foot - Vector3d.Right * Fixed64.Quarter, "lane"),
            new(foot + Vector3d.Right * Fixed64.Quarter, "lane"),
            new(foot + Vector3d.Right * Fixed64.MinIncrement, "lane"),
            new(foot, "lane")
        ];
        var batch = FormationPlacement.ForSpatial(world, [member, member], stations, algorithm, budget);
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(16));
        Assert.Equal(new int?[] { 3, null }, batch.Assignments.ToArray());
        var query = new PathQuery(origin, stations[batch.Assignments[0]!.Value], actor.NavigationProfile, policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm, budget, allowTransitions: false);
        var steering = new NavSteering(world);
        try
        {
            steering.WaypointTolerance = Fixed64.Zero;
            steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
            for (int i = 0; i < 12 && !steering.IsAtDestination; i++)
            {
                world.Simulate();
                steering.Simulate(actor, out var action);
                Assert.Null(action);
                actor.Position += steering.SuggestDisplacement(Fixed64.Quarter);
                world.LateSimulate();
            }
            Assert.True(steering.IsAtDestination);
            Assert.Equal(foot, actor.Position - Vector3d.Up * actor.BodyShape.RootToFootOffsetY);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SpatialStations_KeepDistinctFeetAlongZWithoutAMapFilter(PathAlgorithm algorithm)
    {
        using var world = PathTestFactory.CreateContextWithGrid();
        Assert.True(world.World.ActiveGrids[0].Configuration.TryNormalize(out var binding));
        var first = new VoxelIndex(4, 4, 3);
        var second = new VoxelIndex(4, 4, 4);
        var floor = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var map = new NavigationMapBuilder("lane", binding).AddCell(first, floor).AddCell(second, floor).Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1), [new NavigationAreaRule(true, default)]);
        GuidedPathTestScene.PublishMapAndPolicy(world, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);

        var a = GuidedPathTestScene.Anchor(binding, first);
        var b = GuidedPathTestScene.Anchor(binding, second);
        var point = new NavigationAgentProfile(new KinematicBodyShape(default, Fixed64.One, Fixed64.Half),
            Fixed64.Quarter, Fixed64.Half, TraversalMedia.Solid, default);
        FormationMember[] members = [new(null, a, point, policy.Key), new(null, b, point, policy.Key)];
        NavigationEndpoint[] stations = [new(a), new(a), new(b)];
        var budget = new NavigationWorkBudget(8192, 128, 128, 1024, 512, 0, 0, 0, 1024, 4096, 0);
        var batch = FormationPlacement.ForSpatial(world, members, stations, algorithm, budget);
        Assert.Equal(NavigationGuideStatus.Pending, batch.Advance(1));
        Array.Clear(members);
        Array.Clear(stations);
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(2));
        Assert.Equal(new int?[] { 0, 2 }, batch.Assignments.ToArray());

        // A zero-radius crew still needs distinct points. No exchange can
        // uncover the duplicate, including for a member from another start.
        var waiting = FormationPlacement.ForSpatial(world,
            [new(null, a, point, policy.Key), new(null, b, point, policy.Key)],
            [new(a), new(a)], algorithm, budget);
        Assert.Equal(NavigationGuideStatus.Success, waiting.Advance(2));
        Assert.Equal(new int?[] { 0, null }, waiting.Assignments.ToArray());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void StackedStations_UseBodyHeightAboveTheFoot(bool lowerFirst, bool tangent)
    {
        using var world = PathTestFactory.CreateContextWithGrid();
        Assert.True(world.World.ActiveGrids[0].Configuration.TryNormalize(out var binding));
        var lower = new VoxelIndex(4, 4, 4);
        var upper = new VoxelIndex(4, 5, 4);
        var ground = new NavigationCell(TraversalMedia.Solid | TraversalMedia.Gas, default, default, default, Fixed64.One, Fixed64.Two);
        var map = new NavigationMapBuilder("loft", binding).AddCell(lower, ground).AddCell(upper, ground).Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1), [new NavigationAreaRule(true, default)]);
        GuidedPathTestScene.PublishMapAndPolicy(world, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        var low = new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, lower), "loft");
        var high = new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, upper), "loft");
        var walker = new FormationMember(low.MapId, low.Position, PathTestFactory.DefaultNavigationProfile, policy.Key);
        // A half-height flyer at the lower cell's volume anchor overlaps the walker.
        // A walker standing on the next floor only touches its head.
        if (!tangent)
            high = new NavigationEndpoint(low.Position + Vector3d.Up * Fixed64.Quarter, "loft");
        var other = tangent
            ? new FormationMember(high.MapId, high.Position, PathTestFactory.DefaultNavigationProfile, policy.Key)
            : new FormationMember(high.MapId, high.Position, new NavigationAgentProfile(
                new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, default), default, default,
                TraversalMedia.Gas, TraversalCapability.Fly), policy.Key, TraversalMedium.Gas);
        NavigationEndpoint[] stations = lowerFirst ? [low, high] : [high, low];
        FormationMember[] members = lowerFirst ? [walker, other] : [other, walker];
        var budget = new NavigationWorkBudget(8192, 128, 128, 1024, 512, 0, 0, 0, 1024, 4096, 0);
        var batch = FormationPlacement.ForSpatial(world, members, stations, PathAlgorithm.AStar, budget);
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(4));
        Assert.Equal(new int?[] { 0, tangent ? 1 : null }, batch.Assignments.ToArray());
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
