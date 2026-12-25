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

/// <summary>A host walking a three-cell bend with and without a Navigator.</summary>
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
        var query = Publish(direct);
        var other = Publish(integrated);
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
            var velocity = (accepted - previous) * direct.InvDeltaTime;
            walker.Acceleration = (velocity - walker.Velocity) * direct.InvDeltaTime;
            walker.StuckThresholdSpeed = steering.GetStuckThresholdSpeed(walker.Acceleration);
            walker.Velocity = velocity;
            walker.Position = accepted;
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

    private static PathQuery Publish(TrailblazerWorldContext world)
    {
        world.SetFrameRate(4);
        world.Forces.GravityForce = Fixed64.Zero;
        var grid = new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8));
        Assert.True(world.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var ground = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.One);
        var map = new NavigationMapBuilder("walk", binding)
            .AddCell(new VoxelIndex(4, 4, 4), ground)
            .AddCell(new VoxelIndex(5, 4, 4), ground)
            .AddCell(new VoxelIndex(5, 4, 5), ground)
            .Build();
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
        var start = new Vector3d(prism.Center.X, prism.VerticalMin, prism.Center.Z);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Quarter),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        return new PathQuery(new NavigationEndpoint(start, "walk"),
            new NavigationEndpoint(start + Vector3d.Right + Vector3d.Forward, "walk"), profile, policy.Key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.FlowField,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 0), allowTransitions: false);
    }
}
