using System;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class SpatialMovementTests : IDisposable
{
    private readonly TrailblazerWorldContext _world = PathTestFactory.CreateContextWithGrid();
    private readonly PathQuery _query;
    private readonly MockSteerAgent _actor;
    private readonly NavSteering _steering;
    private readonly NavMotor _motor;

    private static TrekCondition Ground => new()
    {
        Medium = TraversalMedium.Solid,
        GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
    };

    public SpatialMovementTests()
    {
        _world.SetFrameRate(16);
        _world.Forces.GravityForce = Fixed64.Zero;
        var grid = _world.World.ActiveGrids[0];
        Assert.True(grid.Configuration.TryNormalize(out var binding));
        var start = new VoxelIndex(4, 4, 5);
        var end = new VoxelIndex(5, 4, 5);
        var ground = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var map = new NavigationMapBuilder("lane", binding).AddCell(start, ground).AddCell(end, ground).Build();
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(_world, map, 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        _world.LateSimulate();
        _actor = new MockSteerAgent(GuidedPathTestScene.Anchor(binding, start) + Vector3d.Up * Fixed64.Quarter)
        {
            Size = Fixed64.Half
        };
        _query = new PathQuery(new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, start), "lane"),
            new NavigationEndpoint(GuidedPathTestScene.Anchor(binding, end), "lane"), _actor.NavigationProfile,
            policy.Key, new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 128, 1024, 0), allowTransitions: false);
        _steering = new NavSteering(_world);
        _steering.ApplyGuidedTrekRequest(_query, _actor, TraversalMedium.Solid);
        _motor = new NavMotor(_world, Ground);
    }

    public void Dispose()
    {
        _steering.StopMove();
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    private TrekRequest Sample()
    {
        _world.Simulate();
        var heading = _steering.Simulate(_actor, out var action);
        Assert.Null(action);
        Assert.Equal(Vector3d.Right, heading);
        return new TrekRequest
        {
            Origin = _actor.Position,
            FootPosition = _actor.Position - Vector3d.Up * _actor.BodyShape.RootToFootOffsetY,
            Direction = heading,
            Speed = TrekSpeed.Fast
        };
    }

    [Fact]
    public void PausedOrReplacedTrekCannotReuseTheLastHeading()
    {
        var navigator = new TestNavigator(_world);
        navigator.Activate(Ground, _actor.Position, _query.Agent, modules: NavigatorModules.Steering);
        try
        {
            navigator.ApplyGuidedTrekRequest(_query);
            Sample();
            var distance = Fixed64.Quarter;
            var step = _steering.SuggestDisplacement(distance);
            Assert.Equal(Vector3d.Right * distance, step);
            navigator.Simulate(distance);
            Assert.Equal(navigator.Position + step, navigator.RequestedFramePosition);
            navigator.AcceptPosition(navigator.Position);
            _world.LateSimulate();

            _steering.CanMove = navigator.Steering!.CanMove = false;
            _world.Simulate();
            Assert.Equal(Vector3d.Zero, _steering.Simulate(_actor, out _));
            Assert.Equal(Vector3d.Zero, _steering.SuggestDisplacement(distance));
            navigator.Simulate(distance);
            Assert.Equal(navigator.Position, navigator.RequestedFramePosition);
            navigator.AcceptPosition(navigator.Position);
            _world.LateSimulate();

            _steering.CanMove = true;
            var old = Sample();
            _steering.ApplyGuidedTrekRequest(_query, _actor, TraversalMedium.Solid);
            Assert.Throws<InvalidOperationException>(() =>
                SpatialMovement.Simulate(_motor, _steering, old, out _, out _, out _));
            Assert.Equal(Vector3d.Zero, _steering.SuggestDisplacement(distance));
            Assert.Null(_steering.LastMovementStatus);
            _world.LateSimulate();
        }
        finally
        {
            navigator.Reset();
        }
    }

    [Fact]
    public void AHeadingBelongsToOneWorldFootDirectionAndFrame()
    {
        using var other = TrailblazerWorldContext.CreateOwned();
        var foreign = new NavMotor(other, Ground);
        var request = Sample();
        void Prepare(NavMotor motor, TrekRequest input) =>
            SpatialMovement.Simulate(motor, _steering, input, out _, out _, out _);

        Assert.Throws<InvalidOperationException>(() => Prepare(foreign, request));
        var wrong = request;
        wrong.FootPosition = null;
        Assert.Throws<InvalidOperationException>(() => Prepare(_motor, wrong));
        wrong = request;
        wrong.Direction = Vector3d.Left;
        Assert.Throws<InvalidOperationException>(() => Prepare(_motor, wrong));
        Assert.False(foreign.TraversalInProgress);
        Assert.False(_motor.TraversalInProgress);
        _world.LateSimulate();
        _world.Simulate();
        Assert.Throws<InvalidOperationException>(() => Prepare(_motor, request));
        Assert.Equal(Vector3d.Zero, _steering.SuggestDisplacement(Fixed64.Quarter));
        Assert.Equal(NavigationGuideStatus.Stale, _steering.LastMovementStatus);
        _world.LateSimulate();
    }

    [Fact]
    public void SnapshotPressureHoldsOneStepAndPreservesTheRouteForRetry()
    {
        var request = Sample();
        var pins = new NavigationWorldGraphLease?[_world.Settings.MaxConcurrentSnapshotLeases];
        try
        {
            for (int i = 0; i < pins.Length; i++)
            {
                pins[i] = _world.Pathing.TryAcquireNavigationGraph();
                Assert.NotNull(pins[i]);
            }
            Assert.Equal(Vector3d.Zero, _steering.SuggestDisplacement(Fixed64.Quarter));
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, _steering.LastMovementStatus);
            Assert.True(_steering.ShouldMove);
            request.Direction = _steering.TargetDirection;
            Assert.Equal(Vector3d.Zero, request.Direction);
            Assert.Throws<InvalidOperationException>(() =>
                SpatialMovement.Simulate(_motor, _steering, request, out _, out _, out _));
            Assert.False(_motor.TraversalInProgress);
            Assert.Equal(Vector3d.Zero, _steering.SuggestDisplacement(Fixed64.Quarter));
            Assert.Equal(NavigationGuideStatus.CapacityExceeded, _steering.LastMovementStatus);
        }
        finally
        {
            foreach (var pin in pins)
                pin?.Dispose();
        }
        _world.LateSimulate();

        Sample();
        Assert.Equal(Vector3d.Right * Fixed64.Quarter, _steering.SuggestDisplacement(Fixed64.Quarter));
        Assert.Equal(NavigationGuideStatus.Success, _steering.LastMovementStatus);
        _world.LateSimulate();
    }

    [Fact]
    public void CachedVisibilityCannotAuthorizeTravelWithARetiredPolicy()
    {
        Sample();
        Assert.True(_steering.HasLineOfSightPath);
        _world.LateSimulate();
        var replacement = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 2),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        var publication = new NavigationAreaPolicyCommitOperation(replacement, 3, _world.FrameCount + 1);
        Assert.True(_world.Pathing.Admit(publication));
        GuidedPathTestScene.AdvanceUntilApplied(_world, publication.Receipt);

        // The periodic visibility check is not due yet. The step still needs the exact policy.
        Assert.Equal(Vector3d.Right, _steering.Simulate(_actor, out _));
        Assert.Equal(Vector3d.Zero, _steering.SuggestDisplacement(Fixed64.Quarter));
        Assert.Equal(NavigationGuideStatus.Stale, _steering.LastMovementStatus);
        _world.LateSimulate();
    }

    [Fact]
    public void UnrepresentableFootFromCrosswiseMomentumAbortsTheOpenMotor()
    {
        _world.SetFrameRate(1);
        // With no braking, one second of forward momentum survives the rightward order.
        // The displacement fits, but adding it to the positive Z start would saturate.
        Assert.True(_query.Start.Position.Z > Fixed64.Zero);
        _motor.Handler.Move.MaxGroundAcceleration = Fixed64.Zero;
        _actor.Velocity = Vector3d.Forward * Fixed64.MaxValue;
        _motor.SetVelocity(_actor.Velocity);
        var request = Sample();
        Assert.Throws<OverflowException>(() =>
            SpatialMovement.Simulate(_motor, _steering, request, out _, out _, out _));
        Assert.False(_motor.TraversalInProgress);
        Assert.True(_steering.ShouldMove);
        _world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATraversableSlopeChecksTheStepWhileSlidingRemainsPhysical(bool steep)
    {
        var normal = steep
            ? new Vector3d(Fixed64.FromFraction(4, 5), Fixed64.FromFraction(3, 5), Fixed64.Zero)
            : new Vector3d(Fixed64.Zero, Fixed64.FromFraction(4, 5), Fixed64.FromFraction(3, 5));
        var ground = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = normal }
        };
        var motor = new NavMotor(_world, ground);
        motor.Handler.Slide!.SlidingSpeed = (Fixed64)8;
        var request = Sample();
        Assert.True(SpatialMovement.Simulate(motor, _steering, request, out var travel, out _, out _));
        if (steep)
        {
            Assert.Null(_steering.LastMovementStatus);
            Assert.True(travel.Y < Fixed64.Zero);
        }
        else
        {
            Assert.Equal(NavigationGuideStatus.Success, _steering.LastMovementStatus);
            Assert.True(travel.X > Fixed64.Zero);
        }
        motor.AbortTraversalFrame();
        _world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWorldChangeAfterSamplingHoldsPropulsionButKeepsGravity(bool publishGraph)
    {
        _world.Forces.GravityForce = (Fixed64)16;
        var request = Sample();
        if (publishGraph)
        {
            // Change only the graph revision, keeping the frame and raw grid sequence fixed.
            var store = _world.Pathing.NavigationGraphStore;
            var graph = store.Current;
            Assert.Equal(NavigationCandidatePublication.Published,
                store.TryPublish(graph.WithGraphVersion(graph.GraphVersion + 1)));
        }
        else
        {
            var grid = _world.World.ActiveGrids[0];
            Assert.True(grid.TryGetVoxel(new VoxelIndex(1, 0, 0), out var voxel));
            Assert.True(grid.TryAddObstacle(voxel!, _world.World.AllocateObstacleToken()));
        }
        Assert.True(SpatialMovement.Simulate(_motor, _steering, request, out var travel, out _, out _));
        Assert.Equal(Vector3d.Down * _world.DeltaTime, travel);
        Assert.Equal(NavigationGuideStatus.Stale, _steering.LastMovementStatus);
        Assert.True(_steering.ShouldMove);
        _motor.AbortTraversalFrame();
        _world.LateSimulate();
    }

    [Fact]
    public void AGripResolverCanCancelTheTrekWithoutLeavingAnUncommittableMotor()
    {
        var request = Sample();
        request.IsRequestingClimb = true;
        _motor.Handler.Climb!.ClimbResolver = new DeniedGrip(_steering);
        Assert.True(SpatialMovement.Simulate(_motor, _steering, request, out var travel, out _, out _));
        Assert.False(_steering.ShouldMove);
        Assert.Equal(NavigationGuideStatus.Stale, _steering.LastMovementStatus);
        Assert.False(_motor.HasPendingClimb);
        Assert.Equal(Vector3d.Zero, travel);
        _motor.LateSimulate(_actor.Position, _actor.Position, FixedQuaternion.Identity, Ground);
        Assert.False(_motor.TraversalInProgress);
        _world.LateSimulate();
    }

    private sealed class DeniedGrip(NavSteering steering) : IClimbAffordanceResolver
    {
        public bool TryResolveClimbAffordance(TrekRequest request, TransitState state, out ClimbAffordanceSnapshot snapshot)
        {
            steering.StopMove();
            snapshot = default;
            return false;
        }
    }

    [Fact]
    public void DirectAndInstalledMotorsAgreeAfterAClippedStep()
    {
        var navigator = new TestNavigator(_world);
        navigator.Activate(Ground, _actor.Position, _query.Agent, modules: NavigatorModules.Steering | NavigatorModules.Motor);
        try
        {
            navigator.ApplyGuidedTrekRequest(_query, TrekSpeed.Fast);
            for (int frame = 0; frame < 2; frame++)
            {
                var request = Sample();
                Assert.True(SpatialMovement.Simulate(_motor, _steering, request, out var travel, out var carry, out var rotation));
                Assert.Equal(Vector3d.Zero, carry);
                Assert.Equal(FixedQuaternion.Identity, rotation);
                Assert.True(travel.X > Fixed64.Zero);
                Assert.Equal(NavigationGuideStatus.Success, _steering.LastMovementStatus);
                navigator.Simulate();
                Assert.Equal(_actor.Position + travel, navigator.RequestedFramePosition);
                Assert.Equal(_steering.ApproachTarget, navigator.Steering!.ApproachTarget);
                Assert.Equal(_steering.LastMovementStatus, navigator.Steering.LastMovementStatus);

                var previous = _actor.Position;
                _actor.Position += frame == 0 ? travel * Fixed64.Half : travel;
                _motor.LateSimulate(_actor.Position, previous, FixedQuaternion.Identity, Ground);
                navigator.AcceptPosition(_actor.Position);
                _actor.Velocity = _motor.Handler.Move.FrameVelocity;
                Assert.Equal(_actor.Velocity, navigator.Velocity);
                Assert.Equal(_actor.Velocity, navigator.Motor!.Handler.Move.FrameVelocity);
                Assert.Equal(frame == 0 ? NavigationStepOutcome.Clipped : NavigationStepOutcome.Accepted,
                    navigator.LastStepOutcome);
                _world.LateSimulate();
            }
        }
        finally
        {
            navigator.Reset();
        }
    }
}
