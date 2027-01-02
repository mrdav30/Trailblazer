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
            int[] stations = [17, 16, 15, 14, 13, 12, 11];
            var route = new NavigationCellAddress[18];
            int[] assigned = StationOrder.Assign(crew.Count, stations.Length, routeLimit: 7, CheckRoute);
            var accepted = mode == NavigationAcquisitionMode.Scheduled
                ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success;

            for (int i = 0; i < crew.Count; i++)
            {
                if (assigned[i] < 0)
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
                    Assert.Equal(accepted, actor.ApplyGuidedTrekRequest(Cell(stations[assigned[i]]), Ground, algorithm, Budget));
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
                int expectedX = hasPlace ? stations[i] : 9 - i;
                Assert.Equal(hasPlace, worker.HasArrived);
                Assert.Equal(new Vector2d(expectedX, 0), worker.Pose.Center);
                Assert.Equal(Cell(expectedX), worker.LastCommittedCell!.Value.Address);
                Assert.Equal(-1, worker.MovementGroupId);
            }

            NavigationGuideStatus CheckRoute(int actor, int station)
            {
                var worker = crew[actor];
                var profile = worker.NavigationProfile;
                var status = world.Pathing.ResolveTopDownEndpoint("aisle", worker.Pose.Center, profile.Radius,
                    Ground, worker.CurrentMedium, profile.Capabilities, Budget, out var start);
                if (status != NavigationGuideStatus.Success)
                    return status;
                return world.Pathing.FindTopDownRoute(start, Cell(stations[station]), profile.Radius,
                    Ground, worker.CurrentMedium, profile.Capabilities, algorithm, Budget, route, out _, out _);
            }
        }
        finally
        {
            foreach (var worker in crew)
                worker.Dispose();
        }
    }

    private static NavigationCellAddress Cell(int x) => new("aisle", new VoxelIndex(x, 1, 0));

    private static void PublishAisle(TrailblazerWorldContext world)
    {
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(17, 1, 0));
        Assert.True(world.World.TryAddGrid(grid, out _));
        var map = new NavigationMapBuilder("aisle", grid).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        var floor = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.One);
        for (int x = 0; x <= 17; x++)
            map.AddCell(Cell(x).Index, floor);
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
