using System;
using Chronicler;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Tests.Navigation.MovementGroups.StationAisle;

namespace Trailblazer.Tests.Navigation.MovementGroups;

/// <summary>Restores host orders and exact places before reopening the queue.</summary>
public sealed class FormationCheckpointTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void Checkpoint_ReclaimsBothStationsBeforeServingTheWaiter(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world);
        using var parked = new Worker(world, 2) { Order = 41, Station = 3 };
        using var approaching = new Worker(world, 5) { Order = 42, Station = 12 };
        using var waiting = new Worker(world, 0) { Order = 43 };
        var reservations = new FormationReservations(world, 3);
        Assert.True(TryHold(world, reservations, parked, parked.Station, out var first));
        Assert.True(TryHold(world, reservations, approaching, approaching.Station, out var second));
        parked.WalkTo(parked.Station);
        approaching.WalkTo(approaching.Station);
        WalkUntilArrival(world, parked, approaching, waiting);
        Assert.True(approaching.Pose.Center.X > (Fixed64)5);
        var a = SerializationUtility.SerializeRecord(parked, memoryPack);
        var b = SerializationUtility.SerializeRecord(approaching, memoryPack);
        var c = SerializationUtility.SerializeRecord(waiting, memoryPack);

        // Validate the entire load in a fresh world. Even a conflict on the second
        // restored order must leave both live claims and the active journey alone.
        Assert.Null(Restore(SerializationUtility.SetPayloadValue(b, memoryPack, parked.Station, "Station")));
        Assert.True(first.IsHeld && second.IsHeld);
        var resumed = Restore(b);
        Assert.NotNull(resumed);
        var live = Finish(world, reservations, parked, approaching, waiting, first, second);
        Assert.Equal(live.Events, resumed.Value.Events);
        // Only the worker already en route can need a frame to accept its fresh start anchor.
        Assert.InRange(resumed.Value.Arrival, live.Arrival, live.Arrival + 1);

        (long[] Events, long Arrival)? Restore(object approach)
        {
            using var staged = TrailblazerWorldContext.CreateOwned();
            PublishAisle(staged);
            // Register in reverse. Rebuild the saved assignments in command order,
            // even though the first shell registered is eligible for either job.
            using var queued = new Worker(staged, 0);
            using var enRoute = new Worker(staged, 5);
            using var atWork = new Worker(staged, 2);
            SerializationUtility.PopulateRecord(queued, c, memoryPack);
            SerializationUtility.PopulateRecord(enRoute, approach, memoryPack);
            SerializationUtility.PopulateRecord(atWork, a, memoryPack);
            Assert.Equal(approaching.Pose, enRoute.Pose);
            var restored = new FormationReservations(staged, 3);
            Assert.True(TryHold(staged, restored, atWork, atWork.Station, out var occupied));
            if (!TryHold(staged, restored, enRoute, enRoute.Station, out var reserved))
            {
                occupied.Dispose();
                return null;
            }
            return Finish(staged, restored, atWork, enRoute, queued, occupied, reserved);
        }
    }

    private static (long[] Events, long Arrival) Finish(
        TrailblazerWorldContext world, FormationReservations reservations,
        Worker parked, Worker approaching, Worker waiting, FormationReservation first, FormationReservation second)
    {
        Assert.True(parked.HasArrived);
        Assert.False(approaching.HasArrived);
        Assert.Equal(-1, waiting.Station);
        Assert.False(TryHold(world, reservations, waiting, parked.Station, out _));
        Assert.False(TryHold(world, reservations, waiting, approaching.Station, out _));

        long start = world.FrameCount;
        parked.WalkTo(4);
        WalkUntilArrival(world, parked, approaching, waiting);
        Assert.Equal(new Vector2d(4, 0), parked.Pose.Center);
        long departure = world.FrameCount - start;
        first.Dispose();
        Assert.False(first.IsHeld);
        Assert.True(TryHold(world, reservations, waiting, parked.Station, out var next));
        waiting.Station = parked.Station;
        waiting.WalkTo(waiting.Station);
        WalkUntilArrival(world, waiting, approaching, parked);
        Assert.False(approaching.HasArrived);
        long staffed = world.FrameCount - start;
        WalkUntilArrival(world, approaching, waiting, parked);
        Assert.Equal(new Vector2d(waiting.Station, 0), waiting.Pose.Center);
        Assert.Equal(new Vector2d(approaching.Station, 0), approaching.Pose.Center);
        Assert.True(next.IsHeld && second.IsHeld);
        next.Dispose();
        second.Dispose();
        return ([parked.Order, parked.Station, departure, waiting.Order, waiting.Station, staffed,
            approaching.Order, approaching.Station], world.FrameCount - start);
    }

    private static bool TryHold(TrailblazerWorldContext world, FormationReservations reservations,
        Worker worker, int station, out FormationReservation reservation)
    {
        var member = new FormationMember("aisle", worker.Pose.Center, worker.NavigationProfile, Ground);
        var placement = FormationPlacement.ForTopDown(world, [member], [Cell(station)], PathAlgorithm.AStar, Budget);
        Assert.Equal(NavigationGuideStatus.Success, placement.Advance(1));
        Assert.Equal(0, placement.Assignments[0]);
        return reservations.TryReserve(placement, 0, out reservation);
    }

    private static void WalkUntilArrival(TrailblazerWorldContext world, Worker leader, params Worker[] others)
    {
        for (int frame = 0; frame < 64 && !leader.HasArrived; frame++)
        {
            world.Simulate();
            leader.Simulate(Fixed64.Quarter);
            foreach (var other in others)
                other.Simulate(Fixed64.Quarter);
            leader.LateSimulate();
            foreach (var other in others)
                other.LateSimulate();
            world.LateSimulate();
        }
        Assert.True(leader.HasArrived);
    }

    private sealed class Worker(TrailblazerWorldContext world, int start) : Navigator2D(
        world, "aisle", new Guid(start + 1, 0, 0, new byte[8]), new NavigationPose2D(new Vector2d(start, 0), default),
        Fixed64.Half, default, TraversalMedium.Solid, modules: NavigatorModules.Steering)
    {
        public int Order;
        public int Station = -1;
        private NavigationPose2D _target;

        public override void RecordData(IChronicler chronicler)
        {
            base.RecordData(chronicler);
            RecordValues.Look(chronicler, ref Order, "Order", 0);
            RecordValues.Look(chronicler, ref Station, "Station", -1);
        }

        public void WalkTo(int x) => Assert.Equal(NavigationGuideStatus.Success,
            ApplyGuidedTrekRequest(Cell(x), Ground, PathAlgorithm.AStar, Budget));

        protected override void SubmitMotionTarget(in NavigationMotionRequest2D request) => _target = request.Target;
        protected override NavigationMotionResult2D ReadAcceptedMotion(NavigationMotionRequest2D? request) =>
            new(_target, NavigationSupportStatus.NotApplicable);
    }
}
