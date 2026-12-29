using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Trailblazer.Tests.Navigation.Steering;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

[Collection("PathingCollection")]
public sealed class NavigationExplicitVolumeTests
{
    private const string Map = "bend";
    private static readonly NavigationAreaPolicyKey Policy = new(Map, 1);
    private static readonly Vector3d Start = new(Fixed64.Two, -Fixed64.Quarter, Fixed64.Two);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AdjacentFlightSurvivesAnUnusableDiagonal(bool includeBend, bool ranged)
    {
        using var context = Create(TraversalMedium.Gas, includeBend);
        var query = Query(TraversalMedium.Gas, PathAlgorithm.AStar, 2, ranged);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(query, out var result));
        using var guide = result!.Value;
        Assert.Equal(Fixed64.One, guide.TotalCost);
    }

    [Fact]
    public void ScheduledFlightAdoptsTheGuideWithoutAWorldChange()
    {
        using var context = Create(TraversalMedium.Gas);
        var query = Query(TraversalMedium.Gas, PathAlgorithm.AStar, 2, ranged: true);
        var body = new MockSteerAgent(new Vector3d(2, 0, 2)) { NavigationProfile = query.Agent };
        var steering = new NavSteering(context);
        try
        {
            steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
            steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Gas);
            Vector3d heading = Vector3d.Zero;
            for (int frame = 0; frame < 128 && heading == Vector3d.Zero; frame++)
            {
                context.Simulate();
                heading = steering.Simulate(body, out _);
                context.LateSimulate();
            }
            Assert.Equal(NavigationGuideStatus.Success, steering.LastAcquisitionStatus);
            Assert.True(steering.HasNavigationGuidance);
            Assert.Equal(Vector3d.Right, heading);
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(TraversalMedium.Gas)]
    [InlineData(TraversalMedium.Liquid)]
    public void OnlyDiagonalCellsLeaveNoRoute(TraversalMedium medium)
    {
        using var context = Create(medium, includeNeighbor: false);
        var aStar = Query(medium, PathAlgorithm.AStar, 3);
        var flow = Query(medium, PathAlgorithm.FlowField, 3);
        Assert.Equal(NavigationGuideStatus.NoPath, context.Guides.RequestGuide(aStar, out _));
        Assert.Equal(NavigationGuideStatus.NoPath, context.Guides.RequestFlowField(flow, out _));
    }

    [Theory]
    [InlineData(TraversalMedium.Gas)]
    [InlineData(TraversalMedium.Liquid)]
    public void AuthoringTheMissingCornerInvalidatesTheDetour(TraversalMedium medium)
    {
        using var context = Create(medium);
        var aStar = Query(medium, PathAlgorithm.AStar, 3);
        var flow = Query(medium, PathAlgorithm.FlowField, 3);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(aStar, out var result));
        using var guide = result!.Value;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(flow, out var field));
        using var lease = field!.Value;
        Assert.Equal(Fixed64.Two, guide.TotalCost);
        Assert.Equal(Fixed64.Two, lease.OriginIntegrationCost);

        // Check the gap independently of the leases' other pages. All four voxels already exist.
        using var before = context.Pathing.TryAcquireNavigationGraph()!;
        var gap = new GraphPageDependencyAddress(Map, GraphPageDependencyAddress.UnslottedCoveragePage);
        Assert.True(before.Graph.TryGetDependencyStamp(Policy, [], [gap], out var proof));
        var cell = GuidedPathTestScene.Cell(NavigationCell.ToMedia(medium));
        var delta = new NavigationMapOverlayDelta(Map, cells:
            [NavigationCellOverlayOperation.Set(new VoxelIndex(3, 1, 4), cell)]);
        var operation = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
            new NavigationOverlayTransaction([delta])), 3, context.FrameCount + 1);
        Assert.True(context.Pathing.Admit(operation));
        GuidedPathTestScene.AdvanceUntilApplied(context, operation.Receipt);
        using var after = context.Pathing.TryAcquireNavigationGraph()!;
        Assert.True(context.Pathing.GetNavigationGraphDiagnostics().Maps[0].IsMaterialized);
        Assert.False(after.Graph.IsDependencyCurrent(proof));
        Assert.Equal(NavigationGuideStatus.Stale, guide.Status);
        Assert.Equal(NavigationGuideStatus.Stale, lease.Status);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(aStar, out var updated));
        using var shorter = updated!.Value;
        // Immediate Flow reports the invalidated cached field once when it evicts it.
        Assert.Equal(NavigationGuideStatus.Stale, context.Guides.RequestFlowField(flow, out _));
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(flow, out var updatedField));
        using var shorterField = updatedField!.Value;
        var diagonal = new Vector3d(1, 0, 1).Magnitude;
        Assert.Equal(diagonal, shorter.TotalCost);
        Assert.Equal(diagonal, shorterField.OriginIntegrationCost);
    }

    private static TrailblazerWorldContext Create(TraversalMedium medium, bool includeBend = true,
        bool includeNeighbor = true)
    {
        var context = PathTestFactory.CreateContextWithGrid(new Vector3d(-1, -1, -1), new Vector3d(14, 3, 14));
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        var cell = GuidedPathTestScene.Cell(NavigationCell.ToMedia(medium));
        var map = new NavigationMapBuilder(Map, grid!.Configuration).AddCell(new VoxelIndex(3, 1, 3), cell);
        if (includeNeighbor)
            map.AddCell(new VoxelIndex(4, 1, 3), cell);
        if (includeBend)
            map.AddCell(new VoxelIndex(4, 1, 4), cell);
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1,
            new NavigationAreaPolicy(Policy, [new NavigationAreaRule(true, Fixed64.Zero)]), 2);
        context.LateSimulate();
        return context;
    }

    private static PathQuery Query(TraversalMedium medium, PathAlgorithm algorithm, int endZ, bool ranged = false)
    {
        var media = NavigationCell.ToMedia(medium);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Quarter),
            Fixed64.Zero, Fixed64.Zero, media,
            medium == TraversalMedium.Gas ? TraversalCapability.Fly : TraversalCapability.Swim);
        return new PathQuery(new NavigationEndpoint(Start, Map),
            new NavigationEndpoint(new Vector3d((Fixed64)3, -Fixed64.Quarter, (Fixed64)endZ), Map), profile, Policy,
            new TraversalIntent(medium, media), algorithm,
            new NavigationWorkBudget(65536, 256, 256, 4096, 4096, 0, 0, 0, 1024, 4096, 0), false,
            arrivalRadius: ranged ? Fixed64.Eighth : null);
    }
}
