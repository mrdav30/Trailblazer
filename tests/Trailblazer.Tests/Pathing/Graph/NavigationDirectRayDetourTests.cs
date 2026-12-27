using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationDirectRayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WallDetour_ShouldPreserveTheGateAndIndependentCursorsAcrossAcquisitionModes(bool sparse)
    {
        // The only opening is (6,11). A farthest-first scan spends four rays
        // on the wrong side of the wall before it can reach the bend.
        int wall = sparse ? 3 : 2; // Missing voxels or a capability the walker lacks.
        using var immediate = new Scene(sparse, wallKind: wall, wallX: 6, endZ: 5);
        var start = immediate.Start + new Vector3d(2, 0, 2);
        var walker = CornerQuery(start, immediate.End, Fixed64.Quarter);
        var query = new PathQuery(walker.Start, walker.End, walker.Agent, walker.AreaPolicy,
            walker.Traversal, PathAlgorithm.AStar,
            new NavigationWorkBudget(65536, 4096, 4096, 65536, 4096, 0, 0, 0, 256, 500, 4),
            allowTransitions: false);
        immediate.Context.Guides.RequestGuide(query, out var result).Should().Be(NavigationGuideStatus.Success);
        using var guide = TestRequire.NotNull(result);
        guide.StepCount.Should().Be(6);
        guide.TotalCost.Should().Be((Fixed64)23);

        // A fresh world prevents a cache hit on the immediate guide.
        using var scheduled = new Scene(sparse, wallKind: wall, wallX: 6, endZ: 5);
        var context = scheduled.Context;
        // A disconnected map must not change the selected route's geometry.
        var far = new Vector3d(100, 0, 100);
        var grid = new GridConfiguration(far, far);
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        grid.TryNormalize(out var binding).Should().BeTrue();
        var builder = new NavigationMapBuilder("distant", binding);
        builder.AddCell(default, NavigationAStarExitTestHarness.Cell);
        var operation = new NavigationMapCommitOperation(new PreparedNavigationMap(builder.Build(), 1),
            OverlayReplacementPolicy.Clear, 3, context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        GuidedPathTestScene.AdvanceUntilApplied(context, operation.Receipt);

        context.Guides.Schedule(query, out var first).Should().Be(NavigationGuideStatus.Pending);
        using var leader = TestRequire.NotNull(first);
        context.Guides.Schedule(query, out var second).Should().Be(NavigationGuideStatus.Pending);
        using var follower = TestRequire.NotNull(second);
        for (int frame = 0; frame < 256 &&
            (leader.Status == NavigationGuideStatus.Pending || follower.Status == NavigationGuideStatus.Pending); frame++)
        {
            if (leader.Status == NavigationGuideStatus.Pending)
                leader.TryTakeGuide(out _).Should().BeFalse();
            context.Simulate();
            context.LateSimulate();
        }

        leader.TryTakeGuide(out var primary).Should().BeTrue();
        using var a = TestRequire.NotNull(primary);
        follower.TryTakeGuide(out var secondary).Should().BeTrue();
        using var b = TestRequire.NotNull(secondary);
        a.StepCount.Should().Be(guide.StepCount);
        a.TotalCost.Should().Be(guide.TotalCost);
        for (int i = 0; i < guide.StepCount; i++)
        {
            guide.TryGetCurrentStep(out var expected).Should().Be(NavigationGuideStatus.Success);
            a.TryGetCurrentStep(out var actual).Should().Be(NavigationGuideStatus.Success);
            actual.Should().Be(expected);
            if (i == 3)
                actual.Position.Should().Be(scheduled.Start + new Vector3d(6, 0, 11));
            if (i + 1 == guide.StepCount)
                actual.Position.Should().Be(scheduled.End);
            guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
            a.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
        }
        b.CurrentStepIndex.Should().Be(0);
        b.TryGetCurrentStep(out var origin).Should().Be(NavigationGuideStatus.Success);
        origin.Position.Should().Be(start);

        scheduled.Grid.TryGetVoxel(new VoxelIndex(6, 0, 11), out var gate).Should().BeTrue();
        scheduled.Grid.TryAddObstacle(gate!, context.World.AllocateObstacleToken()).Should().BeTrue();
        context.Simulate();
        a.TryGetCurrentStep(out _).Should().Be(NavigationGuideStatus.Stale);
        b.TryGetCurrentStep(out _).Should().Be(NavigationGuideStatus.Stale);
    }
}
