using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationSideViewTests
{
    [Theory]
    [InlineData(2, NavigationGuideStatus.BudgetExceeded)]
    [InlineData(3, NavigationGuideStatus.NoPath)]
    public void ScheduledRegionalFlow_AHigherSupportMustStillAffordTheDestination(int covered, NavigationGuideStatus result)
    {
        using var context = Scene(out _);
        var builder = SideView("side", Grid);
        AddFloor(builder, 0, Fixed64.Quarter);
        builder.AddCell(Cell(0, 2).Index, Air);
        AddFloor(builder, 3, -Fixed64.Quarter);
        Publish(context, builder.Build());
        var profile = Profile();
        var budget = GuideBudget(candidates: 32, covered: covered);

        NavigationSideViewGuideRequest Schedule(int start)
        {
            context.Guides.ScheduleSideViewGuide(Cell(start), Cell(3), profile, Policy.Key, PathAlgorithm.FlowField,
                budget, out var ticket, arrivalRadius: Fixed64.Quarter).Should().Be(NavigationGuideStatus.Pending);
            return TestRequire.NotNull(ticket);
        }

        using var first = Schedule(3);
        using var high = Schedule(0);
        using var unsupported = Schedule(1);
        using var duplicate = Schedule(3);
        RunScheduled(context, duplicate).Should().Be(NavigationGuideStatus.Success);
        first.Status.Should().Be(NavigationGuideStatus.Success);
        // The higher start touches both the floor and the air cell above.
        // Only a third covered cell lets it prove the goal and search the gap.
        high.Status.Should().Be(result);
        unsupported.Status.Should().Be(NavigationGuideStatus.InvalidStart);
    }

    [Fact]
    public void ScheduledRegionalFlow_CancelledFollowerDoesNotHideTheNewGoalProof()
    {
        var settings = PlanarSchedulingTestSettings.Create(new NavigationSchedulingSettings(operationStepLimit: 1));
        using var context = Scene(out _, settings: settings);
        var builder = SideView("side", Grid);
        for (int x = 0; x <= 2; x++)
            AddFloor(builder, x, -Fixed64.Half);
        Publish(context, builder.Build());

        NavigationSideViewGuideRequest Schedule(int start)
        {
            context.Guides.ScheduleSideViewGuide(Cell(start), Cell(2), Profile(), Policy.Key, PathAlgorithm.FlowField,
                GuideBudget(candidates: 32), out var ticket, arrivalRadius: Fixed64.One)
                .Should().Be(NavigationGuideStatus.Pending);
            return TestRequire.NotNull(ticket);
        }

        using var original = Schedule(1);
        using var next = Schedule(0);
        using var cancelled = Schedule(0);
        using var duplicate = Schedule(0);
        RunScheduled(context, original).Should().Be(NavigationGuideStatus.Success);
        var change = new NavigationMapOverlayDelta("side",
            cells: [NavigationCellOverlayOperation.Suppress(Cell(2).Index)]);
        var edit = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
            new NavigationOverlayTransaction([change])), 3, context.FrameCount + 1);
        context.Pathing.Admit(edit).Should().BeTrue();
        RunScheduled(context, next).Should().Be(NavigationGuideStatus.Success);
        edit.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        cancelled.Dispose();

        int visits = 0;
        for (int i = 0; i < 128 && duplicate.Status == NavigationGuideStatus.Pending; i++)
        {
            TickScheduledSideView(context);
            visits += context.Guides.Scheduler.LastFrameCountedWork.EndpointCandidateRemaining;
        }
        duplicate.TryTakeSideViewGuide(out var result).Should().BeTrue();
        using (result)
            result.TotalCost.Should().Be(Fixed64.One);
        visits.Should().Be(1);
    }
}
