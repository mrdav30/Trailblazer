using System;
using System.Collections.Generic;
using FixedMathSharp;
using GridForge.Configuration;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    public void TopDownDodgeBesideAGatepostKeepsTheWaypointReachable(
        PathAlgorithm algorithm, NavigationAcquisitionMode mode)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(32);
        var grid = new GridConfiguration(new Vector3d(-1, 0, -1), new Vector3d(13, 1, 7));
        Assert.True(context.World.TryAddGrid(grid, out _));
        var map = new NavigationMapBuilder("plane", grid).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        // The opening at (10, 5) ends at a post whose corner is (10.5, 4.5).
        for (int x = 10; x <= 12; x++)
            for (int z = 4; z <= 6; z++)
                if (x != 10 || z == 5)
                    map.AddCell(Cell(x, z).Index, Open);
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, Policy, 2);
        context.LateSimulate();

        var radius = Fixed64.FromFraction(3, 8);
        var start = new Vector2d(11, 5);
        var parked = start + new Vector2d(radius, Fixed64.FromFraction(3, 4));
        const NavigatorModules modules = NavigatorModules.Steering | NavigatorModules.Motor;
        using var peer = new Host(context, parked, radius, alternateId: true, modules: modules);
        var status = mode == NavigationAcquisitionMode.Scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success;
        // Run one order at a time. Concurrent scheduled requests may start on different frames.
        var trace = new List<Vector2d>();
        using (var actor = new Host(context, start, radius, modules: modules))
        {
            actor.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.One };
            actor.ConfigureAcquisitionMode(mode);
            Assert.Equal(status, actor.ApplyGuidedTrekRequest(Cell(11, 4), Policy.Key, algorithm, Budget));
            for (int frame = 0; frame < 40 && !actor.HasArrived; frame++)
            {
                context.Simulate();
                actor.Simulate();
                peer.Simulate();
                actor.Accept(actor.Request.Target.Center);
                actor.LateSimulate();
                FinishFrame();
                Assert.NotEqual(NavigationGuideStatus.NoPath, actor.GuidanceStatus);
                trace.Add(actor.Pose.Center);
            }
            Assert.True(actor.HasArrived);
            Assert.Contains(trace, center => center.X < start.X);
            Assert.Equal(new Vector2d(11, 4), actor.Pose.Center);
        }

        var initial = new NavigationMotionResult2D(new NavigationPose2D(start, default), NavigationSupportStatus.NotApplicable);
        using var direct = new NavSteering2D(context, "plane", new Guid(3, 0, 0, new byte[8]), initial,
            peer.NavigationProfile);
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown, initial,
            peer.Motor!.Handler.Profile.CreateForActor(), direct.NavigationProfile.Capabilities);
        direct.BehaviorWeights = new() { Avoidance = Fixed64.One };
        direct.ConfigureAcquisitionMode(mode);
        Assert.Equal(status, direct.ApplyGuidedTrekRequest(Cell(11, 4), Policy.Key, algorithm, Budget));
        foreach (var expected in trace)
        {
            context.Simulate();
            var target = PlanarMovement.Simulate(motor, direct).Target;
            peer.Simulate();
            var accepted = new NavigationMotionResult2D(target, NavigationSupportStatus.NotApplicable);
            motor.LateSimulate(accepted);
            direct.LateSimulate(accepted);
            FinishFrame();
            Assert.Equal(expected, direct.Pose.Center);
        }
        Assert.True(direct.HasArrived);

        void FinishFrame()
        {
            Assert.Equal(parked, peer.Request.Target.Center);
            peer.Accept(parked);
            peer.LateSimulate();
            context.LateSimulate();
        }
    }
}
