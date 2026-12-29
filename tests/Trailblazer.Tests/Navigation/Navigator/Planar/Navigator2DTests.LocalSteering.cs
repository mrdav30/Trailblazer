using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks local forces independently and through accepted top-down movement.</content>
public sealed partial class Navigator2DTests
{
    [Fact]
    public void TopDownGroupForcesMatchTheSpatialEncounterAndShareOneScan()
    {
        using var context = CreateScene(false);
        using var peer = new Host(context, new Vector2d(Fixed64.One, Fixed64.One - Fixed64.Quarter), Fixed64.Half);
        context.Simulate();
        peer.Simulate(Vector2d.Forward);
        peer.Accept(peer.Request.Target.Center);
        peer.LateSimulate();
        context.LateSimulate();
        Assert.Equal(new Vector2d(1, 1), peer.Pose.Center);
        Assert.Equal(Vector2d.Forward * (Fixed64)4, peer.Velocity);

        using var actor = new NavSteering2D(context, "plane", null,
            new NavigationMotionResult2D(new NavigationPose2D(Vector2d.Forward, default),
                NavigationSupportStatus.NotApplicable), peer.NavigationProfile);
        actor.PrewarmMovementGroup();
        var probe = new RegisteredObserver(actor.GlobalId);
        Assert.True(context.World.TryGetGrid(probe.Position, out var grid));
        Assert.NotNull(grid);
        Assert.True(grid.TryAddVoxelOccupant(probe));
        probe.Reads = 0;
        Assert.Equal((Fixed64)10, actor.GroupFactor);
        Assert.Equal(Fixed64.Three, actor.AvoidFactor);
        Assert.Equal(Vector2d.Zero, Sample());
        Assert.Equal(0, probe.Reads);

        // Only the observer opts in. The peer still publishes its group and accepted velocity.
        actor.GroupFactor = (Fixed64)4;
        var goal = Cell(3, 1);
        Assert.Equal(NavigationGuideStatus.Success, peer.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.AStar, Budget, 7));
        actor.BehaviorWeights = new() { Alignment = Fixed64.One };
        Assert.Equal(Vector2d.Zero, Sample());
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.AStar, Budget, 7));
        Assert.Equal(Vector2d.Forward, Sample());
        actor.GroupFactor = Fixed64.Zero;
        Assert.Equal(Vector2d.Zero, Sample());
        actor.GroupFactor = (Fixed64)4;
        actor.BehaviorWeights = new() { Separation = Fixed64.One };
        Assert.Equal(-Vector2d.Right * Fixed64.Half, Sample());
        Assert.True(grid.TryGetVoxel(Cell(0, 1).Index, out var extra));
        Assert.True(grid.TryAddVoxelOccupant(extra!, peer));
        Assert.Equal(-Vector2d.Right * Fixed64.Half, Sample());
        Assert.True(grid.TryRemoveVoxelOccupant(extra!, peer));
        actor.BehaviorWeights = new() { Cohesion = Fixed64.One };
        Assert.Equal(Vector2d.Right, Sample());
        actor.BehaviorWeights = new() { Avoidance = Fixed64.One };
        Assert.Equal(Vector2d.Forward, Sample());
        actor.BehaviorWeights = new()
        {
            Separation = Fixed64.One,
            Alignment = Fixed64.One,
            Cohesion = Fixed64.One,
            Avoidance = Fixed64.One
        };
        probe.Reads = 0;
        Assert.Equal(new Vector2d(Fixed64.Half, Fixed64.Two), Sample());
        Assert.Equal(1, probe.Reads);
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(() => Sample()));
        Assert.Equal(Vector2d.Zero, actor.ComputeCombinedSteering(Vector2d.Right, Fixed64.Zero));

        actor.GroupFactor = Fixed64.Two;
        Assert.Equal(Vector2d.Forward, Sample()); // Exactly on the group boundary.
        actor.AvoidFactor = Fixed64.Two;
        Assert.Equal(Vector2d.Zero, Sample());
        actor.GroupFactor = (Fixed64)4;
        Assert.Equal(new Vector2d(Fixed64.Half, Fixed64.One), Sample());
        actor.BehaviorWeights = new() { Separation = Fixed64.Two, Cohesion = Fixed64.One };
        Assert.Equal(Vector2d.Zero, Sample());
        actor.BehaviorWeights = new() { Cohesion = Fixed64.One, Avoidance = Fixed64.One };
        peer.CancelGuidance();
        Assert.Equal(Vector2d.Zero, Sample());
        actor.AvoidFactor = Fixed64.Three;
        Assert.Equal(Vector2d.Forward, Sample());
        Assert.True(grid.TryRemoveVoxelOccupant(probe));

        Vector2d Sample() => actor.ComputeCombinedSteering(Vector2d.Right, Fixed64.One);
    }

    [Fact]
    public void ARegionalNeighborCannotMoveAnExactDestinationIntoADisconnectedSlot()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        PublishFormationScene(context, isolatedSlot: true);
        using var region = new Host(context, Vector2d.Zero, Fixed64.Quarter);
        using var exact = new Host(context, new Vector2d(2, 2), Fixed64.Quarter, alternateId: true);
        var goal = Cell(3, 1);
        Assert.Equal(NavigationGuideStatus.Success,
            region.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.AStar, Budget, 9, arrivalRadius: Fixed64.Half));
        Assert.Equal(NavigationGuideStatus.Success,
            exact.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.AStar, Budget, 9));
        CompleteJourneys(context, region, exact, frameLimit: 32);
        Assert.Equal(goal, exact.LastCommittedCell?.Address);
    }

    [Fact]
    public void PrewarmingARegionalTrekRefreshesForcesWithoutReplacingItsBlockedGoal()
    {
        using var context = CreateScene(false);
        using var actor = Observer(context);
        using var peer = new Host(context, Vector2d.Right, Fixed64.Quarter);
        Step(context, peer);
        var goal = Cell(2, 0); // The center is blocked. The final approach to cell (1, 0) enters range at x=0.5.
        var range = Fixed64.One + Fixed64.Half;
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.AStar, Budget, 7, arrivalRadius: range));
        Assert.Equal(NavigationGuideStatus.Success,
            peer.ApplyGuidedTrekRequest(goal, Policy.Key, PathAlgorithm.FlowField, Budget, 7, arrivalRadius: range));
        actor.BehaviorWeights = new() { Cohesion = Fixed64.One };
        Assert.Equal(Vector2d.Right, Sample());
        for (int frame = 0; frame < 2; frame++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        Assert.Equal(Vector2d.Zero, Sample());
        peer.PrewarmMovementGroup();
        Assert.Equal(Vector2d.Zero, Sample());
        actor.PrewarmMovementGroup();
        Assert.Equal(Vector2d.Right, Sample());
        Assert.Equal(7, actor.MovementGroupId);
        Assert.Equal(7, peer.MovementGroupId);

        // The peer is ahead. Even a separation weight that cancels or reverses
        // the intended heading must not prevent progress into the goal region.
        actor.GroupFactor = (Fixed64)8;
        actor.BehaviorWeights = new() { Separation = Fixed64.Two };
        for (int frame = 0; frame < 4 && !actor.HasArrived; frame++)
        {
            context.Simulate();
            peer.PrewarmMovementGroup();
            var target = actor.Simulate(Fixed64.Quarter, Vector2d.Right);
            actor.LateSimulate(new NavigationMotionResult2D(new NavigationPose2D(target, default),
                NavigationSupportStatus.NotApplicable));
            context.LateSimulate();
        }
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right * Fixed64.Half, actor.Pose.Center);
        Assert.Equal(-1, actor.MovementGroupId);
        Assert.Equal(Vector2d.Zero, Sample());

        Vector2d Sample() => actor.ComputeCombinedSteering(Vector2d.Right, Fixed64.One);
    }

    [Fact]
    public void EnabledAvoidanceWithoutPeersKeepsTheRoute()
    {
        using var context = CreateScene(false);
        using var actor = Observer(context);
        actor.BehaviorWeights = new() { Avoidance = Fixed64.One };
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        context.Simulate();
        Assert.Equal(Vector2d.Zero, actor.Simulate(Fixed64.One));
        actor.LateSimulate(new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.NotApplicable));
        context.LateSimulate();
        context.Simulate();
        Assert.Equal(Vector2d.Right * Fixed64.Half, actor.Simulate(Fixed64.Half, Vector2d.Right));
        actor.AbortStep();
        context.LateSimulate();
    }

    [Fact]
    public void FailedResidentReadCannotLeaveACommittableStep()
    {
        using var context = CreateScene(false);
        using var actor = Observer(context);
        var peer = new RegisteredObserver(new Guid(1, 0, 0, new byte[8]));
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(peer));
        actor.BehaviorWeights = new() { Avoidance = Fixed64.One };
        actor.AvoidFactor = (Fixed64)8;
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        context.Simulate();
        actor.Simulate(Fixed64.One);
        var result = new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.NotApplicable);
        actor.LateSimulate(result);
        context.LateSimulate();

        context.Simulate();
        peer.FailRead = true;
        Assert.Equal("Neighbor unavailable", Assert.Throws<InvalidOperationException>(
            () => actor.Simulate(Fixed64.One, Vector2d.Right)).Message);
        Assert.False(actor.HasPreparedStep);
        Assert.Throws<InvalidOperationException>(() => actor.LateSimulate(result));
        peer.FailRead = false;
        context.LateSimulate();
        context.Simulate();
        Assert.Equal(Vector2d.Right, actor.Simulate(Fixed64.One, Vector2d.Right));
        actor.AbortStep();
        context.LateSimulate();
    }

    [Fact]
    public void BentStepMustFitInThePlane()
    {
        var center = new Vector2d(Fixed64.Zero, Fixed64.MaxValue);
        Assert.False(PlanarMotion.TryAdvance(center, Vector2d.Right, new Vector2d(Fixed64.Half, Fixed64.Half), out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StrongSidewaysAvoidanceCannotIncreaseTheRemainingDistanceOnAShortLeg(bool fullStep)
    {
        using var context = CreateScene(false);
        using var actor = Observer(context);
        Assert.Equal(NavigationGuideStatus.Success,
            actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        var peer = new PlanarBody(1, new Vector3d(Fixed64.Quarter, Fixed64.One, Fixed64.Zero));
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(0, 0).Index, peer));
        actor.BehaviorWeights = new() { Avoidance = Fixed64.One };
        context.Simulate();
        Assert.Equal(Vector2d.Zero, actor.Simulate(Fixed64.One));
        actor.LateSimulate(new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.NotApplicable));
        context.LateSimulate();

        context.Simulate();
        // A full step along (1, 2) has positive forward projection yet ends farther from (1, 0).
        Assert.Equal(Vector2d.Forward * Fixed64.Two, actor.ComputeCombinedSteering(Vector2d.Right, Fixed64.One));
        // The raw sample above includes overlap. Ask for the same bend on the guided leg.
        actor.BehaviorWeights = new() { Avoidance = Fixed64.Two };
        var budget = fullStep ? Fixed64.One : Fixed64.One - Fixed64.MinIncrement;
        var target = actor.Simulate(budget, Vector2d.Right);
        Assert.Equal(Vector2d.Right * budget, target);
        actor.LateSimulate(new NavigationMotionResult2D(new NavigationPose2D(target, default),
            NavigationSupportStatus.NotApplicable));
        context.LateSimulate();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RejectedBendReusesTheMotorSpeedSelectedForTheOriginalLeg(bool reachesWaypoint)
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter);
        Assert.Equal(NavigationGuideStatus.Success,
            host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
        for (int frame = 0; frame < 4; frame++)
            Step(context, host);

        var remaining = Vector2d.Right * Fixed64.Quarter;
        var start = host.Pose.Center;
        Assert.Equal(remaining, Vector2d.Right - start);
        var peer = new PlanarBody(1, new Vector3d(start.X + Fixed64.Eighth, Fixed64.One, Fixed64.Zero))
        {
            TopDownCell = Cell(1, 0)
        };
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(1, 0).Index, peer));
        host.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.One };
        Assert.Equal(Vector2d.Forward * (Fixed64)4,
            host.Steering.ComputeCombinedSteering(host.Velocity, host.Velocity.Magnitude));

        // Both a complete step and a shorter step that would increase the distance go straight.
        host.Steering.BehaviorWeights = new() { Avoidance = (Fixed64)4 };
        var speed = reachesWaypoint ? (Fixed64)4 : Fixed64.Three + Fixed64.Half;
        int selections = 0;
        host.SelectGuidedSpeed = (leg, _) =>
        {
            Assert.Equal(remaining, leg);
            selections++;
            return TrekSpeed.FromUnitsPerSecond(speed);
        };
        Step(context, host);
        Assert.Equal(1, selections);
        Assert.Equal(start + Vector2d.Right * speed * context.DeltaTime, host.Pose.Center);
        Assert.Equal(Vector2d.Right * speed, host.Velocity);
        Assert.Equal(reachesWaypoint, host.HasArrived);
    }

    // The resident scan reads each registered position. Self exclusion then discards this
    // registration before any force calculation can read it a second time.
    private sealed class RegisteredObserver(Guid id) : ISteeringNeighbor2D
    {
        public Guid GlobalId => id;
        public byte OccupantGroupId => 1;
        public Fixed64 Radius => Fixed64.Half;
        public NavigationCellAddress? TopDownCell => Cell(0, 1);
        public Vector2d Velocity => Vector2d.Right;
        internal int Reads;
        internal bool FailRead;
        public Vector3d Position
        {
            get
            {
                if (FailRead)
                    throw new InvalidOperationException("Neighbor unavailable");
                Reads++;
                return new Vector3d(0, 1, 1);
            }
        }
    }

    [Fact]
    public void SideViewNeverAppliesTopDownLocalForces()
    {
        using var context = CreateScene(false);
        var side = new GridConfiguration(new Vector3d(6, 0, -1), new Vector3d(7, 1, 2));
        Assert.True(context.World.TryAddGrid(side, out _));
        PublishLayer(context, new NavigationMapBuilder("side", side)
            .SetPlanarLayer(NavigationMode2D.SideView, 1, Fixed64.One).SetDefaultCell(Open).Build(), 3);
        using var host = new SideViewNeighbor(context);
        var steering = host.Steering!;
        steering.BehaviorWeights = GroupBehaviorWeights.Default;
        Assert.Equal(Vector2d.Zero, steering.ComputeCombinedSteering(Vector2d.Right, Fixed64.One));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TopDownAvoidanceRanksDistanceThenIdentityRegardlessOfInsertion(bool lowerFirst)
    {
        using var context = CreateScene(false);
        using var actor = Observer(context);
        var center = new Vector3d(0, 1, 0);
        var lower = new PlanarBody(1, center + Vector3d.Right * Fixed64.Quarter);
        var higher = new PlanarBody(256, center - Vector3d.Right * Fixed64.Quarter);
        Assert.True(context.World.TryGetGrid(center, out var grid));
        Assert.NotNull(grid);
        Assert.True(grid.TryAddVoxelOccupant(Cell(0, 0).Index, lowerFirst ? lower : higher));
        Assert.True(grid.TryAddVoxelOccupant(Cell(0, 0).Index, lowerFirst ? higher : lower));
        Assert.True(grid.TryAddVoxelOccupant(new PlanarBody(2, center)));
        actor.GroupFactor = Fixed64.Zero;
        actor.BehaviorWeights = new() { Avoidance = Fixed64.Half };
        Assert.Equal(Vector2d.Forward, actor.ComputeCombinedSteering(Vector2d.Right, Fixed64.One));
        Assert.Equal(Vector2d.Zero, actor.ComputeCombinedSteering(Vector2d.Forward, Fixed64.One));
        Assert.True(grid.TryAddVoxelOccupant(Cell(0, 0).Index, new PlanarBody(257, center - Vector3d.Right * Fixed64.Eighth)));
        Assert.Equal(-Vector2d.Forward * Fixed64.Two, actor.ComputeCombinedSteering(Vector2d.Right, Fixed64.MinIncrement));
        Assert.Throws<ArgumentOutOfRangeException>(() => actor.GroupFactor = -Fixed64.One);
        Assert.Throws<ArgumentOutOfRangeException>(() => actor.AvoidFactor = -Fixed64.One);
        Assert.Equal(Fixed64.Zero, actor.GroupFactor);
        Assert.Equal(Fixed64.Three, actor.AvoidFactor);
    }

    [Fact]
    public void GuidedTopDownDodgeKeepsTheAcceptedTraceWhenRegistrationOrderChanges()
    {
        var trace = Run(lowerFirst: true);
        Assert.True(trace[0].X > Fixed64.Quarter && trace[0].Y > Fixed64.Zero);
        Assert.Equal(trace, Run(lowerFirst: false));

        static Vector2d[] Run(bool lowerFirst)
        {
            using var context = CreateScene(false);
            using var host = new Host(context, default, Fixed64.Quarter);
            Assert.Equal(NavigationGuideStatus.Success,
                host.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, PathAlgorithm.AStar, Budget));
            Step(context, host);
            Step(context, host);
            Assert.Equal(Vector2d.Right * Fixed64.Quarter, host.Pose.Center);

            var center = new Vector3d(host.Pose.Center.X, Fixed64.One, Fixed64.Zero);
            var lower = new PlanarBody(1, center + Vector3d.Right * Fixed64.Eighth);
            var higher = new PlanarBody(256, center - Vector3d.Right * Fixed64.Eighth);
            Assert.True(context.World.TryGetGrid(center, out var grid));
            Assert.NotNull(grid);
            Assert.True(grid.TryAddVoxelOccupant(Cell(0, 0).Index, lowerFirst ? lower : higher));
            Assert.True(grid.TryAddVoxelOccupant(Cell(0, 0).Index, lowerFirst ? higher : lower));
            host.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.Quarter };
            var accepted = new Vector2d[3];
            for (int i = 0; i < accepted.Length; i++)
            {
                Step(context, host);
                accepted[i] = host.Pose.Center;
            }
            return accepted;
        }
    }

    [Fact]
    public void ManualMovementOnlyDodgesWhenTheHostAppliesTheForce()
    {
        using var context = CreateScene(false);
        using var manual = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Motor);
        using var assisted = new Host(context, default, Fixed64.Quarter, alternateId: true);
        var peer = new PlanarBody(1, new Vector3d(Fixed64.One - Fixed64.Quarter, Fixed64.One, Fixed64.Zero))
        {
            TopDownCell = Cell(1, 0)
        };
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(1, 0).Index, peer));
        var steering = assisted.Steering!;
        steering.BehaviorWeights = new() { Avoidance = Fixed64.Half };
        // Start from rest, then pass within range with a nonzero accepted velocity.
        for (int frame = 1; frame <= 2; frame++)
        {
            context.Simulate();
            manual.Simulate(Vector2d.Right);
            assisted.Simulate(Vector2d.Right);
            Assert.Equal(Vector2d.Right * Fixed64.Quarter * (Fixed64)frame, manual.Request.Target.Center);
            Assert.Equal(manual.Request.Target.Center, assisted.Request.Target.Center);
            manual.Accept(manual.Request.Target.Center);
            assisted.Accept(assisted.Request.Target.Center);
            manual.LateSimulate();
            assisted.LateSimulate();
            context.LateSimulate();
        }

        context.Simulate();
        var adjustment = steering.ComputeCombinedSteering(assisted.Velocity, assisted.Velocity.Magnitude);
        Assert.Equal(Vector2d.Forward, adjustment);
        var move = (Vector2d.Right + adjustment) * Fixed64.Half;
        assisted.Simulate(move);
        Assert.Equal(assisted.Pose.Center + move * Fixed64.Quarter, assisted.Request.Target.Center);
        assisted.Accept(assisted.Request.Target.Center);
        assisted.LateSimulate();
        context.LateSimulate();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void GuidedAvoidanceUsesAcceptedVelocityAndRetriesABlockedLeg(PathAlgorithm algorithm, bool motorized)
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter,
            modules: motorized ? NavigatorModules.Motor | NavigatorModules.Steering : NavigatorModules.Steering);
        using var direct = Observer(context);
        var peer = new PlanarBody(1, new Vector3d(Fixed64.One - Fixed64.Quarter, Fixed64.One, Fixed64.Zero))
        {
            TopDownCell = Cell(1, 0)
        };
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(1, 0).Index, peer));
        var goal = Cell(1, 0);
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(goal, Policy.Key, algorithm, Budget));
        Assert.Equal(NavigationGuideStatus.Success, direct.ApplyGuidedTrekRequest(goal, Policy.Key, algorithm, Budget));
        var motor = motorized ? new NavMotor2D(context, NavigationMode2D.TopDown, At(default),
            host.Motor!.Handler.Profile.CreateForActor(), direct.NavigationProfile.Capabilities) : null;
        direct.BehaviorWeights = host.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.One };
        var first = Vector2d.Right * Fixed64.Quarter;
        Assert.Equal(Vector2d.Zero, Frame()); // Consume the source.
        Assert.Equal(first, Frame()); // From rest there is no dodge.
        int selections = 0;
        if (motorized)
            host.SelectGuidedSpeed = (remaining, speed) =>
            {
                selections++;
                Assert.Equal(Vector2d.Right - first, remaining);
                return speed;
            };
        var dodge = Frame(block: true);
        Assert.True(dodge.X > first.X && dodge.Y > Fixed64.Zero);
        Assert.Equal(dodge.X - first.X, dodge.Y); // One unit of forward intent and one unit of avoidance.
        Assert.True(Vector2d.CompareMagnitudeSquared(dodge - first, first) <= 0);
        if (motorized)
        {
            Assert.Equal(1, selections);
            host.SelectGuidedSpeed = null;
        }
        Assert.Equal(NavigationStepOutcome.Blocked, direct.LastStepOutcome);
        Assert.Equal(Vector2d.Zero, host.Velocity);
        Assert.Equal(first * Fixed64.Two, Frame());
        direct.BehaviorWeights = host.Steering!.BehaviorWeights = default;
        Assert.Equal(first * Fixed64.Three, Frame());
        Assert.Equal(Vector2d.Right, Frame());
        Assert.True(host.HasArrived && direct.HasArrived);

        Vector2d Frame(bool block = false)
        {
            context.Simulate();
            var target = motor == null
                ? direct.Simulate(Fixed64.Quarter, host.Velocity)
                : PlanarMovement.Simulate(motor, direct).Target.Center;
            if (motorized)
                host.Simulate();
            else
                host.Simulate(Fixed64.Quarter);
            Assert.Equal(host.Request.Target.Center, target);
            Assert.Equal(host.Steering!.PreparedHeading, direct.PreparedHeading);
            Assert.Equal(host.GuidanceStatus, direct.GuidanceStatus);
            var accepted = block ? direct.Pose.Center : target;
            var result = At(accepted);
            motor?.LateSimulate(result);
            direct.LateSimulate(result);
            host.Accept(accepted);
            host.LateSimulate();
            context.LateSimulate();
            Assert.Equal(host.Pose.Center, direct.Pose.Center);
            Assert.Equal(host.LastStepOutcome, direct.LastStepOutcome);
            Assert.Equal(host.HasArrived, direct.HasArrived);
            return target;
        }

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }
}
