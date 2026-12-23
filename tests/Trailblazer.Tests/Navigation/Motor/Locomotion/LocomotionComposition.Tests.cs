using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public class LocomotionCompositionTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Given_MinimalProfile_When_MotorIsCreated_Then_OnlyCoreLocomotionsAreInstalled()
    {
        var agent = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Solid,
            profile: LocomotionProfile.CreateCoreOnly());

        agent.Motor.Handler.InstalledKinds.Should().Be(LocomotionKind.Core);
        Assert.NotNull(agent.Motor.Handler.Move);
        Assert.NotNull(agent.Motor.Handler.Fall);
        Assert.NotNull(agent.Motor.Handler.Platform);
        agent.Motor.Handler.Jump.Should().BeNull();
        agent.Motor.Handler.Slide.Should().BeNull();
        agent.Motor.Handler.Water.Should().BeNull();
        agent.Motor.Handler.Fly.Should().BeNull();
        agent.Motor.Handler.Climb.Should().BeNull();
    }

    [Fact]
    public void ReaffirmingEnabledLocomotions_ShouldPreserveTheirActiveTransientState()
    {
        var fall = new FallLocomotion { IsFalling = true, FallStart = (Fixed64)3 };
        var jump = new JumpLocomotion { IsJumping = true, IsHoldingJump = true };
        var slide = new SlideLocomotion { IsSliding = true };

        fall.IsEnabled = true;
        jump.IsEnabled = true;
        slide.IsEnabled = true;

        fall.IsFalling.Should().BeTrue();
        fall.FallStart.Should().Be((Fixed64)3);
        jump.IsJumping.Should().BeTrue();
        jump.IsHoldingJump.Should().BeTrue();
        slide.IsSliding.Should().BeTrue();
    }

    [Fact]
    public void Given_NavigatorOverride_When_Initialized_Then_CustomProfileIsUsed()
    {
        using TrailblazerWorldContext context = TrailblazerWorldContext.CreateOwned();
        var navigator = new MinimalProfileNavigator(context);
        navigator.Setup(Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        navigator.Initialize(new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            SurfaceLevel = Fixed64.Zero,
            GroundState = new GroundCondition()
        });
        var motor = TestRequire.NotNull(navigator.Motor);

        motor.Handler.InstalledKinds.Should().Be(LocomotionKind.Core);
        motor.Handler.Jump.Should().BeNull();
        motor.Handler.Water.Should().BeNull();
        motor.Handler.Fly.Should().BeNull();
        motor.Handler.Climb.Should().BeNull();
    }

    [Fact]
    public void Given_MinimalProfile_When_JumpRequested_Then_JumpIsIgnored()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent(
            profile: LocomotionProfile.CreateCoreOnly());

        agent.FrameRequest.IsRequestingJump = true;
        agent.Simulate();

        agent.Position.Y.Should().Be(Fixed64.Zero);
        agent.Motor.IsOnSolid.Should().BeTrue();
        agent.Motor.Handler.Jump.Should().BeNull();
    }

    [Fact]
    public void Given_MinimalProfile_When_SwimInputRequested_Then_InputDoesNotMoveAgent()
    {
        var agent = MockMotorAgentTestFactory.CreateWaterAgent(
            profile: LocomotionProfile.CreateCoreOnly());

        TestWorld.Context.Simulate();
        agent.FrameRequest.Direction = Vector3d.Forward;
        agent.FrameRequest.Speed = TrekSpeed.Fast;
        agent.Simulate();

        agent.Position.X.Should().Be(Fixed64.Zero);
        agent.Position.Z.Should().Be(Fixed64.Zero);
        agent.Motor.Handler.Water.Should().BeNull();
    }

    [Fact]
    public void Given_MinimalProfile_OnSteepSlope_When_Simulated_Then_FallStartsWithoutSlideModule()
    {
        var slopeAngle = FixedMath.DegToRad((Fixed64)60);
        var platform = MockMotorAgentTestFactory.CreatePlatformTransform(
            platformRotation: FixedQuaternion.FromEulerAngles(slopeAngle, Fixed64.Zero, Fixed64.Zero));

        var profile = LocomotionProfile.CreateCoreOnly();
        profile.Move.SlopeLimit = (Fixed64)45;

        var agent = MockMotorAgentTestFactory.CreatePlatformAgent(
            platformMatrix: platform,
            surfaceNormal: platform.Up,
            profile: profile);
        var motor = TestRequire.NotNull(agent.Motor);

        TestWorld.Context.Simulate();
        agent.Simulate();

        motor.Handler.Slide.Should().BeNull();
        TestRequire.NotNull(motor.Handler.Fall).IsFalling.Should().BeTrue();
    }

    [Fact]
    public void Given_DefaultMotor_When_ReconfiguredToMinimalProfile_Then_OptionalLocomotionsAreRemoved()
    {
        var agent = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        var motor = TestRequire.NotNull(agent.Motor);
        TestRequire.NotNull(motor.Handler.Jump).RegisterJump();

        motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());

        motor.Handler.InstalledKinds.Should().Be(LocomotionKind.Core);
        motor.Handler.Jump.Should().BeNull();
        Assert.NotNull(motor.Handler.Platform);
        motor.Handler.Slide.Should().BeNull();
        motor.Handler.Water.Should().BeNull();
        motor.Handler.Fly.Should().BeNull();
        agent.Motor.Handler.Climb.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void DisabledMoveResumesAcceptedGravityAfterMotorRoundTrip(bool useMemoryPack)
    {
        var context = TestWorld.Context;
        context.SetFrameRate(16);
        var source = MockMotorAgentTestFactory.CreateFallingAgent(startVelocity: Vector3d.Zero);
        source.Motor.Handler.Move.IsEnabled = false;
        source.Motor.Handler.Forces.GravityForce = (Fixed64)8;
        context.Simulate();
        source.Simulate();
        context.LateSimulate();
        Assert.Equal(Vector3d.Down * Fixed64.Half, source.Motor.Handler.Move.FrameVelocity);

        var snapshot = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);
        var restored = MockMotorAgentTestFactory.CreateFallingAgent(source.Position, Vector3d.Zero);
        SerializationUtility.PopulateRecord(restored.Motor, snapshot, useMemoryPack);
        Assert.False(restored.Motor.Handler.Move.IsEnabled);

        context.Simulate();
        source.Simulate();
        restored.Simulate();
        context.LateSimulate();
        Assert.Equal(Vector3d.Down, source.Velocity);
        Assert.Equal(source.Velocity, restored.Velocity);
        Assert.Equal(source.Position, restored.Position);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_MinimalProfile_ShouldPreserveInstalledKinds(bool useMemoryPack)
    {
        var source = MockMotorAgentTestFactory.CreateMockAgent(
            startingMedium: TraversalMedium.Solid,
            profile: LocomotionProfile.CreateCoreOnly());
        source.Motor.Handler.Move.Speeds = new TrekSpeeds(Fixed64.Zero, Fixed64.One, Fixed64.Two);
        source.Motor.Handler.Fall.IsFalling = true;
        object payload = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);

        var target = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        SerializationUtility.PopulateRecord(target.Motor, payload, useMemoryPack);

        target.Motor.Handler.InstalledKinds.Should().Be(LocomotionKind.Core);
        Assert.Equal(source.Motor.Handler.Move.Speeds, target.Motor.Handler.Move.Speeds);
        target.Motor.Handler.Fall.IsFalling.Should().BeTrue();
        target.Motor.Handler.Jump.Should().BeNull();
        Assert.NotNull(target.Motor.Handler.Platform);
        target.Motor.Handler.Slide.Should().BeNull();
        target.Motor.Handler.Water.Should().BeNull();
        target.Motor.Handler.Fly.Should().BeNull();
        target.Motor.Handler.Climb.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RoundTrip_DefaultProfile_ShouldLoadAllModules_WhenInstalledKindsUsesDeclaredDefault(bool useMemoryPack)
    {
        var source = MockMotorAgentTestFactory.CreateJumpReadyAgent();
        object payload = SerializationUtility.SerializeRecord(source.Motor, useMemoryPack);

        var target = MockMotorAgentTestFactory.CreateJumpReadyAgent(
            profile: LocomotionProfile.CreateCoreOnly());
        SerializationUtility.PopulateRecord(target.Motor, payload, useMemoryPack);

        target.Motor.Handler.InstalledKinds.Should().Be(LocomotionKind.All);
        Assert.NotNull(target.Motor.Handler.Jump);
        Assert.NotNull(target.Motor.Handler.Platform);
        Assert.NotNull(target.Motor.Handler.Slide);
        Assert.NotNull(target.Motor.Handler.Water);
        Assert.NotNull(target.Motor.Handler.Fly);
        Assert.NotNull(target.Motor.Handler.Climb);
    }

    [Fact]
    public void ResetDuringPreparedMotion_DiscardsTheWholeRequestBeforeReusingTheHandler()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var navigator = new MinimalProfileNavigator(context);
        var ground = new TrekCondition
        {
            Medium = TraversalMedium.Solid,
            GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
        };
        navigator.Activate(context, ground, Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        var motor = navigator.Motor!;
        var handler = motor.Handler;
        var steering = navigator.Steering;
        context.Simulate();
        navigator.Simulate();
        navigator.AddPositionDelta(Vector3d.Right);
        navigator.AddLocomotionDisplacement(Vector3d.Forward);
        navigator.ApplyRotationDelta(FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.Half));
        Assert.Throws<InvalidOperationException>(() => navigator.Initialize(ground));
        Assert.Same(steering, navigator.Steering);
        navigator.Reset();
        Assert.Null(navigator.Motor);
        Assert.False(motor.TraversalInProgress);
        context.LateSimulate();

        navigator.Activate(context, ground, Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        Assert.Same(handler, navigator.Motor!.Handler);
        context.Simulate();
        navigator.Simulate();
        navigator.LateSimulate();
        context.LateSimulate();
        Assert.Equal(Fixed64.Zero, navigator.Position.X);
        Assert.Equal(Fixed64.Zero, navigator.Position.Z);
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
        navigator.Reset();
    }

    [Fact]
    public void DetachedHandlerCanStillReceiveItsOwnProfileRecord()
    {
        var source = new LocomotionHandler(LocomotionProfile.CreateCoreOnly());
        var target = new LocomotionHandler();
        var payload = SerializationUtility.SerializeRecord(source, false);
        SerializationUtility.PopulateRecord(target, payload, false);
        Assert.Equal(LocomotionKind.Core, target.InstalledKinds);
        Assert.NotSame(source.Move, target.Move);
    }

    [Fact]
    public void RetainedProfileSurvivesNavigatorValidationAndReuse()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var navigator = new MinimalProfileNavigator(context);
        var condition = new TrekCondition { Medium = TraversalMedium.Solid, GroundState = new GroundCondition() };
        navigator.Activate(context, condition, Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        var snapshot = SerializationUtility.SerializeRecord(navigator, false);
        SerializationUtility.PopulateRecord(navigator, snapshot, false);
        Assert.Equal(LocomotionKind.Core, navigator.Motor!.Handler.InstalledKinds);
        navigator.Reset();
        navigator.Activate(context, condition, Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        var retained = navigator.Motor.Handler.Fall;
        retained.IsFalling = true;
        navigator.Reset();
        navigator.Activate(context, condition, Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        var motor = navigator.Motor!;
        Assert.Same(retained, motor.Handler.Fall);
        Assert.False(retained.IsFalling);
        var move = motor.Handler.Move;
        motor.Handler.IsInControl = false;
        navigator.Reset();
        navigator.Activate(context, condition, Vector3d.Zero, PathTestFactory.DefaultNavigationProfile);
        Assert.Same(move, motor.Handler.Move);
        Assert.True(motor.Handler.IsInControl);
        navigator.Reset();
    }

    [Fact]
    public void ReinitializeWithoutProfileRestoresDefaultsAndReleasesPreviousModules()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var profile = LocomotionProfile.CreateCoreOnly();
        var condition = new TrekCondition { Medium = TraversalMedium.Gas };
        var motor = new NavMotor(context, condition, profile);
        profile.Fall.IsFalling = true;

        motor.OnInitialize(condition);

        Assert.Equal(LocomotionKind.All, motor.Handler.InstalledKinds);
        Assert.NotSame(profile.Move, motor.Handler.Move);
        Assert.False(profile.Fall.IsFalling);
        var other = new NavMotor(context, condition, profile);
        Assert.Same(profile.Move, other.Handler.Move);
    }

    [Fact]
    public void DetachingReleasesTheClockAndDisposedHandlersCannotClaimReplacements()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(context, new TrekCondition());
        var jump = motor.Handler.Jump!;
        motor.Handler.Remove<JumpLocomotion>();
        var unbound = new LocomotionHandler();
        unbound.Replace(jump);
        Assert.Throws<InvalidOperationException>(() => jump.RegisterJump());

        var pending = LocomotionProfile.CreateDefault();
        var original = motor.Handler.Move;
        context.Dispose();
        Assert.Throws<ObjectDisposedException>(() => motor.Handler.ApplyProfile(pending));
        Assert.Same(original, motor.Handler.Move);
        unbound.ApplyProfile(pending);
        Assert.Same(pending.Move, unbound.Move);
    }

    private sealed class MinimalProfileNavigator : Navigator
    {
        private readonly LocomotionProfile _profile = LocomotionProfile.CreateCoreOnly();

        public MinimalProfileNavigator(TrailblazerWorldContext context)
            : base(context)
        {
        }

        public override void CheckTrekCondition()
        {
        }

        protected override LocomotionProfile CreateLocomotionProfile()
        {
            return _profile;
        }
    }
}
