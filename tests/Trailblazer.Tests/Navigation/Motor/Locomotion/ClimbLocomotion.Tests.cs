using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public sealed class ClimbLocomotionTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }


    [Fact]
    public void ClimbLocomotion_ShouldClearTransientState_WhenDisabled()
    {
        var locomotion = new ClimbLocomotion
        {
            IsClimbing = true,
            IsMantling = true,
            ActiveClimbKind = ClimbAffordanceKind.Surface,
            AttachmentId = 7,
            AttachmentPoint = new Vector3d(1, 2, 3),
            AttachedSurfaceNormal = Vector3d.Backward,
            AttachedUpDirection = Vector3d.Up
        };

        locomotion.IsEnabled = false;

        locomotion.IsClimbing.Should().BeFalse();
        locomotion.IsMantling.Should().BeFalse();
        locomotion.ActiveClimbKind.Should().Be(ClimbAffordanceKind.None);
        locomotion.AttachmentId.Should().BeNull();
        locomotion.AttachmentPoint.Should().Be(Vector3d.Zero);
        locomotion.AttachedSurfaceNormal.Should().Be(Vector3d.Zero);
        locomotion.AttachedUpDirection.Should().Be(Vector3d.Zero);
    }

    [Fact]
    public void ClimbLocomotion_ReaffirmingEnabledState_ShouldPreserveActiveAttachment()
    {
        var locomotion = new ClimbLocomotion
        {
            IsClimbing = true,
            AttachmentId = 7,
            AttachmentPoint = new Vector3d(1, 2, 3)
        };

        locomotion.IsEnabled = true;

        locomotion.IsClimbing.Should().BeTrue();
        locomotion.AttachmentId.Should().Be(7);
        locomotion.AttachmentPoint.Should().Be(new Vector3d(1, 2, 3));
    }

    [Fact]
    public void CreateActiveMantleState_ShouldUseAttachmentPoint_WhenNoMantleTargetExists()
    {
        var locomotion = new ClimbLocomotion
        {
            ActiveClimbKind = ClimbAffordanceKind.Surface,
            AttachmentPoint = new Vector3d(2, 3, 4),
            MantleTargetPosition = null
        };

        ActiveMantleState state = locomotion.CreateActiveMantleState();

        state.MantleTargetPosition.Should().Be(locomotion.AttachmentPoint);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void ClimbLocomotion_Serialization_ShouldRoundTripRuntimeState(bool useMemoryPack)
    {
        var source = new ClimbLocomotion
        {
            CanClimb = false,
            MaxClimbSpeed = (Fixed64)2,
            MaxClimbAcceleration = (Fixed64)9,
            GravityCompensationWhileClimbing = (Fixed64)0.75f,
            ClimbStartTolerance = (Fixed64)0.25f,
            AllowLateralTraverse = false,
            ValidateActiveMantleWithHost = true,
            IsClimbing = true,
            IsMantling = true,
            ActiveClimbKind = ClimbAffordanceKind.Ledge,
            AttachmentId = 12,
            AttachmentPoint = new Vector3d(3, 4, 5),
            AttachedSurfaceNormal = Vector3d.Left,
            AttachedUpDirection = Vector3d.Up,
            ActiveAllowMantle = true,
            MantleTargetPosition = new Vector3d(4, 5, 6)
        };

        var target = new ClimbLocomotion();
        SerializationUtility.PopulateRecord(target, SerializationUtility.SerializeRecord(source, useMemoryPack), useMemoryPack);

        target.CanClimb.Should().BeFalse();
        target.MaxClimbSpeed.Should().Be((Fixed64)2);
        target.MaxClimbAcceleration.Should().Be((Fixed64)9);
        target.GravityCompensationWhileClimbing.Should().Be((Fixed64)0.75f);
        target.ClimbStartTolerance.Should().Be((Fixed64)0.25f);
        target.AllowLateralTraverse.Should().BeFalse();
        target.ValidateActiveMantleWithHost.Should().BeTrue();
        target.IsClimbing.Should().BeTrue();
        target.IsMantling.Should().BeTrue();
        target.ActiveClimbKind.Should().Be(ClimbAffordanceKind.Ledge);
        target.AttachmentId.Should().Be(12);
        target.AttachmentPoint.Should().Be(new Vector3d(3, 4, 5));
        target.AttachedSurfaceNormal.Should().Be(Vector3d.Left);
        target.AttachedUpDirection.Should().Be(Vector3d.Up);
        target.ActiveAllowMantle.Should().BeTrue();
        target.MantleTargetPosition.Should().Be(new Vector3d(4, 5, 6));
    }

    [Fact]
    public void ClimbAffordanceSnapshot_Constructor_ShouldSetAllFields()
    {
        var snapshot = new ClimbAffordanceSnapshot(
            kind: ClimbAffordanceKind.Ladder,
            attachmentPoint: new Vector3d(1, 2, 3),
            surfaceNormal: Vector3d.Backward,
            upDirection: Vector3d.Up,
            affordanceId: 42,
            canStartClimb: false,
            canContinueClimb: true,
            allowLateralTraverse: false,
            allowDescent: false,
            allowMantle: true,
            allowDetachJump: false,
            mantleTargetPosition: new Vector3d(8, 9, 10));

        snapshot.Kind.Should().Be(ClimbAffordanceKind.Ladder);
        snapshot.AttachmentPoint.Should().Be(new Vector3d(1, 2, 3));
        snapshot.SurfaceNormal.Should().Be(Vector3d.Backward);
        snapshot.UpDirection.Should().Be(Vector3d.Up);
        snapshot.AffordanceId.Should().Be(42);
        snapshot.CanStartClimb.Should().BeFalse();
        snapshot.CanContinueClimb.Should().BeTrue();
        snapshot.AllowLateralTraverse.Should().BeFalse();
        snapshot.AllowDescent.Should().BeFalse();
        snapshot.AllowMantle.Should().BeTrue();
        snapshot.AllowDetachJump.Should().BeFalse();
        snapshot.MantleTargetPosition.Should().Be(new Vector3d(8, 9, 10));
    }

    [Fact]
    public void ClimbResolver_AndEvents_ShouldAllowHostOwnedClimbNotifications()
    {
        var motor = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid).Motor;
        var resolver = new StaticClimbResolver();
        bool started = false;
        bool stopped = false;
        bool mantled = false;
        bool slipped = false;

        motor.Handler.Climb!.ClimbResolver = resolver;
        motor.Events.OnStartClimb = _ => started = true;
        motor.Events.OnStopClimb = () => stopped = true;
        motor.Events.OnStartMantle = () => mantled = true;
        motor.Events.OnClimbSlip = () => slipped = true;

        bool resolved = motor.Handler.Climb!.ClimbResolver!.TryResolveClimbAffordance(
            new TrekRequest { IsRequestingClimb = true },
            motor.CurrentState,
            out ClimbAffordanceSnapshot snapshot);

        resolved.Should().BeTrue();
        snapshot.Kind.Should().Be(ClimbAffordanceKind.Surface);
        motor.Events.OnStartClimb!(snapshot);
        motor.Events.OnStopClimb!();
        motor.Events.OnStartMantle!();
        motor.Events.OnClimbSlip!();

        started.Should().BeTrue();
        stopped.Should().BeTrue();
        mantled.Should().BeTrue();
        slipped.Should().BeTrue();
    }

    [Fact]
    public void Given_LadderAffordance_When_ClimbRequested_Then_AttachesAndMovesUp()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot()
        };
        int startedCount = 0;

        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnStartClimb = _ => startedCount++;
        agent.Motor.Handler.Climb!.MaxClimbSpeed = (Fixed64)3;

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Up;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingClimb = true;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Motor.IsFalling.Should().BeFalse();
        agent.Position.Y.Should().BeGreaterThan(Fixed64.Zero);
        startedCount.Should().Be(1);
    }

    [Fact]
    public void ReleasingGripChecksFlightPermissionAfterTheHostCallback()
    {
        var agent = CreateClimbingAgent(new Vector3d(0, 10, 0));
        var motor = agent.Motor;
        motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver { Snapshot = CreateLadderSnapshot() };
        motor.Handler.Fly!.CanFly = true;
        SimulateClimbFrame(agent, Vector3d.Zero, TrekRate.Stationary);
        Assert.True(motor.IsClimbing);

        var prior = agent.Position.Y;
        motor.Events.OnStopClimb = () => motor.Handler.Fly.CanFly = false;
        TestWorld.Context.Simulate();
        agent.FrameRequest.IsRequestingClimb = false;
        agent.FrameRequest.IsRequestingFlight = true;
        agent.Simulate();

        Assert.False(motor.IsClimbing);
        Assert.False(motor.IsFlying);
        Assert.True(agent.Position.Y < prior);
    }

    [Fact]
    public void Given_ActiveClimb_When_AffordanceRemainsValid_Then_ContinuesWithoutRestarting()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot()
        };
        int startedCount = 0;

        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnStartClimb = _ => startedCount++;
        agent.Motor.Handler.Climb!.MaxClimbSpeed = (Fixed64)3;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        Fixed64 firstHeight = agent.Position.Y;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Position.Y.Should().BeGreaterThan(firstHeight);
        startedCount.Should().Be(1);
    }

    [Fact]
    public void Given_SurfaceAffordance_When_LateralTraverseAllowed_Then_MovesAcrossSurface()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: true)
        };
        agent.Motor.Handler.Climb!.MaxClimbSpeed = (Fixed64)3;

        SimulateClimbFrame(agent, Vector3d.Right, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Position.X.Should().BeGreaterThan(Fixed64.Zero);
        agent.Position.Y.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void Given_SurfaceAffordance_When_LateralTraverseDisallowed_Then_DoesNotMoveSideways()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: false)
        };
        agent.Motor.Handler.Climb!.MaxClimbSpeed = (Fixed64)3;

        SimulateClimbFrame(agent, Vector3d.Right, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Position.X.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void Given_ContinuousSurfaceSnapshots_When_NormalsAndAttachmentShift_Then_ClimbContinues()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: true)
        };
        int startedCount = 0;
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnStartClimb = _ => startedCount++;
        agent.Motor.Handler.Climb!.MaxClimbSpeed = (Fixed64)3;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        resolver.Snapshot = CreateSurfaceSnapshot(
            allowLateralTraverse: true,
            attachmentPoint: new Vector3d(Fixed64.Zero, (Fixed64)0.25f, Fixed64.Zero),
            surfaceNormal: new Vector3d((Fixed64)0.25f, Fixed64.Zero, -Fixed64.One).Normalized,
            upDirection: new Vector3d((Fixed64)0.1f, Fixed64.One, Fixed64.Zero).Normalized,
            affordanceId: null);

        SimulateClimbFrame(agent, Vector3d.Up + Vector3d.Right, TrekRate.Fast);

        resolver.Snapshot = CreateSurfaceSnapshot(
            allowLateralTraverse: true,
            attachmentPoint: new Vector3d((Fixed64)0.2f, (Fixed64)0.45f, Fixed64.Zero),
            surfaceNormal: new Vector3d((Fixed64)0.4f, Fixed64.Zero, -Fixed64.One).Normalized,
            upDirection: new Vector3d((Fixed64)0.15f, Fixed64.One, Fixed64.Zero).Normalized,
            affordanceId: null);

        SimulateClimbFrame(agent, Vector3d.Up + Vector3d.Right, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Position.Y.Should().BeGreaterThan(Fixed64.Zero);
        agent.Position.X.Should().BeGreaterThan(Fixed64.Zero);
        startedCount.Should().Be(1);
    }

    [Fact]
    public void Given_LadderAffordance_When_DescentDisallowed_Then_DoesNotMoveDown()
    {
        var agent = CreateClimbingAgent(startPosition: new Vector3d(0, 2, 0));
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot(allowDescent: false)
        };
        agent.Motor.Handler.Climb!.MaxClimbSpeed = (Fixed64)3;

        SimulateClimbFrame(agent, Vector3d.Down, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Position.Y.Should().Be((Fixed64)2);
    }

    [Fact]
    public void Given_ContinuousSurfaceSnapshots_When_SurfaceFlipsAway_Then_SlipsAndStops()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: true, affordanceId: null)
        };
        int slipCount = 0;
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnClimbSlip = () => slipCount++;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        resolver.Snapshot = CreateSurfaceSnapshot(
            allowLateralTraverse: true,
            attachmentPoint: new Vector3d(Fixed64.Zero, (Fixed64)0.2f, Fixed64.Zero),
            surfaceNormal: Vector3d.Forward,
            upDirection: Vector3d.Up,
            affordanceId: null);

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeFalse();
        slipCount.Should().Be(1);
    }

    [Fact]
    public void Given_SnapshotDisallowsStart_When_ClimbRequested_Then_DoesNotAttach()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot(canStartClimb: false)
        };

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeFalse();
        agent.Position.Y.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void Given_ActiveClimb_When_SnapshotDisallowsContinuation_Then_SlipsAndStops()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: true)
        };
        int slipCount = 0;
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnClimbSlip = () => slipCount++;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        resolver.Snapshot = CreateSurfaceSnapshot(
            allowLateralTraverse: true,
            canContinueClimb: false);

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeFalse();
        slipCount.Should().Be(1);
    }

    [Fact]
    public void Given_FallingAgent_When_ClimbAttaches_Then_GravityAndFallAreSuppressed()
    {
        var agent = MockMotorAgentTestFactory.CreateFallingAgent(startVelocity: new Vector3d(0, -4, 0));
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = new ClimbAffordanceSnapshot(
                ClimbAffordanceKind.Ladder,
                Vector3d.Zero,
                Vector3d.Backward,
                Vector3d.Up,
                affordanceId: 1,
                allowDetachJump: false)
        };

        TestWorld.Context.Simulate();
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = true;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Motor.IsFalling.Should().BeFalse();
        agent.Position.Y.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void Given_ActiveClimb_When_RequestStopsInGas_Then_DetachesIntoFall()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: true)
        };

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        agent.Motor.IsFalling.Should().BeTrue();
    }

    [Fact]
    public void Given_ActiveClimb_When_RequestStops_Then_DetachesAndRaisesStopEvent()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot()
        };
        int stoppedCount = 0;
        int slippedCount = 0;
        agent.Motor.Events.OnStopClimb = () => stoppedCount++;
        agent.Motor.Events.OnClimbSlip = () => slippedCount++;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Up;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        stoppedCount.Should().Be(1);
        slippedCount.Should().Be(0);
    }

    [Theory]
    [InlineData(TraversalMedium.Liquid)]
    [InlineData(TraversalMedium.Unknown)]
    public void Given_ActiveClimb_When_HostLosesClimbableTraversal_Then_DetachesWithoutSlip(
        TraversalMedium medium)
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot()
        };
        int stoppedCount = 0;
        int slippedCount = 0;
        agent.Motor.Events.OnStopClimb = () => stoppedCount++;
        agent.Motor.Events.OnClimbSlip = () => slippedCount++;
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.FrameCondition.Medium = medium;
        agent.FrameCondition.SurfaceLevel = Fixed64.One;
        agent.FrameCondition.GroundState = null;
        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Up;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingClimb = true;
        agent.Simulate();

        agent.Motor.CurrentState.Medium.Should().Be(medium);
        agent.Motor.IsClimbing.Should().BeFalse();
        stoppedCount.Should().Be(1);
        slippedCount.Should().Be(0);
    }

    [Fact]
    public void Given_ActiveClimb_When_AffordanceDisappears_Then_SlipsAndStops()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot()
        };
        int stoppedCount = 0;
        int slippedCount = 0;
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnStopClimb = () => stoppedCount++;
        agent.Motor.Events.OnClimbSlip = () => slippedCount++;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        resolver.Resolve = false;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeFalse();
        stoppedCount.Should().Be(1);
        slippedCount.Should().Be(1);
    }

    [Fact]
    public void Given_LedgeAffordance_When_MovingUp_Then_StartsMantle()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLedgeSnapshot()
        };
        int mantleCount = 0;
        agent.Motor.Events.OnStartMantle = () => mantleCount++;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.Handler.Climb!.IsMantling.Should().BeTrue();
        agent.Motor.Handler.Climb.MantleTargetPosition.Should().Be(new Vector3d(0, 2, 0));
        mantleCount.Should().Be(1);
    }

    [Fact]
    public void Given_ActiveMantle_When_HostTransitionsToSolid_Then_CompletesMantleAndStopsClimbing()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLedgeSnapshot()
        };

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.FrameCondition.Medium = TraversalMedium.Solid;
        agent.FrameCondition.SurfaceLevel = agent.Position.Y;
        agent.FrameCondition.GroundState = new GroundCondition();
        agent.Motor.SyncTraversalState(agent.FrameCondition);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        agent.Motor.Handler.Climb!.IsMantling.Should().BeFalse();
    }

    [Theory]
    [InlineData(TraversalMedium.Unknown)]
    [InlineData(TraversalMedium.Liquid)]
    public void Given_ActiveMantle_When_TraversalBecomesUnsupported_Then_SlipsAndStops(
        TraversalMedium medium)
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLedgeSnapshot()
        };
        int slipCount = 0;
        agent.Motor.Events.OnClimbSlip = () => slipCount++;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.FrameCondition.Medium = medium;
        agent.FrameCondition.SurfaceLevel = (Fixed64)10;
        agent.FrameCondition.GroundState = null;

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        slipCount.Should().Be(1);
    }

    [Fact]
    public void Given_ActiveMantleValidationDisabled_When_ValidatorWouldCancel_Then_DefaultMantlePathContinues()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MantleValidatingClimbResolver
        {
            Snapshot = CreateLedgeSnapshot(),
            ValidationSnapshot = MantleValidationSnapshot.Cancel
        };
        int slipCount = 0;
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnClimbSlip = () => slipCount++;
        agent.Motor.Handler.Climb!.ValidateActiveMantleWithHost = false;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.Handler.Climb!.IsMantling.Should().BeTrue();
        agent.Motor.IsClimbing.Should().BeTrue();
        resolver.ValidationCallCount.Should().Be(0);
        slipCount.Should().Be(0);
    }

    [Fact]
    public void Given_ActiveMantleValidationEnabled_When_ValidatorCancels_Then_SlipsAndStops()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MantleValidatingClimbResolver
        {
            Snapshot = CreateLedgeSnapshot(),
            ValidationSnapshot = MantleValidationSnapshot.Cancel
        };
        int slipCount = 0;
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnClimbSlip = () => slipCount++;
        agent.Motor.Handler.Climb!.ValidateActiveMantleWithHost = true;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        resolver.ValidationCallCount.Should().Be(1);
        slipCount.Should().Be(1);
    }

    [Fact]
    public void Given_ActiveMantleValidationEnabled_When_ValidatorAllows_Then_MantleContinues()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MantleValidatingClimbResolver
        {
            Snapshot = CreateLedgeSnapshot(),
            ValidationSnapshot = MantleValidationSnapshot.Continue
        };
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Handler.Climb!.ValidateActiveMantleWithHost = true;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.Handler.Climb!.IsMantling.Should().BeTrue();
        agent.Motor.IsClimbing.Should().BeTrue();
        resolver.ValidationCallCount.Should().Be(2);
        resolver.LastActiveMantle.Kind.Should().Be(ClimbAffordanceKind.Ledge);
        resolver.LastActiveMantle.AffordanceId.Should().Be(3);
        resolver.LastActiveMantle.AttachmentPoint.Should().Be(Vector3d.Zero);
        resolver.LastActiveMantle.SurfaceNormal.Should().Be(Vector3d.Backward);
        resolver.LastActiveMantle.UpDirection.Should().Be(Vector3d.Up);
        resolver.LastActiveMantle.MantleTargetPosition.Should().Be(new Vector3d(0, 2, 0));
    }

    [Fact]
    public void Given_ActiveMantleValidationEnabled_When_HostTransitionsToSolid_Then_CompletesMantleWithoutValidatorSlip()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MantleValidatingClimbResolver
        {
            Snapshot = CreateLedgeSnapshot(),
            ValidationSnapshot = MantleValidationSnapshot.Continue
        };
        int slipCount = 0;
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        agent.Motor.Events.OnClimbSlip = () => slipCount++;
        agent.Motor.Handler.Climb!.ValidateActiveMantleWithHost = true;

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.FrameCondition.Medium = TraversalMedium.Solid;
        agent.FrameCondition.SurfaceLevel = agent.Position.Y;
        agent.FrameCondition.GroundState = new GroundCondition();
        agent.Motor.SyncTraversalState(agent.FrameCondition);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingClimb = false;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        agent.Motor.Handler.Climb!.IsMantling.Should().BeFalse();
        resolver.ValidationCallCount.Should().Be(1);
        slipCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetachRequiresAcceptedTravelAlongTheLaunchAxis(bool horizontal)
    {
        var agent = CreateClimbingAgent();
        var motor = agent.Motor;
        motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver { Snapshot = CreateLadderSnapshot() };
        var jump = TestRequire.NotNull(motor.Handler.Jump);
        jump.PerpendicularJumpAmount = horizontal ? Fixed64.One : Fixed64.Zero;
        SimulateClimbFrame(agent, Vector3d.Zero, TrekRate.Fast);
        TestWorld.Context.LateSimulate();
        int stops = 0, starts = 0;
        motor.Events.OnStopClimb = () =>
        {
            Assert.False(motor.IsClimbing);
            Assert.Equal(1, jump.JumpCount);
            stops++;
        };
        motor.Events.OnStartJump = _ =>
        {
            Assert.Equal(1, stops);
            starts++;
        };
        var request = new TrekRequest { IsRequestingClimb = true, IsRequestingJump = true };

        TestWorld.Context.Simulate();
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.True(horizontal ? step.Z < Fixed64.Zero : step.Y > Fixed64.Zero);
        Assert.True(motor.IsClimbing);
        Assert.Equal((0, 0), (stops, starts));
        // A host correction upward does not move a horizontal jumper away from the ladder.
        var clipped = horizontal ? Vector3d.Up * Fixed64.MinIncrement : Vector3d.Zero;
        motor.FinalizeTraversal(clipped, Vector3d.Zero, agent.Rotation, agent.FrameCondition);
        TestWorld.Context.LateSimulate();
        Assert.True(motor.IsClimbing);
        Assert.Equal(0, jump.JumpCount);
        Assert.Equal((0, 0), (stops, starts));

        TestWorld.Context.Simulate();
        request.Origin = clipped;
        Assert.True(motor.TryTraversal(request, out step, out _, out _));
        motor.FinalizeTraversal(clipped + step, clipped, agent.Rotation, agent.FrameCondition);
        TestWorld.Context.LateSimulate();
        Assert.False(motor.IsClimbing);
        Assert.Equal(1, jump.JumpCount);
        Assert.Equal(!horizontal, jump.IsHoldingJump);
        Assert.Equal((1, 1), (stops, starts));
    }

    [Fact]
    public void RejectedDetachStillLosesGripWhenTheActorEntersWater()
    {
        var agent = CreateClimbingAgent();
        var motor = agent.Motor;
        motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver { Snapshot = CreateLadderSnapshot() };
        SimulateClimbFrame(agent, Vector3d.Zero, TrekRate.Fast);
        TestWorld.Context.LateSimulate();
        int stops = 0, starts = 0;
        motor.Events.OnStopClimb = () => stops++;
        motor.Events.OnStartJump = _ => starts++;

        TestWorld.Context.Simulate();
        var request = new TrekRequest { IsRequestingClimb = true, IsRequestingJump = true };
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.True(step.Y > Fixed64.Zero);
        motor.FinalizeTraversal(default, default, agent.Rotation, new TrekCondition { Medium = TraversalMedium.Liquid });
        TestWorld.Context.LateSimulate();
        Assert.False(motor.IsClimbing);
        Assert.Equal((1, 0), (stops, starts));
        Assert.True(motor.Handler.Jump!.CanJump);
    }

    [Fact]
    public void Given_LedgeAffordance_When_JumpRequested_Then_DetachesWithJumpImpulse()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLedgeSnapshot(allowDetachJump: true)
        };

        SimulateClimbFrame(agent, Vector3d.Zero, TrekRate.Fast);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingClimb = true;
        agent.FrameRequest.IsRequestingJump = true;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        agent.Motor.IsJumping.Should().BeTrue();
        agent.Position.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void Given_ParallelClimbAxes_When_LateralMovementRequested_Then_UsesDeterministicRightFallback()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(
                allowLateralTraverse: true,
                surfaceNormal: Vector3d.Up,
                upDirection: Vector3d.Up)
        };

        SimulateClimbFrame(agent, Vector3d.Right, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Position.X.Should().BeGreaterThan(Fixed64.Zero);
        agent.Position.Y.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void Given_ActiveMantleWithoutTarget_When_Simulated_Then_HoldsPosition()
    {
        var agent = CreateClimbingAgent(new Vector3d(0, 2, 0));
        ClimbLocomotion climb = agent.Motor.Handler.Climb!;
        climb.IsClimbing = true;
        climb.IsMantling = true;
        climb.MantleTargetPosition = null;
        Vector3d originalPosition = agent.Position;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Position.Should().Be(originalPosition);
        climb.IsClimbing.Should().BeTrue();
        climb.IsMantling.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Given_ActiveMantleAtOrWithinTolerance_When_Simulated_Then_CompletesWithoutOvershoot(
        int targetKind)
    {
        var agent = CreateClimbingAgent(new Vector3d(0, 2, 0));
        ClimbLocomotion climb = agent.Motor.Handler.Climb!;
        climb.IsClimbing = true;
        climb.IsMantling = true;
        climb.ClimbStartTolerance = Fixed64.Half;
        climb.MantleTargetPosition = targetKind == 0
            ? agent.Position
            : agent.Position + Vector3d.Up * Fixed64.Quarter;
        Vector3d originalPosition = agent.Position;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Position.Should().Be(originalPosition);
        climb.IsClimbing.Should().BeFalse();
        climb.IsMantling.Should().BeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Given_ActiveClimb_When_ARequiredMantleInputIsMissing_Then_ClimbContinues(
        int missingInput)
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot()
        };
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        ClimbAffordanceKind kind = missingInput == 0
            ? ClimbAffordanceKind.Surface
            : ClimbAffordanceKind.Ledge;
        bool allowMantle = missingInput != 1;
        Vector3d? target = missingInput == 2
            ? null
            : new Vector3d(0, 2, 0);
        resolver.Snapshot = new ClimbAffordanceSnapshot(
            kind,
            Vector3d.Zero,
            Vector3d.Backward,
            Vector3d.Up,
            affordanceId: 1,
            canContinueClimb: true,
            allowMantle: allowMantle,
            mantleTargetPosition: target);

        SimulateClimbFrame(
            agent,
            Vector3d.Up,
            missingInput == 3 ? TrekRate.Stationary : TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Motor.Handler.Climb.IsMantling.Should().BeFalse();
    }

    [Fact]
    public void Given_ActiveMantleValidationWithoutValidatorInterface_When_Simulated_Then_Continues()
    {
        var agent = CreateClimbingAgent();
        ClimbLocomotion climb = agent.Motor.Handler.Climb!;
        climb.IsClimbing = true;
        climb.IsMantling = true;
        climb.MantleTargetPosition = new Vector3d(0, 3, 0);
        climb.ValidateActiveMantleWithHost = true;
        climb.ClimbResolver = new MutableClimbResolver();

        TestWorld.Context.Simulate();
        agent.Simulate();

        climb.IsClimbing.Should().BeTrue();
        climb.IsMantling.Should().BeTrue();
        agent.Position.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void Given_ActiveMantleValidatorCannotResolve_When_Simulated_Then_SlipsAndStops()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MantleValidatingClimbResolver
        {
            ValidationResolve = false
        };
        ClimbLocomotion climb = agent.Motor.Handler.Climb!;
        climb.IsClimbing = true;
        climb.IsMantling = true;
        climb.MantleTargetPosition = new Vector3d(0, 3, 0);
        climb.ValidateActiveMantleWithHost = true;
        climb.ClimbResolver = resolver;
        int slips = 0;
        agent.Motor.Events.OnClimbSlip = () => slips++;

        TestWorld.Context.Simulate();
        agent.Simulate();

        climb.IsClimbing.Should().BeFalse();
        climb.IsMantling.Should().BeFalse();
        resolver.ValidationCallCount.Should().Be(1);
        slips.Should().Be(1);
    }

    [Fact]
    public void Given_UnidentifiedAffordanceChangesKind_When_Climbing_Then_SlipsAndStops()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: true, affordanceId: null)
        };
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        resolver.Snapshot = new ClimbAffordanceSnapshot(
            ClimbAffordanceKind.Ladder,
            Vector3d.Zero,
            Vector3d.Backward,
            Vector3d.Up,
            affordanceId: null);

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeFalse();
    }

    [Fact]
    public void Given_UnidentifiedAffordanceFlipsUpAxis_When_Climbing_Then_SlipsAndStops()
    {
        var agent = CreateClimbingAgent();
        var resolver = new MutableClimbResolver
        {
            Snapshot = CreateSurfaceSnapshot(allowLateralTraverse: true, affordanceId: null)
        };
        agent.Motor.Handler.Climb!.ClimbResolver = resolver;
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        resolver.Snapshot = CreateSurfaceSnapshot(
            allowLateralTraverse: true,
            upDirection: Vector3d.Down,
            affordanceId: null);

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeFalse();
    }

    [Fact]
    public void Given_ClimbDisallowsDetachJump_When_JumpRequested_Then_RemainsAttached()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot(allowDetachJump: false)
        };
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Up;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingClimb = true;
        agent.FrameRequest.IsRequestingJump = true;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Motor.IsJumping.Should().BeFalse();
    }

    [Fact]
    public void Given_CoreAndClimbProfile_When_ClimbStarts_Then_OptionalModuleAbsenceIsSafe()
    {
        LocomotionProfile profile = new LocomotionProfileBuilder(includeOptionalLocomotions: false)
            .WithClimb()
            .Build();
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Gas,
            profile: profile);
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = CreateLadderSnapshot()
        };

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.IsClimbing.Should().BeTrue();
        agent.Motor.Handler.Jump.Should().BeNull();
        agent.Motor.Handler.Fly.Should().BeNull();
        agent.Motor.Handler.Slide.Should().BeNull();
        agent.Position.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void Given_LedgeWithMissingUpAxis_When_MovingUp_Then_StartsMantleUsingWorldUp()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = new ClimbAffordanceSnapshot(
                ClimbAffordanceKind.Ledge,
                Vector3d.Zero,
                Vector3d.Backward,
                Vector3d.Zero,
                affordanceId: 3,
                allowMantle: true,
                mantleTargetPosition: new Vector3d(0, 2, 0))
        };

        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);
        SimulateClimbFrame(agent, Vector3d.Up, TrekRate.Fast);

        agent.Motor.Handler.Climb!.IsMantling.Should().BeTrue();
    }

    [Fact]
    public void Given_ClimbWithMissingAxes_When_DetachJumpRequested_Then_UsesWorldFallbacks()
    {
        var agent = CreateClimbingAgent();
        agent.Motor.Handler.Climb!.ClimbResolver = new MutableClimbResolver
        {
            Snapshot = new ClimbAffordanceSnapshot(
                ClimbAffordanceKind.Ladder,
                Vector3d.Zero,
                Vector3d.Zero,
                Vector3d.Zero,
                affordanceId: 1,
                allowDetachJump: true)
        };
        SimulateClimbFrame(agent, Vector3d.Zero, TrekRate.Fast);
        int jumpEvents = 0;
        agent.Motor.Events.OnStartJump += _ => jumpEvents++;

        TestWorld.Context.Simulate();
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingClimb = true;
        agent.FrameRequest.IsRequestingJump = true;
        agent.Simulate();

        agent.Motor.IsClimbing.Should().BeFalse();
        agent.Motor.IsJumping.Should().BeTrue();
        agent.Motor.Handler.Jump!.FrameJumpDirection.Y.Should().BeGreaterThan(Fixed64.Zero);
        agent.Motor.Handler.Jump.FrameJumpDirection.Z.Should().BeLessThan(Fixed64.Zero);
        jumpEvents.Should().Be(1);
    }

    private static MockMotorAgent CreateClimbingAgent(Vector3d? startPosition = null)
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: startPosition ?? Vector3d.Zero,
            startingMedium: TraversalMedium.Gas);
        Assert.NotNull(agent.Motor.Handler.Climb);
        return agent;
    }

    private static void SimulateClimbFrame(MockMotorAgent agent, Vector3d direction, TrekRate rate)
    {
        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = direction;
        agent.FrameRequest.Rate = rate;
        agent.FrameRequest.IsRequestingClimb = true;
        agent.Simulate();
    }

    private static ClimbAffordanceSnapshot CreateLadderSnapshot(
        bool allowDescent = true,
        bool canStartClimb = true,
        bool canContinueClimb = true,
        bool allowDetachJump = true)
    {
        return new ClimbAffordanceSnapshot(
            kind: ClimbAffordanceKind.Ladder,
            attachmentPoint: Vector3d.Zero,
            surfaceNormal: Vector3d.Backward,
            upDirection: Vector3d.Up,
            affordanceId: 1,
            canStartClimb: canStartClimb,
            canContinueClimb: canContinueClimb,
            allowLateralTraverse: false,
            allowDescent: allowDescent,
            allowDetachJump: allowDetachJump);
    }

    private static ClimbAffordanceSnapshot CreateSurfaceSnapshot(
        bool allowLateralTraverse,
        Vector3d? attachmentPoint = null,
        Vector3d? surfaceNormal = null,
        Vector3d? upDirection = null,
        int? affordanceId = 2,
        bool canStartClimb = true,
        bool canContinueClimb = true)
    {
        return new ClimbAffordanceSnapshot(
            kind: ClimbAffordanceKind.Surface,
            attachmentPoint: attachmentPoint ?? Vector3d.Zero,
            surfaceNormal: surfaceNormal ?? Vector3d.Backward,
            upDirection: upDirection ?? Vector3d.Up,
            affordanceId: affordanceId,
            canStartClimb: canStartClimb,
            canContinueClimb: canContinueClimb,
            allowLateralTraverse: allowLateralTraverse,
            allowDescent: true);
    }

    private static ClimbAffordanceSnapshot CreateLedgeSnapshot(bool allowDetachJump = true)
    {
        return new ClimbAffordanceSnapshot(
            kind: ClimbAffordanceKind.Ledge,
            attachmentPoint: Vector3d.Zero,
            surfaceNormal: Vector3d.Backward,
            upDirection: Vector3d.Up,
            affordanceId: 3,
            allowLateralTraverse: false,
            allowDescent: false,
            allowMantle: true,
            allowDetachJump: allowDetachJump,
            mantleTargetPosition: new Vector3d(0, 2, 0));
    }

    private sealed class StaticClimbResolver : IClimbAffordanceResolver
    {
        public bool TryResolveClimbAffordance(TrekRequest request, TransitState currentState, out ClimbAffordanceSnapshot snapshot)
        {
            request.IsRequestingClimb.Should().BeTrue();
            Assert.NotNull(currentState);
            snapshot = new ClimbAffordanceSnapshot(
                kind: ClimbAffordanceKind.Surface,
                attachmentPoint: new Vector3d(2, 3, 4),
                surfaceNormal: Vector3d.Left,
                upDirection: Vector3d.Up);
            return true;
        }
    }

    private sealed class MutableClimbResolver : IClimbAffordanceResolver
    {
        public bool Resolve = true;

        public ClimbAffordanceSnapshot Snapshot;

        public bool TryResolveClimbAffordance(TrekRequest request, TransitState currentState, out ClimbAffordanceSnapshot snapshot)
        {
            request.IsRequestingClimb.Should().BeTrue();
            Assert.NotNull(currentState);
            snapshot = Snapshot;
            return Resolve;
        }
    }

    private sealed class MantleValidatingClimbResolver : IClimbAffordanceResolver, IActiveMantleValidator
    {
        public bool Resolve = true;

        public ClimbAffordanceSnapshot Snapshot;

        public bool ValidationResolve = true;

        public MantleValidationSnapshot ValidationSnapshot = MantleValidationSnapshot.Continue;

        public int ValidationCallCount;

        public ActiveMantleState LastActiveMantle;

        public bool TryResolveClimbAffordance(TrekRequest request, TransitState currentState, out ClimbAffordanceSnapshot snapshot)
        {
            request.IsRequestingClimb.Should().BeTrue();
            Assert.NotNull(currentState);
            snapshot = Snapshot;
            return Resolve;
        }

        public bool TryValidateActiveMantle(
            TransitState currentState,
            ActiveMantleState activeMantle,
            out MantleValidationSnapshot snapshot)
        {
            Assert.NotNull(currentState);
            ValidationCallCount++;
            LastActiveMantle = activeMantle;
            snapshot = ValidationSnapshot;
            return ValidationResolve;
        }
    }
}
