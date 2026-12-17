using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

/// <content>Top-down guide identity, action ownership and arrival across traversal media.</content>
public sealed partial class NavigationTopDownTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SameCellSwimEntryRequiresAnActionAndChangesOnlyTheCompletingLease(PathAlgorithm algorithm)
    {
        using var context = TrailblazerWorldContext.CreateOwned(settings: PlanarSchedulingTestSettings.Create());
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)).Should().BeTrue();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(0, 1, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        var shore = ScheduledCell(0);
        var cell = new NavigationCell(TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.None,
            default, Fixed64.Half, Fixed64.One, Fixed64.Zero);
        Publish(context, TopDown("plane", grid).AddCell(shore.Index, cell)
            .AddTransition(new TraversalTransitionDefinition("dive", TraversalTransitionType.SwimEntry,
                shore.Index, TraversalMedium.Solid, shore, TraversalMedium.Liquid, TraversalCapability.Swim, Fixed64.Two))
            .Build(), 2);

        var profile = Swimmer();
        context.Guides.RequestTopDownGuide(shore, shore, profile, Policy.Key, TraversalMedium.Solid,
            TraversalMedium.Liquid, algorithm, RouteBudget(), out _).Should().Be(NavigationGuideStatus.NoPath);
        context.Guides.RequestTopDownGuide(shore, shore, profile, Policy.Key, TraversalMedium.Liquid,
            TraversalMedium.Solid, algorithm, RouteBudget(), out _, allowTransitions: true)
            .Should().Be(NavigationGuideStatus.NoPath);

        using var first = Schedule(TraversalMedium.Liquid);
        using var second = Schedule(TraversalMedium.Liquid);
        using var stationary = Schedule(TraversalMedium.Solid);
        using var guide = Take(first);
        using var follower = Take(second);
        using var dry = Take(stationary);
        dry.StepCount.Should().Be(1);
        dry.CurrentMedium.Should().Be(TraversalMedium.Solid);
        dry.TotalCost.Should().Be(Fixed64.Zero);
        guide.StepCount.Should().Be(2);
        guide.TotalCost.Should().Be(Fixed64.Two + Fixed64.Half);
        guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Pending);
        guide.TryGetPendingTransition(out var dive).Should().Be(NavigationGuideStatus.Success);
        dive.SourceAddress.Should().Be(shore);
        dive.DestinationAddress.Should().Be(shore);
        dive.SourceMedium.Should().Be(TraversalMedium.Solid);
        dive.DestinationMedium.Should().Be(TraversalMedium.Liquid);
        guide.CurrentMedium.Should().Be(TraversalMedium.Solid);
        follower.CompletePendingTransition(dive).Should().Be(NavigationGuideStatus.Stale);
        guide.CompletePendingTransition(dive).Should().Be(NavigationGuideStatus.Success);
        guide.CurrentMedium.Should().Be(TraversalMedium.Liquid);
        follower.CurrentMedium.Should().Be(TraversalMedium.Solid);
        follower.TryGetPendingTransition(out var ownDive).Should().Be(NavigationGuideStatus.Success);
        follower.CompletePendingTransition(ownDive).Should().Be(NavigationGuideStatus.Success);
        follower.CurrentMedium.Should().Be(TraversalMedium.Liquid);

        NavigationTopDownGuideRequest Schedule(TraversalMedium end)
        {
            context.Guides.ScheduleTopDownGuide(shore, shore, profile, Policy.Key, TraversalMedium.Solid, end,
                algorithm, RouteBudget(), out var request, allowTransitions: true).Should().Be(NavigationGuideStatus.Pending);
            return TestRequire.NotNull(request);
        }

        NavigationTopDownGuideLease Take(NavigationTopDownGuideRequest request)
        {
            CompleteScheduled(context, request);
            request.TryTakeTopDownGuide(out var result).Should().BeTrue();
            return result;
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ArrivalRadiusAcceptsOnlyTheRequestedMediumAndStillProvesTheWholeCircle(PathAlgorithm algorithm)
    {
        using var context = CreateContext();
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(3, 1, 0));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        var water = new NavigationCell(TraversalMedia.Liquid, TraversalCapability.Swim, default,
            Fixed64.Zero, Fixed64.One, Fixed64.Zero);
        Publish(context, TopDown("plane", grid)
            .AddCell(ScheduledCell(0).Index, Open)
            .AddCell(ScheduledCell(1).Index, water)
            .AddCell(ScheduledCell(2).Index, water)
            .AddCell(ScheduledCell(3).Index, Open)
            .AddTransition(new TraversalTransitionDefinition("swim", TraversalTransitionType.SwimEntry,
                ScheduledCell(0).Index, TraversalMedium.Solid, ScheduledCell(1), TraversalMedium.Liquid,
                TraversalCapability.Swim, Fixed64.Two)).Build(), 2);

        Request(Swimmer(), Fixed64.Zero, out _).Should().Be(NavigationGuideStatus.InvalidEnd);
        Request(Swimmer(Fixed64.Half + Fixed64.MinIncrement), Fixed64.One, out _)
            .Should().Be(NavigationGuideStatus.InvalidStart);
        Request(Swimmer(Fixed64.Half), Fixed64.One, out var acquired).Should().Be(NavigationGuideStatus.Success);
        using var guide = acquired;
        guide.StepCount.Should().Be(3);
        guide.TotalCost.Should().Be((Fixed64)3);
        guide.TryGetPendingTransition(out var entry).Should().Be(NavigationGuideStatus.Success);
        guide.CompletePendingTransition(entry).Should().Be(NavigationGuideStatus.Success);
        guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
        guide.CurrentMedium.Should().Be(TraversalMedium.Liquid);
        guide.TryGetCurrentStep(out var end, out var center).Should().Be(NavigationGuideStatus.Success);
        end.Should().Be(ScheduledCell(2));
        center.Should().Be(new Vector2d(2, 0));

        NavigationGuideStatus Request(NavigationAgentProfile2D profile, Fixed64 radius,
            out NavigationTopDownGuideLease result) =>
            context.Guides.RequestTopDownGuide(ScheduledCell(0), ScheduledCell(3), profile, Policy.Key,
                TraversalMedium.Solid, TraversalMedium.Liquid, algorithm, RouteBudget(), out result,
                allowTransitions: true, arrivalRadius: radius);
    }

    [Fact]
    public void TopDownAdmissionRequiresTheCorrectModeAndPermissionForBothEndpoints()
    {
        using var context = CreateScheduledPlanarContext();
        var sideView = new NavigationAgentProfile2D(NavigationMode2D.SideView, Fixed64.Quarter,
            default, default, default, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        Reject(sideView, TraversalMedium.Solid, TraversalMedium.Solid);
        Reject(Swimmer(), TraversalMedium.Gas, TraversalMedium.Solid);
        Reject(Swimmer(), TraversalMedium.Solid, TraversalMedium.Gas);

        void Reject(NavigationAgentProfile2D profile, TraversalMedium from, TraversalMedium to)
        {
            context.Guides.RequestTopDownGuide(ScheduledCell(0), ScheduledCell(2), profile, Policy.Key,
                from, to, PathAlgorithm.AStar, RouteBudget(), out _).Should().Be(NavigationGuideStatus.InvalidProfile);
            context.Guides.ScheduleTopDownGuide(ScheduledCell(0), ScheduledCell(2), profile, Policy.Key,
                from, to, PathAlgorithm.FlowField, RouteBudget(), out var request)
                .Should().Be(NavigationGuideStatus.InvalidProfile);
            request.Should().BeNull();
        }
    }

    private static NavigationAgentProfile2D Swimmer(Fixed64? radius = null) =>
        new(NavigationMode2D.TopDown, radius ?? Fixed64.Quarter, default, default, default, default,
            TraversalMedia.Solid | TraversalMedia.Liquid, TraversalCapability.Swim);
}
