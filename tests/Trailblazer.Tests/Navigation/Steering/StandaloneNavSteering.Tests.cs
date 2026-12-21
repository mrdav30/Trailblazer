using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class StandaloneNavSteeringTests
{
    private sealed class Vehicle(PathQuery query) : ISteer
    {
        public Guid GlobalId { get; set; } = new(1, 0, 0, new byte[8]);
        public byte OccupantGroupId => 0;
        public Vector3d Position { get; set; } = query.Start.Position + Vector3d.Up * query.Agent.Shape.RootToFootOffsetY;
        public NavigationAgentProfile NavigationProfile { get; set; } = query.Agent;
        public KinematicBodyShape BodyShape { get; set; } = query.Agent.Shape;
        public Fixed64 Radius { get; set; } = query.Agent.Shape.Radius;
        public Vector3d Velocity { get; set; }
        public Fixed64 Speed => Velocity.Magnitude;
        public Vector3d Acceleration { get; set; }
        public Fixed64 StuckThresholdSpeed { get; set; }
    }

    [Fact]
    public void AStoppedVehicleAndNavigatorReadTheSameBendAfterARejectedStep()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        context.SetFrameRate(4);
        context.Forces.GravityForce = Fixed64.Zero;
        var query = Publish(context);
        var vehicle = new Vehicle(query);
        var steering = new NavSteering(context) { WaypointTolerance = Fixed64.Zero, BrakingPower = (Fixed64)32 };
        steering.ApplyGuidedTrekRequest(query, vehicle, TraversalMedium.Solid);

        var navigator = new TestNavigator(context);
        navigator.Setup(vehicle.Position, query.Agent, globalId: new Guid(2, 0, 0, new byte[8]));
        navigator.Initialize(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
        });
        navigator.ConstrainTestMotionToSurface(query.Start.Position.Y);
        navigator.Turning!.CanTurn = false;
        var move = navigator.Motor!.Handler.Move;
        move.MaxFastSpeed = move.MaxSidewaysSpeed = Fixed64.Two;
        navigator.Steering!.WaypointTolerance = Fixed64.Zero;
        navigator.Steering.BrakingPower = steering.BrakingPower;
        navigator.ApplyGuidedTrekRequest(query, TrekRate.Stationary);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                navigator.Steering.ApplyGuidedTrekRequest(query, vehicle, TraversalMedium.Solid));
            Assert.Throws<InvalidOperationException>(() =>
                navigator.Steering.CompletePendingTransition(default, vehicle, TraversalMedium.Gas, true));

            using var other = TrailblazerWorldContext.CreateOwned();
            Assert.Throws<InvalidOperationException>(() => navigator.Steering.BindContext(other));
            Assert.Throws<ArgumentException>(() => navigator.Steering.GetHeading(vehicle, out _));
            Assert.Throws<ArgumentException>(() => navigator.Steering.PrewarmMovementGroup(vehicle));

            var start = vehicle.Position;
            Step(Vector3d.Right, Fixed64.Zero);
            navigator.SetGuidedTrekRate(TrekRate.Fast);
            Step(Vector3d.Right, Fixed64.Half, reject: true);
            Assert.Equal(start, vehicle.Position);
            Step(Vector3d.Right, Fixed64.Half);
            Step(Vector3d.Right, Fixed64.Half);
            Step(Vector3d.Forward, Fixed64.Half);
            Step(Vector3d.Forward, Fixed64.Half);
            Step(Vector3d.Zero, Fixed64.Zero);
            Assert.Equal(query.End.Position, navigator.FootPosition);
            Assert.True(steering.IsAtDestination);
            Assert.False(steering.ShouldMove);
        }
        finally
        {
            steering.StopMove();
            navigator.Reset();
        }

        void Step(Vector3d expected, Fixed64 limit, bool reject = false)
        {
            context.Simulate();
            var heading = steering.GetHeading(vehicle, out var action);
            Assert.Null(action);
            Assert.Equal(expected, heading);
            var proposed = vehicle.Position + heading * limit;
            navigator.Simulate();
            Assert.Equal(navigator.FrameRequest.Direction, heading);
            Assert.Equal(navigator.RequestedFramePosition, proposed);
            Assert.Equal(navigator.Steering.LastAcquisitionStatus, steering.LastAcquisitionStatus);
            Assert.Equal(navigator.Steering.IsAtDestination, steering.IsAtDestination);
            Assert.Equal(navigator.Steering.DistanceToTarget, steering.DistanceToTarget);
            Assert.Equal(navigator.Steering.TransitionApproachTarget, steering.TransitionApproachTarget);
            var accepted = reject ? vehicle.Position : proposed;
            var velocity = (accepted - vehicle.Position) * context.InvDeltaTime;
            vehicle.Acceleration = (velocity - vehicle.Velocity) * context.InvDeltaTime;
            vehicle.Velocity = velocity;
            vehicle.Position = accepted;
            navigator.ResolveAcceptedFramePosition(accepted);
            navigator.CommitFrameMotion();
            Assert.Equal(navigator.Position, vehicle.Position);
            context.LateSimulate();
        }
    }

    [Fact]
    public void WrongActorShapeOriginOrMediumCannotReplaceOrAdvanceTheTrek()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context);
        void Start() => steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid, groupId: 3);

        Start();
        Assert.Throws<ArgumentException>(() => steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Gas));
        actor.Position += Vector3d.Right;
        Assert.Throws<ArgumentException>(Start);
        actor.Position -= Vector3d.Right;
        actor.NavigationProfile = PathTestFactory.DefaultNavigationProfile;
        Assert.Throws<ArgumentException>(Start);
        Assert.Throws<ArgumentException>(() => steering.GetHeading(actor, out _));
        actor.NavigationProfile = query.Agent;
        actor.Radius = Fixed64.Half;
        Assert.Throws<ArgumentException>(Start);
        actor.Radius = query.Agent.Shape.Radius;
        actor.BodyShape = new KinematicBodyShape(Fixed64.Zero, Fixed64.Two, Fixed64.Quarter);
        Assert.Throws<ArgumentException>(Start);
        actor.BodyShape = query.Agent.Shape;
        var id = actor.GlobalId;
        actor.GlobalId = Guid.Empty;
        Assert.Throws<ArgumentException>(Start);
        actor.GlobalId = new Guid(2, 0, 0, new byte[8]);
        Assert.Throws<ArgumentException>(Start);
        Assert.Throws<ArgumentException>(() => steering.PrewarmMovementGroup(actor));
        Assert.Throws<ArgumentException>(() => steering.GetHeading(actor, out _));
        actor.GlobalId = id;
        Assert.Equal(query, steering.CurrentQuery);
        steering.PrewarmMovementGroup(actor);
        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.GetHeading(actor, out _));
        context.LateSimulate();
        steering.StopMove();
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.GetHeading(actor, out _));
        context.LateSimulate();
        Start();
        steering.StopMove();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void OnlyTheExactActionAndAcceptedExitCanComplete(PathAlgorithm algorithm)
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context, algorithm);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context);
        Assert.Equal(NavigationGuideStatus.Stale, steering.CompletePendingTransition(default, actor, TraversalMedium.Gas, true));
        var first = Begin();
        var held = Begin();
        try
        {
            Assert.Equal(NavigationGuideStatus.Stale, steering.CompletePendingTransition(first, actor, TraversalMedium.Gas, true));
            Assert.Equal(NavigationGuideStatus.InvalidEnd, Complete());
            actor.Position = held.DestinationPosition + Vector3d.Up * actor.BodyShape.RootToFootOffsetY;
            Assert.Equal(NavigationGuideStatus.InvalidEnd, Complete(TraversalMedium.Solid));
            Assert.Equal(NavigationGuideStatus.InvalidEnd, Complete(permitted: false));
            context.Simulate();
            Assert.Equal(Vector3d.Zero, steering.GetHeading(actor, out var repeated));
            Assert.Equal(held, repeated);
            Assert.Null(steering.TransitionApproachTarget);
            Assert.Equal(NavigationGuideStatus.Success, Complete());
            Assert.Equal(TraversalMedium.Gas, steering.CurrentQuery!.Value.Traversal.StartMedium);
            Assert.Equal(NavigationGuideStatus.Stale, Complete());
            context.LateSimulate();
        }
        finally { steering.StopMove(); }

        NavigationTransitionInstruction Begin()
        {
            steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
            context.Simulate();
            Assert.Equal(Vector3d.Zero, steering.GetHeading(actor, out var instruction));
            Assert.Null(steering.TransitionApproachTarget);
            context.LateSimulate();
            return Assert.IsType<NavigationTransitionInstruction>(instruction);
        }

        NavigationGuideStatus Complete(TraversalMedium medium = TraversalMedium.Gas, bool permitted = true) =>
            steering.CompletePendingTransition(held, actor, medium, permitted);
    }

    [Fact]
    public void AStoppedActorAtAnActionDoesNotRepathBeforeHandoff()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        context.SetFrameRate(1);
        var query = Publish(context, PathAlgorithm.AStar);
        var actor = new Vehicle(query) { StuckThresholdSpeed = Fixed64.One };
        var steering = new NavSteering(context);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        context.Simulate();
        steering.GetHeading(actor, out var action);
        Assert.NotNull(action);
        Assert.True(steering.HasNavigationGuidance);
        steering.StopMove();
        context.LateSimulate();
    }

    [Fact]
    public void CancellingInAnObserverCannotDeliverAnExpiredAction()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context, PathAlgorithm.FlowField);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        steering.Events.OnStartTraversal += _ => steering.StopMove();
        context.Simulate();
        steering.GetHeading(actor, out var action);
        Assert.Null(action);
        Assert.False(steering.ShouldMove);
        context.LateSimulate();
    }

    [Fact]
    public void ChangingWorldReacquiresAnUnphasedActionEvenWithIdenticalMaps()
    {
        using var original = PathTestFactory.CreateContextWithGrid();
        using var replacement = PathTestFactory.CreateContextWithGrid();
        var query = Publish(original, PathAlgorithm.AStar);
        Publish(replacement, PathAlgorithm.AStar);
        var actor = new Vehicle(query);
        var steering = new NavSteering(original);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        original.Simulate();
        steering.GetHeading(actor, out var prior);
        original.LateSimulate();

        steering.BindContext(replacement);
        Assert.False(steering.HasNavigationGuidance);
        replacement.Simulate();
        steering.GetHeading(actor, out var current);
        actor.Position = query.End.Position + Vector3d.Up * actor.BodyShape.RootToFootOffsetY;
        Assert.Equal(NavigationGuideStatus.Stale,
            steering.CompletePendingTransition(prior!.Value, actor, TraversalMedium.Gas, true));
        Assert.Equal(NavigationGuideStatus.Success,
            steering.CompletePendingTransition(current!.Value, actor, TraversalMedium.Gas, true));
        steering.StopMove();
        replacement.LateSimulate();
    }

    [Fact]
    public void AStaleActionCannotBeRetriedAsABadLanding()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context, PathAlgorithm.AStar);
        var vehicle = new Vehicle(query);
        var steering = new NavSteering(context);
        steering.ApplyGuidedTrekRequest(query, vehicle, TraversalMedium.Solid);
        context.Simulate();
        steering.GetHeading(vehicle, out var action);
        context.LateSimulate();
        context.World.Reset();
        Assert.Equal(NavigationGuideStatus.Stale,
            steering.CompletePendingTransition(action!.Value, vehicle, TraversalMedium.Solid, false));
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.GetHeading(vehicle, out var stale));
        Assert.Null(stale);
        Assert.False(steering.ShouldMove);
        context.LateSimulate();
    }

    private static PathQuery Publish(TrailblazerWorldContext context, PathAlgorithm? transition = null)
    {
        var grid = new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8));
        Assert.True(grid.TryNormalize(out var binding));
        var start = new VoxelIndex(4, 4, 4);
        var next = new VoxelIndex(5, 4, 4);
        var end = transition.HasValue ? next : new VoxelIndex(5, 4, 5);
        var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var map = new NavigationMapBuilder("vehicle", binding).AddCell(start, ground);
        if (transition.HasValue)
        {
            map.AddCell(end, GuidedPathTestScene.Cell(TraversalMedia.Gas));
            map.AddTransition(new TraversalTransitionDefinition("climb", TraversalTransitionType.Climb, start,
                TraversalMedium.Solid, new NavigationCellAddress("vehicle", end), TraversalMedium.Gas,
                actionCost: Fixed64.One));
        }
        else
            map.AddCell(next, ground).AddCell(end, ground);

        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Quarter),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.Fly | TraversalCapability.Climb);
        return new PathQuery(new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, start), "vehicle"),
            new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, end), "vehicle"), profile, policy.Key,
            new TraversalIntent(TraversalMedium.Solid, transition.HasValue ? TraversalMedia.Gas : TraversalMedia.Solid),
            transition ?? PathAlgorithm.AStar, new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 0),
            allowTransitions: transition.HasValue);
    }
}
