using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Trailblazer.Tests.Navigation.Steering;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationDirectRayTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void MotionAcrossAnOpenCorner_ShouldNotDependOnWhichFaceComesFirst(int rawOffset)
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(23, 0, 23) / 16;
        var end = scene.Start + new Vector3d(25, 0, 25) / 16;
        end.Z += Fixed64.FromRaw(rawOffset);
        var query = CornerQuery(start, end, Fixed64.Quarter);

        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.Success);
    }

    [Fact]
    public void CornerMotion_ShouldRequireTheLastPrismCheckEvenAfterASuccessfulSweep()
    {
        using var scene = new Scene();
        var query = CornerQuery(scene.Start + new Vector3d(1, 0, 1),
            scene.Start + new Vector3d(2, 0, 2), Fixed64.Quarter);
        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.Success);
        int checks = scene.Context.Pathing.ImmediateRayWorkspace.WorkMeter.GuidePrismChecks;
        checks.Should().BePositive();

        CheckCornerMotion(scene, query, checks - 1).Should().Be(NavigationGuideStatus.BudgetExceeded);
        CheckCornerMotion(scene, query, checks).Should().Be(NavigationGuideStatus.Success);
    }

    [Theory]
    [InlineData(false, 1, 1, 2, 2)]
    [InlineData(true, 1, 1, 2, 2)]
    [InlineData(false, 6, 1, 1, 6)]
    [InlineData(false, 1, 6, 6, 1)]
    [InlineData(false, 6, 6, 1, 1)]
    public void OneRay_ShouldSimplifyThroughOpenCornersAndKeepTheGraphCost(
        bool point, int x, int z, int endX, int endZ)
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(x, 0, z);
        var end = scene.Start + new Vector3d(endX, 0, endZ);
        var query = CornerQuery(start, end, point ? Fixed64.Zero : Fixed64.Quarter);

        scene.Context.Guides.RequestGuide(query, out var result).Should().Be(NavigationGuideStatus.Success);
        using var guide = result!.Value;
        guide.StepCount.Should().Be(2);
        guide.TotalCost.Should().Be((end.X - start.X).Abs() + (end.Z - start.Z).Abs());
        guide.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
        guide.TryGetCurrentStep(out var step).Should().Be(NavigationGuideStatus.Success);
        step.Position.Should().Be(end);
    }

    [Fact]
    public void Steering_ShouldOfferAndCertifyAStepAcrossAnOpenCorner()
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(1, 0, 1);
        var end = scene.Start + new Vector3d(2, 0, 2);
        var query = CornerQuery(start, end, Fixed64.Quarter);
        var actor = new MockSteerAgent(start) { NavigationProfile = query.Agent };
        var steering = new NavSteering(scene.Context);
        try
        {
            steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
            scene.Context.Simulate();
            steering.Simulate(actor, out _);
            steering.HasLineOfSightPath.Should().BeTrue();
            steering.SuggestDisplacement(Fixed64.Two).Should().Be(end - start);
            scene.Context.LateSimulate();
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(1, false)] // Physical obstacle
    [InlineData(2, false)] // Missing capability
    [InlineData(3, false)] // Missing sparse voxel
    [InlineData(4, false)] // Wrong traversal medium
    [InlineData(1, true)]
    [InlineData(3, true)]
    public void OpenRouteAroundACorner_ShouldNotAuthorizeCuttingThroughItsBlockedSide(int wallKind, bool point)
    {
        using var scene = new Scene(sparse: wallKind == 3, wallKind: wallKind, wallX: 2);
        // The wall ends at (2,10). The other side cell at (1,11) is open.
        var start = scene.Start + new Vector3d(1, 0, 10);
        var end = scene.Start + new Vector3d(2, 0, 11);
        var query = CornerQuery(start, end, point ? Fixed64.Zero : Fixed64.Quarter);

        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.LocalRecoveryRequired);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Blocked);
        scene.Context.Guides.RequestGuide(query, out var result).Should().Be(NavigationGuideStatus.Success);
        using var guide = result!.Value;
        guide.StepCount.Should().BeGreaterThan(2);
    }

    [Fact]
    public void DirectCorner_ShouldNotOpenAdditionalFacesAtTheDestination()
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(1, 0, 1);
        // The corner at (1.5,1.5) is clear. The end still needs two new faces at (2.5,2.5).
        var end = scene.Start + new Vector3d(19, 0, 19) / 8;
        var query = CornerQuery(start, end, Fixed64.Quarter);
        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.Success);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Blocked);
    }

    [Fact]
    public void RegisteringASparseHoleOverOneSide_ShouldInvalidateTheOpenCorner()
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(1, 0, 1);
        var end = scene.Start + new Vector3d(2, 0, 2);
        var query = CornerQuery(start, end, Fixed64.Quarter);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Success);

        var side = new Vector3d(1, 0, 2);
        var mask = new GridConfiguration(side, side, storageKind: GridStorageKind.Sparse);
        scene.Context.World.TryRegisterGrid(new GridRegistrationDefinition(mask, "mask", 7),
            System.Array.Empty<VoxelIndex>(), out _).Should().BeTrue();
        scene.Context.Simulate();
        for (int frame = 0; frame < 512 && scene.Graph.HasClosedStructuralScope; frame++)
            scene.Context.Simulate();
        scene.Graph.HasClosedStructuralScope.Should().BeFalse();

        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Blocked);
        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.LocalRecoveryRequired);
    }

    [Fact]
    public void DirectCorner_ShouldChargeTheDestinationOnlyOnEntry()
    {
        // The last paid cell is (2,10). Both side cells are free.
        using var scene = new Scene(wallKind: 5, wallX: 2);
        var free = scene.Start + new Vector3d(1, 0, 11);
        var paid = scene.Start + new Vector3d(2, 0, 10);
        var entering = CornerQuery(free, paid, Fixed64.Quarter);
        var leaving = CornerQuery(paid, free, Fixed64.Quarter);
        scene.Context.Guides.TryGetDirectHeading(entering, free, out _).Should().Be(NavigationRayStatus.Blocked);
        scene.Context.Guides.TryGetDirectHeading(leaving, paid, out _).Should().Be(NavigationRayStatus.Success);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void CornerShortcut_ShouldChargeOnlyTheSelectedSideCell(int wallX, bool paidFirst)
    {
        using var scene = new Scene(wallKind: 5, wallX: wallX);
        // The lower-X side cell wins the exact tie. Mirroring the trip changes
        // which side is paid, while both endpoints and the cheaper route stay free.
        var start = scene.Start + new Vector3d(3 - wallX, 0, 10);
        var end = scene.Start + new Vector3d(wallX, 0, 11);
        var query = CornerQuery(start, end, Fixed64.Quarter);

        scene.Context.Guides.TryGetDirectHeading(query, start, out _)
            .Should().Be(paidFirst ? NavigationRayStatus.Blocked : NavigationRayStatus.Success);
        scene.Context.Guides.RequestGuide(query, out var result).Should().Be(NavigationGuideStatus.Success);
        using var guide = result!.Value;
        guide.TotalCost.Should().Be(Fixed64.Two);
        guide.StepCount.Should().Be(paidFirst ? 5 : 2);
    }

    private static NavigationGuideStatus CheckCornerMotion(Scene scene, PathQuery query, int prismChecks = 320_000)
    {
        var meter = new GuideSampleWorkMeter(new GuideSampleWorkBudget(
            320_000, 320_000, 320_000, 320_000, prismChecks, 320_000, 320_000));
        return scene.Context.Guides.CheckMotion(query, query.Start.Position, query.End.Position, null, ref meter);
    }

    private static PathQuery CornerQuery(Vector3d start, Vector3d end, Fixed64 radius) => new(
        new NavigationEndpoint(start, "direct"), new NavigationEndpoint(end, "direct"),
        new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.One, default),
            default, default, TraversalMedia.Solid, TraversalCapability.None), Scene.Policy.Key,
        new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
        new NavigationWorkBudget(65536, 4096, 4096, 65536, 4096, 0, 0, 0, 256, 256, 1), allowTransitions: false);
}
