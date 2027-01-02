using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

/// <content>Side-view guide proofs for free capsule motion and supported handoffs.</content>
public sealed partial class NavigationSideViewTests
{
    private static readonly NavigationCell FlightSpace = new(TraversalMedia.Gas, TraversalCapability.Fly,
        default, Fixed64.Zero, Fixed64.One, Fixed64.Two);

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void TakeoffVerticalFlightAndLandingUseEachMediumsOwnAnchors(PathAlgorithm algorithm, bool scheduled)
    {
        var scheduling = new NavigationSchedulingSettings(nodeStepLimit: 1, operationStepLimit: 1);
        using var context = Scene(out _, settings: PlanarSchedulingTestSettings.Create(scheduling));
        var builder = SideView("side", Grid);
        AddFloor(builder, 0, -Fixed64.Half);
        AddFloor(builder, 3, -Fixed64.Half);
        AddFloor(builder, 4, -Fixed64.Half);
        builder.AddCell(Cell(1).Index, FlightSpace).AddCell(Cell(1, 2).Index, FlightSpace)
            .AddTransition(new TraversalTransitionDefinition("launch", TraversalTransitionType.Takeoff,
                Cell(0).Index, TraversalMedium.Solid, Cell(1), TraversalMedium.Gas, TraversalCapability.Fly, Fixed64.Two))
            .AddTransition(new TraversalTransitionDefinition("land", TraversalTransitionType.Landing,
                Cell(1, 2).Index, TraversalMedium.Gas, Cell(3), TraversalMedium.Solid, TraversalCapability.Fly, Fixed64.One));
        Publish(context, builder.Build());

        var profile = FlightProfile(Fixed64.Quarter);
        var budget = new NavigationWorkBudget(4096, 32, 64, 128, 0, 32, 0, 0, 0, 4096, 0);
        NavigationSideViewGuideLease acquired;
        if (scheduled)
        {
            context.Guides.ScheduleSideViewGuide(Cell(0), Cell(4), profile, Policy.Key, TraversalMedium.Solid,
                TraversalMedium.Solid, algorithm, budget, out var queued, allowTransitions: true)
                .Should().Be(NavigationGuideStatus.Pending);
            using var request = TestRequire.NotNull(queued);
            // The supported-only overload must not inherit the first request's permission to cross Gas.
            context.Guides.ScheduleSideViewGuide(Cell(0), Cell(4), profile, Policy.Key, algorithm, budget,
                out var restricted, allowTransitions: true).Should().Be(NavigationGuideStatus.Pending);
            using var grounded = TestRequire.NotNull(restricted);
            RunScheduled(context, request).Should().Be(NavigationGuideStatus.Success);
            request.TryTakeSideViewGuide(out acquired).Should().BeTrue();
            RunScheduled(context, grounded).Should().Be(NavigationGuideStatus.NoPath);
        }
        else
        {
            var grounded = Profile(Fixed64.Quarter, capabilities: TraversalCapability.Fly);
            context.Guides.RequestSideViewGuide(Cell(0), Cell(4), grounded, Policy.Key, TraversalMedium.Solid,
                TraversalMedium.Solid, algorithm, budget, out _, allowTransitions: true)
                .Should().Be(NavigationGuideStatus.NoPath);
            context.Guides.RequestSideViewGuide(Cell(0), Cell(4), profile, Policy.Key, TraversalMedium.Solid,
                TraversalMedium.Solid, algorithm, budget, out acquired, allowTransitions: true)
                .Should().Be(NavigationGuideStatus.Success);
        }

        using var guide = acquired;
        guide.StepCount.Should().Be(5);
        guide.TotalCost.Should().Be((Fixed64)5);
        guide.CurrentMedium.Should().Be(TraversalMedium.Solid);
        guide.TryGetPendingTransition(out var takeoff).Should().Be(NavigationGuideStatus.Success);
        takeoff.SourcePosition.Should().Be(new Vector2d(Fixed64.Zero, -Fixed64.FromFraction(1, 8)));
        takeoff.DestinationPosition.Should().Be(Vector2d.Right);
        takeoff.DestinationMedium.Should().Be(TraversalMedium.Gas);
        guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Pending);
        guide.CompletePendingTransition(takeoff).Should().Be(NavigationGuideStatus.Success);
        guide.CurrentMedium.Should().Be(TraversalMedium.Gas);
        guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
        guide.TryGetCurrentStep(out var owner, out var position).Should().Be(NavigationGuideStatus.Success);
        owner.Should().Be(Cell(1, 2));
        position.Should().Be(new Vector2d(1, 1));
        guide.TryGetPendingTransition(out var landing).Should().Be(NavigationGuideStatus.Success);
        landing.SourceMedium.Should().Be(TraversalMedium.Gas);
        landing.SourcePosition.Should().Be(position);
        landing.DestinationPosition.Should().Be(new Vector2d((Fixed64)3, -Fixed64.FromFraction(1, 8)));
        guide.CompletePendingTransition(takeoff).Should().Be(NavigationGuideStatus.Stale);
        guide.CurrentMedium.Should().Be(TraversalMedium.Gas);
        guide.CompletePendingTransition(landing).Should().Be(NavigationGuideStatus.Success);
        guide.CurrentMedium.Should().Be(TraversalMedium.Solid);
        guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
        guide.TryGetCurrentStep(out owner, out position).Should().Be(NavigationGuideStatus.Success);
        owner.Should().Be(Cell(4));
        position.Should().Be(new Vector2d((Fixed64)4, -Fixed64.FromFraction(1, 8)));
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void SwimAcrossASeamUsesUnsupportedCellCentersForRegionalArrival(PathAlgorithm algorithm)
    {
        using var context = Scene(out _);
        var water = new NavigationCell(TraversalMedia.Liquid, TraversalCapability.Swim, default,
            Fixed64.Half, Fixed64.One, Fixed64.Two);
        Publish(context, SideView("side", Grid).AddCell(Cell(4).Index, water).Build());
        var adjacent = new GridConfiguration(new Vector3d(5, 0, 0), new Vector3d(6, 1, 0));
        context.World.TryAddGrid(adjacent, out _).Should().BeTrue();
        var first = new NavigationCellAddress("neighbor", new VoxelIndex(0, 1, 0));
        var target = new NavigationCellAddress("neighbor", new VoxelIndex(1, 1, 0));
        Publish(context, SideView("neighbor", adjacent).AddCell(first.Index, water).Build(), 3);
        var profile = new NavigationAgentProfile2D(NavigationMode2D.SideView, Fixed64.Quarter, Fixed64.Half,
            default, default, Fixed64.One, TraversalMedia.Liquid, TraversalCapability.Swim);
        Request(Fixed64.Zero, out _).Should().Be(NavigationGuideStatus.InvalidEnd);
        Request(Fixed64.One, out var acquired).Should().Be(NavigationGuideStatus.Success);
        using var guide = acquired;
        guide.TotalCost.Should().Be(Fixed64.One + Fixed64.Half);
        guide.CurrentMedium.Should().Be(TraversalMedium.Liquid);
        guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
        guide.TryGetCurrentStep(out var end, out var center).Should().Be(NavigationGuideStatus.Success);
        end.Should().Be(first);
        center.Should().Be(new Vector2d(5, 0));

        NavigationGuideStatus Request(Fixed64 radius, out NavigationSideViewGuideLease result) =>
            context.Guides.RequestSideViewGuide(Cell(4), target, profile, Policy.Key, TraversalMedium.Liquid,
                TraversalMedium.Liquid, algorithm, GuideBudget(candidates: 32), out result, arrivalRadius: radius);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void FlightRequiresUnobstructedCapsuleClearanceBetweenClearEndpoints(PathAlgorithm algorithm)
    {
        using var context = Scene(out var gridId);
        var builder = SideView("side", Grid).AddCell(Cell(0).Index, FlightSpace).AddCell(Cell(1).Index, FlightSpace);
        // This short surface misses both endpoints and intersects only the sweep of the upper cap.
        var height = Fixed64.FromFraction(3, 8);
        builder.AddPlanarSupport(Cell(0).Index, new(Fixed64.FromFraction(7, 16), height), new(Fixed64.Half, height));
        Publish(context, builder.Build());

        Request(Fixed64.Half, GuideBudget(), out _).Should().Be(NavigationGuideStatus.NoPath);
        Request(Fixed64.Zero, GuideBudget(covered: 0), out _).Should().Be(NavigationGuideStatus.BudgetExceeded);
        Request(Fixed64.Zero, GuideBudget(edges: 0), out _).Should().Be(NavigationGuideStatus.BudgetExceeded);
        Request(Fixed64.Zero, GuideBudget(), out var acquired).Should().Be(NavigationGuideStatus.Success);
        using var guide = acquired;
        guide.StepCount.Should().Be(2);
        guide.TotalCost.Should().Be(Fixed64.One);

        // The short capsule's clear edge cannot authorize a taller one.
        Request(Fixed64.Half, GuideBudget(), out _).Should().Be(NavigationGuideStatus.NoPath);

        var grid = TestRequire.Grid(context, gridId);
        grid.TryGetVoxel(Cell(1).Index, out var destination).Should().BeTrue();
        grid.TryAddObstacle(TestRequire.NotNull(destination), context.World.AllocateObstacleToken()).Should().BeTrue();
        Advance(context);
        guide.Status.Should().Be(NavigationGuideStatus.Stale);
        guide.CurrentMedium.Should().Be(TraversalMedium.Unknown);
        Request(Fixed64.Zero, GuideBudget(), out _).Should().Be(NavigationGuideStatus.InvalidEnd);

        NavigationGuideStatus Request(Fixed64 axis, NavigationWorkBudget budget, out NavigationSideViewGuideLease result) =>
            context.Guides.RequestSideViewGuide(Cell(0), Cell(1), FlightProfile(axis), Policy.Key, TraversalMedium.Gas,
                TraversalMedium.Gas, algorithm, budget, out result);
    }

    [Theory]
    [InlineData(TraversalMedia.Liquid, TraversalCapability.None, 1)]
    [InlineData(TraversalMedia.Gas, TraversalCapability.Swim, 1)]
    [InlineData(TraversalMedia.Gas, TraversalCapability.None, 0)]
    public void FlightRequiresMediumCapabilityAndClearanceInEveryTouchedCell(TraversalMedia media,
        TraversalCapability required, int clearance)
    {
        using var context = Scene(out _);
        var ceiling = new NavigationCell(media, required, default, Fixed64.Zero, (Fixed64)clearance, Fixed64.Two);
        Publish(context, SideView("side", Grid).AddCell(Cell(0).Index, FlightSpace)
            .AddCell(Cell(0, 0).Index, FlightSpace).AddCell(Cell(0, 2).Index, ceiling).Build());

        Request(Fixed64.Half + Fixed64.FromRaw(2), out _).Should().Be(NavigationGuideStatus.InvalidStart);
        Request(Fixed64.Half, out var acquired).Should().Be(NavigationGuideStatus.Success);
        using var guide = acquired;
        guide.StepCount.Should().Be(1);
        guide.CurrentMedium.Should().Be(TraversalMedium.Gas);

        NavigationGuideStatus Request(Fixed64 axis, out NavigationSideViewGuideLease result) =>
            context.Guides.RequestSideViewGuide(Cell(0), Cell(0), FlightProfile(axis), Policy.Key, TraversalMedium.Gas,
                TraversalMedium.Gas, PathAlgorithm.AStar, GuideBudget(), out result);
    }

    [Fact]
    public void SideViewAdmissionRequiresTheCorrectModeAndPermissionForBothEndpoints()
    {
        using var context = Scene(out _);
        var topDown = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);
        Reject(topDown, TraversalMedium.Solid, TraversalMedium.Solid);
        Reject(Profile(), TraversalMedium.Gas, TraversalMedium.Solid);
        Reject(Profile(), TraversalMedium.Solid, TraversalMedium.Gas);
        context.Guides.RequestSideViewGuide(Cell(0), Cell(1), Profile(), Policy.Key, TraversalMedium.Solid,
            TraversalMedium.Solid, (PathAlgorithm)255, GuideBudget(), out _).Should().Be(NavigationGuideStatus.Unsupported);

        void Reject(NavigationAgentProfile2D profile, TraversalMedium from, TraversalMedium to)
        {
            context.Guides.RequestSideViewGuide(Cell(0), Cell(1), profile, Policy.Key, from, to,
                PathAlgorithm.AStar, GuideBudget(), out _).Should().Be(NavigationGuideStatus.InvalidProfile);
            context.Guides.ScheduleSideViewGuide(Cell(0), Cell(1), profile, Policy.Key, from, to,
                PathAlgorithm.FlowField, GuideBudget(), out var request).Should().Be(NavigationGuideStatus.InvalidProfile);
            request.Should().BeNull();
        }
    }

    private static NavigationAgentProfile2D FlightProfile(Fixed64 axis) =>
        new(NavigationMode2D.SideView, Fixed64.Quarter, axis, default, default, Fixed64.Half,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Fly);
}
