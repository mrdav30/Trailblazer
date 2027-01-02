using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class StandaloneNavSteeringTests
{
    [Fact]
    public void SuggestedTravelBoundsTheStepWithoutErasingAnAvoidanceDirection()
    {
        var foot = Vector3d.Left;
        var target = foot + Vector3d.Right * Fixed64.Quarter;
        Assert.Equal(Vector3d.Forward, NavSteering.SuggestDisplacement(
            Vector3d.Forward * Fixed64.Two, Fixed64.One, foot, target));
        Assert.Equal(Vector3d.Right * Fixed64.Quarter, NavSteering.SuggestDisplacement(
            Vector3d.Right, Fixed64.One, foot, target));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NavSteering.SuggestDisplacement(default, -Fixed64.One, foot, null));
        var distant = new Vector3d(Fixed64.MaxValue, default, default);
        Assert.Equal(Vector3d.Zero, NavSteering.SuggestDisplacement(Vector3d.Zero, Fixed64.One, foot, distant));
        Assert.Equal(Vector3d.Zero, NavSteering.SuggestDisplacement(Vector3d.Right, Fixed64.Zero, foot, distant));
        Assert.Throws<OverflowException>(() => NavSteering.SuggestDisplacement(
            Vector3d.Right, Fixed64.One, foot, distant));
    }

    private sealed class Vehicle(PathQuery query) : ISteer
    {
        public Guid GlobalId { get; set; } = new(1, 0, 0, new byte[8]);
        public Vector3d Position { get; set; } = query.Start.Position + Vector3d.Up * query.Agent.Shape.RootToFootOffsetY;
        public NavigationAgentProfile NavigationProfile { get; set; } = query.Agent;
        public KinematicBodyShape BodyShape => NavigationProfile.Shape;
        public Vector3d Velocity { get; set; }
        public Vector3d Acceleration { get; set; }
        public Fixed64 StuckThresholdSpeed { get; set; }
    }

    [Theory]
    [InlineData(HexOrientation.PointyTop, NavigationAcquisitionMode.Immediate)]
    [InlineData(HexOrientation.PointyTop, NavigationAcquisitionMode.Scheduled)]
    [InlineData(HexOrientation.FlatTop, NavigationAcquisitionMode.Immediate)]
    [InlineData(HexOrientation.FlatTop, NavigationAcquisitionMode.Scheduled)]
    public void UnitHexWalkersCrossEveryFaceInShortSteps(HexOrientation orientation, NavigationAcquisitionMode mode)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var grid = new GridConfiguration(new Vector3d(-24, 0, -24), new Vector3d(48, 0, 48),
            topologyKind: GridTopologyKind.HexPrism,
            topologyMetrics: GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One, orientation));
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(grid.TryNormalize(out var binding));
        var center = new VoxelIndex(6, 0, 5);
        var neighbors = new VoxelIndex[6];
        var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var map = new NavigationMapBuilder("hex", binding).AddCell(center, ground);
        for (int i = 0; i < neighbors.Length; i++)
        {
            var offset = HexDirectionUtility.GetOffset((HexDirection)i);
            neighbors[i] = new VoxelIndex(center.x + offset.x, 0, center.z + offset.z);
            map.AddCell(neighbors[i], ground);
        }
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("floor", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.FromFraction(3, 8), Fixed64.One, Fixed64.Half),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var budget = new NavigationWorkBudget(65536, 32, 128, 1024, 1024, 1024, 1024, 0, 1024, 1024, 0);
        var start = new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, center), "hex");
        foreach (var neighbor in neighbors)
        {
            var end = new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, neighbor), "hex");
            Assert.True(binding.TryGetCellPrism(center, out var source));
            Assert.True(binding.TryGetCellPrism(neighbor, out var target));
            Assert.True(GridCellGeometry.TryCreateNavigationPortal(source, target, out var portal));
            Assert.True(portal.TryResolveProfile(profile.Shape.Radius, profile.Shape.Height, out var entry, out var exit));

            // Exact targets allow direct travel. A tiny arrival region forces
            // acquisition and replay of the unsimplified guide for the same leg.
            Walk(PathAlgorithm.AStar, null);
            Walk(PathAlgorithm.AStar, Fixed64.MinIncrement);
            Walk(PathAlgorithm.FlowField, Fixed64.MinIncrement);

            if (entry != exit)
                Walk(PathAlgorithm.FlowField, Fixed64.MinIncrement, landAtEntry: true);

            void Walk(PathAlgorithm algorithm, Fixed64? region, bool landAtEntry = false)
            {
                var query = new PathQuery(start, end, profile, policy.Key,
                    new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
                    algorithm, budget, allowTransitions: false, arrivalRadius: region);
                var actor = new Vehicle(query);
                var steering = new NavSteering(context) { WaypointTolerance = Fixed64.Zero, BrakingPower = (Fixed64)64 };
                steering.ConfigureAcquisitionMode(mode);
                steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
                bool usedGuide = false;
                bool atEntry = false;
                try
                {
                    for (int frame = 0; frame < 48 && !steering.IsAtDestination; frame++)
                    {
                        context.Simulate();
                        steering.Simulate(actor, out _);
                        usedGuide |= steering.HasNavigationGuidance;
                        // A host can accept a partial approach that lands exactly at the
                        // near anchor. A full sideways stride there would cut a corner.
                        if (landAtEntry && usedGuide)
                        {
                            actor.Position = entry + Vector3d.Up * Fixed64.Half;
                            landAtEntry = false;
                            atEntry = true;
                            context.LateSimulate();
                            continue;
                        }
                        var step = steering.SuggestDisplacement(atEntry ? Fixed64.Quarter : Fixed64.FromFraction(1, 16));
                        if (atEntry)
                        {
                            Assert.Equal(exit - entry, step);
                            atEntry = false;
                        }
                        actor.Position += step;
                        actor.Velocity = step * context.InvDeltaTime;
                        context.LateSimulate();
                    }
                    Assert.True(steering.IsAtDestination);
                    Assert.Equal(region.HasValue, usedGuide);
                    Assert.Equal(end.Position + Vector3d.Up * Fixed64.Half, actor.Position);
                }
                finally
                {
                    steering.StopMove();
                }
            }
        }
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, true)]
    [InlineData(NavigationAcquisitionMode.Immediate, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, false)]
    public void FlowSteersBackFromTheSameAcceptedPushWithoutReplacingTheOrder(
        NavigationAcquisitionMode mode, bool integrated)
    {
        using var context = SpatialRecoveryTests.CreateFlowLane(2, true, out var query);
        var host = integrated ? new TestNavigator(context) : null;
        var body = new Vehicle(query);
        host?.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, Vector3d.Zero, query.Agent,
            modules: NavigatorModules.Steering);
        var steering = host?.Steering ?? new NavSteering(context);
        try
        {
            steering.BrakingPower = (Fixed64)64;
            steering.WaypointTolerance = Fixed64.Zero;
            steering.ConfigureAcquisitionMode(mode);
            if (host != null)
                host.ApplyGuidedTrekRequest(query);
            else
                steering.ApplyGuidedTrekRequest(query, body, TraversalMedium.Solid);
            for (int i = 0; i < 32 && !steering.HasNavigationGuidance; i++)
                Step(Vector3d.Zero);
            Assert.True(steering.HasNavigationGuidance);
            var anchor = Vector3d.Right * 2;
            Step(anchor + Vector3d.Forward * Fixed64.FromFraction(3, 8));
            Step();
            Assert.Equal(anchor + Vector3d.Forward * Fixed64.Quarter, host?.Position ?? body.Position);
            Assert.Equal(anchor + query.Start.Position, steering.ApproachTarget);
            Assert.Equal(query.Start.Position, steering.CurrentQuery!.Value.Start.Position);
            for (int i = 0; i < 16 && !steering.IsAtDestination; i++)
                Step();
            Assert.True(steering.IsAtDestination);
        }
        finally
        {
            steering.StopMove();
            host?.Reset();
        }

        void Step(Vector3d? accepted = null)
        {
            context.Simulate();
            if (host != null)
            {
                host.Simulate(Fixed64.Eighth);
                host.AcceptPosition(accepted ?? host.RequestedFramePosition);
            }
            else
            {
                steering.Simulate(body, out _);
                var position = accepted ?? body.Position + steering.SuggestDisplacement(Fixed64.Eighth);
                var velocity = (position - body.Position) * context.InvDeltaTime;
                body.Acceleration = (velocity - body.Velocity) * context.InvDeltaTime;
                body.StuckThresholdSpeed = steering.GetStuckThresholdSpeed(body.Acceleration);
                body.Velocity = velocity;
                body.Position = position;
            }
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActivationExposesOnlyTheNewActorsAcceptedMotion(bool reuse)
    {
        using var world = PathTestFactory.CreateContextWithGrid();
        world.SetFrameRate(60);
        var query = Publish(world);
        var root = new Vehicle(query).Position;
        var actor = new TestNavigator(world);
        var ground = new TrekCondition { Medium = TraversalMedium.Solid };
        if (reuse)
        {
            actor.Activate(ground, root, query.Agent, modules: NavigatorModules.Steering);
            actor.ApplyGuidedTrekRequest(query);
            world.Simulate();
            actor.Simulate(Fixed64.Quarter);
            actor.AcceptPosition(root + Vector3d.Right * Fixed64.Quarter);
            world.LateSimulate();
            Assert.Equal((actor.Acceleration / world.FrameRate).Magnitude, actor.StuckThresholdSpeed);
            Assert.NotEqual(Vector3d.Zero, actor.Acceleration);
            actor.Reset();
        }

        var velocity = reuse ? Vector3d.Zero : new Vector3d(3, 0, 4);
        actor.Activate(world, ground, root, query.Agent, velocity: velocity, modules: NavigatorModules.Steering);
        try
        {
            ISteer route = actor;
            ISteeringNeighbor body = actor;
            Assert.Equal(route.GlobalId, body.GlobalId);
            Assert.Equal(root, route.Position);
            Assert.Equal(route.Position, body.Position);
            Assert.Equal(route.NavigationProfile.Shape.Radius, body.Radius);
            Assert.Equal(velocity, route.Velocity);
            Assert.Equal(route.Velocity, body.Velocity);
            Assert.Equal(velocity.Magnitude, actor.Speed);
            Assert.Equal(Vector3d.Zero, route.Acceleration);
            Assert.Equal(Fixed64.Zero, route.StuckThresholdSpeed);
        }
        finally
        {
            actor.Reset();
        }
    }

    [Theory]
    [InlineData(2, PathAlgorithm.AStar)]
    [InlineData(3, PathAlgorithm.AStar)]
    [InlineData(3, PathAlgorithm.FlowField)]
    public void AStoppedVehicleAndNavigatorReadTheSameBendAfterARejectedStep(int speed, PathAlgorithm algorithm)
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        context.SetFrameRate(4);
        context.Forces.GravityForce = Fixed64.Zero;
        var query = Publish(context, ordinary: algorithm);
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
        move.Speeds = TrekSpeeds.FromMaximum((Fixed64)speed);
        move.MaxSidewaysSpeed = (Fixed64)speed;
        navigator.Steering!.WaypointTolerance = Fixed64.Zero;
        navigator.Steering.BrakingPower = steering.BrakingPower;
        navigator.ApplyGuidedTrekRequest(query, TrekSpeed.Stationary);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                navigator.Steering.ApplyGuidedTrekRequest(query, vehicle, TraversalMedium.Solid));
            Assert.Throws<InvalidOperationException>(() =>
                navigator.Steering.CompletePendingTransition(default, vehicle, TraversalMedium.Gas, true));

            using var other = TrailblazerWorldContext.CreateOwned();
            Assert.Throws<InvalidOperationException>(() => navigator.Steering.BindContext(other));
            Assert.Throws<ArgumentException>(() => navigator.Steering.Simulate(vehicle, out _));
            Assert.Throws<ArgumentException>(() => navigator.Steering.PrewarmMovementGroup(vehicle));

            var start = vehicle.Position;
            Step(Vector3d.Right, Fixed64.Zero);
            navigator.SetGuidedTrekSpeed(TrekSpeed.Fast);
            // A* visits the shared face first. Flow steers toward the next cell center.
            bool flow = algorithm == PathAlgorithm.FlowField;
            var first = flow ? Fixed64.FromFraction(3, 4) : Fixed64.Half;
            Step(Vector3d.Right, first, reject: true);
            Assert.Equal(start, vehicle.Position);
            Step(Vector3d.Right, first, clip: speed == 3);
            if (speed == 3)
                Step(Vector3d.Right, flow ? Fixed64.FromFraction(5, 8) : Fixed64.Quarter);
            if (!flow)
                Step(Vector3d.Right, Fixed64.Half);
            Step(Vector3d.Forward, first);
            Step(Vector3d.Forward, Fixed64.One - first);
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

        void Step(Vector3d expected, Fixed64 limit, bool reject = false, bool clip = false)
        {
            context.Simulate();
            var heading = steering.Simulate(vehicle, out var action);
            Assert.Null(action);
            Assert.Equal(expected, heading);
            var distance = limit == Fixed64.Zero ? Fixed64.Zero : (Fixed64)speed * context.DeltaTime;
            // A 3/4-unit stride would overshoot the bend, especially after clipping.
            var proposed = vehicle.Position + steering.SuggestDisplacement(distance);
            Assert.Equal(vehicle.Position + expected * limit, proposed);
            navigator.Simulate();
            Assert.Equal(navigator.FrameRequest.Direction, heading);
            Assert.Equal(navigator.RequestedFramePosition, proposed);
            Assert.Equal(navigator.Steering.LastAcquisitionStatus, steering.LastAcquisitionStatus);
            Assert.Equal(navigator.Steering.IsAtDestination, steering.IsAtDestination);
            Assert.Equal(navigator.Steering.DistanceToTarget, steering.DistanceToTarget);
            Assert.Equal(navigator.Steering.ApproachTarget, steering.ApproachTarget);
            var accepted = reject ? vehicle.Position : proposed;
            if (clip)
                accepted = (accepted + vehicle.Position) * Fixed64.Half;
            var velocity = (accepted - vehicle.Position) * context.InvDeltaTime;
            vehicle.Acceleration = (velocity - vehicle.Velocity) * context.InvDeltaTime;
            vehicle.StuckThresholdSpeed = steering.GetStuckThresholdSpeed(vehicle.Acceleration);
            vehicle.Velocity = velocity;
            vehicle.Position = accepted;
            navigator.AcceptPosition(accepted);
            Assert.Equal(navigator.Position, vehicle.Position);
            Assert.Equal(navigator.StuckThresholdSpeed, vehicle.StuckThresholdSpeed);
            Assert.Equal(reject ? NavigationStepOutcome.Blocked
                : clip ? NavigationStepOutcome.Clipped : NavigationStepOutcome.Accepted, navigator.LastStepOutcome);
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
        Assert.Throws<ArgumentException>(() => steering.Simulate(actor, out _));
        actor.NavigationProfile = query.Agent;
        var id = actor.GlobalId;
        actor.GlobalId = Guid.Empty;
        Assert.Throws<ArgumentException>(Start);
        actor.GlobalId = new Guid(2, 0, 0, new byte[8]);
        Assert.Throws<ArgumentException>(Start);
        Assert.Throws<ArgumentException>(() => steering.PrewarmMovementGroup(actor));
        Assert.Throws<ArgumentException>(() => steering.Simulate(actor, out _));
        actor.GlobalId = id;
        Assert.Equal(query, steering.CurrentQuery);
        steering.PrewarmMovementGroup(actor);
        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        context.LateSimulate();
        steering.StopMove();
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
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
            Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out var repeated));
            Assert.Equal(held, repeated);
            Assert.Null(steering.ApproachTarget);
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
            Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out var instruction));
            Assert.Null(steering.ApproachTarget);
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
        steering.Simulate(actor, out var action);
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
        steering.Simulate(actor, out var action);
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
        steering.Simulate(actor, out var prior);
        original.LateSimulate();

        // A controller in the other world owns the requested ID. A failed transfer
        // must keep both reservations and the exact action on the original lease.
        var blocker = new TestNavigator(replacement);
        blocker.Setup(actor.Position, query.Agent, globalId: actor.GlobalId);
        Assert.Throws<InvalidOperationException>(() => steering.BindContext(replacement));
        Assert.True(steering.HasNavigationGuidance);
        Assert.Equal(prior, steering.PendingTransition);
        var other = new NavSteering(original);
        void Start() => other.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        Assert.Throws<InvalidOperationException>(Start);
        blocker.Reset();
        steering.BindContext(replacement);
        Assert.False(steering.HasNavigationGuidance);
        Start();
        other.StopMove();
        Assert.Throws<InvalidOperationException>(() =>
            blocker.Setup(replacement, actor.Position, query.Agent, globalId: actor.GlobalId));
        replacement.Simulate();
        steering.Simulate(actor, out var current);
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
        steering.Simulate(vehicle, out var action);
        context.LateSimulate();
        context.World.Reset();
        Assert.Equal(NavigationGuideStatus.Stale,
            steering.CompletePendingTransition(action!.Value, vehicle, TraversalMedium.Solid, false));
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.Simulate(vehicle, out var stale));
        Assert.Null(stale);
        Assert.False(steering.ShouldMove);
        context.LateSimulate();
    }

    [Fact]
    public void CancellingAnOrdinaryHeadingCannotSubmitTheOldDirection()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        steering.Events.OnStartTraversal = requested =>
        {
            Assert.Equal(Vector3d.Right, requested);
            Assert.Throws<InvalidOperationException>(() => steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid));
            steering.StopMove();
        };
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
        Assert.Equal(Vector3d.Zero, steering.TargetDirection);
        Assert.Null(steering.CurrentQuery);
        context.LateSimulate();
    }

    [Fact]
    public void AReplacementInTheStopCallbackOwnsTheNextFrame()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var host = new TestNavigator(context);
        host.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, new Vehicle(query).Position, query.Agent);
        host.ApplyGuidedTrekRequest(query);
        host.Steering!.Events.OnStopMove = () => host.ApplyGuidedTrekRequest(query, TrekSpeed.Fast);
        host.ApplyInputTrekRequest(isRequestingJump: true);
        Assert.True(host.IsGuided);
        Assert.Equal(TrekSpeed.Fast, host.FrameRequest.Speed);
        Assert.False(host.FrameRequest.IsRequestingJump);
        context.Simulate();
        host.Simulate();
        Assert.Equal(Vector3d.Right, host.FrameRequest.Direction);
        host.AbortFrameMotion();
        context.LateSimulate();
        host.Reset();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void RefusingAReplacementFromTheWrongFootKeepsBothFormationTargets(PathAlgorithm algorithm)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(algorithm, out var route, neutral: true);
        var goal = route.Start.Position + Vector3d.Right * Fixed64.Two;
        var spread = Vector3d.Right * Fixed64.FromFraction(5, 8);
        var leftQuery = From(route.Start.Position);
        var rightQuery = From(route.Start.Position + spread * 2);
        var first = new Vehicle(leftQuery);
        var second = new Vehicle(rightQuery) { GlobalId = new Guid(2, 0, 0, new byte[8]) };
        var left = new NavSteering(context);
        var right = new NavSteering(context);
        try
        {
            left.ApplyGuidedTrekRequest(leftQuery, first, TraversalMedium.Solid, groupId: 9);
            right.ApplyGuidedTrekRequest(rightQuery, second, TraversalMedium.Solid, groupId: 9);
            // A frozen offset may predate either actor's first visibility proof.
            var unsampled = SerializationUtility.SerializeRecord(right, false);
            SerializationUtility.PopulateRecord(right, unsampled, false);
            right.PrewarmMovementGroup(second);
            SamplePair();
            Assert.Throws<ArgumentException>(() =>
                right.ApplyGuidedTrekRequest(route, second, TraversalMedium.Solid, groupId: 7));
            Assert.Equal(9, right.MovementGroupID);
            Assert.Equal(rightQuery, right.CurrentQuery);
            SamplePair();
            Assert.Equal(goal - spread, left.ApproachTarget);
            Assert.Equal(goal + spread, right.ApproachTarget);
        }
        finally
        {
            left.StopMove();
            right.StopMove();
        }

        PathQuery From(Vector3d foot) => new(new NavigationEndpoint(foot, "acquisition"),
            new NavigationEndpoint(goal, "acquisition"), route.Agent, route.AreaPolicy,
            route.Traversal, algorithm, route.Budget, allowTransitions: false);

        void SamplePair()
        {
            context.Simulate();
            Assert.Equal(Vector3d.Right, left.Simulate(first, out _));
            Assert.Equal(Vector3d.Right, right.Simulate(second, out _));
            context.LateSimulate();
        }
    }

    [Fact]
    public void ChangingRootHeightBeforeAStandalonePeerJoinsKeepsBothTargetsOnTheFloor()
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var lane, neutral: true);
        var goal = new NavigationEndpoint(lane.Start.Position + Vector3d.Right * Fixed64.Two, "acquisition");
        lane = new PathQuery(lane.Start, goal, lane.Agent, lane.AreaPolicy, lane.Traversal, lane.Algorithm,
            lane.Budget, allowTransitions: false);
        var left = new TestNavigator(context);
        left.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, lane.Start.Position, lane.Agent,
            globalId: new Guid(2, 0, 0, new byte[8]), modules: NavigatorModules.Steering);
        var right = new NavSteering(context);
        try
        {
            left.ApplyGuidedTrekRequest(lane, groupId: 5);
            var shape = new KinematicBodyShape(default, Fixed64.One, Fixed64.Half);
            var tallerRoot = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
            Assert.Equal(NavigationProfileReplacementStatus.Applied, left.TryReplaceNavigationProfile(tallerRoot));
            Assert.Equal(lane.Start.Position, left.FootPosition);

            var route = lane.WithAgentAndStartState(lane.Agent, lane.Start.Position + Vector3d.Right,
                TraversalMedium.Solid, "acquisition");
            var peer = new Vehicle(route);
            right.ApplyGuidedTrekRequest(route, peer, TraversalMedium.Solid, groupId: 5);
            context.Simulate();
            left.Simulate(Fixed64.Quarter);
            Assert.Equal(Vector3d.Right, right.Simulate(peer, out _));
            Assert.Equal(lane.End.Position - Vector3d.Right * Fixed64.Half, left.Steering!.ApproachTarget);
            Assert.Equal(lane.End.Position + Vector3d.Right * Fixed64.Half, right.ApproachTarget);
            left.AcceptPosition(left.RequestedFramePosition);
            context.LateSimulate();
        }
        finally
        {
            right.StopMove();
            left.Reset();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void LateJoinUsesFeetAndKeepsRegionalOrdersOutOfTheFormationCenter(bool prewarm, bool regional)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var lane, neutral: true);
        var shape = new KinematicBodyShape(default, Fixed64.One, regional ? default : Fixed64.Half);
        var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
        var route = lane.WithAgentAndStartState(profile, lane.Start.Position, TraversalMedium.Solid, "acquisition");
        var left = new NavSteering(context);
        var right = new NavSteering(context);
        var first = new Vehicle(route);
        var otherRoute = new PathQuery(new NavigationEndpoint(route.Start.Position + Vector3d.Right, "acquisition"),
            route.End, profile, lane.AreaPolicy, lane.Traversal, lane.Algorithm, lane.Budget, false,
            arrivalRadius: regional ? Fixed64.Quarter : null);
        var second = new Vehicle(otherRoute) { GlobalId = new Guid(2, 0, 0, new byte[8]) };
        try
        {
            left.ConfigurePathRechecks(1);
            left.ApplyGuidedTrekRequest(route, first, TraversalMedium.Solid, groupId: 5);
            context.Simulate();
            if (prewarm)
                left.PrewarmMovementGroup(first);
            else
                Assert.Equal(Vector3d.Right, left.Simulate(first, out _));
            context.LateSimulate();

            right.ApplyGuidedTrekRequest(otherRoute, second, TraversalMedium.Solid, groupId: 5);
            context.Simulate();
            right.PrewarmMovementGroup(second);
            Assert.Equal(Vector3d.Right, left.Simulate(first, out _));
            Assert.Equal(route.End.Position - (regional ? default : Vector3d.Right * Fixed64.Half), left.ApproachTarget);
            Assert.Equal(route.End, left.CurrentQuery!.Value.End);
            context.LateSimulate();
        }
        finally
        {
            left.StopMove();
            right.StopMove();
        }
    }

    [Fact]
    public void FormationDetoursUseExactDistanceAndProjectionFromTheAcceptedFoot()
    {
        var foot = Vector3d.Right;
        var ahead = foot + Vector3d.Right;
        var raw = Vector3d.Right * Fixed64.FromRaw(1);

        // Giving up a slot for the common goal may double the remaining trip.
        var goal = foot - Vector3d.Right * 2;
        Assert.False(NavSteering.IsFormationDetour(foot, ahead, goal, returningToGoal: true));
        Assert.True(NavSteering.IsFormationDetour(foot, ahead, goal - raw, returningToGoal: true));

        // An equal-length slot is still useful. A longer sideways leg makes
        // no progress, but a single raw unit of forward projection counts.
        var side = foot + Vector3d.Forward * 2;
        Assert.False(NavSteering.IsFormationDetour(foot, ahead, Vector3d.Zero, returningToGoal: false));
        Assert.True(NavSteering.IsFormationDetour(foot, ahead, side, returningToGoal: false));
        Assert.False(NavSteering.IsFormationDetour(foot, ahead, side + raw, returningToGoal: false));

        var limit = Vector3d.Right * Fixed64.MaxValue;
        Assert.False(NavSteering.IsFormationDetour(-limit, limit, foot, returningToGoal: false));
        Assert.False(NavSteering.IsFormationDetour(Vector3d.Zero, limit, -limit, returningToGoal: true));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 0, true)]
    [InlineData(false, 1, true, true)]
    [InlineData(false, 1, false, true)]
    [InlineData(true, 1, false, true)]
    public void FormationRecheckWeighsReversalOutsideTheFinishRadius(
        bool leaving, int extraRaw, bool guided = false, bool fartherBehind = false)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var lane, neutral: !guided);
        var offset = Vector3d.Right * (fartherBehind ? Fixed64.FromFraction(5, 16) : Fixed64.Quarter);
        var radius = fartherBehind ? Fixed64.FromFraction(3, 32) : Fixed64.One / 8;
        var shape = new KinematicBodyShape(radius, Fixed64.One, Fixed64.Half);
        var profile = new NavigationAgentProfile(shape, default, default, TraversalMedia.Solid, TraversalCapability.None);
        var route = lane.WithAgentAndStartState(profile, lane.Start.Position, TraversalMedium.Solid, "acquisition");
        var peerRoute = route.WithStartState(route.Start.Position + offset * 2, TraversalMedium.Solid);
        var owner = new Vehicle(route);
        var other = new Vehicle(peerRoute) { GlobalId = new Guid(2, 0, 0, new byte[8]) };
        var steering = new NavSteering(context) { WaypointTolerance = Fixed64.Zero, CanPathfind = !leaving };
        var peer = new NavSteering(context);
        try
        {
            steering.ConfigurePathRechecks(1);
            steering.ApplyGuidedTrekRequest(route, owner, TraversalMedium.Solid, groupId: 9);
            if (leaving)
                peer.ApplyGuidedTrekRequest(peerRoute, other, TraversalMedium.Solid, groupId: 9);
            context.Simulate();
            if (leaving)
                peer.PrewarmMovementGroup(other);
            steering.Simulate(owner, out _);
            context.LateSimulate();
            var slot = route.End.Position - offset;
            var active = leaving ? slot : route.End.Position;
            if (guided)
                Assert.True(steering.HasNavigationGuidance);
            else
                Assert.Equal(active, steering.ApproachTarget);

            // Joining freezes a slot behind the approaching actor. Leaving
            // requests the common goal again. Neither change grants arrival.
            if (leaving)
                peer.StopMove();
            else
                peer.ApplyGuidedTrekRequest(peerRoute, other, TraversalMedium.Solid, groupId: 9);
            // Stand between the two endpoints for a reversal in either direction.
            // One raw unit beyond the radius, the quarter-unit slot is closer.
            var towardActive = leaving && fartherBehind ? Vector3d.Left : Vector3d.Right;
            owner.Position = active + Vector3d.Up * shape.RootToFootOffsetY
                - towardActive * (shape.Radius + Fixed64.FromRaw(extraRaw));
            context.Simulate();
            if (!leaving)
            {
                other.Position = route.End.Position - offset / 4 + Vector3d.Up * shape.RootToFootOffsetY;
                peer.PrewarmMovementGroup(other);
            }
            steering.Simulate(owner, out _);
            context.LateSimulate();
            Assert.True(steering.HasLineOfSightPath);
            Assert.False(steering.IsAtDestination);
            var changed = leaving ? route.End.Position : slot;
            // Outside the finish radius only a direct leg has a straight distance left.
            bool finishActive = extraRaw == 0 || (fartherBehind && !guided);
            Assert.Equal(finishActive ? active : changed, steering.ApproachTarget);
        }
        finally
        {
            steering.StopMove();
            peer.StopMove();
        }
    }

    private sealed class FormationObserver(TrailblazerWorldContext context) : NavSteering(context)
    {
        public Vector3d? Preferred { get; private set; }

        protected override bool ValidateMovementPath(Vector3d origin)
        {
            // A failed visibility proof can hide an already clamped preference.
            Preferred = Destination;
            return base.ValidateMovementPath(origin);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredFormationFallsBackBeforeCheckingAnOverflowingSlot(bool memoryPack)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: true);
        var actor = new Vehicle(route);
        var steering = new FormationObserver(context);
        try
        {
            steering.ApplyGuidedTrekRequest(route, actor, TraversalMedium.Solid, groupId: 5);
            var snapshot = SerializationUtility.SerializeRecord(steering, memoryPack);
            snapshot = SerializationUtility.SetPayloadValue<Vector3d?>(snapshot, memoryPack,
                new Vector3d(Fixed64.MaxValue, default, Fixed64.One), "FormationOffset");
            snapshot = SerializationUtility.SetPayloadValue<bool?>(snapshot, memoryPack, true, "UseFormationOffset");
            SerializationUtility.PopulateRecord(steering, snapshot, memoryPack);

            context.Simulate();
            Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
            Assert.Equal(route.End.Position, steering.Preferred);
            Assert.Equal(route.End.Position, steering.ApproachTarget);
            context.LateSimulate();
        }
        finally
        {
            steering.StopMove();
        }
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, false)]
    [InlineData(NavigationAcquisitionMode.Immediate, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, true)]
    public void DirectOnlyFormationChangesWaitForAProvenLeg(NavigationAcquisitionMode mode, bool restore)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var route, neutral: true);
        using var fresh = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out _, neutral: true);
        var sampleWorld = context;
        var owner = new Vehicle(route);
        var steering = new NavSteering(context) { CanPathfind = false };
        var peer = new NavSteering(context);
        var otherRoute = route.WithStartState(route.Start.Position + Vector3d.Right, TraversalMedium.Solid);
        var other = new Vehicle(otherRoute) { GlobalId = new Guid(2, 0, 0, new byte[8]) };
        try
        {
            steering.ConfigurePathRechecks(3);
            steering.ConfigureAcquisitionMode(mode);
            steering.ApplyGuidedTrekRequest(route, owner, TraversalMedium.Solid, groupId: 9);
            ExpectCommonLeg();

            peer.ApplyGuidedTrekRequest(otherRoute, other, TraversalMedium.Solid, groupId: 9);
            if (restore)
            {
                // A new peer has frozen both offsets but the current leg still aims at the common goal.
                RoundTrip();
                RoundTrip(); // Saving again before prewarming must keep the pending choice.
                steering.PrewarmMovementGroup(owner);
                ExpectCommonLeg();
            }
            Sample();
            Assert.Equal(route.End.Position, steering.ApproachTarget);
            Sample();
            Assert.Equal(route.End.Position, steering.ApproachTarget);
            Sample();
            Assert.Equal(route.End.Position - Vector3d.Right * Fixed64.Half, steering.ApproachTarget);
            Assert.Equal(route.End, steering.CurrentQuery!.Value.End);

            if (restore)
            {
                // Rebinding drops the old world's slot even between population and first sample.
                RoundTrip();
                steering.BindContext(fresh);
                sampleWorld = fresh;
            }
            else
                steering.LeaveMovementGroup();
            Assert.False(steering.HasLineOfSightPath);
            ExpectCommonLeg();
        }
        finally
        {
            steering.StopMove();
            peer.StopMove();
        }

        void RoundTrip()
        {
            var saved = SerializationUtility.SerializeRecord(steering, false);
            SerializationUtility.PopulateRecord(steering, saved, false);
        }

        void ExpectCommonLeg()
        {
            for (int frame = 0; frame < 16 && !steering.HasLineOfSightPath; frame++)
                Sample();
            Assert.True(steering.HasLineOfSightPath);
            Assert.Equal(route.End.Position, steering.ApproachTarget);
        }

        void Sample()
        {
            sampleWorld.Simulate();
            if (sampleWorld == context)
                peer.PrewarmMovementGroup(other);
            steering.Simulate(owner, out _);
            sampleWorld.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetiredGroupSlotCannotOverwriteItsReplacement(bool resetWorld)
    {
        using var world = PathTestFactory.CreateContextWithGrid();
        var query = Publish(world);
        var old = new NavSteering(world);
        var replacement = new NavSteering(world);
        var a = new Vehicle(query);
        var b = new Vehicle(query) { GlobalId = new Guid(2, 0, 0, new byte[8]) };
        old.ApplyGuidedTrekRequest(query, a, TraversalMedium.Solid, groupId: 1);
        old.PrewarmMovementGroup(a);
        if (resetWorld)
            world.Reset();
        else
            old.StopMove();

        var current = resetWorld ? b : a;
        replacement.ApplyGuidedTrekRequest(query, current, TraversalMedium.Solid, groupId: 1);
        replacement.PrewarmMovementGroup(current);
        var probe = new MovementGroupSession { GroupId = 1 };
        bool Discoverable() => world.Navigation.MovementGroups.FindNeighbor(probe, current.GlobalId,
            query.End.Position, world.FrameCount, query.End.MapId) != null;
        Assert.True(Discoverable());
        // Sampling while idle must not claim the vessel or let this unrelated session retire it.
        var observer = new NavSteering(world);
        observer.AddToMovementGroup(2);
        Assert.Equal(Vector3d.Zero, observer.Simulate(current, out _));
        observer.LeaveMovementGroup();
        Assert.True(Discoverable());
        if (resetWorld)
            old.PrewarmMovementGroup(a);
        else
            old.ApplyGuidedTrekRequest(query, b, TraversalMedium.Solid, groupId: 2);
        Assert.True(Discoverable());
        old.PrewarmMovementGroup(resetWorld ? a : b);
        old.StopMove();
        Assert.True(Discoverable());
        replacement.StopMove();
        Assert.False(Discoverable());
    }

    [Fact]
    public void PooledControllerCannotCancelOrRebindItsFormerSteeringSession()
    {
        using var original = PathTestFactory.CreateContextWithGrid();
        using var other = PathTestFactory.CreateContextWithGrid();
        var query = Publish(original);
        var vehicle = new Vehicle(query);
        var host = new TestNavigator(original);
        host.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, vehicle.Position, query.Agent);
        var former = host.Steering!;
        host.Reset();
        former.ApplyGuidedTrekRequest(query, vehicle, TraversalMedium.Solid);
        host.BindContext(other);
        host.Reset();
        Assert.True(former.ShouldMove);
        Assert.Null(host.Steering);
        Assert.Null(host.Turning);
        Assert.Null(host.Motor);
        var probe = new TestNavigator(original);
        void Setup() => probe.Setup(vehicle.Position, query.Agent, globalId: vehicle.GlobalId);
        Assert.Throws<InvalidOperationException>(Setup);
        former.StopMove();
        Setup();
        probe.Reset();
    }

    [Fact]
    public void ReinitializingRetiresTheOldLeaseAndDetachesItsCallbacks()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var host = new TestNavigator(context);
        host.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, new Vehicle(query).Position, query.Agent);
        var first = host.Steering!;
        host.ApplyGuidedTrekRequest(query, TrekSpeed.Fast);
        context.Simulate();
        host.Simulate();
        host.AbortFrameMotion();
        context.LateSimulate();
        Assert.True(first.HasNavigationGuidance);

        host.Initialize(new TrekCondition { Medium = TraversalMedium.Solid });
        Assert.False(first.HasNavigationGuidance);
        Assert.False(host.IsGuided);
        Assert.Equal(Vector3d.Zero, host.FrameRequest.Direction);
        host.ApplyGuidedTrekRequest(query, TrekSpeed.Fast);
        first.StopMove();
        Assert.True(host.IsGuided);
        context.Simulate();
        host.Simulate();
        Assert.Equal(Vector3d.Right, host.FrameRequest.Direction);
        host.AbortFrameMotion();
        context.LateSimulate();
        host.Reset();
    }

    [Fact]
    public void AnInstalledSessionCannotBeResampledOrReplacedDuringMotion()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var host = new TestNavigator(context);
        Assert.Null(host.PendingTransition);
        host.Setup(new Vehicle(query).Position, query.Agent, globalId: new Guid(2, 0, 0, new byte[8]));
        host.Initialize(new TrekCondition { Medium = TraversalMedium.Solid });
        try
        {
            var steering = host.Steering!;
            steering.MovementGroupID = 2;
            Assert.Equal(2, steering.MovementGroupID);
            steering.LeaveMovementGroup();
            host.ApplyGuidedTrekRequest(query, TrekSpeed.Fast);
            context.Simulate();
            host.Simulate();
            var target = host.RequestedFramePosition;
            Assert.Throws<InvalidOperationException>(() => steering.Simulate(host, out _));
            Assert.Throws<InvalidOperationException>(() => host.ApplyGuidedTrekRequest(query));
            Assert.Throws<InvalidOperationException>(() => host.ApplyInputTrekRequest());
            Assert.Throws<InvalidOperationException>(() => steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled));
            Assert.Throws<InvalidOperationException>(() => steering.ConfigurePathRechecks(4));
            Assert.Throws<InvalidOperationException>(() => { steering.MovementGroupID = 8; });
            Assert.False(steering.IsInGroup);
            Assert.Equal(target, host.RequestedFramePosition);
            host.AbortFrameMotion();
            context.LateSimulate();
            context.Simulate();
            host.Simulate();
            Assert.Equal(target, host.RequestedFramePosition);
            var deflected = host.Position + Vector3d.Forward * Fixed64.Eighth;
            host.AcceptPosition(deflected);
            Assert.Equal(NavigationStepOutcome.Deflected, host.LastStepOutcome);
            Assert.Equal(deflected, host.Position);
            context.LateSimulate();

            context.Simulate();
            host.Simulate();
            Assert.False(steering.IsAtDestination);
            Assert.True(host.FrameRequest.Direction.Z < Fixed64.Zero);
            host.AbortFrameMotion();
            context.LateSimulate();
            steering.StopMove();
            context.Simulate();
            host.Simulate();
            Assert.Equal(Vector3d.Zero, host.FrameRequest.Direction);
            host.AbortFrameMotion();
            context.LateSimulate();
        }
        finally { host.Reset(); }
    }

    [Fact]
    public void ExplicitArrivalCannotOverwriteTheTrekStartedByAStopCallback()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        steering.Events.OnStopMove = () => steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        steering.Arrive();
        Assert.False(steering.IsAtDestination);
        Assert.True(steering.ShouldMove);
        steering.Events.OnStopMove = null;
        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        steering.StopMove();
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false, PathAlgorithm.AStar)]
    [InlineData(false, PathAlgorithm.FlowField)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, PathAlgorithm.AStar)]
    [InlineData(true, PathAlgorithm.FlowField)]
#endif
    public void StandaloneRestoreReacquiresFromTheAcceptedFootWithoutAnOldTicket(bool memoryPack, PathAlgorithm algorithm)
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context, ordinary: algorithm, traceIntervals: 1024);
        var actor = new Vehicle(query);
        var source = new NavSteering(context);
        source.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        source.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid, groupId: 42);
        context.Simulate();
        Assert.Equal(Vector3d.Zero, source.Simulate(actor, out _));
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        context.LateSimulate();
        var record = SerializationUtility.SerializeRecord(source, memoryPack);
        var restored = new NavSteering(context);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored, record, memoryPack));
        Assert.Null(restored.CurrentQuery);
        Assert.Equal(1, context.Guides.Scheduler.RetainedRequestCount);
        source.StopMove();
        SerializationUtility.PopulateRecord(restored, record, memoryPack);
        // A late cancellation on the retired session cannot release the new owner.
        source.StopMove();
        Assert.Throws<InvalidOperationException>(() => source.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid));
        Assert.Equal(query, restored.CurrentQuery);
        Assert.Equal(42, restored.MovementGroupID);
        Assert.Equal(NavigationAcquisitionMode.Scheduled, restored.AcquisitionMode);
        Assert.True(restored.IsAwaitingGuidance);
        Assert.False(restored.HasNavigationGuidance);
        Assert.Null(restored.PendingTransition);
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
        Assert.Throws<ArgumentException>(() => restored.Simulate(new Vehicle(query) { GlobalId = Guid.Empty }, out _));

        actor.Position += Vector3d.Right;
        restored.PrewarmMovementGroup(actor);
        var expectedFoot = query.Start.Position + Vector3d.Right;
        Vector3d heading = default;
        for (int i = 0; i < 128 && heading == Vector3d.Zero; ++i)
        {
            context.Simulate();
            heading = restored.Simulate(actor, out _);
            Assert.True(restored.ShouldMove, $"Frame {i}, status {restored.LastAcquisitionStatus}, arrived {restored.IsAtDestination}");
            context.LateSimulate();
        }
        Assert.Equal(expectedFoot, restored.CurrentQuery!.Value.Start.Position);
        Assert.Equal(Vector3d.Forward, heading);
        restored.StopMove();
        Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void InvalidStandaloneLoadPreservesTheActiveRoute(bool memoryPack)
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        context.LateSimulate();
        var idle = SerializationUtility.SerializeRecord(new NavSteering(context), memoryPack);
        var saved = SerializationUtility.SerializeRecord(steering, memoryPack);
        object[] invalid =
        [
            SerializationUtility.SetPayloadValue(idle, memoryPack, -Fixed64.One, "GroupFactor"),
            SerializationUtility.SetPayloadValue(idle, memoryPack, (byte)2, "ResumeLeg"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, byte.MaxValue, "ResumeLeg"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, -2, "MovementGroupId"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, true, "IsAtDestination"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, 0, "StandaloneSchemaVersion"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, 1, "StandaloneSchemaVersion"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, 2, "StandaloneSchemaVersion"),
            SerializationUtility.RemovePayloadEntry(saved, memoryPack, "ActorId"),
            SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Query"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, new Guid(2, 0, 0, new byte[8]), "ActorId"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, Fixed64.Two, "Query", "Agent", "MaxStepUp")
        ];
        foreach (var record in invalid)
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(steering, record, memoryPack));
        Assert.True(steering.ShouldMove);
        Assert.True(steering.HasNavigationGuidance);
        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        context.LateSimulate();
        SerializationUtility.PopulateRecord(steering, idle, memoryPack);
        Assert.False(steering.ShouldMove);
        Assert.Null(steering.CurrentQuery);
        Assert.False(steering.HasNavigationGuidance);
        var replacement = new NavSteering(context);
        replacement.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        replacement.StopMove();
    }

    [Theory]
    [InlineData(false, PathAlgorithm.AStar)]
    [InlineData(false, PathAlgorithm.FlowField)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, PathAlgorithm.AStar)]
    [InlineData(true, PathAlgorithm.FlowField)]
#endif
    public void RestoringAHeldActionRequiresANewLeaseAndCompletion(bool memoryPack, PathAlgorithm algorithm)
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context, algorithm);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid, groupId: 0);
        context.Simulate();
        steering.Simulate(actor, out var held);
        context.LateSimulate();
        var old = Assert.IsType<NavigationTransitionInstruction>(held);
        var record = SerializationUtility.SerializeRecord(steering, memoryPack);
        SerializationUtility.PopulateRecord(steering, record, memoryPack);
        Assert.Equal(0, steering.MovementGroupID);
        Assert.Null(steering.PendingTransition);
        Assert.Null(steering.LastAcquisitionStatus);
        Assert.False(steering.HasNavigationGuidance);

        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out var renewed));
        context.LateSimulate();
        var current = Assert.IsType<NavigationTransitionInstruction>(renewed);
        actor.Position = current.DestinationPosition + Vector3d.Up * actor.BodyShape.RootToFootOffsetY;
        Assert.Equal(NavigationGuideStatus.Stale,
            steering.CompletePendingTransition(old, actor, TraversalMedium.Gas, true));
        Assert.Equal(NavigationGuideStatus.Success,
            steering.CompletePendingTransition(current, actor, TraversalMedium.Gas, true));
        steering.StopMove();
    }

    [Theory]
    [InlineData(false, PathAlgorithm.AStar)]
    [InlineData(false, PathAlgorithm.FlowField)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, PathAlgorithm.AStar)]
    [InlineData(true, PathAlgorithm.FlowField)]
#endif
    public void RestoredDirectOnlyTrekCanArriveAtItsExactEndpoint(bool memoryPack, PathAlgorithm algorithm)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(algorithm, out var query, neutral: true);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context) { CanPathfind = false };
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        var active = SerializationUtility.SerializeRecord(steering, memoryPack);
        SerializationUtility.PopulateRecord(steering, active, memoryPack);
        Assert.False(steering.HasLineOfSightPath);

        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        Assert.True(steering.HasLineOfSightPath);
        context.LateSimulate();
        actor.Position = query.End.Position + Vector3d.Up * actor.BodyShape.RootToFootOffsetY;
        context.Simulate();
        Assert.Equal(Vector3d.Zero, steering.Simulate(actor, out _));
        Assert.True(steering.IsAtDestination);
        context.LateSimulate();

        var completed = SerializationUtility.SerializeRecord(steering, memoryPack);
        var restored = new NavSteering(context);
        SerializationUtility.PopulateRecord(restored, completed, memoryPack);
        Assert.True(restored.IsAtDestination);
        Assert.Null(restored.CurrentQuery);
        Assert.False(restored.ShouldMove);
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar, null)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.FlowField, null)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.AStar, null)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField, null)]
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar, false)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(NavigationAcquisitionMode.Immediate, PathAlgorithm.AStar, true)]
    [InlineData(NavigationAcquisitionMode.Scheduled, PathAlgorithm.FlowField, true)]
#endif
    public void DirectOnlyBlockedActorRetriesFourTimesThenStops(
        NavigationAcquisitionMode mode, PathAlgorithm algorithm, bool? restoreWithMemoryPack)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(algorithm, out var query, neutral: true);
        context.SetFrameRate(32);
        var actor = new Vehicle(query) { StuckThresholdSpeed = Fixed64.One };
        var steering = new NavSteering(context) { CanPathfind = false };
        steering.ConfigureAcquisitionMode(mode);
        string events = "";
        steering.Events.OnIsStuck += () => events += "stuck ";
        steering.Events.OnStopMove += () => events += "stop";
        steering.Events.OnArrive += () => events += "arrive";
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        try
        {
            // Physics rejects every proposal on a clear ray. Only usable headings
            // count toward the quarter-second window, never queued frames.
            long startFrame = context.FrameCount;
            for (int i = 0; i < 8; i++)
                Assert.Equal(Vector3d.Right, NextSample());
            if (mode == NavigationAcquisitionMode.Scheduled)
                Assert.True(context.FrameCount > startFrame + 8);
            for (int retry = 0; retry < 4; retry++)
            {
                if (retry == 2 && restoreWithMemoryPack is bool memoryPack)
                {
                    var record = SerializationUtility.SerializeRecord(steering, memoryPack);
                    SerializationUtility.PopulateRecord(steering, record, memoryPack);
                }
                Assert.Equal(Vector3d.Zero, NextSample());
                Assert.False(steering.HasLineOfSightPath);
                Assert.True(steering.ShouldMove);
                Assert.Empty(events);
            }
            Assert.Equal(Vector3d.Zero, NextSample());
            Assert.True(steering.IsStuck);
            Assert.False(steering.ShouldMove);
            Assert.False(steering.IsAtDestination);
            Assert.Null(steering.CurrentQuery);
            Assert.Equal(0, context.Guides.Scheduler.RetainedRequestCount);

            // A stopped trek stays stopped when the obstruction clears.
            Assert.Equal(Vector3d.Zero, NextSample());
            steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
            Assert.Equal(Vector3d.Right, NextSample());
            Assert.False(steering.IsStuck);
            Assert.Equal("stuck stop", events);
        }
        finally
        {
            steering.StopMove();
        }

        Vector3d NextSample() => NextDirectSample(context, steering, actor);
    }

    [Theory]
    [InlineData(NavigationAcquisitionMode.Immediate, null)]
    [InlineData(NavigationAcquisitionMode.Immediate, 0)]
    [InlineData(NavigationAcquisitionMode.Scheduled, null)]
    [InlineData(NavigationAcquisitionMode.Scheduled, 0)]
    public void DirectOnlyStuckRetryRechecksFromTheAcceptedFootBeforeThePeriodicSlot(
        NavigationAcquisitionMode mode, int? phase)
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var query, neutral: true);
        context.SetFrameRate(8);
        var actor = new Vehicle(query) { StuckThresholdSpeed = Fixed64.One };
        var steering = new NavSteering(context) { CanPathfind = false };
        steering.ConfigureAcquisitionMode(mode);
        steering.ConfigurePathRechecks(64, phase);
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        try
        {
            Assert.Equal(Vector3d.Right, NextSample());
            Assert.Equal(Vector3d.Right, NextSample());
            Assert.Equal(Vector3d.Zero, NextSample());
            Assert.False(steering.HasLineOfSightPath);

            // An external push restores speed before the next direct proof.
            actor.Velocity = Vector3d.Right;
            actor.Position += actor.Velocity * context.DeltaTime;
            Assert.Equal(Vector3d.Right, NextSample());
            Assert.True(steering.HasLineOfSightPath);
            Assert.Equal(query.Start.Position + actor.Velocity * context.DeltaTime,
                steering.CurrentQuery!.Value.Start.Position);
            Assert.False(steering.IsStuck);

            // Matching the threshold restores both the slow window and all four retries.
            actor.Velocity = Vector3d.Zero;
            Assert.Equal(Vector3d.Right, NextSample());
            Assert.Equal(Vector3d.Right, NextSample());
            for (int retry = 0; retry < 4; retry++)
            {
                Assert.Equal(Vector3d.Zero, NextSample());
                Assert.True(steering.ShouldMove);
            }
            Assert.Equal(Vector3d.Zero, NextSample());
            Assert.True(steering.IsStuck);
            Assert.False(steering.ShouldMove);
        }
        finally
        {
            steering.StopMove();
        }

        Vector3d NextSample() => NextDirectSample(context, steering, actor);
    }

    private static Vector3d NextDirectSample(TrailblazerWorldContext context, NavSteering steering, Vehicle actor)
    {
        // Scheduled retries may need several context frames. An Immediate retry
        // must produce its result on the very next call.
        for (int frame = 0; frame < 32; frame++)
        {
            context.Simulate();
            var heading = steering.Simulate(actor, out var action);
            context.LateSimulate();
            Assert.Null(action);
            Assert.False(steering.HasNavigationGuidance);
            if (steering.LastAcquisitionStatus != NavigationGuideStatus.Pending)
            {
                Assert.Equal(NavigationGuideStatus.Success, steering.LastAcquisitionStatus);
                return heading;
            }
            Assert.Equal(NavigationAcquisitionMode.Scheduled, steering.AcquisitionMode);
            Assert.True(steering.IsAwaitingGuidance);
            Assert.Equal(Vector3d.Zero, heading);
        }
        throw new InvalidOperationException("The four-cell direct request did not complete.");
    }

    [Fact]
    public void DirectOnlyReplacementCannotInheritThePreviousRecheckDelay()
    {
        using var context = NavSteeringAcquisitionTests.CreateContext(PathAlgorithm.AStar, out var query, neutral: true);
        var actor = new Vehicle(query);
        var steering = new NavSteering(context) { CanPathfind = false };
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        steering.ApplyGuidedTrekRequest(query, actor, TraversalMedium.Solid);
        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.Simulate(actor, out _));
        context.LateSimulate();
        steering.StopMove();
    }

    [Fact]
    public void InstalledSteeringLoadsOnlyThroughTheIdleNavigator()
    {
        using var context = PathTestFactory.CreateContextWithGrid();
        var query = Publish(context);
        var host = new TestNavigator(context);
        host.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, new Vehicle(query).Position, query.Agent);
        var steering = host.Steering!;
        var child = SerializationUtility.SerializeRecord(new NavSteering(context), false);
        var parent = SerializationUtility.SerializeRecord(host, false);
        host.ApplyGuidedTrekRequest(query, TrekSpeed.Fast);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(steering, child, false));
        bool callback = false;
        steering.Events.OnStartTraversal = _ =>
        {
            callback = true;
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host, parent, false));
        };
        context.Simulate();
        Assert.Equal(Vector3d.Right, steering.Simulate(host, out _));
        Assert.True(callback);
        Assert.True(host.IsGuided);
        Assert.Equal(query, steering.CurrentQuery);
        context.LateSimulate();
        host.Reset();
    }

    private static PathQuery Publish(TrailblazerWorldContext context, PathAlgorithm? transition = null,
        PathAlgorithm ordinary = PathAlgorithm.AStar, int traceIntervals = 0)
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
            transition ?? ordinary, new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, traceIntervals, 1024, 0),
            allowTransitions: transition.HasValue);
    }
}
