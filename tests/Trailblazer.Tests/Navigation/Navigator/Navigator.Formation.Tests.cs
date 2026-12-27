using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks spatial formation travel through accepted controller frames.</content>
public partial class NavigatorTests
{
    [Theory]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate, false)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, false)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, true, 1200000000)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, true, -1200000000)]
    public void FormationKeepsBothBodiesClearAndReachesTheProvenTargets(
        PathAlgorithm algorithm, NavigationAcquisitionMode acquisition, bool gate, int origin = 0)
    {
        TestWorld.Setup();
        var context = TestWorld.Context;
        context.SetFrameRate(32);
        context.Forces.GravityForce = Fixed64.Zero;
        var grid = new GridConfiguration(new Vector3d(origin - 1, -1, -1), new Vector3d(origin + 22, 3, 12));
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var map = new NavigationMapBuilder("route", grid);
        var floor = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        for (int x = 0; x < 22; x++)
            for (int z = 0; z < 12; z++)
                if (!gate || x != 10 || z == 5)
                    map.AddCell(new VoxelIndex(x + 1, 1, z + 1), floor);
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 2, policy, 1);
        var goal = Foot(16, 5);
        var radius = Fixed64.FromFraction(3, 8);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var first = new TestNavigator(context);
        var second = new TestNavigator(context);
        try
        {
            Start(first, Foot(gate ? 7 : 6, 4));
            Start(second, Foot(gate ? 7 : 8, 6));
            for (int frame = 0; frame < 384; frame++)
            {
                context.Simulate();
                first.Simulate();
                second.Simulate();
                // Accept every proposal unchanged so a collision resolver cannot mask a bad leg.
                first.LateSimulate();
                second.LateSimulate();
                context.LateSimulate();
                if (gate)
                {
                    AssertClear(first.FootPosition);
                    AssertClear(second.FootPosition);
                }
                if (first.Steering!.IsAtDestination && second.Steering!.IsAtDestination)
                    break;
            }
            Assert.True(first.Steering!.IsAtDestination);
            Assert.True(second.Steering!.IsAtDestination);
            // The gate pair already covers its slots at the last recheck. On the
            // wider approach the goal enters the group spread sooner, outside that radius.
            Assert.Equal(gate ? Foot(16, 4) : goal, first.FootPosition);
            Assert.Equal(gate ? Foot(16, 6) : goal, second.FootPosition);
        }
        finally
        {
            first.Reset();
            second.Reset();
        }

        Vector3d Foot(int x, int z) => GuidedPathTestScene.Anchor(binding, new VoxelIndex(x + 1, 1, z + 1));

        void Start(TestNavigator actor, Vector3d foot)
        {
            actor.Activate(Flat(foot.Y), foot + Vector3d.Up * profile.Shape.RootToFootOffsetY,
                profile, FixedQuaternion.FromDirection(Vector3d.Right),
                modules: NavigatorModules.Steering | NavigatorModules.Motor);
            actor.ConstrainTestMotionToSurface(foot.Y);
            actor.Steering!.ConfigureAcquisitionMode(acquisition);
            actor.Steering.BehaviorWeights = default;
            actor.Steering.BrakingPower = (Fixed64)64;
            actor.Steering.WaypointTolerance = Fixed64.Zero;
            var move = actor.Motor!.Handler.Move;
            move.MaxGroundAcceleration = (Fixed64)1024;
            move.MaxSidewaysSpeed = move.MaxBackwardsSpeed = (Fixed64)4;
            move.Speeds = TrekSpeeds.FromMaximum((Fixed64)4);
            var query = new PathQuery(new NavigationEndpoint(foot, "route"), new NavigationEndpoint(goal, "route"),
                profile, policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
                algorithm,
                new NavigationWorkBudget(1_048_576, 1024, 4096, 65536, 65536, 0, 0, 0, 65536, 65536, 0),
                allowTransitions: false);
            actor.ApplyGuidedTrekRequest(query, TrekSpeed.Fast, groupId: 7);
        }

        void AssertClear(Vector3d foot)
        {
            // Distance to the nearer gatepost, including its corner. The opening spans Z 4.5 to 5.5.
            Fixed64 dx = FixedMath.Max(Fixed64.Zero, FixedMath.Abs(foot.X - (Fixed64)(origin + 10)) - Fixed64.Half);
            Fixed64 dz = FixedMath.Max(Fixed64.Zero, Fixed64.Half - FixedMath.Abs(foot.Z - (Fixed64)5));
            Assert.True(dx * dx + dz * dz >= radius * radius, $"Body at {foot} overlaps the gatepost.");
        }
    }
}
