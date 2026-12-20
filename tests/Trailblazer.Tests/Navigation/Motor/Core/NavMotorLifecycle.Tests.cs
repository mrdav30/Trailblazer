using System;
using Chronicler.Serialization;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public sealed class NavMotorLifecycleTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void WorldResetInvalidatesSpatialTraversalUntilAbort()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var condition = new TrekCondition { Medium = TraversalMedium.Gas };
        var motor = new NavMotor(context, condition);
        context.Simulate();
        Assert.True(motor.TryTraversal(default, out _, out _, out _));
        context.World.Reset();
        Assert.Throws<InvalidOperationException>(() => motor.FinalizeTraversal(
            Vector3d.Right, Vector3d.Zero, FixedQuaternion.Identity, condition));
        Assert.Throws<InvalidOperationException>(() => motor.TryTraversal(default, out _, out _, out _));
        motor.AbortTraversalFrame();
        Assert.True(motor.TryTraversal(default, out _, out _, out _));
        motor.FinalizeTraversal(Vector3d.Zero, Vector3d.Zero, FixedQuaternion.Identity, condition);
        Assert.False(motor.TraversalInProgress);
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void IncompleteProfileCannotReplaceLiveSlots(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(context, new TrekCondition { Medium = TraversalMedium.Gas });
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        motor.SetVelocity(Vector3d.Right);
        var liveMove = motor.Handler.Move;

        foreach (string name in new[] { "Move", "Fall", "Water", "Fly", "Slide", "Jump", "Platform", "Climb" })
            Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Handler", name));
        foreach (int mask in new[] { 0, -1 })
            Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, mask, "Handler", "InstalledKinds"));

        void Reject(object invalid)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, invalid, memoryPack));
            Assert.Same(liveMove, motor.Handler.Move);
            Assert.Equal(Vector3d.Right, liveMove.FrameVelocity);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true, false)]
    [InlineData(true, true)]
#endif
    public void UndefinedContactMediumCannotReplaceLiveSlots(bool memoryPack, bool previous)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(context, new TrekCondition { Medium = TraversalMedium.Gas });
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        var invalid = new TrekCondition { Medium = (TraversalMedium)99 };
        var malformed = previous
            ? SerializationUtility.SetPayloadValue<TrekCondition?>(saved, memoryPack, invalid, "PreviousCondition")
            : SerializationUtility.SetPayloadValue(saved, memoryPack, invalid, "CurrentCondition");
        var liveMove = motor.Handler.Move;

        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, malformed, memoryPack));
        Assert.Same(liveMove, motor.Handler.Move);
        Assert.Equal(TraversalMedium.Gas, motor.CurrentState.Medium);
        Assert.Null(motor.CurrentState.PreviousState);
    }

    [Fact]
    public void InvalidContactCannotReplaceLiveSlots()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(context, new TrekCondition { Medium = TraversalMedium.Gas });
        var saved = SerializationUtility.SerializeRecord(motor, false);
        var malformed = SerializationUtility.SetPayloadValue(saved, false, "invalid", "CurrentCondition");
        var liveMove = motor.Handler.Move;

        Assert.Throws<System.Text.Json.JsonException>(() => SerializationUtility.PopulateRecord(motor, malformed, false));
        Assert.Same(liveMove, motor.Handler.Move);
    }

    [Fact]
    public void FinalizeTraversal_ShouldIgnoreCall_WhenTraversalNotInProgress()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        agent.Motor.SetVelocity(Vector3d.Right);

        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            agent.FrameCondition,
            agent.GetFootPosition());

        agent.Motor.TraversalInProgress.Should().BeFalse();
        agent.Motor.Handler.Move.FrameVelocity.Should().Be(Vector3d.Right);
    }

    [Fact]
    public void GetMaxAcceleration_ShouldThrow_WhenMotorHasNotBeenInitialized()
    {
        var motor = NavMotor.CreateUninitialized(TestWorld.Context);

        motor.Invoking(m => m.GetMaxAcceleration())
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*initialized*");
    }

    [Fact]
    public void TryTraversal_ShouldReturnFalse_WhenMotorHasNotBeenInitialized()
    {
        var motor = NavMotor.CreateUninitialized(TestWorld.Context);
        TrekRequest request = new()
        {
            Origin = Vector3d.Zero,
            FootPosition = Vector3d.Zero,
            Rotation = FixedQuaternion.Identity,
            Direction = Vector3d.Right,
            Rate = TrekRate.Moderate
        };

        motor.TryTraversal(
                request,
                locomotionDisplacement: out Vector3d locomotionDisplacement,
                platformDisplacement: out Vector3d platformDisplacement,
                platformRotationDelta: out FixedQuaternion platformRotationDelta)
            .Should().BeFalse();
        locomotionDisplacement.Should().Be(Vector3d.Zero);
        platformDisplacement.Should().Be(Vector3d.Zero);
        platformRotationDelta.Should().Be(FixedQuaternion.Identity);
    }

    [Fact]
    public void RefreshAndAbortPreserveThePreStepContactUntilTheNextCommit()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var floor = new TrekCondition { Medium = TraversalMedium.Solid, GroundState = new GroundCondition() };
        var pool = new TrekCondition { Medium = TraversalMedium.Liquid };
        var motor = new NavMotor(context, floor);
        var state = motor.CurrentState;
        Assert.Null(state.PreviousState);
        context.Simulate();
        Assert.True(motor.TryTraversal(default, out _, out _, out _));
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, pool);
        context.LateSimulate();
        Assert.Equal(floor, state.PreviousState);
        var snapshot = new TransitState(state.ToTrekCondition(), state.PreviousState);
        pool.SurfaceLevel = Fixed64.One;
        motor.SyncTraversalState(pool);
        motor.SyncTraversalState(pool);
        Assert.Equal(pool, state.ToTrekCondition());
        Assert.Equal(floor, state.PreviousState);
        context.Simulate();
        Assert.True(motor.TryTraversal(default, out _, out _, out _));
        motor.AbortTraversalFrame();
        context.LateSimulate();
        Assert.Equal(floor, state.PreviousState);
        Assert.Equal(pool, state.ToTrekCondition());
        context.Simulate();
        Assert.True(motor.TryTraversal(default, out _, out _, out _));
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, floor);
        context.LateSimulate();
        Assert.Equal(Fixed64.Zero, snapshot.SurfaceLevel);
        Assert.Equal(floor, snapshot.PreviousState);
        Assert.Equal(pool, state.PreviousState);
        Assert.Equal(floor, state.ToTrekCondition());
    }

    [Fact]
    public void SeedingContactAfterACommitClearsHistory()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var air = new TrekCondition { Medium = TraversalMedium.Gas };
        var pool = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = Fixed64.One };
        var motor = new NavMotor(context, air);
        context.Simulate();
        Assert.True(motor.TryTraversal(default, out _, out _, out _));
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, pool);
        context.LateSimulate();
        Assert.True(motor.WasInGas);
        Assert.True(motor.StateChanged);
        motor.SyncTraversalState(pool, isInitializing: true);
        Assert.Equal(pool, motor.CurrentState.ToTrekCondition());
        Assert.Null(motor.CurrentState.PreviousState);
        Assert.Equal(TraversalMedium.Unknown, motor.CurrentState.PreviousMedium);
        Assert.False(motor.StateChanged);
    }

    [Fact]
    public void StateAccessors_ShouldTrackPreviousMediumAndTransientFlags()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Unknown);

        agent.Motor.InLimbo.Should().BeTrue();
        agent.Motor.WasOnSolid.Should().BeFalse();
        agent.Motor.WasInLiquid.Should().BeFalse();
        agent.Motor.IsJumping.Should().BeFalse();
        agent.Motor.IsFalling.Should().BeFalse();

        agent.Motor.Handler.Jump!.IsJumping = true;
        agent.Motor.Handler.Fall.IsFalling = true;

        agent.Motor.IsJumping.Should().BeTrue();
        agent.Motor.IsFalling.Should().BeTrue();

        agent.Motor.SyncTraversalState(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero,
            GroundState = new GroundCondition
            {
                Platform = new PlatformSnapshot(1, Fixed4x4.Identity)
            }
        });
        CommitContact(agent.Motor, TraversalMedium.Liquid);
        agent.Motor.WasOnSolid.Should().BeTrue();

        CommitContact(agent.Motor, TraversalMedium.Gas);
        agent.Motor.WasInLiquid.Should().BeTrue();
    }

    [Fact]
    public void StateAccessors_ShouldHandleMissingLocomotions_AndPreviousNonMatchingMedia()
    {
        var moveAndFallOnly = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Gas,
            profile: LocomotionProfile.CreateCoreOnly());

        moveAndFallOnly.Motor.IsJumping.Should().BeFalse();
        moveAndFallOnly.Motor.IsFalling.Should().BeFalse();

        moveAndFallOnly.Motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Gas });
        moveAndFallOnly.Motor.WasOnSolid.Should().BeFalse();
        moveAndFallOnly.Motor.WasInLiquid.Should().BeFalse();
        moveAndFallOnly.Motor.StateChanged.Should().BeFalse();

        var airborneAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        airborneAgent.Motor.Handler.Jump!.IsJumping = true;
        airborneAgent.Motor.Handler.Fall.IsFalling = true;
        airborneAgent.Motor.InLimbo.Should().BeFalse();
    }

    [Fact]
    public void HorizontalSpeed_ShouldApplyFlightAndGroundFallbackRules()
    {
        var groundedAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);
        groundedAgent.Motor.Handler.Move.MaxSidewaysSpeed = Fixed64.One;
        groundedAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Stationary)
            .Should().Be(Fixed64.Zero);
        groundedAgent.Motor.Handler.Move.MaxBackwardsSpeed = Fixed64.One;
        groundedAgent.Motor.MaxHoritzontalSpeedInDirection(-Vector3d.Forward, TrekRate.Stationary)
            .Should().Be(Fixed64.Zero);
        groundedAgent.Motor.MaxHoritzontalSpeedInDirection(-Vector3d.Forward, (TrekRate)byte.MaxValue)
            .Should().Be(Fixed64.Zero);
        groundedAgent.Motor.MaxHoritzontalSpeedInDirection(-Vector3d.Forward, TrekRate.Slow)
            .Should().Be(Fixed64.One);

        var airborneAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        airborneAgent.Motor.Handler.Move.MaxSidewaysSpeed = (Fixed64)2;
        airborneAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Slow)
            .Should().Be((Fixed64)2);

        var flyingAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        flyingAgent.Motor.Handler.Fly!.IsFlying = true;
        flyingAgent.Motor.Handler.Fly.CanFly = false;
        flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Slow)
            .Should().Be(Fixed64.Zero);

        flyingAgent.Motor.Handler.Fly.CanFly = true;
        flyingAgent.Motor.Handler.Fly.MaxFlySpeed = (Fixed64)3;
        flyingAgent.Motor.Handler.Move.MaxFastSpeed = (Fixed64)3;
        flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, (TrekRate)byte.MaxValue)
            .Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void HorizontalSpeedAndTraversal_ShouldRejectUnknownRatesAndUnfinalizedFrames()
    {
        var swimmingAgent = MockMotorAgentTestFactory.CreateWaterAgent();
        swimmingAgent.Motor.Handler.Water!.IsSwimming = true;
        swimmingAgent.Motor.Handler.Water!.MaxSwimSidewaysSpeed = Fixed64.One;
        swimmingAgent.Motor.Handler.Water.MaxSwimSpeed = Fixed64.Zero;
        swimmingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Moderate)
            .Should().Be(Fixed64.Zero);

        var fallbackProfileAgent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Gas,
            profile: LocomotionProfile.CreateCoreOnly());
        fallbackProfileAgent.Motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());

        var staleTraversalAgent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        staleTraversalAgent.FrameRequest.Origin = staleTraversalAgent.Position;
        staleTraversalAgent.FrameRequest.FootPosition = staleTraversalAgent.GetFootPosition();
        staleTraversalAgent.FrameRequest.Rotation = staleTraversalAgent.Rotation;
        staleTraversalAgent.Motor.TryTraversal(staleTraversalAgent.FrameRequest, out _, out _, out _).Should().BeTrue();
        TestWorld.Context.Simulate();

        staleTraversalAgent.Motor.Invoking(m => m.TryTraversal(staleTraversalAgent.FrameRequest, out _, out _, out _))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*never finalized*");
    }

    [Fact]
    public void SetLocomotionProfile_ShouldNotTouchPlatformState_WhenNavigatorIsNotGrounded()
    {
        var airborneAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        var profile = LocomotionProfile.CreateCoreOnly();

        airborneAgent.Motor.SetLocomotionProfile(profile);

        airborneAgent.Motor.Handler.Platform.ActivePlatform.Should().BeNull();
        airborneAgent.Motor.IsInGas.Should().BeTrue();
    }

    [Fact]
    public void SetLocomotionProfile_ShouldRejectNullProfile()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);

        agent.Motor.Invoking(motor => motor.SetLocomotionProfile(null!))
            .Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void SetLocomotionProfile_ShouldAllowUninitializedMotorShell()
    {
        var motor = NavMotor.CreateUninitialized(TestWorld.Context);
        var profile = LocomotionProfile.CreateCoreOnly();

        motor.Invoking(m => m.SetLocomotionProfile(profile))
            .Should().NotThrow();

        Assert.NotNull(motor.Handler.Platform);
        motor.IsInitialized.Should().BeFalse();
    }

    [Fact]
    public void SetLocomotionProfile_ShouldKeepRequiredPlatformModule_WhenGroundedProfileUsesCoreProfile()
    {
        var groundedAgent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Solid,
            profile: LocomotionProfile.CreateCoreOnly());

        groundedAgent.Motor.Invoking(motor => motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly()))
            .Should().NotThrow();

        groundedAgent.Motor.IsOnSolid.Should().BeTrue();
        Assert.NotNull(groundedAgent.Motor.Handler.Platform);
    }

    [Theory]
    [InlineData(TraversalMedium.Liquid)]
    [InlineData(TraversalMedium.Unknown)]
    public void FinalizeTraversal_ShouldClearFallingWithoutLandingEvent_WhenGasExitsWithoutSolidContact(TraversalMedium medium)
    {
        var agent = MockMotorAgentTestFactory.CreateFallingAgent(surfaceLevel: Fixed64.Zero);
        bool landed = false;
        agent.Motor.Events.OnLandedFall += () => landed = true;
        agent.Motor.Events.OnStopFall = _ => Assert.Fail("No impact without a solid witness.");

        OpenTraversal(agent);

        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            new TrekCondition
            {
                Medium = medium,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.MaxValue
            },
            agent.GetFootPosition());

        landed.Should().BeFalse();
        agent.Motor.Handler.Fall.IsFalling.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalizeTraversal_ShouldResetJumpWhenEnteringLiquid_WithOrWithoutWaterBreachObserver(
        bool observeEvent)
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        bool stoppedWaterBreach = false;
        if (observeEvent)
            agent.Motor.Events.OnStopWaterBreach += () => stoppedWaterBreach = true;

        agent.Motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Gas });
        OpenTraversal(agent);
        agent.Motor.Handler.Jump!.IsJumping = true;

        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Liquid,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.MaxValue
            },
            newFootPosition: null);

        stoppedWaterBreach.Should().Be(observeEvent);
        agent.Motor.TraversalInProgress.Should().BeFalse();
    }

    [Fact]
    public void FinalizeTraversal_ShouldFireJumpAndLandingEvents_WhenExitingGasIntoSolid()
    {
        var jumpingAgent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        bool stoppedJump = false;
        jumpingAgent.Motor.Events.OnStopJump += () => stoppedJump = true;

        jumpingAgent.Motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Gas });
        OpenTraversal(jumpingAgent);
        jumpingAgent.Motor.Handler.Jump!.IsJumping = true;

        jumpingAgent.Motor.FinalizeTraversal(
            jumpingAgent.Position,
            jumpingAgent.LastPosition,
            jumpingAgent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.MaxValue,
                GroundState = new GroundCondition
                {
                    Platform = new PlatformSnapshot(1, Fixed4x4.Identity)
                }
            },
            jumpingAgent.GetFootPosition());

        stoppedJump.Should().BeTrue();

        var fallingAgent = MockMotorAgentTestFactory.CreateFallingAgent(surfaceLevel: Fixed64.Zero);
        bool landed = false;
        fallingAgent.Motor.Events.OnLandedFall += () => landed = true;

        OpenTraversal(fallingAgent);
        fallingAgent.Motor.FinalizeTraversal(
            fallingAgent.Position,
            fallingAgent.LastPosition,
            fallingAgent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.MaxValue,
                GroundState = new GroundCondition
                {
                    Platform = new PlatformSnapshot(1, Fixed4x4.Identity)
                }
            },
            fallingAgent.GetFootPosition());

        landed.Should().BeTrue();
    }

    [Fact]
    public void FinalizeTraversal_ShouldSubtractPlatformVelocity_WhenLandingBackOnSamePlatform()
    {
        Fixed4x4 platformTransform = MockMotorAgentTestFactory.CreatePlatformTransform();
        var agent = MockMotorAgentTestFactory.CreateFallingAgent(platformMatrix: platformTransform);
        agent.Motor.Handler.Platform!.PlatformVelocity = new Vector3d(2, 0, 0);

        OpenTraversal(agent);

        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.MaxValue,
                GroundState = new GroundCondition
                {
                    Platform = new PlatformSnapshot(1, platformTransform),
                    MotionTransferState = MotionTransfer.InitTransfer
                }
            },
            agent.GetFootPosition());

        agent.Motor.Handler.Move.FrameVelocity.X.Should().Be(-(Fixed64)2);
        agent.Motor.Handler.Platform.HoldPlatform.Should().BeNull();
    }

    [Fact]
    public void FinalizeTraversal_ShouldHoldNewPlatform_WhenLandingOnDifferentPlatform()
    {
        Fixed4x4 priorPlatform = MockMotorAgentTestFactory.CreatePlatformTransform();
        Fixed4x4 newPlatform = MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(4, 0, 0));
        var agent = MockMotorAgentTestFactory.CreateFallingAgent(platformMatrix: priorPlatform);

        OpenTraversal(agent);

        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Solid,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.MaxValue,
                GroundState = new GroundCondition
                {
                    Platform = new PlatformSnapshot(2, newPlatform),
                    MotionTransferState = MotionTransfer.InitTransfer
                }
            },
            agent.GetFootPosition());

        agent.Motor.Handler.Platform!.HoldPlatform.Should().Be(new PlatformSnapshot(2, newPlatform));
    }

    [Fact]
    public void FinalizeTraversal_ShouldIgnoreCall_WhenMotorWasNeverInitialized()
    {
        var motor = NavMotor.CreateUninitialized(TestWorld.Context);

        motor.FinalizeTraversal(
            Vector3d.Zero,
            Vector3d.Zero,
            FixedQuaternion.Identity,
            new TrekCondition { Medium = TraversalMedium.Gas },
            newFootPosition: null);

        motor.TraversalInProgress.Should().BeFalse();
    }

    [Fact]
    public void FinalizeTraversal_ShouldClampJumpingVelocity_WhenCeilingIsReached()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();

        OpenTraversal(agent);
        agent.Motor.Handler.Jump!.IsJumping = true;
        agent.Motor.Handler.Jump.IsHoldingJump = true;
        agent.Motor.Handler.Move.FrameVelocity = new Vector3d(0, 4, 0);

        agent.Motor.FinalizeTraversal(
            new Vector3d(0, 2, 0),
            agent.LastPosition,
            agent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Gas,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.One
            },
            agent.GetFootPosition());

        agent.Motor.Handler.Move.FrameVelocity.Y.Should().Be(Fixed64.Zero);
        agent.Motor.Handler.Jump.IsJumping.Should().BeFalse();
        agent.Motor.Handler.Jump.IsHoldingJump.Should().BeFalse();
    }

    [Fact]
    public void FinalizeTraversal_ShouldClampCoreOnlyUpwardVelocityAtTheCeiling()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Gas,
            profile: LocomotionProfile.CreateCoreOnly());
        OpenTraversal(agent);
        agent.Motor.Handler.Move.FrameVelocity = new Vector3d(0, 4, 0);

        agent.Motor.FinalizeTraversal(
            new Vector3d(0, 2, 0),
            agent.LastPosition,
            agent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Gas,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.One
            },
            agent.GetFootPosition());

        agent.Motor.Handler.Jump.Should().BeNull();
        agent.Motor.Handler.Move.FrameVelocity.Y.Should().BeLessThanOrEqualTo(Fixed64.Zero);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AirborneTraversal_ShouldStartFallingWithoutCoolingAnUnusedJumpModule(
        bool coreOnly)
    {
        LocomotionProfile? profile = coreOnly
            ? LocomotionProfile.CreateCoreOnly()
            : null;
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: new Vector3d(0, 10, 0),
            startingMedium: TraversalMedium.Gas,
            profile: profile);
        int starts = 0;
        agent.Motor.Events.OnStartFall += () => starts++;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.Fall.IsFalling.Should().BeTrue();
        starts.Should().Be(1);
        if (coreOnly)
        {
            agent.Motor.Handler.Jump.Should().BeNull();
        }
        else
        {
            JumpLocomotion jump = TestRequire.NotNull(agent.Motor.Handler.Jump);
            jump.JumpCount.Should().Be(0);
            jump.IsCoolingDown.Should().BeFalse();
        }
    }

    [Fact]
    public void AirborneTraversal_ShouldStartJumpCooldownWhenFallingAfterAnAvailableJump()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: new Vector3d(0, 10, 0),
            startingMedium: TraversalMedium.Gas);
        JumpLocomotion jump = TestRequire.NotNull(agent.Motor.Handler.Jump);
        jump.MaxJumpCount = 2;
        jump.RegisterJump();
        jump.JumpCount.Should().Be(1);
        jump.IsCoolingDown.Should().BeFalse();

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.Fall.IsFalling.Should().BeTrue();
        jump.JumpCount.Should().Be(1);
        jump.IsCoolingDown.Should().BeTrue();
    }

    [Fact]
    public void AirborneTraversal_ShouldPreserveAnAlreadyRunningJumpCooldownWhenFalling()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: new Vector3d(0, 10, 0),
            startingMedium: TraversalMedium.Gas);
        JumpLocomotion jump = TestRequire.NotNull(agent.Motor.Handler.Jump);
        jump.MaxJumpCount = 2;
        jump.RegisterJump();
        jump.StartCooldown();

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.Fall.IsFalling.Should().BeTrue();
        jump.JumpCount.Should().Be(1);
        jump.IsCoolingDown.Should().BeTrue();
        jump.CooldownTimer.Should().BeGreaterThan(Fixed64.Zero,
            "starting a fall must not restart an already advancing cooldown");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalizeTraversal_ShouldClearPlatformHoldWhilePlatformIsDisabledOrInLiquid(
        bool disablePlatform)
    {
        var agent = MockMotorAgentTestFactory.CreatePlatformAgent();
        PlatformLocomotion platform = agent.Motor.Handler.Platform;
        platform.SetHoldPlatform(new PlatformSnapshot(
            2,
            MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(2, 0, 0))));
        platform.IsEnabled = !disablePlatform;
        OpenTraversal(agent);

        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            new TrekCondition
            {
                Medium = disablePlatform ? TraversalMedium.Solid : TraversalMedium.Liquid,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = Fixed64.MaxValue,
                GroundState = disablePlatform ? new GroundCondition() : null
            },
            agent.GetFootPosition());

        platform.IsEnabled.Should().Be(!disablePlatform);
        platform.HoldPlatformFrames.Should().Be(0);
        platform.HoldPlatform.Should().BeNull();
    }

    [Fact]
    public void StationarySolidTraversalWithoutGroundSnapshot_ShouldMatchExplicitZeroFriction()
    {
        var withoutGround = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);
        withoutGround.Motor.SyncTraversalState(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero
        });
        withoutGround.Motor.SetVelocity(Vector3d.Right);
        var zeroFriction = MockMotorAgentTestFactory.CreatePlatformAgent(surfaceFriction: Fixed64.Zero);
        zeroFriction.Motor.SetVelocity(Vector3d.Right);

        withoutGround.Motor.TryTraversal(
                withoutGround.FrameRequest,
                out Vector3d withoutGroundLocomotionDisplacement,
                out Vector3d withoutGroundPlatformDisplacement,
                out FixedQuaternion withoutGroundPlatformRotationDelta)
            .Should().BeTrue();
        zeroFriction.Motor.TryTraversal(
                zeroFriction.FrameRequest,
                out Vector3d zeroFrictionLocomotionDisplacement,
                out Vector3d zeroFrictionPlatformDisplacement,
                out FixedQuaternion zeroFrictionPlatformRotationDelta)
            .Should().BeTrue();

        withoutGroundLocomotionDisplacement.Should().Be(zeroFrictionLocomotionDisplacement);
        withoutGroundPlatformDisplacement.Should().Be(zeroFrictionPlatformDisplacement);
        withoutGroundPlatformRotationDelta.Should().Be(zeroFrictionPlatformRotationDelta);
        withoutGround.Motor.AbortTraversalFrame();
        zeroFriction.Motor.AbortTraversalFrame();
    }

    [Fact]
    public void StateAndFlight_ShouldHandleUnknownTransitions_AndDisabledFlightModules()
    {
        var unknownAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Unknown);
        unknownAgent.Motor.SyncTraversalState(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition
            {
                Platform = new PlatformSnapshot(1, Fixed4x4.Identity)
            }
        });
        unknownAgent.Motor.StateChanged.Should().BeFalse();

        CommitContact(unknownAgent.Motor, TraversalMedium.Gas);
        unknownAgent.Motor.StateChanged.Should().BeTrue();

        var disabledFlightAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        disabledFlightAgent.Motor.Handler.Fly!.IsEnabled = false;
        disabledFlightAgent.Motor.Handler.Fly.IsFlying = true;

        disabledFlightAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Moderate)
            .Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void FlightTraversal_ShouldClearFallAndMoveHorizontally_WhenFlightIsRequested()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: new Vector3d(0, 4, 0),
            startingMedium: TraversalMedium.Gas,
            surfaceLevel: -(Fixed64)100);
        agent.Motor.Handler.Fall.IsFalling = true;
        agent.FrameRequest.Direction = Vector3d.Right;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingFlight = true;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.Fly!.IsFlying.Should().BeTrue();
        agent.Motor.Handler.Fall.IsFalling.Should().BeFalse();
        agent.Motor.Handler.Move.FrameVelocity.X.Should().BeGreaterThan(Fixed64.Zero);
        agent.Position.X.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void GroundedTraversal_ShouldRecoverControlAndClearSlide_WhenFlightStateIsStale()
    {
        var agent = MockMotorAgentTestFactory.CreatePlatformAgent();
        agent.Motor.Handler.Fly!.IsFlying = true;
        agent.Motor.Handler.Slide!.IsSliding = true;
        agent.Motor.Handler.IsInControl = false;
        agent.FrameRequest.Direction = Vector3d.Right;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingFlight = true;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.IsInControl.Should().BeTrue();
        agent.Motor.Handler.Slide.IsSliding.Should().BeFalse();
        agent.Motor.Handler.Fly.IsFlying.Should().BeFalse();
    }

    [Fact]
    public void FinalizeTraversal_ShouldPreserveUpwardMotionBelowFiniteCeiling()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        JumpLocomotion jump = TestRequire.NotNull(agent.Motor.Handler.Jump);
        OpenTraversal(agent);
        jump.IsJumping = true;
        jump.IsHoldingJump = true;

        agent.Motor.FinalizeTraversal(
            new Vector3d(0, 1, 0),
            Vector3d.Zero,
            agent.Rotation,
            new TrekCondition
            {
                Medium = TraversalMedium.Gas,
                SurfaceLevel = Fixed64.Zero,
                CeilingLevel = (Fixed64)2
            },
            agent.GetFootPosition());

        agent.Motor.Handler.Move.FrameVelocity.Y.Should().BeGreaterThan(Fixed64.Zero);
        jump.IsJumping.Should().BeTrue();
        jump.IsHoldingJump.Should().BeTrue();
    }

    [Fact]
    public void FinalizeTraversal_ShouldReleaseChangedPlatformAfterHoldTimeout()
    {
        var agent = MockMotorAgentTestFactory.CreatePlatformAgent();
        PlatformLocomotion platform = agent.Motor.Handler.Platform;
        platform.SetHoldPlatform(new PlatformSnapshot(
            2,
            MockMotorAgentTestFactory.CreatePlatformTransform(new Vector3d(2, 0, 0))));

        OpenTraversal(agent);
        platform.PlatformVelocity = new Vector3d(2, 0, 0);
        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            agent.FrameCondition,
            agent.GetFootPosition());

        platform.HoldPlatformFrames.Should().Be(1);
        agent.Motor.Handler.Move.FrameVelocity.Should().Be(Vector3d.Zero);

        TestWorld.Context.Simulate();
        OpenTraversal(agent);
        platform.PlatformVelocity = new Vector3d(2, 0, 0);
        agent.Motor.FinalizeTraversal(
            agent.Position,
            agent.LastPosition,
            agent.Rotation,
            agent.FrameCondition,
            agent.GetFootPosition());

        platform.HoldPlatformFrames.Should().Be(0);
        agent.Motor.Handler.Move.FrameVelocity.Should().Be(new Vector3d(-2, 0, 0));
    }

    [Fact]
    public void WaterTraversal_ShouldPublishDrowningTimeAfterBreathExpires()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(
            startPosition: new Vector3d(0, -1, 0),
            surfaceLevel: Fixed64.Zero);
        WaterLocomotion water = TestRequire.NotNull(agent.Motor.Handler.Water);
        water.CanDrown = true;
        water.HoldBreathTime = Fixed64.Zero;
        Fixed64? drowningTime = null;
        agent.Motor.Events.OnDrowning += time => drowningTime = time;

        TestWorld.Context.Simulate();
        agent.Simulate();

        drowningTime.Should().NotBeNull();
        drowningTime!.Value.Should().BeGreaterThan(Fixed64.Zero);
        drowningTime.Value.Should().Be(water.UnderwaterTimer);
    }

    [Fact]
    public void AirborneTraversal_ShouldNotStartFallWhenFallLocomotionIsDisabled()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: new Vector3d(0, 10, 0),
            startingMedium: TraversalMedium.Gas);
        int starts = 0;
        agent.Motor.Events.OnStartFall += () => starts++;
        agent.Motor.Handler.Fall.IsEnabled = false;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.Fall.IsFalling.Should().BeFalse();
        starts.Should().Be(0);
    }

    [Fact]
    public void FlightTraversal_ShouldRemainStationaryWhenSelectedSpeedIsZero()
    {
        Vector3d start = new(0, 10, 0);
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: start,
            startingMedium: TraversalMedium.Gas);
        agent.Motor.Handler.Move.MaxSlowSpeed = Fixed64.Zero;
        agent.Motor.Handler.Move.MaxFastSpeed = (Fixed64)4;
        agent.FrameRequest.Direction = Vector3d.Right;
        agent.FrameRequest.Rate = TrekRate.Slow;
        agent.FrameRequest.IsRequestingFlight = true;

        TestWorld.Context.Simulate();
        agent.Simulate();

        TestRequire.NotNull(agent.Motor.Handler.Fly).IsFlying.Should().BeTrue();
        agent.Position.Should().Be(start);
        agent.Motor.Handler.Move.FrameVelocity.Should().Be(Vector3d.Zero);
    }

    [Fact]
    public void FlightTraversal_ShouldApplyConfiguredAscendSpeedToUpwardIntent()
    {
        Vector3d start = new(0, 10, 0);
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: start,
            startingMedium: TraversalMedium.Gas);
        FlyLocomotion fly = TestRequire.NotNull(agent.Motor.Handler.Fly);
        fly.MaxAscendSpeed = (Fixed64)3;
        agent.FrameRequest.Direction = Vector3d.Up;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingFlight = true;

        TestWorld.Context.Simulate();
        agent.Simulate();

        fly.IsFlying.Should().BeTrue();
        agent.Position.Y.Should().BeGreaterThan(start.Y);
        agent.Motor.Handler.Move.FrameVelocity.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void PermanentPlatformTransfer_ShouldPreserveDownhillProjectionWhenCarrierOpposesIntent()
    {
        Fixed4x4 slope = MockMotorAgentTestFactory.CreatePlatformTransform(
            platformRotation: FixedQuaternion.FromAxisAngle(
                Vector3d.Right,
                Fixed64.FromRaw(0x10000000L)));
        var slopedAgent = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: slope,
            surfaceNormal: slope.Up,
            motionTransfer: MotionTransfer.PermaTransfer);
        var flatAgent = MockMotorAgentTestFactory.CreatePlatformAgent(
            motionTransfer: MotionTransfer.PermaTransfer);

        slopedAgent.Motor.Handler.Platform.FramePlatformVelocity = Vector3d.Forward * (Fixed64)2;
        flatAgent.Motor.Handler.Platform.FramePlatformVelocity = Vector3d.Forward * (Fixed64)2;
        slopedAgent.FrameRequest.Direction = Vector3d.Backward;
        slopedAgent.FrameRequest.Rate = TrekRate.Slow;
        flatAgent.FrameRequest.Direction = Vector3d.Backward;
        flatAgent.FrameRequest.Rate = TrekRate.Slow;

        slopedAgent.Motor.TryTraversal(
                slopedAgent.FrameRequest,
                out Vector3d slopedDisplacement,
                out _,
                out _)
            .Should().BeTrue();
        flatAgent.Motor.TryTraversal(
                flatAgent.FrameRequest,
                out Vector3d flatDisplacement,
                out _,
                out _)
            .Should().BeTrue();

        slopedDisplacement.Z.Should().BeGreaterThan(Fixed64.Zero);
        flatDisplacement.Z.Should().BeGreaterThan(Fixed64.Zero);
        slopedDisplacement.Y.Should().BeLessThan(flatDisplacement.Y);
        slopedAgent.Motor.AbortTraversalFrame();
        flatAgent.Motor.AbortTraversalFrame();
    }

    [Fact]
    public void SolidTraversal_ShouldUseZeroFrictionWhenGroundSnapshotIsMissing()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);
        agent.Motor.SyncTraversalState(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero
        });
        agent.FrameRequest.Origin = agent.Position;
        agent.FrameRequest.FootPosition = agent.GetFootPosition();
        agent.FrameRequest.Rotation = agent.Rotation;
        agent.FrameRequest.Direction = Vector3d.Right;
        agent.FrameRequest.Rate = TrekRate.Fast;

        agent.Motor.TryTraversal(agent.FrameRequest, out Vector3d locomotionDisplacement, out _, out _)
            .Should().BeTrue();

        locomotionDisplacement.X.Should().BeGreaterThan(Fixed64.Zero);
        locomotionDisplacement.Z.Should().Be(Fixed64.Zero);
        agent.Motor.AbortTraversalFrame();
    }

    [Fact]
    public void UnknownTraversal_ShouldRemainStillAndOutOfControl()
    {
        Vector3d start = new(3, 4, 5);
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: start,
            startingMedium: TraversalMedium.Unknown);
        agent.FrameRequest.Direction = Vector3d.Right;
        agent.FrameRequest.Rate = TrekRate.Fast;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Position.Should().Be(start);
        agent.Motor.Handler.Move.FrameVelocity.Should().Be(Vector3d.Zero);
        agent.Motor.Handler.IsInControl.Should().BeFalse();
    }

    [Fact]
    public void JsonRoundTrip_ShouldPreserveUnknownContact_ForUninitializedMotors()
    {
        var source = NavMotor.CreateUninitialized(TestWorld.Context, new LocomotionHandler(LocomotionProfile.CreateCoreOnly()));

        string json = JsonRecordSerializer.Serialize(source, writeIndented: true);

        var target = NavMotor.CreateUninitialized(TestWorld.Context);
        JsonRecordSerializer.Populate(target, json);

        target.IsInitialized.Should().BeFalse();
        Assert.NotNull(target.CurrentState);
        target.CurrentState.Medium.Should().Be(TraversalMedium.Unknown);
        target.TraversalInProgress.Should().BeFalse();
    }

    private static void CommitContact(NavMotor motor, TraversalMedium medium)
    {
        TestWorld.Context.Simulate();
        Assert.True(motor.TryTraversal(default, out _, out _, out _));
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, new TrekCondition { Medium = medium });
        TestWorld.Context.LateSimulate();
    }

    private static void OpenTraversal(MockMotorAgent agent)
    {
        agent.FrameRequest.Direction = Vector3d.Zero;
        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.Origin = agent.Position;
        agent.FrameRequest.FootPosition = agent.GetFootPosition();
        agent.FrameRequest.Rotation = agent.Rotation;

        agent.Motor.TryTraversal(agent.FrameRequest, out _, out _, out _).Should().BeTrue();
    }
}
