using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.MovementGroups;

/// <summary>Shared aisle for placement, travel and restored station orders.</summary>
internal static class StationAisle
{
    internal static readonly NavigationAreaPolicyKey Ground = new("ground", 1);
    internal static readonly NavigationWorkBudget Budget = new(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);

    internal static readonly NavigationAgentProfile2D Walker = new(NavigationMode2D.TopDown, Fixed64.Half,
        default, default, default, default, TraversalMedia.Solid, default);

    internal static FormationMember Member(int x) => new("aisle", new Vector2d(x, 0), Walker, Ground);

    internal static NavigationCellAddress Cell(int x) => new("aisle", new VoxelIndex(x, 1, 0));

    internal static void PublishAisle(TrailblazerWorldContext world, int gap = -1, bool spatial = false)
    {
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(17, 1, 0));
        Assert.True(world.World.TryAddGrid(grid, out _));
        var map = new NavigationMapBuilder("aisle", grid);
        if (!spatial)
            map.SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        var floor = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.One);
        for (int x = 0; x <= 17; x++)
            if (x != gap)
                map.AddCell(Cell(x).Index, floor);
        Publish(world, map);
    }

    internal static void Publish(TrailblazerWorldContext world, NavigationMapBuilder map)
    {
        var policy = new NavigationAreaPolicy(Ground, [new NavigationAreaRule(true, Fixed64.Zero)]);
        Assert.True(world.Pathing.Admit(new NavigationAreaPolicyCommitOperation(policy, 1, 1)));
        var operation = new NavigationMapCommitOperation(new PreparedNavigationMap(map.Build(), 1),
            OverlayReplacementPolicy.Clear, 2, 1);
        Assert.True(world.Pathing.Admit(operation));
        world.Simulate();
        world.LateSimulate();
        Assert.Equal(NavigationOperationStatus.Applied, operation.Receipt.Status);
    }

    internal sealed class Worker : Navigator2D
    {
        public Worker(TrailblazerWorldContext world, int index, NavigationAcquisitionMode mode)
            : base(world, "aisle", new Guid(index + 1, 0, 0, new byte[8]),
                new NavigationPose2D(new Vector2d(9 - index, 0), default), Fixed64.Half,
                default, TraversalMedium.Solid, modules: NavigatorModules.Steering)
        {
            ConfigureAcquisitionMode(mode);
        }

        public NavigationPose2D Target;
        protected override void SubmitMotionTarget(in NavigationMotionRequest2D request) => Target = request.Target;
        protected override NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request) =>
            new(Target, NavigationSupportStatus.NotApplicable);
    }
}
