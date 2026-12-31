using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
public sealed class NavigationNativeSurfaceEdgeTests
{
    [Theory]
    [InlineData(false, false, false, true, false, true, false)]
    [InlineData(false, true, false, false, false, true, false)]
    [InlineData(false, true, false, true, false, false, false)]
    [InlineData(false, true, false, true, false, true, true)]
    [InlineData(true, false, true, false, true, false, true)]
    [InlineData(true, false, false, true, false, true, true)]
    public void SurfaceMergeReadiness_ShouldRequireEveryStreamToResolve(
        bool hasNative,
        bool nativeComplete,
        bool hasExplicit,
        bool explicitComplete,
        bool hasSeam,
        bool seamComplete,
        bool expected)
    {
        NavigationSurfaceEdgeEnumerator.IsSelectionReady(
                hasNative,
                nativeComplete,
                hasExplicit,
                explicitComplete,
                hasSeam,
                seamComplete)
            .Should().Be(expected);
    }

    private static readonly NavigationCell SolidCell = new(
        TraversalMedia.Solid,
        TraversalCapability.None,
        default,
        Fixed64.Zero,
        Fixed64.Zero,
        Fixed64.One);

    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, false, true)]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, true, true, true)]
    public void AutomaticSeamEndpointAdmission_ShouldRespectStructuralAndMaterializedLifecycles(
        bool structural,
        bool hasEffectiveCell,
        bool hasNodeState,
        bool isPresent,
        bool expected)
    {
        NavigationSurfaceEdgeEnumerator.IsSeamEndpointEligible(
                structural,
                hasEffectiveCell,
                hasNodeState,
                isPresent)
            .Should().Be(expected);
    }

    [Fact]
    public void RectangularSurfaceEdges_ShouldUseCanonicalCenterAndBoundaryOrder()
    {
        GridConfiguration configuration = CreateRectangularConfiguration(GridStorageKind.Dense);
        VoxelIndex[] cells = CreateRectangularCells();
        using TrailblazerWorldContext context = CreateContext(configuration, cells, cells);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        VoxelIndex center = new(1, 0, 1);

        NavigationNodeRef centerNode = Resolve(lease.Graph, center);
        ReadTargets(lease.Graph, centerNode).Should().Equal(
            Address(new VoxelIndex(0, 0, 1)),
            Address(new VoxelIndex(1, 0, 0)),
            Address(new VoxelIndex(1, 0, 2)),
            Address(new VoxelIndex(2, 0, 1)));

        NavigationNodeRef boundaryNode = Resolve(lease.Graph, default);
        ReadTargets(lease.Graph, boundaryNode).Should().Equal(
            Address(new VoxelIndex(0, 0, 1)),
            Address(new VoxelIndex(1, 0, 0)));
    }

    [Theory]
    [InlineData(HexOrientation.PointyTop, GridStorageKind.Dense)]
    [InlineData(HexOrientation.PointyTop, GridStorageKind.Sparse)]
    [InlineData(HexOrientation.FlatTop, GridStorageKind.Dense)]
    [InlineData(HexOrientation.FlatTop, GridStorageKind.Sparse)]
    public void HexSurfaceEdges_ShouldUseCanonicalAxialOrder(
        HexOrientation orientation,
        GridStorageKind storage)
    {
        GridConfiguration configuration = CreateHexConfiguration(orientation, storage);
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        VoxelIndex center = FindHexCenter(binding);
        VoxelIndex[] cells = CreateHexNeighborhood(center);
        using TrailblazerWorldContext context = CreateContext(configuration, cells, cells);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;

        ReadTargets(lease.Graph, Resolve(lease.Graph, center)).Should().Equal(
            Address(Offset(center, HexDirection.QNegative)),
            Address(Offset(center, HexDirection.QNegativeRPositive)),
            Address(Offset(center, HexDirection.RNegative)),
            Address(Offset(center, HexDirection.RPositive)),
            Address(Offset(center, HexDirection.QPositiveRNegative)),
            Address(Offset(center, HexDirection.QPositive)));
    }

    [Fact]
    public void NativeSurfaceEdges_ShouldEnumerateReverseDirectionNaturally()
    {
        GridConfiguration configuration = CreateRectangularConfiguration(GridStorageKind.Dense);
        VoxelIndex west = default;
        VoxelIndex east = new(1, 0, 0);
        VoxelIndex[] cells = { west, east };
        using TrailblazerWorldContext context = CreateContext(configuration, cells, cells);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;

        ReadTargets(lease.Graph, Resolve(lease.Graph, west)).Should().Equal(Address(east));
        ReadTargets(lease.Graph, Resolve(lease.Graph, east)).Should().Equal(Address(west));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HexOrientation.PointyTop)]
    [InlineData(HexOrientation.FlatTop)]
    public void IncomingNativeEdges_ShouldMatchForwardOrderOneCreditAtATime(HexOrientation? orientation)
    {
        GridConfiguration configuration = orientation.HasValue
            ? CreateHexConfiguration(orientation.Value, GridStorageKind.Sparse)
            : CreateRectangularConfiguration(GridStorageKind.Sparse);
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        VoxelIndex[] cells = orientation.HasValue
            ? CreateHexNeighborhood(FindHexCenter(binding))
            : CreateRectangularCells();
        // Keep one authored neighbor absent so structural and physical ordinals differ.
        VoxelIndex[] present = Array.FindAll(cells, cell => !cell.Equals(cells[1]));
        using TrailblazerWorldContext context = CreateContext(configuration, cells, present);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationWorldGraph graph = lease.Graph;
        foreach (VoxelIndex cell in present)
        {
            NavigationNodeRef destination = Resolve(graph, cell);
            var incoming = graph.EnumerateIncomingSurfaceEdges(destination);
            var neighbors = graph.EnumerateSurfaceEdges(destination);
            var meter = new NavigationWorkMeter(new NavigationWorkBudget(
                0, 0, 0, 64, 0, 0, 0, 0, 0, 0, 0));
            while (neighbors.MoveNext())
            {
                int before = meter.EvaluatedEdges;
                var forward = graph.EnumerateSurfaceEdges(neighbors.Current.Target);
                do
                {
                    forward.MoveNext().Should().BeTrue();
                }
                while (!forward.Current.Target.Equals(destination));

                int expected = forward.CurrentOrdinal + 2; // incoming candidate and forward prefix
                NavigationSurfaceEdgeAdvanceStatus status = default;
                for (int step = 0; step <= expected; step++)
                {
                    int credit = 1;
                    int prior = meter.EvaluatedEdges;
                    status = incoming.AdvanceOne(meter, ref credit);
                    credit.Should().BeInRange(0, 1);
                    (meter.EvaluatedEdges - prior).Should().Be(1 - credit);
                    if (status == NavigationSurfaceEdgeAdvanceStatus.Edge)
                        break;
                }
                status.Should().Be(NavigationSurfaceEdgeAdvanceStatus.Edge);
                (meter.EvaluatedEdges - before).Should().Be(expected);
                incoming.Current.Predecessor.Should().Be(neighbors.Current.Target);
                incoming.Current.SelectedEdge.CanonicalOutgoingOrdinal.Should().Be(forward.CurrentOrdinal);
                incoming.Current.ForwardEdge.Should().Be(forward.Current);
            }
        }
    }

    [Fact]
    public void StructuralIncoming_ShouldChargeMissingDirectionsAndRankDormantNeighbors()
    {
        VoxelIndex source = default;
        VoxelIndex east = new(1, 0, 0);
        VoxelIndex dormant = new(0, 0, 1);
        using TrailblazerWorldContext context = CreateContext(
            CreateRectangularConfiguration(GridStorageKind.Sparse),
            new[] { source, dormant, east },
            new[] { source, east });
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationWorldGraph graph = lease.Graph;
        var incoming = graph.EnumerateIncomingStructuralSurfaceEdges(Resolve(graph, east));
        var meter = new MaintenanceWorkMeter(TrailblazerWorldContextSettings.Default.MaintenanceBudget);

        // One westward candidate, then all four directions from the source.
        // Only the dormant northern neighbor precedes east in the structural row.
        for (int step = 1; step <= 5; step++)
        {
            int credit = 1;
            var status = incoming.AdvanceOne(meter, ref credit);
            meter.SurfaceComponentEdges.Should().Be(step);
            (status == NavigationSurfaceEdgeAdvanceStatus.Edge).Should().Be(step == 5);
        }
        incoming.Current.Predecessor.Should().Be(Resolve(graph, source));
        incoming.Current.SelectedEdge.CanonicalOutgoingOrdinal.Should().Be(1);
    }

    [Fact]
    public void NativeSurfaceEdgeStep_ShouldRetryTheSameDirectionAfterEitherBudgetBlocks()
    {
        GridConfiguration configuration = CreateRectangularConfiguration(GridStorageKind.Dense);
        VoxelIndex source = default;
        VoxelIndex east = new(1, 0, 0);
        using TrailblazerWorldContext context = CreateContext(
            configuration,
            new[] { source, east },
            new[] { source, east });
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationWorldGraph graph = lease.Graph;
        var edges = new NavigationNativeSurfaceEdgeEnumerator(
            graph,
            mapOrdinal: 0,
            graph.GetInstance(0),
            source);
        MaintenanceWorkBudget budget = TrailblazerWorldContextSettings.Default.MaintenanceBudget;
        var meter = new MaintenanceWorkMeter(budget);
        int edgeSteps = 0;

        edges.AdvanceOne(meter, ref edgeSteps)
            .Should().Be(NavigationSurfaceEdgeAdvanceStatus.Blocked);
        meter.TryConsumeSurfaceComponentEdges(budget.MaxSurfaceComponentEdges).Should().BeTrue();
        edgeSteps = 1;
        edges.AdvanceOne(meter, ref edgeSteps)
            .Should().Be(NavigationSurfaceEdgeAdvanceStatus.Blocked);
        edgeSteps.Should().Be(1,
            "neither capacity gate may consume the pending canonical direction");

        meter.Reset();
        edges.AdvanceOne(meter, ref edgeSteps)
            .Should().Be(NavigationSurfaceEdgeAdvanceStatus.Pending,
                "the first rectangular direction from the boundary is outside the map");
        edgeSteps.Should().Be(0);
    }

    [Fact]
    public void NativeSurfaceEdges_ShouldDistinguishMissingNodesFromDormantPhysicalState()
    {
        GridConfiguration denseConfiguration =
            CreateRectangularConfiguration(GridStorageKind.Dense);
        VoxelIndex source = default;
        VoxelIndex east = new(1, 0, 0);
        using (TrailblazerWorldContext missingNodeContext = CreateContext(
                   denseConfiguration,
                   new[] { source },
                   new[] { source, east }))
        using (NavigationWorldGraphLease lease =
               missingNodeContext.Pathing.TryAcquireNavigationGraph()!)
        {
            var missing = new NavigationNativeSurfaceEdgeEnumerator(
                lease.Graph,
                mapOrdinal: 0,
                lease.Graph.GetInstance(0),
                source);
            var meter = new MaintenanceWorkMeter(
                TrailblazerWorldContextSettings.Default.MaintenanceBudget);
            int steps = 16;
            int edgeCount = 0;
            NavigationSurfaceEdgeAdvanceStatus status;
            do
            {
                status = missing.AdvanceOne(meter, ref steps);
                if (status == NavigationSurfaceEdgeAdvanceStatus.Edge)
                    edgeCount++;
            }
            while (status != NavigationSurfaceEdgeAdvanceStatus.Complete);
            edgeCount.Should().Be(0,
                "a valid grid coordinate without a navigation node is not an edge");
        }

        using TrailblazerWorldContext dormantContext = CreateContext(
            CreateRectangularConfiguration(GridStorageKind.Sparse),
            new[] { source, east },
            new[] { source });
        using NavigationWorldGraphLease dormantLease =
            dormantContext.Pathing.TryAcquireNavigationGraph()!;
        NavigationWorldGraph graph = dormantLease.Graph;
        var physical = new NavigationNativeSurfaceEdgeEnumerator(
            graph,
            mapOrdinal: 0,
            graph.GetInstance(0),
            source);
        var structural = graph.EnumerateStructuralNativeSurfaceEdges(Resolve(graph, source));
        var physicalMeter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        var structuralMeter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        int physicalSteps = 16;
        int structuralSteps = 16;
        int physicalEdges = 0;
        var structuralTargets = new List<NavigationCellAddress>();
        NavigationSurfaceEdgeAdvanceStatus physicalStatus;
        do
        {
            physicalStatus = physical.AdvanceOne(physicalMeter, ref physicalSteps);
            if (physicalStatus == NavigationSurfaceEdgeAdvanceStatus.Edge)
                physicalEdges++;
        }
        while (physicalStatus != NavigationSurfaceEdgeAdvanceStatus.Complete);
        NavigationSurfaceEdgeAdvanceStatus structuralStatus;
        do
        {
            structuralStatus = structural.AdvanceOne(structuralMeter, ref structuralSteps);
            if (structuralStatus != NavigationSurfaceEdgeAdvanceStatus.Edge)
                continue;
            graph.TryGetNodeAddress(
                    structural.Current.Target,
                    out NavigationCellAddress structuralTarget)
                .Should().BeTrue();
            structuralTargets.Add(structuralTarget);
        }
        while (structuralStatus != NavigationSurfaceEdgeAdvanceStatus.Complete);

        physicalEdges.Should().Be(0,
            "ordinary traversal remains closed while sparse physical state is absent");
        structuralTargets.Should().ContainSingle().Which.Should().Be(
            Address(east),
            "component composition follows authored structural state while dormant");
    }

    [Fact]
    public void ClosedStructuralScope_ShouldHideResolvedNativeNeighbors()
    {
        VoxelIndex source = default;
        VoxelIndex east = new(1, 0, 0);
        using TrailblazerWorldContext context = CreateContext(
            CreateRectangularConfiguration(GridStorageKind.Dense),
            new[] { source, east },
            new[] { source, east });
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationWorldGraph graph = lease.Graph;
        graph.TryGetSurfaceComponent(
                Address(source),
                TraversalMedium.Solid,
                out NavigationSurfaceComponentKey component,
                out _)
            .Should().BeTrue();
        NavigationWorldGraph closed = graph.WithClosedStructuralComponents(
            NavigationSurfaceComponentKeySet.Empty.Add(component),
            closeAllStructuralComponents: false,
            graph.GraphVersion + 1);
        closed.IsSurfaceAddressClosed(Address(east), TraversalMedium.Solid).Should().BeTrue();
        var edges = new NavigationNativeSurfaceEdgeEnumerator(
            closed,
            mapOrdinal: 0,
            closed.GetInstance(0),
            source);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        int steps = 16;
        int edgeCount = 0;
        NavigationSurfaceEdgeAdvanceStatus status;
        do
        {
            status = edges.AdvanceOne(meter, ref steps);
            if (status == NavigationSurfaceEdgeAdvanceStatus.Edge)
                edgeCount++;
        }
        while (status != NavigationSurfaceEdgeAdvanceStatus.Complete);

        edgeCount.Should().Be(0,
            "closed component state must suppress edges even though both node refs still resolve");
    }

    [Fact]
    public void ClosedSourceEnumeration_ShouldCompleteWithoutConsumingMaintenanceEdgeBudget()
    {
        VoxelIndex sourceIndex = default;
        var east = new VoxelIndex(1, 0, 0);
        using TrailblazerWorldContext context = CreateContext(
            CreateRectangularConfiguration(GridStorageKind.Dense),
            new[] { sourceIndex, east },
            new[] { sourceIndex, east });
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationWorldGraph graph = lease.Graph;
        NavigationNodeRef source = Resolve(graph, sourceIndex);
        graph.TryGetSurfaceComponent(
                Address(sourceIndex),
                TraversalMedium.Solid,
                out NavigationSurfaceComponentKey component,
                out _)
            .Should().BeTrue();
        NavigationWorldGraph closed = graph.WithClosedStructuralComponents(
            NavigationSurfaceComponentKeySet.Empty.Add(component),
            closeAllStructuralComponents: false,
            graph.GraphVersion + 1);
        NavigationNativeSurfaceEdgeEnumerator edges =
            closed.EnumerateNativeSurfaceEdges(source);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        int edgeSteps = 16;

        edges.AdvanceOne(meter, ref edgeSteps)
            .Should().Be(NavigationSurfaceEdgeAdvanceStatus.Complete,
                "a real source in a closed component has no traversable native enumerator");
        meter.SurfaceComponentEdges.Should().Be(0);
        edgeSteps.Should().Be(16);
        ReadTargets(graph, source).Should().ContainSingle()
            .Which.Should().Be(Address(east),
            "closing the derived graph must not mutate the published source graph");
    }

    [Fact]
    public void SuppressedSourceStructuralEnumeration_ShouldCompleteWithoutConsumingEdgeBudget()
    {
        VoxelIndex sourceIndex = default;
        var east = new VoxelIndex(1, 0, 0);
        using TrailblazerWorldContext context = CreateContext(
            CreateRectangularConfiguration(GridStorageKind.Dense),
            new[] { sourceIndex, east },
            new[] { sourceIndex, east });
        using NavigationWorldGraphLease published =
            context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef publishedSource = Resolve(published.Graph, sourceIndex);
        ReadTargets(published.Graph, publishedSource).Should().ContainSingle()
            .Which.Should().Be(Address(east));

        CommitCellOverlay(context, NavigationCellOverlayOperation.Suppress(sourceIndex));

        using NavigationWorldGraphLease suppressed =
            context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef suppressedSource = Resolve(suppressed.Graph, sourceIndex);
        NavigationNativeSurfaceEdgeEnumerator edges =
            suppressed.Graph.EnumerateStructuralNativeSurfaceEdges(suppressedSource);
        var meter = new MaintenanceWorkMeter(
            TrailblazerWorldContextSettings.Default.MaintenanceBudget);
        int edgeSteps = 16;

        edges.AdvanceOne(meter, ref edgeSteps)
            .Should().Be(NavigationSurfaceEdgeAdvanceStatus.Complete,
                "a published suppression removes the source's structural cell before edge scanning");
        meter.SurfaceComponentEdges.Should().Be(0);
        edgeSteps.Should().Be(16);
        ReadTargets(published.Graph, publishedSource).Should().ContainSingle()
            .Which.Should().Be(Address(east),
                "the earlier immutable snapshot must retain its authored source edge");
    }

    [Fact]
    public void DenseAndSparsePhysicalStorage_ShouldProduceEquivalentEdges()
    {
        VoxelIndex[] cells = CreateRectangularCells();
        using TrailblazerWorldContext dense = CreateContext(
            CreateRectangularConfiguration(GridStorageKind.Dense),
            cells,
            cells);
        using TrailblazerWorldContext sparse = CreateContext(
            CreateRectangularConfiguration(GridStorageKind.Sparse),
            cells,
            cells);
        using NavigationWorldGraphLease denseLease = dense.Pathing.TryAcquireNavigationGraph()!;
        using NavigationWorldGraphLease sparseLease = sparse.Pathing.TryAcquireNavigationGraph()!;
        VoxelIndex center = new(1, 0, 1);

        ReadTargets(denseLease.Graph, Resolve(denseLease.Graph, center)).Should().Equal(
            ReadTargets(sparseLease.Graph, Resolve(sparseLease.Graph, center)));
    }

    [Fact]
    public void NativeSurfaceEdges_ShouldOmitSparseAndSuppressedCells_AndIncludeDynamicBlockedCells()
    {
        GridConfiguration configuration = CreateRectangularConfiguration(GridStorageKind.Sparse);
        VoxelIndex center = new(1, 0, 1);
        VoxelIndex west = new(0, 0, 1);
        VoxelIndex south = new(1, 0, 0);
        VoxelIndex north = new(1, 0, 2);
        VoxelIndex east = new(2, 0, 1);
        VoxelIndex[] baked = { center, west, south, east };
        VoxelIndex[] physical = { center, south, north, east };
        using TrailblazerWorldContext context = CreateContext(configuration, baked, physical);
        CommitCellOverlay(
            context,
            NavigationCellOverlayOperation.Suppress(south),
            NavigationCellOverlayOperation.Set(north, SolidCell));
        VoxelGrid grid = context.World.ActiveGrids[0];
        grid.TryGetVoxel(east, out Voxel? eastVoxel).Should().BeTrue();
        grid.TryAddObstacle(eastVoxel!, context.World.AllocateObstacleToken()).Should().BeTrue();
        context.Simulate();
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;

        ReadTargets(lease.Graph, Resolve(lease.Graph, center)).Should().Equal(
            Address(north),
            Address(east));
        NavigationNodeRef eastNode = Resolve(lease.Graph, east);
        lease.Graph.TryGetNodeState(eastNode, out NavigationNodeState eastState).Should().BeTrue();
        eastState.IsPresent.Should().BeTrue();
        eastState.IsBlocked.Should().BeTrue();
        eastState.ObstacleCount.Should().Be(1);
    }

    [Fact]
    public void SnapshotNodeRefs_ShouldBeSmallStableValues_AndRejectForeignMissingSlots()
    {
        Unsafe.SizeOf<NavigationNodeRef>().Should().Be(8);
        default(NavigationNodeRef).IsValid.Should().BeFalse();
        var invalidOrdinal = new NavigationNodeRef(-1, 0);
        var invalidSlot = new NavigationNodeRef(0, -1);
        invalidOrdinal.IsValid.Should().BeFalse();
        invalidSlot.IsValid.Should().BeFalse();

        GridConfiguration configuration = CreateRectangularConfiguration(GridStorageKind.Dense);
        VoxelIndex center = default;
        VoxelIndex east = new(1, 0, 0);
        using TrailblazerWorldContext first = CreateContext(
            configuration,
            new[] { center, east },
            new[] { center, east });
        using TrailblazerWorldContext second = CreateContext(
            configuration,
            new[] { center },
            new[] { center });
        using NavigationWorldGraphLease firstLease = first.Pathing.TryAcquireNavigationGraph()!;
        using NavigationWorldGraphLease secondLease = second.Pathing.TryAcquireNavigationGraph()!;

        NavigationNodeRef foreign = Resolve(firstLease.Graph, east);
        NavigationNodeRef equal = new(foreign.MapOrdinal, foreign.CellSlot);
        foreign.Should().Be(equal);
        foreign.GetHashCode().Should().Be(equal.GetHashCode());
        foreign.Should().NotBe(Resolve(firstLease.Graph, center));
        secondLease.Graph.TryGetNodeAddress(foreign, out _).Should().BeFalse();
        secondLease.Graph.TryGetNodeState(foreign, out _).Should().BeFalse();
        ReadTargets(secondLease.Graph, foreign).Should().BeEmpty();
        secondLease.Graph.TryGetNodeAddress(default, out _).Should().BeFalse();
        secondLease.Graph.TryGetNodeState(new NavigationNodeRef(100, 100), out _).Should().BeFalse();
    }

    [Fact]
    public void WarmedNativeSurfaceEnumeration_ShouldAllocateZeroBytes()
    {
        GridConfiguration configuration = CreateRectangularConfiguration(GridStorageKind.Dense);
        VoxelIndex[] cells = CreateRectangularCells();
        using TrailblazerWorldContext context = CreateContext(configuration, cells, cells);
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationNodeRef source = Resolve(lease.Graph, new VoxelIndex(1, 0, 1));
        int checksum = 0;
        Action enumerate = () => checksum = ConsumeEdges(lease.Graph, source, 10_000);
        enumerate();

        long allocated = AllocationTestUtility.MeasureAllocatedBytes(enumerate);

        allocated.Should().Be(0);
        checksum.Should().NotBe(0);
    }

    [Fact]
    public void RectangularNativePortalTemplates_ShouldMatchDirectGridForgeCompilationAtMultipleCells()
    {
        GridConfiguration configuration = new(
            new Vector3d(-5, 2, -7),
            new Vector3d(7, 4, 8),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular((Fixed64)2, (Fixed64)2, (Fixed64)3));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding).Build();
        VoxelIndex[] offsets =
        {
            new(-1, 0, 0),
            new(0, 0, -1),
            new(0, 0, 1),
            new(1, 0, 0)
        };

        map.NativePortalTemplateCount.Should().Be(4);
        AssertPortalTemplatesMatchDirectCompilation(
            map,
            binding,
            offsets,
            new VoxelIndex(1, 0, 1),
            new VoxelIndex(3, 0, 3));
    }

    [Theory]
    [InlineData(HexOrientation.PointyTop)]
    [InlineData(HexOrientation.FlatTop)]
    public void HexNativePortalTemplates_ShouldMatchDirectGridForgeCompilationAtMultipleCells(
        HexOrientation orientation)
    {
        GridConfiguration configuration = new(
            new Vector3d(-8, 3, -8),
            new Vector3d(8, 5, 8),
            topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex((Fixed64)2, (Fixed64)2, orientation));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding).Build();
        VoxelIndex[] offsets =
        {
            HexDirectionUtility.GetOffset(HexDirection.QNegative),
            HexDirectionUtility.GetOffset(HexDirection.QNegativeRPositive),
            HexDirectionUtility.GetOffset(HexDirection.RNegative),
            HexDirectionUtility.GetOffset(HexDirection.RPositive),
            HexDirectionUtility.GetOffset(HexDirection.QPositiveRNegative),
            HexDirectionUtility.GetOffset(HexDirection.QPositive)
        };
        VoxelIndex first = FindHexCenter(binding);
        VoxelIndex second = FindHexCenter(binding, first);

        map.NativePortalTemplateCount.Should().Be(6);
        AssertPortalTemplatesMatchDirectCompilation(map, binding, offsets, first, second);
    }

    [Fact]
    public void PointActorReplaysBothAnchorsOfAnAuthoredBodyCrossing()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var grid = new GridConfiguration(new Vector3d(-24, 0, -24), new Vector3d(48, 0, 48),
            topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One, HexOrientation.PointyTop));
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var start = new VoxelIndex(6, 0, 5);
        var end = new VoxelIndex(5, 0, 6);
        var from = GuidedPathTestScene.Anchor(binding, start);
        var to = GuidedPathTestScene.Anchor(binding, end);
        var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        // For a point the native edge goes through the face endpoint.
        // The authored crossing through the middle is strictly shorter.
        var map = new NavigationMapBuilder("hex", binding).AddCell(start, ground).AddCell(end, ground)
            .AddConnection(new NavigationConnection("middle", start, new NavigationCellAddress("hex", end),
                from, to, Fixed64.FromFraction(3, 8), Fixed64.One)).Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("floor", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        var point = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        PathQuery Query(PathAlgorithm algorithm) => new(
            new NavigationEndpoint(from, "hex"), new NavigationEndpoint(to, "hex"), point, policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm,
            new NavigationWorkBudget(65536, 32, 128, 1024, 1024, 1024, 1024, 0, 1024, 1024, 0),
            allowTransitions: false);

        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestGuide(Query(PathAlgorithm.AStar), out var path));
        using var guide = path!.Value;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(Query(PathAlgorithm.FlowField), out var field));
        using var flow = field!.Value;
        Assert.Equal(guide.TotalCost, flow.OriginIntegrationCost);
        Assert.Equal(4, guide.StepCount);
        Assert.Equal(NavigationGuideStatus.Success, guide.TryAdvanceStep());
        Assert.Equal(NavigationGuideStatus.Success, guide.TryGetCurrentStep(out var entry));
        Assert.Equal(NavigationGuideStatus.Success, guide.TryAdvanceStep());
        Assert.Equal(NavigationGuideStatus.Success, guide.TryGetCurrentStep(out var exit));
        Assert.Equal(Vector3d.Left * Fixed64.MinIncrement, exit.Position - entry.Position);
        Assert.Equal(NavigationGuideStatus.Success, flow.TrySample(entry.Position, context.Settings.GuideSampleBudget, out var crossing));
        Assert.Equal(Vector3d.Left, crossing.Heading);
        Assert.Equal(exit.Position, crossing.Target);
        Assert.Equal(NavigationGuideStatus.Success, flow.TrySample(exit.Position, context.Settings.GuideSampleBudget, out var departure));
        Assert.Equal((to - exit.Position).Normalized, departure.Heading);
    }

    [Fact]
    public void HexNativePortalTemplate_ShouldTranslatePointAndBodyAnchorsAtRawFractionalRadius()
    {
        Fixed64 radius = Fixed64.FromRaw(4_294_967_302L);
        GridConfiguration configuration = new(
            new Vector3d(-8, 3, -20),
            new Vector3d(8, 5, -4),
            topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex(radius, (Fixed64)2, HexOrientation.PointyTop));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding).Build();
        var sourceIndex = new VoxelIndex(1, 0, 1);
        VoxelIndex offset = HexDirectionUtility.GetOffset(HexDirection.QNegativeRPositive);
        var targetIndex = new VoxelIndex(
            sourceIndex.x + offset.x,
            sourceIndex.y + offset.y,
            sourceIndex.z + offset.z);
        binding.TryGetCellPrism(sourceIndex, out GridCellPrism source).Should().BeTrue();
        binding.TryGetCellPrism(targetIndex, out GridCellPrism target).Should().BeTrue();
        GridCellGeometry.TryCreateNavigationPortal(source, target, out GridNavigationPortal direct)
            .Should().BeTrue();
        map.GetNativePortalTemplate(1)
            .TryTranslate(source.Center, out GridNavigationPortal translated)
            .Should().BeTrue();

        direct.CanonicalFacePoint.X.m_rawValue.Should().Be(-26_920_636_784L);
        direct.CanonicalFacePoint.Z.m_rawValue.Should().Be(-77_309_411_316L);
        direct.TryResolveProfile(Fixed64.MinIncrement, Fixed64.One, out var entry, out var exit)
            .Should().BeTrue();
        translated.TryResolveProfile(Fixed64.MinIncrement, Fixed64.One, out var translatedEntry, out var translatedExit)
            .Should().BeTrue();
        translatedEntry.Should().Be(entry);
        translatedExit.Should().Be(exit);
        entry.Should().NotBe(exit);
        direct.TryResolveProfile(
                Fixed64.Zero,
                Fixed64.One,
                out Vector3d sourceAnchor,
                out Vector3d targetAnchor)
            .Should().BeTrue();
        source.Contains(sourceAnchor).Should().BeTrue();
        target.Contains(targetAnchor).Should().BeTrue();
        AssertPortal(translated, direct);
    }

    [Fact]
    public void NativePortalTemplate_ShouldNotSubstituteForSaturatedFullDomainCenterSpacing()
    {
        GridConfiguration configuration = new(
            new Vector3d(-1_073_741_824, 0, 0),
            new Vector3d(1_073_741_824, 0, 0),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular(
                (Fixed64)1_073_741_824, Fixed64.One, Fixed64.One));
        configuration.TryNormalize(out _).Should().BeFalse(
            "the current GridForge coordinate domain rejects a saturated span before geometry reaches navigation");
    }

    [Theory]
    [InlineData(GridTopologyKind.RectangularPrism, HexOrientation.PointyTop, false)]
    [InlineData(GridTopologyKind.RectangularPrism, HexOrientation.PointyTop, true)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.PointyTop, false)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.PointyTop, true)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.FlatTop, false)]
    [InlineData(GridTopologyKind.HexPrism, HexOrientation.FlatTop, true)]
    public void NativePortalTemplates_ShouldPreserveCompleteGeometryAndProfileAtTranslatedCells(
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
        Vector3d[] origins =
        {
            new(-8, 3, -20),
            new(Fixed64.FromRaw(-34_359_738_355L), Fixed64.FromRaw(12_884_901_905L),
                Fixed64.FromRaw(-85_899_345_901L)),
            new(-2_000_000_000, -2_000_000_000, -2_000_000_000),
            new(2_000_000_000, 2_000_000_000, 2_000_000_000)
        };
        VoxelIndex[] sources = { new(1, 0, 1), new(2, 1, 3), new(4, 2, 4) };
        foreach (Vector3d origin in origins)
        {
            GridConfiguration configuration = new(
                origin,
                origin + new Vector3d(40, 10, 40),
                topologyKind: topology,
                topologyMetrics: metrics);
            configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
            NavigationMap map = new NavigationMapBuilder("map", binding).Build();
            foreach (VoxelIndex source in sources)
            {
                binding.TryGetCellPrism(source, out GridCellPrism sourcePrism).Should().BeTrue();
                for (int direction = 0; direction < map.NativePortalTemplateCount; direction++)
                {
                    VoxelIndex offset = NavigationMap.GetNativeSurfaceOffset(topology, direction);
                    VoxelIndex target = new(source.x + offset.x, source.y, source.z + offset.z);
                    binding.TryGetCellPrism(target, out GridCellPrism targetPrism).Should().BeTrue();
                    GridCellGeometry.TryCreateNavigationPortal(
                        sourcePrism, targetPrism, out GridNavigationPortal direct).Should().BeTrue();
                    map.GetNativePortalTemplate(direction)
                        .TryTranslate(sourcePrism.Center, out GridNavigationPortal translated)
                        .Should().BeTrue();

                    using var scope = new FluentAssertions.Execution.AssertionScope(
                        $"{topology}/{orientation}, fractional={fractional}, origin={origin}, source={source}, direction={direction}");
                    AssertPortal(translated, direct);
                    Fixed64[] radii =
                    {
                        Fixed64.Zero, Fixed64.MinIncrement, direct.MaximumHorizontalRadius,
                        direct.MaximumHorizontalRadius + Fixed64.MinIncrement
                    };
                    Fixed64[] heights =
                    {
                        Fixed64.MinIncrement, direct.MaximumBodyHeight,
                        direct.MaximumBodyHeight + Fixed64.MinIncrement
                    };
                    foreach (Fixed64 radius in radii)
                    {
                        foreach (Fixed64 bodyHeight in heights)
                        {
                            bool expected = direct.TryResolveProfile(
                                radius, bodyHeight, out Vector3d expectedSource, out Vector3d expectedTarget);
                            translated.TryResolveProfile(
                                    radius, bodyHeight, out Vector3d actualSource, out Vector3d actualTarget)
                                .Should().Be(expected);
                            actualSource.Should().Be(expectedSource);
                            actualTarget.Should().Be(expectedTarget);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void NodeState_ShouldDeriveExactBakedAndDynamicAnchors()
    {
        GridConfiguration configuration = new(
            new Vector3d(-4, 6, -8),
            new Vector3d(2, 8, -2),
            topologyKind: GridTopologyKind.RectangularPrism,
            topologyMetrics: GridTopologyMetrics.Rectangular((Fixed64)2, (Fixed64)2, (Fixed64)3),
            layout: new GridLayout(GridStorageKind.Sparse));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        VoxelIndex baked = default;
        VoxelIndex dynamic = new(1, 0, 0);
        using TrailblazerWorldContext context = CreateContext(
            configuration,
            new[] { baked },
            new[] { baked, dynamic });
        CommitCellOverlay(context, NavigationCellOverlayOperation.Set(dynamic, SolidCell));
        using NavigationWorldGraphLease lease = context.Pathing.TryAcquireNavigationGraph()!;

        AssertNodeAnchors(lease.Graph, binding, baked);
        AssertNodeAnchors(lease.Graph, binding, dynamic);
    }

    [Fact]
    public void NativePortalTemplateStorage_ShouldBeCountedOnceAndReusedBySnapshots()
    {
        GridConfiguration configuration = CreateRectangularConfiguration(GridStorageKind.Dense);
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        NavigationMap map = new NavigationMapBuilder("map", binding)
            .AddCell(default, SolidCell)
            .Build();
        var prepared = new PreparedNavigationMap(map, bakeVersion: 1);
        long expectedTemplateBytes = 24L
            + ((long)map.NativePortalTemplateCount * Unsafe.SizeOf<GridNavigationPortal>());
        long expectedPreparedBytes = 136L
            + (map.MapId.Length * sizeof(char))
            + ((long)map.Cells.Count * 96L)
            + prepared.BakedCellLookup.RetainedBytes
            + expectedTemplateBytes;

        map.NativePortalTemplateRetainedBytes.Should().Be(expectedTemplateBytes);
        prepared.RetainedBytes.Should().Be(expectedPreparedBytes);

        using TrailblazerWorldContext context = CreateContext(
            configuration,
            new[] { default(VoxelIndex) },
            new[] { default(VoxelIndex) });
        using NavigationWorldGraphLease first = context.Pathing.TryAcquireNavigationGraph()!;
        NavigationMap storageOwner = first.Graph.GetInstance(0).Map;
        CommitCellOverlay(context, NavigationCellOverlayOperation.Set(default, SolidCell));
        using NavigationWorldGraphLease second = context.Pathing.TryAcquireNavigationGraph()!;

        second.Graph.GetInstance(0).Map.Should().BeSameAs(storageOwner);
        second.Graph.GetInstance(0).PreparedMapRetainedBytes.Should().Be(prepared.RetainedBytes);
    }

    private static TrailblazerWorldContext CreateContext(
        GridConfiguration configuration,
        IReadOnlyList<VoxelIndex> authoredCells,
        VoxelIndex[] physicalCells)
    {
        TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        try
        {
            bool added = configuration.Layout.StorageKind == GridStorageKind.Sparse
                ? context.World.TryAddGrid(configuration, physicalCells, out _)
                : context.World.TryAddGrid(configuration, out _);
            added.Should().BeTrue();
            configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
            var builder = new NavigationMapBuilder("map", binding);
            for (int i = 0; i < authoredCells.Count; i++)
                builder.AddCell(authoredCells[i], SolidCell);
            var operation = new NavigationMapCommitOperation(
                new PreparedNavigationMap(builder.Build(), bakeVersion: 1),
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

    private static void CommitCellOverlay(
        TrailblazerWorldContext context,
        params NavigationCellOverlayOperation[] cells)
    {
        var operation = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[] { new NavigationMapOverlayDelta("map", cells) })),
            operationSequence: 2,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(operation).Should().BeTrue();
        while (operation.Receipt.Status == NavigationOperationStatus.Pending)
            context.Simulate();
        operation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
    }

    private static NavigationNodeRef Resolve(NavigationWorldGraph graph, VoxelIndex index)
    {
        graph.TryGetNodeRef(0, index, out NavigationNodeRef node).Should().BeTrue();
        graph.TryGetNodeAddress(node, out NavigationCellAddress address).Should().BeTrue();
        address.Should().Be(Address(index));
        return node;
    }

    private static List<NavigationCellAddress> ReadTargets(
        NavigationWorldGraph graph,
        NavigationNodeRef source)
    {
        var targets = new List<NavigationCellAddress>(6);
        NavigationNativeSurfaceEdgeEnumerator edges = graph.EnumerateNativeSurfaceEdges(source);
        while (edges.MoveNext())
        {
            edges.Current.Kind.Should().Be(NavigationGraphEdgeKind.Native);
            graph.GetNativePortal(edges.Current).IsValid.Should().BeTrue();
            graph.TryGetNodeAddress(edges.Current.Target, out NavigationCellAddress address)
                .Should().BeTrue();
            targets.Add(address);
        }
        return targets;
    }

    private static int ConsumeEdges(
        NavigationWorldGraph graph,
        NavigationNodeRef source,
        int repetitions)
    {
        int checksum = 0;
        for (int i = 0; i < repetitions; i++)
        {
            NavigationNativeSurfaceEdgeEnumerator edges = graph.EnumerateNativeSurfaceEdges(source);
            while (edges.MoveNext())
                checksum += edges.Current.Target.GetHashCode();
        }
        return checksum;
    }

    private static void AssertPortalTemplatesMatchDirectCompilation(
        NavigationMap map,
        NormalizedGridConfiguration binding,
        VoxelIndex[] offsets,
        params VoxelIndex[] sources)
    {
        for (int sourceOrdinal = 0; sourceOrdinal < sources.Length; sourceOrdinal++)
        {
            VoxelIndex source = sources[sourceOrdinal];
            binding.TryGetCellPrism(source, out GridCellPrism sourcePrism).Should().BeTrue();
            for (int direction = 0; direction < offsets.Length; direction++)
            {
                VoxelIndex offset = offsets[direction];
                var target = new VoxelIndex(
                    source.x + offset.x,
                    source.y + offset.y,
                    source.z + offset.z);
                binding.TryGetCellPrism(target, out GridCellPrism targetPrism).Should().BeTrue();
                GridCellGeometry.TryCreateNavigationPortal(
                        sourcePrism,
                        targetPrism,
                        out GridNavigationPortal direct)
                    .Should().BeTrue();
                map.GetNativePortalTemplate(direction)
                    .TryTranslate(sourcePrism.Center, out GridNavigationPortal translated)
                    .Should().BeTrue();
                AssertPortal(translated, direct);
            }
        }
    }

    private static void AssertPortal(GridNavigationPortal actual, GridNavigationPortal expected)
    {
        actual.IsValid.Should().BeTrue();
        actual.FaceKind.Should().Be(expected.FaceKind);
        actual.SourceToTarget.Should().Be(expected.SourceToTarget);
        actual.CanonicalFacePoint.Should().Be(expected.CanonicalFacePoint);
        actual.MaximumHorizontalRadius.Should().Be(expected.MaximumHorizontalRadius);
        actual.MaximumBodyHeight.Should().Be(expected.MaximumBodyHeight);
        actual.VerticalFaceSegmentStart.Should().Be(expected.VerticalFaceSegmentStart);
        actual.VerticalFaceSegmentEnd.Should().Be(expected.VerticalFaceSegmentEnd);
    }

    private static void AssertNodeAnchors(
        NavigationWorldGraph graph,
        NormalizedGridConfiguration binding,
        VoxelIndex index)
    {
        binding.TryGetCellPrism(index, out GridCellPrism prism).Should().BeTrue();
        graph.TryGetNodeState(Resolve(graph, index), out NavigationNodeState state).Should().BeTrue();
        state.Center.Should().Be(prism.Center);
        state.FootAnchor.Should().Be(new Vector3d(prism.Center.X, prism.VerticalMin, prism.Center.Z));
    }

    private static NavigationCellAddress Address(VoxelIndex index) => new("map", index);

    private static GridConfiguration CreateRectangularConfiguration(GridStorageKind storage) => new(
        Vector3d.Zero,
        new Vector3d(2, 0, 2),
        topologyKind: GridTopologyKind.RectangularPrism,
        topologyMetrics: GridTopologyMetrics.Rectangular(Fixed64.One),
        layout: new GridLayout(storage));

    private static GridConfiguration CreateHexConfiguration(
        HexOrientation orientation,
        GridStorageKind storage) => new(
        Vector3d.Zero,
        new Vector3d(6, 0, 6),
        topologyKind: GridTopologyKind.HexPrism,
        topologyMetrics: GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One, orientation),
        layout: new GridLayout(storage));

    private static VoxelIndex[] CreateRectangularCells()
    {
        var cells = new VoxelIndex[9];
        int count = 0;
        for (int x = 0; x < 3; x++)
        {
            for (int z = 0; z < 3; z++)
                cells[count++] = new VoxelIndex(x, 0, z);
        }
        return cells;
    }

    private static VoxelIndex FindHexCenter(
        NormalizedGridConfiguration binding,
        VoxelIndex excluded = default)
    {
        for (int q = 1; q < binding.Width - 1; q++)
        {
            for (int r = 1; r < binding.Length - 1; r++)
            {
                VoxelIndex candidate = new(q, 0, r);
                if (candidate.Equals(excluded))
                    continue;
                VoxelIndex[] neighborhood = CreateHexNeighborhood(candidate);
                bool valid = true;
                for (int i = 0; i < neighborhood.Length; i++)
                    valid &= binding.IsValidIndex(neighborhood[i]);
                if (valid)
                    return candidate;
            }
        }
        throw new InvalidOperationException("The test configuration has no interior hex cell.");
    }

    private static VoxelIndex[] CreateHexNeighborhood(VoxelIndex center) =>
    new[]
    {
        center,
        Offset(center, HexDirection.QNegative),
        Offset(center, HexDirection.QNegativeRPositive),
        Offset(center, HexDirection.RNegative),
        Offset(center, HexDirection.RPositive),
        Offset(center, HexDirection.QPositiveRNegative),
        Offset(center, HexDirection.QPositive)
    };

    private static VoxelIndex Offset(VoxelIndex source, HexDirection direction)
    {
        VoxelIndex offset = HexDirectionUtility.GetOffset(direction);
        return new VoxelIndex(source.x + offset.x, source.y + offset.y, source.z + offset.z);
    }
}
