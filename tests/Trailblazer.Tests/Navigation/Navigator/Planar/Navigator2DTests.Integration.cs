using System.Collections.Generic;
using FixedMathSharp;
using FluentAssertions;
using GridForge;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void BankBoundNavigatorRequiresItsOwnPlanarFloorAcrossASpatialBridge(PathAlgorithm algorithm)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var banks = new GridConfiguration(Vector3d.Zero, Vector3d.Right * 2,
            layout: new GridLayout(GridForge.Grids.Storage.GridStorageKind.Sparse));
        var deck = new GridConfiguration(Vector3d.Right, Vector3d.Right);
        VoxelIndex gap = new VoxelIndex(1, 0, 0);
        VoxelIndex east = new VoxelIndex(2, 0, 0);
        context.World.TryRegisterGrid(new GridRegistrationDefinition(banks, "shore"),
            new[] { default(VoxelIndex), east }, out ushort shore).Should().BeTrue();
        context.World.TryRegisterGrid(new GridRegistrationDefinition(deck, "bridge", 5), out ushort bridge).Should().BeTrue();
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)).Should().BeTrue();
        PublishLayer(context, new NavigationMapBuilder("plane", banks).BindGridName("shore")
            .SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Zero).SetDefaultCell(Open).Build(), 2);
        PublishLayer(context, new NavigationMapBuilder("spatial-deck", deck).BindGridName("bridge")
            .SetDefaultCell(Open).Build(), 3);
        context.World.PickPhysicalCell(Vector3d.Right, out var winner, out _)
            .Should().Be(GridForge.Grids.Topology.GridPhysicalPickStatus.Present);
        winner!.GridIndex.Should().Be(bridge);

        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var destination = new NavigationCellAddress("plane", east);
        navigator.ApplyGuidedTrekRequest(destination, Policy.Key, algorithm, Budget).Should().Be(NavigationGuideStatus.NoPath);
        navigator.Pose.Center.Should().Be(Vector2d.Zero);

        // Keep the physical winner in place. Only the bank's own local middle address changes.
        context.World.ActiveGrids[shore].TryAddVoxel(gap, out _).Should().BeTrue();
        for (int i = 0; i < 16; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        navigator.ApplyGuidedTrekRequest(destination, Policy.Key, algorithm, Budget).Should().Be(NavigationGuideStatus.Success);
        var occupied = new List<VoxelIndex>();
        for (int i = 0; i < 16 && !navigator.HasArrived; i++)
        {
            Step(context, navigator);
            WorldVoxelIndex exact = Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, navigator));
            exact.GridIndex.Should().Be(shore);
            occupied.Add(exact.VoxelIndex);
        }
        occupied.Should().Contain(gap);
        navigator.HasArrived.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(destination);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    public void ScheduledGuideRejoinsMovedOriginThroughTheFairTurnEvenAfterModeChange(PathAlgorithm algorithm,
        bool movedOntoAnchor)
    {
        using var context = CreateScene(portal: false);
        var offset = new Vector2d(Fixed64.Zero, Fixed64.Quarter);
        Vector2d initial = movedOntoAnchor ? offset : Vector2d.Zero;
        using var navigator = new Host(context, initial, Fixed64.Quarter);
        if (movedOntoAnchor)
            navigator.ConfigurePathRechecks(1, 0);
        navigator.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        navigator.ApplyGuidedTrekRequest(Cell(4, 0), Policy.Key, algorithm, Budget).Should().Be(NavigationGuideStatus.Pending);
        navigator.Simulate();
        navigator.Request.Target.Center.Should().Be(initial);
        Vector2d moved = movedOntoAnchor ? Vector2d.Zero : offset;
        navigator.Accept(moved);
        navigator.LateSimulate();
        navigator.Velocity.Should().Be((moved - initial) * (Fixed64)16);
        var scheduler = context.Guides.Scheduler;
        bool switched = false;
        bool rejoined = false;
        for (int i = 0; i < 128 && !navigator.HasArrived; i++)
        {
            context.Simulate();
            navigator.Simulate();
            if (!switched && scheduler.RetainedValidationInterestCount > 0)
            {
                navigator.Request.Target.Center.Should().Be(moved);
                navigator.Steering!.IsAwaitingGuidance.Should().BeTrue();
            }
            if (navigator.Request.Target.Center != navigator.Pose.Center)
                navigator.Steering!.IsAwaitingGuidance.Should().BeFalse();
            navigator.Accept(navigator.Request.Target.Center);
            navigator.LateSimulate();
            context.LateSimulate();
            if (!switched && scheduler.RetainedValidationInterestCount > 0)
            {
                navigator.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
                scheduler.RetainedValidationInterestCount.Should().Be(1);
                switched = true;
            }
            if (switched && navigator.Pose.Center == Vector2d.Zero)
                rejoined = true;
        }
        switched.Should().BeTrue();
        rejoined.Should().BeTrue();
        navigator.HasArrived.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(Cell(4, 0));
        scheduler.RetainedValidationInterestCount.Should().Be(0);
    }

    [Fact]
    public void ChangingAcquisitionModeCancelsQueuedInterestAndPreservesIntent()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        navigator.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        navigator.ApplyGuidedTrekRequest(Cell(0, 1), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Pending);
        navigator.ConfigureAcquisitionMode(NavigationAcquisitionMode.Immediate);
        for (int i = 0; i < 10 && !navigator.HasArrived; i++)
            Step(context, navigator);
        navigator.HasArrived.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(Cell(0, 1));
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void GuideCommitsOccupancyAcrossAMapSeam(PathAlgorithm algorithm, bool removeOriginMap)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var west = new GridConfiguration(new Vector3d(0, 0, 0), new Vector3d(1, 1, 0));
        var east = new GridConfiguration(new Vector3d(2, 0, 0), new Vector3d(3, 1, 0));
        context.World.TryAddGrid(west, out _).Should().BeTrue();
        context.World.TryAddGrid(east, out var easternIndex).Should().BeTrue();
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)).Should().BeTrue();
        PublishLayer(context, new NavigationMapBuilder("plane", west).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One)
            .SetDefaultCell(Open).Build(), 2);
        PublishLayer(context, new NavigationMapBuilder("east", east).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One)
            .SetDefaultCell(Open).Build(), 3);
        var destination = new NavigationCellAddress("east", new VoxelIndex(1, 1, 0));
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var entries = new List<string>();
        navigator.CommittedCellChanged += state => { if (state.HasValue) entries.Add(state.Value.Address.MapId); };
        navigator.ApplyGuidedTrekRequest(destination, Policy.Key, algorithm, Budget).Should().Be(NavigationGuideStatus.Success);
        for (int i = 0; i < 16 && !navigator.HasArrived; i++)
            Step(context, navigator);
        navigator.HasArrived.Should().BeTrue();
        navigator.GuideCost.Should().Be((Fixed64)3);
        navigator.LastCommittedCell!.Value.Address.Should().Be(destination);
        Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, navigator)).GridIndex.Should().Be(easternIndex);
        entries.Should().Equal("plane", "plane", "east", "east");

        if (removeOriginMap)
        {
            var removal = new NavigationMapRemoveOperation("plane", 4, context.FrameCount + 1);
            context.Pathing.Admit(removal).Should().BeTrue();
            for (int i = 0; i < 8; i++)
                Step(context, navigator);
            removal.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
            navigator.LastCommittedCell!.Value.Address.Should().Be(destination);
            PublishLayer(context, new NavigationMapBuilder("plane", west)
                .SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Zero).SetDefaultCell(Open).Build(), 5, bakeVersion: 2);
            Step(context, navigator);
            navigator.LastCommittedCell!.Value.Address.Should().Be(destination);
            var eastOrigin = new NavigationCellAddress("east", new VoxelIndex(0, 1, 0));
            navigator.ApplyGuidedTrekRequest(eastOrigin, Policy.Key, algorithm, Budget).Should().Be(NavigationGuideStatus.Success);
            for (int i = 0; i < 8 && !navigator.HasArrived; i++)
                Step(context, navigator);
            navigator.HasArrived.Should().BeTrue();
            navigator.LastCommittedCell!.Value.Address.Should().Be(eastOrigin);
            return;
        }

        if (algorithm == PathAlgorithm.FlowField)
        {
            var removal = new NavigationMapRemoveOperation("east", 4, context.FrameCount + 1);
            context.Pathing.Admit(removal).Should().BeTrue();
            for (int i = 0; i < 8; i++)
                context.Simulate();
            removal.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
            navigator.ApplyGuidedTrekRequest(new NavigationCellAddress("plane", new VoxelIndex(0, 1, 0)), Policy.Key,
                algorithm, Budget).Should().Be(NavigationGuideStatus.InvalidStart);
            PublishLayer(context, new NavigationMapBuilder("east", east)
                .SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One).SetDefaultCell(Open).Build(), 5, bakeVersion: 2);
        }

        navigator.ApplyGuidedTrekRequest(new NavigationCellAddress("plane", new VoxelIndex(0, 1, 0)), Policy.Key,
            algorithm, Budget).Should().Be(NavigationGuideStatus.Success);
        for (int i = 0; i < 16 && !navigator.HasArrived; i++)
            Step(context, navigator);
        navigator.HasArrived.Should().BeTrue();
        navigator.Pose.Center.Should().Be(Vector2d.Zero);
    }

    [Fact]
    public void StationaryRetryFollowsTheAcceptedMapAcrossASeamAndGridReplacement()
    {
        using var context = CreateScene(portal: false);
        var east = new GridConfiguration(new Vector3d(6, 0, -1), new Vector3d(7, 1, 2));
        Assert.True(context.World.TryAddGrid(east, out var index));
        PublishLayer(context, new NavigationMapBuilder("east", east)
            .SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One).SetDefaultCell(Open).Build(), 3);
        using var navigator = new Host(context, new Vector2d(4, 0), Fixed64.Quarter);
        var entries = new List<NavigationCellAddress?>();
        navigator.CommittedCellChanged += cell => entries.Add(cell?.Address);
        Step(context, navigator);
        var goal = new NavigationCellAddress("east", new VoxelIndex(0, 1, 1));
        var first = EnterThenRetry(index);

        Assert.True(context.World.TryRemoveGrid(index));
        Assert.True(context.World.TryAddGrid(east, out var replacement));
        for (int i = 0; i < 8; i++) { context.Simulate(); context.LateSimulate(); }
        Assert.NotEqual(first, EnterThenRetry(replacement));
        entries.Should().Equal(Cell(4, 0), goal);

        OccupantTicket EnterThenRetry(ushort gridIndex)
        {
            var grid = TestRequire.Grid(context, gridIndex);
            var target = TestRequire.Created(grid.TryGetVoxel(goal.Index, out var voxel), voxel);
            var blocker = OccupancyFixture.Fill(grid, target);
            context.Simulate();
            navigator.Simulate(Vector2d.Zero);
            navigator.Accept(new Vector2d(6, 0));
            navigator.LateSimulate();
            context.LateSimulate();
            Assert.Equal(goal, navigator.LastCommittedCell?.Address);
            Assert.Empty(GridOccupantManager.GetOccupiedIndices(context.World, navigator));
            Assert.True(grid.TryRemoveVoxelOccupant(target, blocker));
            Step(context, navigator);
            Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, target.WorldIndex, out var ticket));
            return ticket;
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(9, 1200000000)]
    public void ReplacementAcquiresTheFormationSlotBeforeTheFirstStep(int previousGroup, int origin = 0)
    {
        using var context = CreateScene(portal: false, origin: origin);
        using var left = new Host(context, new Vector2d(origin, 1), Fixed64.Quarter);
        // With two members the offset is 5/8. Counting the old slot a second
        // time gives 5/12 and would round the actor back onto the common goal.
        var peer = new Vector2d(origin + Fixed64.FromFraction(5, 4), Fixed64.One);
        using var right = new Host(context, peer, Fixed64.Quarter, alternateId: true);
        Join(left, previousGroup);
        Join(right, previousGroup);
        Join(right, 9);
        Join(left, 9);
        // The common goal costs three. A replacement must acquire its own slot immediately.
        left.GuideCost.Should().Be((Fixed64)2);
        Step(context, left);
        left.GuideCost.Should().Be((Fixed64)2);

        static void Join(Host actor, int group) =>
            actor.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, PathAlgorithm.AStar, Budget, group)
                .Should().Be(NavigationGuideStatus.Success);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovementGroupUsesDistinctCertifiedFormationCellsAndReleasesMembership(bool restore)
    {
        using var context = CreateScene(portal: false);
        using var left = new Host(context, new Vector2d(0, 1), Fixed64.Quarter);
        using var right = new Host(context, new Vector2d(2, 1), Fixed64.Quarter, alternateId: true);
        left.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, PathAlgorithm.AStar, Budget, groupId: 9)
            .Should().Be(NavigationGuideStatus.Success);
        right.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, PathAlgorithm.FlowField, Budget, groupId: 9)
            .Should().Be(NavigationGuideStatus.Success);
        if (restore)
        {
            var first = SerializationUtility.SerializeRecord(left, false);
            var second = SerializationUtility.SerializeRecord(right, false);
            left.CancelGuidance();
            right.CancelGuidance();
            SerializationUtility.PopulateRecord(left, first, false);
            SerializationUtility.PopulateRecord(right, second, false);
            // Neither has stepped. Cancelling one restored ID must not detach the other's group.
            left.CancelGuidance();
            left.ApplyGuidedTrekRequest(Cell(3, 1), Policy.Key, PathAlgorithm.AStar, Budget, groupId: 9)
                .Should().Be(NavigationGuideStatus.Success);
        }
        left.MovementGroupId.Should().Be(9);
        right.MovementGroupId.Should().Be(9);
        CompleteJourneys(context, left, right, frameLimit: 20);
        left.LastCommittedCell!.Value.Address.Should().Be(Cell(2, 1));
        right.LastCommittedCell!.Value.Address.Should().Be(Cell(4, 1));
        left.MovementGroupId.Should().Be(-1);
        right.MovementGroupId.Should().Be(-1);
    }

    private static void CompleteJourneys(TrailblazerWorldContext context, Host left, Host right, int frameLimit)
    {
        for (int i = 0; i < frameLimit && (!left.HasArrived || !right.HasArrived); i++)
        {
            context.Simulate();
            left.Simulate();
            right.Simulate();
            left.Accept(left.Request.Target.Center);
            right.Accept(right.Request.Target.Center);
            left.LateSimulate();
            right.LateSimulate();
            context.LateSimulate();
        }
        Assert.True(left.HasArrived);
        Assert.True(right.HasArrived);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuidedOccupancyKeepsItsMapAtCoincidentLayerFaces(bool fullDestination)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var below = new GridConfiguration(Vector3d.Zero, new Vector3d(1, 0, 0));
        var above = new GridConfiguration(new Vector3d(0, 1, 0), new Vector3d(1, 1, 0));
        context.World.TryAddGrid(below, out var lowerIndex).Should().BeTrue();
        context.World.TryAddGrid(above, out _).Should().BeTrue();
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)).Should().BeTrue();
        PublishLayer(context, new NavigationMapBuilder("above", above)
            .SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Half).SetDefaultCell(Open).Build(), 2);
        PublishLayer(context, new NavigationMapBuilder("plane", below)
            .SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Half).SetDefaultCell(Open).Build(), 3);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var goal = new NavigationCellAddress("plane", new VoxelIndex(1, 0, 0));
        var grid = TestRequire.Grid(context, lowerIndex);
        var target = TestRequire.Created(grid.TryGetVoxel(goal.Index, out var voxel), voxel);
        var blocker = fullDestination ? OccupancyFixture.Fill(grid, target) : null;
        var entries = new List<NavigationCellAddress?>();
        navigator.CommittedCellChanged += cell => entries.Add(cell?.Address);
        navigator.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.FlowField, Budget).Should().Be(NavigationGuideStatus.Success);
        for (int i = 0; i < 8 && !navigator.HasArrived; i++)
        {
            Step(context, navigator);
            var occupied = GridOccupantManager.GetOccupiedIndices(context.World, navigator);
            if (fullDestination && navigator.LastCommittedCell?.Address == goal)
                Assert.Empty(occupied);
            else
                Assert.Equal(lowerIndex, Assert.Single(occupied).GridIndex);
        }
        navigator.HasArrived.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(goal);
        if (blocker != null)
        {
            Assert.True(grid.TryRemoveVoxelOccupant(target, blocker));
            Step(context, navigator);
            Assert.Equal(target.WorldIndex, Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, navigator)));
        }
        entries.Should().Equal(new NavigationCellAddress("plane", default), goal);
    }

    [Fact]
    public void VisibilityPhaseStartsTheNextOrdinaryLegWithoutBypassingAStaleGuide()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        int phase = (int)((context.FrameCount + 1) % 2);
        navigator.ConfigurePathRechecks(2, phase);
        navigator.ApplyGuidedTrekRequest(Cell(0, 1), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        context.Simulate();
        navigator.Simulate();
        navigator.Request.Target.Center.Should().Be(new Vector2d(Fixed64.Zero, Fixed64.Quarter));
        navigator.Accept(navigator.Request.Target.Center);
        context.World.TryAddGrid(new GridConfiguration(new Vector3d(10, 0, 10), new Vector3d(11, 1, 11)), out _)
            .Should().BeTrue();
        navigator.LateSimulate();
        navigator.Pose.Center.Should().Be(new Vector2d(Fixed64.Zero, Fixed64.Quarter));
        navigator.GuidanceStatus.Should().Be(NavigationGuideStatus.Stale);
        navigator.HasArrived.Should().BeFalse();
        context.LateSimulate();
        for (int i = 0; i < 12 && !navigator.HasArrived; i++)
        {
            var before = navigator.Pose.Center.Y;
            Step(context, navigator);
            navigator.Pose.Center.Y.Should().BeGreaterThanOrEqualTo(before);
        }
        navigator.HasArrived.Should().BeTrue();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false, false, false)]
    [InlineData(PathAlgorithm.FlowField, false, false, false)]
    [InlineData(PathAlgorithm.AStar, true, false, false)]
    [InlineData(PathAlgorithm.FlowField, true, false, false)]
    [InlineData(PathAlgorithm.AStar, false, true, false)]
    [InlineData(PathAlgorithm.AStar, false, false, true)]
    [InlineData(PathAlgorithm.AStar, false, false, false, true)]
    [InlineData(PathAlgorithm.FlowField, true, false, false, true)]
    public void HeldActionCompletesOnceAfterTheHostAcceptsItsExactLanding(PathAlgorithm algorithm, bool scheduled,
        bool terminalLanding, bool cancel, bool climb = false)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        var grid = new GridConfiguration(new Vector3d(-1, 0, -1), new Vector3d(5, 1, 2));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)).Should().BeTrue();
        var toll = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Half, Fixed64.One, Fixed64.Two);
        var capability = climb ? TraversalCapability.Climb : TraversalCapability.Jump;
        var type = climb ? TraversalTransitionType.Climb : TraversalTransitionType.Jump;
        var builder = new NavigationMapBuilder("plane", grid).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One)
            .AddCell(Cell(0, 0).Index, Open).AddCell(Cell(1, 0).Index, Open)
            .AddCell(Cell(3, 0).Index, toll).AddCell(Cell(4, 0).Index, Open)
            .AddTransition(new TraversalTransitionDefinition("gap", type,
                Cell(1, 0).Index, TraversalMedium.Solid, Cell(3, 0), TraversalMedium.Solid,
                capability, (Fixed64)3));
        PublishLayer(context, builder.Build(), 2);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter, capabilities: capability);
        if (scheduled)
            navigator.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var goal = Cell(terminalLanding ? 3 : 4, 0);
        if (!scheduled && !terminalLanding && !cancel)
        {
            context.Guides.RequestTopDownGuide(Cell(0, 0), goal, Fixed64.Quarter, Policy.Key, TraversalMedium.Solid,
                capability, algorithm, Budget, out var preview, allowTransitions: true)
                .Should().Be(NavigationGuideStatus.Success);
            using var previewLease = preview;
            preview.TryGetNextOrdinaryStep(out _, out _).Should().BeFalse();
            preview.TryAdvanceStep().Should().Be(NavigationGuideStatus.Success);
            preview.TryGetNextOrdinaryStep(out _, out _).Should().BeFalse();
        }
        navigator.ApplyGuidedTrekRequest(goal, Policy.Key, algorithm, Budget, allowTransitions: true)
            .Should().Be(scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success);
        for (int i = 0; i < 128 && !navigator.PendingTransition.HasValue; i++)
            Step(context, navigator);
        var action = navigator.PendingTransition!.Value;
        action.Type.Should().Be(type);
        navigator.Pose.Center.Should().Be(new Vector2d(1, 0));
        navigator.GuideCost.Should().Be((Fixed64)(terminalLanding ? 4 : 5) + Fixed64.Half);
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.CompletePendingTransition(default).Should().Be(NavigationGuideStatus.Stale);
        // The ordinary controller can turn on the lip without executing the jump or climb.
        navigator.Turning!.Settings = TurnSettings.Immediate;
        context.Simulate();
        navigator.Simulate(new TrekRequest2D(null, false, Vector2d.Forward).WithSpeed(TrekSpeed.Stationary));
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        context.LateSimulate();
        navigator.Pose.RotationRadians.Should().Be(Fixed64.HalfPi);
        navigator.Pose.Center.Should().Be(action.SourcePosition);
        navigator.PendingTransition.Should().Be(action);
        if (cancel)
        {
            navigator.CancelGuidance();
            navigator.Simulate(action, default).Should().Be(NavigationGuideStatus.Stale);
            navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.Stale);
            return;
        }

        if (!scheduled && !terminalLanding)
        {
            var store = context.Pathing.NavigationGraphStore;
            store.MarkSafetyPending();
            navigator.PendingTransition.Should().BeNull();
            navigator.Simulate(action, default).Should().Be(NavigationGuideStatus.CapacityExceeded);
            navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.CapacityExceeded);
            store.ClearSafetyPending();

            context.Simulate();
            navigator.Simulate();
            navigator.Accept(action.DestinationPosition);
            navigator.LateSimulate();
            context.LateSimulate();
            navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
            context.Simulate();
            navigator.Simulate(action, default).Should().Be(NavigationGuideStatus.InvalidStart);
            navigator.Simulate();
            navigator.Accept(action.SourcePosition);
            navigator.LateSimulate();
            context.LateSimulate();
        }

        navigator.Turning.RequestTurnDirection(navigator.Pose.RotationRadians, Vector2d.Right, Fixed64.One);
        for (int i = 1; i <= 8; i++)
        {
            context.Simulate();
            var target = new NavigationPose2D(new Vector2d(Fixed64.One + i * Fixed64.Quarter, Fixed64.Zero), Fixed64.Quarter);
            navigator.Simulate(action, target).Should().Be(NavigationGuideStatus.Success);
            navigator.Request.Target.Should().Be(target);
            navigator.Accept(target.Center);
            navigator.LateSimulate();
            navigator.Turning.HasPendingTurn.Should().BeTrue();
            context.LateSimulate();
            if (i < 8)
                navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        }
        var landingStore = context.Pathing.NavigationGraphStore;
        landingStore.MarkSafetyPending();
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.CapacityExceeded);
        landingStore.ClearSafetyPending();
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.Success);
        navigator.HasArrived.Should().Be(terminalLanding);
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.Stale);
        navigator.PendingTransition.Should().BeNull();
        for (int i = 0; i < 8 && !navigator.HasArrived; i++)
            Step(context, navigator);
        navigator.HasArrived.Should().BeTrue();
        navigator.LastCommittedCell!.Value.Address.Should().Be(goal);
    }

    private static void PublishLayer(TrailblazerWorldContext context, NavigationMap map, long sequence, long bakeVersion = 1)
    {
        var publication = new NavigationMapCommitOperation(new PreparedNavigationMap(map, bakeVersion), OverlayReplacementPolicy.Clear,
            sequence, context.FrameCount + 1);
        context.Pathing.Admit(publication).Should().BeTrue();
        for (int i = 0; i < 8; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        publication.Receipt.Status.Should().Be(NavigationOperationStatus.Applied, "publication rejection was {0}", publication.Receipt.Rejection);
    }

    private static void Step(TrailblazerWorldContext context, Host navigator)
    {
        context.Simulate();
        navigator.Simulate();
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        context.LateSimulate();
    }
}
