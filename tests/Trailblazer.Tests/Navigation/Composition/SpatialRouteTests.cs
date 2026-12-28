using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Composition;

/// <summary>A host walking the same routes with and without a Navigator.</summary>
public sealed class SpatialRouteTests
{
    private sealed class Walker(PathQuery query) : ISteer
    {
        public Guid GlobalId { get; } = new(1, 0, 0, new byte[8]);
        public NavigationAgentProfile NavigationProfile => query.Agent;
        public Vector3d Position { get; set; } = query.Start.Position + Vector3d.Up * query.Agent.Shape.RootToFootOffsetY;
        public Vector3d Foot => Position - Vector3d.Up * NavigationProfile.Shape.RootToFootOffsetY;
        public Vector3d Velocity { get; set; }
        public Vector3d Acceleration { get; set; }
        public Fixed64 StuckThresholdSpeed { get; set; }

        public void Accept(Vector3d position, Fixed64 invDeltaTime, NavSteering steering)
        {
            var velocity = (position - Position) * invDeltaTime;
            Acceleration = (velocity - Velocity) * invDeltaTime;
            StuckThresholdSpeed = steering.GetStuckThresholdSpeed(Acceleration);
            Velocity = velocity;
            Position = position;
        }
    }

    private sealed class Controller(TrailblazerWorldContext world) : Navigator(world)
    {
        public override void CheckTrekCondition() => SetGroundContact(Fixed64.Zero, Vector3d.Up);
        public Vector3d Travel => _locomotionDisplacement;
        public Vector3d Heading => _frameRequest.Direction;
        public FixedQuaternion ProposedRotation => GetPendingFrameRotation();
        public void Accept(Vector3d position) => CommitResolvedMotion(position, Vector3d.Zero);
    }

    [Fact]
    public void WalkerClipsAtTheBendHoldsForTwoTurnsAndFinishesTheShortLastStep()
    {
        using var direct = TrailblazerWorldContext.CreateOwned();
        using var integrated = TrailblazerWorldContext.CreateOwned();
        var query = PublishBend(direct);
        var other = PublishBend(integrated);
        var ground = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
        };
        var walker = new Walker(query);
        var steering = new NavSteering(direct);
        var motor = new NavMotor(direct, ground);
        var turn = new NavTurning(direct, query.Agent.Shape.Radius);
        var actor = new Controller(integrated);
        var previous = walker.Position;
        var rotation = FixedQuaternion.Identity;
        var right = Vector3d.Right;
        var forward = Vector3d.Forward;
        var quarter = Fixed64.Quarter;
        var half = Fixed64.Half;
        var eighth = Fixed64.FromFraction(1, 8);
        try
        {
            actor.Setup(walker.Position, other.Agent, globalId: walker.GlobalId);
            actor.Initialize(ground);
            actor.FaceMovement = false;
            Tune(steering, motor, turn);
            Tune(actor.Steering!, actor.Motor!, actor.Turning!);
            steering.ApplyGuidedTrekRequest(query, walker, TraversalMedium.Solid);
            actor.ApplyGuidedTrekRequest(other, TrekSpeed.Fast);

            Step(right, quarter);
            Step(right, half);
            Step(right, quarter, clip: true);
            Step(right, eighth);
            Assert.Equal(query.Start.Position + right, walker.Foot);

            // Watch the left flank and then look back while holding the corner.
            foreach (var aim in new[] { turn, actor.Turning! })
            {
                aim.RetargetTurnDirection(forward, Vector3d.Left);
                aim.RequestTurnDirection(forward, -forward);
            }
            actor.SetGuidedTrekSpeed(TrekSpeed.Stationary);
            Step(forward, default, hold: true);
            Assert.True(turn.HasPendingTurn);
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Left), rotation);
            Step(forward, default, hold: true);
            Assert.False(turn.HasPendingTurn);
            Assert.Equal(FixedQuaternion.FromDirection(-forward), rotation);

            actor.SetGuidedTrekSpeed(TrekSpeed.Fast);
            Step(forward, quarter);
            Step(forward, half);
            Step(forward, quarter, braking: true);
            Assert.Equal(query.End.Position, walker.Foot);
            Assert.False(steering.IsAtDestination);
            // Spatial steering observes the accepted foot on its next sample.
            Step(default, default);
            Assert.True(steering.IsAtDestination);
            Step(default, default);
            Assert.Equal(query.End.Position, walker.Foot);
        }
        finally
        {
            steering.StopMove();
            actor.Reset();
        }

        void Step(Vector3d direction, Fixed64 distance, bool clip = false, bool hold = false, bool braking = false)
        {
            direct.Simulate();
            integrated.Simulate();
            var heading = steering.Simulate(walker, out var instruction);
            Assert.Null(instruction);
            Assert.Equal(braking ? direction * half : direction, heading);
            var request = new TrekRequest
            {
                Origin = walker.Position,
                FootPosition = walker.Foot,
                Rotation = rotation,
                Direction = heading,
                Speed = hold ? TrekSpeed.Stationary : TrekSpeed.Fast
            };
            Assert.True(heading == default
                ? motor.Simulate(request, out var travel, out var carry, out _)
                : SpatialMovement.Simulate(motor, steering, request, out travel, out carry, out _));
            Assert.Equal(default, carry);
            var proposed = turn.Simulate(walker.Position, previous, rotation.Rotate(forward), rotation);
            actor.Simulate();
            Assert.Equal(heading, actor.Heading);
            Assert.Equal(steering.ApproachTarget, actor.Steering!.ApproachTarget);
            Assert.Equal(steering.IsAtDestination, actor.Steering.IsAtDestination);
            Assert.Equal(proposed, actor.ProposedRotation);
            Assert.Equal(direction * distance, travel);
            Assert.Equal(travel, actor.Travel);

            // The host supplies the same physical result to both runs.
            var accepted = walker.Position + (clip ? travel * half : travel);
            previous = walker.Position;
            walker.Accept(accepted, direct.InvDeltaTime, steering);
            rotation = proposed;
            turn.LateSimulate(rotation);
            motor.LateSimulate(accepted, previous, rotation, ground, walker.Foot);
            actor.Accept(accepted);
            direct.LateSimulate();
            integrated.LateSimulate();

            Assert.Equal(walker.Position, actor.Position);
            Assert.Equal(walker.Velocity, actor.Velocity);
            Assert.Equal(walker.Velocity.Magnitude, actor.Speed);
            Assert.Equal(walker.Acceleration, actor.Acceleration);
            Assert.Equal(walker.StuckThresholdSpeed, actor.StuckThresholdSpeed);
            Assert.Equal(motor.Handler.Move.FrameVelocity, actor.Motor!.Handler.Move.FrameVelocity);
            Assert.Equal(rotation, actor.Rotation);
            Assert.Equal(turn.HasPendingTurn, actor.Turning!.HasPendingTurn);
            Assert.Equal(turn.TargetReached, actor.Turning.TargetReached);
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Immediate, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(PathAlgorithm.FlowField, NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false, 4)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false, 5)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false, 3)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, false, 1)]
    [InlineData(PathAlgorithm.AStar, NavigationAcquisitionMode.Immediate, true, 60, true)]
    public void SharpTurnsTowardTheGoalKeepMovingWithoutAStuckRetry(
        PathAlgorithm algorithm, NavigationAcquisitionMode mode, bool ranged = false, int rate = 32,
        bool crossWaypoint = false)
    {
        using var direct = TrailblazerWorldContext.CreateOwned();
        using var integrated = TrailblazerWorldContext.CreateOwned();
        var query = PublishLane(direct, algorithm, ranged, rate, crossWaypoint);
        var other = PublishLane(integrated, algorithm, ranged, rate, crossWaypoint);
        var walker = new Walker(query);
        var steering = new NavSteering(direct);
        var actor = new Controller(integrated);
        try
        {
            actor.Setup(walker.Position, other.Agent, globalId: walker.GlobalId);
            actor.Initialize(new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
            });
            actor.FaceMovement = false;
            actor.Steering!.ConfigureAcquisitionMode(mode);
            steering.ConfigureAcquisitionMode(mode);
            if (crossWaypoint)
                actor.Steering.WaypointTolerance = steering.WaypointTolerance = Fixed64.Zero;
            steering.ApplyGuidedTrekRequest(query, walker, TraversalMedium.Solid);
            actor.ApplyGuidedTrekRequest(other, TrekSpeed.Fast);

            int samples = crossWaypoint ? 18 : 11;
            int moved = 0;
            for (int frame = 0; frame < 64 && moved < samples; frame++)
            {
                direct.Simulate();
                integrated.Simulate();
                var heading = steering.Simulate(walker, out _);
                actor.Simulate();
                Assert.Equal(heading, actor.Heading);
                Assert.Equal(steering.IsAwaitingGuidance, actor.Steering.IsAwaitingGuidance);
                var accepted = walker.Position;
                if (moved == 0 && steering.IsAwaitingGuidance)
                    Assert.Equal(Vector3d.Zero, heading);
                else
                {
                    Assert.NotEqual(Vector3d.Zero, heading);
                    if (ranged)
                    {
                        Assert.True(steering.HasNavigationGuidance);
                        Assert.True(actor.Steering.HasNavigationGuidance);
                    }

                    // At 32 Hz every deflection shortens the trip at speed 5, even though
                    // switching the lateral velocity from +4 to -4 changes it by 8.
                    var step = crossWaypoint
                        ? new Vector3d(2, 0, moved % 2 == 0 ? 3 : -3) / 32
                        : new Vector3d(3, 0, moved % 2 == 0 ? 4 : -4) / 32;
                    // At 3 Hz rounding puts this first speed below its derived threshold.
                    if (rate == 3)
                        step *= 2;
                    if (crossWaypoint && moved == 7)
                        Assert.Equal(walker.Foot + step, steering.ApproachTarget);
                    var remaining = query.End.Position - walker.Foot;
                    Assert.True((remaining - step).Magnitude < remaining.Magnitude);
                    accepted += step;
                    moved++;
                }

                walker.Accept(accepted, direct.InvDeltaTime, steering);
                actor.Accept(accepted);
                direct.LateSimulate();
                integrated.LateSimulate();
                Assert.Equal(walker.Position, actor.Position);
                Assert.Equal(walker.Velocity, actor.Velocity);
                Assert.Equal(walker.StuckThresholdSpeed, actor.StuckThresholdSpeed);
            }
            Assert.Equal(samples, moved);
        }
        finally
        {
            steering.StopMove();
            actor.Reset();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void OscillationOrAnExplicitMinimumStillTriggersRecovery(bool explicitMinimum, bool rewind)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var query = PublishLane(world, PathAlgorithm.AStar, false, 32);
        var walker = new Walker(query);
        var steering = new NavSteering(world);
        try
        {
            steering.ApplyGuidedTrekRequest(query, walker, TraversalMedium.Solid);
            // The host minimum matches the automatic turn threshold exactly.
            // A reversal on the ninth slow step can erase eight real gains.
            for (int i = 0; i <= 10; i++)
            {
                world.Simulate();
                if (explicitMinimum && i >= 2)
                    walker.StuckThresholdSpeed = (Fixed64)8;
                var heading = steering.Simulate(walker, out _);
                if (i < 10)
                {
                    Assert.NotEqual(Vector3d.Zero, heading);
                    var velocity = rewind ? i switch
                    {
                        0 => Vector3d.Left,
                        9 => Vector3d.Left * 8,
                        _ => new Vector3d(1, 0, i % 2 == 0 ? -4 : 4)
                    } : new Vector3d(explicitMinimum ? 3 : 0, 0, i % 2 == 0 ? 4 : -4);
                    var step = velocity / 32;
                    walker.Accept(walker.Position + step, world.InvDeltaTime, steering);
                }
                else
                {
                    Assert.Equal(Vector3d.Zero, heading);
                    Assert.False(steering.HasLineOfSightPath);
                    Assert.True(steering.ShouldMove);
                }
                world.LateSimulate();
            }
        }
        finally
        {
            steering.StopMove();
        }
    }

    private static PathQuery PublishLane(TrailblazerWorldContext world, PathAlgorithm algorithm, bool ranged, int rate,
        bool crossWaypoint = false)
    {
        var (start, policy) = Publish(world, rate, new VoxelIndex(6, 4, 4), new VoxelIndex(7, 4, 4));
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Quarter),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        return new PathQuery(new NavigationEndpoint(start, "walk"),
            new NavigationEndpoint(start + Vector3d.Right * 3, "walk"), profile, policy,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm,
            new NavigationWorkBudget(1048576, 1024, 4096, 65536, 65536, 1024, 1024, 1024, 65536, 65536, crossWaypoint ? 0 : 64),
            allowTransitions: false, arrivalRadius: ranged ? Fixed64.FromFraction(1, 16) : null);
    }

    private static void Tune(NavSteering steering, NavMotor motor, NavTurning turn)
    {
        steering.WaypointTolerance = Fixed64.Zero;
        steering.BrakingPower = (Fixed64)32;
        var move = motor.Handler.Move;
        move.MaxGroundAcceleration = (Fixed64)4;
        move.Speeds = TrekSpeeds.FromMaximum((Fixed64)2);
        move.MaxSidewaysSpeed = move.MaxBackwardsSpeed = Fixed64.Two;
        turn.Settings = TurnSettings.Immediate;
    }

    private static PathQuery PublishBend(TrailblazerWorldContext world)
    {
        var (start, policy) = Publish(world, 4, new VoxelIndex(5, 4, 5));
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Quarter),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        return new PathQuery(new NavigationEndpoint(start, "walk"),
            new NavigationEndpoint(start + Vector3d.Right + Vector3d.Forward, "walk"), profile, policy,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.FlowField,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 0), allowTransitions: false);
    }

    private static (Vector3d Start, NavigationAreaPolicyKey Policy) Publish(
        TrailblazerWorldContext world, int frameRate, params VoxelIndex[] afterFirstStep)
    {
        world.SetFrameRate(frameRate);
        world.Forces.GravityForce = Fixed64.Zero;
        var grid = new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8));
        Assert.True(world.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var ground = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.One);
        var builder = new NavigationMapBuilder("walk", binding)
            .AddCell(new VoxelIndex(4, 4, 4), ground)
            .AddCell(new VoxelIndex(5, 4, 4), ground);
        foreach (var index in afterFirstStep)
            builder.AddCell(index, ground);
        var map = builder.Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        var publish = new NavigationMapCommitOperation(new PreparedNavigationMap(map, 1), OverlayReplacementPolicy.Clear, 1, 1);
        var rules = new NavigationAreaPolicyCommitOperation(policy, 2, 1);
        Assert.True(world.Pathing.Admit(publish));
        Assert.True(world.Pathing.Admit(rules));
        for (int i = 0; i < 64 && (publish.Receipt.Status == NavigationOperationStatus.Pending
            || rules.Receipt.Status == NavigationOperationStatus.Pending); i++)
        {
            world.Simulate();
            world.LateSimulate();
        }
        Assert.Equal(NavigationOperationStatus.Applied, publish.Receipt.Status);
        Assert.Equal(NavigationOperationStatus.Applied, rules.Receipt.Status);

        Assert.True(binding.TryGetCellPrism(new VoxelIndex(4, 4, 4), out var prism));
        return (new Vector3d(prism.Center.X, prism.VerticalMin, prism.Center.Z), policy.Key);
    }
}
