using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public sealed class NavMotorLocomotionProfileTests : IDisposable
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FactoryAndBuilderInstallEquivalentIndependentModules(bool optional)
    {
        var first = optional ? LocomotionProfile.CreateDefault() : LocomotionProfile.CreateCoreOnly();
        var second = optional ? LocomotionProfile.CreateDefault() : LocomotionProfile.CreateCoreOnly();
        var built = new LocomotionProfileBuilder(optional).Build();
        Assert.Equal(built.InstalledKinds, first.InstalledKinds);
        Assert.NotSame(first.Move, second.Move);
        Assert.NotSame(first.Fall, second.Fall);
        Assert.NotSame(first.Platform, second.Platform);
        if (optional)
        {
            Assert.NotSame(first.Jump, second.Jump);
            Assert.NotSame(first.Slide, second.Slide);
            Assert.NotSame(first.Water, second.Water);
            Assert.NotSame(first.Fly, second.Fly);
            Assert.NotSame(first.Climb, second.Climb);
        }
    }

    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void JumpCallback_CannotRemoveTheModuleThatCommittedTheLaunch()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        var motor = agent.Motor;
        var jump = motor.Handler.Jump!;
        Exception? rejection = null;
        motor.Events.OnStartJump += _ =>
            rejection = Record.Exception(() => motor.Handler.Remove<JumpLocomotion>());

        TestWorld.Context.Simulate();
        agent.FrameRequest.IsRequestingJump = true;
        agent.Simulate();
        TestWorld.Context.LateSimulate();

        Assert.IsType<InvalidOperationException>(rejection);
        Assert.Same(jump, motor.Handler.Jump);
        Assert.Equal(1, jump.JumpCount);
        Assert.True(agent.Position.Y > agent.LastPosition.Y);
        Assert.False(motor.TraversalInProgress);
        Assert.True(motor.Handler.Remove<JumpLocomotion>());
    }

    [Fact]
    public void PendingTraversal_RejectsCompositionChangesBeforeClaimingIncomingModules()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        var motor = agent.Motor;
        var handler = motor.Handler;
        var original = handler.Jump;
        var kinds = handler.InstalledKinds;
        var replacement = new JumpLocomotion();
        var profile = LocomotionProfile.CreateCoreOnly();
        profile.Move.Speeds = new TrekSpeeds(Fixed64.One, Fixed64.Two, (Fixed64)5);
        profile.Move.MaxSidewaysSpeed = Fixed64.Two;
        var standalone = new LocomotionHandler(LocomotionProfile.CreateCoreOnly());
        TestWorld.Context.Simulate();
        Assert.True(motor.Simulate(agent.FrameRequest, out _, out _, out _));

        Assert.Throws<InvalidOperationException>(() => handler.Install(replacement));
        Assert.Throws<InvalidOperationException>(() => handler.Replace(replacement));
        Assert.Throws<InvalidOperationException>(() => handler.Remove<JumpLocomotion>());
        Assert.Throws<InvalidOperationException>(() => handler.ApplyProfile(profile));
        Assert.Throws<InvalidOperationException>(() => handler.Move.Speeds = profile.Move.Speeds);
        Assert.Equal(TrekSpeeds.Default, handler.Move.Speeds);
        Assert.False(handler.Remove<MoveLocomotion>());
        Assert.Same(original, handler.Jump);
        Assert.Equal(kinds, handler.InstalledKinds);
        standalone.Install(replacement);
        Assert.Same(replacement, standalone.Jump);
        Assert.True(standalone.Remove<JumpLocomotion>());

        motor.AbortTraversalFrame();
        handler.ApplyProfile(profile);
        Assert.Same(profile.Move, handler.Move);
        Assert.Equal(Fixed64.Two, motor.MaxHoritzontalSpeedInDirection(Vector3d.Forward, TrekRate.Moderate));
        handler.Install(replacement);
        Assert.Same(replacement, handler.Jump);
        TestWorld.Context.LateSimulate();
    }

    [Fact]
    public void PendingTraversal_RejectsConfigurationBeforeExposingLiveModulesToTheBuilder()
    {
        var motor = MockMotorAgentTestFactory.CreateJumpReadyAgent().Motor;
        TestWorld.Context.Simulate();
        Assert.True(motor.Simulate(new TrekRequest { Rotation = FixedQuaternion.Identity }, out _, out _, out _));
        bool called = false;
        Assert.Throws<InvalidOperationException>(() => motor.ConfigureLocomotions(builder => called = true));
        Assert.False(called);
        motor.AbortTraversalFrame();
        TestWorld.Context.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void PendingTraversal_RejectsRecordingBeforeChangingControlOrComposition(bool memoryPack)
    {
        var source = new LocomotionHandler(LocomotionProfile.CreateCoreOnly()) { IsInControl = false };
        var record = SerializationUtility.SerializeRecord(source, memoryPack);
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        var motor = agent.Motor;
        var handler = motor.Handler;
        var jump = handler.Jump;
        // Chronicler skips absent nested records. The motor must guard its own load.
        var motorRecord = SerializationUtility.RemovePayloadEntry(
            SerializationUtility.SerializeRecord(motor, memoryPack), memoryPack, "Handler");
        TestWorld.Context.Simulate();
        Assert.True(motor.Simulate(agent.FrameRequest, out _, out _, out _));
        Assert.True(handler.IsInControl);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.SerializeRecord(handler, memoryPack));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.SerializeRecord(motor, memoryPack));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(handler, record, memoryPack));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, motorRecord, memoryPack));
        Assert.True(motor.TraversalInProgress);
        Assert.True(handler.IsInControl);
        Assert.Same(jump, handler.Jump);
        motor.LateSimulate(agent.Position, agent.Position, agent.Rotation, agent.FrameCondition);
        TestWorld.Context.LateSimulate();
        SerializationUtility.PopulateRecord(handler, record, memoryPack);
        Assert.False(handler.IsInControl);
        Assert.Null(handler.Jump);
    }

    [Fact]
    public void JumpCallback_CannotEndTraversalToBypassTheCompositionGuard()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        var motor = agent.Motor;
        bool started = false;
        motor.Events.OnStartJump += delay =>
        {
            started = true;
            Assert.False(motor.TraversalInProgress);
            Assert.Throws<InvalidOperationException>(() => motor.Simulate(default, out _, out _, out _));
            Assert.Throws<InvalidOperationException>(motor.Handler.ClearAllTransientState);
            Assert.Throws<InvalidOperationException>(motor.Handler.ClearTransientState<JumpLocomotion>);
            Assert.Throws<InvalidOperationException>(motor.AbortTraversalFrame);
            Assert.Throws<InvalidOperationException>(() =>
                motor.LateSimulate(agent.Position, agent.Position, agent.Rotation, agent.FrameCondition));
            Assert.Throws<InvalidOperationException>(() => motor.OnInitialize(agent.FrameCondition));
            Assert.Throws<InvalidOperationException>(() => motor.Handler.ApplyProfile(LocomotionProfile.CreateCoreOnly()));
        };

        TestWorld.Context.Simulate();
        agent.FrameRequest.IsRequestingJump = true;
        agent.Simulate();
        TestWorld.Context.LateSimulate();
        Assert.True(started);
        Assert.False(motor.TraversalInProgress);
    }

    [Fact]
    public void LandingCallback_FailedReplacementLeavesCommittedTraversalClosed()
    {
        var agent = MockMotorAgentTestFactory.CreateFallingAgent(surfaceLevel: Fixed64.Zero);
        var motor = agent.Motor;
        var original = motor.Handler.Fall;
        var replacement = new FallLocomotion();
        motor.Events.OnLandedFall += () =>
        {
            Assert.Throws<InvalidOperationException>(motor.AbortTraversalFrame);
            motor.Handler.Replace(replacement);
        };

        TestWorld.Context.Simulate();
        Assert.True(motor.Simulate(agent.FrameRequest, out _, out _, out _));
        var ground = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
        };
        Assert.Throws<InvalidOperationException>(() =>
            motor.LateSimulate(agent.Position, agent.Position, agent.Rotation, ground));
        Assert.Same(original, motor.Handler.Fall);
        Assert.False(motor.TraversalInProgress);
        motor.Handler.Replace(replacement);
        Assert.Same(replacement, motor.Handler.Fall);
        TestWorld.Context.LateSimulate();
    }

    [Fact]
    public void SetLocomotionProfile_ShouldThrowWhileTraversalIsInProgress()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        agent.FrameRequest.Origin = agent.Position;
        agent.FrameRequest.FootPosition = agent.GetFootPosition();
        agent.FrameRequest.Rotation = agent.Rotation;

        agent.Motor.Simulate(agent.FrameRequest, out _, out _, out _).Should().BeTrue();
        Action act = () => agent.Motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());

        act.Should().Throw<InvalidOperationException>();
        agent.Motor.AbortTraversalFrame();
    }

    [Fact]
    public void SetLocomotionProfile_ShouldRefreshActivePlatformWhenGrounded()
    {
        var platformMatrix = MockMotorAgentTestFactory.CreatePlatformTransform(
            startPosition: new Vector3d(3, 0, 2));
        var agent = MockMotorAgentTestFactory.CreatePlatformAgent(platformMatrix: platformMatrix);
        var profile = new LocomotionProfileBuilder(includeOptionalLocomotions: false)
            .WithPlatform()
            .Build();

        agent.Motor.SetLocomotionProfile(profile);

        Assert.NotNull(agent.Motor.Handler.Platform);
        Assert.NotNull(agent.Motor.Handler.Platform!.ActivePlatform);
        agent.Motor.Handler.Platform.ActivePlatform!.Value.Transform.Should().Be(platformMatrix);
    }

    [Fact]
    public void ConfigureLocomotions_ShouldSeedBuilderFromCurrentHandlerComposition()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Solid,
            profile: LocomotionProfile.CreateCoreOnly());

        agent.Motor.ConfigureLocomotions(builder => builder
            .WithJump()
            .WithFly());

        agent.Motor.Handler.InstalledKinds.Should().Be(LocomotionKind.Core | LocomotionKind.Jump | LocomotionKind.Fly);
        Assert.NotNull(agent.Motor.Handler.Jump);
        Assert.NotNull(agent.Motor.Handler.Fly);
        Assert.NotNull(agent.Motor.Handler.Platform);
        agent.Motor.Handler.Slide.Should().BeNull();
        agent.Motor.Handler.Water.Should().BeNull();
    }

    [Fact]
    public void StateChanged_ShouldOnlyReportKnownMediumTransitions()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);

        agent.Motor.StateChanged.Should().BeFalse();

        var air = new TrekCondition { Medium = TraversalMedium.Gas };
        TestWorld.Context.Simulate();
        Assert.True(agent.Motor.Simulate(default, out _, out _, out _));
        agent.Motor.LateSimulate(default, default, FixedQuaternion.Identity, air);
        TestWorld.Context.LateSimulate();
        agent.Motor.StateChanged.Should().BeTrue();

        agent.Motor.SyncTraversalState(air);
        agent.Motor.StateChanged.Should().BeTrue();

        agent.Motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Unknown });
        agent.Motor.StateChanged.Should().BeFalse();
    }

    [Fact]
    public void GetMaxAcceleration_ShouldSelectTraversalSpecificAcceleration_AndRejectUnknownState()
    {
        var groundedAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);
        groundedAgent.Motor.GetMaxAcceleration().Should().Be(groundedAgent.Motor.Handler.Move.MaxGroundAcceleration);

        var swimmingAgent = MockMotorAgentTestFactory.CreateWaterAgent();
        swimmingAgent.Motor.Handler.Water!.IsSwimming = true;
        swimmingAgent.Motor.GetMaxAcceleration().Should().Be(swimmingAgent.Motor.Handler.Water!.MaxSwimAcceleration);
        swimmingAgent.Motor.Handler.Water.CanSwim = false;
        swimmingAgent.Motor.GetMaxAcceleration().Should().Be(swimmingAgent.Motor.Handler.Water.MaxSwimAcceleration);
        swimmingAgent.Motor.Handler.Water.IsEnabled = false;
        swimmingAgent.Motor.GetMaxAcceleration().Should().Be(swimmingAgent.Motor.Handler.Move.MaxAirAcceleration);
        swimmingAgent.Motor.Handler.Water.IsEnabled = true;
        swimmingAgent.Motor.Handler.Water.CanSwim = true;
        swimmingAgent.Motor.Handler.Water.IsSwimming = false;
        swimmingAgent.Motor.GetMaxAcceleration().Should().Be(swimmingAgent.Motor.Handler.Water.MaxSwimAcceleration);
        var coreOnlyLiquidAgent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Liquid,
            profile: LocomotionProfile.CreateCoreOnly());
        coreOnlyLiquidAgent.Motor.GetMaxAcceleration()
            .Should().Be(coreOnlyLiquidAgent.Motor.Handler.Move.MaxAirAcceleration);

        var climbingAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        climbingAgent.Motor.Handler.Climb!.IsClimbing = true;
        climbingAgent.Motor.GetMaxAcceleration().Should().Be(climbingAgent.Motor.Handler.Climb.MaxClimbAcceleration);
        climbingAgent.Motor.Handler.Climb.CanClimb = false;
        climbingAgent.Motor.GetMaxAcceleration().Should().Be(climbingAgent.Motor.Handler.Move.MaxAirAcceleration);
        climbingAgent.Motor.Handler.Climb.CanClimb = true;
        climbingAgent.Motor.Handler.Climb.IsEnabled = false;
        climbingAgent.Motor.Handler.Climb.IsClimbing = true;
        climbingAgent.Motor.GetMaxAcceleration().Should().Be(climbingAgent.Motor.Handler.Move.MaxAirAcceleration);

        var flyingAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        flyingAgent.Motor.Handler.Fly!.IsFlying = true;
        flyingAgent.Motor.GetMaxAcceleration().Should().Be(flyingAgent.Motor.Handler.Fly.MaxFlyAcceleration);
        flyingAgent.Motor.Handler.Fly.CanFly = false;
        flyingAgent.Motor.GetMaxAcceleration().Should().Be(flyingAgent.Motor.Handler.Move.MaxAirAcceleration);
        flyingAgent.Motor.Handler.Fly.IsEnabled = false;
        flyingAgent.Motor.Handler.Fly.IsFlying = true;
        flyingAgent.Motor.GetMaxAcceleration().Should().Be(flyingAgent.Motor.Handler.Move.MaxAirAcceleration);

        var jumpingAgent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        jumpingAgent.Motor.Handler.Jump!.IsJumping = true;
        jumpingAgent.Motor.SyncTraversalState(new TrekCondition { Medium = TraversalMedium.Gas });
        jumpingAgent.Motor.GetMaxAcceleration().Should().Be(jumpingAgent.Motor.Handler.Move.MaxAirAcceleration);

        var unknownAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Unknown);
        unknownAgent.Invoking(agent => agent.Motor.GetMaxAcceleration())
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Unknown*");
    }

    [Fact]
    public void FlightSpeedScalingAndJumpSpeed_ShouldRespectInstalledLocomotionState()
    {
        var flyingAgent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Gas);
        flyingAgent.Motor.Handler.Fly!.IsFlying = true;
        flyingAgent.Motor.Handler.Fly.MaxFlySpeed = (Fixed64)10;
        flyingAgent.Motor.Handler.Move.Speeds = new TrekSpeeds((Fixed64)2, (Fixed64)5, (Fixed64)10);

        flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Stationary).Should().Be(Fixed64.Zero);
        (flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Slow) - (Fixed64)2).Abs().Should().BeLessThan((Fixed64)0.0001f);
        (flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Moderate) - (Fixed64)5).Abs().Should().BeLessThan((Fixed64)0.0001f);
        (flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast) - (Fixed64)10).Abs().Should().BeLessThan((Fixed64)0.0001f);

        flyingAgent.Motor.Handler.Move.Speeds = default;
        (flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Moderate) - (Fixed64)10).Abs().Should().BeLessThan((Fixed64)0.0001f);
        flyingAgent.Motor.Handler.Fly.CanFly = false;
        flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast)
            .Should().Be(Fixed64.Zero);
        flyingAgent.Motor.Handler.Fly.CanFly = true;
        flyingAgent.Motor.Handler.Fly.IsEnabled = false;
        flyingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast)
            .Should().Be(Fixed64.Zero);

        var swimmingAgent = MockMotorAgentTestFactory.CreateWaterAgent();
        WaterLocomotion water = TestRequire.NotNull(swimmingAgent.Motor.Handler.Water);
        water.IsSwimming = true;
        swimmingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast)
            .Should().BeGreaterThan(Fixed64.Zero);
        water.CanSwim = false;
        swimmingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast)
            .Should().Be(Fixed64.Zero);
        water.CanSwim = true;
        water.IsSwimming = false;
        swimmingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast)
            .Should().Be(Fixed64.Zero);
        water.IsSwimming = true;
        water.IsEnabled = false;
        swimmingAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast)
            .Should().Be(Fixed64.Zero);

        var waterlessLiquidAgent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Liquid,
            profile: LocomotionProfile.CreateCoreOnly());
        waterlessLiquidAgent.Motor.MaxHoritzontalSpeedInDirection(Vector3d.Right, TrekRate.Fast)
            .Should().Be(Fixed64.Zero);

        var jumpLessAgent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Solid,
            profile: LocomotionProfile.CreateCoreOnly());
        jumpLessAgent.Motor.GetVerticalJumpSpeed().Should().Be(Fixed64.Zero);

        var jumpAgent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        jumpAgent.Motor.GetVerticalJumpSpeed().Should().BeGreaterThan(Fixed64.Zero);
    }
}
