using System;
using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.MovementGroups;

/// <summary>Assigns a single-file work crew before choosing when to leave the shared approach.</summary>
public sealed class TopDownStationOrderTests
{
    private const int Gate = 10;
    private const int Group = 7;
    private static readonly NavigationAreaPolicyKey Ground = new("ground", 1);
    private static readonly NavigationWorkBudget Budget = new(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    public void Crew_SwitchesFromGroupTravelToExactStationsOnlyAfterCrossingTheGate(
        PathAlgorithm algorithm, NavigationAcquisitionMode mode)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world);
        var crew = new List<Worker>();
        try
        {
            // Front worker first. Fill from the far end so parked bodies leave the aisle open.
            for (int i = 0; i < 10; i++)
                crew.Add(new Worker(world, i, mode));
            NavigationCellAddress[] stations = [Cell(17), Cell(16), Cell(15), Cell(14), Cell(13), Cell(12), Cell(11)];
            var members = crew.ConvertAll(w => new FormationMember("aisle", w.Pose.Center,
                w.NavigationProfile, Ground, w.CurrentMedium)).ToArray();
            var placement = FormationPlacement.ForTopDown(world, members, stations, algorithm, Budget);
            Assert.Equal(NavigationGuideStatus.Success, placement.Advance(7));
            var assigned = placement.Assignments;
            Assert.Equal(new int?[] { 0, 1, 2, 3, 4, 5, 6, null, null, null }, assigned.ToArray());
            var accepted = mode == NavigationAcquisitionMode.Scheduled
                ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success;

            for (int i = 0; i < crew.Count; i++)
            {
                if (!assigned[i].HasValue)
                    continue;
                // A shared region permits local group behavior without adopting an offset.
                Assert.Equal(accepted, crew[i].ApplyGuidedTrekRequest(Cell(17), Ground, algorithm, Budget,
                    groupId: Group, arrivalRadius: Fixed64.One));
                Assert.Equal(Group, crew[i].MovementGroupId);
            }

            bool refused = false;
            for (int frame = 0; frame < 128 && !crew[stations.Length - 1].HasArrived; frame++)
            {
                for (int i = 0; i < crew.Count; i++)
                {
                    var actor = crew[i];
                    if (actor.MovementGroupId != Group || actor.Pose.Center.X < (Fixed64)Gate)
                        continue;

                    // Wait for the committed crossing before replacing the shared approach.
                    Assert.Equal(accepted, actor.ApplyGuidedTrekRequest(stations[assigned[i]!.Value], Ground, algorithm, Budget));
                    Assert.Equal(-1, actor.MovementGroupId);
                }
                world.Simulate();
                foreach (var worker in crew)
                    worker.Simulate(Fixed64.Quarter);

                // Reject the leader's first crossing. The host keeps one diameter between
                // centers, allowing exact tangency, before committing the entire queue.
                if (!refused && crew[0].Target.Center.X >= (Fixed64)Gate)
                {
                    crew[0].Target = crew[0].Pose;
                    refused = true;
                }
                for (int i = 1; i < crew.Count; i++)
                    if (crew[i - 1].Target.Center.X - crew[i].Target.Center.X < Fixed64.One)
                        crew[i].Target = crew[i].Pose;
                foreach (var worker in crew)
                    worker.LateSimulate();
                world.LateSimulate();
            }

            Assert.True(refused);
            for (int i = 0; i < crew.Count; i++)
            {
                var worker = crew[i];
                bool hasPlace = i < stations.Length;
                int expectedX = hasPlace ? 17 - i : 9 - i;
                Assert.Equal(hasPlace, worker.HasArrived);
                Assert.Equal(new Vector2d(expectedX, 0), worker.Pose.Center);
                Assert.Equal(Cell(expectedX), worker.LastCommittedCell!.Value.Address);
                Assert.Equal(-1, worker.MovementGroupId);
            }
        }
        finally
        {
            foreach (var worker in crew)
                worker.Dispose();
        }
    }

    private static readonly NavigationAgentProfile2D Walker = new(NavigationMode2D.TopDown, Fixed64.Half,
        default, default, default, default, TraversalMedia.Solid, default);

    private static FormationMember Member(int x) => new("aisle", new Vector2d(x, 0), Walker, Ground);

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void StandaloneSteering_UsesAStationAfterSlicedAssignment(PathAlgorithm algorithm)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world);
        var center = new Vector2d(2, 0);
        FormationMember[] members = [new("aisle", center, Walker, Ground), Member(1), Member(0)];
        NavigationCellAddress[] stations = [Cell(18), Cell(4), Cell(4), Cell(3)];
        var batch = FormationPlacement.ForTopDown(world, members, stations, algorithm, Budget);
        Assert.Equal(NavigationGuideStatus.Pending, batch.Advance(0));
        Assert.Equal(NavigationGuideStatus.Pending, batch.Advance(2));
        members[1] = default;
        stations[3] = Cell(10);
        world.Simulate();
        world.LateSimulate();
        for (int i = 0; i < 24 && batch.Status == NavigationGuideStatus.Pending; i++)
            batch.Advance(1);

        // One invalid and two coincident entries. Neither displacement can
        // put two members at X = 4, even with a pause between the two checks.
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(0));
        Assert.Equal(new int?[] { 1, 3, null }, batch.Assignments.ToArray());
        using var steering = new NavSteering2D(world, "aisle", null, At(center), Walker);
        Assert.Equal(NavigationGuideStatus.Success, steering.ApplyGuidedTrekRequest(
            stations[batch.Assignments[0]!.Value], Ground, algorithm, Budget));
        for (int frame = 0; frame < 16 && !steering.HasArrived; frame++)
        {
            world.Simulate();
            var target = steering.Simulate(Fixed64.Half);
            steering.LateSimulate(At(target));
            world.LateSimulate();
        }
        Assert.True(steering.HasArrived);
        Assert.Equal(new Vector2d(4, 0), steering.Pose.Center);

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void DisconnectedStations_ExhaustEachOwnersAlternativesOnlyOnce(PathAlgorithm algorithm)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world, gap: 12);
        var batch = FormationPlacement.ForTopDown(world,
            [Member(9), Member(8), Member(7), Member(6), Member(5), Member(4), Member(3), Member(2), Member(1), Member(0)],
            [Cell(7), Cell(8), Cell(9), Cell(10), Cell(11), Cell(13), Cell(14), Cell(15), Cell(16), Cell(17)],
            algorithm, Budget);

        // Five first choices, five direct misses per waiter, then one
        // challenge and five failed alternatives per owner.
        for (int i = 0; i < 59; i++)
            Assert.Equal(NavigationGuideStatus.Pending, batch.Advance(1));
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(1));
        Assert.Equal(new int?[] { 0, 1, 2, 3, 4, null, null, null, null, null }, batch.Assignments.ToArray());
    }

    [Fact]
    public void SmallerChallenger_CanStillExchangeAfterFootprintsClashed()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(8, 1, 2));
        Assert.True(world.World.TryAddGrid(grid, out _));
        var map = new NavigationMapBuilder("aisle", grid).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        for (int x = 0; x <= 8; x++)
            for (int z = 0; z <= 2; z++)
                map.AddCell(new VoxelIndex(x, 1, z), new NavigationCell(TraversalMedia.Solid,
                    x == 6 && z == 1 ? TraversalCapability.Jump : TraversalCapability.None, default,
                    Fixed64.Zero, Fixed64.One, Fixed64.One));
        Publish(world, map);

        FormationMember Actor(int x, Fixed64 radius, TraversalCapability capability = default) =>
            new("aisle", new Vector2d(x, 1), new NavigationAgentProfile2D(NavigationMode2D.TopDown,
                radius, default, default, default, default, TraversalMedia.Solid, capability), Ground);
        var owner = Actor(4, Fixed64.Half + Fixed64.MinIncrement, TraversalCapability.Jump);
        var wide = Actor(2, Fixed64.Half);
        var other = Actor(1, Fixed64.Half - Fixed64.MinIncrement);
        // Only the owner may use X = 6. Exchanging would overlap the wide
        // challenger by one raw unit. The next challenger fits exactly.
        var batch = FormationPlacement.ForTopDown(world, [owner, wide, other],
            [new("aisle", new VoxelIndex(5, 1, 1)), new("aisle", new VoxelIndex(6, 1, 1))],
            PathAlgorithm.AStar, Budget);
        Assert.Equal(NavigationGuideStatus.Pending, batch.Advance(6));
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(1));
        Assert.Equal(new int?[] { 1, null, 0 }, batch.Assignments.ToArray());
    }

    [Fact]
    public void InterruptedExchange_CannotPublishAfterTheMapChanges()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world);
        var batch = FormationPlacement.ForTopDown(world, [Member(1), Member(0)], [Cell(3), Cell(3)],
            PathAlgorithm.AStar, Budget);
        Assert.Equal(NavigationGuideStatus.Pending, batch.Advance(3));
        var remove = new NavigationMapRemoveOperation("aisle", 3, world.FrameCount + 1);
        Assert.True(world.Pathing.Admit(remove));
        world.Simulate();
        world.LateSimulate();
        Assert.Equal(NavigationOperationStatus.Applied, remove.Receipt.Status);
        Assert.Equal(NavigationGuideStatus.Stale, batch.Advance(1));
        Assert.Throws<InvalidOperationException>(() => batch.Assignments.ToArray());
    }

    [Fact]
    public void FailedProof_IsNotAFullStationList()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world);
        var invalid = FormationPlacement.ForTopDown(world, [Member(-1)], [Cell(2)], PathAlgorithm.AStar, Budget);
        Assert.Equal(NavigationGuideStatus.InvalidStart, invalid.Advance(1));
        var missing = FormationPlacement.ForTopDown(world, [Member(0)],
            [new NavigationCellAddress("unknown", Cell(2).Index)], PathAlgorithm.AStar, Budget);
        Assert.Equal(NavigationGuideStatus.NoMap, missing.Advance(1));
        var shortBudget = FormationPlacement.ForTopDown(world, [Member(0)], [Cell(2)], PathAlgorithm.AStar, default);
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, shortBudget.Advance(1));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, shortBudget.Advance(5));
        Assert.Throws<InvalidOperationException>(() => shortBudget.Assignments.ToArray());

        var busy = FormationPlacement.ForTopDown(world, [Member(1)], [Cell(3)], PathAlgorithm.AStar, Budget);
        var leases = new NavigationWorldGraphLease?[world.Settings.MaxConcurrentSnapshotLeases];
        try
        {
            for (int i = 0; i < leases.Length; i++)
                leases[i] = TestRequire.NotNull(world.Pathing.TryAcquireNavigationGraph());
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, busy.Advance(1));
        }
        finally
        {
            foreach (var lease in leases)
                lease?.Dispose();
        }
    }

    [Fact]
    public void Members_RejectMixedCrewsBeforeAnyRouteChecks()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var planar = Member(1);
        // A spatial point body can stand at Y = 0 without a map filter.
        var profile = new NavigationAgentProfile(new KinematicBodyShape(default, Fixed64.One, default),
            default, default, TraversalMedia.Solid, default);
        var spatial = new FormationMember(null, Vector3d.Zero, profile, Ground);
        Assert.Throws<ArgumentException>(() => FormationPlacement.ForTopDown(world, [planar, spatial],
            [Cell(2)], PathAlgorithm.AStar, Budget));
        Assert.Throws<ArgumentException>(() => FormationPlacement.ForSpatial(world, [spatial, planar],
            [], PathAlgorithm.FlowField, Budget));
        var empty = FormationPlacement.ForSpatial(world, [spatial], [], PathAlgorithm.FlowField, Budget);
        Assert.Equal(NavigationGuideStatus.Success, empty.Advance(0));
        Assert.Null(empty.Assignments[0]);
    }

    [Fact]
    public void Members_RequireUsableStartsAndPermissions()
    {
        var spatial = PathTestFactory.DefaultNavigationProfile;
        var sideView = new NavigationAgentProfile2D(NavigationMode2D.SideView, Fixed64.Half, default,
            default, default, Fixed64.One, TraversalMedia.Solid, default);
        Assert.Throws<ArgumentException>(() => new FormationMember("aisle", Vector2d.Zero, sideView, Ground));
        Assert.Throws<ArgumentException>(() => new FormationMember(" ", Vector2d.Zero, Walker, Ground));
        Assert.Throws<ArgumentException>(() => new FormationMember(" ", Vector3d.Zero, spatial, Ground));
        Assert.Throws<ArgumentException>(() => new FormationMember("aisle", Vector3d.Zero, default, Ground));
        Assert.Throws<ArgumentException>(() => new FormationMember("aisle", Vector2d.Zero, Walker, Ground, TraversalMedium.Gas));
        Assert.Throws<ArgumentException>(() => new FormationMember(null, Vector3d.Zero, spatial, Ground, TraversalMedium.Unknown));
    }

    [Fact]
    public void Inputs_AreValidatedEvenWhenTheFirstMemberTakesTheOnlyPlace()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        Assert.Throws<ArgumentException>(() => FormationPlacement.ForTopDown(world, [Member(1), default],
            [Cell(2)], PathAlgorithm.AStar, Budget));
        Assert.Throws<ArgumentException>(() => FormationPlacement.ForTopDown(world, [], [default], PathAlgorithm.AStar, Budget));
        Assert.Throws<ArgumentException>(() => FormationPlacement.ForSpatial(world, [default], [], PathAlgorithm.AStar, Budget));
        Assert.Throws<ArgumentException>(() => FormationPlacement.ForSpatial(world, [],
            [new NavigationEndpoint(default, "aisle", EndpointResolutionPolicy.NearestNavigable, Fixed64.One)],
            PathAlgorithm.AStar, Budget));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormationPlacement.ForSpatial(world, [], [], (PathAlgorithm)8, Budget));
        var empty = FormationPlacement.ForTopDown(world, [Member(1)], [], PathAlgorithm.AStar, Budget);
        Assert.Throws<ArgumentOutOfRangeException>(() => empty.Advance(-1));
        Assert.Equal(NavigationGuideStatus.Success, empty.Advance(0));
        Assert.Null(empty.Assignments[0]);
        world.Dispose();
        Assert.Equal(NavigationGuideStatus.Stale, empty.Status);
    }

    [Fact]
    public void ClosingTheHostWorld_InvalidatesPlacement()
    {
        using var grid = new GridForge.Grids.GridWorld();
        using var world = TrailblazerWorldContext.Attach(grid);
        var batch = FormationPlacement.ForTopDown(world, [Member(1)], [Cell(2)], PathAlgorithm.FlowField, Budget);
        grid.Dispose();
        Assert.Equal(NavigationGuideStatus.Stale, batch.Advance(1));
    }

    private static NavigationCellAddress Cell(int x) => new("aisle", new VoxelIndex(x, 1, 0));

    private static void PublishAisle(TrailblazerWorldContext world, int gap = -1)
    {
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(17, 1, 0));
        Assert.True(world.World.TryAddGrid(grid, out _));
        var map = new NavigationMapBuilder("aisle", grid).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        var floor = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.One);
        for (int x = 0; x <= 17; x++)
            if (x != gap)
                map.AddCell(Cell(x).Index, floor);
        Publish(world, map);
    }

    private static void Publish(TrailblazerWorldContext world, NavigationMapBuilder map)
    {
        var policy = new NavigationAreaPolicy(Ground, [new NavigationAreaRule(true, Fixed64.Zero)]);
        Assert.True(world.Pathing.Admit(new NavigationAreaPolicyCommitOperation(policy, 1, 1)));
        var operation = new NavigationMapCommitOperation(new PreparedNavigationMap(map.Build(), 1),
            OverlayReplacementPolicy.Clear, 2, 1);
        Assert.True(world.Pathing.Admit(operation));
        world.Simulate();
        world.LateSimulate();
        Assert.Equal(NavigationOperationStatus.Applied, operation.Receipt.Status);
    }

    private sealed class Worker : Navigator2D
    {
        public Worker(TrailblazerWorldContext world, int index, NavigationAcquisitionMode mode)
            : base(world, "aisle", new Guid(index + 1, 0, 0, new byte[8]),
                new NavigationPose2D(new Vector2d(9 - index, 0), default), Fixed64.Half,
                default, TraversalMedium.Solid, modules: NavigatorModules.Steering)
        {
            ConfigureAcquisitionMode(mode);
        }

        public NavigationPose2D Target;
        protected override void SubmitMotionTarget(in NavigationMotionRequest2D request) => Target = request.Target;
        protected override NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request) =>
            new(Target, NavigationSupportStatus.NotApplicable);
    }
}
