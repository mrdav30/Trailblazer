using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Tests.Navigation.MovementGroups.StationAisle;

namespace Trailblazer.Tests.Navigation.MovementGroups;

/// <summary>Exercises host-ordered station handoffs across independent placement batches.</summary>
public sealed class FormationReservationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Vacancy_GoesToFirstRemainingReachableWaiter(bool reverse, bool cancel)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world, gap: 5);
        using var first = new Worker(world, reverse ? 2 : 8, NavigationAcquisitionMode.Immediate);
        using var second = new Worker(world, 1, NavigationAcquisitionMode.Immediate);
        using var last = new Worker(world, reverse ? 8 : 2, NavigationAcquisitionMode.Immediate);
        var unreachable = reverse ? last : first;
        var third = reverse ? first : last;
        var table = new FormationReservations(world, 2);
        var original = FormationPlacement.ForTopDown(world, [Member(9)], [Cell(10)], PathAlgorithm.AStar, Budget);
        Assert.Equal(NavigationGuideStatus.Success, original.Advance(1));
        Assert.True(table.TryReserve(original, 0, out var owner));

        FormationMember Capture(Worker w) => new("aisle", w.Pose.Center, w.NavigationProfile, Ground);
        FormationMember[] queue = cancel
            ? [Capture(unreachable), Capture(third)]
            : [Capture(unreachable), Capture(second), Capture(third)];
        // Keep another station to check so a vacancy can invalidate the unfinished pass.
        var pending = FormationPlacement.ForTopDown(world, queue, [Cell(10), Cell(11)], PathAlgorithm.AStar, Budget, table);
        Assert.Equal(NavigationGuideStatus.Pending, pending.Advance(1));
        owner.Dispose();
        Assert.Equal(NavigationGuideStatus.Stale, pending.Advance(2));

        var waiting = FormationPlacement.ForTopDown(world, queue, [Cell(10)], PathAlgorithm.AStar, Budget, table);
        var rival = FormationPlacement.ForTopDown(world, [Member(11)], [Cell(10)], PathAlgorithm.FlowField, Budget, table);
        Assert.Equal(NavigationGuideStatus.Success, rival.Advance(1));
        Assert.Equal(NavigationGuideStatus.Success, waiting.Advance(2));
        Assert.False(table.TryReserve(waiting, 0, out var empty));
        Assert.False(empty.IsHeld);
        empty.Dispose();
        Assert.True(table.TryReserve(waiting, 1, out var admitted));
        if (!cancel)
            Assert.Null(waiting.Assignments[2]);
        Assert.False(table.TryReserve(rival, 0, out _));
        owner.Dispose();
        Assert.True(admitted.IsHeld);
        admitted.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualFootprints_CheckAHeldStationOncePerBatch(bool spatial)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world, spatial: spatial);
        Assert.True(world.World.ActiveGrids[0].Configuration.TryNormalize(out var binding));
        var foot = GuidedPathTestScene.Anchor(binding, Cell(7).Index);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Half),
            default, default, TraversalMedia.Solid, default);
        var table = new FormationReservations(world, 2);
        var worker = new FormationMember("aisle", foot, profile, Ground);
        FormationPlacement Batch() => spatial
            ? FormationPlacement.ForSpatial(world, [worker, worker], [new NavigationEndpoint(foot, "aisle")],
                PathAlgorithm.AStar, Budget, table)
            : FormationPlacement.ForTopDown(world, [Member(1), Member(2)], [Cell(7)], PathAlgorithm.AStar, Budget, table);

        var first = Batch();
        Assert.Equal(NavigationGuideStatus.Success, first.Advance(1));
        Assert.True(table.TryReserve(first, 0, out var holder));
        var blocked = Batch();
        Assert.Equal(NavigationGuideStatus.Success, blocked.Advance(1));
        Assert.Null(blocked.Assignments[0]);
        Assert.Null(blocked.Assignments[1]);

        holder.Dispose();
        var reopened = Batch();
        Assert.Equal(NavigationGuideStatus.Success, reopened.Advance(1));
        Assert.Equal(0, reopened.Assignments[0]);
    }

    [Fact]
    public void Handoff_UsesMemberIndexAndChecksEveryHeldPlaceEvenAfterAHole()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world);
        Assert.Throws<ArgumentOutOfRangeException>(() => new FormationReservations(world, 0));
        var table = new FormationReservations(world, 2);
        var batch = FormationPlacement.ForTopDown(world, [Member(1), Member(2), Member(3)],
            [Cell(18), Cell(5), Cell(6), Cell(7)], PathAlgorithm.AStar, Budget, table);
        Assert.False(table.TryReserve(batch, 0, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.TryReserve(batch, -1, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => table.TryReserve(batch, 3, out _));
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(8));
        Assert.Equal(new int?[] { 1, 2, 3 }, batch.Assignments.ToArray());
        Assert.False(new FormationReservations(world, 1).TryReserve(batch, 0, out _));
        Assert.True(table.TryReserve(batch, 0, out var left));
        Assert.True(table.TryReserve(batch, 1, out var right));
        Assert.False(table.TryReserve(batch, 2, out _));
        left.Dispose();
        var fresh = FormationPlacement.ForTopDown(world, [Member(0)], [Cell(6), Cell(7)], PathAlgorithm.FlowField, Budget, table);
        Assert.Equal(NavigationGuideStatus.Pending, fresh.Advance(1));
        Assert.Equal(NavigationGuideStatus.Success, fresh.Advance(1));
        Assert.Equal(1, fresh.Assignments[0]);
        Assert.True(table.TryReserve(fresh, 0, out var replacement));
        left.Dispose();
        Assert.True(replacement.IsHeld && right.IsHeld);
        right.Dispose();
        replacement.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeldSpace_IsSkippedBeforeSearchAcrossDimensions(bool planarFirst)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world, spatial: !planarFirst);
        Assert.True(world.World.ActiveGrids[0].Configuration.TryNormalize(out var binding));
        var foot = GuidedPathTestScene.Anchor(binding, Cell(7).Index);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Half),
            default, default, TraversalMedia.Solid, default);
        var table = new FormationReservations(world, 2);
        FormationPlacement Batch(bool planar, string map, NavigationWorkBudget budget) => planar
            ? FormationPlacement.ForTopDown(world, [new FormationMember(map, foot.ToVector2d(), Walker, Ground)],
                [new NavigationCellAddress(map, Cell(7).Index)], PathAlgorithm.AStar, budget, table)
            : FormationPlacement.ForSpatial(world, [new FormationMember(map, foot, profile, Ground)],
                [new NavigationEndpoint(foot, map)], PathAlgorithm.AStar, budget, table);

        var held = Batch(planarFirst, "aisle", Budget);
        Assert.Equal(NavigationGuideStatus.Success, held.Advance(1));
        Assert.True(table.TryReserve(held, 0, out var reservation));

        // Republish the same physical space under a new map ID in the other dimension.
        var remove = new NavigationMapRemoveOperation("aisle", 3, world.FrameCount + 1);
        Assert.True(world.Pathing.Admit(remove));
        GuidedPathTestScene.AdvanceUntilApplied(world, remove.Receipt);
        world.LateSimulate();
        var hall = new NavigationMapBuilder("hall", binding);
        if (!planarFirst)
            hall.SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
        hall.AddCell(Cell(7).Index, GuidedPathTestScene.Cell(TraversalMedia.Solid));
        var add = new NavigationMapCommitOperation(new PreparedNavigationMap(hall.Build(), 1),
            OverlayReplacementPolicy.Clear, 4, world.FrameCount + 1);
        Assert.True(world.Pathing.Admit(add));
        GuidedPathTestScene.AdvanceUntilApplied(world, add.Receipt);
        world.LateSimulate();
        Assert.Equal(NavigationGuideStatus.Stale, held.Status);
        Assert.True(reservation.IsHeld);
        var blocked = Batch(!planarFirst, "hall", default);
        Assert.Equal(NavigationGuideStatus.Success, blocked.Advance(1));
        Assert.Null(blocked.Assignments[0]);
        reservation.Dispose();
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, Batch(!planarFirst, "hall", default).Advance(1));
    }

    [Fact]
    public void DeferredPathingReset_BlocksNewClaimsButPreservesExistingHolders()
    {
        var d = TrailblazerWorldContextSettings.Default;
        var settings = new TrailblazerWorldContextSettings(d.OperationLimits, d.MaintenanceBudget,
            d.GuideSampleBudget, d.MovementGroupPadding, d.MaxIngressEntries, d.MaxIngressBytes,
            d.MaxActiveSnapshots, d.MaxActiveSnapshotBytes, maxRetiredSnapshots: 0, maxRetiredSnapshotBytes: 0,
            d.MaxPersistentGraphPages, d.MaxDynamicCellSlotsPerMap, d.MaxDynamicCellSlots, d.NavigationAreaCount,
            d.MaxAreaPolicies, d.MaxAreaRulesPerPolicy, d.MaxAreaRules, d.MaxConcurrentSnapshotLeases, d.QueryLimits);
        using var world = TrailblazerWorldContext.CreateOwned(settings: settings);
        PublishAisle(world);
        var table = new FormationReservations(world, 2);
        var ready = FormationPlacement.ForTopDown(world, [Member(1), Member(2)], [Cell(4), Cell(5)],
            PathAlgorithm.AStar, Budget, table);
        Assert.Equal(NavigationGuideStatus.Success, ready.Advance(2));
        Assert.True(table.TryReserve(ready, 0, out var held));
        var pending = FormationPlacement.ForTopDown(world, [Member(3)], [Cell(4), Cell(6)],
            PathAlgorithm.FlowField, Budget, table);
        Assert.Equal(NavigationGuideStatus.Pending, pending.Advance(1));

        // Keep the old graph physically alive while reset closes it to new work.
        using (var reader = world.Pathing.TryAcquireNavigationGraph())
        {
            Assert.NotNull(reader);
            world.Pathing.Reset();
            Assert.False(table.TryReserve(ready, 1, out _));
            Assert.Equal(NavigationGuideStatus.Stale, ready.Status);
            Assert.Throws<InvalidOperationException>(() => ready.Assignments.ToArray());
            Assert.Equal(NavigationGuideStatus.Stale, pending.Advance(1));
            Assert.True(held.IsHeld);
        }

        world.Simulate();
        world.LateSimulate();
        Assert.Equal(NavigationGuideStatus.Stale, ready.Status);
        Assert.True(held.IsHeld);
        held.Dispose();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Table_IsBoundToOneWorldLifetime(int end)
    {
        using var grid = new GridForge.Grids.GridWorld();
        using var world = TrailblazerWorldContext.Attach(grid);
        PublishAisle(world);
        using var other = TrailblazerWorldContext.CreateOwned();
        var table = new FormationReservations(world, 1);
        var batch = FormationPlacement.ForTopDown(world, [Member(1)], [Cell(4)], PathAlgorithm.AStar, Budget);
        Assert.Equal(NavigationGuideStatus.Success, batch.Advance(1));
        Assert.False(new FormationReservations(other, 1).TryReserve(batch, 0, out _));
        Assert.Throws<ArgumentException>(() => FormationPlacement.ForTopDown(other, [], [], PathAlgorithm.AStar, Budget, table));
        Assert.True(table.TryReserve(batch, 0, out var order));
        switch (end)
        {
            case 0: world.Reset(); break;
            case 1: grid.Reset(); break;
            case 2: world.Dispose(); break;
            case 3: grid.Dispose(); break;
        }
        Assert.False(order.IsHeld);
        Assert.False(table.TryReserve(batch, 0, out _));
        order.Dispose();
    }
}
