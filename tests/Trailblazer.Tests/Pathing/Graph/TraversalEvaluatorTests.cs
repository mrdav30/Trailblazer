using System;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

[Collection("PathingCollection")]
public sealed class TraversalEvaluatorTests
{
    private static readonly NavigationAreaPolicy DefaultPolicy = CreatePolicy(
        default(NavigationAreaRule));

    [Fact]
    public void NavigationDistanceMath_ShouldBoundFractionalDistanceExactly()
    {
        Vector3d start = Vector3d.Zero;
        var end = new Vector3d(Fixed64.One, Fixed64.One, Fixed64.Zero);

        NavigationDistanceMath.TryFloor(start, end, out Fixed64 floor).Should().BeTrue();
        NavigationDistanceMath.TryCeiling(start, end, out Fixed64 ceiling).Should().BeTrue();

        Vector3d floorScalar = new(floor, Fixed64.Zero, Fixed64.Zero);
        Vector3d ceilingScalar = new(ceiling, Fixed64.Zero, Fixed64.Zero);
        Vector3d.CompareDistanceSquared(start, end, Vector3d.Zero, floorScalar)
            .Should().BeGreaterThanOrEqualTo(0);
        Vector3d.CompareDistanceSquared(start, end, Vector3d.Zero, ceilingScalar)
            .Should().BeLessThanOrEqualTo(0);
        Fixed64.TrySubtract(ceiling, floor, out Fixed64 width).Should().BeTrue();
        width.Should().Be(Fixed64.MinIncrement);
    }

    [Fact]
    public void LevelDistance_ShouldPreserveRawOffsetsAndRoundOnlyNonAxialLegs()
    {
        Fixed64 unit = Fixed64.MinIncrement;
        Vector3d origin = new(-4, 3, -7);
        Vector3d alongX = new(origin.X + unit, origin.Y, origin.Z);
        Vector3d alongZ = new(origin.X, origin.Y, origin.Z - unit);
        NavigationDistanceMath.TryCeiling(origin, alongX, out var x).Should().BeTrue();
        NavigationDistanceMath.TryCeiling(origin, alongZ, out var z).Should().BeTrue();
        x.Should().Be(unit);
        z.Should().Be(unit);
        NavigationDistanceMath.TryCeiling(alongX, alongZ, out var diagonal).Should().BeTrue();
        diagonal.Should().Be(unit + unit);
        var limit = new Vector3d(Fixed64.Zero, Fixed64.Zero, Fixed64.MinValue);
        NavigationDistanceMath.TryCeiling(limit, Vector3d.Zero, out _).Should().BeFalse();
    }

    [Fact]
    public void NavigationDistanceMath_ShouldRejectUnrepresentableEndpointSeparation()
    {
        var start = new Vector3d(Fixed64.MinValue, Fixed64.Zero, Fixed64.Zero);
        var end = new Vector3d(Fixed64.MaxValue, Fixed64.Zero, Fixed64.Zero);

        NavigationDistanceMath.TryFloor(start, end, out _).Should().BeFalse();
        NavigationDistanceMath.TryCeiling(start, end, out _).Should().BeFalse();
    }

    [Fact]
    public void PortalCrossingRejectsUnrepresentableDistanceEvenWithZeroApproachAndDeparture()
    {
        var from = new Vector3d(Fixed64.MinValue, Fixed64.Zero, Fixed64.Zero);
        var to = new Vector3d(Fixed64.MaxValue, Fixed64.Zero, Fixed64.Zero);
        TraversalEvaluator.TryGetPortalTraversalCost(true, from, from, to, to,
            Fixed64.Zero, Fixed64.Zero, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void ExplicitConnectionCost_ShouldPreserveEveryCheckedStageAndExactSum(int stage)
    {
        Vector3d sourceFoot = Vector3d.Zero;
        Vector3d entry = Vector3d.Zero;
        Fixed64 corridorCost = Fixed64.Zero;
        Vector3d exit = Vector3d.Zero;
        Vector3d targetFoot = Vector3d.Zero;
        Fixed64 additionalCost = Fixed64.Zero;
        Fixed64 targetEnterCost = Fixed64.Zero;
        Fixed64 targetAreaEnterCost = Fixed64.Zero;
        var minimum = new Vector3d(Fixed64.MinValue, Fixed64.Zero, Fixed64.Zero);
        var maximum = new Vector3d(Fixed64.MaxValue, Fixed64.Zero, Fixed64.Zero);

        switch (stage)
        {
            case 0:
                sourceFoot = minimum;
                entry = maximum;
                break;
            case 1:
                exit = minimum;
                targetFoot = maximum;
                break;
            case 2:
                entry = Vector3d.Right;
                corridorCost = Fixed64.MaxValue;
                break;
            case 3:
                corridorCost = Fixed64.MaxValue;
                targetFoot = Vector3d.Right;
                break;
            case 4:
                corridorCost = Fixed64.MaxValue;
                additionalCost = Fixed64.One;
                break;
            case 5:
                corridorCost = Fixed64.MaxValue;
                targetEnterCost = Fixed64.One;
                break;
            case 6:
                corridorCost = Fixed64.MaxValue;
                targetAreaEnterCost = Fixed64.One;
                break;
            default:
                entry = Vector3d.Right;
                corridorCost = (Fixed64)2;
                targetFoot = Vector3d.Right;
                additionalCost = (Fixed64)3;
                targetEnterCost = (Fixed64)4;
                targetAreaEnterCost = (Fixed64)5;
                break;
        }

        TraversalEvaluator.TryGetExplicitConnectionCost(
                sourceFoot,
                entry,
                corridorCost,
                exit,
                targetFoot,
                additionalCost,
                targetEnterCost,
                targetAreaEnterCost,
                out Fixed64 total)
            .Should().Be(stage == 7);

        if (stage == 7)
            total.Should().Be((Fixed64)16);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void PortalTraversalCost_ShouldPreserveDistanceModeCheckedStagesAndExactSum(int stage)
    {
        bool useCeilingDistance = stage != 6;
        Vector3d sourceFoot = Vector3d.Zero;
        Vector3d sourcePortal = Vector3d.Zero;
        Vector3d targetPortal = Vector3d.Zero;
        Vector3d targetFoot = Vector3d.Zero;
        Fixed64 targetEnterCost = Fixed64.Zero;
        Fixed64 targetAreaEnterCost = Fixed64.Zero;
        var minimum = new Vector3d(Fixed64.MinValue, Fixed64.Zero, Fixed64.Zero);
        var maximum = new Vector3d(Fixed64.MaxValue, Fixed64.Zero, Fixed64.Zero);

        switch (stage)
        {
            case 0:
                sourceFoot = minimum;
                sourcePortal = maximum;
                break;
            case 1:
                targetPortal = minimum;
                targetFoot = maximum;
                break;
            case 2:
                Fixed64 halfOverflow = Fixed64.FromRaw((long.MaxValue / 2L) + 1L);
                sourcePortal = new Vector3d(halfOverflow, Fixed64.Zero, Fixed64.Zero);
                targetFoot = new Vector3d(halfOverflow, Fixed64.Zero, Fixed64.Zero);
                break;
            case 3:
                targetEnterCost = Fixed64.MaxValue;
                sourcePortal = Vector3d.Right;
                break;
            case 4:
                targetEnterCost = Fixed64.MaxValue;
                targetAreaEnterCost = Fixed64.One;
                break;
            default:
                sourcePortal = Vector3d.Right;
                targetFoot = Vector3d.Right;
                targetEnterCost = (Fixed64)2;
                targetAreaEnterCost = (Fixed64)3;
                break;
        }

        TraversalEvaluator.TryGetPortalTraversalCost(
                useCeilingDistance,
                sourceFoot,
                sourcePortal,
                targetPortal,
                targetFoot,
                targetEnterCost,
                targetAreaEnterCost,
                out Fixed64 total)
            .Should().Be(stage >= 5);

        if (stage >= 5)
            total.Should().Be((Fixed64)(useCeilingDistance ? 8 : 7));
    }

    [Fact]
    public void EvaluateEdge_ShouldUseExactTargetEnterCostsAndRemainDirectionAsymmetric()
    {
        NavigationCell west = Cell(enterCost: Fixed64.One);
        NavigationCell east = Cell(area: new NavigationAreaId(1), enterCost: (Fixed64)7);
        using TrailblazerWorldContext context = CreateContext(west, east);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef westNode = Resolve(lease.Graph, default);
        NavigationNodeRef eastNode = Resolve(lease.Graph, new VoxelIndex(1, 0, 0));
        NavigationGraphEdge westToEast = FindEdge(lease.Graph, westNode, eastNode);
        NavigationGraphEdge eastToWest = FindEdge(lease.Graph, eastNode, westNode);
        var policy = CreatePolicy(
            default,
            new NavigationAreaRule(isAllowed: true, additionalEnterCost: (Fixed64)3));
        var evaluator = new TraversalEvaluator(
            lease.Graph,
            Profile(maxStepUp: Fixed64.Zero, maxDropDown: Fixed64.Zero),
            policy,
            TraversalMedium.Solid);

        evaluator.EvaluateEdge(westNode, westToEast, out TraversalEdgeEvidence forward)
            .Should().Be(TraversalEvaluationStatus.Passable);
        evaluator.EvaluateEdge(eastNode, eastToWest, out TraversalEdgeEvidence reverse)
            .Should().Be(TraversalEvaluationStatus.Passable);

        // The anisotropic cells are two world units apart; native portal legs sum to two.
        forward.Cost.Should().Be((Fixed64)12);
        reverse.Cost.Should().Be((Fixed64)3);
        westToEast.NativePortal.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeExpansion_ShouldMatchPortalReplayAtClearanceAndCostLimits(bool alongX)
    {
        Fixed64 width = Fixed64.FromFraction(3, 2);
        Fixed64 length = Fixed64.FromFraction(9, 4);
        var grid = new GridConfiguration(new Vector3d(-12, -2, -18), Vector3d.Zero,
            topologyMetrics: GridTopologyMetrics.Rectangular(width, (Fixed64)2, length),
            layout: new GridLayout(GridStorageKind.Sparse));
        var a = new VoxelIndex(2, 0, 2);
        var b = alongX ? new VoxelIndex(3, 0, 2) : new VoxelIndex(2, 0, 3);
        var distance = alongX ? width : length;
        var toll = Fixed64.MaxValue - distance - Fixed64.MinIncrement;
        using var context = CreateContext(grid, a, b, Cell(enterCost: Fixed64.One),
            Cell(area: new NavigationAreaId(1), enterCost: toll), targetPhysicallyPresent: true);
        using var lease = context.Pathing.TryAcquireNavigationGraph()!;
        var graph = lease.Graph;
        var source = Resolve(graph, a);
        var target = Resolve(graph, b);
        var edge = FindEdge(graph, source, target);
        var limit = edge.NativePortal.MaximumHorizontalRadius;
        var policy = CreatePolicy(default, new NavigationAreaRule(true, Fixed64.MinIncrement));
        var meter = new NavigationWorkMeter(default);

        Check(source, target, limit, policy, TraversalEvaluationStatus.Passable, Fixed64.MaxValue);
        Check(target, source, limit, policy, TraversalEvaluationStatus.Passable, distance + Fixed64.One);
        Check(source, target, limit + Fixed64.MinIncrement, policy, TraversalEvaluationStatus.Impassable);
        Check(source, target, limit, CreatePolicy(default, new NavigationAreaRule(true, Fixed64.FromRaw(2))),
            TraversalEvaluationStatus.CostOverflow);

        void Check(NavigationNodeRef from, NavigationNodeRef to, Fixed64 radius, NavigationAreaPolicy area,
            TraversalEvaluationStatus expected, Fixed64 expectedCost = default)
        {
            var evaluator = new TraversalEvaluator(graph, Profile(radius: radius), area, TraversalMedium.Solid);
            var directed = FindEdge(graph, from, to);
            graph.TryGetNodeAddress(from, out var start).Should().BeTrue();
            graph.TryGetNodeAddress(to, out var end).Should().BeTrue();
            evaluator.EvaluateNativeCost(from, start, directed, end, out var cost).Should().Be(expected);

            // Replay has to reconstruct the portal and must reject the same
            // overflow before it exposes any of the crossing points.
            var replay = new NavigationSurfaceEdgeRouteWork();
            replay.Begin(evaluator, from, directed, emitPoints: true).Should().Be(NavigationSurfaceEdgeRouteStatus.Pending);
            int legs = 0;
            replay.Advance(meter, ref legs).Should().Be(expected switch
            {
                TraversalEvaluationStatus.Passable => NavigationSurfaceEdgeRouteStatus.Point,
                TraversalEvaluationStatus.Impassable => NavigationSurfaceEdgeRouteStatus.Impassable,
                _ => NavigationSurfaceEdgeRouteStatus.CostOverflow
            });
            if (expected == TraversalEvaluationStatus.Passable)
            {
                cost.Should().Be(expectedCost);
                cost.Should().Be(replay.Cost);
            }
        }
    }

    [Theory]
    [InlineData(GridTopologyKind.RectangularPrism, HexOrientation.PointyTop, false)]
    [InlineData(GridTopologyKind.RectangularPrism, HexOrientation.PointyTop, true)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.PointyTop, false)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.PointyTop, true)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.FlatTop, false)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.FlatTop, true)]
    public void NativeEvaluation_ShouldRetainCompleteTranslatedPrismAndProfileEvidence(
        GridTopologyKind topology,
        HexOrientation orientation,
        bool fractional)
    {
        Fixed64 width = fractional ? Fixed64.FromRaw(4_294_967_302L) : (Fixed64)2;
        Fixed64 height = fractional ? Fixed64.FromRaw(6_442_450_946L) : (Fixed64)2;
        Fixed64 length = fractional ? Fixed64.FromRaw(10_737_418_246L) : (Fixed64)3;
        GridTopologyMetrics metrics = topology == GridTopologyKind.RectangularPrism
            ? GridTopologyMetrics.Rectangular(width, height, length)
            : GridTopologyMetrics.Hex(width, height, orientation);
        GridConfiguration configuration = new(
            new Vector3d(-8, 3, -20),
            new Vector3d(8, 7, -4),
            topologyKind: topology,
            topologyMetrics: metrics,
            layout: new GridLayout(GridStorageKind.Sparse));
        var sourceIndex = new VoxelIndex(1, 0, 1);
        var targetIndex = new VoxelIndex(2, 0, 1);
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        binding.TryGetCellPrism(sourceIndex, out GridCellPrism sourcePrism).Should().BeTrue();
        binding.TryGetCellPrism(targetIndex, out GridCellPrism targetPrism).Should().BeTrue();
        GridCellGeometry.TryCreateNavigationPortal(
                sourcePrism, targetPrism, out GridNavigationPortal expectedPortal)
            .Should().BeTrue();
        expectedPortal.TryResolveProfile(
                Fixed64.Zero, Fixed64.One,
                out Vector3d expectedSourcePortal, out Vector3d expectedTargetPortal)
            .Should().BeTrue();
        using TrailblazerWorldContext context = CreateContext(
            configuration, sourceIndex, targetIndex, Cell(), Cell(), targetPhysicallyPresent: true);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef source = Resolve(lease.Graph, sourceIndex);
        NavigationGraphEdge edge = FindEdge(lease.Graph, source, Resolve(lease.Graph, targetIndex));
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero,
            TraversalMedia.Solid, TraversalCapability.None);

        new TraversalEvaluator(lease.Graph, profile, DefaultPolicy, TraversalMedium.Solid)
            .EvaluateEdge(source, edge, out TraversalEdgeEvidence evidence)
            .Should().Be(TraversalEvaluationStatus.Passable);

        evidence.SourcePrism.Should().Be(sourcePrism);
        evidence.TargetPrism.Should().Be(targetPrism);
        evidence.SourceAddress.Should().Be(new NavigationCellAddress("map", sourceIndex));
        evidence.TargetAddress.Should().Be(new NavigationCellAddress("map", targetIndex));
        evidence.SourceFootAnchor.Should().Be(
            new Vector3d(sourcePrism.Center.X, sourcePrism.VerticalMin, sourcePrism.Center.Z));
        evidence.TargetFootAnchor.Should().Be(
            new Vector3d(targetPrism.Center.X, targetPrism.VerticalMin, targetPrism.Center.Z));
        evidence.Portal.Should().Be(expectedPortal);
        evidence.SourcePortalAnchor.Should().Be(expectedSourcePortal);
        evidence.TargetPortalAnchor.Should().Be(expectedTargetPortal);
        if (topology == GridTopologyKind.RectangularPrism)
            evidence.Cost.Should().Be(width, "the two axial portal legs span one cell width exactly");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AutomaticSeamEvaluation_ShouldRejectEitherBlockedEndpointAfterPublication(
        bool blockSource)
    {
        using NavigationAStarExitTestHarness.SeamFixture fixture =
            NavigationAStarExitTestHarness.CreateAutomaticSeam(stacked: false);
        var sourceAddress = new NavigationCellAddress("source", default);
        var targetAddress = new NavigationCellAddress("target", default);
        fixture.Graph.TryGetNodeRef(sourceAddress, out NavigationNodeRef source)
            .Should().BeTrue();
        fixture.Graph.TryGetNodeRef(targetAddress, out NavigationNodeRef targetNode)
            .Should().BeTrue();
        NavigationGraphEdge retainedEdge = FindSurfaceEdge(
            fixture.Graph,
            source,
            targetNode);
        VoxelGrid blockedGrid = fixture.Context.World.ActiveGrids[blockSource ? 0 : 1];
        blockedGrid.TryGetVoxel(default(VoxelIndex), out Voxel? blocked).Should().BeTrue();
        blockedGrid.TryAddObstacle(blocked!, fixture.Context.World.AllocateObstacleToken())
            .Should().BeTrue();

        fixture.Context.Simulate();

        using NavigationWorldGraphLease lease =
            fixture.Context.Pathing.TryAcquireNavigationGraph()!;
        NavigationWorldGraph graph = NavigationAStarExitTestHarness.WithPolicy(lease.Graph);

        new TraversalEvaluator(
                graph,
                fixture.DefaultProfile,
                NavigationAStarExitTestHarness.Policy,
                TraversalMedium.Solid)
            .EvaluateEdge(source, retainedEdge, out TraversalEdgeEvidence evidence)
            .Should().Be(TraversalEvaluationStatus.Impassable,
                blockSource
                    ? "a retained structural seam must still honor source physical blockage"
                    : "a retained structural seam must still honor destination physical blockage");
        evidence.Should().Be(default(TraversalEdgeEvidence));
    }

    [Fact]
    public void AutomaticSeamEvaluation_ShouldApplyTheProfileStepLimit()
    {
        using NavigationAStarExitTestHarness.SeamFixture fixture =
            NavigationAStarExitTestHarness.CreateAutomaticSeam(stacked: true);
        var sourceAddress = new NavigationCellAddress("source", default);
        var targetAddress = new NavigationCellAddress("target", default);
        fixture.Graph.TryGetNodeRef(sourceAddress, out NavigationNodeRef source)
            .Should().BeTrue();
        fixture.Graph.TryGetNodeRef(targetAddress, out NavigationNodeRef target)
            .Should().BeTrue();
        NavigationGraphEdge edge = FindSurfaceEdge(fixture.Graph, source, target);

        new TraversalEvaluator(
                fixture.Graph,
                fixture.DefaultProfile,
                NavigationAStarExitTestHarness.Policy,
                TraversalMedium.Solid)
            .EvaluateEdge(source, edge, out _)
            .Should().Be(TraversalEvaluationStatus.Impassable,
                "the one-cell rise is larger than the profile's zero step allowance");
    }

    [Fact]
    public void AutomaticSeamEvaluation_ShouldReportCheckedTargetAreaCostOverflow()
    {
        using NavigationAStarExitTestHarness.SeamFixture fixture =
            NavigationAStarExitTestHarness.CreateAutomaticSeam(stacked: false);
        var sourceAddress = new NavigationCellAddress("source", default);
        var targetAddress = new NavigationCellAddress("target", default);
        fixture.Graph.TryGetNodeRef(sourceAddress, out NavigationNodeRef source)
            .Should().BeTrue();
        fixture.Graph.TryGetNodeRef(targetAddress, out NavigationNodeRef target)
            .Should().BeTrue();
        NavigationGraphEdge edge = FindSurfaceEdge(fixture.Graph, source, target);
        var expensivePolicy = CreatePolicy(
            new NavigationAreaRule(isAllowed: true, additionalEnterCost: Fixed64.MaxValue));

        new TraversalEvaluator(
                fixture.Graph,
                fixture.DefaultProfile,
                expensivePolicy,
                TraversalMedium.Solid)
            .EvaluateEdge(source, edge, out TraversalEdgeEvidence evidence)
            .Should().Be(TraversalEvaluationStatus.CostOverflow);
        evidence.Cost.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void NodePassability_ShouldRequireExactMediumAllCapabilitiesAndDirectAreaRule()
    {
        NavigationCell source = Cell(media: TraversalMedia.Solid | TraversalMedia.Liquid);
        NavigationCell target = Cell(
            media: TraversalMedia.Solid | TraversalMedia.Liquid,
            capabilities: TraversalCapability.Jump | TraversalCapability.Climb,
            area: new NavigationAreaId(1));
        using TrailblazerWorldContext context = CreateContext(source, target);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef targetNode = Resolve(lease.Graph, new VoxelIndex(1, 0, 0));
        var allowed = CreatePolicy(default, new NavigationAreaRule(true, Fixed64.Zero));
        var denied = CreatePolicy(default, new NavigationAreaRule(false, Fixed64.Zero));

        new TraversalEvaluator(
                lease.Graph,
                Profile(
                    allowedMedia: TraversalMedia.Solid,
                    capabilities: TraversalCapability.Jump | TraversalCapability.Climb),
                allowed,
                TraversalMedium.Liquid)
            .TryGetPassableNodeState(targetNode, out _).Should().BeFalse();
        new TraversalEvaluator(
                lease.Graph,
                Profile(
                    allowedMedia: TraversalMedia.Liquid,
                    capabilities: TraversalCapability.Jump),
                allowed,
                TraversalMedium.Liquid)
            .TryGetPassableNodeState(targetNode, out _).Should().BeFalse();
        new TraversalEvaluator(
                lease.Graph,
                Profile(
                    allowedMedia: TraversalMedia.Liquid,
                    capabilities: TraversalCapability.Jump | TraversalCapability.Climb),
                allowed,
                TraversalMedium.Liquid)
            .TryGetPassableNodeState(targetNode, out _).Should().BeTrue();
        new TraversalEvaluator(
                lease.Graph,
                Profile(
                    allowedMedia: TraversalMedia.Liquid,
                    capabilities: TraversalCapability.Jump | TraversalCapability.Climb),
                denied,
                TraversalMedium.Liquid)
            .TryGetPassableNodeState(targetNode, out _).Should().BeFalse();
        new TraversalEvaluator(
                lease.Graph,
                Profile(
                    allowedMedia: TraversalMedia.Liquid,
                    capabilities: TraversalCapability.Jump | TraversalCapability.Climb),
                DefaultPolicy,
                TraversalMedium.Liquid)
            .TryGetPassableNodeState(targetNode, out _).Should().BeFalse();

        NavigationNodeRef sourceNode = Resolve(lease.Graph, default);
        new TraversalEvaluator(
                lease.Graph,
                Profile(allowedMedia: TraversalMedia.Solid),
                DefaultPolicy,
                TraversalMedium.Solid)
            .TryGetPassableNodeState(sourceNode, out _).Should().BeTrue();
    }

    [Fact]
    public void NodePassability_ShouldRejectStructuralClosureDormancyAbsenceSuppressionAndBlockage()
    {
        NavigationCell cell = Cell();
        using (TrailblazerWorldContext context = CreateContext(cell, cell))
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            NavigationNodeRef target = Resolve(lease.Graph, new VoxelIndex(1, 0, 0));
            lease.Graph.TryGetSurfaceComponent(
                    new NavigationCellAddress("map", new VoxelIndex(1, 0, 0)),
                    TraversalMedium.Solid,
                    out NavigationSurfaceComponentKey componentKey,
                    out _)
                .Should().BeTrue();
            NavigationWorldGraph closed = lease.Graph.WithClosedStructuralComponents(
                NavigationSurfaceComponentKeySet.Empty.Add(componentKey),
                false,
                lease.Graph.GraphVersion + 1);
            new TraversalEvaluator(closed, Profile(), DefaultPolicy, TraversalMedium.Solid)
                .TryGetPassableNodeState(target, out _).Should().BeFalse();
            NavigationNodeRef source = Resolve(lease.Graph, default);
            NavigationGraphEdge retainedEdge = FindEdge(lease.Graph, source, target);
            new TraversalEvaluator(closed, Profile(), DefaultPolicy, TraversalMedium.Solid)
                .EvaluateEdge(source, retainedEdge, out TraversalEdgeEvidence closedEvidence)
                .Should().Be(TraversalEvaluationStatus.Impassable);
            closedEvidence.Should().Be(default(TraversalEdgeEvidence));

            VoxelGrid grid = context.World.ActiveGrids[0];
            grid.TryGetVoxel(new VoxelIndex(1, 0, 0), out Voxel? voxel).Should().BeTrue();
            grid.TryAddObstacle(voxel!, context.World.AllocateObstacleToken()).Should().BeTrue();
            context.Simulate();
            using NavigationWorldGraphLease blockedLease = context.Pathing.TryAcquireNavigationGraph()!;
            new TraversalEvaluator(blockedLease.Graph, Profile(), DefaultPolicy, TraversalMedium.Solid)
                .TryGetPassableNodeState(
                    Resolve(blockedLease.Graph, new VoxelIndex(1, 0, 0)),
                    out _).Should().BeFalse();
        }

        using (TrailblazerWorldContext context = CreateContext(cell, cell, targetPhysicallyPresent: false))
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            new TraversalEvaluator(lease.Graph, Profile(), DefaultPolicy, TraversalMedium.Solid)
                .TryGetPassableNodeState(
                    Resolve(lease.Graph, new VoxelIndex(1, 0, 0)),
                    out _).Should().BeFalse();
        }

        using (TrailblazerWorldContext context = CreateContext(cell, cell))
        {
            CommitCellOverlay(context, NavigationCellOverlayOperation.Suppress(new VoxelIndex(1, 0, 0)));
            using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
            new TraversalEvaluator(lease.Graph, Profile(), DefaultPolicy, TraversalMedium.Solid)
                .TryGetPassableNodeState(
                    Resolve(lease.Graph, new VoxelIndex(1, 0, 0)),
                    out _).Should().BeFalse();
        }

        using (TrailblazerWorldContext context = CreateContext(cell, cell))
        {
            ushort gridIndex = context.World.ActiveGrids[0].GridIndex;
            context.World.TryRemoveGrid(gridIndex).Should().BeTrue();
            context.Simulate();
            using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
            new TraversalEvaluator(lease.Graph, Profile(), DefaultPolicy, TraversalMedium.Solid)
                .TryGetPassableNodeState(
                    Resolve(lease.Graph, new VoxelIndex(1, 0, 0)),
                    out _).Should().BeFalse();
        }
    }

    [Fact]
    public void NativeClearance_ShouldUseInclusiveCellPortalAndPlanarStepDropLimits()
    {
        GridConfiguration configuration = CreateConfiguration();
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap geometryMap = new NavigationMapBuilder("geometry", binding).Build();
        GridNavigationPortal portal = geometryMap.GetNativePortalTemplate(3);

        NavigationCell cellLimited = Cell(radius: Fixed64.One, height: Fixed64.One);
        using (TrailblazerWorldContext context = CreateContext(cellLimited, cellLimited))
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            NavigationNodeRef source = Resolve(lease.Graph, default);
            NavigationGraphEdge edge = FindEdge(
                lease.Graph,
                source,
                Resolve(lease.Graph, new VoxelIndex(1, 0, 0)));
            var inclusive = new TraversalEvaluator(
                lease.Graph,
                Profile(radius: Fixed64.One, height: Fixed64.One),
                DefaultPolicy,
                TraversalMedium.Solid);
            inclusive.EvaluateEdge(source, edge, out _)
                .Should().Be(TraversalEvaluationStatus.Passable);

            Fixed64.TryAdd(Fixed64.One, Fixed64.MinIncrement, out Fixed64 justOver).Should().BeTrue();
            new TraversalEvaluator(
                    lease.Graph,
                    Profile(radius: justOver, height: Fixed64.One),
                    DefaultPolicy,
                    TraversalMedium.Solid)
                .EvaluateEdge(source, edge, out _)
                .Should().Be(TraversalEvaluationStatus.Impassable);
            new TraversalEvaluator(
                    lease.Graph,
                    Profile(radius: Fixed64.One, height: justOver),
                    DefaultPolicy,
                    TraversalMedium.Solid)
                .EvaluateEdge(source, edge, out _)
                .Should().Be(TraversalEvaluationStatus.Impassable);
        }

        NavigationCell portalLimited = Cell(radius: Fixed64.MaxValue, height: Fixed64.MaxValue);
        using (TrailblazerWorldContext context = CreateContext(portalLimited, portalLimited))
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            NavigationNodeRef source = Resolve(lease.Graph, default);
            NavigationGraphEdge edge = FindEdge(
                lease.Graph,
                source,
                Resolve(lease.Graph, new VoxelIndex(1, 0, 0)));
            new TraversalEvaluator(
                    lease.Graph,
                    Profile(
                        radius: portal.MaximumHorizontalRadius,
                        height: portal.MaximumBodyHeight,
                        maxStepUp: Fixed64.Zero,
                        maxDropDown: Fixed64.Zero),
                    DefaultPolicy,
                    TraversalMedium.Solid)
                .EvaluateEdge(source, edge, out _)
                .Should().Be(TraversalEvaluationStatus.Passable);

            Fixed64.TryAdd(
                portal.MaximumHorizontalRadius,
                Fixed64.MinIncrement,
                out Fixed64 radiusOver).Should().BeTrue();
            Fixed64.TryAdd(
                portal.MaximumBodyHeight,
                Fixed64.MinIncrement,
                out Fixed64 heightOver).Should().BeTrue();
            new TraversalEvaluator(
                    lease.Graph,
                    Profile(radius: radiusOver, height: portal.MaximumBodyHeight),
                    DefaultPolicy,
                    TraversalMedium.Solid)
                .EvaluateEdge(source, edge, out _)
                .Should().Be(TraversalEvaluationStatus.Impassable);
            new TraversalEvaluator(
                    lease.Graph,
                    Profile(radius: portal.MaximumHorizontalRadius, height: heightOver),
                    DefaultPolicy,
                    TraversalMedium.Solid)
                .EvaluateEdge(source, edge, out _)
                .Should().Be(TraversalEvaluationStatus.Impassable);
        }
    }

    [Fact]
    public void SaturatedNativeCenterSpacing_ShouldRejectTheGridBeforeTraversal()
    {
        GridConfiguration configuration = new(
            new Vector3d(-1_073_741_824, 0, 0),
            new Vector3d(1_073_741_824, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(
                (Fixed64)1_073_741_824, Fixed64.One, Fixed64.One),
            layout: new GridLayout(GridStorageKind.Sparse));
        configuration.TryNormalize(out _).Should().BeFalse(
            "the current GridForge coordinate domain rejects a saturated span before geometry reaches navigation");
    }

    [Fact]
    public void NativePortalTemplate_ShouldRejectAnEdgeWhoseSuppliedSourceOverlapsItsTarget()
    {
        using TrailblazerWorldContext context = CreateContext(Cell(), Cell());
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef expectedSource = Resolve(lease.Graph, default);
        NavigationNodeRef target = Resolve(lease.Graph, new VoxelIndex(1, 0, 0));
        NavigationGraphEdge edge = FindEdge(lease.Graph, expectedSource, target);
        var evaluator = new TraversalEvaluator(lease.Graph, Profile(), DefaultPolicy, TraversalMedium.Solid);
        evaluator.EvaluateEdge(expectedSource, edge, out _).Should().Be(TraversalEvaluationStatus.Passable);
        // Native edge targets and their source are separate inputs at the traversal boundary.
        evaluator.EvaluateEdge(target, edge, out _).Should().Be(TraversalEvaluationStatus.Impassable);
    }

    [Fact]
    public void FractionalHexPortal_ShouldKeepPointCostAndChargeTheBodyCrossing()
    {
        GridConfiguration configuration = new(
            new Vector3d(-8, 3, -20),
            new Vector3d(8, 5, -4),
            topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex(
                Fixed64.FromRaw(4_294_967_302L),
                (Fixed64)2,
                HexOrientation.PointyTop),
            layout: new GridLayout(GridStorageKind.Sparse));
        var sourceIndex = new VoxelIndex(1, 0, 1);
        var targetIndex = new VoxelIndex(0, 0, 2);
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        binding.TryGetCellPrism(sourceIndex, out GridCellPrism sourcePrism).Should().BeTrue();
        binding.TryGetCellPrism(targetIndex, out GridCellPrism targetPrism).Should().BeTrue();
        using TrailblazerWorldContext context = CreateContext(
            configuration,
            sourceIndex,
            targetIndex,
            Cell(),
            Cell(),
            targetPhysicallyPresent: true);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef source = Resolve(lease.Graph, sourceIndex);
        NavigationGraphEdge edge = FindEdge(lease.Graph, source, Resolve(lease.Graph, targetIndex));
        var zeroRadiusProfile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid,
            TraversalCapability.None);

        new TraversalEvaluator(lease.Graph, zeroRadiusProfile, DefaultPolicy, TraversalMedium.Solid)
            .EvaluateEdge(source, edge, out TraversalEdgeEvidence traversal)
            .Should().Be(TraversalEvaluationStatus.Passable);
        new TraversalEvaluator(
                lease.Graph,
                Profile(radius: Fixed64.MinIncrement),
                DefaultPolicy,
                TraversalMedium.Solid)
            .EvaluateEdge(source, edge, out var body)
            .Should().Be(TraversalEvaluationStatus.Passable);
        NavigationDistanceMath.TryCeiling(body.SourceFootAnchor, body.SourcePortalAnchor, out var approach)
            .Should().BeTrue();
        NavigationDistanceMath.TryCeiling(body.TargetPortalAnchor, body.TargetFootAnchor, out var departure)
            .Should().BeTrue();
        NavigationDistanceMath.TryCeiling(body.SourcePortalAnchor, body.TargetPortalAnchor, out var crossing)
            .Should().BeTrue();
        crossing.Should().NotBe(Fixed64.Zero);
        body.Cost.Should().Be(approach + crossing + departure);
        edge.NativePortal.TryTranslate(sourcePrism.Center, out GridNavigationPortal portal)
            .Should().BeTrue();
        portal.TryResolveProfile(
                Fixed64.Zero,
                Fixed64.One,
                out Vector3d sourceAnchor,
                out Vector3d targetAnchor)
            .Should().BeTrue();
        sourcePrism.Contains(sourceAnchor).Should().BeTrue();
        targetPrism.Contains(targetAnchor).Should().BeTrue();
        NavigationDistanceMath.TryCeiling(
                new Vector3d(sourcePrism.Center.X, sourcePrism.VerticalMin, sourcePrism.Center.Z),
                sourceAnchor,
                out Fixed64 sourceDistance)
            .Should().BeTrue();
        NavigationDistanceMath.TryCeiling(
                targetAnchor,
                new Vector3d(targetPrism.Center.X, targetPrism.VerticalMin, targetPrism.Center.Z),
                out Fixed64 targetDistance)
            .Should().BeTrue();
        Fixed64.TryAdd(sourceDistance, targetDistance, out Fixed64 expectedCost)
            .Should().BeTrue();
        traversal.Cost.Should().Be(expectedCost);
    }

    [Fact]
    public void EvaluateEdge_ShouldReportCheckedOverflowAfterPassabilityOnly()
    {
        NavigationCell sourceCell = Cell();
        NavigationCell targetCell = Cell(enterCost: Fixed64.MaxValue);
        using TrailblazerWorldContext context = CreateContext(sourceCell, targetCell);
        using (NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!)
        {
            NavigationNodeRef source = Resolve(lease.Graph, default);
            NavigationGraphEdge edge = FindEdge(
                lease.Graph,
                source,
                Resolve(lease.Graph, new VoxelIndex(1, 0, 0)));
            var evaluator = new TraversalEvaluator(
                lease.Graph,
                Profile(),
                DefaultPolicy,
                TraversalMedium.Solid);

            evaluator.EvaluateEdge(source, edge, out TraversalEdgeEvidence evidence)
                .Should().Be(TraversalEvaluationStatus.CostOverflow);
            evidence.Should().Be(default(TraversalEdgeEvidence));
        }

        using (TrailblazerWorldContext costContext = CreateContext(Cell(), Cell()))
        using (NavigationWorldGraphLease lease = costContext.Pathing.TryAcquireNavigationGraph()!)
        {
            NavigationNodeRef source = Resolve(lease.Graph, default);
            NavigationGraphEdge edge = FindEdge(
                lease.Graph,
                source,
                Resolve(lease.Graph, new VoxelIndex(1, 0, 0)));
            var expensivePolicy = CreatePolicy(
                new NavigationAreaRule(isAllowed: true, additionalEnterCost: Fixed64.MaxValue));

            new TraversalEvaluator(
                    lease.Graph,
                    Profile(),
                    expensivePolicy,
                    TraversalMedium.Solid)
                .EvaluateEdge(source, edge, out TraversalEdgeEvidence evidence)
                .Should().Be(TraversalEvaluationStatus.CostOverflow,
                    "the native target-area surcharge is part of the checked traversal cost");
            evidence.Should().Be(default(TraversalEdgeEvidence));
        }

        VoxelGrid grid = context.World.ActiveGrids[0];
        grid.TryGetVoxel(new VoxelIndex(1, 0, 0), out Voxel? target).Should().BeTrue();
        grid.TryAddObstacle(target!, context.World.AllocateObstacleToken()).Should().BeTrue();
        context.Simulate();
        using NavigationWorldGraphLease blockedLease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef blockedSource = Resolve(blockedLease.Graph, default);
        NavigationNodeRef blockedTarget = Resolve(blockedLease.Graph, new VoxelIndex(1, 0, 0));
        var blockedEdge = new NavigationGraphEdge(
            blockedTarget,
            NavigationGraphEdgeKind.Native,
            blockedLease.Graph.GetInstance(0).Map.GetNativePortalTemplate(3));
        new TraversalEvaluator(
                blockedLease.Graph,
                Profile(),
                DefaultPolicy,
                TraversalMedium.Solid)
            .EvaluateEdge(blockedSource, blockedEdge, out TraversalEdgeEvidence blockedEvidence)
                .Should().Be(TraversalEvaluationStatus.Impassable);
        blockedEvidence.Should().Be(default(TraversalEdgeEvidence));
    }

    [Fact]
    public void EvaluateEdge_ShouldRejectABlockedSourceBeforeNativeCostEvaluation()
    {
        using TrailblazerWorldContext context = CreateContext(Cell(), Cell());
        VoxelGrid grid = context.World.ActiveGrids[0];
        grid.TryGetVoxel(default(VoxelIndex), out Voxel? sourceVoxel).Should().BeTrue();
        grid.TryAddObstacle(sourceVoxel!, context.World.AllocateObstacleToken())
            .Should().BeTrue();
        context.Simulate();
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef source = Resolve(lease.Graph, default);
        NavigationNodeRef target = Resolve(lease.Graph, new VoxelIndex(1, 0, 0));
        var edge = new NavigationGraphEdge(
            target,
            NavigationGraphEdgeKind.Native,
            lease.Graph.GetInstance(0).Map.GetNativePortalTemplate(3));

        new TraversalEvaluator(
                lease.Graph,
                Profile(),
                DefaultPolicy,
                TraversalMedium.Solid)
            .EvaluateEdge(source, edge, out TraversalEdgeEvidence evidence)
            .Should().Be(TraversalEvaluationStatus.Impassable,
                "a blocked source must fail before portal distance or enter-cost evaluation");
        evidence.Should().Be(default(TraversalEdgeEvidence));
    }

    [Fact]
    public void WarmedNativeEvaluation_ShouldAllocateZeroBytes()
    {
        using TrailblazerWorldContext context = CreateContext(Cell(), Cell());
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef source = Resolve(lease.Graph, default);
        NavigationGraphEdge edge = FindEdge(
            lease.Graph,
            source,
            Resolve(lease.Graph, new VoxelIndex(1, 0, 0)));
        var evaluator = new TraversalEvaluator(
            lease.Graph,
            Profile(),
            DefaultPolicy,
            TraversalMedium.Solid);
        int checksum = 0;
        Action evaluate = () =>
        {
            for (int i = 0; i < 10_000; i++)
            {
                checksum += (int)evaluator.EvaluateEdge(source, edge, out TraversalEdgeEvidence evidence);
                checksum += evidence.Cost.GetHashCode();
            }
        };
        evaluate();

        AllocationTestUtility.MeasureAllocatedBytes(evaluate).Should().Be(0);
        checksum.Should().NotBe(0);
    }

    private static TrailblazerWorldContext CreateContext(
        NavigationCell source,
        NavigationCell target,
        bool targetPhysicallyPresent = true)
    {
        return CreateContext(
            CreateConfiguration(),
            default,
            new VoxelIndex(1, 0, 0),
            source,
            target,
            targetPhysicallyPresent);
    }

    private static TrailblazerWorldContext CreateContext(
        GridConfiguration configuration,
        VoxelIndex sourceIndex,
        VoxelIndex targetIndex,
        NavigationCell source,
        NavigationCell target,
        bool targetPhysicallyPresent)
    {
        TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(
            settings: CreateSettings());
        try
        {
            VoxelIndex[] physical = targetPhysicallyPresent
                ? new[] { sourceIndex, targetIndex }
                : new[] { sourceIndex };
            context.World.TryAddGrid(configuration, physical, out _).Should().BeTrue();
            configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
            NavigationMap map = new NavigationMapBuilder("map", binding)
                .AddCell(sourceIndex, source)
                .AddCell(targetIndex, target)
                .Build();
            var operation = new NavigationMapCommitOperation(
                new PreparedNavigationMap(map, bakeVersion: 1),
                OverlayReplacementPolicy.Clear,
                operationSequence: 1,
                effectiveFrame: context.FrameCount + 1);
            context.Pathing.Admit(operation).Should().BeTrue();
            while (operation.Receipt.Status == NavigationOperationStatus.Pending)
                context.Simulate();
            operation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
            return context;
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    private static GridConfiguration CreateConfiguration() => new(
        Vector3d.Zero,
        new Vector3d(4, 2, 4),
        topologyKind: GridTopologyKind.RectangularPrism,
        topologyMetrics: GridTopologyMetrics.Rectangular((Fixed64)2, (Fixed64)2, (Fixed64)4),
        layout: new GridLayout(GridStorageKind.Sparse));

    private static TrailblazerWorldContextSettings CreateSettings()
    {
        TrailblazerWorldContextSettings defaults = TrailblazerWorldContextSettings.Default;
        return new TrailblazerWorldContextSettings(
            defaults.OperationLimits,
            defaults.MaintenanceBudget,
            defaults.GuideSampleBudget,
            defaults.MovementGroupPadding,
            defaults.MaxIngressEntries,
            defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots,
            defaults.MaxActiveSnapshotBytes,
            defaults.MaxRetiredSnapshots,
            defaults.MaxRetiredSnapshotBytes,
            defaults.MaxPersistentGraphPages,
            defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots,
            navigationAreaCount: 2,
            defaults.MaxAreaPolicies,
            defaults.MaxAreaRulesPerPolicy,
            defaults.MaxAreaRules,
            defaults.MaxConcurrentSnapshotLeases,
            defaults.QueryLimits);
    }

    private static NavigationCell Cell(
        TraversalMedia media = TraversalMedia.Solid,
        TraversalCapability capabilities = TraversalCapability.None,
        NavigationAreaId area = default,
        Fixed64 enterCost = default,
        Fixed64 radius = default,
        Fixed64 height = default) => new(
            media,
            capabilities,
            area,
            enterCost,
            radius == Fixed64.Zero ? (Fixed64)4 : radius,
            height == Fixed64.Zero ? (Fixed64)4 : height);

    private static NavigationAgentProfile Profile(
        Fixed64 radius = default,
        Fixed64 height = default,
        Fixed64 maxStepUp = default,
        Fixed64 maxDropDown = default,
        TraversalMedia allowedMedia = TraversalMedia.Solid,
        TraversalCapability capabilities = TraversalCapability.None) => new(
            new KinematicBodyShape(
                radius == Fixed64.Zero ? Fixed64.Half : radius,
                height == Fixed64.Zero ? Fixed64.One : height,
                Fixed64.Zero),
            maxStepUp,
            maxDropDown,
            allowedMedia,
            capabilities);

    private static NavigationAreaPolicy CreatePolicy(params NavigationAreaRule[] rules) => new(
        new NavigationAreaPolicyKey("test", 1),
        rules);

    private static NavigationNodeRef Resolve(NavigationWorldGraph graph, VoxelIndex index)
    {
        graph.TryGetNodeRef(0, index, out NavigationNodeRef node).Should().BeTrue();
        return node;
    }

    private static NavigationGraphEdge FindEdge(
        NavigationWorldGraph graph,
        NavigationNodeRef source,
        NavigationNodeRef target)
    {
        NavigationNativeSurfaceEdgeEnumerator edges = graph.EnumerateNativeSurfaceEdges(source);
        while (edges.MoveNext())
        {
            if (edges.Current.Target.Equals(target))
                return edges.Current;
        }
        throw new InvalidOperationException("Expected native edge was not enumerated.");
    }

    private static NavigationGraphEdge FindSurfaceEdge(
        NavigationWorldGraph graph,
        NavigationNodeRef source,
        NavigationNodeRef target)
    {
        NavigationSurfaceEdgeEnumerator edges = graph.EnumerateSurfaceEdges(source);
        while (edges.MoveNext())
        {
            if (edges.Current.Target.Equals(target))
                return edges.Current;
        }
        throw new InvalidOperationException("Expected surface edge was not enumerated.");
    }

    private static void CommitCellOverlay(
        TrailblazerWorldContext context,
        NavigationCellOverlayOperation cell)
    {
        var operation = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[] { new NavigationMapOverlayDelta("map", new[] { cell }) })),
            operationSequence: 2,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        while (operation.Receipt.Status == NavigationOperationStatus.Pending)
            context.Simulate();
        operation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
    }
}
