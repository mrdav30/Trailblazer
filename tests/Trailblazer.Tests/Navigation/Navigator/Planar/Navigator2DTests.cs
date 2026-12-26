using System;
using System.Collections.Generic;
using FixedMathSharp;
using FluentAssertions;
using GridForge;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
    private static readonly NavigationAreaPolicy Policy = new(new NavigationAreaPolicyKey("ground", 1),
        new[] { new NavigationAreaRule(true, Fixed64.Zero) });
    private static readonly NavigationWorkBudget Budget = new(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);
    private static readonly NavigationCell Open = new(TraversalMedia.Solid, TraversalCapability.None, default,
        Fixed64.Zero, Fixed64.One, Fixed64.Two);

    [Fact]
    public void TopDownNavigatorAndStandaloneMotorAgreeOnPreparedAndClippedMotion()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var motor = new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(navigator.Pose, NavigationSupportStatus.NotApplicable),
            navigator.Motor!.Handler.Profile.CreateForActor());
        navigator.Turning!.Settings = TurnSettings.AngularSpeed(Fixed64.Two);
        var turn = new NavTurning2D(context, motor.Mode) { Settings = navigator.Turning.Settings };

        foreach (var move in new[] { Vector2d.Right, Vector2d.Zero, -Vector2d.Right })
        {
            context.Simulate();
            var input = new TrekRequest2D(move, false);
            var request = motor.Simulate(input);
            navigator.Simulate(input);
            var angle = turn.Simulate(motor.Pose.RotationRadians, input.Facing, motor.PreparedTravelHeading);
            navigator.Request.Target.Should().Be(new NavigationPose2D(request.Target.Center, angle));
            var accepted = new NavigationPose2D((motor.Pose.Center + request.Target.Center) * Fixed64.Half, angle);
            navigator.Accept(accepted.Center, accepted.RotationRadians);
            navigator.LateSimulate();
            motor.LateSimulate(new NavigationMotionResult2D(accepted, NavigationSupportStatus.NotApplicable));
            turn.LateSimulate(accepted.RotationRadians);
            navigator.Turning.TargetReached.Should().Be(turn.TargetReached);
            navigator.Pose.Should().Be(motor.Pose);
            navigator.Velocity.Should().Be(motor.Velocity);
            context.LateSimulate();
        }
    }

    [Fact]
    public void DisablingMovePausesTheGuideAndResumesFromRest()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var move = new MoveLocomotion2D((Fixed64)16, (Fixed64)8);
        host.SetLocomotionProfile(host.Motor!.Handler.Profile.WithMove(move));
        host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        Step(context, host); // Consume the source anchor.
        Step(context, host);
        host.Velocity.Should().Be(Vector2d.Right);

        move.IsEnabled = false;
        context.Simulate();
        host.Simulate(-Vector2d.Right);
        host.Accept(host.Request.Target.Center);
        host.LateSimulate();
        context.LateSimulate();
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.FromFraction(1, 16));
        host.Velocity.Should().Be(Vector2d.Zero);
        host.HasArrived.Should().BeFalse();

        host.Motor.Handler.Move.IsEnabled = true;
        Step(context, host);
        host.Velocity.Should().Be(Vector2d.Right);
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.FromFraction(2, 16));
    }

    [Fact]
    public void TinyPositiveAccelerationDoesNotStrandTheGuideAtItsFirstAnchor()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        host.SetLocomotionProfile(host.Motor!.Handler.Profile.WithMove(
            new MoveLocomotion2D(Fixed64.FromRaw(16), Fixed64.One)));
        host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        Step(context, host);
        Step(context, host);
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.MinIncrement);
        // At 16 Hz the speed rises by one raw unit each step, even while travel rounds to one.
        for (int i = 1; i < 32; i++)
            Step(context, host);
        host.Velocity.X.Should().Be(Fixed64.FromRaw(32));
    }

    [Fact]
    public void TinyAccelerationContinuesOnADiagonalApproach()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, new Vector2d(Fixed64.Quarter, Fixed64.Quarter), Fixed64.Quarter);
        host.SetLocomotionProfile(host.Motor!.Handler.Profile.WithMove(
            new MoveLocomotion2D(Fixed64.FromRaw(16), Fixed64.One)));
        host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        for (int i = 0; i < 64; i++)
            Step(context, host);
        host.Velocity.X.Should().BeLessThan(-Fixed64.MinIncrement);
        host.Velocity.Y.Should().BeLessThan(-Fixed64.MinIncrement);
    }

    [Fact]
    public void TopDownGuideAcceleratesFromAcceptedTravelAndStopsAtTheGoal()
    {
        using var context = CreateScene(portal: false);
        using var host = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        host.SetLocomotionProfile(host.Motor!.Handler.Profile.WithMove(
            new MoveLocomotion2D((Fixed64)16, (Fixed64)8, (Fixed64)8, (Fixed64)4)));
        host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        Step(context, host); // Consume the source anchor.
        Step(context, host);
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.FromFraction(1, 16));

        // Clip the second step back to one unit per second. The next step must accelerate from one.
        context.Simulate();
        host.Simulate();
        host.Request.Target.Center.Should().Be(Vector2d.Right * Fixed64.FromFraction(3, 16));
        host.Accept(Vector2d.Right * Fixed64.FromFraction(2, 16));
        host.LateSimulate();
        context.LateSimulate();
        host.Velocity.Should().Be(Vector2d.Right);
        foreach (int sixteenths in new[] { 4, 7, 11, 15, 16 })
        {
            Step(context, host);
            host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.FromFraction(sixteenths, 16));
            host.HasArrived.Should().Be(sixteenths == 16);
        }
        Step(context, host);
        host.Pose.Center.Should().Be(Vector2d.Right);
        host.Velocity.Should().Be(Vector2d.Zero);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void FollowsExactRouteUsingOnlyAcceptedMotion(PathAlgorithm algorithm, bool portal)
    {
        var first = Run();
        Run().Should().Equal(first);

        List<(Vector2d, Vector2d, NavigationCellAddress?)> Run()
        {
            using var context = CreateScene(portal);
            var start = new Vector2d(0, portal ? 1 : 0);
            var destination = Cell(4, portal ? 1 : 0);
            using var navigator = new Host(context, start, portal ? Fixed64.Half : Fixed64.Quarter);
            if (portal)
            {
                using var oversized = new Host(context, start, Fixed64.Half + Fixed64.MinIncrement, alternateId: true);
                oversized.ApplyGuidedTrekRequest(destination, Policy.Key, algorithm, Budget)
                    .Should().Be(NavigationGuideStatus.InvalidStart);
            }
            navigator.ApplyGuidedTrekRequest(destination, Policy.Key, algorithm, Budget)
                .Should().Be(NavigationGuideStatus.Success);
            navigator.GuideCost.Should().Be((Fixed64)(portal ? 4 : 6));
            var replay = new List<(Vector2d, Vector2d, NavigationCellAddress?)>();
            bool blocked = false;
            bool shortened = false;
            for (int i = 0; i < 40 && !navigator.HasArrived; i++)
            {
                context.Simulate();
                Vector2d prior = navigator.Pose.Center;
                navigator.Simulate();
                navigator.Pose.Center.Should().Be(prior);
                Vector2d target = navigator.Request.Target.Center;
                Vector2d accepted = target;
                if (target != prior && !blocked)
                {
                    accepted = prior;
                    blocked = true;
                }
                else if (target != prior && !shortened)
                {
                    accepted = prior + (target - prior) * Fixed64.Half;
                    shortened = true;
                }
                navigator.Accept(accepted);
                navigator.LateSimulate();
                context.LateSimulate();
                navigator.Pose.Center.Should().Be(accepted);
                navigator.Velocity.Should().Be((accepted - prior) * (Fixed64)16);
                ((IVoxelOccupant)navigator).Position.Y.Should().Be(Fixed64.One);
                var committed = navigator.LastCommittedCell?.Address;
                committed.Should().NotBe(Cell(2, 0));
                replay.Add((navigator.Pose.Center, navigator.Velocity, committed));
            }
            blocked.Should().BeTrue();
            shortened.Should().BeTrue();
            navigator.HasArrived.Should().BeTrue("the final center was {0} and guidance was {1}",
                navigator.Pose.Center, navigator.GuidanceStatus);
            navigator.Pose.Center.Should().Be(new Vector2d(4, portal ? 1 : 0));
            navigator.LastCommittedCell!.Value.Address.Should().Be(destination);
            GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().ContainSingle();
            navigator.Dispose();
            GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().BeEmpty();
            return replay;
        }
    }

    [Fact]
    public void OccupancyDropsExitedTicketWhenPublicationIsUnavailable()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var changes = new List<NavigationCellAddress?>();
        navigator.CommittedCellChanged += state => changes.Add(state?.Address);
        var store = context.Pathing.NavigationGraphStore;
        Step(Vector2d.Zero, unavailable: false);
        Step(Vector2d.Zero, unavailable: true);
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().ContainSingle();
        Step(new Vector2d(9, 0), unavailable: true);
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().BeEmpty();
        navigator.LastCommittedCell!.Value.Address.Should().Be(Cell(0, 0));
        Step(new Vector2d(9, 0), unavailable: true);
        Step(new Vector2d(9, 0), unavailable: false);
        navigator.LastCommittedCell.Should().BeNull();

        // A physical cell without authored navigation semantics still owns occupancy.
        Step(new Vector2d(2, 0), unavailable: false);
        navigator.LastCommittedCell.Should().BeNull();
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().ContainSingle();
        Step(new Vector2d(9, 0), unavailable: false);
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().BeEmpty();
        changes.Should().Equal(Cell(0, 0), null);

        void Step(Vector2d accepted, bool unavailable)
        {
            context.Simulate();
            navigator.Simulate(Vector2d.Zero);
            if (unavailable)
                store.MarkSafetyPending();
            navigator.Accept(accepted);
            navigator.LateSimulate();
            store.ClearSafetyPending();
            context.LateSimulate();
        }
    }

    [Fact]
    public void StationaryCommitReacquiresRetiredOccupancyWithoutReportingCellEntry()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        Assert.True(context.World.TryGetGrid(new Vector3d(0, 1, 0), out var grid));
        Assert.True(grid!.TryGetVoxel(Cell(0, 0).Index, out var voxel));
        int entries = 0;
        navigator.CommittedCellChanged += _ => entries++;
        Step();
        var address = voxel!.WorldIndex;
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, address, out var retired));
        Assert.True(GridOccupantManager.TryRemoveVoxelOccupant(context.World, address, navigator, retired));
        Step();
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, address, out var renewed));
        Assert.NotEqual(retired, renewed);
        Assert.Equal(1, entries);
        navigator.Dispose();
        Assert.False(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, address, out _));

        void Step()
        {
            context.Simulate();
            navigator.Simulate(Vector2d.Zero);
            navigator.Accept(Vector2d.Zero);
            navigator.LateSimulate();
            context.LateSimulate();
        }
    }

    [Fact]
    public void ReplacingTicketsDuringAndBetweenCommitsPreservesHostRegistrations()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        Assert.True(context.World.TryGetGrid(new Vector3d(0, 1, 0), out var grid));
        Assert.NotNull(grid);
        Assert.True(grid.TryGetVoxel(Cell(0, 0).Index, out var left));
        Assert.True(grid.TryGetVoxel(Cell(1, 0).Index, out var right));
        Assert.NotNull(left);
        Assert.NotNull(right);
        Step(Vector2d.Zero);
        Assert.True(grid.TryRemoveVoxelOccupant(left, navigator));
        Assert.True(grid.TryAddVoxelOccupant(left, navigator));
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, left.WorldIndex, out var leftTicket));
        Step(Vector2d.Zero);

        OccupantTicket rightTicket = default;
        right.OnOccupantAdded += ReplaceTarget;
        Step(Vector2d.Right);
        navigator.Dispose();
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, left.WorldIndex, out var keptLeft));
        Assert.Equal(leftTicket, keptLeft);
        Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, right.WorldIndex, out var keptRight));
        Assert.Equal(rightTicket, keptRight);

        void Step(Vector2d position)
        {
            context.Simulate();
            navigator.Simulate(Vector2d.Zero);
            navigator.Accept(position);
            navigator.LateSimulate();
            context.LateSimulate();
        }

        void ReplaceTarget(OccupantEventInfo change)
        {
            right.OnOccupantAdded -= ReplaceTarget;
            grid.TryRemoveVoxelOccupant(right, navigator);
            grid.TryAddVoxelOccupant(right, navigator, out rightTicket);
        }
    }

    [Fact]
    public void WarmOccupancyHandoffsKeepTheActorRecord()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        for (int i = 0; i < 32; i++)
            Step(i);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
            Step(i);
        long controllerBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, navigator));
        navigator.Dispose();

        using var direct = new Host(context, Vector2d.Zero, Fixed64.Quarter, alternateId: true);
        context.World.TryGetGrid(new Vector3d(0, 1, 0), out var grid).Should().BeTrue();
        grid!.TryGetVoxel(Cell(0, 0).Index, out var left).Should().BeTrue();
        grid.TryGetVoxel(Cell(1, 0).Index, out var right).Should().BeTrue();
        grid.TryAddVoxelOccupant(left!, direct).Should().BeTrue();
        try
        {
            for (int i = 0; i < 32; i++)
                Direct(i);
            start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 32; i++)
                Direct(i);
            long gridForgeBytes = GC.GetAllocatedBytesForCurrentThread() - start;
            controllerBytes.Should().Be(gridForgeBytes);
        }
        finally
        {
            grid.TryRemoveVoxelOccupant(left!, direct);
        }

        void Step(int index)
        {
            context.Simulate();
            navigator.Simulate(Vector2d.Zero);
            navigator.Accept((index & 1) == 0 ? Vector2d.Right : Vector2d.Zero);
            navigator.LateSimulate();
            context.LateSimulate();
        }

        void Direct(int index)
        {
            var (from, to) = (index & 1) == 0 ? (left, right) : (right, left);
            if (!grid.TryAddVoxelOccupant(to!, direct) || !grid.TryRemoveVoxelOccupant(from!, direct))
                throw new InvalidOperationException("The direct occupancy handoff failed.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingTheMapLayerRequiresANewControllerBinding(bool replaceWithSpatialMap)
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        context.World.TryGetGrid(new Vector3d(0, 1, 0), out var grid).Should().BeTrue();
        var builder = new NavigationMapBuilder("plane", grid!.Configuration);
        if (!replaceWithSpatialMap)
            builder.SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Zero);
        var differentLayer = builder.SetDefaultCell(Open).Build();
        var removal = new NavigationMapRemoveOperation("plane", 3, context.FrameCount + 1);
        context.Pathing.Admit(removal).Should().BeTrue();
        AdvancePublication();
        removal.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        var replacement = new NavigationMapCommitOperation(new PreparedNavigationMap(differentLayer, 2),
            OverlayReplacementPolicy.Clear, 4, context.FrameCount + 1);
        context.Pathing.Admit(replacement).Should().BeTrue();
        AdvancePublication();
        replacement.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        navigator.ApplyGuidedTrekRequest(new NavigationCellAddress("plane", new VoxelIndex(1, 0, 1)),
            Policy.Key, PathAlgorithm.AStar, Budget).Should().Be(NavigationGuideStatus.Stale);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);

        void AdvancePublication()
        {
            for (int i = 0; i < 8; i++)
            {
                context.Simulate();
                context.LateSimulate();
            }
        }
    }

    [Fact]
    public void OverflowAndRawWorldResetCannotPublishAcceptedState()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        using var maximum = new Host(context, new Vector2d(Fixed64.MaxValue, Fixed64.Zero),
            Fixed64.Quarter, alternateId: true);
        Assert.Throws<OverflowException>(() => maximum.Simulate(Vector2d.Right));
        Reject(new Vector2d(Fixed64.MaxValue, Fixed64.Zero));
        Reject(new Vector2d(Fixed64.Zero, Fixed64.MaxValue));

        context.Simulate();
        navigator.Simulate(Vector2d.Right);
        navigator.OnRead = () => context.World.Reset();
        navigator.Accept(navigator.Request.Target.Center);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        navigator.Pose.Center.Should().Be(Vector2d.Zero);
        navigator.Velocity.Should().Be(Vector2d.Zero);
        navigator.LastCommittedCell.Should().BeNull();
        navigator.Dispose();
        Assert.Throws<ObjectDisposedException>(() => navigator.Simulate());
        context.Dispose();
        Assert.Throws<ObjectDisposedException>(maximum.LateSimulate);

        void Reject(Vector2d extreme)
        {
            context.Simulate();
            navigator.Simulate(Vector2d.Zero);
            navigator.Accept(extreme);
            Assert.Throws<OverflowException>(navigator.LateSimulate);
            navigator.Pose.Center.Should().Be(Vector2d.Zero);
            navigator.LastCommittedCell.Should().BeNull();
            context.LateSimulate();
        }
    }

    [Fact]
    public void InvalidBindingAndStaleGuideLeaveTheHostInControl()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var store = context.Pathing.NavigationGraphStore;
        store.MarkSafetyPending();
        Assert.Throws<ArgumentException>(() => new Host(context, Vector2d.Zero, Fixed64.Quarter, alternateId: true));
        store.ClearSafetyPending();
        navigator.ApplyGuidedTrekRequest(Cell(4, 0), Policy.Key, PathAlgorithm.AStar, Budget).Should().Be(NavigationGuideStatus.Success);
        context.Simulate();
        context.World.TryGetGrid(new Vector3d(0, 1, 0), out var grid).Should().BeTrue();
        grid!.TryGetVoxel(Cell(0, 0).Index, out var blocked).Should().BeTrue();
        grid.TryAddObstacle(blocked!, context.World.AllocateObstacleToken()).Should().BeTrue();
        navigator.Simulate();
        navigator.GuidanceStatus.Should().Be(NavigationGuideStatus.Stale);
        navigator.Accept(Vector2d.Zero);
        navigator.LateSimulate();
        context.LateSimulate();
        context.Simulate();
        navigator.Simulate(Vector2d.Zero);
        navigator.Accept(Vector2d.Zero);
        navigator.LateSimulate();
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().BeEmpty();
        context.LateSimulate();
        navigator.CancelGuidance();
        navigator.GuidanceStatus.Should().BeNull();
    }

    [Fact]
    public void AcceptedRotationAndRoundedSpeedStayInTheirNativeRanges()
    {
        new NavigationPose2D(Vector2d.Zero, Fixed64.Pi).RotationRadians.Should().Be(-Fixed64.Pi);
        new NavigationPose2D(Vector2d.Zero, -Fixed64.Pi - Fixed64.MinIncrement).RotationRadians
            .Should().Be(Fixed64.Pi - Fixed64.MinIncrement);
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter, speed: (Fixed64)16 * Fixed64.MinIncrement);
        context.Simulate();
        var diagonal = new Vector2d(Fixed64.Half + Fixed64.Eighth, Fixed64.Half + Fixed64.Eighth);
        navigator.Simulate(diagonal);
        navigator.Request.Target.Center.Should().Be(Vector2d.Zero);
        navigator.Accept(Vector2d.Zero, Fixed64.Pi * Fixed64.Half);
        navigator.LateSimulate();
        navigator.Facing.Y.Should().BeGreaterThan(Fixed64.Half);
    }

    [Fact]
    public void FrameGuardsConsumeOneAcceptedResultAndUseThePreparedRate()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        context.Simulate();
        navigator.OnSubmit = () =>
        {
            Assert.Throws<InvalidOperationException>(() => navigator.Simulate());
            Assert.Throws<InvalidOperationException>(navigator.Dispose);
        };
        Assert.Throws<ArgumentException>(() => navigator.Simulate(new Vector2d(1, 1)));
        navigator.Simulate(Vector2d.Right);
        Assert.Throws<InvalidOperationException>(() => navigator.Simulate());
        context.SetFrameRate(8);
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        navigator.Velocity.Should().Be(new Vector2d(4, 0));
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        Assert.Throws<InvalidOperationException>(() => navigator.Simulate());
        context.LateSimulate();

        context.Simulate();
        navigator.Simulate(Vector2d.Right);
        navigator.Accept(navigator.Request.Target.Center);
        context.LateSimulate();
        context.Simulate();
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        navigator.Pose.Center.Should().Be(new Vector2d(Fixed64.Quarter, Fixed64.Zero));

        navigator.Simulate(Vector2d.Right);
        long frame = context.FrameCount;
        navigator.OnRead = context.Reset;
        navigator.Accept(navigator.Request.Target.Center);
        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        navigator.Pose.Center.Should().Be(new Vector2d(Fixed64.Quarter, Fixed64.Zero));
        navigator.LastCommittedCell.Should().BeNull();
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().BeEmpty();
        navigator.OnRead = null;
        Assert.Throws<InvalidOperationException>(() => navigator.Simulate());
        for (int i = 0; i < frame; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        navigator.Simulate(Vector2d.Zero);
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
    }

    [Fact]
    public void MotionProofUsesFiniteBudgetsAndRejectsUncertifiedEndpoints()
    {
        using var context = CreateScene(portal: false);
        context.Pathing.TryGetPlanarBinding("plane", out var binding).Should().BeTrue();
        Vector2d from = Vector2d.Zero;
        var to = new Vector2d(Fixed64.Quarter, Fixed64.Zero);
        var outside = new Vector2d(9, 0);
        Proof(outside, to, Budget).Should().Be(NavigationGuideStatus.NoPath);
        Proof(from, outside, Budget).Should().Be(NavigationGuideStatus.NoPath);
        Proof(from, to, new NavigationWorkBudget(512, 32, 0, 0, 0, 0, 0, 0, 0, 128, 0))
            .Should().Be(NavigationGuideStatus.BudgetExceeded);

        int firstSuccess = 0;
        for (; firstSuccess < 128; firstSuccess++)
        {
            var result = Proof(from, to, new NavigationWorkBudget(firstSuccess, 32, 0, 1, 0, 0, 0, 0, 0, 128, 0));
            if (result == NavigationGuideStatus.Success)
                break;
            result.Should().Be(NavigationGuideStatus.BudgetExceeded);
        }
        firstSuccess.Should().BeInRange(1, 127);

        NavigationGuideStatus Proof(Vector2d start, Vector2d end, NavigationWorkBudget budget) =>
            context.Pathing.ValidatePlanarMotion("plane", binding, start, end, Fixed64.Quarter, Policy.Key,
                TraversalMedium.Solid, TraversalCapability.None, budget);
    }

    [Theory]
    [InlineData(0, NavigationGuideStatus.NoPath)]
    [InlineData(1, NavigationGuideStatus.CostOverflow)]
    [InlineData(2, NavigationGuideStatus.CostOverflow)]
    public void HostDriftWithoutAProvenStepHoldsTheCurrentWaypoint(int driftCase, NavigationGuideStatus status)
    {
        using var context = CreateScene(portal: false);
        context.SetFrameRate(1);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        navigator.ApplyGuidedTrekRequest(Cell(4, 0), Policy.Key, PathAlgorithm.AStar, Budget).Should().Be(NavigationGuideStatus.Success);
        context.Simulate();
        navigator.Simulate();
        var drift = driftCase switch
        {
            0 => new Vector2d(2, 0),
            1 => new Vector2d(Fixed64.MinValue, Fixed64.Zero),
            _ => new Vector2d(Fixed64.MaxValue, Fixed64.MaxValue)
        };
        navigator.Accept(drift);
        navigator.LateSimulate();
        context.LateSimulate();
        context.Simulate();
        navigator.Simulate();
        navigator.GuidanceStatus.Should().Be(status);
        navigator.Request.Target.Center.Should().Be(drift);
        navigator.HasArrived.Should().BeFalse();
    }

    [Fact]
    public void RemovedGridCannotLeaveAnOldOccupancyTicket()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        context.Simulate();
        navigator.Simulate();
        navigator.Accept(Vector2d.Zero);
        navigator.LateSimulate();
        context.LateSimulate();
        var occupied = Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, navigator));
        context.Simulate();
        navigator.Simulate();
        context.World.TryRemoveGrid(occupied.GridIndex).Should().BeTrue();
        context.Pathing.NavigationGraphStore.MarkSafetyPending();
        navigator.Accept(Vector2d.Zero);
        navigator.LateSimulate();
        GridOccupantManager.GetOccupiedIndices(context.World, navigator).Should().BeEmpty();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void AlreadyAcceptedGoalArrivesWithZeroEdgeBudget(PathAlgorithm algorithm)
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        var budget = new NavigationWorkBudget(512, 16, 16, 0, 0, 0, 0, 0, 64, 64, 0);
        navigator.ApplyGuidedTrekRequest(Cell(0, 0), Policy.Key, algorithm, budget).Should().Be(NavigationGuideStatus.Success);
        Assert.Throws<ArgumentException>(() => navigator.ApplyGuidedTrekRequest(Cell(0, 0), default, algorithm, budget));
        context.Simulate();
        navigator.Simulate();
        navigator.HasArrived.Should().BeFalse();
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        navigator.HasArrived.Should().BeTrue();
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void StaleRouteCannotArriveButAcceptedMotionStillCommits()
    {
        using var context = CreateScene(portal: false);
        using var navigator = new Host(context, Vector2d.Zero, Fixed64.Quarter, speed: (Fixed64)16);
        navigator.ApplyGuidedTrekRequest(Cell(0, 1), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        Advance();
        context.Simulate();
        navigator.Simulate();
        navigator.Request.Target.Center.Should().Be(Vector2d.Forward);
        navigator.OnRead = () =>
        {
            context.World.TryAddGrid(new GridConfiguration(new Vector3d(10, 0, 10), new Vector3d(12, 1, 12)), out _)
                .Should().BeTrue();
        };
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        navigator.Pose.Center.Should().Be(Vector2d.Forward);
        navigator.HasArrived.Should().BeFalse();
        navigator.GuidanceStatus.Should().Be(NavigationGuideStatus.Stale);
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);

        void Advance()
        {
            context.Simulate();
            navigator.Simulate();
            navigator.Accept(navigator.Request.Target.Center);
            navigator.LateSimulate();
            context.LateSimulate();
        }
    }

    [Fact]
    public void OffAxisStartIsProvedAndTinyCardinalMotionDoesNotRoundAway()
    {
        using var context = CreateScene(portal: false);
        var offset = new Vector2d(Fixed64.Quarter, Fixed64.Quarter);
        using var navigator = new Host(context, offset, Fixed64.Quarter);
        navigator.ApplyGuidedTrekRequest(Cell(0, 0), Policy.Key, PathAlgorithm.FlowField, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        context.Simulate();
        navigator.Simulate();
        navigator.Request.Target.Center.Should().NotBe(offset);
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        context.LateSimulate();
        navigator.HasArrived.Should().BeFalse();
        context.Simulate();
        navigator.Simulate();
        navigator.Accept(navigator.Request.Target.Center);
        navigator.LateSimulate();
        context.LateSimulate();
        navigator.HasArrived.Should().BeTrue();

        // For a long native cell, a one-raw-unit allowance must survive the scale.
        using var large = CreateScene(portal: false, width: (Fixed64)4);
        using var tiny = new Host(large, Vector2d.Zero, Fixed64.Quarter, speed: (Fixed64)16 * Fixed64.MinIncrement);
        tiny.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget)
            .Should().Be(NavigationGuideStatus.Success);
        large.Simulate();
        tiny.Simulate();
        tiny.Accept(tiny.Request.Target.Center);
        tiny.LateSimulate();
        large.LateSimulate();
        large.Simulate();
        tiny.Simulate();
        tiny.Request.Target.Center.Should().Be(new Vector2d(Fixed64.MinIncrement, Fixed64.Zero));
    }

    private static TrailblazerWorldContext CreateScene(bool portal, Fixed64? width = null,
        TrailblazerWorldContextSettings? settings = null, int origin = 0)
    {
        var context = TrailblazerWorldContext.CreateOwned(settings: settings);
        context.SetFrameRate(16);
        Fixed64 cellWidth = width ?? Fixed64.One;
        var grid = new GridConfiguration(new Vector3d(origin - cellWidth, Fixed64.Zero, -Fixed64.One),
            new Vector3d(origin + 5 * cellWidth, Fixed64.One, Fixed64.Two),
            topologyMetrics: GridForge.Grids.Topology.GridTopologyMetrics.Rectangular(cellWidth, Fixed64.One, Fixed64.One));
        context.World.TryAddGrid(grid, out _).Should().BeTrue();
        var builder = new NavigationMapBuilder("plane", grid).SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        for (int x = 0; x <= 4; x++)
        {
            if (!portal && x != 2)
                builder.AddCell(Cell(x, 0).Index, Open);
            builder.AddCell(Cell(x, 1).Index, Open);
        }
        context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)).Should().BeTrue();
        context.Pathing.Admit(new NavigationMapCommitOperation(new PreparedNavigationMap(builder.Build(), 1),
            OverlayReplacementPolicy.Clear, 2, 1)).Should().BeTrue();
        for (int i = 0; i < 8; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        return context;
    }

    private static NavigationCellAddress Cell(int x, int z) => new("plane", new VoxelIndex(x + 1, 1, z + 1));

    private sealed class Host : Navigator2D
    {
        internal Host(TrailblazerWorldContext context, Vector2d center, Fixed64 radius, bool alternateId = false,
            Fixed64? speed = null, TraversalCapability capabilities = TraversalCapability.None,
            NavigatorModules modules = NavigatorModules.All)
            : base(context, "plane", Guid.Parse(alternateId ? "7f2bd0a1-fd02-4cb9-bc66-5979d1ba48f3" : "7f2bd0a1-fd02-4cb9-bc66-5979d1ba48f2"),
                new NavigationPose2D(center, Fixed64.Zero), radius, speed ?? (Fixed64)4, TraversalMedium.Solid, capabilities, modules)
        { }

        internal NavigationMotionRequest2D Request { get; private set; }
        internal Action? OnSubmit { get; set; }
        internal Action? OnClearSupport { get; set; }
        protected override void ClearHostSupport() => OnClearSupport?.Invoke();
        internal Fixed64? RepresentedRotation { get; set; }
        internal Fixed64? SubmittedTurnGoal { get; private set; }
        internal bool DetectClipping { get; init; }
        protected override bool DetectMotionClipping => DetectClipping || base.DetectMotionClipping;

        protected override bool IsRepresentedRotationAccepted(Fixed64 acceptedRotation)
        {
            if (!DetectClipping)
                Assert.Equal(Request.Target.RotationRadians, PreparedTurnGoal);
            return RepresentedRotation.HasValue ? RepresentedRotation == acceptedRotation : base.IsRepresentedRotationAccepted(acceptedRotation);
        }

        internal Action? OnRead { get; set; }
        private NavigationPose2D _accepted;

        internal void Accept(Vector2d center, Fixed64? rotation = null) =>
            _accepted = new NavigationPose2D(center, rotation ?? Request.Target.RotationRadians);

        internal NavigationProfileReplacementStatus AcceptProfile(NavigationAgentProfile2D profile) =>
            TryReplaceNavigationProfile(profile, static (NavigationAgentProfile2D _, Vector2d _, Action publish, out Exception? error) =>
            {
                error = null;
                publish();
                return NavigationProfileReplacementStatus.Applied;
            });

        protected override void SubmitMotionTarget(in NavigationMotionRequest2D request)
        {
            Request = request;
            SubmittedTurnGoal = PreparedTurnGoal;
            OnSubmit?.Invoke();
        }

        protected override NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request)
        {
            OnRead?.Invoke();
            return new NavigationMotionResult2D(_accepted, NavigationSupportStatus.NotApplicable);
        }
    }
}
