using FixedMathSharp;
using FixedMathSharp.Geometry;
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
    [InlineData(-2)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1, 5)]
    [InlineData(-1, 5, 0)]
    [InlineData(3, 1, 1)]
    [InlineData(100, 10)]
    public void DistinctCrossings_ShouldKeepTheShortIntermediateLeg(int raw, int span = 1, int? radiusRaw = null)
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(1, 0, 1);
        var end = start + new Vector3d(span, 0, span);
        end.Z += Fixed64.FromRaw(raw);
        foreach (var (from, to) in new[] { (start, end), (end, start) })
        {
            var query = CornerQuery(from, to, radiusRaw.HasValue ? Fixed64.FromRaw(radiusRaw.Value) : Fixed64.Quarter);
            scene.Context.Guides.TryGetDirectHeading(query, from, out _).Should().Be(NavigationRayStatus.Success);
            CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.Success);
        }
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    public void DistinctCrossings_ShouldChargeTheActualSideEvenWhenTimesCoincide(int raw, bool paid)
    {
        using var scene = new Scene(wallKind: 5, wallX: 2);
        var start = scene.Start + new Vector3d(1, 0, 10);
        var end = scene.Start + new Vector3d(2, 0, 11);
        end.Z += Fixed64.FromRaw(raw);
        // X first enters the paid cell (2,10). Z first only overlaps it with the shoulder.
        foreach (var (from, to) in new[] { (start, end), (end, start) })
        {
            var query = CornerQuery(from, to, Fixed64.Quarter);
            scene.Context.Guides.TryGetDirectHeading(query, from, out _)
                .Should().Be(paid ? NavigationRayStatus.Blocked : NavigationRayStatus.Success);
            // The A* guide uses cell anchors. Inspect this off-center ray's own cost.
            var ray = new NavigationRayWork(new NavigationRayWorkspace(1, 32, 32, 256, 256));
            ray.Begin(new NavigationRayRequest(scene.Context.World, scene.Context.Pathing.NavigationGraphStore,
                scene.Graph, query.Agent, Scene.Policy, TraversalMedium.Solid, from, to, NavigationRayEndpointAllowance.None));
            ray.Advance(new NavigationWorkMeter(query.Budget)).Should().Be(NavigationRayStatus.Success);
            ray.Result.TraversalCost.Should().Be((Fixed64)(paid ? 3 : 2));
        }
    }

    [Fact]
    public void DistinctCrossings_ShouldStillRequireTheOverlappedShoulder()
    {
        using var scene = new Scene(wallKind: 1, wallX: 2);
        var start = scene.Start + new Vector3d(1, 0, 10);
        var end = scene.Start + new Vector3d(2, 0, 11);
        end.Z += Fixed64.FromRaw(1);
        var point = CornerQuery(start, end, Fixed64.Zero);
        var walker = CornerQuery(start, end, Fixed64.Quarter);
        scene.Context.Guides.TryGetDirectHeading(point, start, out _).Should().Be(NavigationRayStatus.Success);
        scene.Context.Guides.TryGetDirectHeading(walker, start, out _).Should().Be(NavigationRayStatus.Blocked);
        CheckCornerMotion(scene, walker).Should().Be(NavigationGuideStatus.LocalRecoveryRequired);
    }

    [Fact]
    public void OrdinaryCrossings_ShouldKeepAnExactlyTangentRayOnItsLine()
    {
        using var scene = new Scene(unauthored: new VoxelIndex(2, 0, 1));
        // Translate along the 4:3 line tangent to (1½, 1½). Snapping just
        // the crossing axis to a face would bend the ray into the missing cell.
        var start = scene.Start + new Vector3d(8, 0, 23) / 32;
        start.X -= Fixed64.FromRaw(4);
        start.Z -= Fixed64.FromRaw(3);
        var end = start + new Vector3d(8, 0, 6);
        var query = CornerQuery(start, end, Fixed64.One / 8);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Success);
        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.Success);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(1, true, 3)]
    [InlineData(1, false, 1)]
    [InlineData(1, true, null, 4)]
    [InlineData(2, false, null, 4)]
    public void DistinctCrossings_ShouldMeasureClearanceOnTheOriginalRay(
        int radiusRaw, bool clear, int? maskX = null, int width = 1)
    {
        using var scene = new Scene(wallKind: 1, wallX: 2, cellWidth: (Fixed64)width);
        if (maskX.HasValue)
            RegisterMask(scene, new Vector3d(maskX.Value, 0, 11));
        var start = scene.Start + new Vector3d(3 * width - 1, 0, 20) / 2;
        var end = start + new Vector3d(1, 0, 1);
        end.Z += Fixed64.FromRaw(3);
        // The line passes just over one raw unit from the blocked vertex.
        // The chord between rounded contacts passes less than one unit away.
        foreach (var (from, to) in new[] { (start, end), (end, start) })
        {
            var query = CornerQuery(from, to, Fixed64.FromRaw(radiusRaw));
            scene.Context.Guides.TryGetDirectHeading(query, from, out _)
                .Should().Be(clear ? NavigationRayStatus.Success : NavigationRayStatus.Blocked);
            CheckCornerMotion(scene, query).Should().Be(clear
                ? NavigationGuideStatus.Success : NavigationGuideStatus.LocalRecoveryRequired);
        }
    }

    [Fact]
    public void RectangularContact_ShouldStayOnTheFaceWhenTheSpanExceedsFixed64()
    {
        var start = new Vector2d(-1_200_000_000, -1_200_000_000);
        var end = new Vector2d(1_200_000_000, 1_200_000_000);
        var face = new FixedSegment2d(new Vector2d(0, -1), new Vector2d(0, 1));
        NavigationRayWork.RectangularContact(start, end, face).Should().Be(Vector2d.Zero);
    }

    [Fact]
    public void WideMotionOnNarrowCells_ShouldCheckTheActualSweep()
    {
        using var scene = new Scene(wallKind: 1, wallX: 6, cellWidth: Fixed64.Quarter);
        // The body is wider than one column. Placing it at the vertex would
        // hit (6,10), even though the actual sweep stays clear.
        var start = scene.Start + new Vector3d(71, 0, 691) / 64;
        var end = scene.Start + new Vector3d(73, 0, 690) / 64;
        var query = CornerQuery(start, end, Fixed64.FromFraction(5, 16));
        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.Success);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void PassingAlongAFace_ShouldCheckBothEndsOfTheOpening(int wallKind, bool clear)
    {
        using var scene = new Scene(wallKind: wallKind, wallX: 2, maxZ: 13);
        var start = scene.Start + new Vector3d(1, 0, 9);
        var end = scene.Start + new Vector3d(2, 0, 13);
        // The center crosses X = 1½ at Z = 11. The body reaches both ends
        // of that face, including the corner of (2,10) behind the crossing.
        foreach (var (from, to) in new[] { (start, end), (end, start) })
        {
            var query = CornerQuery(from, to, Fixed64.Quarter);
            scene.Context.Guides.TryGetDirectHeading(query, from, out _)
                .Should().Be(clear ? NavigationRayStatus.Success : NavigationRayStatus.Blocked);
        }
    }

    [Fact]
    public void ExactCorner_ShouldChargeBothSideCellsEvenWhenTheyShareTheSameVertex()
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(1, 0, 1);
        var end = scene.Start + new Vector3d(2, 0, 2);
        var query = CornerQuery(start, end, Fixed64.Quarter);
        var ray = new NavigationRayWork(new NavigationRayWorkspace(1, 32, 32, 256, 256));
        // Both singleton intervals enter with the diagonal. Even a partial
        // shoulder budget must stop at the same lookup on either approach.
        foreach (var (from, to) in new[] { (start, end), (end, start) })
        {
            for (int probes = 11; probes <= 20; probes++)
            {
                var meter = new NavigationWorkMeter(new NavigationWorkBudget(
                    probes, 16, 16, 12, 0, 0, 0, 0, 4, 256, 1));
                ray.Begin(new NavigationRayRequest(scene.Context.World, scene.Context.Pathing.NavigationGraphStore,
                    scene.Graph, query.Agent, Scene.Policy, TraversalMedium.Solid, from, to, NavigationRayEndpointAllowance.DirectStart));
                ray.Advance(meter).Should().Be(probes == 20 ? NavigationRayStatus.Success : NavigationRayStatus.BudgetExceeded);
                meter.LookupProbes.Should().Be(probes);
            }
            ray.Result.TraversalCost.Should().Be(Fixed64.Two);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedOpening_ShouldRequireTheFullLookupBudgetBeforeOfferingAHeading(bool shortLeg)
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(1, 0, 1);
        var end = scene.Start + new Vector3d(shortLeg ? 2 : 3, 0, 2);
        if (shortLeg)
            end.Z += Fixed64.FromRaw(1);
        var guides = scene.Context.Guides;
        guides.TryGetDirectHeading(scene.Walker(start, end), start, out _).Should().Be(NavigationRayStatus.Success);
        int probes = scene.Context.Pathing.ImmediateRayWorkspace.WorkMeter.LookupProbes;
        guides.TryGetDirectHeading(scene.Walker(start, end, probes - 1), start, out var heading)
            .Should().Be(NavigationRayStatus.BudgetExceeded);
        heading.Should().Be(Vector3d.Zero);
        guides.TryGetDirectHeading(scene.Walker(start, end, probes), start, out _).Should().Be(NavigationRayStatus.Success);
    }

    [Fact]
    public void NearCorner_ShouldRetainAnOrdinaryIncomingFaceAtTheGoal()
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(23, 0, 22) / 16;
        var end = scene.Start + new Vector3d(26, 0, 14) / 16;
        var query = CornerQuery(start, end, Fixed64.Quarter);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Success);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void PassingBesideACorner_ShouldCheckTheShoulderOutsideTheCenterTrace(int wallKind)
    {
        using var scene = new Scene(sparse: wallKind == 3, wallKind: wallKind, wallX: 2);
        var start = scene.Start + new Vector3d(8, 0, 81) / 8;
        var end = scene.Start + new Vector3d(2, 0, 11);
        // The center crosses (1,11). Only the wider body overlaps (2,10).
        foreach (var (from, to) in new[] { (start, end), (end, start) })
        {
            var wide = CornerQuery(from, to, Fixed64.Quarter);
            var narrow = CornerQuery(from, to, Fixed64.One / 32);
            scene.Context.Guides.TryGetDirectHeading(wide, from, out _).Should().Be(NavigationRayStatus.Blocked);
            scene.Context.Guides.TryGetDirectHeading(narrow, from, out _).Should().Be(NavigationRayStatus.Success);
        }
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(-1, false, true)]
    [InlineData(0, true, true)]
    [InlineData(1, true, true)]
    public void GrazingASideCell_ShouldRespectTheOriginalSegment(int offset, bool clear, bool unauthored = false)
    {
        using var scene = unauthored
            ? new Scene(unauthored: new VoxelIndex(2, 0, 10))
            : new Scene(wallKind: 1, wallX: 2);
        // The 3:4 slope puts the vertex (1½,10½) exactly ¼ from the unrounded line.
        var start = scene.Start + new Vector3d(3, 0, 41) / 4;
        start.Z += Fixed64.FromRaw(offset);
        var end = scene.Start + new Vector3d(116, 0, 707) / 64;
        foreach (var (from, to) in new[] { (start, end), (end, start) })
        {
            var query = CornerQuery(from, to, Fixed64.Quarter);
            scene.Context.Guides.TryGetDirectHeading(query, from, out _)
                .Should().Be(clear ? NavigationRayStatus.Success : NavigationRayStatus.Blocked);
            if (unauthored)
                scene.Context.Pathing.ImmediateRayWorkspace.WorkMeter.VolumeUnionChecks.Should().Be(0);
            CheckCornerMotion(scene, query).Should().Be(clear
                ? NavigationGuideStatus.Success : NavigationGuideStatus.LocalRecoveryRequired);
        }
    }

    [Theory]
    [InlineData(false, 1, false)]
    [InlineData(false, 2, true)]
    [InlineData(true, 2, false)]
    public void MissingShoulder_ShouldRequireALiveVoxelBeforeRejectingLocally(bool sparse, int probes, bool proven)
    {
        // The same navigation gap can be a present, unauthored floor or a physical hole.
        using var scene = new Scene(sparse, unauthored: new VoxelIndex(2, 0, 10));
        var foot = scene.Start + new Vector3d(5, 0, 40) / 4;
        var query = scene.Walker(foot, foot, probes);
        var meter = new NavigationWorkMeter(query.Budget);
        var workspace = new NavigationRayWorkspace(1, 32, 32, 256, 256);
        var evaluator = new NavigationVolumeAnchorEvaluator(scene.Context.World, scene.Graph, query.Agent, Scene.Policy, workspace);
        scene.Graph.TryGetNodeRef(0, new VoxelIndex(1, 0, 10), out var node).Should().BeTrue();

        var status = evaluator.CheckMappedLeg(node, node, foot, foot, meter, workspace.Dependencies);
        Assert.Equal(proven ? NavigationVolumeAnchorStatus.Unavailable : null, status);
        Assert.Equal(probes, meter.LookupProbes);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void UnauthoredDiagonal_ShouldAllowExactDiscTangency(int extraRaw, bool clear)
    {
        using var scene = new Scene(unauthored: new VoxelIndex(2, 0, 10));
        // The box reaches the missing diagonal. The disc touches its corner
        // at an offset of (3,4)/16 and overlaps one raw unit farther right.
        var foot = scene.Start + new Vector3d(21, 0, 148) / 16;
        foot.X += Fixed64.FromRaw(extraRaw);
        var query = CornerQuery(foot, foot, Fixed64.FromFraction(5, 16));
        var workspace = new NavigationRayWorkspace(1, 32, 32, 256, 256);
        var evaluator = new NavigationVolumeAnchorEvaluator(scene.Context.World, scene.Graph, query.Agent, Scene.Policy, workspace);
        scene.Graph.TryGetNodeRef(0, new VoxelIndex(1, 0, 9), out var node).Should().BeTrue();
        var meter = new NavigationWorkMeter(query.Budget);
        evaluator.CheckMappedLeg(node, node, foot, foot, meter, workspace.Dependencies).Should().Be(clear
            ? NavigationVolumeAnchorStatus.Success : NavigationVolumeAnchorStatus.Unavailable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingShoulder_ShouldLeaveGridBoundariesAndOtherRegistrationsToTheUnion(bool anotherGrid)
    {
        using var scene = new Scene(unauthored: new VoxelIndex(2, 0, 10));
        if (anotherGrid)
            scene.Context.World.TryAddGrid(new GridConfiguration(new Vector3d(20, 0, 0), new Vector3d(24, 1, 1)), out _)
                .Should().BeTrue();
        var start = scene.Start + new Vector3d(1, 0, 10);
        var end = scene.Start + new Vector3d(anotherGrid ? 5 : -1, 0, 40) / 4;
        var query = scene.Walker(start, end);
        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.LocalRecoveryRequired);
    }

    [Theory]
    [InlineData(3, 11, true)]
    [InlineData(2, 12, false)]
    public void NearCorner_ShouldChargeOnlyTheSideEnteredByTheCenter(int x, int z, bool paid)
    {
        using var scene = new Scene(wallKind: 5, wallX: 2, maxZ: 12);
        var start = scene.Start + new Vector3d(1, 0, 10);
        var end = scene.Start + new Vector3d(x, 0, z);
        var query = CornerQuery(start, end, Fixed64.Quarter);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _)
            .Should().Be(paid ? NavigationRayStatus.Blocked : NavigationRayStatus.Success);
        scene.Context.Guides.RequestGuide(query, out var result).Should().Be(NavigationGuideStatus.Success);
        using var guide = result!.Value;
        guide.TotalCost.Should().Be((Fixed64)3);
        guide.StepCount.Should().Be(paid ? 7 : 2);
    }

    [Theory]
    [InlineData(53, 95, 98, 51)]
    [InlineData(98, 51, 53, 95)]
    public void SeparateFaceCrossings_ShouldSimplifyAnOpenFloorAtTheDirectedCost(int x, int z, int endX, int endZ)
    {
        using var scene = new Scene(maxX: 99, maxZ: 99);
        var start = scene.Start + new Vector3d(x, 0, z);
        var end = scene.Start + new Vector3d(endX, 0, endZ);
        var raw = CornerQuery(start, end, Fixed64.Quarter);
        var query = new PathQuery(raw.Start, raw.End, raw.Agent, raw.AreaPolicy, raw.Traversal, raw.Algorithm,
            new NavigationWorkBudget(10_240_000, 16, 10_000, 320_000, 0, 0, 0, 0, 160_000, 320_000, 1),
            allowTransitions: false);

        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Success);
        scene.Context.Guides.RequestGuide(query, out var result).Should().Be(NavigationGuideStatus.Success);
        using var guide = result!.Value;
        guide.TotalCost.Should().Be((Fixed64)89);
        guide.StepCount.Should().Be(2);
    }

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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(0, 1)]
    public void Steering_ShouldOfferAndCertifyAStepAcrossAnOpenCorner(int startOffset, int raw = 0)
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(8 + startOffset, 0, 8) / 8;
        var end = scene.Start + new Vector3d(2, 0, 2);
        end.Z += Fixed64.FromRaw(raw);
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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DirectCorner_ShouldNotOpenAdditionalFacesAtTheDestination(int startOffset)
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(8 + startOffset, 0, 8) / 8;
        // The route past (1.5,1.5) is clear. The end still needs two new faces at (2.5,2.5).
        var end = scene.Start + new Vector3d(19, 0, 19) / 8;
        var query = CornerQuery(start, end, Fixed64.Quarter);
        CheckCornerMotion(scene, query).Should().Be(NavigationGuideStatus.Success);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Blocked);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(1, false)]
    public void SparseRegistration_ShouldBlockOnlyWhenItMasksTheOpening(int startOffset, bool masksOpening)
    {
        using var scene = new Scene();
        var start = scene.Start + new Vector3d(8 + startOffset, 0, 8) / 8;
        var end = scene.Start + new Vector3d(2, 0, 2);
        var query = CornerQuery(start, end, Fixed64.Quarter);
        scene.Context.Guides.TryGetDirectHeading(query, start, out _).Should().Be(NavigationRayStatus.Success);

        RegisterMask(scene, new Vector3d(1, 0, masksOpening ? 2 : 3));
        scene.Context.Guides.TryGetDirectHeading(query, start, out _)
            .Should().Be(masksOpening ? NavigationRayStatus.Blocked : NavigationRayStatus.Success);
        CheckCornerMotion(scene, query).Should().Be(masksOpening
            ? NavigationGuideStatus.LocalRecoveryRequired : NavigationGuideStatus.Success);
    }

    private static void RegisterMask(Scene scene, Vector3d side)
    {
        var mask = new GridConfiguration(side, side, layout: new GridLayout(GridStorageKind.Sparse));
        scene.Context.World.TryRegisterGrid(new GridRegistrationDefinition(mask, "mask", 7),
            System.Array.Empty<VoxelIndex>(), out _).Should().BeTrue();
        scene.Context.Simulate();
        for (int frame = 0; frame < 512 && scene.Graph.HasClosedStructuralScope; frame++)
            scene.Context.Simulate();
        scene.Graph.HasClosedStructuralScope.Should().BeFalse();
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
