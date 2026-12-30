using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks side-view support and connector ownership while the ticket queue is full.</content>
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

        static NavigationMotionResult2D Grounded(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.Found,
                new NavigationSupport2D(center - Vector2d.Forward * Fixed64.Half, Vector2d.Forward, Fixed64.One));
    }
}
