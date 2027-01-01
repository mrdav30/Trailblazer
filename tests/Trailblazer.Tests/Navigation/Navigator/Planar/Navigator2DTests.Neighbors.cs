using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using SwiftCollections;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks which accepted bodies a top-down controller can discover through its steering session.</content>
public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StandaloneDiscoveryUsesTheSameStrictRangeAndIdOrderAsSpatial(bool lowerFirst)
    {
        using var context = CreateScene(false);
        using var session = Observer(context);
        var center = new Vector3d(0, 1, 0);
        var lower = new PlanarBody(1, center + Vector3d.Right * Fixed64.Quarter);
        var higher = new PlanarBody(256, center - Vector3d.Right * Fixed64.Quarter);
        Assert.True(context.World.TryGetGrid(center, out var grid));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.FindNearestNeighbor(-Fixed64.One));
        Assert.Null(session.FindNearestNeighbor(Fixed64.One));
        Assert.NotNull(grid);
        Assert.True(grid.TryAddVoxelOccupant(lowerFirst ? lower : higher));
        Assert.True(grid.TryAddVoxelOccupant(lowerFirst ? higher : lower));
        Assert.True(grid.TryAddVoxelOccupant(new PlanarBody(2, center)));
        Assert.True(grid.TryAddVoxelOccupant(new PlanarBody(3, center + Vector3d.Right * Fixed64.Eighth)
        {
            GlobalId = session.GlobalId
        }));
        Assert.True(grid.TryAddVoxelOccupant(new PlanarBody(4, center + Vector3d.Right * Fixed64.Eighth)
        {
            Radius = Fixed64.Zero
        }));
        Assert.Null(session.FindNearestNeighbor(Fixed64.Zero));
        Assert.Null(session.FindNearestNeighbor(Fixed64.Quarter));
        Assert.Same(lower, session.FindNearestNeighbor(Fixed64.One));

        // A dense cell can grow the scan buffers. Subsequent lookups reuse that capacity.
        for (int i = 5; i < 90; i++)
            Assert.True(grid.TryAddVoxelOccupant(new PlanarBody(i, higher.Position)));
        ISteeringNeighbor2D? result = null;
        void Scan() => result = session.FindNearestNeighbor(Fixed64.One);
        Scan();
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(Scan));
        Assert.Same(lower, result);
        Assert.True(grid.TryRemoveVoxelOccupant(lower));
        Assert.NotSame(lower, session.FindNearestNeighbor(Fixed64.One));
        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.FindNearestNeighbor(Fixed64.One));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, 16)]
    [InlineData(true, 16)]
    [InlineData(true, 4)]
    public void TopDownTiesAcrossScanCellsRequireTheCurrentFloorAndTicket(bool grouped, int? sparseBlockSize)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var dimensions = grouped ? new GridDimensions(8, 3, 8) : new GridDimensions(1);
        var storage = sparseBlockSize.HasValue ? GridStorageKind.Sparse : GridStorageKind.Dense;
        var grid = new GridConfiguration(new Vector3d(-8, 0, 0), new Vector3d(1, 1, 0),
            new GridLayout(dimensions, storage, sparseBlockSize));
        var below = new VoxelIndex(8, 0, 0);
        var cells = new[] { below, new VoxelIndex(7, 1, 0), new VoxelIndex(8, 1, 0), new VoxelIndex(9, 1, 0) };
        Assert.True(context.World.TryAddGrid(grid, cells, out var id));
        PublishLayer(context, new NavigationMapBuilder("plane", grid)
            .SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One).SetDefaultCell(Open).Build(), 1);

        // The tie straddles local X = 8. The grouped scan also spans both floors.
        using var observer = Observer(context);
        using var left = new Host(context, -Vector2d.Right, Fixed64.Quarter, alternateId: true);
        using var right = new Host(context, Vector2d.Right, Fixed64.Quarter);
        Step(context, left);
        Step(context, right);
        var resident = context.World.ActiveGrids[id];
        var downstairs = new PlanarBody(1, Vector3d.Right * Fixed64.Eighth)
        {
            TopDownCell = new NavigationCellAddress("plane", below)
        };
        Assert.True(resident.TryAddVoxelOccupant(downstairs));

        // A host may also register the winner in the first bucket scanned.
        // Its duplicate cannot vouch for the controller's own ticket.
        Assert.True(resident.TryGetVoxel(new VoxelIndex(7, 1, 0), out var duplicate));
        Assert.True(resident.TryAddVoxelOccupant(duplicate!, right));
        Assert.Same(right, observer.FindNearestNeighbor(Fixed64.Two));

        // Even the controller's own hit cannot prove a different address.
        var hits = new SwiftList<OccupantHit<ISteeringNeighbor2D>>();
        GridScanManager.Resident.ScanRadiusHitsInto(context.World, Vector2d.Zero, Fixed64.Two,
            hits, new GridScanScratch(), Fixed64.One, occupant => occupant == right);
        Assert.Equal(2, hits.Count);
        Assert.All(hits, hit => Assert.False(right.OwnsRegistration(context.World, duplicate!.WorldIndex, hit)));

        // Re-registering the same body externally must not revive the controller's retired ticket.
        Assert.True(resident.TryGetVoxel(new VoxelIndex(9, 1, 0), out var cell));
        Assert.True(resident.TryRemoveVoxelOccupant(cell!, right));
        Assert.True(resident.TryAddVoxelOccupant(cell!, right));
        Assert.Same(left, observer.FindNearestNeighbor(Fixed64.Two));
        Assert.True(resident.TryRemoveVoxelOccupant(duplicate!, right));
        Assert.True(resident.TryRemoveVoxelOccupant(cell!, right));
    }

    [Fact]
    public void AHostBodyMustMatchTheLiveMapLayerPrismAndTicket()
    {
        using var context = CreateScene(false);
        using var session = Observer(context);
        var body = new PlanarBody(1, new Vector3d(Fixed64.Quarter, Fixed64.One, Fixed64.Zero));
        using var other = CreateScene(false);
        Assert.True(other.World.TryGetGrid(body.Position, out var foreign));
        Assert.True(foreign!.TryAddVoxelOccupant(body));
        Assert.Null(session.FindNearestNeighbor(Fixed64.Two));
        Assert.True(context.World.TryGetGrid(body.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(body));
        foreach (var cell in new NavigationCellAddress?[]
        {
            null, new("Plane", Cell(0, 0).Index), new("plane", new VoxelIndex(1, 0, 1)),
            Cell(99, 0), Cell(1, 0)
        })
        {
            body.TopDownCell = cell;
            Assert.Null(session.FindNearestNeighbor(Fixed64.Two));
        }
        body.TopDownCell = Cell(0, 0);
        body.Position += Vector3d.Up * Fixed64.Quarter;
        Assert.Null(session.FindNearestNeighbor(Fixed64.Two));
        body.Position -= Vector3d.Up * Fixed64.Quarter;
        Assert.Same(body, session.FindNearestNeighbor(Fixed64.Two));
        body.Position += Vector3d.Right;
        body.TopDownCell = Cell(1, 0);
        Assert.Null(session.FindNearestNeighbor(Fixed64.Two));
        body.Position -= Vector3d.Right;
        body.TopDownCell = Cell(0, 0);

        Assert.True(context.Pathing.Admit(new NavigationMapRemoveOperation("plane", 3, context.FrameCount + 1)));
        for (int i = 0; i < 8; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        Assert.Null(session.FindNearestNeighbor(Fixed64.Two));
        PublishLayer(context, new NavigationMapBuilder("plane", grid!.Configuration)
            .SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Zero).SetDefaultCell(Open).Build(), 4, 2);
        Assert.Null(session.FindNearestNeighbor(Fixed64.Two));
    }

    [Fact]
    public void ReplacingTheBoundLayerAtTheSameHeightDoesNotRetargetAnObserver()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(1, 1, 0));
        Assert.True(context.World.TryAddGrid(grid, out var id));
        var resident = context.World.ActiveGrids[id];
        PublishLayer(context, Layer(0), 1);
        using var observer = Observer(context);
        var peer = new PlanarBody(1, new Vector3d(Fixed64.One, Fixed64.Half, Fixed64.Zero));
        var range = Fixed64.Two;
        Register(0);
        Assert.Same(peer, observer.FindNearestNeighbor(range));
        Assert.True(context.Pathing.Admit(new NavigationMapRemoveOperation("plane", 2, context.FrameCount + 1)));
        for (int i = 0; i < 8; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        PublishLayer(context, Layer(1), 3, 2);
        Register(1);
        Assert.Null(observer.FindNearestNeighbor(range));
        using var current = Observer(context);
        Assert.Same(peer, current.FindNearestNeighbor(range));

        NavigationMap Layer(int y) => new NavigationMapBuilder("plane", grid)
            .SetPlanarLayer(NavigationMode2D.TopDown, y, Fixed64.Half).SetDefaultCell(Open).Build();

        void Register(int y)
        {
            var cell = new NavigationCellAddress("plane", new VoxelIndex(1, y, 0));
            peer.TopDownCell = cell;
            Assert.True(resident.TryGetVoxel(cell.Index, out var voxel));
            Assert.True(resident.TryAddVoxelOccupant(voxel!, peer));
        }
    }

    private static NavSteering2D Observer(TrailblazerWorldContext context) =>
        new(context, "plane", null,
            new NavigationMotionResult2D(new NavigationPose2D(Vector2d.Zero, Fixed64.Zero), NavigationSupportStatus.NotApplicable),
            new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
                default, default, default, default, TraversalMedia.Solid, TraversalCapability.None));

    private sealed class PlanarBody(int id, Vector3d position) : ISteeringNeighbor2D
    {
        public Guid GlobalId { get; init; } = new(id, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        public byte OccupantGroupId => 1;
        public Vector3d Position { get; set; } = position;
        public Vector2d Velocity => Vector2d.Zero;
        public Fixed64 Radius { get; init; } = Fixed64.Quarter;
        public NavigationCellAddress? TopDownCell { get; set; } = Cell(0, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchDiscoveryUsesThePreviousCommitUntilMotionIsResolved(bool preparePeerFirst)
    {
        using var context = CreateScene(false);
        using var observer = new Host(context, Vector2d.Forward, Fixed64.Quarter);
        using var peer = new Host(context, new Vector2d(1, 1), Fixed64.Quarter, alternateId: true,
            speed: (Fixed64)16, modules: NavigatorModules.Motor);
        Step(context, observer);
        Step(context, peer);
        var steering = observer.Steering!;
        var near = Fixed64.One + Fixed64.Half;
        var start = Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, peer));

        context.Simulate();
        if (preparePeerFirst)
            peer.Simulate(Vector2d.Right);
        Assert.Same(peer, steering.FindNearestNeighbor(near));
        observer.Simulate();
        if (!preparePeerFirst)
            peer.Simulate(Vector2d.Right);
        Assert.Equal(new Vector2d(2, 1), peer.Request.Target.Center);
        peer.Accept(peer.Request.Target.Center);
        observer.Accept(observer.Request.Target.Center);
        var before = TestRequire.NotNull(steering.FindNearestNeighbor(near));
        Assert.Same(peer, before);
        Assert.Equal(Cell(1, 1), before.TopDownCell);
        Assert.Equal(Fixed64.Quarter, before.Radius);
        Assert.Equal(new Vector3d(1, 1, 1), before.Position);
        Assert.Equal(Vector2d.Zero, before.Velocity);
        Assert.Equal(start, Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, peer)));
        observer.LateSimulate();
        peer.LateSimulate();
        context.LateSimulate();

        Assert.Null(steering.FindNearestNeighbor(near));
        var after = TestRequire.NotNull(steering.FindNearestNeighbor(Fixed64.Three));
        Assert.Same(peer, after);
        Assert.Equal(Cell(2, 1), after.TopDownCell);
        Assert.Equal(new Vector3d(2, 1, 1), after.Position);
        Assert.Equal(Vector2d.Right * context.InvDeltaTime, after.Velocity);
        Assert.Equal(Cell(2, 1).Index, Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, peer)).VoxelIndex);

        context.Simulate();
        peer.Simulate(Vector2d.Right);
        peer.Accept(peer.Pose.Center);
        peer.LateSimulate();
        context.LateSimulate();
        Assert.Equal(NavigationStepOutcome.Blocked, peer.LastStepOutcome);
        Assert.Same(peer, steering.FindNearestNeighbor(Fixed64.Three));
        Assert.Equal(Vector2d.Zero, peer.Velocity);
    }

    [Fact]
    public void FullDestinationHidesTheAcceptedPeerUntilAStationaryRetryAcquiresItsTicket()
    {
        using var context = CreateScene(false);
        using var observer = new Host(context, Vector2d.Forward, Fixed64.Quarter);
        using var peer = new Host(context, new Vector2d(1, 1), Fixed64.Quarter, alternateId: true);
        Step(context, observer);
        Step(context, peer);
        var steering = observer.Steering!;
        Assert.Same(peer, steering.FindNearestNeighbor(Fixed64.Three));
        var (grid, target) = TestRequire.GridAndVoxelAt(context, new Vector3d(2, 1, 1));
        var blocker = OccupancyFixture.Fill(grid, target);

        context.Simulate();
        peer.Simulate();
        peer.Accept(new Vector2d(2, 1));
        peer.LateSimulate();
        context.LateSimulate();
        Assert.Equal(Cell(2, 1), peer.LastCommittedCell?.Address);
        Assert.Null(((ISteeringNeighbor2D)peer).TopDownCell);
        Assert.Empty(GridOccupantManager.GetOccupiedIndices(context.World, peer));
        Assert.Null(steering.FindNearestNeighbor(Fixed64.Three));

        Assert.True(grid.TryRemoveVoxelOccupant(target, blocker));
        Step(context, peer);
        Assert.Equal(target.WorldIndex, Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, peer)));
        Assert.Same(peer, steering.FindNearestNeighbor(Fixed64.Three));
    }

    [Fact]
    public void AReissuedTicketAtTheSameCellDoesNotReviveTheControllersRegistration()
    {
        using var context = CreateScene(false);
        using var observer = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        using var peer = new Host(context, Vector2d.Right, Fixed64.Quarter, alternateId: true);
        Step(context, observer);
        Step(context, peer);
        var steering = observer.Steering!;
        var retired = peer.Steering!;
        Assert.Same(peer, steering.FindNearestNeighbor(Fixed64.Two));
        var (grid, cell) = TestRequire.GridAndVoxelAt(context, new Vector3d(1, 1, 0));
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, peer, cell.WorldIndex, out var owned));
        Assert.True(GridOccupantManager.TryRemoveVoxelOccupant(context.World, cell.WorldIndex, peer, owned));
        Assert.True(grid.TryAddVoxelOccupant(cell, peer, out var foreign));
        Assert.NotEqual(owned, foreign);
        Assert.Null(steering.FindNearestNeighbor(Fixed64.Two));
        Step(context, peer);
        Assert.Null(steering.FindNearestNeighbor(Fixed64.Two));

        // The host still owns the replacement registration even after controller disposal.
        peer.Dispose();
        Assert.True(grid.TryGetVoxelOccupant(cell, foreign, out var occupant));
        Assert.Same(peer, occupant);
        Assert.Null(steering.FindNearestNeighbor(Fixed64.Two));
        Assert.True(GridOccupantManager.TryRemoveVoxelOccupant(context.World, cell.WorldIndex, peer, foreign));
        using var replacement = new Host(context, Vector2d.Right, Fixed64.Quarter, alternateId: true);
        Assert.Equal(peer.GlobalId, replacement.GlobalId);
        Step(context, replacement);
        Assert.Same(replacement, steering.FindNearestNeighbor(Fixed64.Two));
        Assert.Throws<ObjectDisposedException>(() => retired.FindNearestNeighbor(Fixed64.Two));
    }

    [Fact]
    public void AConnectedSeamOnlyExposesGroupPeersAfterTheyShareAnAcceptedMap()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var west = new GridConfiguration(Vector3d.Zero, new Vector3d(1, 1, 0));
        var east = new GridConfiguration(new Vector3d(2, 0, 0), new Vector3d(3, 1, 0));
        Assert.True(context.World.TryAddGrid(west, out _));
        Assert.True(context.World.TryAddGrid(east, out _));
        Assert.True(context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)));
        PublishLayer(context, new NavigationMapBuilder("plane", west)
            .SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One).SetDefaultCell(Open).Build(), 2);
        PublishLayer(context, new NavigationMapBuilder("east", east)
            .SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One).SetDefaultCell(Open).Build(), 3);
        using var observer = new Host(context, Vector2d.Right, Fixed64.Quarter);
        using var peer = new Host(context, new Vector2d(2, 0), Fixed64.Quarter, alternateId: true);
        Step(context, observer);
        Step(context, peer);
        Assert.Equal("plane", observer.LastCommittedCell?.Address.MapId);
        Assert.Equal("east", peer.LastCommittedCell?.Address.MapId);
        var goal = new NavigationCellAddress("east", new VoxelIndex(1, 1, 0));
        Assert.Equal(NavigationGuideStatus.Success,
            observer.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.AStar, Budget, groupId: 7));
        Assert.Equal(NavigationGuideStatus.Success,
            peer.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.AStar, Budget, groupId: 7));
        Assert.Null(observer.Steering!.FindNearestNeighbor(Fixed64.Three));
        Assert.Null(peer.Steering!.FindNearestNeighbor(Fixed64.Three));

        // Discovery changes on entry to the sector, independently of the formation's final slot.
        for (int i = 0; i < 16 && observer.LastCommittedCell?.Address.MapId != "east"; i++)
            Step(context, observer);
        Assert.Equal("east", observer.LastCommittedCell?.Address.MapId);
        Assert.NotEqual(observer.Pose.Center, peer.Pose.Center);
        Assert.Same(peer, observer.Steering.FindNearestNeighbor(Fixed64.Three));
        Assert.Same(observer, peer.Steering.FindNearestNeighbor(Fixed64.Three));
    }

    [Fact]
    public void SideViewOccupancyIsInvisibleToTopDownSteeringAtTheSameElevation()
    {
        using var context = CreateScene(false);
        var side = new GridConfiguration(new Vector3d(6, 0, -1), new Vector3d(7, 1, 2));
        Assert.True(context.World.TryAddGrid(side, out _));
        PublishLayer(context, new NavigationMapBuilder("side", side)
            .SetPlanarLayer(NavigationMode2D.SideView, 1, Fixed64.One).SetDefaultCell(Open).Build(), 3);
        using var observer = new Host(context, new Vector2d(4, 0), Fixed64.Quarter);
        using var peer = new SideViewNeighbor(context);
        Step(context, observer);
        context.Simulate();
        peer.Simulate();
        peer.LateSimulate();
        context.LateSimulate();
        Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, peer));
        Assert.Equal(new Vector3d(6, 1, 0), ((IVoxelOccupant)peer).Position);
        Assert.Null(((ISteeringNeighbor2D)peer).TopDownCell);
        Assert.Null(peer.Steering!.FindNearestNeighbor(Fixed64.Three));
        Assert.Null(observer.Steering!.FindNearestNeighbor(Fixed64.Three));
    }

    private sealed class SideViewNeighbor(TrailblazerWorldContext context) : Navigator2D(
        context, "side", null, new NavigationPose2D(new Vector2d(6, 0), Fixed64.Zero),
        new NavigationAgentProfile2D(NavigationMode2D.SideView, Fixed64.Quarter, Fixed64.Half,
            Fixed64.Quarter, Fixed64.Half, Fixed64.Half, TraversalMedia.Solid, TraversalCapability.None),
        NavigationMotorSettings2D.SideView((Fixed64)4, (Fixed64)4))
    {
        protected override void SubmitMotionTarget(in NavigationMotionRequest2D request) { }
        protected override NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request) =>
            new(Pose, NavigationSupportStatus.NoSupport);
    }
}
