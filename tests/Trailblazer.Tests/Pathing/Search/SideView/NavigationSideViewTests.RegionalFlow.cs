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
}
