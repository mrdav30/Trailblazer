using System;
using FixedMathSharp;
using FixedMathSharp.Assertions;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public class WaterLocomotionTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void RepeatedWaterEntry_ResetsEnabledModulesWithoutAllocating()
    {
        var wet = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = Fixed64.One };
        var dry = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
        };
        var motor = new NavMotor(TestWorld.Context, dry);
        var request = new TrekRequest { Rotation = FixedQuaternion.Identity, IsRequestingSwim = true };
        void Step(TrekCondition sample)
        {
            TestWorld.Context.Simulate();
            if (!motor.TryTraversal(request, out _, out _, out _))
                throw new InvalidOperationException("Traversal was not admitted.");
            motor.FinalizeTraversal(Vector3d.Zero, Vector3d.Zero, FixedQuaternion.Identity, sample);
            TestWorld.Context.LateSimulate();
            if (motor.IsInLiquid != (sample.Medium == TraversalMedium.Liquid))
                throw new InvalidOperationException("The accepted medium was lost.");
        }

        void CrossShore()
        {
            for (int i = 0; i < 256; i++)
            {
                Step(wet);
                Step(dry);
            }
        }

        CrossShore();
        AllocationTestUtility.MeasureAllocatedBytes(CrossShore).Should().Be(0);
    }

    [Fact]
    public void UpdateDiveTimeRequiresAWorldOnlyForDivingOrRecovery()
    {
        var swim = new WaterLocomotion();
        swim.UpdateDiveTime();
        swim.UnderwaterTimer.Should().Be(Fixed64.Zero);

        swim.IsDiving = true;
        swim.Invoking(value => value.UpdateDiveTime())
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*TrailblazerWorldContext*");
        swim.UnderwaterTimer.Should().Be(Fixed64.Zero);

        swim.IsDiving = false;
        swim.UnderwaterTimer = Fixed64.One;
        swim.Invoking(value => value.UpdateDiveTime()).Should().Throw<InvalidOperationException>();
        swim.UnderwaterTimer.Should().Be(Fixed64.One);
    }

    [Fact]
    public void Given_ScoutAtNeutralBuoyancy_When_Simulated_Then_ShouldRemainSuspended()
    {
        // Arrange
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: (Fixed64)99);
        var swim = TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water);

        swim.IsEnabled = true;
        swim.BuoyancyFactor = Fixed64.One; // Neutral buoyancy

        // Act - Simulate multiple frames
        Fixed64 initialY = agent.Position.Y;
        for (int i = 0; i < 10; i++)
        {
            TestWorld.Context.Simulate();
            agent.Simulate();
        }

        // Assert - Position should remain stable within a small range
        agent.Position.Y.Should().BeApproximately(
            initialY,
            Fixed64.FromRaw(0x00001000)); // Small tolerance
    }

    [Fact]
    public void Given_ScoutEntersWater_When_SwimIsRequested_Then_ShouldTransitionToSwimming()
    {
        // Arrange
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);

        // Act - First frame, still on ground
        TestWorld.Context.Simulate();
        agent.Simulate();

        // 2nd Frame - Enter Water
        TestWorld.Context.Simulate();

        agent.FrameCondition.Medium = TraversalMedium.Liquid;
        agent.FrameCondition.SurfaceLevel = agent.Position.Y;
        agent.FrameRequest.IsRequestingSwim = true;

        agent.Simulate();

        // Assert
        TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water).IsSwimming.Should().BeTrue();
    }

    [Fact]
    public void Given_ScoutEntersWater_When_SwimIsNotRequested_Then_ShouldRemainOutOfSwimming()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startingMedium: TraversalMedium.Solid);

        TestWorld.Context.Simulate();
        agent.Simulate();

        TestWorld.Context.Simulate();
        agent.FrameCondition.Medium = TraversalMedium.Liquid;
        agent.FrameCondition.SurfaceLevel = agent.Position.Y;
        agent.Simulate();

        TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water).IsSwimming.Should().BeFalse();
    }

    [Fact]
    public void Given_ScoutExitsWater_When_Simulated_Then_ShouldTransitionOutOfSwimming()
    {
        // Arrange
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: Fixed64.One);

        agent.FrameRequest.IsRequestingSwim = true;
        agent.Simulate();

        // Act - Exit water

        TestWorld.Context.Simulate();

        agent.FrameCondition.Medium = TraversalMedium.Solid;

        agent.Simulate();

        // Assert
        TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water).IsSwimming.Should().BeFalse();
    }

    [Fact]
    public void Given_ScoutInWater_When_Simulated_Then_ShouldApplyWaterDrag()
    {
        // Arrange
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: Fixed64.One);
        var motor = TestRequire.NotNull(agent.Motor);
        var swim = TestRequire.NotNull(motor.Handler.Water);
        var move = motor.Handler.Move;
        swim.IsEnabled = true;

        // Act - Enter Water
        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Forward;
        agent.FrameRequest.Rate = TrekRate.Slow;
        agent.FrameRequest.IsRequestingSwim = true;
        agent.Simulate();

        // Act - Simulate 3 Frames
        for (int i = 0; i < 3; i++)
        {
            TestWorld.Context.Simulate();
            agent.FrameRequest.Direction = Vector3d.Forward;
            agent.FrameRequest.Rate = TrekRate.Slow;
            agent.FrameRequest.IsRequestingSwim = true;
            agent.Simulate();
        }

        // Assert
        // calculate what the velocity should without drag
        Fixed3x3 transposedMatrix = agent.Rotation.ToMatrix3x3();
        Vector3d desiredLocalDirection = Fixed3x3.InverseTransformDirection(transposedMatrix, Vector3d.Forward);
        Fixed64 speed = motor.MaxHoritzontalSpeedInDirection(desiredLocalDirection, TrekRate.Slow);
        Vector3d expectedVelocity = transposedMatrix * (desiredLocalDirection * speed);

        move.FrameVelocity.Magnitude.Should().BeLessThan(expectedVelocity.Magnitude);
    }

    [Fact]
    public void Given_ScoutAtWaterSurface_When_Simulated_Then_ShouldExperienceBuoyancyForces()
    {
        // Arrange
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: Fixed64.One);
        TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water).IsEnabled = true;

        // Act - Simulate entry into water
        TestWorld.Context.Simulate();
        agent.Simulate();

        Fixed64 previousY = agent.Position.Y;

        // Simulate multiple frames of floating
        for (int i = 0; i < 10; i++)
        {
            TestWorld.Context.Simulate();
            agent.Simulate();
        }

        var tolerance = Fixed64.FromRaw(0x0800);
        // Assert
        agent.Position.Y.Should().BeApproximately(previousY, tolerance); // Allow some small float oscillation
    }

    [Fact]
    public void Given_ScoutWithPositiveBuoyancy_When_Simulated_Then_ShouldFloatUp()
    {
        // Arrange
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(startPosition: Vector3d.Down * 5);
        var motor = TestRequire.NotNull(agent.Motor);
        var swim = TestRequire.NotNull(motor.Handler.Water);
        var move = motor.Handler.Move;

        swim.IsEnabled = true;
        swim.BuoyancyFactor = Fixed64.FromRaw(0x180000000L); // ~1.5, meaning agent is more buoyant

        // Act - Simulate multiple frames
        Fixed64 initialY = agent.Position.Y;
        for (int i = 0; i < 10; i++)
        {
            TestWorld.Context.Simulate();
            agent.Simulate();
            if (agent.Position.Y == Fixed64.Zero) // we hit the surface
                break;
        }

        // Assert - Scout should float higher
        agent.Position.Y.Should().BeGreaterThan(initialY);
        move.FrameVelocity.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void Given_ScoutWithLowBuoyancy_When_Simulated_Then_ShouldSink()
    {
        // Arrange
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(startPosition: Vector3d.Down);
        var motor = TestRequire.NotNull(agent.Motor);
        var swim = TestRequire.NotNull(motor.Handler.Water);
        var move = motor.Handler.Move;

        swim.IsEnabled = true;
        swim.BuoyancyFactor = Fixed64.Half; // ~0.5, meaning agent is heavier than water

        // Act - Simulate multiple frames
        Fixed64 initialY = agent.Position.Y;
        for (int i = 0; i < 10; i++)
        {
            TestWorld.Context.Simulate();
            agent.Simulate();
        }

        // Assert - Scout should sink lower
        agent.Position.Y.Should().BeLessThan(initialY);
        move.FrameVelocity.Y.Should().BeLessThan(Fixed64.Zero);
    }

    [Fact]
    public void Given_ScoutResurfacesFromDive_When_BreathWasLow_Then_ShouldRegenerateBreath()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent();
        var swim = TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water);
        swim.UnderwaterTimer = (Fixed64)30;

        // Simulate resurfacing
        swim.IsDiving = false;

        for (int i = 0; i < 10; i++)
        {
            TestWorld.Context.Simulate();
            agent.Simulate();
        }

        swim.UnderwaterTimer.Should().BeLessThan((Fixed64)30);
    }

    [Fact]
    public void Given_DrowningDisabled_When_UnderwaterLong_Then_ShouldNotDrown()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent();
        var swim = TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water);
        swim.CanDrown = false;
        swim.HoldBreathTime = Fixed64.One;
        swim.UnderwaterTimer = Fixed64.One + (Fixed64)2;

        TestWorld.Context.Simulate();
        agent.Simulate();

        swim.IsDrowning.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 0, false)]
    [InlineData(true, 1, true)]
    public void IsDrowning_ShouldRequireEnabledLocomotionAndExactBreathThreshold(
        bool isEnabled,
        int underwaterTime,
        bool expected)
    {
        var swim = new WaterLocomotion
        {
            CanDrown = true,
            HoldBreathTime = Fixed64.One,
            IsEnabled = isEnabled,
            UnderwaterTimer = (Fixed64)underwaterTime
        };

        swim.IsDrowning.Should().Be(expected);
    }

    [Fact]
    public void UpdateDiveTime_ShouldClampShortRemainingBreathRecoveryToZero()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent();
        WaterLocomotion swim = TestRequire.NotNull(agent.Motor.Handler.Water);
        swim.IsDiving = false;
        swim.UnderwaterTimer = Fixed64.Epsilon;

        swim.UpdateDiveTime();

        swim.UnderwaterTimer.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void Given_ScoutDiving_When_MovesUp_Then_ShouldSwimUpward()
    {
        var initialPosition = new Vector3d(0, -2, 0);
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: initialPosition,
            startingMedium: TraversalMedium.Liquid);

        for (int i = 0; i < 10; i++) // Simulate swimming upwards
        {
            TestWorld.Context.Simulate();
            agent.FrameRequest.Direction = Vector3d.Up;
            agent.FrameRequest.Rate = TrekRate.Slow;
            agent.FrameRequest.IsRequestingSwim = true;
            agent.Simulate();
        }

        agent.Position.Y.Should().BeGreaterThan(initialPosition.Y); // Should rise
    }

    [Fact]
    public void Given_ScoutUnderwater_When_OutOfBreath_Then_ShouldTriggerDrowning()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(startPosition: new Vector3d(0, -5, 0), startingMedium: TraversalMedium.Liquid);
        var swim = TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water);

        swim.HoldBreathTime = (Fixed64)3;
        swim.CanDrown = true;

        for (int i = 0; i < 100; i++) // Simulate prolonged underwater time
        {
            TestWorld.Context.Simulate();
            agent.Simulate();
        }

        swim.IsDrowning.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockedBreachRetainsTheLaunchUntilTheHostAcceptsAnExit(bool partialAscent)
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent();
        var motor = agent.Motor;
        motor.Handler.Water!.CanBreachWater = true;
        var jump = TestRequire.NotNull(motor.Handler.Jump);
        int breaches = 0;
        motor.Events.OnStartWaterBreach = () =>
        {
            Assert.True(motor.IsInGas);
            Assert.Equal(1, jump.JumpCount);
            breaches++;
        };
        var request = new TrekRequest { IsRequestingSwim = true, IsRequestingJump = true };

        TestWorld.Context.Simulate();
        Assert.True(motor.TryTraversal(request, out var step, out _, out _));
        Assert.True(step.Y > Fixed64.Zero);
        Assert.Equal(0, breaches);
        var accepted = partialAscent ? step * Fixed64.Half : Vector3d.Zero;
        // The water rose with the actor. A positive step alone does not establish a breach.
        agent.FrameCondition.SurfaceLevel = accepted.Y;
        motor.FinalizeTraversal(accepted, agent.Position, agent.Rotation, agent.FrameCondition);
        TestWorld.Context.LateSimulate();
        Assert.True(motor.IsInLiquid);
        Assert.True(jump.CanJump);
        Assert.Equal(0, jump.JumpCount);
        Assert.Equal(0, breaches);

        TestWorld.Context.Simulate();
        request.Origin = accepted;
        Assert.True(motor.TryTraversal(request, out step, out _, out _));
        Assert.Equal(0, breaches);
        agent.FrameCondition.Medium = TraversalMedium.Gas;
        motor.FinalizeTraversal(accepted + step, accepted, agent.Rotation, agent.FrameCondition);
        TestWorld.Context.LateSimulate();
        Assert.True(motor.IsInGas);
        Assert.Equal(1, jump.JumpCount);
        Assert.Equal(1, breaches);
    }

    [Fact]
    public void Given_SwimmingScout_When_JumpRequested_Then_ShouldBreachWater()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: Fixed64.Zero);
        var motor = TestRequire.NotNull(agent.Motor);
        var swim = TestRequire.NotNull(motor.Handler.Water);
        var jump = TestRequire.NotNull(motor.Handler.Jump);
        var move = motor.Handler.Move;
        swim.CanBreachWater = true;

        bool breached = false;
        agent.Motor.Events.OnStartWaterBreach += () => breached = true;

        // Request a jump while swimming

        agent.FrameRequest.Rate = TrekRate.Stationary;
        agent.FrameRequest.IsRequestingSwim = true;
        agent.FrameRequest.IsRequestingJump = true;
        TestWorld.Context.Simulate();
        agent.Simulate();

        jump.IsJumping.Should().BeTrue();
        breached.Should().BeTrue();
        move.FrameVelocity.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void Given_SwimmingScout_When_JumpRequestedButBreachDisabled_Then_ShouldNotJump()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: Fixed64.Zero);
        var motor = TestRequire.NotNull(agent.Motor);
        var swim = TestRequire.NotNull(motor.Handler.Water);
        var jump = TestRequire.NotNull(motor.Handler.Jump);
        var move = motor.Handler.Move;
        swim.CanBreachWater = false;

        bool breached = false;
        agent.Motor.Events.OnStartWaterBreach += () => breached = true;

        // Request a jump while swimming, but breach is disabled
        agent.FrameRequest.IsRequestingSwim = true;
        agent.FrameRequest.IsRequestingJump = true;
        TestWorld.Context.Simulate();
        agent.Simulate();

        jump.IsJumping.Should().BeFalse();
        breached.Should().BeFalse();
        move.FrameVelocity.Y.Should().BeLessThanOrEqualTo(Fixed64.Zero);
    }

    [Fact]
    public void Given_CoreOnlyLiquidTraversal_When_MovementIsRequested_Then_NoSwimVelocityIsApplied()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: new Vector3d(0, -2, 0),
            startingMedium: TraversalMedium.Liquid,
            surfaceLevel: Fixed64.Zero,
            profile: LocomotionProfile.CreateCoreOnly());
        agent.FrameRequest.Direction = new Vector3d(1, 1, 0);
        agent.FrameRequest.Rate = TrekRate.Fast;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.Water.Should().BeNull();
        agent.Position.X.Should().Be(Fixed64.Zero);
        agent.Position.Z.Should().Be(Fixed64.Zero);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Given_UnavailableWaterLocomotion_When_MovementIsRequested_Then_NoSwimVelocityIsApplied(
        int unavailableState)
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(
            startPosition: new Vector3d(0, -2, 0),
            surfaceLevel: Fixed64.Zero);
        WaterLocomotion water = TestRequire.NotNull(agent.Motor.Handler.Water);
        water.IsEnabled = unavailableState != 0;
        water.CanSwim = unavailableState != 1;
        water.IsSwimming = false;
        agent.FrameRequest.Direction = Vector3d.Right;
        agent.FrameRequest.Rate = TrekRate.Fast;
        agent.FrameRequest.IsRequestingSwim = unavailableState != 2;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Position.X.Should().Be(Fixed64.Zero);
        agent.Motor.Handler.Move.FrameVelocity.X.Should().Be(Fixed64.Zero);
    }

    [Fact]
    public void Given_JumpWithoutWaterLocomotion_When_LiquidBreachIsRequested_Then_JumpIsRejected()
    {
        LocomotionProfile profile = new LocomotionProfileBuilder(includeOptionalLocomotions: false)
            .WithJump()
            .Build();
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startPosition: new Vector3d(0, -2, 0),
            startingMedium: TraversalMedium.Liquid,
            surfaceLevel: Fixed64.Zero,
            profile: profile);
        JumpLocomotion jump = TestRequire.NotNull(agent.Motor.Handler.Jump);
        agent.FrameRequest.IsRequestingJump = true;

        TestWorld.Context.Simulate();
        agent.Simulate();

        agent.Motor.Handler.Water.Should().BeNull();
        jump.IsJumping.Should().BeFalse();
    }

    [Fact]
    public void Given_ScoutBreachesWater_When_ExitsWater_Then_ShouldStopSwimmingAndTriggerStopBreach()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: Fixed64.Zero);
        var motor = TestRequire.NotNull(agent.Motor);
        var swim = TestRequire.NotNull(motor.Handler.Water);
        swim.CanBreachWater = true;

        bool stopBreach = false;
        agent.Motor.Events.OnStopWaterBreach += () => stopBreach = true;

        // Simulate a jump breach
        agent.FrameRequest.IsRequestingSwim = true;
        agent.FrameRequest.IsRequestingJump = true;
        TestWorld.Context.Simulate();
        agent.Simulate();

        for (int i = 0; i < 32; i++)
        {
            TestWorld.Context.Simulate();
            agent.FrameRequest.IsRequestingSwim = true;
            agent.Simulate();
            if (agent.FrameCondition.Medium == TraversalMedium.Liquid)
                break;
        }

        motor.IsInLiquid.Should().BeTrue();
        swim.IsSwimming.Should().BeTrue();
        stopBreach.Should().BeTrue();
    }

    [Fact]
    public void Given_SwimmingScout_When_SwimIsDisabled_Then_ShouldClearTransientState()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(surfaceLevel: Fixed64.One);
        var swim = TestRequire.NotNull(TestRequire.NotNull(agent.Motor).Handler.Water);
        swim.IsEnabled = true;
        swim.IsSwimming = true;
        swim.IsDiving = true;

        // Disabling swim should clear transient state (exercises the !_isEnabled branch at IsEnabled set)
        swim.IsEnabled = false;

        swim.IsSwimming.Should().BeFalse();
        swim.IsDiving.Should().BeFalse();
    }
}
