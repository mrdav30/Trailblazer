using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Fact]
    public void ContinuedFieldRetainsTheSelectedTransition()
    {
        using var context = CreateCorridor(true, 100000, out var line);
        var acrossGap = FromCell(line, -121);
        using var first = Schedule(context, FromCell(line, -125));
        using var last = Schedule(context, acrossGap);
        Complete(context, last);
        Assert.True(last.TryTakeFlowField(out var result));
        using var guide = result!.Value;
        Assert.Equal((Fixed64)8, guide.OriginIntegrationCost);
        Assert.Equal(7, Diagnostics(context, line.Algorithm).ExpandedNodes);

        var budget = context.Settings.GuideSampleBudget;
        Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(acrossGap.Start.Position, budget, out var action));
        Assert.True(action.HasTransition);
        Assert.Equal("gap", action.Transition.Id);
        Assert.Equal(acrossGap.Start.Position, action.Transition.SourcePosition);
        Assert.Equal(FromCell(line, -123).Start.Position, action.Transition.DestinationPosition);
        Assert.Equal(NavigationGuideStatus.Success, guide.CompletePendingTransition(action.Transition));
        Assert.Equal(NavigationGuideStatus.Stale, guide.CompletePendingTransition(action.Transition));
        Assert.Equal(NavigationGuideStatus.Success, guide.TrySample(action.Transition.DestinationPosition, budget, out var next));
        Assert.False(next.HasTransition);
        Assert.Equal(-Vector3d.Right, next.Heading);
    }

    [Theory]
    [InlineData(TraversalMedium.Gas, TraversalMedia.Gas, TraversalCapability.Fly)]
    [InlineData(TraversalMedium.Liquid, TraversalMedia.Liquid, TraversalCapability.Swim)]
    public void ContinuedVolumeFieldsObserveRawWorldChanges(
        TraversalMedium medium, TraversalMedia media, TraversalCapability capability)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(2, 0, 0));
        Assert.True(context.World.TryAddGrid(configuration, out _));
        Assert.True(configuration.TryNormalize(out var binding));
        var builder = new NavigationMapBuilder("volume", binding);
        for (int x = 0; x <= 2; x++)
            builder.AddCell(new VoxelIndex(x, 0, 0), GuidedPathTestScene.Cell(media));
        var key = new NavigationAreaPolicyKey("volume", 1);
        GuidedPathTestScene.PublishMapAndPolicy(context, builder.Build(), 1, OverlayReplacementPolicy.Clear, 1,
            new NavigationAreaPolicy(key, new[] { new NavigationAreaRule(true, Fixed64.Zero) }), 2);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, media, capability);
        NavigationEndpoint At(int x) => new(GuidedPathTestScene.Anchor(binding, new VoxelIndex(x, 0, 0)), "volume");
        PathQuery From(int x) => new(At(x), At(0), profile, key, new TraversalIntent(medium, media),
            PathAlgorithm.FlowField, new NavigationWorkBudget(65536, 16, 3, 4096, 4096, 0, 0, 0, 65536, 65536, 0), false);
        using var first = Schedule(context, From(1));
        using var last = Schedule(context, From(2));
        Complete(context, last);
        Assert.True(first.TryTakeFlowField(out var early));
        using var near = early!.Value;
        Assert.True(last.TryTakeFlowField(out var promoted));
        using var far = promoted!.Value;
        Assert.Equal(3, Diagnostics(context, PathAlgorithm.FlowField).ExpandedNodes);
        Assert.Equal(Fixed64.One, near.OriginIntegrationCost);
        Assert.Equal((Fixed64)2, far.OriginIntegrationCost);
        Assert.Equal(NavigationGuideStatus.Success,
            far.TrySample(At(2).Position, context.Settings.GuideSampleBudget, out var step));
        Assert.Equal(medium, step.Medium);
        Assert.Equal(-Vector3d.Right, step.Heading);

        var grid = context.World.ActiveGrids[0];
        Assert.True(grid.TryGetVoxel(new VoxelIndex(1, 0, 0), out var cell));
        Assert.True(grid.TryAddObstacle(cell!, context.World.AllocateObstacleToken()));
        Assert.Equal(NavigationGuideStatus.Stale, near.Status);
        Assert.Equal(NavigationGuideStatus.Stale, far.Status);
    }
}
