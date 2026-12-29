using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DDetourTests
{
    // The standalone session observes the same accepted state without adding a second body.
    private sealed class Observer(ISteer actor) : ISteer
    {
        public Guid GlobalId { get; } = new("257982be-028e-44b7-8d20-1706b8887511");
        public NavigationAgentProfile NavigationProfile => actor.NavigationProfile;
        public Vector3d Position => actor.Position;
        public Vector3d Velocity => actor.Velocity;
        public Vector3d Acceleration => actor.Acceleration;
        public Fixed64 StuckThresholdSpeed => actor.StuckThresholdSpeed;
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, false)]
    [InlineData(NavigationAcquisitionMode.Immediate, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, true)]
    public void StandaloneAndInstalledSteeringFollowTheSameBendsAfterAStopAndASidewaysPush(
        NavigationAcquisitionMode mode, bool exact)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false, addNavigation: false);
        var query = PublishWall(world, exact);
        var start = query.Start.Position + Vector3d.Up * Fixed64.Quarter;
        using var actor = world.CreateActor(start, profile: query.Agent, modules: NavigatorModules.Steering);
        var navigator = actor.Navigator;
        var observer = new Observer(navigator);
        var direct = new NavSteering(world.Trailblazer);
        var installed = navigator.Steering!;
        direct.BrakingPower = installed.BrakingPower = (Fixed64)64;
        direct.ConfigureAcquisitionMode(mode);
        installed.ConfigureAcquisitionMode(mode);
        // The default countdown can miss the opening before the last bend.
        direct.ConfigurePathRechecks(1, 0);
        installed.ConfigurePathRechecks(1, 0);
        direct.ApplyGuidedTrekRequest(query, observer, TraversalMedium.Solid);
        try
        {
            navigator.ApplyGuidedTrekRequest(query);
            // The two tickets can transfer on different frames. Hold at the
            // start until both sessions can move from the same accepted pose.
            if (mode == NavigationAcquisitionMode.Scheduled)
            {
                for (int i = 0; i < 64 && !(direct.HasNavigationGuidance && installed.HasNavigationGuidance); i++)
                {
                    world.Trailblazer.Simulate();
                    world.Gravitas.Simulate();
                    direct.Simulate(observer, out _);
                    navigator.Simulate(Fixed64.Zero);
                    world.Resolve(actor);
                    Assert.Equal(start, navigator.Position);
                }
                Assert.True(direct.HasNavigationGuidance && installed.HasNavigationGuidance);
            }
            var first = BlockStep(Vector3d.Forward);
            Assert.True(installed.HasNavigationGuidance);
            if (!exact)
            {
                Assert.Equal(Vector3d.Forward * Fixed64.Quarter, first);
                Assert.Equal(query.Start.Position + new Vector3d(0, 0, 9), installed.ApproachTarget);
            }

            // The host moves sideways. Both steering sessions must sample that accepted foot next.
            var push = Vector3d.Left * Fixed64.Quarter;
            Assert.NotEqual(push, Step(host: push));
            Assert.Equal(start + push, navigator.Position);
            bool passedGate = false;
            bool vetoedShortcut = false;
            for (int frame = 0; frame < 128 && !installed.IsAtDestination; frame++)
            {
                if (installed.HasLineOfSightPath && !vetoedShortcut)
                {
                    Assert.True(exact);
                    Assert.True(passedGate);
                    Assert.Equal(query.End.Position, installed.Destination);
                    BlockStep(-Vector3d.Forward);
                    Assert.True(installed.HasLineOfSightPath);
                    vetoedShortcut = true;
                }
                else
                    Step();
                if (navigator.LastCommittedCell?.Address.Index == new VoxelIndex(6, 0, 11))
                    passedGate = true;
            }
            Assert.True(passedGate);
            Assert.Equal(exact, vetoedShortcut);
            Assert.True(direct.IsAtDestination);
            Assert.True(installed.IsAtDestination);
            if (query.ArrivalRadius is Fixed64 range)
                Assert.True((navigator.FootPosition - query.End.Position).Magnitude <= range);
            else
                Assert.Equal(query.End.Position, navigator.FootPosition);
        }
        finally
        {
            direct.StopMove();
        }

        Vector3d BlockStep(Vector3d direction)
        {
            var before = navigator.Position;
            using var blocker = world.CreateActor(before + direction * Fixed64.Half, profile: query.Agent);
            var proposal = Step(blocker);
            Assert.NotEqual(Vector3d.Zero, proposal);
            Assert.Equal(before, navigator.Position);
            Assert.False(installed.IsAtDestination);
            return proposal;
        }

        Vector3d Step(GravitasNavigatorActor? blocker = null, Vector3d? host = null)
        {
            world.Trailblazer.Simulate();
            world.Gravitas.Simulate();
            direct.Simulate(observer, out var action);
            Assert.Null(action);
            var expected = direct.SuggestDisplacement(Fixed64.Quarter);
            navigator.SelectHostDisplacement = suggested =>
            {
                Assert.Equal(expected, suggested);
                return host ?? suggested;
            };
            navigator.Simulate(Fixed64.Quarter);
            Assert.Equal(direct.ApproachTarget, installed.ApproachTarget);
            Assert.Equal(direct.HasLineOfSightPath, installed.HasLineOfSightPath);
            Assert.Equal(direct.HasNavigationGuidance, installed.HasNavigationGuidance);
            Assert.Equal(direct.IsAtDestination, installed.IsAtDestination);
            if (blocker != null)
            {
                blocker.Navigator.Simulate();
                world.Resolve(actor, blocker);
            }
            else
                world.Resolve(actor);
            Assert.Equal(actor.Body.Position3d, navigator.Position);
            return expected;
        }
    }

    private static PathQuery PublishWall(GravitasNavigatorScenarioFixture world, bool exact)
    {
        var context = world.Trailblazer;
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(11, 0, 11));
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var builder = new NavigationMapBuilder("wall", binding);
        var floor = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None,
            default, Fixed64.Zero, Fixed64.One, Fixed64.One);
        for (int x = 0; x <= 11; x++)
            for (int z = 0; z <= 11; z++)
                if (x != 6 || z == 11)
                    builder.AddCell(new VoxelIndex(x, 0, z), floor);
        var operation = new NavigationMapCommitOperation(new PreparedNavigationMap(builder.Build(), 1),
            OverlayReplacementPolicy.Clear, 3, context.FrameCount + 1);
        Assert.True(context.Pathing.Admit(operation));
        context.Simulate();
        Assert.Equal(NavigationOperationStatus.Applied, operation.Receipt.Status);
        context.LateSimulate();
        world.AddBox(new Vector3d(6, -1, 6), new Vector3d(14, 1, 14), layer: 0);
        world.AddBox(new Vector3d(6, 0, 5), new Vector3d(1, 2, 11));
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Quarter),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        // The ranged order keeps its guide even when the final leg comes into view.
        return new PathQuery(new NavigationEndpoint(new Vector3d((Fixed64)2, -Fixed64.Half, (Fixed64)2), "wall"),
            new NavigationEndpoint(new Vector3d((Fixed64)10, -Fixed64.Half, (Fixed64)5), "wall"),
            profile, world.CreateQuery().AreaPolicy, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.AStar, new NavigationWorkBudget(65536, 4096, 4096, 65536, 4096, 0, 0, 0, 256, 500, 4),
            allowTransitions: false, arrivalRadius: exact ? null : Fixed64.FromFraction(1, 16));
    }
}
