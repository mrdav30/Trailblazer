using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Chronicler.Serialization;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Storage;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.MovementGroups;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Trailblazer.Tests.Navigation.Steering;
using Xunit;

namespace Trailblazer.Tests.Navigation;

[Collection("PathingCollection")]
public partial class NavigatorTests : IDisposable
{
    [Fact]
    public void ComposedMotorLeavesTraversalWithTheNavigator()
    {
        var actor = CreateNavigator(Vector3d.Zero);
        var motor = actor.Motor!;
        try
        {
            Assert.Throws<InvalidOperationException>(() => motor.BindContext(TestWorld.Context));
            Assert.Throws<InvalidOperationException>(() => motor.OnInitialize(new TrekCondition()));
            Assert.Throws<InvalidOperationException>(() => motor.SetVelocity(Vector3d.Up));
            Assert.Throws<InvalidOperationException>(() => motor.SyncTraversalState(new TrekCondition()));
            Assert.Throws<InvalidOperationException>(() => motor.Simulate(new TrekRequest(), out _, out _, out _));
            TestWorld.Context.Simulate();
            actor.Simulate();
            Assert.Throws<InvalidOperationException>(() => motor.Handler.SyncTransientState(new LocomotionHandler()));
            Assert.Throws<InvalidOperationException>(motor.AbortTraversalFrame);
            Assert.Throws<InvalidOperationException>(() => motor.LateSimulate(
                actor.Position, actor.Position, actor.Rotation, new TrekCondition()));
            Assert.True(motor.TraversalInProgress);
            actor.LateSimulate();
            TestWorld.Context.LateSimulate();
            Assert.False(motor.TraversalInProgress);
            var state = motor.CurrentState;
            Assert.NotNull(state.PreviousState);
            actor.Reset();
            Assert.Equal(TraversalMedium.Unknown, state.Medium);
            Assert.Null(state.PreviousState);
            Assert.Null(state.GroundState);
        }
        finally { actor.Reset(); }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void ComposedMotorAndHandlerCanOnlyRestoreThroughTheNavigator(bool memoryPack)
    {
        var actor = CreateNavigator(Vector3d.Zero);
        var motor = actor.Motor!;
        try
        {
            var handler = motor.Handler;
            var events = motor.Events;
            var state = motor.CurrentState;
            var record = SerializationUtility.SerializeRecord(actor, memoryPack);
            var turning = actor.Turning!;
            var turnRecord = SerializationUtility.SerializeRecord(turning, memoryPack);
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(turning, turnRecord, memoryPack));
            var motorRecord = SerializationUtility.SerializeRecord(motor, memoryPack);
            var handlerRecord = SerializationUtility.SerializeRecord(motor.Handler, memoryPack);
            foreach (var module in handler.GetLocomotions())
            {
                var moduleRecord = SerializationUtility.SerializeRecord(module, memoryPack);
                Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(module, moduleRecord, memoryPack));
            }
            motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, motorRecord, memoryPack));
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor.Handler, handlerRecord, memoryPack));
            Assert.Null(motor.Handler.Jump);
            SerializationUtility.PopulateRecord(actor, record, memoryPack);
            Assert.Same(motor, actor.Motor);
            Assert.Same(turning, actor.Turning);
            Assert.Same(handler, motor.Handler);
            Assert.Same(events, motor.Events);
            Assert.Same(state, motor.CurrentState);
            Assert.NotNull(motor.Handler.Jump);
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, motorRecord, memoryPack));
        }
        finally { actor.Reset(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StalePreparedMotionShouldRejectBeforeChangingPoseOrPublishingCells(bool reset)
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        try
        {
            TestWorld.Context.Simulate();
            navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
            navigator.Simulate();
            navigator.AddPositionDelta(Vector3d.Right);
            Vector3d before = navigator.Position;
            int notifications = 0;
            navigator.CommittedCellChanged += _ => notifications++;
            if (reset) TestWorld.Context.Reset();
            TestWorld.Context.Simulate();

            Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
            Assert.Equal(before, navigator.Position);
            Assert.Equal(Vector3d.Zero, navigator.Velocity);
            Assert.Equal(0, notifications);
            Assert.True(navigator.Motor!.TraversalInProgress);
        }
        finally { navigator.Reset(); }
    }

    public NavigatorTests()
    {
        TestWorld.Setup();
        var config = new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8));
        TestWorld.World.TryAddGrid(config, out _);
    }

    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void ExternalLiftDoesNotSpendAClippedJumpAndNotificationFailureCannotRepeatTheRetry()
    {
        var context = TestWorld.Context;
        context.SetFrameRate(32);
        var navigator = CreateNavigator(Vector3d.Zero);
        try
        {
            navigator.SetGroundContact(navigator.FootPosition.Y, Vector3d.Up, updateMotorState: true);
            var motor = navigator.Motor!;
            motor.Handler.Forces.GravityForce = (Fixed64)8;
            motor.Handler.Jump!.BaseJumpHeight = Fixed64.One;
            int starts = 0;
            var other = SerializationUtility.SetPayloadValue(SerializationUtility.SerializeRecord(navigator, false),
                false, new Guid("ba459d62-b410-4ce5-b25b-0afdb085c644"), "GlobalId");
            var failure = new InvalidOperationException("Jump subscriber failed.");
            motor.Events.OnStartJump = _ =>
            {
                starts++;
                Assert.False(motor.TraversalInProgress);
                var cell = Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, navigator));
                Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, cell, out var ticket));
                Assert.Throws<InvalidOperationException>(navigator.Reset);
                Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(navigator, other, false));
                Assert.True(GridOccupantManager.TryGetOccupancyTicket(context.World, navigator, cell, out var retained));
                Assert.Equal(ticket, retained);
                Assert.Throws<InvalidOperationException>(navigator.Simulate);
                Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
                throw failure;
            };

            context.Simulate();
            navigator.ApplyInputTrekRequest(isRequestingJump: true);
            navigator.Simulate();
            var step = Vector3d.Up / 8;
            Assert.Equal(step, navigator.RequestedFramePosition);
            // Reject the launch while an independent lift travels the same distance.
            navigator.AddLocomotionDisplacement(-step);
            navigator.AddPositionDelta(step);
            navigator.LateSimulate();
            context.LateSimulate();
            Assert.Equal(step, navigator.Position);
            Assert.Equal(0, motor.Handler.Jump.JumpCount);
            Assert.Equal(0, starts);

            context.Simulate();
            navigator.ApplyInputTrekRequest(isRequestingJump: true);
            navigator.Simulate();
            navigator.SetAirborne(surfaceLevel: navigator.FootPosition.Y);
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(navigator.LateSimulate));
            context.LateSimulate();
            Assert.Equal(step * 2, navigator.Position);
            Assert.Equal(1, starts);
            Assert.Equal(1, motor.Handler.Jump.JumpCount);
            Assert.False(navigator.FrameRequest.IsRequestingJump);
            Assert.False(motor.TraversalInProgress);

            context.Simulate();
            navigator.Simulate();
            navigator.LateSimulate();
            context.LateSimulate();
            Assert.Equal(1, starts);
            Assert.False(motor.Handler.Jump.IsHoldingJump);
        }
        finally { navigator.Reset(); }
    }

    [Fact]
    public void ThrowingFallObserverLeavesTheAcceptedFrameClosed()
    {
        var navigator = CreateNavigator(Vector3d.Up);
        try
        {
            navigator.SetAirborne(surfaceLevel: Fixed64.Zero, updateMotorState: true);
            var failure = new InvalidOperationException("Fall subscriber failed.");
            navigator.Motor!.Events.OnStartFall = () => throw failure;
            TestWorld.Context.Simulate();
            navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
            navigator.Simulate();
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(navigator.LateSimulate));
            Assert.False(navigator.Motor.TraversalInProgress);
            Assert.True(navigator.Motor.IsFalling);
            var accepted = navigator.Position;
            Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
            Assert.Equal(accepted, navigator.Position);
            Assert.False(navigator.FrameRequest.IsRequestingJump);
            TestWorld.Context.LateSimulate();
        }
        finally { navigator.Reset(); }
    }

    [Fact]
    public void AirborneNavigatorLimitsRequestedFallAndResumesFromTheHostAcceptedSpeed()
    {
        var context = TestWorld.Context;
        context.SetFrameRate(16);
        var navigator = new TestNavigator(context);
        try
        {
            navigator.Setup(Vector3d.Up, PathTestFactory.DefaultNavigationProfile, velocity: Vector3d.Down * (Fixed64)10);
            navigator.Initialize(new TrekCondition { Medium = TraversalMedium.Gas, CeilingLevel = Fixed64.MaxValue });
            var forces = navigator.Motor!.Handler.Forces;
            forces.GravityForce = (Fixed64)8;
            forces.TerminalVelocity = Fixed64.Two;

            context.Simulate();
            navigator.Simulate();
            Assert.Equal(Fixed64.FromFraction(7, 8), navigator.RequestedFramePosition.Y);
            navigator.ResolveAcceptedFramePosition(Vector3d.Up * Fixed64.FromFraction(31, 32));
            navigator.LateSimulate();
            context.LateSimulate();
            Assert.Equal(-Fixed64.Half, navigator.Velocity.Y);

            context.Simulate();
            navigator.Simulate();
            navigator.LateSimulate();
            context.LateSimulate();
            Assert.Equal(-Fixed64.One, navigator.Velocity.Y);
            Assert.Equal(navigator.Velocity, navigator.Motor.Handler.Move.FrameVelocity);
        }
        finally { navigator.Reset(); }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SteepSlide_ReplaysDownhillTravelAndLosesSteeringOnAirborneCommit(bool useMemoryPack)
    {
        var context = TestWorld.Context;
        context.SetFrameRate(16);
        var source = CreateNavigator(Vector3d.Zero);
        using var replay = TrailblazerWorldContext.CreateOwned();
        replay.SetFrameRate(16);
        var restored = CreateNavigator(Vector3d.Up, context: replay);
        try
        {
            var handler = source.Motor!.Handler;
            handler.Slide!.SlidingSpeed = (Fixed64)8;
            handler.Move.MaxGroundAcceleration = (Fixed64)512;
            handler.Move.MaxAirAcceleration = (Fixed64)512;
            handler.Forces.GravityForce = (Fixed64)16;
            Vector3d normal = new(Fixed64.FromFraction(4, 5), Fixed64.FromFraction(3, 5), Fixed64.Zero);
            source.SetGroundContact(source.FootPosition.Y, normal, updateMotorState: true);

            context.Simulate();
            replay.Simulate();
            source.ApplyInputTrekRequest(Vector3d.Left, TrekSpeed.Fast);
            source.Simulate();
            source.LateSimulate();
            context.LateSimulate();
            replay.LateSimulate();
            Assert.True(handler.Slide.IsSliding);
            Assert.True(source.Position.X > Fixed64.Zero);
            Assert.True(source.Position.Y < Fixed64.Zero);

            object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
            SerializationUtility.PopulateRecord(restored, payload, useMemoryPack);
            Assert.True(restored.Motor!.Handler.Slide!.IsSliding);

            // The host accepts the last downhill step but finds no support at its end.
            var actors = new[] { source, restored };
            context.Simulate();
            replay.Simulate();
            foreach (var actor in actors)
            {
                actor.ApplyInputTrekRequest(Vector3d.Forward, TrekSpeed.Fast);
                actor.Simulate();
                actor.SetAirborne();
                actor.LateSimulate();
                Assert.False(actor.Motor!.Handler.Slide!.IsSliding);
            }
            context.LateSimulate();
            replay.LateSimulate();
            Assert.True(source.Velocity.X > Fixed64.Zero);
            Assert.True(source.Velocity.Z > Fixed64.Zero);
            Assert.Equal(source.Position, restored.Position);
            Assert.Equal(source.Velocity, restored.Velocity);

            context.Simulate();
            replay.Simulate();
            foreach (var actor in actors)
            {
                actor.Motor!.Handler.Move.IsEnabled = false;
                actor.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
                actor.Simulate();
                actor.LateSimulate();
                Assert.Equal(Fixed64.Zero, actor.Velocity.X);
                Assert.Equal(Fixed64.Zero, actor.Velocity.Z);
                Assert.True(actor.Velocity.Y < Fixed64.Zero);
            }
            context.LateSimulate();
            replay.LateSimulate();
            Assert.Equal(source.Position, restored.Position);
            Assert.Equal(source.Velocity, restored.Velocity);
        }
        finally { source.Reset(); restored.Reset(); }
    }

    [Fact]
    public void Setup_ShouldUseTheExactNavigationProfileAsBodyAuthority()
    {
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(
                radius: Fixed64.Half,
                height: (Fixed64)2,
                rootToFootOffsetY: Fixed64.Quarter),
            maxStepUp: Fixed64.Half,
            maxDropDown: Fixed64.One,
            allowedMedia: TraversalMedia.Solid,
            capabilities: TraversalCapability.Climb);
        var navigator = new TestNavigator(TestWorld.Context);
        Vector3d rootPosition = new(2, 3, 4);

        navigator.Setup(rootPosition, profile);

        navigator.NavigationProfile.Should().Be(profile);
        navigator.BodyShape.Should().Be(profile.Shape);
        navigator.Radius.Should().Be(profile.Shape.Radius);
        navigator.FootPosition.Should().Be(
            rootPosition + Vector3d.Down * profile.Shape.RootToFootOffsetY);
    }

    [Fact]
    public void GroundedDefaultTurning_ShouldProjectSlopeHeadingOntoWorldPlane()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        navigator.ApplyInputTrekRequest(
            direction: new Vector3d(Fixed64.One, Fixed64.Half, Fixed64.Zero),
            speed: TrekSpeed.Slow);

        navigator.ResolveTurnDirection(
                navigator.FrameRequest,
                out Vector3d turnDirection)
            .Should().BeTrue();

        turnDirection.Should().Be(Vector3d.Right,
            "a world-Y-up grounded body must remain upright while following an ascending surface heading");
    }

    [Fact]
    public void CoreOnlyDefaultTurning_ShouldRemainPlanarWithoutWaterLocomotion()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
        motor.Handler.Water.Should().BeNull();
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        navigator.ApplyInputTrekRequest(
            direction: new Vector3d(Fixed64.One, Fixed64.Half, Fixed64.Zero),
            speed: TrekSpeed.Slow);

        TestWorld.Context.Simulate();
        navigator.Simulate();

        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right),
            "omitting optional water locomotion must not pitch surface-facing movement vertically");
    }

    [Fact]
    public void FallingDefaultTurning_ShouldProjectSurfaceHeadingOntoWorldPlane()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        navigator.SetAirborne(updateMotorState: true);
        navigator.ApplyInputTrekRequest(
            direction: new Vector3d(Fixed64.One, -Fixed64.Half, Fixed64.Zero),
            speed: TrekSpeed.Slow);

        navigator.ResolveTurnDirection(
                navigator.FrameRequest,
                out Vector3d turnDirection)
            .Should().BeTrue();

        turnDirection.Should().Be(Vector3d.Right,
            "losing support during a surface route must not pitch a world-Y-up body into the terrain");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollisionFacingUsesVerticalTravelOnlyWhenFlying(bool flying)
    {
        var actor = CreateNavigator(Vector3d.Zero);
        try
        {
            var turn = actor.Turning!;
            var travel = Vector3d.Up + Vector3d.Right;
            actor.FaceMovement = false;
            actor.SetAirborne(updateMotorState: true);
            actor.SetTestPosition(travel, syncLastPosition: false);
            actor.NotifyCollision();
            actor.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast, isRequestingFlight: flying);
            TestWorld.Context.Simulate();
            actor.Simulate();
            Assert.False(turn.HasPendingTurn);
            actor.LateSimulate();
            Assert.True(turn.HasPendingTurn);
            TestWorld.Context.LateSimulate();

            TestWorld.Context.Simulate();
            actor.Simulate();
            actor.LateSimulate();
            Assert.Equal(FixedQuaternion.FromDirection(flying ? travel : Vector3d.Right), turn.TargetRotation);
            TestWorld.Context.LateSimulate();
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void FlightAdmission_ShouldUseThreeDimensionalDefaultFacingInTheAdmissionFrame()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        Vector3d flightDirection = new(Fixed64.One, Fixed64.Half, Fixed64.Zero);
        navigator.SetAirborne(updateMotorState: true);
        navigator.ApplyInputTrekRequest(
            flightDirection,
            TrekSpeed.Fast,
            isRequestingFlight: true);

        TestWorld.Context.Simulate();
        navigator.Simulate();

        motor.IsFlying.Should().BeFalse();
        motor.HasPendingFlight.Should().BeTrue();
        Assert.Throws<InvalidOperationException>(() => navigator.SetWaterContact(Fixed64.One, updateMotorState: true));
        Assert.Throws<InvalidOperationException>(() => navigator.ReplaceTrekCondition(
            new TrekCondition { Medium = TraversalMedium.Solid }, updateMotorState: true));
        Assert.Equal(TraversalMedium.Gas, navigator.FrameCondition.Medium);
        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(flightDirection));
        TestWorld.Context.LateSimulate();
        motor.HasPendingFlight.Should().BeFalse();
        motor.IsFlying.Should().BeTrue();
        Assert.True(navigator.ResolveTurnDirection(new TrekRequest { Direction = flightDirection }, out var facing));
        Assert.Equal(flightDirection, facing);
        navigator.Reset();
    }

    [Fact]
    public void FlightRelease_ShouldReturnDefaultFacingToTheWorldPlaneInTheReleaseFrame()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        navigator.SetAirborne(updateMotorState: true);
        navigator.ApplyInputTrekRequest(
            Vector3d.Forward,
            TrekSpeed.Fast,
            isRequestingFlight: true);
        TestWorld.Context.Simulate();
        navigator.Simulate();
        navigator.LateSimulate();
        TestWorld.Context.LateSimulate();
        motor.IsFlying.Should().BeTrue();

        navigator.ApplyInputTrekRequest(
            new Vector3d(Fixed64.One, Fixed64.Half, Fixed64.Zero),
            TrekSpeed.Fast,
            isRequestingFlight: false);
        TestWorld.Context.Simulate();
        navigator.Simulate();

        motor.IsFlying.Should().BeTrue();
        motor.HasPendingFlight.Should().BeFalse();
        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
        TestWorld.Context.LateSimulate();
        motor.IsFlying.Should().BeFalse();
        navigator.Reset();
    }

    [Fact]
    public void ClimbAdmission_ShouldUseThreeDimensionalDefaultFacingInTheAdmissionFrame()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        Vector3d climbDirection = new(Fixed64.One, Fixed64.Half, Fixed64.Zero);
        motor.Handler.Climb!.ClimbResolver = new NavigatorClimbResolver
        {
            OnResolve = () =>
            {
                var cell = Assert.Single(GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator));
                Assert.Throws<InvalidOperationException>(navigator.Reset);
                Assert.Equal(cell, Assert.Single(GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator)));
            }
        };
        navigator.ApplyInputTrekRequest(
            climbDirection,
            TrekSpeed.Fast,
            isRequestingClimb: true);

        TestWorld.Context.Simulate();
        navigator.Simulate();

        motor.IsClimbing.Should().BeFalse();
        motor.HasPendingClimb.Should().BeTrue();
        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(climbDirection));
        TestWorld.Context.LateSimulate();
        motor.HasPendingClimb.Should().BeFalse();
        motor.IsClimbing.Should().BeTrue();
        navigator.Reset();
    }

    [Fact]
    public void ClimbCapabilityLoss_ShouldReturnDefaultFacingToTheWorldPlaneInTheDetachFrame()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        ClimbLocomotion climb = TestRequire.NotNull(motor.Handler.Climb);
        climb.ClimbResolver = new NavigatorClimbResolver();
        navigator.ApplyInputTrekRequest(
            Vector3d.Forward,
            TrekSpeed.Fast,
            isRequestingClimb: true);
        TestWorld.Context.Simulate();
        navigator.Simulate();
        navigator.LateSimulate();
        TestWorld.Context.LateSimulate();
        motor.IsClimbing.Should().BeTrue();

        climb.CanClimb = false;
        navigator.ApplyInputTrekRequest(
            new Vector3d(Fixed64.One, Fixed64.Half, Fixed64.Zero),
            TrekSpeed.Fast,
            isRequestingClimb: true);
        TestWorld.Context.Simulate();
        navigator.Simulate();

        motor.IsClimbing.Should().BeTrue();
        motor.HasPendingClimb.Should().BeFalse();
        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
        TestWorld.Context.LateSimulate();
        motor.IsClimbing.Should().BeFalse();
        navigator.Reset();
    }

    [Fact]
    public void ThrowingGripObserverSeesCommittedFlightHandoffAndCannotRepeatIt()
    {
        var context = TestWorld.Context;
        var navigator = CreateNavigator(Vector3d.Zero);
        try
        {
            var motor = navigator.Motor!;
            navigator.SetAirborne(updateMotorState: true);
            navigator.ApplyInputTrekRequest(isRequestingFlight: true);
            context.Simulate();
            navigator.Simulate();
            navigator.LateSimulate();
            context.LateSimulate();
            Assert.True(motor.IsFlying);

            motor.Handler.Climb!.ClimbResolver = new NavigatorClimbResolver();
            int starts = 0;
            var failure = new InvalidOperationException("Grip subscriber failed.");
            motor.Events.OnStartClimb = _ =>
            {
                starts++;
                Assert.True(motor.IsClimbing);
                Assert.False(motor.IsFlying);
                throw failure;
            };
            navigator.ApplyInputTrekRequest(isRequestingClimb: true);
            context.Simulate();
            navigator.Simulate();
            Assert.True(motor.IsFlying);
            Assert.False(motor.IsClimbing);
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(navigator.LateSimulate));
            context.LateSimulate();
            Assert.False(motor.TraversalInProgress);
            Assert.False(navigator.FrameRequest.IsRequestingClimb);
            Assert.Equal(1, starts);

            navigator.ApplyInputTrekRequest(isRequestingClimb: true);
            context.Simulate();
            navigator.Simulate();
            navigator.LateSimulate();
            context.LateSimulate();
            Assert.True(motor.IsClimbing);
            Assert.Equal(1, starts);
        }
        finally { navigator.Reset(); }
    }

    [Fact]
    public void SurfacePressKeepsAcceptedPoseButOnlyAnExitSpendsTheLaunch()
    {
        var world = TestWorld.Context;
        world.SetFrameRate(16);
        var navigator = CreateNavigator(Vector3d.Up);
        try
        {
            navigator.SetWaterContact(Fixed64.One, updateMotorState: true);
            var motor = navigator.Motor!;
            int breaches = 0;
            motor.Events.OnStartWaterBreach = () => breaches++;
            world.Simulate();
            navigator.ApplyInputTrekRequest(isRequestingJump: true);
            navigator.Simulate();
            Assert.True(motor.HasPendingLaunch);
            navigator.LateSimulate();
            world.LateSimulate();
            var first = navigator.Velocity;
            Assert.True(first.Y > Fixed64.Zero);
            Assert.Equal(Vector3d.Zero, motor.Handler.Move.FrameVelocity);
            Assert.Equal(0, breaches);

            world.Simulate();
            navigator.ApplyInputTrekRequest(isRequestingJump: true);
            navigator.Simulate();
            navigator.SetAirborne();
            navigator.LateSimulate();
            world.LateSimulate();
            Assert.Equal(first, navigator.Velocity);
            Assert.Equal(1, motor.Handler.JumpCount);
            Assert.Equal(1, breaches);
        }
        finally { navigator.Reset(); }
    }

    [Fact]
    public void SwimAdmission_ShouldUseThreeDimensionalDefaultFacingInTheAdmissionFrame()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        Vector3d swimDirection = new(Fixed64.One, Fixed64.Half, Fixed64.Zero);
        navigator.SetTrekCondition(medium: TraversalMedium.Liquid, updateMotorState: true);
        navigator.ApplyInputTrekRequest(
            swimDirection,
            TrekSpeed.Fast,
            isRequestingSwim: true);

        TestWorld.Context.Simulate();
        navigator.Simulate();

        motor.Handler.Water!.IsSwimming.Should().BeTrue();
        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(swimDirection));
    }

    [Fact]
    public void ActiveSwimModuleRemoval_ShouldReturnDefaultFacingToTheWorldPlane()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        navigator.SetTrekCondition(medium: TraversalMedium.Liquid, updateMotorState: true);
        navigator.ApplyInputTrekRequest(
            Vector3d.Forward,
            TrekSpeed.Fast,
            isRequestingSwim: true);
        TestWorld.Context.Simulate();
        navigator.Simulate();
        navigator.LateSimulate();
        motor.Handler.Water!.IsSwimming.Should().BeTrue();

        motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
        motor.Handler.Water.Should().BeNull();
        navigator.ApplyInputTrekRequest(
            new Vector3d(Fixed64.One, Fixed64.Half, Fixed64.Zero),
            TrekSpeed.Fast,
            isRequestingSwim: true);
        TestWorld.Context.Simulate();
        navigator.Simulate();

        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
    }

    [Fact]
    public void ExplicitFacing_ShouldRemainThreeDimensionalDuringGroundedTraversal()
    {
        TestNavigator navigator = CreateNavigator(Vector3d.Zero);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        Vector3d facingDirection = new(Fixed64.One, Fixed64.Half, Fixed64.Zero);
        navigator.ApplyInputTrekRequest(
            Vector3d.Forward,
            TrekSpeed.Fast,
            facingDirection: facingDirection);

        TestWorld.Context.Simulate();
        navigator.Simulate();

        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(facingDirection));
    }

    [Fact]
    public void ApplyGuidedTrekRequest_ShouldRejectAQueryWithADifferentAgentProfile()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavigationAgentProfile ownerProfile = navigator.NavigationProfile;
        var mismatchedProfile = new NavigationAgentProfile(
            ownerProfile.Shape,
            ownerProfile.MaxStepUp + Fixed64.One,
            ownerProfile.MaxDropDown,
            ownerProfile.AllowedMedia,
            ownerProfile.Capabilities);
        PathQuery query = CreateSurfaceQuery(
            navigator.FootPosition,
            Vector3d.Right,
            mismatchedProfile);

        Action apply = () => navigator.ApplyGuidedTrekRequest(query);

        apply.Should().Throw<ArgumentException>()
            .WithParameterName("query");
    }

    [Theory]
    [InlineData("start")]
    [InlineData("volume")]
    public void ApplyGuidedTrekRequest_ShouldRejectInvalidFlowFieldShape(string mismatch)
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        PathQuery valid = CreateSurfaceQuery(
            navigator.FootPosition,
            Vector3d.Right,
            navigator.NavigationProfile,
            algorithm: PathAlgorithm.FlowField);
        PathQuery query = mismatch switch
        {
            "start" => valid.WithStartState(
                Vector3d.Left,
                valid.Traversal.StartMedium),
            "volume" => new PathQuery(
                valid.Start,
                valid.End,
                valid.Agent,
                valid.AreaPolicy,
                new TraversalIntent(TraversalMedium.Gas, TraversalMedia.Gas),
                valid.Algorithm,
                valid.Budget,
                allowTransitions: false,
                valid.FlowField),
            _ => throw new InvalidOperationException()
        };

        Action apply = () => navigator.ApplyGuidedTrekRequest(query);

        apply.Should().Throw<ArgumentException>()
            .WithParameterName("query");
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.CurrentQuery.Should().BeNull();
        steering.ShouldMove.Should().BeFalse();
    }

    [Fact]
    public void ApplyGuidedTrekRequest_ShouldStoreTheExactSurfaceAStarQuery()
    {
        var navigator = CreateNavigator(new Vector3d(2, 3, 4));
        PathQuery query = CreateSurfaceQuery(
            navigator.FootPosition,
            new Vector3d(7, 1, 2),
            navigator.NavigationProfile);

        navigator.ApplyGuidedTrekRequest(
            query,
            speed: TrekSpeed.Moderate,
            isRequestingControlledDescent: true,
            groupId: 8);

        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        navigator.IsGuided.Should().BeTrue();
        steering.CurrentQuery.Should().Be(query);
        steering.MovementGroupID.Should().Be(8);
        navigator.FrameRequest.Speed.Should().Be(TrekSpeed.Moderate);
        navigator.FrameRequest.IsRequestingControlledDescent.Should().BeTrue();
    }

    [Fact]
    public void ApplyGuidedTrekRequest_ShouldStoreTheExactSurfaceFlowFieldQuery()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        PathQuery query = CreateSurfaceQuery(
            navigator.FootPosition,
            Vector3d.Right,
            navigator.NavigationProfile,
            algorithm: PathAlgorithm.FlowField);

        navigator.ApplyGuidedTrekRequest(query, groupId: 12);

        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.CurrentQuery.Should().Be(query);
        steering.MovementGroupID.Should().Be(12);
    }

    private static TestNavigator CreateGuidedSurfaceActor(Vector3d start)
    {
        NavigationAgentProfile defaults = PathTestFactory.DefaultNavigationProfile;
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            defaults.MaxStepUp,
            defaults.MaxDropDown,
            TraversalMedia.Solid,
            defaults.Capabilities);
        TestNavigator navigator = CreateNavigator(start, profile: profile);
        navigator.ConstrainTestMotionToSurface(start.Y);
        navigator.SetGroundContact(start.Y, Vector3d.Up, updateMotorState: true);
        return navigator;
    }

    [Fact]
    public void Simulate_ShouldContinueGuidedZeroRadiusMovementAfterTheInitialFrame()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        TestNavigator navigator = CreateGuidedSurfaceActor(start);
        navigator.ApplyGuidedTrekRequest(
            CreateSurfaceQuery(start, end, navigator.NavigationProfile, mapId: "navigator-graph"),
            speed: TrekSpeed.Slow,
            isHoldingJump: true);

        TestWorld.Context.Simulate();
        navigator.Simulate();
        navigator.FrameRequest.Direction.Should().Be(Vector3d.Right);
        Assert.True(navigator.FrameRequest.IsHoldingJump);
        Assert.False(navigator.Motor!.HasPendingLaunch);
        navigator.ResolveAcceptedFramePosition(navigator.RequestedFramePosition);
        navigator.LateSimulate();
        Assert.False(navigator.FrameRequest.IsHoldingJump);
        Vector3d firstPosition = navigator.Position;
        navigator.Speed.Should().BeGreaterThan(Fixed64.Zero);

        TestWorld.Context.Simulate();
        navigator.Simulate();
        navigator.FrameRequest.Direction.Should().Be(Vector3d.Right);
        navigator.ResolveAcceptedFramePosition(navigator.RequestedFramePosition);
        navigator.LateSimulate();

        navigator.Position.X.Should().BeGreaterThan(firstPosition.X);
        navigator.Reset();
    }

    [Fact]
    public void ApplyGuidedTrekRequest_ShouldPreserveExistingPositionalActionOrdering()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        PathQuery query = CreateSurfaceQuery(
            navigator.FootPosition,
            Vector3d.Right,
            navigator.NavigationProfile);

        navigator.ApplyGuidedTrekRequest(
            query,
            TrekSpeed.Moderate,
            true,
            true,
            true,
            true,
            false,
            8);

        navigator.FrameRequest.IsRequestingFlight.Should().BeTrue();
        navigator.FrameRequest.IsRequestingSwim.Should().BeTrue();
        navigator.FrameRequest.IsRequestingClimb.Should().BeTrue();
        navigator.FrameRequest.IsRequestingJump.Should().BeTrue();
        navigator.FrameRequest.IsHoldingJump.Should().BeFalse();
        navigator.FrameRequest.CanAffordJump.Should().BeFalse();
        navigator.FrameRequest.IsRequestingControlledDescent.Should().BeFalse();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void Simulate_ShouldHoldAndCompleteTheExactAuthoredTransition(PathAlgorithm algorithm, bool scheduled)
    {
        (Vector3d start, Vector3d end, _) = PublishTransitionGraph();
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d startRoot = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var navigator = CreateNavigator(startRoot, profile: profile);
        if (scheduled) navigator.Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            algorithm,
            new NavigationWorkBudget(
                8192,
                32,
                128,
                1024,
                1024,
                1024,
                1024,
                0,
                0,
                1024,
                32),
            allowTransitions: true);
        navigator.ApplyGuidedTrekRequest(query, speed: TrekSpeed.Moderate);

        AwaitScheduled();
        navigator.Simulate();

        navigator.PendingTransition.Should().NotBeNull();
        NavigationTransitionInstruction pending = navigator.PendingTransition!.Value;
        pending.IdentityKind.Should().Be(NavigationTransitionIdentityKind.Definition);
        pending.Id.Should().Be("climb-out");
        pending.SourceMedium.Should().Be(TraversalMedium.Solid);
        pending.DestinationMedium.Should().Be(TraversalMedium.Gas);
        pending.LocomotionHints.Should().Be(
            TraversalTransitionLocomotionHints.RequestClimb
            | TraversalTransitionLocomotionHints.PreserveClimbAfterCompletion);
        navigator.FrameRequest.Direction.Should().Be(Vector3d.Zero);
        navigator.FrameRequest.IsRequestingClimb.Should().BeTrue();

        int plannedTransitionInvalidations = 0;
        navigator.Steering!.Events.OnInvalidPath += () => plannedTransitionInvalidations++;
        navigator.SetAirborne();
        if (scheduled)
        {
            navigator.PendingTransition.Should().Be(pending);
            navigator.Steering.ShouldMove.Should().BeTrue();
            navigator.Steering.HasNavigationGuidance.Should().BeTrue();
            plannedTransitionInvalidations.Should().Be(0, "the host-reported medium belongs to the held exact action");
        }

        navigator.CompletePendingTransition(default)
            .Should().Be(NavigationGuideStatus.Stale);
        navigator.PendingTransition.Should().Be(pending);

        navigator.CompletePendingTransition(pending).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.ResolveAcceptedFramePosition(pending.DestinationPosition + Vector3d.Up * profile.Shape.RootToFootOffsetY);
        navigator.LateSimulate();
        navigator.CompletePendingTransition(pending)
            .Should().Be(NavigationGuideStatus.Success);
        navigator.PendingTransition.Should().BeNull();
        navigator.FrameRequest.IsRequestingClimb.Should().BeTrue(
            "the authored preserve hint survives exact completion");
        TestRequire.NotNull(navigator.Steering).CurrentQuery!.Value
            .Traversal.StartMedium.Should().Be(TraversalMedium.Gas);

        plannedTransitionInvalidations.Should().Be(0);
        navigator.Steering!.StopMove();
        navigator.SetTestPosition(startRoot);
        navigator.SetGroundContact(start.Y, Vector3d.Up, updateMotorState: true);
        TestWorld.Context.Simulate();

        navigator.ApplyGuidedTrekRequest(query, speed: TrekSpeed.Moderate);
        navigator.SelectGuidedSpeed = (_, _) => throw new InvalidOperationException("An action is not a travel leg.");
        AwaitScheduled();
        navigator.Turning!.Settings = TurnSettings.Immediate;
        navigator.Turning.RetargetTurnDirection(navigator.Forward, Vector3d.Right);
        navigator.Simulate();
        navigator.PendingTransition.Should().NotBeNull();
        var held = navigator.PendingTransition;
        navigator.AcceptPosition(startRoot);
        Assert.True(NavTurning.IsAligned(navigator.Forward, Vector3d.Right));
        Assert.Equal(held, navigator.PendingTransition);
        TestWorld.Context.LateSimulate();
        TestWorld.Context.Simulate();
        navigator.Simulate();
        navigator.AbortFrameMotion();
        navigator.Steering!.ConfigurePathRechecks(7, 3);
        navigator.Steering.PathRecheckPhase.Should().Be(3);
        navigator.PendingTransition.Should().Be(held);

        navigator.ApplyInputTrekRequest(Vector3d.Forward, TrekSpeed.Moderate);

        navigator.PendingTransition.Should().BeNull();
        TestRequire.NotNull(navigator.Steering).CurrentQuery.Should().BeNull();

        void AwaitScheduled()
        {
            if (!scheduled) return;
            Assert.False(navigator.Motor!.TraversalInProgress);
            for (int frame = 0; frame < 256; frame++)
            {
                TestWorld.Context.Simulate();
                navigator.Steering!.Simulate(navigator, out NavigationTransitionInstruction? instruction);
                if (instruction.HasValue) return;
            }
            throw new InvalidOperationException("Scheduled action acquisition did not become ready.");
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void CompletedTransitionOffPhase_ShouldUseTheRealignedDirectCheckSlot(
        PathAlgorithm algorithm)
    {
        (Vector3d start, Vector3d target, Vector3d sourceAction) =
            PublishTransitionGraph(
                sourceActionOffset: Fixed64.Quarter,
                includeGasContinuation: true);
        NavigationAgentProfile profile = new(
            new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
            maxStepUp: Fixed64.Zero,
            maxDropDown: Fixed64.Zero,
            allowedMedia: TraversalMedia.Solid | TraversalMedia.Gas,
            capabilities: TraversalCapability.Fly);
        var navigator = CreateNavigator(start, profile: profile);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(target, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            algorithm,
            new NavigationWorkBudget(
                8192,
                32,
                128,
                1024,
                1024,
                1024,
                1024,
                0,
                1024,
                1024,
                32),
            allowTransitions: true);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(3, 0);
        navigator.ApplyGuidedTrekRequest(query);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.HasNavigationGuidance.Should().BeTrue();

        TestWorld.Context.Simulate();
        TestWorld.Context.Simulate();
        TestWorld.Context.FrameCount.Should().Be(3);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.HasLineOfSightPath.Should().BeFalse();
        steering.HasNavigationGuidance.Should().BeTrue();
        navigator.SetTestPosition(sourceAction);
        navigator.Simulate();
        NavigationTransitionInstruction pending = navigator.PendingTransition!.Value;

        navigator.ResolveAcceptedFramePosition(pending.DestinationPosition);
        navigator.SetAirborne();
        navigator.LateSimulate();
        TestWorld.Context.Simulate();
        navigator.CompletePendingTransition(pending)
            .Should().Be(NavigationGuideStatus.Success);
        steering.CurrentQuery!.Value.Traversal.StartMedium
            .Should().Be(TraversalMedium.Gas);
        steering.HasLineOfSightPath.Should().BeFalse("the realigned phase is frame 6");
        steering.HasNavigationGuidance.Should().BeTrue("completion retains the active guide");
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.HasLineOfSightPath.Should().BeFalse("frame 4 is off-phase");
        steering.HasNavigationGuidance.Should().BeTrue("frame 4 must retain guidance");

        TestWorld.Context.Simulate();
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.HasLineOfSightPath.Should().BeFalse();
        steering.HasNavigationGuidance.Should().BeTrue();

        TestWorld.Context.Simulate();
        TestWorld.Context.FrameCount.Should().Be(6);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.HasLineOfSightPath.Should().BeTrue();
        steering.HasNavigationGuidance.Should().BeFalse();
        navigator.Reset();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void Simulate_ShouldKeepAHeldTransitionWhileGraphLeaseCapacityIsTemporarilyExhausted(
        PathAlgorithm algorithm)
    {
        (Vector3d start, Vector3d end, _) = PublishTransitionGraph();
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            algorithm,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true);
        navigator.ApplyGuidedTrekRequest(query);
        navigator.Simulate();
        NavigationTransitionInstruction pending = navigator.PendingTransition!.Value;
        navigator.LateSimulate();
        int leaseLimit = TrailblazerWorldContextSettings.Default.MaxConcurrentSnapshotLeases;
        var pressure = new NavigationWorldGraphLease[leaseLimit];
        try
        {
            for (int i = 0; i < pressure.Length; i++)
            {
                pressure[i] = TestWorld.Context.Pathing.TryAcquireNavigationGraph()!;
                pressure[i].Should().NotBeNull();
            }

            navigator.Simulate();

            navigator.PendingTransition.Should().Be(pending);
            navigator.FrameRequest.Direction.Should().Be(Vector3d.Zero);
            navigator.CompletePendingTransition(pending).Should().Be(algorithm == PathAlgorithm.AStar
                ? NavigationGuideStatus.CapacityExceeded : NavigationGuideStatus.InvalidEnd);
            navigator.ResolveAcceptedFramePosition(pending.DestinationPosition + Vector3d.Up * profile.Shape.RootToFootOffsetY);
            navigator.SetAirborne();
            navigator.LateSimulate();
            navigator.CompletePendingTransition(pending)
                .Should().Be(algorithm == PathAlgorithm.AStar
                    ? NavigationGuideStatus.CapacityExceeded
                    : NavigationGuideStatus.Success);
            navigator.PendingTransition.HasValue.Should().Be(algorithm == PathAlgorithm.AStar);
        }
        finally
        {
            for (int i = 0; i < pressure.Length; i++)
                pressure[i]?.Dispose();
        }

        if (algorithm == PathAlgorithm.AStar)
            navigator.CompletePendingTransition(pending).Should().Be(NavigationGuideStatus.Success);
        navigator.PendingTransition.Should().BeNull();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ClimbCallbackCannotCertifyAnUncommittedExitMedium(PathAlgorithm algorithm)
    {
        (Vector3d start, Vector3d end, _) = PublishTransitionGraph();
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            algorithm,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true);
        navigator.ApplyGuidedTrekRequest(query);
        var motor = navigator.Motor!;
        motor.Handler.Climb!.ClimbResolver = new NavigatorClimbResolver();
        motor.Events.OnStartClimb = _ => navigator.SetAirborne();
        navigator.Simulate();
        var action = navigator.PendingTransition!.Value;
        navigator.ResolveAcceptedFramePosition(action.DestinationPosition + Vector3d.Up * profile.Shape.RootToFootOffsetY);
        navigator.SetGroundContact(action.DestinationPosition.Y, Vector3d.Up);
        navigator.LateSimulate();
        motor.CurrentState.Medium.Should().Be(TraversalMedium.Solid);
        navigator.LastCommittedCell!.Value.Medium.Should().Be(TraversalMedium.Solid);
        navigator.SyncCurrentTrekConditionToMotor();
        motor.CurrentState.Medium.Should().Be(TraversalMedium.Gas);
        navigator.CompletePendingTransition(action).Should().Be(NavigationGuideStatus.InvalidEnd);
        navigator.PendingTransition.Should().Be(action);
        navigator.Reset();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void Simulate_ShouldCancelAHeldTransitionAfterItsGraphDependencyBecomesStale(PathAlgorithm algorithm)
    {
        (Vector3d start, Vector3d end, _) = PublishTransitionGraph();
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            algorithm,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true);
        navigator.ApplyGuidedTrekRequest(query);
        TestRequire.NotNull(navigator.Steering).ConfigurePathRechecks(16, 15);
        navigator.Simulate();
        NavigationTransitionInstruction pending = navigator.PendingTransition!.Value;
        navigator.LateSimulate();
        var overlay = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(new NavigationOverlayTransaction(new[]
            {
                new NavigationMapOverlayDelta(
                    "navigator-transition",
                    cells: new[]
                    {
                        NavigationCellOverlayOperation.Suppress(new VoxelIndex(4, 4, 4))
                    })
            })),
            operationSequence: 3,
            effectiveFrame: TestWorld.Context.FrameCount + 1);

        TestWorld.Context.Pathing.Admit(overlay).Should().BeTrue();
        GuidedPathTestScene.AdvanceUntilApplied(TestWorld.Context, overlay.Receipt);
        navigator.CompletePendingTransition(pending).Should().Be(NavigationGuideStatus.Stale);
        navigator.Simulate();

        navigator.PendingTransition.Should().BeNull();
        navigator.IsGuided.Should().BeFalse();
        navigator.FrameRequest.IsRequestingClimb.Should().BeFalse();
        navigator.CompletePendingTransition(pending).Should().Be(NavigationGuideStatus.Stale);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetHeading_ShouldReachTheExactAuthoredSourceActionBeforeHoldingAStarTransition(
        bool includeOrdinaryApproachEdge)
    {
        (Vector3d start, Vector3d end, Vector3d sourceAction) = PublishTransitionGraph(
            includeOrdinaryApproachEdge,
            sourceActionOffset: Fixed64.FromFraction(1, 4));
        NavigationAgentProfile profile = new(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            maxStepUp: Fixed64.Zero,
            maxDropDown: Fixed64.Zero,
            allowedMedia: TraversalMedia.Solid | TraversalMedia.Gas,
            capabilities: TraversalCapability.None);
        Vector3d rootOffset = Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var navigator = CreateNavigator(start + rootOffset, profile: profile);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true);
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);
        steering.WaypointTolerance = Fixed64.One;

        Vector3d firstHeading = steering.Simulate(
            navigator,
            out NavigationTransitionInstruction? pending);
        firstHeading.Should().Be(Vector3d.Right);
        pending.Should().BeNull();

        if (includeOrdinaryApproachEdge)
        {
            Vector3d sourceFoot = sourceAction - Vector3d.Right * Fixed64.FromFraction(1, 4);
            navigator.SetTestPosition(sourceFoot + rootOffset);
            steering.Simulate(navigator, out pending).Should().Be(Vector3d.Right);
            pending.Should().BeNull();
        }

        navigator.SetTestPosition(sourceAction + rootOffset);
        steering.Simulate(navigator, out pending).Should().Be(Vector3d.Zero);
        pending.Should().NotBeNull();
        pending!.Value.SourcePosition.Should().Be(sourceAction);

        steering.Simulate(navigator, out NavigationTransitionInstruction? repeatedPending)
            .Should().Be(Vector3d.Zero);
        repeatedPending.Should().Be(pending);

        // Reading the installed session cannot hide the handoff from its controller.
        navigator.PendingTransition.Should().Be(pending);
        navigator.SetTestPosition(sourceAction + rootOffset - Vector3d.Right * Fixed64.Quarter);
        // Once handed off, displacement belongs to the host action. Do not steer back to its source.
        steering.Simulate(navigator, out NavigationTransitionInstruction? displacedPending)
            .Should().Be(Vector3d.Zero);
        displacedPending.Should().Be(pending);
        navigator.Reset();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectSteeringCancellation_ShouldClearTheNavigatorPendingAction(bool arrive)
    {
        (Vector3d start, Vector3d end, _) = PublishTransitionGraph();
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true);
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);
        navigator.Simulate();
        NavigationTransitionInstruction pending = navigator.PendingTransition!.Value;

        if (arrive)
            steering.Arrive();
        else
            steering.StopMove();

        navigator.PendingTransition.Should().BeNull();
        navigator.FrameRequest.IsRequestingClimb.Should().BeFalse();
        navigator.CompletePendingTransition(pending).Should().Be(NavigationGuideStatus.Stale);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaleSteeringCancellation_ShouldNotClearAReinitializedNavigatorPendingAction(bool arrive)
    {
        (Vector3d start, Vector3d end, _) = PublishTransitionGraph();
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d rootPosition = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var navigator = CreateNavigator(rootPosition, profile: profile);
        NavSteering staleSteering = TestRequire.NotNull(navigator.Steering);

        navigator.Reset();
        navigator.Setup(TestWorld.Context, rootPosition, profile);
        navigator.Initialize(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero,
            GroundState = new GroundCondition()
        });
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true);
        navigator.ApplyGuidedTrekRequest(query);
        TestRequire.NotNull(navigator.Steering).ConfigurePathRechecks(16, 15);
        navigator.Simulate();
        NavigationTransitionInstruction pending = navigator.PendingTransition!.Value;

        if (arrive)
            staleSteering.Arrive();
        else
            staleSteering.StopMove();

        navigator.PendingTransition.Should().Be(pending);
        TestRequire.NotNull(navigator.Steering).CurrentQuery.Should().Be(query);
    }

    [Theory]
    [InlineData(false, "Steering")]
    [InlineData(false, "Motor")]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, "Steering")]
    [InlineData(true, "Motor")]
#endif
    public void RoundTrip_ShouldRejectMalformedLateNestedStateWithoutMutatingActiveShell(
        bool useMemoryPack,
        string malformedBranch)
    {
        (Vector3d start, Vector3d end, _) = PublishTransitionGraph();
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var target = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        target.LateSimulate();
        NavigationCommittedCellState shellCommittedCell = target.LastCommittedCell!.Value;
        int committedCellChanges = 0;
        target.CommittedCellChanged += _ => committedCellChanges++;
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-transition"),
            new NavigationEndpoint(end, "navigator-transition"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Gas),
            PathAlgorithm.AStar,
            new NavigationWorkBudget(8192, 32, 128, 1024, 1024, 1024, 1024, 0, 0, 1024, 32),
            allowTransitions: true);
        target.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(target.Steering);
        steering.ConfigurePathRechecks(7, 3);
        target.Simulate();
        NavigationTransitionInstruction pending = target.PendingTransition!.Value;
        NavMotor motor = TestRequire.NotNull(target.Motor);
        steering.HasNavigationGuidance.Should().BeTrue();

        var source = CreateNavigator(new Vector3d(2, 2, 2), profile: profile);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = malformedBranch == "Steering"
            ? SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                -Fixed64.One,
                "Steering",
                "WaypointTolerance")
            : SerializationUtility.SetPayloadValue(
                payload,
                useMemoryPack,
                -Fixed64.One,
                "Motor",
                "Handler",
                "Move",
                "MaxFastSpeed");
        Vector3d shellPosition = target.Position;
        Fixed64 shellWaypointTolerance = steering.WaypointTolerance;
        TrekSpeeds shellSpeeds = motor.Handler.Move.Speeds;

        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        target.Position.Should().Be(shellPosition);
        target.Steering.Should().BeSameAs(steering);
        target.Motor.Should().BeSameAs(motor);
        steering.CurrentQuery.Should().Be(query);
        steering.HasNavigationGuidance.Should().BeTrue();
        steering.PathRecheckCooldownFrames.Should().Be(7);
        steering.PathRecheckPhase.Should().Be(3);
        steering.WaypointTolerance.Should().Be(shellWaypointTolerance);
        motor.Handler.Move.Speeds.Should().Be(shellSpeeds);
        target.PendingTransition.Should().Be(pending);
        target.LastCommittedCell.Should().Be(shellCommittedCell);
        committedCellChanges.Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldRepathAStaleLeaseByChangingOnlyTheQueryStart()
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d startRoot = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var navigator = CreateNavigator(startRoot);
        PathQuery query = CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);

        Vector3d firstHeading = steering.Simulate(navigator, out _);
        steering.ShouldMove.Should().BeTrue();
        firstHeading.Should().NotBe(Vector3d.Zero);

        Vector3d middleRoot = middle + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        navigator.SetTestPosition(middleRoot);
        PublishGraphLine(bakeVersion: 2, publicationSequence: 3);
        steering.CurrentQuery.Should().Be(query);

        PathQuery expected = new(
            new NavigationEndpoint(
                middle,
                query.Start.MapId,
                query.Start.Resolution,
                query.Start.MaxResolutionDistance),
            query.End,
            query.Agent,
            query.AreaPolicy,
            query.Traversal,
            query.Algorithm,
            query.Budget,
            query.AllowTransitions,
            query.FlowField);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.CurrentQuery.Should().Be(expected);
    }

    [Fact]
    public void GetHeading_ShouldArriveAndReleaseIntentAtTheFinalGraphWaypoint()
    {
        (Vector3d start, _, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(start, start, profile, mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        steering.ShouldMove.Should().BeFalse();
        steering.IsAtDestination.Should().BeTrue();
        steering.CurrentQuery.Should().BeNull();
    }

    [Fact]
    public void GetHeading_ShouldAdvanceAcrossGraphWaypointsBeforeArrivingAndReleasingTheLease()
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            maxStepUp: Fixed64.Zero,
            maxDropDown: Fixed64.Zero,
            allowedMedia: TraversalMedia.Solid,
            capabilities: TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        navigator.ApplyGuidedTrekRequest(
            CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph"));
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationAStarPayloadCache cache = TestWorld.Context.Pathing.NavigationAStarAdmissionGate.PayloadCache;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.HasNavigationGuidance.Should().BeTrue();
        cache.ActiveLeaseCount.Should().Be(1);

        navigator.SetTestPosition(middle);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.HasNavigationGuidance.Should().BeTrue();
        cache.ActiveLeaseCount.Should().Be(1);

        navigator.SetTestPosition(end);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        steering.HasNavigationGuidance.Should().BeFalse();
        steering.ShouldMove.Should().BeFalse();
        steering.IsAtDestination.Should().BeTrue();
        steering.CurrentQuery.Should().BeNull();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetHeading_ShouldAdvanceAnIntermediateWaypointOnlyInsideToleranceBeforeItIsPassed(
        bool enterTolerance)
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            maxStepUp: Fixed64.Zero,
            maxDropDown: Fixed64.Zero,
            allowedMedia: TraversalMedia.Solid,
            capabilities: TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.WaypointTolerance = Fixed64.Half;
        navigator.ApplyGuidedTrekRequest(
            CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph"));

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        Fixed64 approachDistance = enterTolerance
            ? Fixed64.Quarter
            : Fixed64.FromFraction(3, 4);
        navigator.SetTestPosition(middle - Vector3d.Right * approachDistance);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);

        navigator.SetTestPosition(middle + Vector3d.Right * Fixed64.Quarter);
        steering.Simulate(navigator, out _).Should().Be(
            enterTolerance ? Vector3d.Right : Vector3d.Left,
            "only entering waypoint tolerance advances toward the following graph step");
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void GetHeading_ClearGraphRay_ShouldSteerDirectlyWithoutAcquiringGuidance(
        PathAlgorithm algorithm)
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid,
            TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        PathQuery query = WithRayBudget(CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm,
            mapId: "navigator-graph"));
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);

        steering.HasLineOfSightPath.Should().BeTrue();
        steering.HasNavigationGuidance.Should().BeFalse();
        TestWorld.Context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount
            .Should().Be(0);
        TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache.ActiveLeaseCount
            .Should().Be(0);

        navigator.SetTestPosition(end - Vector3d.Right * Fixed64.MinIncrement);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.IsAtDestination.Should().BeFalse();
        navigator.SetTestPosition(end);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        steering.IsAtDestination.Should().BeTrue();
    }

    [Fact]
    public void GetHeading_WeightedDirectRay_ShouldRetainGuideUntilLaterClearCooldownRay()
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(
            bakeVersion: 1,
            middleEnterCost: Fixed64.One);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid,
            TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        PathQuery query = WithRayBudget(CreateSurfaceQuery(
            start,
            end,
            profile,
            mapId: "navigator-graph"));
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(0);
        NavigationAStarPayloadCache cache =
            TestWorld.Context.Pathing.NavigationAStarAdmissionGate.PayloadCache;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);

        steering.HasLineOfSightPath.Should().BeFalse();
        steering.HasNavigationGuidance.Should().BeTrue();
        cache.ActiveLeaseCount.Should().Be(1);

        navigator.SetTestPosition(middle);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);

        steering.HasLineOfSightPath.Should().BeTrue();
        steering.HasNavigationGuidance.Should().BeFalse();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GetHeading_StaleDirectRay_ShouldRetryWithoutHeadingOrGuidance()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        PathQuery source = WithRayBudget(CreateSurfaceQuery(
            start,
            end,
            profile,
            mapId: "navigator-graph"));
        var query = new PathQuery(
            source.Start,
            source.End,
            source.Agent,
            new NavigationAreaPolicyKey("navigator-test", revision: 2),
            source.Traversal,
            source.Algorithm,
            source.Budget,
            source.AllowTransitions,
            source.FlowField);
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        steering.CurrentQuery.Should().Be(query);
        steering.ShouldMove.Should().BeTrue();
        steering.IsAtDestination.Should().BeFalse();
        steering.HasNavigationGuidance.Should().BeFalse();
        TestWorld.Context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount
            .Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldSampleGraphFlowFromCurrentFootAndReleaseAtDestination()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            maxStepUp: Fixed64.Zero,
            maxDropDown: Fixed64.Zero,
            allowedMedia: TraversalMedia.Solid,
            capabilities: TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationFlowFieldPayloadCache cache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        int arriveCount = 0;
        steering.Events.OnArrive += () => arriveCount++;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.CurrentQuery.Should().Be(query);
        steering.HasNavigationGuidance.Should().BeTrue();
        cache.ActiveLeaseCount.Should().Be(1);

        navigator.SetTestPosition(end - Vector3d.Right * Fixed64.MinIncrement);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.IsAtDestination.Should().BeFalse();
        steering.HasNavigationGuidance.Should().BeTrue();

        navigator.SetTestPosition(end);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        steering.ShouldMove.Should().BeFalse();
        steering.IsAtDestination.Should().BeTrue();
        steering.CurrentQuery.Should().BeNull();
        steering.HasNavigationGuidance.Should().BeFalse();
        cache.ActiveLeaseCount.Should().Be(0);
        arriveCount.Should().Be(1);

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        arriveCount.Should().Be(1);
    }

    [Fact]
    public void GetHeading_ShouldRetryFlowSamplingAfterGraphSnapshotCapacityReturns()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query, groupId: 61);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationFlowFieldPayloadCache cache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;

        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        cache.ActiveLeaseCount.Should().Be(1);

        int leaseLimit = TrailblazerWorldContextSettings.Default.MaxConcurrentSnapshotLeases;
        var pressure = new NavigationWorldGraphLease[leaseLimit];
        try
        {
            for (int i = 0; i < pressure.Length; i++)
            {
                pressure[i] = TestWorld.Context.Pathing.TryAcquireNavigationGraph()!;
                pressure[i].Should().NotBeNull();
            }

            steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

            steering.CurrentQuery.Should().Be(query);
            steering.MovementGroupID.Should().Be(61);
            steering.ShouldMove.Should().BeTrue();
            steering.IsAtDestination.Should().BeFalse();
            steering.HasNavigationGuidance.Should().BeFalse();
            cache.ActiveLeaseCount.Should().Be(0);
        }
        finally
        {
            for (int i = 0; i < pressure.Length; i++)
                pressure[i]?.Dispose();
        }

        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.CurrentQuery.Should().Be(query);
        steering.HasNavigationGuidance.Should().BeTrue();
        cache.ActiveLeaseCount.Should().Be(1);

        steering.StopMove();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldRetryAStarSamplingAfterGraphSnapshotCapacityReturns()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.AStar,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);

        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.HasNavigationGuidance.Should().BeTrue();

        int leaseLimit = TrailblazerWorldContextSettings.Default.MaxConcurrentSnapshotLeases;
        var pressure = new NavigationWorldGraphLease[leaseLimit];
        try
        {
            for (int i = 0; i < pressure.Length; i++)
            {
                pressure[i] = TestWorld.Context.Pathing.TryAcquireNavigationGraph()!;
                pressure[i].Should().NotBeNull();
            }

            steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

            steering.CurrentQuery.Should().Be(query);
            steering.ShouldMove.Should().BeTrue();
            steering.IsAtDestination.Should().BeFalse();
            steering.HasNavigationGuidance.Should().BeFalse();
        }
        finally
        {
            for (int i = 0; i < pressure.Length; i++)
                pressure[i]?.Dispose();
        }

        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.CurrentQuery.Should().Be(query);
        steering.HasNavigationGuidance.Should().BeTrue();
    }

    [Fact]
    public void GetHeading_ShouldArriveOnZeroFlowSampleBeforeNearbySteeringCanMoveIt()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid,
            TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        navigator.ApplyGuidedTrekRequest(CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph"));
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        navigator.SetTestPosition(end, syncLastPosition: false);
        navigator.LateSimulate();
        navigator.SetTestMotion(Vector3d.Right);
        var neighbor = new MockSteerAgent(end + Vector3d.Right * Fixed64.Quarter)
        {
            Velocity = Vector3d.Right,
            Speed = Fixed64.One,
            Size = Fixed64.One
        };
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? foundGrid)
            .Should().BeTrue();
        VoxelGrid grid = TestRequire.NotNull(foundGrid);
        grid.TryAddVoxelOccupant(neighbor).Should().BeTrue();
        steering.ComputeCombinedSteering(
                navigator.Position,
                navigator.Velocity,
                navigator.Speed,
                navigator.Radius,
                navigator.GlobalId)
            .Should().NotBe(Vector3d.Zero, "the nearby moving occupant exercises the overwrite regression");
        int arriveCount = 0;
        steering.Events.OnArrive += () => arriveCount++;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        arriveCount.Should().Be(1);
        steering.IsAtDestination.Should().BeTrue();
        steering.ShouldMove.Should().BeFalse();
        steering.CurrentQuery.Should().BeNull();
        TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache.ActiveLeaseCount
            .Should().Be(0);

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        arriveCount.Should().Be(1);
        grid.TryRemoveVoxelOccupant(neighbor).Should().BeTrue();
    }

    [Fact]
    public void ApplyInputTrekRequest_ShouldCancelAndReleaseActiveGraphFlowGuidance()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid,
            TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        navigator.ApplyGuidedTrekRequest(CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph"));
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationFlowFieldPayloadCache cache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        cache.ActiveLeaseCount.Should().Be(1);
        navigator.IsActive.Should().BeTrue();

        navigator.ApplyInputTrekRequest(direction: Vector3d.Forward, speed: TrekSpeed.Moderate);

        navigator.FrameRequest.Speed.Should().Be(TrekSpeed.Moderate);
        navigator.IsGuided.Should().BeFalse();
        steering.ShouldMove.Should().BeFalse();
        steering.HasNavigationGuidance.Should().BeFalse();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldKeepFlowLeaseAndIntentWhenSampleBudgetIsExceeded()
    {
        TrailblazerWorldContextSettings settings = CreateSettings(
            new GuideSampleWorkBudget(0, 0, 0, 0, 0, 0, 0));
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned(settings: settings);
        context.World.TryAddGrid(
                new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8)),
                out _)
            .Should().BeTrue();
        (Vector3d start, _, Vector3d end) = PublishGraphLine(
            bakeVersion: 1,
            context: context);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid,
            TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile, context: context);
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationFlowFieldPayloadCache cache =
            context.Pathing.NavigationFlowAdmissionGate.PayloadCache;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        NavigationFlowFieldLease lease = TestRequire.NotNull(
            ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease"));

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease")
            .Should().Be(lease);
        steering.CurrentQuery.Should().Be(query);
        steering.ShouldMove.Should().BeTrue();
        steering.IsAtDestination.Should().BeFalse();
        cache.ActiveLeaseCount.Should().Be(1);

        steering.StopMove();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldRetryFlowAcquisitionAfterCapacityBecomesAvailable()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query, groupId: 41);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationFlowAdmissionGate gate = TestWorld.Context.Pathing.NavigationFlowAdmissionGate;
        gate.Begin(query, out NavigationFlowBatchWork blockingWork)
            .Should().Be(NavigationFlowQueryStatus.Pending);

        using (blockingWork)
        {
            steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
            steering.CurrentQuery.Should().Be(query);
            steering.MovementGroupID.Should().Be(41);
            steering.ShouldMove.Should().BeTrue();
            gate.PayloadCache.ActiveLeaseCount.Should().Be(0);
        }

        Vector3d firstHeading = steering.Simulate(navigator, out _);
        firstHeading.Should().NotBe(Vector3d.Zero, "the initial Flow lease must be sampleable before invalidation");
        steering.CurrentQuery.Should().Be(query);
        steering.MovementGroupID.Should().Be(41);
        steering.ShouldMove.Should().BeTrue();
        gate.PayloadCache.ActiveLeaseCount.Should().Be(1);
        steering.StopMove();
        gate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldReleaseAndReacquireAStaleFlowLease()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);
        NavigationFlowFieldPayloadCache cache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;

        steering.Simulate(navigator, out _);
        NavigationFlowFieldLease firstLease = TestRequire.NotNull(
            ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease"));
        firstLease.TrySampleHeading(
                start,
                TestWorld.Context.Settings.GuideSampleBudget,
                out Vector3d sampledHeading)
            .Should().Be(NavigationGuideStatus.Success);
        sampledHeading.Should().Be(Vector3d.Right);
        cache.ActiveLeaseCount.Should().Be(1);

        PublishGraphLine(bakeVersion: 2, publicationSequence: 3);
        firstLease.Status.Should().Be(NavigationGuideStatus.Stale);

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease")
            .Should().BeNull();
        steering.CurrentQuery.Should().Be(query);
        steering.ShouldMove.Should().BeTrue();
        cache.ActiveLeaseCount.Should().Be(0);

        steering.Simulate(navigator, out _);
        NavigationFlowFieldLease replacementLease = TestRequire.NotNull(
            ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease"));
        replacementLease.Should().NotBe(firstLease);
        replacementLease.Status.Should().Be(NavigationGuideStatus.Success);
        steering.CurrentQuery.Should().Be(query);
        cache.ActiveLeaseCount.Should().Be(1);
        steering.StopMove();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void GetHeading_ShouldRaiseTerminalGuideEventsExactlyOnce(PathAlgorithm algorithm)
    {
        (Vector3d start, _, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(
            start,
            new Vector3d(100, 0, 0),
            profile,
            algorithm,
            mapId: "navigator-graph");
        if (algorithm == PathAlgorithm.AStar)
        {
            TestWorld.Context.Guides.RequestGuide(query, out NavigationGuideLease? directLease)
                .Should().Be(NavigationGuideStatus.InvalidEnd);
            directLease.Should().BeNull();
        }
        else
        {
            TestWorld.Context.Guides.RequestFlowField(query, out NavigationFlowFieldLease? directLease)
                .Should().Be(NavigationGuideStatus.InvalidEnd);
            directLease.Should().BeNull();
        }
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        int invalidCount = 0;
        int arriveCount = 0;
        steering.Events.OnInvalidPath += () => invalidCount++;
        steering.Events.OnArrive += () => arriveCount++;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        invalidCount.Should().Be(1, "the first terminal guide status raises invalid-path");
        arriveCount.Should().Be(0, "an invalid path does not reach its destination");

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        invalidCount.Should().Be(1);
        arriveCount.Should().Be(0);
        steering.ShouldMove.Should().BeFalse();
        steering.IsAtDestination.Should().BeFalse();
        steering.CurrentQuery.Should().BeNull();
    }

    [Fact]
    public void ApplyGuidedTrekRequest_ShouldReleasePreviousFlowLeaseBeforeNewRequest()
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery first = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        PathQuery second = CreateSurfaceQuery(
            start,
            middle,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationFlowFieldPayloadCache cache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        navigator.ApplyGuidedTrekRequest(first);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        cache.ActiveLeaseCount.Should().Be(1);

        navigator.ApplyGuidedTrekRequest(second);

        cache.ActiveLeaseCount.Should().Be(0);
        steering.CurrentQuery.Should().Be(second);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        cache.ActiveLeaseCount.Should().Be(1);
        steering.StopMove();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GraphFlowMovementGroup_ShouldShareDestinationFieldAcrossDifferentStarts()
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var first = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        var second = CreateNavigator(
            middle + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery firstQuery = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        PathQuery secondQuery = CreateSurfaceQuery(
            middle,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        first.ApplyGuidedTrekRequest(firstQuery, groupId: 17);
        second.ApplyGuidedTrekRequest(secondQuery, groupId: 17);
        NavSteering firstSteering = TestRequire.NotNull(first.Steering);
        NavSteering secondSteering = TestRequire.NotNull(second.Steering);
        NavigationFlowFieldPayloadCache cache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;

        firstSteering.Simulate(first, out _).Should().NotBe(Vector3d.Zero);
        secondSteering.Simulate(second, out _).Should().NotBe(Vector3d.Zero);

        firstSteering.CurrentQuery!.Value.End.Should().Be(firstQuery.End);
        secondSteering.CurrentQuery!.Value.End.Should().Be(firstQuery.End);
        firstSteering.MovementGroupID.Should().Be(17);
        secondSteering.MovementGroupID.Should().Be(17);
        cache.Count.Should().Be(1);
        cache.ActiveLeaseCount.Should().Be(2);

        firstSteering.StopMove();
        secondSteering.StopMove();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldRetainFlowAndAvoidAStarWhenLocalRejoinCannotComplete()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d displacedStart = start + Vector3d.Forward * Fixed64.Quarter;
        var navigator = CreateNavigator(
            displacedStart + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery flowQuery = CreateSurfaceQuery(
            displacedStart,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(flowQuery);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        NavigationFlowFieldPayloadCache flowCache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        NavigationAStarPayloadCache aStarCache =
            TestWorld.Context.Pathing.NavigationAStarAdmissionGate.PayloadCache;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        steering.CurrentQuery.Should().Be(flowQuery);
        flowCache.ActiveLeaseCount.Should().Be(1);
        aStarCache.ActiveLeaseCount.Should().Be(0);
        NavigationFlowFieldLease flowLease = TestRequire.NotNull(
            ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease"));

        navigator.SetTestPosition(start + Vector3d.Up * profile.Shape.RootToFootOffsetY);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);

        steering.CurrentQuery.Should().Be(flowQuery);
        ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease")
            .Should().Be(flowLease);
        flowCache.ActiveLeaseCount.Should().Be(1);
        aStarCache.ActiveLeaseCount.Should().Be(0);

        steering.Arrive();

        flowCache.ActiveLeaseCount.Should().Be(0);
        aStarCache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void GetHeading_ShouldKeepLocalRecoveryAtZeroDespiteNearbySteering()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d displacedStart = start + Vector3d.Forward * Fixed64.Quarter;
        var navigator = CreateNavigator(
            displacedStart + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(
            displacedStart,
            end,
            profile,
            algorithm: PathAlgorithm.FlowField,
            mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query, groupId: 53);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        NavigationFlowFieldLease flowLease = TestRequire.NotNull(
            ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease"));

        navigator.LateSimulate();
        navigator.SetTestMotion(Vector3d.Right);
        var neighbor = new MockSteerAgent(navigator.Position + Vector3d.Right * Fixed64.Quarter)
        {
            Velocity = Vector3d.Right,
            Speed = Fixed64.One,
            Size = Fixed64.One
        };
        TestWorld.World.TryGetGrid(neighbor.Position, out VoxelGrid? foundGrid)
            .Should().BeTrue();
        VoxelGrid grid = TestRequire.NotNull(foundGrid);
        grid.TryAddVoxelOccupant(neighbor).Should().BeTrue();
        steering.ComputeCombinedSteering(
                navigator.Position,
                navigator.Velocity,
                navigator.Speed,
                navigator.Radius,
                navigator.GlobalId)
            .Should().NotBe(Vector3d.Zero, "nearby steering must be available to test suppression");
        int invalidCount = 0;
        int arriveCount = 0;
        steering.Events.OnInvalidPath += () => invalidCount++;
        steering.Events.OnArrive += () => arriveCount++;

        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);

        steering.CurrentQuery.Should().Be(query);
        steering.MovementGroupID.Should().Be(53);
        ReflectionUtility.GetPrivateField<NavigationFlowFieldLease?>(
                steering,
                "_navigationFlowFieldLease")
            .Should().Be(flowLease);
        steering.ShouldMove.Should().BeTrue();
        steering.IsAtDestination.Should().BeFalse();
        invalidCount.Should().Be(0);
        arriveCount.Should().Be(0);

        grid.TryRemoveVoxelOccupant(neighbor).Should().BeTrue();
        steering.StopMove();
    }

    [Fact]
    public void GetHeading_ShouldRetryAfterGraphGuideAcquisitionCapacityIsAvailable()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);
        NavigationAStarAdmissionGate gate = TestWorld.Context.Pathing.NavigationAStarAdmissionGate;
        gate.Begin(query, out NavigationAStarBatchWork blockingWork)
            .Should().Be(NavigationAStarQueryStatus.Pending);

        using (blockingWork)
        {
            steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
            steering.CurrentQuery.Should().Be(query);
            steering.ShouldMove.Should().BeTrue();
            steering.IsAtDestination.Should().BeFalse();
        }

        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.CurrentQuery.Should().Be(query);
        steering.ShouldMove.Should().BeTrue();
    }

    [Fact]
    public async Task GetHeading_ShouldRetryAfterGraphGuideAcquisitionBecomesStale()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph");
        navigator.ApplyGuidedTrekRequest(query);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.ConfigurePathRechecks(16, 15);
        NavigationAStarAdmissionGate gate = TestWorld.Context.Pathing.NavigationAStarAdmissionGate;
        NavigationWorldGraphStore store = TestWorld.Context.Pathing.NavigationGraphStore;
        NavigationWorldGraph current = store.Current;
        NavigationWorldGraph closed = current.WithClosedStructuralComponents(
            NavigationSurfaceComponentKeySet.Empty, closeAllStructuralComponents: true, current.GraphVersion + 1);
        object raySync = TestWorld.Context.Pathing.ImmediateRayWorkspace.SyncRoot;
        FieldInfo cacheSyncField = TestRequire.NotNull(
            typeof(NavigationAStarPayloadCache).GetField(
                "_sync",
                BindingFlags.Instance | BindingFlags.NonPublic));
        object cacheSync = TestRequire.NotNull(cacheSyncField.GetValue(gate.PayloadCache));
        Task<Vector3d> acquisition;
        NavigationCandidatePublication? publication = null;

        lock (cacheSync)
        {
            acquisition = Task.Run(() => steering.Simulate(navigator, out _));
            if (SpinWait.SpinUntil(HasAStarLease, TimeSpan.FromSeconds(5)))
                publication = store.TryPublish(closed);
        }

        Vector3d heading = await acquisition;
        publication.Should().Be(NavigationCandidatePublication.Published,
            "A* must hold its graph lease before the closure is published");
        heading.Should().Be(Vector3d.Zero);
        steering.LastAcquisitionStatus.Should().Be(NavigationGuideStatus.Stale);
        steering.CurrentQuery.Should().Be(query);
        steering.ShouldMove.Should().BeTrue();
        steering.IsAtDestination.Should().BeFalse();

        store.TryPublish(current.WithGraphVersion(closed.GraphVersion + 1))
            .Should().Be(NavigationCandidatePublication.Published);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.CurrentQuery.Should().Be(query);
        steering.ShouldMove.Should().BeTrue();

        bool HasAStarLease()
        {
            // The direct ray holds this monitor until it releases its own graph lease.
            if (!Monitor.TryEnter(raySync))
                return false;
            try
            {
                return store.ActiveLeaseCount > 0;
            }
            finally
            {
                Monitor.Exit(raySync);
            }
        }
    }

    [Fact]
    public void JsonRoundTrip_ShouldRestoreExactDurableGraphQueryWithoutReacquiringGuide()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var source = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph");
        source.ApplyGuidedTrekRequest(query);
        NavSteering sourceSteering = TestRequire.NotNull(source.Steering);
        sourceSteering.Simulate(source, out _).Should().NotBe(Vector3d.Zero);

        string json = JsonRecordSerializer.Serialize(source, writeIndented: true);
        NavigationAStarPayloadCache cache =
            TestWorld.Context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        cache.ActiveLeaseCount.Should().Be(1);
        source.Reset();
        cache.ActiveLeaseCount.Should().Be(0);
        var target = CreateNavigator(new Vector3d(-2, 0, -2), profile: profile);
        JsonRecordSerializer.Populate(target, json);
        NavSteering targetSteering = TestRequire.NotNull(target.Steering);

        target.NavigationProfile.Should().Be(profile);
        targetSteering.CurrentQuery.Should().Be(query);
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRestoreGuidanceFromPreregisteredMapAndReplayedOverlay(
        bool useMemoryPack)
    {
        TestWorld.Setup(CreateSettings(
            TrailblazerWorldContextSettings.Default.GuideSampleBudget,
            navigationAreaCount: 2));
        TrailblazerWorldContext sourceContext = TestWorld.Context;
        (Vector3d start, Vector3d end, NavigationAreaId overlayArea) =
            PublishOverlayBackedGraph(sourceContext);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d rootOffset = Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var source = CreateNavigator(start + rootOffset, profile: profile, context: sourceContext);
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            mapId: "navigator-overlay-restore");
        source.ApplyGuidedTrekRequest(query);
        NavSteering sourceSteering = TestRequire.NotNull(source.Steering);
        sourceSteering.Simulate(source, out _).Should().NotBe(Vector3d.Zero);
        sourceSteering.HasNavigationGuidance.Should().BeTrue();
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        source.Reset();

        TestWorld.Setup(CreateSettings(
            TrailblazerWorldContextSettings.Default.GuideSampleBudget,
            navigationAreaCount: 2));
        TrailblazerWorldContext restoredContext = TestWorld.Context;
        PublishOverlayBackedGraph(restoredContext);
        var target = CreateNavigator(start + rootOffset, profile: profile, context: restoredContext);
        int committedCellChanges = 0;
        target.CommittedCellChanged += _ => committedCellChanges++;
        NavigationAStarPayloadCache cache =
            restoredContext.Pathing.NavigationAStarAdmissionGate.PayloadCache;

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        NavSteering targetSteering = TestRequire.NotNull(target.Steering);
        targetSteering.HasNavigationGuidance.Should().BeFalse();
        cache.ActiveLeaseCount.Should().Be(0);
        committedCellChanges.Should().Be(0);
        target.LastCommittedCell.Should().NotBeNull();
        target.LastCommittedCell!.Value.Area.Should().Be(overlayArea);

        restoredContext.Simulate();
        target.Simulate();

        targetSteering.HasNavigationGuidance.Should().BeTrue();
        targetSteering.TargetDirection.Should().NotBe(Vector3d.Zero);
        cache.ActiveLeaseCount.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRestoreExactFlowQueryAndRebaseFromLoadedFoot(bool useMemoryPack)
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero,
            Fixed64.Zero,
            TraversalMedia.Solid,
            TraversalCapability.None);
        var budget = new NavigationWorkBudget(
            101, 102, 103, 104, 105, 6, 7, 8, 9, 10, 11);
        var query = new PathQuery(
            new NavigationEndpoint(start, "navigator-graph"),
            new NavigationEndpoint(end, "navigator-graph"),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            PathAlgorithm.FlowField,
            budget,
            allowTransitions: false,
            new FlowFieldQueryOptions(Fixed64.FromFraction(3, 2)));
        var source = CreateNavigator(start, profile: profile);
        source.ApplyGuidedTrekRequest(query, speed: TrekSpeed.Moderate, groupId: 27);
        NavSteering sourceSteering = TestRequire.NotNull(source.Steering);
        sourceSteering.Simulate(source, out _).Should().Be(Vector3d.Right);
        source.SetTestPosition(middle);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        NavigationFlowFieldPayloadCache cache =
            TestWorld.Context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        source.Reset();
        cache.ActiveLeaseCount.Should().Be(0);
        var target = CreateNavigator(new Vector3d(-2, 0, -2), profile: profile);

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        PathQuery expected = query.WithStartState(
            middle,
            query.Traversal.StartMedium);
        NavSteering targetSteering = TestRequire.NotNull(target.Steering);
        targetSteering.CurrentQuery.Should().Be(expected);
        targetSteering.ShouldMove.Should().BeTrue();
        targetSteering.MovementGroupID.Should().Be(27);
        target.FrameRequest.Speed.Should().Be(TrekSpeed.Moderate);
        cache.ActiveLeaseCount.Should().Be(0);

        targetSteering.Arrive();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRejectInvalidRestoredTargetMediaWithoutAcquiringLease(bool useMemoryPack)
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var source = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        source.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph"));
        TestRequire.NotNull(source.Steering).Simulate(source, out _).Should().NotBe(Vector3d.Zero);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        payload = SerializationUtility.SetPayloadValue(
            payload,
            useMemoryPack,
            TraversalMedia.None,
            "PathSession",
            "TargetMedia");
        source.Reset();

        NavigationAStarPayloadCache cache = TestWorld.Context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        cache.ActiveLeaseCount.Should().Be(0);
        var target = CreateNavigator(new Vector3d(-2, 0, -2), profile: profile);

        Action populate = () => SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        populate.Should().Throw<InvalidOperationException>();
        TestRequire.NotNull(target.Steering).CurrentQuery.Should().BeNull();
        cache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void Setup_ShouldHonorExplicitGlobalId()
    {
        Guid explicitId = new("11111111-2222-3333-4444-555555555555");
        var navigator = new TestNavigator(TestWorld.Context);

        navigator.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile, globalId: explicitId);

        navigator.GlobalId.Should().Be(explicitId);
    }

    [Fact]
    public void Setup_ShouldAssignDeterministicGlobalIds_AndReplayAfterReset()
    {
        var first = new TestNavigator(TestWorld.Context);
        var second = new TestNavigator(TestWorld.Context);

        first.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        second.Setup(Vector3d.Right, PathTestFactory.DefaultNavigationProfile);

        Guid firstId = first.GlobalId;
        Guid secondId = second.GlobalId;

        secondId.Should().NotBe(firstId);
        firstId.Should().NotBe(Guid.Empty);

        first.Reset();
        second.Reset();
        TestWorld.Context.Reset();

        var replayFirst = new TestNavigator(TestWorld.Context);
        var replaySecond = new TestNavigator(TestWorld.Context);

        replayFirst.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        replaySecond.Setup(Vector3d.Right, PathTestFactory.DefaultNavigationProfile);

        replayFirst.GlobalId.Should().Be(firstId);
        replaySecond.GlobalId.Should().Be(secondId);
    }

    [Fact]
    public void Setup_ShouldRejectEmptyExplicitGlobalId()
    {
        var navigator = new TestNavigator(TestWorld.Context);

        Action act = () => navigator.Setup(
            Vector3d.Zero,
            PathTestFactory.DefaultNavigationProfile,
            globalId: Guid.Empty);

        act.Should().Throw<ArgumentException>()
            .WithParameterName("globalId");
    }

    [Fact]
    public void Setup_ShouldRejectRepeatedLifecycleEntryUntilReset()
    {
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = new TestNavigator(TestWorld.Context);
        navigator.Setup(Vector3d.Zero, profile);
        Guid initialId = navigator.GlobalId;

        Action repeatedSetup = () => navigator.Setup(Vector3d.Right, profile);
        Action activateAfterSetup = () => navigator.Activate(new TrekCondition(), Vector3d.Forward, profile);

        repeatedSetup.Should().Throw<InvalidOperationException>();
        activateAfterSetup.Should().Throw<InvalidOperationException>();
        navigator.Position.Should().Be(Vector3d.Zero);
        navigator.GlobalId.Should().Be(initialId);

        navigator.Reset();
        navigator.Setup(TestWorld.Context, Vector3d.Right, profile);
        navigator.Context.Should().BeSameAs(TestWorld.Context);
        navigator.Position.Should().Be(Vector3d.Right);
    }

    [Fact]
    public void Activate_ShouldRejectRepeatedLifecycleEntryUntilReset()
    {
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = new TestNavigator(TestWorld.Context);
        navigator.Activate(new TrekCondition(), Vector3d.Zero, profile);
        NavSteering initialSteering = TestRequire.NotNull(navigator.Steering);

        Action repeatedActivation = () => navigator.Activate(new TrekCondition(), Vector3d.Right, profile);
        Action setupAfterActivation = () => navigator.Setup(Vector3d.Forward, profile);

        repeatedActivation.Should().Throw<InvalidOperationException>();
        setupAfterActivation.Should().Throw<InvalidOperationException>();
        navigator.Position.Should().Be(Vector3d.Zero);
        navigator.Steering.Should().BeSameAs(initialSteering);

        navigator.Reset();
        navigator.Activate(TestWorld.Context, new TrekCondition(), Vector3d.Right, profile);
        navigator.Context.Should().BeSameAs(TestWorld.Context);
        navigator.Position.Should().Be(Vector3d.Right);
        navigator.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Reset_ShouldRemainSafeForUnboundAndHostDisposedWorldLifecycles()
    {
        var unbound = new TestNavigator();
        unbound.Invoking(navigator => navigator.Reset()).Should().NotThrow();
        unbound.Context.Should().BeNull();

        using var world = new GridWorld();
        using TrailblazerWorldContext context = TrailblazerWorldContext.Attach(world);
        var bound = new TestNavigator(context);
        bound.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        world.Dispose();

        bound.Invoking(navigator => navigator.Reset()).Should().NotThrow();
        bound.Context.Should().BeNull();
        bound.IsActive.Should().BeFalse();

        TrailblazerWorldContext disposedContext = TrailblazerWorldContext.CreateOwned();
        var disposedContextNavigator = new TestNavigator(disposedContext);
        disposedContextNavigator.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        disposedContext.Dispose();

        disposedContextNavigator.Invoking(navigator => navigator.Reset()).Should().NotThrow();
        disposedContextNavigator.Context.Should().BeNull();
        disposedContextNavigator.IsActive.Should().BeFalse();
    }

    [Fact]
    public void ApplyInputTrekRequest_ShouldCaptureFacingDirection()
    {
        var navigator = CreateNavigator(Vector3d.Zero);

        navigator.ApplyInputTrekRequest(
            Vector3d.Backward,
            TrekSpeed.Moderate,
            facingDirection: Vector3d.Forward);

        navigator.FrameRequest.Direction.Should().Be(Vector3d.Backward);
        navigator.FrameRequest.FacingDirection.Should().Be(Vector3d.Forward);
    }

    [Fact]
    public void ApplyInputTrekRequest_ShouldUseDefaults_WhenArgumentsAreOmitted()
    {
        var navigator = CreateNavigator(Vector3d.Zero);

        navigator.ApplyInputTrekRequest();

        navigator.IsGuided.Should().BeFalse();
        navigator.FrameRequest.Direction.Should().Be(Vector3d.Zero);
        navigator.FrameRequest.Speed.Should().Be(TrekSpeed.Stationary);
        navigator.FrameRequest.IsRequestingJump.Should().BeFalse();
        navigator.FrameRequest.IsHoldingJump.Should().BeFalse();
        navigator.FrameRequest.CanAffordJump.Should().BeTrue();
        navigator.FrameRequest.IsRequestingFlight.Should().BeFalse();
        navigator.FrameRequest.IsRequestingControlledDescent.Should().BeFalse();
        navigator.FrameRequest.IsRequestingSwim.Should().BeFalse();
        navigator.FrameRequest.IsRequestingClimb.Should().BeFalse();
        navigator.FrameRequest.FacingDirection.Should().BeNull();
    }

    [Fact]
    public void ApplyInputTrekRequest_ShouldCaptureExplicitSwimIntent()
    {
        var navigator = CreateNavigator(Vector3d.Zero);

        navigator.ApplyInputTrekRequest(
            Vector3d.Forward,
            TrekSpeed.Moderate,
            isRequestingSwim: true);

        navigator.FrameRequest.IsRequestingSwim.Should().BeTrue();
    }

    [Fact]
    public void ApplyInputTrekRequest_ShouldCaptureExplicitControlledDescentIntent()
    {
        var navigator = CreateNavigator(Vector3d.Zero);

        navigator.ApplyInputTrekRequest(
            Vector3d.Forward,
            TrekSpeed.Moderate,
            isRequestingControlledDescent: true);

        navigator.FrameRequest.IsRequestingControlledDescent.Should().BeTrue();
    }

    [Fact]
    public void ApplyInputTrekRequest_ShouldPreserveExistingPositionalActionOrdering()
    {
        var navigator = CreateNavigator(Vector3d.Zero);

        navigator.ApplyInputTrekRequest(
            Vector3d.Right,
            TrekSpeed.Fast,
            Vector3d.Forward,
            true,
            true,
            true,
            true,
            false);

        navigator.FrameRequest.IsRequestingFlight.Should().BeTrue();
        navigator.FrameRequest.IsRequestingSwim.Should().BeTrue();
        navigator.FrameRequest.IsRequestingClimb.Should().BeTrue();
        navigator.FrameRequest.IsRequestingJump.Should().BeTrue();
        navigator.FrameRequest.IsHoldingJump.Should().BeFalse();
        navigator.FrameRequest.CanAffordJump.Should().BeFalse();
        navigator.FrameRequest.IsRequestingControlledDescent.Should().BeFalse();
    }

    [Fact]
    public void WorldResetInvalidatesSpatialMotionBeforePublishingPositionOrFacing()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var actor = CreateNavigator(Vector3d.Zero, context: context);
        try
        {
            context.Simulate();
            actor.Turning!.RequestTurnDirection(actor.Forward, Vector3d.Right, Fixed64.One);
            actor.ApplyInputTrekRequest(Vector3d.Forward, TrekSpeed.Fast);
            actor.Simulate();
            context.World.Reset();
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            actor.AbortFrameMotion();
            Assert.Equal(Vector3d.Zero, actor.Position);
            Assert.Equal(FixedQuaternion.Identity, actor.Rotation);
            Assert.True(actor.Turning.HasPendingTurn);
            Assert.False(actor.Motor!.TraversalInProgress);
            context.LateSimulate();
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void ZeroRateFrameAimPreservesTheActiveTurnAndWaitingOverride()
    {
        var actor = CreateNavigator(Vector3d.Zero);
        try
        {
            var turn = actor.Turning!;
            turn.Settings = TurnSettings.AngularSpeed(Fixed64.Zero);
            turn.RetargetTurnDirection(actor.Forward, Vector3d.Right, Fixed64.One);
            turn.RequestTurnDirection(actor.Forward, Vector3d.Left, Fixed64.One);

            actor.ApplyInputTrekRequest(Vector3d.Zero, TrekSpeed.Stationary, Vector3d.Backward);
            actor.Simulate();
            actor.LateSimulate();
            Assert.Equal(FixedQuaternion.Identity, actor.Rotation);
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Right), turn.TargetRotation);
            Assert.True(turn.HasPendingTurn);

            actor.ApplyInputTrekRequest(Vector3d.Zero, TrekSpeed.Stationary);
            actor.Simulate();
            actor.LateSimulate();
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Right), actor.Rotation);
            Assert.True(turn.HasPendingTurn);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void AbortingAnExplicitRetargetLeavesTheActiveTurnAndSuccessorIntact()
    {
        var actor = CreateNavigator(Vector3d.Zero);
        var turn = actor.Turning!;
        try
        {
            var right = FixedQuaternion.FromDirection(Vector3d.Right);
            turn.RetargetTurnDirection(actor.Forward, Vector3d.Right, Fixed64.One);
            turn.RequestTurnDirection(actor.Forward, Vector3d.Left, Fixed64.One);
            actor.ApplyInputTrekRequest(Vector3d.Zero, TrekSpeed.Fast, Vector3d.Backward);
            actor.Simulate();
            Assert.NotEqual(actor.Rotation, actor.ProposedRotation);
            Assert.Equal(FixedQuaternion.Identity, actor.Rotation);
            Assert.Equal(Vector3d.Forward, actor.Forward);
            Assert.Equal(right, turn.TargetRotation);
            Assert.False(turn.TargetReached);
            Assert.True(turn.HasPendingTurn);
            Assert.Throws<InvalidOperationException>(actor.Simulate);
            Assert.Throws<InvalidOperationException>(turn.AbortTurn);
            Assert.Throws<InvalidOperationException>(() => turn.LateSimulate(actor.ProposedRotation));
            actor.AbortFrameMotion();
            actor.AbortFrameMotion();
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            Assert.False(turn.IsTurnPrepared);
            Assert.False(actor.Motor!.TraversalInProgress);
            Assert.Equal(right, turn.TargetRotation);
            Assert.True(turn.HasPendingTurn);

            actor.ApplyInputTrekRequest(Vector3d.Zero, TrekSpeed.Fast);
            actor.Simulate();
            Assert.Equal(right, actor.ProposedRotation);
            Assert.Throws<ArgumentException>(() => actor.AcceptRotation(FixedQuaternion.Zero));
            Assert.True(turn.IsTurnPrepared);
            actor.AcceptRotation(FixedQuaternion.Identity, collision: true);
            Assert.False(turn.TargetReached);
            Assert.True(turn.HasPendingTurn);
            actor.Simulate();
            actor.LateSimulate();
            Assert.True(turn.TargetReached);
            Assert.True(turn.HasPendingTurn);
            actor.AbortFrameMotion();
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            actor.Simulate();
            actor.LateSimulate();
            Assert.Equal(FixedQuaternion.FromDirection(Vector3d.Left), actor.Rotation);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void PreparationFailureCanRetryButAPublishedPoseCannotCommitAgain()
    {
        var actor = CreateNavigator(Vector3d.Zero);
        var turn = actor.Turning!;
        try
        {
            actor.SetTestPosition(Vector3d.Right, syncLastPosition: false);
            actor.NotifyCollision();
            var failure = new InvalidOperationException("host callback");
            turn.CanTurnOnCollision = () =>
            {
                Assert.Throws<InvalidOperationException>(actor.Simulate);
                Assert.Throws<InvalidOperationException>(actor.AbortFrameMotion);
                throw failure;
            };
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(actor.Simulate));
            Assert.False(actor.Motor!.TraversalInProgress);
            turn.CanTurnOnCollision = null;
            actor.Simulate();
            Assert.False(turn.HasPendingTurn);
            actor.LateSimulate();
            Assert.True(turn.HasPendingTurn);
            turn.Settings = TurnSettings.Immediate;
            actor.Simulate();
            var right = FixedQuaternion.FromDirection(Vector3d.Right);
            actor.OnCheckCondition = () =>
            {
                Assert.Equal(right, actor.Rotation);
                Assert.Equal(right.Rotate(Vector3d.Forward), actor.Forward);
                Assert.True(turn.TargetReached);
                Assert.False(turn.HasPendingTurn);
                Assert.False(turn.IsTurnPrepared);
                Assert.Throws<InvalidOperationException>(actor.LateSimulate);
                Assert.Throws<InvalidOperationException>(actor.Reset);
                Assert.Throws<InvalidOperationException>(() => actor.AddPositionDelta(Vector3d.Right));
                Assert.Throws<InvalidOperationException>(() => actor.Initialize(new TrekCondition()));
                throw failure;
            };
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(actor.LateSimulate));
            Assert.Equal(right, actor.Rotation);
            Assert.False(actor.Motor.TraversalInProgress);
            Assert.Throws<InvalidOperationException>(actor.LateSimulate);
            actor.OnCheckCondition = null;
            actor.Simulate();
            actor.LateSimulate();
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void GuidedMovementLeavesExplicitTurnsAndTheirSuccessorsAlone()
    {
        (Vector3d start, _, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        var actor = CreateGuidedSurfaceActor(start);
        var turn = actor.Turning!;
        actor.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, actor.NavigationProfile,
            mapId: "navigator-graph"), speed: TrekSpeed.Slow);

        void Advance()
        {
            TestWorld.Context.Simulate();
            actor.Simulate();
            actor.FrameRequest.Direction.Normalized.Should().Be(Vector3d.Right);
            actor.ResolveAcceptedFramePosition(actor.RequestedFramePosition);
            actor.LateSimulate();
            TestWorld.Context.LateSimulate();
        }

        try
        {
            turn.RequestTurnDirection(actor.Forward, Vector3d.Left, Fixed64.Half);
            Advance();
            var left = FixedQuaternion.FromDirection(Vector3d.Left);
            actor.Rotation.Should().Be(FixedQuaternion.Slerp(FixedQuaternion.Identity, left, Fixed64.Half));
            turn.HasPendingTurn.Should().BeFalse();

            turn.RequestTurnDirection(actor.Forward, Vector3d.Backward, Fixed64.One);
            var previous = actor.Rotation;
            Advance();
            actor.Rotation.Should().Be(FixedQuaternion.Slerp(previous, left, Fixed64.Half));
            turn.StopTurn();
            Advance();
            actor.Rotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Backward));

            actor.FaceMovement = false;
            turn.CancelTurn();
            Advance();
            turn.HasPendingTurn.Should().BeFalse();
            turn.TargetReached.Should().BeTrue();
            actor.Rotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Backward));
            actor.Position.X.Should().BeGreaterThan(start.X);
        }
        finally { actor.Reset(); }
        actor.FaceMovement.Should().BeTrue();
    }

    [Fact]
    public void PausedMovementCannotRefillATurnAndExplicitFacingCanTrackWithoutAutoFacing()
    {
        var actor = CreateNavigator(Vector3d.Zero);
        var turn = actor.Turning!;
        turn.Settings = TurnSettings.Immediate;

        void Advance(Vector3d? facing = null)
        {
            TestWorld.Context.Simulate();
            actor.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast, facing);
            actor.Simulate();
            actor.LateSimulate();
            TestWorld.Context.LateSimulate();
        }

        try
        {
            turn.CanTurn = false;
            Advance();
            turn.HasPendingTurn.Should().BeFalse();
            turn.CanTurn = true;
            actor.FaceMovement = false;
            turn.RetargetTurnDirection(actor.Forward, Vector3d.Forward);
            Advance();
            actor.Rotation.Should().Be(FixedQuaternion.Identity);

            turn.RequestTurnDirection(actor.Forward, Vector3d.Right);
            Advance(Vector3d.Left);
            actor.Rotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Left));
            turn.HasPendingTurn.Should().BeFalse();
            Advance(Vector3d.Forward);
            actor.Rotation.Should().Be(FixedQuaternion.Identity);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void Simulate_ShouldUseFacingDirectionForTurnSelection()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);

        navigator.ApplyInputTrekRequest(
            Vector3d.Backward,
            TrekSpeed.Fast,
            facingDirection: Vector3d.Right);

        TestWorld.Context.Simulate();
        navigator.Simulate();

        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
    }

    [Fact]
    public void ManualSpeedCannotOverrideDisabledTravelFacing()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        navigator.FaceMovement = false;

        navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);

        TestWorld.Context.Simulate();
        navigator.Simulate();

        navigator.LateSimulate();
        navigator.Rotation.Should().Be(FixedQuaternion.Identity);
        turning.TargetReached.Should().BeTrue();
    }

    [Fact]
    public void NumericSpeedAllowsTravelFacingWithoutAnExplicitAim()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.FromUnitsPerSecond(Fixed64.Quarter));

        TestWorld.Context.Simulate();
        navigator.Simulate();

        navigator.LateSimulate();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
    }

    [Fact]
    public void Simulate_ShouldAllowBackpedalWithoutChangingFacing_WhenFacingDirectionMatchesForward()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        int committedCellChanges = 0;
        navigator.CommittedCellChanged += _ => committedCellChanges++;

        navigator.ApplyInputTrekRequest(
            Vector3d.Backward,
            TrekSpeed.Fast,
            facingDirection: Vector3d.Forward);

        TestWorld.Context.Simulate();
        navigator.Simulate();
        navigator.LateSimulate();

        navigator.Rotation.Should().Be(FixedQuaternion.Identity);
        navigator.Forward.Should().Be(Vector3d.Forward);
        navigator.Position.Z.Should().BeLessThan(Fixed64.Zero);
        navigator.Velocity.Z.Should().BeLessThan(Fixed64.Zero);
        navigator.LastCommittedCell.Should().BeNull();
        committedCellChanges.Should().Be(0);
    }

    [Fact]
    public void NotifyCollision_ShouldForwardToTurningController()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavTurning turning = TestRequire.NotNull(navigator.Turning);
        navigator.SetTestPosition(new Vector3d(1, 0, 0), syncLastPosition: false);

        navigator.NotifyCollision();

        TestWorld.Context.Simulate();
        navigator.Simulate();
        turning.TargetReached.Should().BeTrue();
        navigator.LateSimulate();

        TestWorld.Context.Simulate();
        navigator.Simulate();

        navigator.LateSimulate();
        turning.TargetReached.Should().BeFalse();
        turning.TargetRotation.Should().Be(FixedQuaternion.FromDirection(Vector3d.Right));
    }

    [Fact]
    public void FirstGroundRefreshRotatesTheRiderAroundTheCarrier()
    {
        var navigator = CreateNavigator(Vector3d.Right);
        try
        {
            var halfTurn = new FixedQuaternion(Fixed64.Zero, Fixed64.One, Fixed64.Zero, Fixed64.Zero);
            var deck = new PlatformSnapshot(7, Fixed4x4.Identity);
            var turned = new PlatformSnapshot(7, Fixed4x4.CreateTransform(Vector3d.Zero, halfTurn, Vector3d.One));
            navigator.SetGroundContact(Fixed64.Zero, Vector3d.Up, platform: deck, updateMotorState: true);

            TestWorld.Context.Simulate();
            navigator.SetGroundContact(Fixed64.Zero, Vector3d.Up, platform: turned, updateMotorState: true);
            navigator.Simulate();
            navigator.LateSimulate();
            TestWorld.Context.LateSimulate();

            Assert.Equal(-Fixed64.One, navigator.Position.X);
            Assert.Equal(halfTurn, navigator.Rotation);
            Assert.Equal(-2 * TestWorld.Context.InvDeltaTime, navigator.Motor!.Handler.Platform.PlatformVelocity.X);
        }
        finally { navigator.Reset(); }
    }

    [Fact]
    public void SetGroundContact_ShouldPopulateGroundStateAndUpdateMotorWhenRequested()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        var snapshot = new PlatformSnapshot(
            7,
            Fixed4x4.CreateTransform(new Vector3d(3, 1, 2), FixedQuaternion.Identity, Vector3d.One));

        navigator.SetGroundContact(
            surfaceLevel: (Fixed64)3,
            surfaceNormal: Vector3d.Up,
            platform: snapshot,
            surfaceFriction: (Fixed64)0.2f,
            motionTransfer: MotionTransfer.PermaLocked,
            updateMotorState: true);

        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Solid);
        navigator.FrameCondition.SurfaceLevel.Should().Be((Fixed64)3);
        Assert.NotNull(navigator.FrameCondition.GroundState);
        navigator.FrameCondition.GroundState.Value.Platform.Should().Be(snapshot);
        navigator.FrameCondition.GroundState.Value.Platform.Transform.Translation.Should().Be(snapshot.Transform.Translation);
        navigator.FrameCondition.GroundState.Value.SurfaceFriction.Should().Be((Fixed64)0.2f);
        navigator.FrameCondition.GroundState.Value.MotionTransferState.Should().Be(MotionTransfer.PermaLocked);

        TrekCondition motorCondition = motor.CurrentState.ToTrekCondition();
        motorCondition.Medium.Should().Be(TraversalMedium.Solid);
        motorCondition.SurfaceLevel.Should().Be((Fixed64)3);
        Assert.NotNull(motorCondition.GroundState);
        motorCondition.GroundState.Value.Platform.Should().Be(snapshot);
        motorCondition.GroundState.Value.Platform.Transform.Translation.Should().Be(snapshot.Transform.Translation);
    }

    [Fact]
    public void SetGroundContact_ShouldKeepSurfaceNormalIndependentFromPlatformTransform()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        var platform = new PlatformSnapshot(7, Fixed4x4.Identity);
        var surfaceNormal = new Vector3d(
            Fixed64.Zero,
            Fixed64.FromFraction(4, 5),
            Fixed64.FromFraction(3, 5));

        navigator.SetGroundContact(
            surfaceLevel: Fixed64.Zero,
            surfaceNormal: surfaceNormal,
            platform: platform,
            updateMotorState: true);

        navigator.FrameCondition.GroundState.Should().NotBeNull();
        GroundCondition frameGround = navigator.FrameCondition.GroundState.Value;
        frameGround.SurfaceNormal.Should().Be(surfaceNormal);
        frameGround.Platform.Transform.Up.Should().Be(Vector3d.Up);

        motor.CurrentState.SurfaceNormal.Should().Be(surfaceNormal);
        motor.CurrentState.SlopeAngle.Should().BeGreaterThan(Fixed64.Zero);

        var refreshedPlatform = new PlatformSnapshot(
            7,
            Fixed4x4.CreateTransform(
                new Vector3d(2, 1, 3),
                FixedQuaternion.FromAxisAngle(Vector3d.Right, Fixed64.PiOver4),
                Vector3d.One));
        var refreshedNormal = new Vector3d(
            Fixed64.FromFraction(3, 5),
            Fixed64.FromFraction(4, 5),
            Fixed64.Zero);

        navigator.SetGroundContact(
            surfaceLevel: Fixed64.One,
            surfaceNormal: surfaceNormal,
            platform: refreshedPlatform,
            updateMotorState: true);

        GroundCondition transformedGround = navigator.FrameCondition.GroundState.Value;
        transformedGround.Platform.Transform.Should().Be(refreshedPlatform.Transform);
        transformedGround.SurfaceNormal.Should().Be(surfaceNormal);
        transformedGround.SurfaceNormal.Should().NotBe(transformedGround.Platform.Transform.Up);
        motor.CurrentState.SurfaceNormal.Should().Be(surfaceNormal);

        navigator.SetGroundContact(
            surfaceLevel: Fixed64.One,
            surfaceNormal: refreshedNormal,
            platform: refreshedPlatform,
            updateMotorState: true);

        GroundCondition renormalizedGround = navigator.FrameCondition.GroundState.Value;
        renormalizedGround.Platform.Transform.Should().Be(refreshedPlatform.Transform);
        renormalizedGround.SurfaceNormal.Should().Be(refreshedNormal);
        renormalizedGround.SurfaceNormal.Should().NotBe(renormalizedGround.Platform.Transform.Up);
        motor.CurrentState.SurfaceNormal.Should().Be(refreshedNormal);
    }

    [Fact]
    public void SetGroundContact_ShouldPreserveZeroWhenNoSurfaceNormalWasSampled()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        var platform = new PlatformSnapshot(7, Fixed4x4.Identity);

        navigator.SetGroundContact(
            surfaceLevel: Fixed64.Zero,
            surfaceNormal: Vector3d.Zero,
            platform: platform,
            updateMotorState: true);

        navigator.FrameCondition.GroundState.Should().NotBeNull();
        GroundCondition ground = navigator.FrameCondition.GroundState.Value;
        ground.Platform.Active.Should().BeTrue();
        ground.SurfaceNormal.Should().Be(Vector3d.Zero);
        motor.CurrentState.SurfaceNormal.Should().Be(Vector3d.Zero);
        motor.CurrentState.SlopeAngle.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void SetAirborne_ShouldPreserveGroundStateByDefault()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        var snapshot = new PlatformSnapshot(
            5,
            Fixed4x4.CreateTransform(new Vector3d(1, 0, 1), FixedQuaternion.Identity, Vector3d.One));

        navigator.SetGroundContact(
            surfaceLevel: Fixed64.Zero,
            surfaceNormal: Vector3d.Up,
            platform: snapshot,
            motionTransfer: MotionTransfer.InitTransfer,
            updateMotorState: true);

        navigator.SetAirborne(surfaceLevel: (Fixed64)4, updateMotorState: true);

        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Gas);
        navigator.FrameCondition.SurfaceLevel.Should().Be((Fixed64)4);
        Assert.NotNull(navigator.FrameCondition.GroundState);
        navigator.FrameCondition.GroundState.Value.Platform.Should().Be(snapshot);

        TrekCondition motorCondition = motor.CurrentState.ToTrekCondition();
        motorCondition.Medium.Should().Be(TraversalMedium.Gas);
        Assert.NotNull(motorCondition.GroundState);
        motorCondition.GroundState.Value.Platform.Should().Be(snapshot);
    }

    [Fact]
    public void SetWaterContact_ShouldClearGroundState()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        var snapshot = new PlatformSnapshot(
            5,
            Fixed4x4.CreateTransform(new Vector3d(1, 0, 1), FixedQuaternion.Identity, Vector3d.One));

        navigator.SetGroundContact(
            surfaceLevel: Fixed64.Zero,
            surfaceNormal: Vector3d.Up,
            platform: snapshot,
            motionTransfer: MotionTransfer.InitTransfer,
            updateMotorState: true);

        navigator.SetWaterContact(surfaceLevel: (Fixed64)2, updateMotorState: true);

        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Liquid);
        navigator.FrameCondition.SurfaceLevel.Should().Be((Fixed64)2);
        navigator.FrameCondition.GroundState.Should().BeNull();

        TrekCondition motorCondition = motor.CurrentState.ToTrekCondition();
        motorCondition.Medium.Should().Be(TraversalMedium.Liquid);
        motorCondition.GroundState.Should().BeNull();
    }

    [Fact]
    public void SyncCurrentTrekConditionToMotor_ShouldPushCurrentFrameConditionImmediately()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        TrekCondition replacement = new()
        {
            Medium = TraversalMedium.Liquid,
            SurfaceLevel = (Fixed64)2,
            GroundState = null,
            CeilingLevel = (Fixed64)5
        };

        navigator.ReplaceTrekCondition(replacement, updateMotorState: false);

        motor.CurrentState.Medium.Should().Be(TraversalMedium.Solid);

        navigator.SyncCurrentTrekConditionToMotor();

        TrekCondition motorCondition = motor.CurrentState.ToTrekCondition();
        motorCondition.Medium.Should().Be(TraversalMedium.Liquid);
        motorCondition.SurfaceLevel.Should().Be((Fixed64)2);
        motorCondition.GroundState.Should().BeNull();
        motorCondition.CeilingLevel.Should().Be((Fixed64)5);
    }

    [Fact]
    public void InactiveNavigator_ShouldThrowForPrewarmSimulateAndCommit()
    {
        var navigator = new TestNavigator(TestWorld.Context);

        navigator.Invoking(n => n.PrewarmMovementGroup())
            .Should().Throw<InvalidOperationException>();
        navigator.Invoking(n => n.Simulate())
            .Should().Throw<InvalidOperationException>();
        navigator.Invoking(n => n.LateSimulate())
            .Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void PrewarmMovementGroup_ShouldRegisterActiveGroupedNavigatorImmediately()
    {
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d start = Vector3d.Zero;
        Vector3d end = new(4, 0, 0);
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        PathQuery query = CreateSurfaceQuery(start, end, profile);
        navigator.ApplyGuidedTrekRequest(query, groupId: 16);

        navigator.PrewarmMovementGroup();

        TestWorld.Context.Navigation.MovementGroups.IsNeighbor(
                new MovementGroupSession { GroupId = 16 },
                navigator.GlobalId,
                end,
                TestWorld.Context.FrameCount)
            .Should().BeTrue();
    }

    [Fact]
    public void GuidedRequestSetters_ShouldUpdateFrameRequestState()
    {
        var navigator = CreateNavigator(Vector3d.Zero);

        Assert.Throws<InvalidOperationException>(() => navigator.SetGuidedTrekSpeed(TrekSpeed.Moderate));
        navigator.ApplyGuidedTrekRequest(CreateSurfaceQuery(navigator.FootPosition,
            navigator.FootPosition + Vector3d.Right, navigator.NavigationProfile));
        navigator.SetFrameJumpAffordability(false);
        navigator.ToggleGuidedJump(true);
        navigator.ToggleGuidedJumpHold(true);
        navigator.ToggleGuidedFlight(true);
        navigator.ToggleGuidedControlledDescent(true);
        navigator.ToggleGuidedSwim(true);
        navigator.ToggleGuidedClimb(true);
        navigator.SetGuidedTrekSpeed(TrekSpeed.Moderate);

        navigator.FrameRequest.CanAffordJump.Should().BeFalse();
        navigator.FrameRequest.IsRequestingJump.Should().BeTrue();
        navigator.FrameRequest.IsHoldingJump.Should().BeTrue();
        navigator.FrameRequest.IsRequestingFlight.Should().BeTrue();
        navigator.FrameRequest.IsRequestingControlledDescent.Should().BeTrue();
        navigator.FrameRequest.IsRequestingSwim.Should().BeTrue();
        navigator.FrameRequest.IsRequestingClimb.Should().BeTrue();
        navigator.FrameRequest.Speed.Should().Be(TrekSpeed.Moderate);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void WetFloorHistorySurvivesProfileChangeAndRestore(bool memoryPack)
    {
        var actor = CreateNavigator(Vector3d.Zero);
        var motor = actor.Motor!;
        var state = motor.CurrentState;
        var floor = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up },
            SurfaceLevel = actor.FootPosition.Y
        };
        var wet = floor;
        wet.Medium = TraversalMedium.Liquid;
        wet.SurfaceLevel = actor.Position.Y;
        var deep = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = Fixed64.One };

        void Accept(TrekCondition contact)
        {
            var origin = state.ToTrekCondition();
            TestWorld.Context.Simulate();
            actor.Simulate();
            // A floor blocks downward travel. With no floor, accept the motor's full descent.
            if (contact.GroundState.HasValue)
                actor.ResolveAcceptedFramePosition(Vector3d.Zero);
            actor.ReplaceTrekCondition(contact, updateMotorState: false);
            Assert.Equal(origin, state.ToTrekCondition());
            actor.LateSimulate();
            TestWorld.Context.LateSimulate();
            Assert.Equal(origin, state.PreviousState);
            Assert.Equal(contact, state.ToTrekCondition());
        }

        try
        {
            actor.ReplaceTrekCondition(floor, updateMotorState: true);
            Assert.Null(state.PreviousState);
            Assert.True(motor.IsGrounded);
            Assert.False(state.IsSubmerged(-Fixed64.One));
            Accept(wet);
            Assert.False(state.IsSubmerged(actor.Position.Y));
            Assert.False(motor.IsGrounded);
            Assert.Equal(floor.GroundState, state.GroundState);
            actor.SyncCurrentTrekConditionToMotor();
            motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
            Assert.Null(motor.Handler.Water);
            Assert.True(motor.IsInLiquid);
            Assert.Equal(floor, state.PreviousState);
            var record = SerializationUtility.SerializeRecord(actor, memoryPack);
            Accept(deep);
            var submerged = actor.Position;
            Assert.True(state.IsSubmerged(submerged.Y));
            Accept(floor);
            Assert.True(motor.IsGrounded);

            SerializationUtility.PopulateRecord(actor, record, memoryPack);
            Assert.Same(state, motor.CurrentState);
            Assert.Equal(wet, state.ToTrekCondition());
            Assert.Equal(floor, state.PreviousState);
            Accept(deep);
            Assert.Equal(submerged, actor.Position);
        }
        finally { actor.Reset(); }
    }

    [Fact]
    public void ReplaceAndSetTrekCondition_ShouldCloneState_AndOnlyUpdateMotorWhenRequested()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        NavMotor motor = TestRequire.NotNull(navigator.Motor);
        TrekCondition replacement = new()
        {
            Medium = TraversalMedium.Gas,
            SurfaceLevel = (Fixed64)4,
            CeilingLevel = (Fixed64)8
        };

        navigator.ReplaceTrekCondition(replacement, updateMotorState: false);
        replacement.Medium = TraversalMedium.Liquid;
        replacement.SurfaceLevel = (Fixed64)9;

        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Gas);
        navigator.FrameCondition.SurfaceLevel.Should().Be((Fixed64)4);
        motor.CurrentState.Medium.Should().Be(TraversalMedium.Solid);

        navigator.ReplaceTrekCondition(new TrekCondition
        {
            Medium = TraversalMedium.Liquid,
            SurfaceLevel = (Fixed64)2,
            GroundState = null,
            CeilingLevel = (Fixed64)5
        }, updateMotorState: true);

        motor.CurrentState.Medium.Should().Be(TraversalMedium.Liquid);
        motor.CurrentState.SurfaceLevel.Should().Be((Fixed64)2);

        GroundCondition updatedGround = new()
        {
            SurfaceFriction = (Fixed64)0.25f
        };
        navigator.SetTrekCondition(
            surfaceLevel: (Fixed64)6,
            surfaceCondition: updatedGround,
            ceilingLevel: (Fixed64)7,
            updateMotorState: true);

        updatedGround.SurfaceFriction = Fixed64.Zero;

        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Liquid);
        navigator.FrameCondition.SurfaceLevel.Should().Be((Fixed64)6);
        Assert.NotNull(navigator.FrameCondition.GroundState);
        navigator.FrameCondition.GroundState.Value.SurfaceFriction.Should().Be((Fixed64)0.25f);
        navigator.FrameCondition.CeilingLevel.Should().Be((Fixed64)7);
        motor.CurrentState.SurfaceLevel.Should().Be((Fixed64)6);
        Assert.NotNull(motor.CurrentState.GroundState);
        motor.CurrentState.GroundState.Value.SurfaceFriction.Should().Be((Fixed64)0.25f);
    }

    [Fact]
    public void ReplaceTrekCondition_UninitializedShellMustCloneWithoutCreatingControllers()
    {
        var navigator = new TestNavigator(TestWorld.Context);
        var condition = new TrekCondition { Medium = TraversalMedium.Gas, SurfaceLevel = (Fixed64)4 };
        navigator.ReplaceTrekCondition(condition, updateMotorState: false);
        condition.Medium = TraversalMedium.Liquid;
        condition.SurfaceLevel = (Fixed64)9;
        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Gas);
        navigator.FrameCondition.SurfaceLevel.Should().Be((Fixed64)4);
        navigator.Steering.Should().BeNull();
        navigator.Motor.Should().BeNull();
        navigator.IsActive.Should().BeFalse();
        navigator.Reset();
    }

    [Fact]
    public void SetTrekCondition_ActiveMotorOnlyShellMustSynchronizeWithoutCreatingSteering()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        navigator.ConfigurePartialControllerShell(includeSteering: false, includeTurning: false, includeMotor: true);
        navigator.IsActive.Should().BeTrue();
        navigator.Steering.Should().BeNull();
        navigator.SetTrekCondition(medium: TraversalMedium.Liquid, surfaceLevel: (Fixed64)3, updateMotorState: true);
        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Liquid);
        navigator.Motor!.CurrentState.Medium.Should().Be(TraversalMedium.Liquid);
        navigator.Motor.CurrentState.SurfaceLevel.Should().Be((Fixed64)3);
        navigator.Steering.Should().BeNull();
        navigator.Reset();
    }

    [Fact]
    public void SetTrekCondition_ShouldPreserveExistingSurfaceState_WhenOptionalArgumentsAreOmitted()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        var snapshot = new PlatformSnapshot(
            12,
            Fixed4x4.CreateTransform(new Vector3d(2, 0, 2), FixedQuaternion.Identity, Vector3d.One));

        navigator.SetGroundContact(
            surfaceLevel: (Fixed64)3,
            surfaceNormal: Vector3d.Up,
            platform: snapshot,
            surfaceFriction: (Fixed64)0.4f,
            motionTransfer: MotionTransfer.PermaLocked,
            ceilingLevel: (Fixed64)8,
            updateMotorState: false);

        navigator.SetTrekCondition(medium: TraversalMedium.Gas, replaceGroundContact: false, updateMotorState: false);

        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Gas);
        navigator.FrameCondition.SurfaceLevel.Should().Be((Fixed64)3);
        navigator.FrameCondition.CeilingLevel.Should().Be((Fixed64)8);
        Assert.NotNull(navigator.FrameCondition.GroundState);
        navigator.FrameCondition.GroundState.Value.Platform.Should().Be(snapshot);
        navigator.FrameCondition.GroundState.Value.SurfaceFriction.Should().Be((Fixed64)0.4f);
        navigator.FrameCondition.GroundState.Value.MotionTransferState.Should().Be(MotionTransfer.PermaLocked);
    }

    [Fact]
    public void DeltaHelpers_ShouldIgnoreZeroInputs_AndApplyQueuedMotionOnCommit()
    {
        var navigator = CreateNavigator(Vector3d.Zero);
        FixedQuaternion quarterTurn = FixedQuaternion.FromAxisAngle(Vector3d.Up, (Fixed64)0.5f);

        navigator.AddPositionDelta(Vector3d.Zero);
        navigator.ApplyRotationDelta(FixedQuaternion.Identity);
        navigator.AddLocomotionDisplacement(Vector3d.Zero);
        navigator.AddPositionDelta(Vector3d.Right);
        navigator.ApplyRotationDelta(quarterTurn);
        navigator.AddLocomotionDisplacement(Vector3d.Forward);

        navigator.LateSimulate();

        navigator.Position.Should().Be(new Vector3d(1, 0, 1));
        navigator.Rotation.Should().Be(quarterTurn);
        navigator.Forward.Should().Be(quarterTurn.Rotate(Vector3d.Forward));
        navigator.Speed.Should().BeGreaterThan(Fixed64.Zero);
        navigator.Acceleration.Should().NotBe(Vector3d.Zero);
    }

    [Fact]
    public void CommitFrameMotion_ShouldReportZeroSpeed_WhenNoMovementOccurred()
    {
        var navigator = CreateNavigator(Vector3d.Zero);

        navigator.LateSimulate();

        navigator.Speed.Should().Be(Fixed64.Zero);
        navigator.StuckThresholdSpeed.Should().Be(Fixed64.Zero);
        navigator.Acceleration.Should().Be(Vector3d.Zero);
    }

    [Fact]
    public void CommitFrameMotion_ShouldPublishOnlyCommittedCellChanges()
    {
        (Vector3d start, Vector3d middle, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        int notifications = 0;
        NavigationCommittedCellState? observed = null;
        navigator.CommittedCellChanged += state =>
        {
            notifications++;
            observed = state;
        };

        navigator.ApplyGuidedTrekRequest(CreateSurfaceQuery(
            start,
            middle,
            profile,
            mapId: "navigator-graph"));
        navigator.Simulate();

        navigator.LastCommittedCell.Should().BeNull();
        notifications.Should().Be(0);

        navigator.LateSimulate();

        notifications.Should().Be(1);
        observed.Should().NotBeNull();
        observed!.Value.Address.Should().Be(
            new NavigationCellAddress("navigator-graph", new VoxelIndex(4, 4, 4)));
        observed.Value.Area.Should().Be(default(NavigationAreaId));
        observed.Value.Medium.Should().Be(TraversalMedium.Solid);
        observed.Value.GraphVersion.Should().BeGreaterThan(0);
        observed.Value.AreaPolicy.Should().Be(new NavigationAreaPolicyKey("navigator-test", 1));
        observed.Value.SimulationFrame.Should().Be(TestWorld.Context.FrameCount);

        Assert.Throws<InvalidOperationException>(navigator.LateSimulate);
        notifications.Should().Be(1);

        navigator.AddPositionDelta(middle - start);
        navigator.LateSimulate();

        notifications.Should().Be(2);
        navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("navigator-graph", new VoxelIndex(5, 4, 4)));

        navigator.SetTestPosition(new Vector3d(100, 100, 100));
        navigator.LateSimulate();

        notifications.Should().Be(3);
        observed.Should().BeNull();
        navigator.LastCommittedCell.Should().BeNull();
    }

    [Fact]
    public void CommitFrameMotion_ShouldPublishACommittedCellWithoutOptionalSteering()
    {
        (Vector3d start, _, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var source = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        source.ConfigurePartialControllerShell(
            includeSteering: false,
            includeTurning: false,
            includeMotor: false);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack: false);
        source.Reset();
        var target = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        target.ConfigurePartialControllerShell(
            includeSteering: false,
            includeTurning: false,
            includeMotor: false);

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack: false);

        NavigationCommittedCellState committed = target.LastCommittedCell!.Value;
        committed.Address.MapId.Should().Be("navigator-graph");
        committed.AreaPolicy.Should().BeNull();
        committed.Medium.Should().Be(TraversalMedium.Solid);
    }

    [Fact]
    public void CommitFrameMotion_ShouldClearCommittedCellWhenAnOverlaySuppressesIt()
    {
        (Vector3d start, _, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        int notifications = 0;
        navigator.CommittedCellChanged += _ => notifications++;
        navigator.LateSimulate();
        navigator.LastCommittedCell.Should().NotBeNull();
        notifications.Should().Be(1);

        var suppress = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[]
                    {
                        new NavigationMapOverlayDelta(
                            "navigator-graph",
                            new[]
                            {
                                NavigationCellOverlayOperation.Suppress(new VoxelIndex(4, 4, 4))
                            })
                    })),
            operationSequence: 3,
            effectiveFrame: TestWorld.Context.FrameCount + 1);
        TestWorld.Context.Pathing.Admit(suppress).Should().BeTrue();
        GuidedPathTestScene.AdvanceUntilApplied(TestWorld.Context, suppress.Receipt);

        navigator.LateSimulate();

        navigator.LastCommittedCell.Should().BeNull();
        notifications.Should().Be(2);
    }

    [Fact]
    public void CommitFrameMotion_ShouldPublishAreaChangesAndSilentlyRefreshGraphVersion()
    {
        TestWorld.Setup(CreateSettings(
            TrailblazerWorldContextSettings.Default.GuideSampleBudget,
            navigationAreaCount: 2));
        (Vector3d start, Vector3d end, NavigationAreaId initialArea) =
            PublishOverlayBackedGraph(TestWorld.Context);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        navigator.ApplyGuidedTrekRequest(CreateSurfaceQuery(
            start,
            end,
            profile,
            mapId: "navigator-overlay-restore"));
        int notifications = 0;
        navigator.CommittedCellChanged += _ => notifications++;

        notifications.Should().Be(0);
        navigator.LateSimulate();
        NavigationCommittedCellState initial = navigator.LastCommittedCell!.Value;
        initial.Area.Should().Be(initialArea);
        notifications.Should().Be(1);

        var changedArea = default(NavigationAreaId);
        var changedCell = new NavigationCell(
            TraversalMedia.Solid,
            TraversalCapability.None,
            changedArea,
            Fixed64.Zero,
            (Fixed64)4,
            (Fixed64)4);
        var overlay = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[]
                    {
                        new NavigationMapOverlayDelta(
                            "navigator-overlay-restore",
                            new[]
                            {
                                NavigationCellOverlayOperation.Set(
                                    new VoxelIndex(4, 4, 4),
                                    changedCell)
                            })
                    })),
            operationSequence: 4,
            effectiveFrame: TestWorld.Context.FrameCount + 1);
        TestWorld.Context.Pathing.Admit(overlay).Should().BeTrue();
        GuidedPathTestScene.AdvanceUntilApplied(TestWorld.Context, overlay.Receipt);

        notifications.Should().Be(1);
        navigator.LastCommittedCell.Should().Be(initial);

        navigator.LateSimulate();

        NavigationCommittedCellState changed = navigator.LastCommittedCell!.Value;
        changed.Address.Should().Be(initial.Address);
        changed.Area.Should().Be(changedArea);
        changed.GraphVersion.Should().BeGreaterThan(initial.GraphVersion);
        notifications.Should().Be(2);

        var policyRefresh = new NavigationAreaPolicyCommitOperation(
            new NavigationAreaPolicy(
                new NavigationAreaPolicyKey("navigator-refresh", 1),
                new[]
                {
                    new NavigationAreaRule(true, Fixed64.Zero),
                    new NavigationAreaRule(true, Fixed64.Zero)
                }),
            publicationSequence: 5,
            effectiveFrame: TestWorld.Context.FrameCount + 1);
        TestWorld.Context.Pathing.Admit(policyRefresh).Should().BeTrue();
        GuidedPathTestScene.AdvanceUntilApplied(TestWorld.Context, policyRefresh.Receipt);

        notifications.Should().Be(2);
        navigator.LastCommittedCell.Should().Be(changed);

        navigator.LateSimulate();

        navigator.LastCommittedCell!.Value.GraphVersion.Should().BeGreaterThan(changed.GraphVersion);
        navigator.LastCommittedCell.Value.Area.Should().Be(changedArea);
        notifications.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldRebuildCommittedCellSilentlyFromRestoredRoot(
        bool useMemoryPack)
    {
        (Vector3d start, Vector3d middle, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var source = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        source.LateSimulate();
        source.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("navigator-graph", new VoxelIndex(4, 4, 4)));
        source.SetTestPosition(
            middle + Vector3d.Up * profile.Shape.RootToFootOffsetY);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        source.Reset();
        var target = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        int notifications = 0;
        target.CommittedCellChanged += _ => notifications++;

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        notifications.Should().Be(0);
        target.LastCommittedCell.Should().NotBeNull();
        target.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("navigator-graph", new VoxelIndex(5, 4, 4)));
        target.LastCommittedCell.Value.SimulationFrame.Should().Be(TestWorld.Context.FrameCount);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_ShouldClearPreLoadCommittedCellWhenSilentRebuildIsUnavailable(
        bool useMemoryPack)
    {
        (Vector3d start, Vector3d middle, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d rootOffset = Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var source = CreateNavigator(middle + rootOffset, profile: profile);
        object payload = SerializationUtility.SerializeRecord(source, useMemoryPack);
        source.Reset();
        var target = CreateNavigator(start + rootOffset, profile: profile);
        target.LateSimulate();
        target.LastCommittedCell.Should().NotBeNull();
        int notifications = 0;
        target.CommittedCellChanged += _ => notifications++;
        TestWorld.World.TryGetGrid(target.Position, out VoxelGrid? grid).Should().BeTrue();
        GridConfiguration configuration = grid!.Configuration;
        TestWorld.World.TryRemoveGrid(grid.GridIndex).Should().BeTrue();
        TestWorld.World.TryAddGrid(configuration, out _).Should().BeTrue();

        SerializationUtility.PopulateRecord(target, payload, useMemoryPack);

        target.LastCommittedCell.Should().BeNull();
        notifications.Should().Be(0);
    }

    [Fact]
    public void CommitFrameMotion_ShouldRefreshMovingContactAndCommittedCellWithoutAllocating()
    {
        const int measuredFrames = 256;
        (Vector3d start, _, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d root = start + Vector3d.Up * profile.Shape.RootToFootOffsetY;
        TestNavigator navigator = CreateNavigator(root, profile: profile);
        navigator.ConstrainTestMotionToSurface(start.Y);
        navigator.SetGroundContact(start.Y, Vector3d.Up, updateMotorState: true);
        var expectedAddress = new NavigationCellAddress("navigator-graph", new VoxelIndex(4, 4, 4));
        (_, Voxel expectedVoxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, Vector3d.Zero);
        int movedFrames = 0;
        int currentCellFrames = 0;
        int notifications = 0;
        navigator.CommittedCellChanged += _ => notifications++;

        void AdvanceFrame(int frame)
        {
            Vector3d direction = (frame & 1) == 0 ? Vector3d.Right : Vector3d.Left;
            TestWorld.Context.Simulate();
            navigator.ApplyInputTrekRequest(direction, TrekSpeed.Slow);
            navigator.Simulate();
            // Accept bounded host motion inside the same physical cell, as a host solver would.
            navigator.ResolveAcceptedFramePosition(root + direction * Fixed64.FromFraction(1, 8));
            navigator.LateSimulate();
            if (navigator.Position != navigator.LastPosition)
                movedFrames++;
            if (navigator.LastCommittedCell is NavigationCommittedCellState cell
                && cell.Address == expectedAddress
                && cell.Medium == TraversalMedium.Solid
                && cell.SimulationFrame == TestWorld.Context.FrameCount)
                currentCellFrames++;
        }

        try
        {
            for (int frame = 0; frame < 256; frame++)
                AdvanceFrame(frame);
            movedFrames = 0;
            currentCellFrames = 0;
            notifications = 0;

            long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
            {
                for (int frame = 0; frame < measuredFrames; frame++)
                    AdvanceFrame(frame);
            });

            movedFrames.Should().Be(measuredFrames);
            currentCellFrames.Should().Be(measuredFrames);
            notifications.Should().Be(0, "moving within one cell must not repeat entry notifications");
            expectedVoxel.OccupantCount.Should().Be(1);
            GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator)
                .Should().Equal(expectedVoxel.WorldIndex);
            allocated.Should().Be(0, "warmed motion commits must reuse the active grid's geometry");
        }
        finally
        {
            navigator.Reset();
        }
    }

    [Theory]
    [InlineData(GridTopologyKind.RectangularPrism, GridStorageKind.Dense, HexOrientation.PointyTop)]
    [InlineData(GridTopologyKind.RectangularPrism, GridStorageKind.Sparse, HexOrientation.PointyTop)]
    [InlineData(GridTopologyKind.HexPrism, GridStorageKind.Dense, HexOrientation.PointyTop)]
    [InlineData(GridTopologyKind.HexPrism, GridStorageKind.Sparse, HexOrientation.FlatTop)]
    public void ControllerVoxelResolution_ShouldReuseLiveGeometryWithoutAllocating(
        GridTopologyKind topology,
        GridStorageKind storage,
        HexOrientation orientation)
    {
        const int resolutions = 256;
        using var world = new GridWorld();
        GridTopologyMetrics metrics = topology == GridTopologyKind.RectangularPrism
            ? GridTopologyMetrics.Rectangular(Fixed64.One)
            : GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One, orientation);
        GridConfiguration configuration = new(Vector3d.Zero, Vector3d.One,
            topologyKind: topology, topologyMetrics: metrics, storageKind: storage);
        world.TryAddGrid(configuration, new[] { default(VoxelIndex) }, out ushort gridIndex)
            .Should().BeTrue();
        world.TryGetGrid(gridIndex, out VoxelGrid? expectedGrid).Should().BeTrue();
        expectedGrid!.TryGetVoxel(default(VoxelIndex), out Voxel? expectedVoxel).Should().BeTrue();
        Vector3d position = new(-Fixed64.Quarter, Fixed64.Zero, Fixed64.Zero);
        bool ResolveExpectedCell() =>
            NavigatorOccupancyTracker.TryResolveVoxel(world, position, out VoxelGrid? grid, out Voxel? voxel)
            && ReferenceEquals(grid, expectedGrid)
            && ReferenceEquals(voxel, expectedVoxel);
        for (int i = 0; i < 256; i++)
            ResolveExpectedCell();

        int correctResolutions = 0;
        long allocated = AllocationTestUtility.MeasureAllocatedBytes(() =>
        {
            for (int i = 0; i < resolutions; i++)
            {
                if (ResolveExpectedCell())
                    correctResolutions++;
            }
        });

        correctResolutions.Should().Be(resolutions, "outer-half resolution must retain the current physical cell identity");
        allocated.Should().Be(0, "live cell resolution must not construct offline topology instances");
    }

    [Theory]
    [InlineData(GridTopologyKind.RectangularPrism)]
    [InlineData(GridTopologyKind.HexPrism)]
    public void ControllerVoxelResolution_ShouldIncludeTheOuterHalfOfPhysicalCells(
        GridTopologyKind topology)
    {
        using var world = new GridWorld();
        GridTopologyMetrics metrics = topology == GridTopologyKind.RectangularPrism
            ? GridTopologyMetrics.Rectangular(Fixed64.One)
            : GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One, HexOrientation.PointyTop);
        GridConfiguration configuration = new(
            Vector3d.Zero,
            Vector3d.One,
            topologyKind: topology,
            topologyMetrics: metrics);
        world.TryAddGrid(configuration, out _).Should().BeTrue();
        Vector3d position = new(-Fixed64.Quarter, Fixed64.Zero, Fixed64.Zero);

        NavigatorOccupancyTracker.TryResolveVoxel(
                world,
                position,
                out _,
                out Voxel? voxel)
            .Should().BeTrue();

        voxel!.Index.Should().Be(default(VoxelIndex));
    }

    [Fact]
    public void ControllerVoxelResolution_ShouldRejectSparseHolesWithinTheSelectedGrid()
    {
        using var world = new GridWorld();
        GridConfiguration configuration = new(
            Vector3d.Zero,
            new Vector3d(3, 1, 1),
            storageKind: GridStorageKind.Sparse);
        world.TryAddGrid(configuration, new[] { default(VoxelIndex) }, out _)
            .Should().BeTrue();
        configuration.TryNormalize(out NormalizedGridConfiguration binding)
            .Should().BeTrue();
        binding.TryGetCellPrism(new VoxelIndex(1, 0, 0), out GridCellPrism hole)
            .Should().BeTrue();

        NavigatorOccupancyTracker.TryResolveVoxel(world, hole.Center, out _, out _)
            .Should().BeFalse();
    }

    [Fact]
    public void ControllerVoxelResolution_ShouldFailClosedForEmptySparseGrid()
    {
        using var world = new GridWorld();
        GridConfiguration configuration = new(
            Vector3d.Zero,
            Vector3d.One,
            storageKind: GridStorageKind.Sparse);
        world.TryAddGrid(configuration, Array.Empty<VoxelIndex>(), out _)
            .Should().BeTrue();

        NavigatorOccupancyTracker.TryResolveVoxel(
                world,
                Vector3d.Zero,
                out VoxelGrid? grid,
                out Voxel? voxel)
            .Should().BeFalse();

        grid.Should().BeNull();
        voxel.Should().BeNull();
    }

    [Fact]
    public void CommitFrameMotion_ShouldRegisterInsideOccupancyWhenThePreviousPositionWasOutsideWorld()
    {
        Vector3d outside = new(100, 100, 100);
        var navigator = CreateNavigator(outside);
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator).Should().BeEmpty();

        navigator.AddPositionDelta(-outside);
        navigator.LateSimulate();

        (_, Voxel currentVoxel) = TestRequire.GridAndVoxelAt(TestWorld.Context, Vector3d.Zero);
        currentVoxel.OccupantCount.Should().Be(1);
        GridOccupantManager.GetOccupiedIndices(TestWorld.World, navigator)
            .Should().Equal(currentVoxel.WorldIndex);
    }

    [Fact]
    public void ControllerVoxelResolution_ShouldRejectClosestVoxelOutsideItsPhysicalPrism()
    {
        using var world = new GridWorld();
        GridConfiguration configuration = new(Vector3d.Zero, Vector3d.One);
        world.TryAddGrid(configuration, out _).Should().BeTrue();

        NavigatorOccupancyTracker.TryResolveVoxel(
                world,
                new Vector3d(100, 100, 100),
                out VoxelGrid? grid,
                out Voxel? voxel)
            .Should().BeFalse();

        grid.Should().BeNull();
        voxel.Should().BeNull();
    }

    [Fact]
    public void CommitFrameMotion_ShouldPreserveCommittedCellUntilGridGenerationPublishes()
    {
        (Vector3d start, _, _) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        var navigator = CreateNavigator(
            start + Vector3d.Up * profile.Shape.RootToFootOffsetY,
            profile: profile);
        int notifications = 0;
        navigator.CommittedCellChanged += _ => notifications++;
        navigator.LateSimulate();
        NavigationCommittedCellState committed = navigator.LastCommittedCell!.Value;
        TestWorld.World.TryGetGrid(navigator.Position, out VoxelGrid? initialGrid).Should().BeTrue();
        GridConfiguration configuration = initialGrid!.Configuration;

        TestWorld.World.TryRemoveGrid(initialGrid.GridIndex).Should().BeTrue();
        TestWorld.World.TryAddGrid(configuration, out _).Should().BeTrue();

        navigator.LateSimulate();

        navigator.LastCommittedCell.Should().Be(committed);
        notifications.Should().Be(1);
    }

    [Fact]
    public void ArrivalRadius_ShouldOwnFinalCompletionWhileWaypointToleranceDoesNot()
    {
        (_, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1);
        NavigationAgentProfile defaults = PathTestFactory.DefaultNavigationProfile;
        var exactArrival = CreateNavigator(
            middle + Vector3d.Up * defaults.Shape.RootToFootOffsetY,
            profile: defaults);
        exactArrival.ApplyGuidedTrekRequest(CreateSurfaceQuery(
            middle,
            end,
            defaults,
            mapId: "navigator-graph", arrivalRadius: Fixed64.One));

        NavSteering exactSteering = TestRequire.NotNull(exactArrival.Steering);
        exactSteering.Simulate(exactArrival, out _).Should().Be(Vector3d.Zero);

        exactSteering.IsAtDestination.Should().BeTrue();

        var outsideArrival = CreateNavigator(
            middle + Vector3d.Up * defaults.Shape.RootToFootOffsetY,
            profile: defaults);
        NavSteering outsideSteering = TestRequire.NotNull(outsideArrival.Steering);
        outsideSteering.WaypointTolerance = (Fixed64)2;
        outsideArrival.ApplyGuidedTrekRequest(CreateSurfaceQuery(
            middle,
            end,
            defaults,
            mapId: "navigator-graph", arrivalRadius: Fixed64.Quarter));

        outsideSteering.Simulate(outsideArrival, out _).Should().Be(Vector3d.Right);
        outsideSteering.Simulate(outsideArrival, out _).Should().Be(Vector3d.Right);

        outsideSteering.IsAtDestination.Should().BeFalse();
        outsideSteering.ShouldMove.Should().BeTrue();
        outsideSteering.HasNavigationGuidance.Should().BeTrue();
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ArrivalRadius_ShouldFinishAtTheReachableBoundaryOfABlockedTarget(PathAlgorithm algorithm)
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1, blockEnd: true);
        NavigationAgentProfile profile = PathTestFactory.DefaultNavigationProfile;
        Vector3d rootOffset = Vector3d.Up * profile.Shape.RootToFootOffsetY;
        var navigator = CreateNavigator(start + rootOffset, profile: profile);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        navigator.ApplyGuidedTrekRequest(CreateSurfaceQuery(start, end, profile,
            algorithm: algorithm, mapId: "navigator-graph", arrivalRadius: Fixed64.One), groupId: 42);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.Destination.Should().Be(end);

        navigator.SetTestPosition(middle + rootOffset - Vector3d.Right * Fixed64.MinIncrement);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        steering.LastTargetDirection.Should().Be(Vector3d.Right);
        steering.IsAtDestination.Should().BeFalse();

        navigator.SetTestPosition(middle + rootOffset);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        steering.IsAtDestination.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ArrivalRadius_ShouldUseTheAcceptedFootAndRequireGraphPathfinding(bool observeArrival, bool observeFailure)
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(bakeVersion: 1, blockEnd: true);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Eighth, Fixed64.One, Fixed64.Zero),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var navigator = CreateNavigator(start, profile: profile);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        PathQuery query = CreateSurfaceQuery(start, end, profile, mapId: "navigator-graph",
            arrivalRadius: Fixed64.One + Fixed64.Quarter);
        int invalidPaths = 0;
        int arrivals = 0;
        if (observeArrival)
            steering.Events.OnArrive += () => arrivals++;
        if (observeFailure)
            steering.Events.OnInvalidPath += () => invalidPaths++;
        steering.CanPathfind = false;
        navigator.ApplyGuidedTrekRequest(query);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        steering.LastAcquisitionStatus.Should().Be(NavigationGuideStatus.Unsupported);
        steering.IsAtDestination.Should().BeFalse();
        invalidPaths.Should().Be(observeFailure ? 1 : 0);
        Assert.Equal(0, arrivals);

        steering.CanPathfind = true;
        navigator.ApplyGuidedTrekRequest(query);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        navigator.SetTestPosition(middle - Vector3d.Right * Fixed64.Eighth + Vector3d.Up * Fixed64.Eighth);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.IsAtDestination.Should().BeFalse();
        navigator.SetTestPosition(middle - Vector3d.Right * Fixed64.Eighth);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        Assert.Equal(observeArrival ? 1 : 0, arrivals);
        steering.IsAtDestination.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArrivalRadius_ShouldProveTheAcceptedGasFootInsideTheTerminalCell(bool invalidate)
    {
        (Vector3d start, Vector3d middle, Vector3d end) = PublishGraphLine(
            bakeVersion: 1, blockEnd: true, media: TraversalMedia.Gas);
        Vector3d centerOffset = Vector3d.Up * Fixed64.Quarter;
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Eighth, Fixed64.Half, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Gas, TraversalCapability.Fly);
        var navigator = CreateNavigator(start + centerOffset, profile: profile);
        navigator.SetTrekCondition(medium: TraversalMedium.Gas, updateMotorState: true);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        var query = new PathQuery(new NavigationEndpoint(start + centerOffset, "navigator-graph"),
            new NavigationEndpoint(end + centerOffset, "navigator-graph"), profile,
            new NavigationAreaPolicyKey("navigator-test", 1), new TraversalIntent(TraversalMedium.Gas, TraversalMedia.Gas),
            PathAlgorithm.AStar, new NavigationWorkBudget(8192, 128, 128, 1024, 0, 0, 0, 0, 256, 256, 0),
            allowTransitions: false, arrivalRadius: Fixed64.One + Fixed64.Quarter);
        navigator.ApplyGuidedTrekRequest(query);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Right);
        navigator.SetTestPosition(middle + centerOffset - Vector3d.Right * Fixed64.Eighth);
        if (!invalidate)
        {
            steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
            steering.IsAtDestination.Should().BeTrue();
            return;
        }

        var pathing = TestWorld.Context.Pathing;
        var store = pathing.NavigationGraphStore;
        int baselineLeases = store.ActiveLeaseCount;
        var completion = new TaskCompletionSource<Vector3d>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try { completion.SetResult(steering.Simulate(navigator, out _)); }
            catch (Exception failure) { completion.SetException(failure); }
        }) { IsBackground = true };
        bool proving;
        lock (pathing.ImmediateRayWorkspace.SyncRoot)
        {
            worker.Start();
            // Earlier guide validation also leases the graph. Wait for the worker to block on ray scratch.
            proving = SpinWait.SpinUntil(() => (worker.ThreadState & ThreadState.WaitSleepJoin) != 0
                && store.ActiveLeaseCount > baselineLeases, TimeSpan.FromSeconds(5));
            if (proving)
            {
                // Change a guide dependency while the terminal-foot proof waits for ray scratch.
                store.TryPublish(NavigationWorldGraph.CreateEmpty(store.Current.GraphVersion + 1))
                    .Should().Be(NavigationCandidatePublication.Published);
            }
        }
        (await completion.Task).Should().Be(Vector3d.Zero);
        proving.Should().BeTrue();
        steering.IsAtDestination.Should().BeFalse();
        steering.LastAcquisitionStatus.Should().Be(NavigationGuideStatus.Stale);
    }

    [Theory]
    [InlineData(GridTopologyKind.RectangularPrism, PathAlgorithm.AStar)]
    [InlineData(GridTopologyKind.HexPrism, PathAlgorithm.FlowField)]
    public void GuidedController_ShouldUseWorldAnchorsAcrossRectAndHexWithoutEarlyCommit(
        GridTopologyKind topology,
        PathAlgorithm algorithm)
    {
        using var world = new GridWorld();
        using TrailblazerWorldContext context = TrailblazerWorldContext.Attach(world);
        GridTopologyMetrics metrics = topology == GridTopologyKind.RectangularPrism
            ? GridTopologyMetrics.Rectangular(Fixed64.One)
            : GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One, HexOrientation.PointyTop);
        var configuration = new GridConfiguration(
            new Vector3d(-4, 0, -4),
            new Vector3d(8, 2, 8),
            topologyKind: topology,
            topologyMetrics: metrics,
            storageKind: GridStorageKind.Sparse);
        configuration.TryNormalize(out NormalizedGridConfiguration binding)
            .Should().BeTrue();
        VoxelIndex startIndex = topology == GridTopologyKind.RectangularPrism
            ? new VoxelIndex(2, 0, 2)
            : FindHexCellWithNeighbor(binding, HexDirection.QPositive);
        VoxelIndex firstOffset = topology == GridTopologyKind.RectangularPrism
            ? new VoxelIndex(1, 0, 0)
            : HexDirectionUtility.GetOffset(HexDirection.QPositive);
        VoxelIndex secondOffset = topology == GridTopologyKind.RectangularPrism
            ? new VoxelIndex(0, 0, 1)
            : HexDirectionUtility.GetOffset(HexDirection.RPositive);
        var middleIndex = new VoxelIndex(
            startIndex.x + firstOffset.x,
            startIndex.y + firstOffset.y,
            startIndex.z + firstOffset.z);
        var endIndex = new VoxelIndex(
            middleIndex.x + secondOffset.x,
            middleIndex.y + secondOffset.y,
            middleIndex.z + secondOffset.z);
        binding.IsValidIndex(endIndex).Should().BeTrue();
        world.TryAddGrid(configuration, new[] { startIndex, middleIndex, endIndex }, out _)
            .Should().BeTrue();
        NavigationCell cell = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        NavigationMap map = new NavigationMapBuilder("navigator-topology", binding)
            .AddCell(startIndex, cell)
            .AddCell(middleIndex, cell)
            .AddCell(endIndex, cell)
            .Build();
        var policy = new NavigationAreaPolicy(
            new NavigationAreaPolicyKey("navigator-test", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(
            context,
            map,
            bakeVersion: 1,
            OverlayReplacementPolicy.Clear,
            mapSequence: 1,
            policy,
            policySequence: 2);
        Vector3d start = GuidedPathTestScene.Anchor(binding, startIndex);
        Vector3d middle = GuidedPathTestScene.Anchor(binding, middleIndex);
        Vector3d end = GuidedPathTestScene.Anchor(binding, endIndex);
        NavigationAgentProfile defaults = PathTestFactory.DefaultNavigationProfile;
        var profile = new NavigationAgentProfile(
            new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            defaults.MaxStepUp,
            defaults.MaxDropDown,
            TraversalMedia.Solid,
            defaults.Capabilities);
        var navigator = CreateNavigator(start, profile: profile, context: context);
        NavSteering steering = TestRequire.NotNull(navigator.Steering);
        steering.WaypointTolerance = Fixed64.Half;
        int notifications = 0;
        navigator.CommittedCellChanged += _ => notifications++;
        PathQuery query = CreateSurfaceQuery(
            start,
            end,
            profile,
            algorithm,
            mapId: "navigator-topology");
        navigator.ApplyGuidedTrekRequest(query);

        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.HasNavigationGuidance.Should().BeTrue();
        notifications.Should().Be(0);
        navigator.LastCommittedCell.Should().BeNull();

        navigator.SetTestPosition(middle);
        steering.Simulate(navigator, out _).Should().NotBe(Vector3d.Zero);
        steering.HasNavigationGuidance.Should().BeTrue();
        notifications.Should().Be(0);

        navigator.SetTestPosition(end);
        steering.Simulate(navigator, out _).Should().Be(Vector3d.Zero);
        navigator.LateSimulate();

        steering.IsAtDestination.Should().BeTrue();
        navigator.LastCommittedCell.Should().NotBeNull();
        notifications.Should().Be(1);
        navigator.LastCommittedCell!.Value.Address.Should().Be(
            new NavigationCellAddress("navigator-topology", endIndex));
        navigator.LastCommittedCell.Value.AreaPolicy.Should().Be(query.AreaPolicy);

        navigator.LateSimulate();

        navigator.LastCommittedCell.Value.AreaPolicy.Should().BeNull();
        notifications.Should().Be(1);
    }

    [Fact]
    public void BindContext_ShouldBeIdempotentAndRejectChangingAnInitializedIdentity()
    {
        var navigator = new TestNavigator(TestWorld.Context);
        navigator.BindContext(TestWorld.Context);
        navigator.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        using TrailblazerWorldContext other = TrailblazerWorldContext.CreateOwned();

        Action rebind = () => navigator.BindContext(other);

        rebind.Should().Throw<InvalidOperationException>()
            .WithMessage("*cannot be changed after setup*");
        navigator.Context.Should().BeSameAs(TestWorld.Context);
    }

    [Fact]
    public void InactiveRequests_ShouldRemainNoOpWithoutCreatingControllerState()
    {
        var navigator = new TestNavigator(TestWorld.Context);

        navigator.ApplyInputTrekRequest(Vector3d.Right, TrekSpeed.Fast);
        navigator.ApplyGuidedTrekRequest(default);
        navigator.NotifyCollision();
        navigator.SetTrekCondition(medium: TraversalMedium.Liquid);

        navigator.IsGuided.Should().BeFalse();
        navigator.Steering.Should().BeNull();
        navigator.FrameRequest.Direction.Should().Be(Vector3d.Zero);
        navigator.FrameRequest.Speed.Should().Be(TrekSpeed.Stationary);
        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Unknown);
    }

    [Fact]
    public void InactiveControllerSynchronization_ShouldRejectBeforeMutation()
    {
        var navigator = new TestNavigator(TestWorld.Context);
        var replacement = new TrekCondition { Medium = TraversalMedium.Liquid };

        Action prewarm = navigator.PrewarmMovementGroup;
        Action sync = navigator.SyncCurrentTrekConditionToMotor;
        Action replaceAndSync = () => navigator.ReplaceTrekCondition(replacement, updateMotorState: true);

        prewarm.Should().Throw<InvalidOperationException>().WithMessage("*Setup and Initialized*");
        sync.Should().Throw<InvalidOperationException>().WithMessage("*Setup and Initialized*");
        replaceAndSync.Should().Throw<InvalidOperationException>().WithMessage("*Setup and Initialized*");
        navigator.FrameCondition.Medium.Should().Be(TraversalMedium.Unknown);
    }

    [Fact]
    public void Initialize_ShouldRejectAnUnboundNavigatorBeforeCreatingControllers()
    {
        var navigator = new TestNavigator();

        Action initialize = () => navigator.Initialize(new TrekCondition());

        initialize.Should().Throw<InvalidOperationException>()
            .WithMessage("*requires a TrailblazerWorldContext before simulation*");
        navigator.Steering.Should().BeNull();
        navigator.Motor.Should().BeNull();
        navigator.Turning.Should().BeNull();
    }

    private static TestNavigator CreateNavigator(
        Vector3d position,
        FixedQuaternion? rotation = null,
        NavigationAgentProfile? profile = null,
        TrailblazerWorldContext? context = null)
    {
        var navigator = new TestNavigator(context ?? TestWorld.Context);
        navigator.Setup(position, profile ?? PathTestFactory.DefaultNavigationProfile, rotation: rotation);
        navigator.Initialize(new TrekCondition()
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero,
            GroundState = new GroundCondition()
        });
        return navigator;
    }

    private sealed class NavigatorClimbResolver : IClimbAffordanceResolver
    {
        public Action? OnResolve { get; init; }

        public bool TryResolveClimbAffordance(
            TrekRequest request,
            TransitState currentState,
            out ClimbAffordanceSnapshot snapshot)
        {
            OnResolve?.Invoke();
            snapshot = new ClimbAffordanceSnapshot(
                ClimbAffordanceKind.Surface,
                attachmentPoint: Vector3d.Zero,
                surfaceNormal: Vector3d.Backward,
                upDirection: Vector3d.Up,
                affordanceId: 1);
            return true;
        }
    }

    private static PathQuery CreateSurfaceQuery(
        Vector3d start,
        Vector3d end,
        NavigationAgentProfile profile,
        PathAlgorithm algorithm = PathAlgorithm.AStar,
        string? mapId = null,
        bool allowTransitions = false, Fixed64? arrivalRadius = null) => new(
            new NavigationEndpoint(start, mapId),
            new NavigationEndpoint(end, mapId),
            profile,
            new NavigationAreaPolicyKey("navigator-test", 1),
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid),
            algorithm,
            new NavigationWorkBudget(4096, 4096, 4096, 4096, 4096, 0, 0, 0, 0, 0, 0),
            allowTransitions, arrivalRadius: arrivalRadius);

    private static PathQuery WithRayBudget(PathQuery query) => new(
        query.Start,
        query.End,
        query.Agent,
        query.AreaPolicy,
        query.Traversal,
        query.Algorithm,
        new NavigationWorkBudget(
            4096,
            4096,
            4096,
            4096,
            4096,
            0,
            0,
            0,
            4096,
            4096,
            0),
        query.AllowTransitions,
        query.FlowField);

    internal static (Vector3d Start, Vector3d Middle, Vector3d End) PublishGraphLine(
        int bakeVersion,
        long publicationSequence = 1,
        TrailblazerWorldContext? context = null,
        Fixed64 middleEnterCost = default,
        bool blockEnd = false,
        TraversalMedia media = TraversalMedia.Solid)
    {
        context ??= TestWorld.Context;
        var configuration = new GridConfiguration(
            new Vector3d(-4, -4, -4),
            new Vector3d(8, 8, 8));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        var cell = new NavigationCell(
            media,
            TraversalCapability.None,
            default,
            Fixed64.Zero,
            (Fixed64)4,
            (Fixed64)4);
        var startIndex = new VoxelIndex(4, 4, 4);
        var middleIndex = new VoxelIndex(5, 4, 4);
        var endIndex = new VoxelIndex(6, 4, 4);
        var builder = new NavigationMapBuilder("navigator-graph", binding)
            .AddCell(startIndex, cell)
            .AddCell(middleIndex, new NavigationCell(
                cell.Media,
                cell.RequiredCapabilities,
                cell.Area,
                middleEnterCost,
                cell.RadiusClearance,
                cell.HeightClearance,
                cell.Flags));
        if (!blockEnd)
            builder.AddCell(endIndex, cell);
        NavigationMap map = builder.Build();
        var mapOperation = new NavigationMapCommitOperation(
            new PreparedNavigationMap(map, bakeVersion),
            OverlayReplacementPolicy.Clear,
            publicationSequence,
            context.FrameCount + 1);
        context.Pathing.Admit(mapOperation).Should().BeTrue();

        if (bakeVersion == 1)
        {
            var policy = new NavigationAreaPolicy(
                new NavigationAreaPolicyKey("navigator-test", 1),
                new[] { new NavigationAreaRule(true, Fixed64.Zero) });
            var policyOperation = new NavigationAreaPolicyCommitOperation(
                policy,
                publicationSequence: publicationSequence + 1,
                effectiveFrame: context.FrameCount + 1);
            context.Pathing.Admit(policyOperation).Should().BeTrue();
        }

        context.Simulate();
        mapOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);

        return (
            GetGraphFoot(binding, startIndex),
            GetGraphFoot(binding, middleIndex),
            GetGraphFoot(binding, endIndex));
    }

    private static (Vector3d Start, Vector3d End, NavigationAreaId OverlayArea)
        PublishOverlayBackedGraph(TrailblazerWorldContext context)
    {
        var configuration = new GridConfiguration(
            new Vector3d(-4, -4, -4),
            new Vector3d(8, 8, 8));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        context.World.TryAddGrid(configuration, out _).Should().BeTrue();
        var startIndex = new VoxelIndex(4, 4, 4);
        var firstTurnIndex = new VoxelIndex(4, 4, 5);
        var secondTurnIndex = new VoxelIndex(5, 4, 5);
        var endIndex = new VoxelIndex(6, 4, 5);
        var baseCell = new NavigationCell(
            TraversalMedia.Solid,
            TraversalCapability.None,
            default,
            Fixed64.Zero,
            (Fixed64)4,
            (Fixed64)4);
        var overlayArea = new NavigationAreaId(1);
        var overlayCell = new NavigationCell(
            TraversalMedia.Solid,
            TraversalCapability.None,
            overlayArea,
            Fixed64.Zero,
            (Fixed64)4,
            (Fixed64)4);
        NavigationMap map = new NavigationMapBuilder("navigator-overlay-restore", binding)
            .AddCell(firstTurnIndex, baseCell)
            .AddCell(secondTurnIndex, baseCell)
            .AddCell(endIndex, baseCell)
            .Build();
        var policy = new NavigationAreaPolicy(
            new NavigationAreaPolicyKey("navigator-test", 1),
            new[]
            {
                new NavigationAreaRule(true, Fixed64.Zero),
                new NavigationAreaRule(true, Fixed64.Zero)
            });
        GuidedPathTestScene.PublishMapAndPolicy(
            context,
            map,
            bakeVersion: 1,
            OverlayReplacementPolicy.Clear,
            mapSequence: 1,
            policy,
            policySequence: 2);
        var overlay = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(
                new NavigationOverlayTransaction(
                    new[]
                    {
                        new NavigationMapOverlayDelta(
                            "navigator-overlay-restore",
                            new[]
                            {
                                NavigationCellOverlayOperation.Set(startIndex, overlayCell)
                            })
                    })),
            operationSequence: 3,
            effectiveFrame: context.FrameCount + 1);
        context.Pathing.Admit(overlay).Should().BeTrue();
        GuidedPathTestScene.AdvanceUntilApplied(context, overlay.Receipt);

        return (
            GetGraphFoot(binding, startIndex),
            GetGraphFoot(binding, endIndex),
            overlayArea);
    }

    private static (Vector3d Start, Vector3d End, Vector3d SourceAction) PublishTransitionGraph(
        bool includeOrdinaryApproachEdge = false,
        Fixed64 sourceActionOffset = default,
        bool includeGasContinuation = false,
        bool solidExit = false)
    {
        var configuration = new GridConfiguration(
            new Vector3d(-4, -4, -4),
            new Vector3d(8, 8, 8));
        configuration.TryNormalize(out NormalizedGridConfiguration binding).Should().BeTrue();
        var sourceIndex = new VoxelIndex(4, 4, 4);
        // A gap keeps the solid landing from becoming an ordinary adjacent walk.
        var destinationIndex = new VoxelIndex(solidExit ? 6 : 5, 4, 4);
        var continuationIndex = new VoxelIndex(6, 4, 4);
        var approachIndex = new VoxelIndex(3, 4, 4);
        var sourceCell = new NavigationCell(
            TraversalMedia.Solid,
            TraversalCapability.None,
            default,
            Fixed64.Zero,
            (Fixed64)4,
            (Fixed64)4);
        var destinationCell = new NavigationCell(
            solidExit ? TraversalMedia.Solid : TraversalMedia.Gas,
            TraversalCapability.None,
            default,
            Fixed64.Zero,
            (Fixed64)4,
            (Fixed64)4);
        Vector3d sourceFoot = GetGraphFoot(binding, sourceIndex);
        Vector3d sourceAction = sourceFoot + Vector3d.Right * sourceActionOffset;
        var transition = new TraversalTransitionDefinition(
            "climb-out",
            TraversalTransitionType.Climb,
            sourceIndex,
            TraversalMedium.Solid,
            new NavigationCellAddress("navigator-transition", destinationIndex),
            solidExit ? TraversalMedium.Solid : TraversalMedium.Gas,
            actionCost: Fixed64.One,
            locomotionHints: TraversalTransitionLocomotionHints.RequestClimb
                | TraversalTransitionLocomotionHints.PreserveClimbAfterCompletion,
            sourcePointOverride: sourceAction,
            hasSourcePointOverride: sourceActionOffset != Fixed64.Zero);
        var builder = new NavigationMapBuilder("navigator-transition", binding);
        if (includeOrdinaryApproachEdge)
            builder.AddCell(approachIndex, sourceCell);
        builder.AddCell(sourceIndex, sourceCell)
            .AddCell(destinationIndex, destinationCell)
            .AddTransition(transition);
        if (includeGasContinuation)
            builder.AddCell(continuationIndex, destinationCell);
        NavigationMap map = builder.Build();
        var mapOperation = new NavigationMapCommitOperation(
            new PreparedNavigationMap(map, bakeVersion: 1),
            OverlayReplacementPolicy.Clear,
            1,
            TestWorld.Context.FrameCount + 1);
        var policy = new NavigationAreaPolicy(
            new NavigationAreaPolicyKey("navigator-test", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        var policyOperation = new NavigationAreaPolicyCommitOperation(
            policy,
            publicationSequence: 2,
            effectiveFrame: TestWorld.Context.FrameCount + 1);
        TestWorld.Context.Pathing.Admit(mapOperation).Should().BeTrue();
        TestWorld.Context.Pathing.Admit(policyOperation).Should().BeTrue();
        TestWorld.Context.Simulate();
        mapOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        policyOperation.Receipt.Status.Should().Be(NavigationOperationStatus.Applied);
        return (
            GetGraphFoot(binding, includeOrdinaryApproachEdge ? approachIndex : sourceIndex),
            GetGraphFoot(
                binding,
                includeGasContinuation ? continuationIndex : destinationIndex),
            sourceAction);
    }

    private static TrailblazerWorldContextSettings CreateSettings(
        GuideSampleWorkBudget guideSampleBudget,
        int? navigationAreaCount = null)
    {
        TrailblazerWorldContextSettings defaults = TrailblazerWorldContextSettings.Default;
        return new TrailblazerWorldContextSettings(
            defaults.OperationLimits,
            defaults.MaintenanceBudget,
            guideSampleBudget,
            defaults.MovementGroupPadding,
            defaults.MaxIngressEntries,
            defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots,
            defaults.MaxActiveSnapshotBytes,
            defaults.MaxRetiredSnapshots,
            defaults.MaxRetiredSnapshotBytes,
            defaults.MaxPersistentGraphPages,
            defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots,
            navigationAreaCount ?? defaults.NavigationAreaCount,
            defaults.MaxAreaPolicies,
            defaults.MaxAreaRulesPerPolicy,
            defaults.MaxAreaRules,
            defaults.MaxConcurrentSnapshotLeases,
            defaults.QueryLimits);
    }

    private static Vector3d GetGraphFoot(
        NormalizedGridConfiguration binding,
        VoxelIndex index)
    {
        binding.TryGetCellPrism(index, out GridCellPrism prism).Should().BeTrue();
        return new Vector3d(prism.Center.X, prism.VerticalMin, prism.Center.Z);
    }

    private static VoxelIndex FindHexCellWithNeighbor(
        NormalizedGridConfiguration binding,
        HexDirection direction)
    {
        VoxelIndex offset = HexDirectionUtility.GetOffset(direction);
        for (int q = 1; q < binding.Width - 1; q++)
        {
            for (int r = 1; r < binding.Length - 1; r++)
            {
                var source = new VoxelIndex(q, 0, r);
                var target = new VoxelIndex(
                    source.x + offset.x,
                    source.y + offset.y,
                    source.z + offset.z);
                if (binding.IsValidIndex(source) && binding.IsValidIndex(target))
                    return source;
            }
        }

        throw new InvalidOperationException("The test configuration has no hex pair.");
    }

}
