using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Tests.Navigation.MovementGroups.StationAisle;

namespace Trailblazer.Tests.Navigation.MovementGroups;

/// <summary>Separates refusal of a station order from losing the route after accepting it.</summary>
public sealed class FormationHandoffTests
{
    private const string Map = "aisle";
    private const int Group = 7;

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    public void TopDown_OnlyAnAcceptedOrderRetiresTheApproach(PathAlgorithm algorithm, NavigationAcquisitionMode mode)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world);
        var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            default, default, default, default, TraversalMedia.Solid, default);
        using var worker = new NavSteering2D(world, Map, new Guid(1, 0, 0, new byte[8]), At(Vector2d.Zero), profile);
        worker.ConfigureAcquisitionMode(mode);
        bool scheduled = mode == NavigationAcquisitionMode.Scheduled;
        var accepted = scheduled ? NavigationGuideStatus.Pending : NavigationGuideStatus.Success;
        var reservations = new FormationReservations(world, 2);
        var original = Claim(4);
        Assert.Equal(accepted, worker.ApplyGuidedTrekRequest(Cell(4), Ground, algorithm, Budget, groupId: Group));
        for (int frame = 0; frame < 16 && worker.Pose.Center == Vector2d.Zero; frame++)
            Step();
        var before = worker.Pose.Center;
        Assert.True(before.X > Fixed64.Zero);
        var cost = worker.GuideCost;
        Assert.True(cost > Fixed64.Zero);

        using (var proposed = Claim(8))
            Assert.Equal(NavigationGuideStatus.InvalidProfile, worker.ApplyGuidedTrekRequest(
                Cell(8), Ground, algorithm, Budget, destinationMedium: TraversalMedium.Gas));
        Assert.True(original.IsHeld);
        Assert.Equal(Group, worker.MovementGroupId);
        Assert.Equal(NavigationGuideStatus.Success, worker.GuidanceStatus);
        Assert.Equal(cost, worker.GuideCost);
        Step();
        Assert.True(worker.Pose.Center.X > before.X);

        var far = Claim(8);
        var gate = CloseGate(world);
        Step();
        Assert.Equal(NavigationOperationStatus.Applied, gate.Status);
        // Publication can invalidate the approach too. Let its owner reacquire first.
        for (int frame = 0; frame < 16 && worker.GuidanceStatus != NavigationGuideStatus.Success; frame++)
            Step();
        Assert.Equal(NavigationGuideStatus.Success, worker.GuidanceStatus);
        cost = worker.GuideCost;
        var handoff = worker.Pose.Center;

        // The far station exists but the aisle is cut. Only Scheduled accepts this order.
        var result = worker.ApplyGuidedTrekRequest(Cell(8), Ground, algorithm, Budget);
        if (scheduled)
        {
            Assert.Equal(NavigationGuideStatus.Pending, result);
            original.Dispose();
            Assert.Equal(-1, worker.MovementGroupId);
            for (int frame = 0; frame < 16 && worker.IsAwaitingGuidance; frame++)
                Step();
            Assert.Equal(NavigationGuideStatus.NoPath, worker.GuidanceStatus);
            Assert.True(far.IsHeld);
            Step();
            Assert.Equal(handoff, worker.Pose.Center);
            Assert.False(worker.HasArrived);
        }
        else
        {
            Assert.Equal(NavigationGuideStatus.NoPath, result);
            Assert.True(original.IsHeld);
            Assert.Equal(Group, worker.MovementGroupId);
            Assert.Equal(cost, worker.GuideCost);
            Step();
            Assert.True(worker.Pose.Center.X > handoff.X);
        }

        far.Dispose();
        using var replacement = Claim(6);
        Assert.Equal(accepted, worker.ApplyGuidedTrekRequest(Cell(6), Ground, algorithm, Budget));
        if (!scheduled)
            original.Dispose();
        for (int frame = 0; frame < 48 && !worker.HasArrived; frame++)
            Step();
        Assert.True(worker.HasArrived);
        Assert.Equal(new Vector2d(6, 0), worker.Pose.Center);
        Assert.True(replacement.IsHeld);

        FormationReservation Claim(int x) => Reserve(reservations, FormationPlacement.ForTopDown(world,
            [new FormationMember(Map, worker.Pose.Center, profile, Ground)], [Cell(x)], algorithm, Budget, reservations));

        void Step()
        {
            world.Simulate();
            worker.LateSimulate(At(worker.Simulate(Fixed64.Quarter)));
            world.LateSimulate();
        }

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    public void Spatial_AnAcceptedOrderRetiresTheApproachBeforeSearch(PathAlgorithm algorithm, NavigationAcquisitionMode mode)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        PublishAisle(world, spatial: true);
        Assert.True(world.World.ActiveGrids[0].Configuration.TryNormalize(out var binding));
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Half),
            default, default, TraversalMedia.Solid, default);
        var worker = new Worker(world);
        worker.Setup(Foot(0) + Vector3d.Up * Fixed64.Half, profile, globalId: new Guid(1, 0, 0, new byte[8]));
        try
        {
            worker.Initialize(new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                SurfaceLevel = Foot(0).Y,
                GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
            }, NavigatorModules.Steering);
            var steering = worker.Steering!;
            steering.ConfigureAcquisitionMode(mode);
            steering.WaypointTolerance = Fixed64.Zero;
            var reservations = new FormationReservations(world, 2);
            var original = Claim(4);
            var stale = Query(8);
            var proposed = Claim(8);
            worker.ApplyGuidedTrekRequest(Query(4, Fixed64.Quarter), groupId: Group);
            for (int frame = 0; frame < 16 && worker.FootPosition == Foot(0); frame++)
                Step();
            var before = worker.FootPosition;
            Assert.True(before.X > Foot(0).X);
            Assert.True(steering.HasNavigationGuidance);

            // The captured foot no longer matches the actor. Rejection leaves its guide live.
            Assert.Throws<ArgumentException>(() => worker.ApplyGuidedTrekRequest(stale));
            proposed.Dispose();
            Assert.True(original.IsHeld);
            Assert.Equal(Group, steering.MovementGroupID);
            Assert.True(steering.HasNavigationGuidance);
            Step();
            Assert.True(worker.FootPosition.X > before.X);
            var far = Claim(8);
            var gate = CloseGate(world);
            Step();
            Assert.Equal(NavigationOperationStatus.Applied, gate.Status);
            var handoff = worker.FootPosition;

            // Even Immediate searches on a heading update, after retiring the group route.
            worker.ApplyGuidedTrekRequest(Query(8));
            original.Dispose();
            Assert.False(steering.IsInGroup);
            Assert.False(steering.HasNavigationGuidance);
            for (int frame = 0; frame < 16 && steering.ShouldMove; frame++)
                Step();
            Assert.Equal(NavigationGuideStatus.NoPath, steering.LastAcquisitionStatus);
            Assert.True(far.IsHeld);
            far.Dispose();
            Step();
            Assert.Equal(handoff, worker.FootPosition);
            Assert.False(steering.IsAtDestination);

            using var replacement = Claim(6);
            worker.ApplyGuidedTrekRequest(Query(6));
            for (int frame = 0; frame < 48 && !steering.IsAtDestination; frame++)
                Step();
            Assert.True(steering.IsAtDestination);
            Assert.Equal(Foot(6), worker.FootPosition);
            Assert.True(replacement.IsHeld);

            FormationReservation Claim(int x) => Reserve(reservations, FormationPlacement.ForSpatial(world,
                [new FormationMember(Map, worker.FootPosition, profile, Ground)], [new NavigationEndpoint(Foot(x), Map)],
                algorithm, Budget, reservations));
        }
        finally
        {
            worker.Reset();
        }

        Vector3d Foot(int x) => GuidedPathTestScene.Anchor(binding, Cell(x).Index);

        PathQuery Query(int x, Fixed64? radius = null) => new(
            new NavigationEndpoint(worker.FootPosition, Map), new NavigationEndpoint(Foot(x), Map), profile, Ground,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm, Budget,
            allowTransitions: false, arrivalRadius: radius);

        void Step()
        {
            world.Simulate();
            worker.Simulate(Fixed64.Quarter);
            worker.LateSimulate();
            world.LateSimulate();
        }
    }

    private sealed class Worker(TrailblazerWorldContext world) : Navigator(world)
    {
        public override void CheckTrekCondition() => SetGroundContact(FootPosition.Y, Vector3d.Up);
    }

    private static FormationReservation Reserve(FormationReservations reservations, FormationPlacement placement)
    {
        Assert.Equal(NavigationGuideStatus.Success, placement.Advance(1));
        Assert.True(reservations.TryReserve(placement, 0, out var reservation));
        return reservation;
    }

    private static NavigationOperationReceipt CloseGate(TrailblazerWorldContext world)
    {
        var delta = new NavigationMapOverlayDelta(Map, cells: [NavigationCellOverlayOperation.Suppress(Cell(7).Index)]);
        var change = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(
            new NavigationOverlayTransaction([delta])), 3, world.FrameCount + 1);
        Assert.True(world.Pathing.Admit(change));
        return change.Receipt;
    }
}
