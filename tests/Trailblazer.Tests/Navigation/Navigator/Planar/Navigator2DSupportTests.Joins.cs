using System;
using System.Collections.Generic;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void RestoredWalkerResumesTheFlatLegButReturnsBeforeAnAirborneBend(PathAlgorithm algorithm, bool drop)
    {
        using var context = GuidedStepScene(flat: !drop);
        var start = drop ? HighAnchor : Vector2d.Zero;
        using var host = new Host(context, pose: new NavigationPose2D(start, default), modules: NavigatorModules.Steering);
        host.Result = Grounded(start);
        host.RefreshSupport();
        Assert.Equal(NavigationGuideStatus.Success, ApplySideView(host, descending: drop, algorithm: algorithm));
        Step(context, host);
        Step(context, host);
        var checkpoint = start + Vector2d.Right * (drop ? -Fixed64.Quarter : Fixed64.Quarter);
        Assert.Equal(checkpoint, host.Pose.Center);
        var saved = SerializationUtility.SerializeRecord(host, false);

        using var fresh = GuidedStepScene(flat: !drop);
        using var restored = new Host(fresh, modules: NavigatorModules.Steering);
        SerializationUtility.PopulateRecord(restored, saved, false);
        Assert.Equal(checkpoint, restored.Pose.Center);
        restored.Result = Grounded(checkpoint);
        restored.RefreshSupport();
        for (int frame = 0; frame < 32 && restored.Pose.Center == checkpoint; frame++)
            Step(fresh, restored);

        // Only the flat route has an ordinary supported target beyond the checkpoint.
        Assert.Equal(drop ? HighAnchor : Vector2d.Right * Fixed64.Half, restored.Pose.Center);
        Assert.False(restored.HasArrived);

        static void Step(TrailblazerWorldContext world, Host actor)
        {
            world.Simulate();
            actor.Simulate(Fixed64.Quarter);
            actor.Result = Grounded(actor.Request.Target.Center);
            actor.LateSimulate();
            world.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false, false)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, true, false)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled, false, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false, false, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, true, false, true)]
    public void ValleyJoinRequiresTheExactGroundedWaypoint(PathAlgorithm algorithm, NavigationAcquisitionMode mode,
        bool reverse, bool loseSupport, bool republish = false)
    {
        Run().Should().Equal(Run());

        List<(Vector2d Center, Vector2d Velocity, NavigationGuideStatus? Status)> Run()
        {
            using var context = GuidedScene(PathTestFactory.BuildSideViewValley(GuidedGrid).Build());
            var from = GuidedAddress(reverse ? 1 : 0);
            var to = GuidedAddress(reverse ? 0 : 1);
            var profile = new NavigationAgentProfile2D(NavigationMode2D.SideView, Fixed64.FromFraction(15, 64),
                Fixed64.Half, Fixed64.Zero, Fixed64.Zero, Fixed64.Half, TraversalMedia.Solid,
                TraversalCapability.None);
            context.Pathing.ResolveSideViewAnchor(from, profile, SideViewPolicy, SideViewBudget, out var start)
                .Should().Be(NavigationGuideStatus.Success);
            context.Pathing.ResolveSideViewAnchor(to, profile, SideViewPolicy, SideViewBudget, out var end)
                .Should().Be(NavigationGuideStatus.Success);
            var corner = new Vector2d(Fixed64.FromFraction(27, 64), Fixed64.FromFraction(15, 64));
            using var host = new Host(context, profile, NavigationMotorSettings2D.SideView(Fixed64.Two),
                new NavigationPose2D(start, Fixed64.Zero));
            host.Sample(Ground);
            host.RefreshSupport();
            host.ConfigureAcquisitionMode(mode);
            host.ApplySideViewGuidedTrekRequest(from, to, SideViewPolicy, algorithm, SideViewBudget)
                .Should().Be(mode == NavigationAcquisitionMode.Immediate ? NavigationGuideStatus.Success : NavigationGuideStatus.Pending);

            bool acceptedCorner = false;
            bool clipped = false;
            var replay = new List<(Vector2d, Vector2d, NavigationGuideStatus?)>();
            for (int i = 0; i < 128 && !host.HasArrived; i++)
            {
                context.Simulate();
                host.Simulate();
                var target = host.Request.Target.Center;
                if (!acceptedCorner)
                    (reverse ? target.X >= corner.X : target.X <= corner.X).Should().BeTrue();
                if (!reverse && !clipped && target == corner)
                {
                    target = (target + host.Pose.Center) * Fixed64.Half;
                    clipped = true;
                }
                var support = target == corner
                    ? new NavigationSupport2D(new Vector2d(corner.X, -Fixed64.Quarter), Vector2d.Forward, Fixed64.One)
                    : Ground;
                host.Accept(target, loseSupport && target == corner ? null : support);
                host.LateSimulate();
                context.LateSimulate();
                replay.Add((host.Pose.Center, host.Velocity, host.GuidanceStatus));
                if (republish && !acceptedCorner && target == corner)
                    PublishGuidedMap(context, PathTestFactory.BuildSideViewValley(GuidedGrid).Build(), 3, version: 2);
                acceptedCorner |= target == corner;
                if (loseSupport && acceptedCorner)
                    break;
            }

            acceptedCorner.Should().BeTrue();
            clipped.Should().Be(!reverse);
            host.Pose.Center.Should().Be(loseSupport ? corner : end);
            host.HasArrived.Should().Be(!loseSupport);
            host.GuidanceStatus.Should().Be(loseSupport ? NavigationGuideStatus.InvalidEnd : NavigationGuideStatus.Success);
            context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
            return replay;
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ReplacingADropDuringRecoveryStillRequiresTheHighAnchorAndBend(PathAlgorithm algorithm)
    {
        using var context = GuidedStepScene();
        using var actor = new NavSteering2D(context, "side", Guid.Parse("405f69d7-e085-4937-b011-48b2361185a0"),
            Grounded(HighAnchor), Profile);
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplySideViewGuidedTrekRequest(
            GuidedAddress(1), GuidedAddress(0), SideViewPolicy, algorithm, SideViewBudget));
        Step(Fixed64.Quarter, HighAnchor);
        var interrupted = HighAnchor - Vector2d.Right * Fixed64.Quarter;
        Step(Fixed64.Quarter, interrupted);

        // The center lies exactly on the horizontal approach to the drop, but
        // that stage ends at an airborne bend, not an ordinary supported anchor.
        var replacement = GuidedMap(GuidedGrid, 1, Fixed64.One);
        for (int version = 2; version <= 3; version++)
        {
            PublishGuidedMap(context, replacement, version + 1, version);
            Step(Fixed64.Eighth, interrupted);
            Assert.Equal(NavigationGuideStatus.Stale, actor.GuidanceStatus);
            for (int i = 0; i < 64 && actor.Pose.Center == interrupted; i++)
            {
                context.Simulate();
                var target = actor.Simulate(Fixed64.Eighth);
                actor.LateSimulate(Grounded(target));
                context.LateSimulate();
            }
            interrupted += Vector2d.Right * Fixed64.Eighth;
            Assert.Equal(interrupted, actor.Pose.Center);
            Assert.Equal(version == 2 ? 1 : 0, context.Guides.Scheduler.RetainedValidationInterestCount);
        }
        Step(Fixed64.One, Bend);
        Assert.False(actor.HasArrived);
        Step(Fixed64.One, Vector2d.Zero);
        Assert.True(actor.HasArrived);

        void Step(Fixed64 distance, Vector2d expected)
        {
            context.Simulate();
            Assert.Equal(expected, actor.Simulate(distance));
            actor.LateSimulate(expected == Bend
                ? new NavigationMotionResult2D(new NavigationPose2D(expected, default), NavigationSupportStatus.NoSupport)
                : Grounded(expected));
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void MovingWhileTheReplacementIsQueuedRequiresACheckedReturn(PathAlgorithm algorithm)
    {
        using var context = GuidedStepScene(flat: true);
        using var actor = new NavSteering2D(context, "side", Guid.Parse("52244c25-45ab-4ee3-883e-fee080276746"),
            Grounded(default), Profile);
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplySideViewGuidedTrekRequest(
            GuidedAddress(0), GuidedAddress(1), SideViewPolicy, algorithm, SideViewBudget));
        Step();
        Step();
        var interrupted = Vector2d.Right * Fixed64.Quarter;
        Assert.Equal(interrupted, actor.Pose.Center);
        PublishGuidedMap(context, GuidedMap(GuidedGrid, 1, Fixed64.One, flat: true), 3, version: 2);
        Step();
        Assert.Equal(NavigationGuideStatus.Stale, actor.GuidanceStatus);

        // Still on the same line, but this extra displacement came from the host.
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        context.Simulate();
        Assert.Equal(interrupted, actor.Simulate(Fixed64.Quarter));
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        var shifted = interrupted + Vector2d.Right * Fixed64.Eighth;
        actor.LateSimulate(Grounded(shifted));
        context.LateSimulate();

        for (int i = 0; i < 64 && actor.Pose.Center == shifted; i++)
            Step();
        Assert.Equal(Vector2d.Right * Fixed64.Eighth, actor.Pose.Center);
        Assert.Equal(1, context.Guides.Scheduler.RetainedValidationInterestCount);
        // The return reaches its anchor but loses its guide before commit.
        // Reacquisition must start from the accepted support and release the turn.
        context.Simulate();
        Assert.Equal(Vector2d.Zero, actor.Simulate(Fixed64.Quarter));
        Assert.True(context.World.TryAddGrid(
            new GridConfiguration(new Vector3d(20, 0, 20), new Vector3d(21, 1, 21)), out _));
        actor.LateSimulate(Grounded(Vector2d.Zero));
        context.LateSimulate();
        Assert.Equal(NavigationGuideStatus.Stale, actor.GuidanceStatus);
        Assert.Equal(Vector2d.Zero, actor.Pose.Center);
        Assert.Equal(0, context.Guides.Scheduler.RetainedValidationInterestCount);
        for (int i = 0; i < 64 && !actor.HasArrived; i++)
            Step();
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);

        void Step()
        {
            context.Simulate();
            var target = actor.Simulate(Fixed64.Quarter);
            actor.LateSimulate(Grounded(target));
            context.LateSimulate();
        }
    }
}
