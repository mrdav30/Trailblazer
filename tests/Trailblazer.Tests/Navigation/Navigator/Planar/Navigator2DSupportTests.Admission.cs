using System;
using FixedMathSharp;
using GridForge.Configuration;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks side-view support and connector ownership when admission waits or a guide goes stale.</content>
public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ScheduledPlanarSideViewRechecksTheAcceptedFootBeforeTicketAdmission(PathAlgorithm algorithm)
    {
        using var context = GuidedStepScene(flat: true);
        using var actor = new NavSteering2D(context, "side", Guid.Parse("1242f24a-6683-4007-8b3b-5ab34fe0b242"),
            Grounded(default), Profile);
        actor.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var moved = Vector2d.Right * Fixed64.Quarter;
        var tickets = new NavigationSideViewGuideRequest?[context.Settings.Scheduling.MaxRetainedRequests];
        try
        {
            for (int i = 0; i < tickets.Length; i++)
                Assert.Equal(NavigationGuideStatus.Pending, context.Guides.ScheduleSideViewGuide(
                    GuidedAddress(0), GuidedAddress(1), Profile, SideViewPolicy, algorithm, SideViewBudget, out tickets[i]));
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, actor.ApplySideViewGuidedTrekRequest(
                GuidedAddress(0), GuidedAddress(1), SideViewPolicy, algorithm, SideViewBudget));
            context.Simulate();
            Assert.Equal(Vector2d.Zero, actor.Simulate(Fixed64.Eighth));
            actor.LateSimulate(Grounded(moved));
            context.LateSimulate();
            Assert.Equal(moved, actor.Pose.Center);
        }
        finally
        {
            foreach (var ticket in tickets)
                ticket?.Dispose();
        }

        // The moved foot needs a proved return to the supported anchor before crossing to the next one.
        bool rejoined = false;
        for (int frame = 0; frame < 128 && !actor.HasArrived; frame++)
        {
            context.Simulate();
            var proposed = actor.Simulate(Fixed64.Eighth);
            if (!rejoined)
                Assert.True(proposed.X <= actor.Pose.Center.X);
            actor.LateSimulate(Grounded(proposed));
            context.LateSimulate();
            rejoined |= actor.Pose.Center == Vector2d.Zero;
        }
        Assert.True(rejoined);
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false, false)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, true, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, true, false, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, false, false, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled, true, true, true)]
    public void StaleSideViewStageReacquiresOnlyFromAcceptedSupport(PathAlgorithm algorithm,
        NavigationAcquisitionMode mode, bool grounded = true, bool deflected = false, bool interruptReturn = false)
    {
        using var context = GuidedStepScene(flat: true);
        using var actor = new NavSteering2D(context, "side", Guid.Parse("8c7b03fe-2344-428f-bcb4-f2e0eb336f34"),
            Grounded(default), Profile);
        actor.ConfigureAcquisitionMode(mode);
        Assert.Equal(mode == NavigationAcquisitionMode.Scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success,
            actor.ApplySideViewGuidedTrekRequest(GuidedAddress(0), GuidedAddress(1), SideViewPolicy, algorithm, SideViewBudget));

        for (int i = 0; i < 64 && actor.Pose.Center == Vector2d.Zero; i++)
            StepOnFloor();
        Assert.Equal(Vector2d.Right * Fixed64.Quarter, actor.Pose.Center);

        // A new bake invalidates the guide without moving either support.
        PublishGuidedMap(context, GuidedMap(GuidedGrid, 1, Fixed64.One, flat: true), 3, version: 2);
        if (interruptReturn)
        {
            // Republish during the checked return to the first anchor.
            for (int i = 0; i < 64 && actor.Pose.Center.X == Fixed64.Quarter; i++)
                StepOnFloor(halfStep: true);
            Assert.Equal(Vector2d.Right * Fixed64.Eighth, actor.Pose.Center);
            PublishGuidedMap(context, GuidedMap(GuidedGrid, 1, Fixed64.One, flat: true), 4, version: 3);
        }
        context.Simulate();
        var held = actor.Simulate(Fixed64.Quarter);
        Assert.Equal(actor.Pose.Center, held);
        var accepted = deflected ? Vector2d.Right * Fixed64.Half : held;
        actor.LateSimulate(grounded ? Grounded(accepted) :
            new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
        Assert.Equal(NavigationGuideStatus.Stale, actor.GuidanceStatus);
        Assert.Equal(accepted, actor.Pose.Center);
        if (!grounded || deflected)
        {
            StepOnFloor();
            Assert.Equal(NavigationGuideStatus.InvalidStart, actor.GuidanceStatus);
            Assert.False(actor.HasArrived);
            return;
        }

        for (int i = 0; i < 64 && !actor.HasArrived; i++)
        {
            StepOnFloor();
            Assert.NotEqual(NavigationGuideStatus.InvalidStart, actor.GuidanceStatus);
        }
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);

        void StepOnFloor(bool halfStep = false)
        {
            context.Simulate();
            var travel = halfStep ? Fixed64.Eighth : Fixed64.Quarter;
            var next = actor.Simulate(travel);
            Assert.True((next - actor.Pose.Center).Magnitude <= travel);
            actor.LateSimulate(Grounded(next));
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void PublicationBeforeCommitPreservesTheFirstPartialStepAndItsReturn(int invalidations)
    {
        using var context = GuidedStepScene(flat: true);
        using var actor = new NavSteering2D(context, "side", Guid.Parse("c310bf20-3988-42a8-9b4e-59dde47d6fad"),
            Grounded(default), Profile);
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplySideViewGuidedTrekRequest(
            GuidedAddress(0), GuidedAddress(1), SideViewPolicy, PathAlgorithm.AStar, SideViewBudget));

        int changes = 0;
        for (int i = 0; i < 64 && !actor.HasArrived; i++)
        {
            context.Simulate();
            var next = actor.Simulate(Fixed64.Quarter);
            bool invalidate = changes < invalidations && next != actor.Pose.Center;
            if (invalidate)
            {
                // Interrupt the first step at X = 1/4, then the return as it reaches the original support.
                Assert.Equal(changes == 0 ? Vector2d.Right * Fixed64.Quarter : Vector2d.Zero, next);
                int x = 20 + 2 * changes;
                Assert.True(context.World.TryAddGrid(
                    new GridConfiguration(new Vector3d(x, 0, 20), new Vector3d(x + 1, 1, 21)), out _));
                changes++;
            }
            actor.LateSimulate(Grounded(next));
            context.LateSimulate();
            if (invalidate)
                Assert.Equal(NavigationGuideStatus.Stale, actor.GuidanceStatus);
            Assert.NotEqual(NavigationGuideStatus.InvalidStart, actor.GuidanceStatus);
        }
        Assert.Equal(invalidations, changes);
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);
    }

    private static NavigationMotionResult2D Grounded(Vector2d center) =>
        new(new NavigationPose2D(center, default), NavigationSupportStatus.Found,
            new NavigationSupport2D(center - Vector2d.Forward * Fixed64.Half, Vector2d.Forward, Fixed64.One));
}
