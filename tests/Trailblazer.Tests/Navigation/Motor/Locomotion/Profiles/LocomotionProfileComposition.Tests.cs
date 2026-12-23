using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

[Collection("TrailblazerCollection")]
public sealed class LocomotionProfileCompositionTests : IDisposable
{
    public void Dispose()
    {
        TestWorld.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void DefaultSlopeTuningBelongsToOneActor()
    {
        var first = LocomotionProfile.CreateDefault();
        var second = LocomotionProfile.CreateDefault();
        var firstKeys = first.Move.SlopeSpeedMultiplier.Keyframes;
        var secondKeys = second.Move.SlopeSpeedMultiplier.Keyframes;
        Assert.NotSame(firstKeys, secondKeys);
        Assert.NotSame(firstKeys, MoveLocomotion.DefaultSlopeSpeedModifier.Keyframes);
        var original = secondKeys[0];
        firstKeys[0] = new FixedCurveKey(original.Time, Fixed64.Zero);
        Assert.Equal(original, secondKeys[0]);
    }

    [Fact]
    public void CreateForActorCopiesTuningWithoutContinuingTheSourceActorsTraversal()
    {
        var source = TestWorld.Bind(new LocomotionHandler()).ToProfile();
        source.Move.Speeds = new TrekSpeeds((Fixed64)2, (Fixed64)5, (Fixed64)9);
        source.Move.FrameVelocity = Vector3d.Right;
        source.Move.SlopeSpeedMultiplier = new FixedCurve(FixedCurveMode.Step,
            new FixedCurveKey(default, Fixed64.One), new FixedCurveKey(default, Fixed64.Two));
        source.Fall.IsFalling = true;
        source.Fall.CanControlDescent = true;
        source.Platform.HeightAdjust = Fixed64.Two;
        source.Platform.PlatformVelocity = Vector3d.Forward;
        source.Jump!.BaseJumpHeight = (Fixed64)3;
        source.Jump.RegisterJump();
        source.Slide!.IsEnabled = false;
        source.Slide.SlidingSpeed = Fixed64.Two;
        source.Water!.Speeds = TrekSpeeds.FromMaximum((Fixed64)6);
        source.Water.IsSwimming = true;
        source.Fly!.MaxAscendSpeed = (Fixed64)4;
        source.Fly.IsFlying = true;
        source.Climb!.AllowLateralTraverse = false;
        source.Climb.ClimbResolver = new Resolver();
        source.Climb.IsClimbing = true;

        var actor = source.CreateForActor();
        Assert.Equal(LocomotionKind.All, actor.InstalledKinds);
        Assert.Equal(source.Move.Speeds, actor.Move.Speeds);
        actor.Move.Speeds = default;
        Assert.Equal(new TrekSpeeds((Fixed64)2, (Fixed64)5, (Fixed64)9), source.Move.Speeds);
        Assert.Equal(Vector3d.Zero, actor.Move.FrameVelocity);
        Assert.Equal(source.Move.SlopeSpeedMultiplier, actor.Move.SlopeSpeedMultiplier);
        Assert.NotSame(source.Move.SlopeSpeedMultiplier.Keyframes, actor.Move.SlopeSpeedMultiplier.Keyframes);
        Assert.True(actor.Fall.CanControlDescent);
        Assert.False(actor.Fall.IsFalling);
        Assert.Equal(Fixed64.Two, actor.Platform.HeightAdjust);
        Assert.Equal(Vector3d.Zero, actor.Platform.PlatformVelocity);
        Assert.Equal((Fixed64)3, actor.Jump!.BaseJumpHeight);
        Assert.Equal(0, actor.Jump.JumpCount);
        Assert.False(actor.Jump.IsCoolingDown);
        Assert.Throws<InvalidOperationException>(actor.Jump.RegisterJump);
        Assert.False(actor.Slide!.IsEnabled);
        Assert.Equal(Fixed64.Two, actor.Slide.SlidingSpeed);
        Assert.Equal((Fixed64)6, actor.Water!.Speeds.Fast);
        Assert.False(actor.Water.IsSwimming);
        Assert.Equal((Fixed64)4, actor.Fly!.MaxAscendSpeed);
        Assert.False(actor.Fly.IsFlying);
        Assert.False(actor.Climb!.AllowLateralTraverse);
        Assert.False(actor.Climb.IsClimbing);
        Assert.Null(actor.Climb.ClimbResolver);

        var motor = MockMotorAgentTestFactory.CreateJumpReadyAgent(profile: actor).Motor;
        Assert.Same(actor.Jump, motor.Handler.Jump);
        motor.Handler.Jump!.RegisterJump();
        actor.Slide.IsEnabled = true;
        Assert.False(source.Slide.IsEnabled);
        Assert.Equal(1, source.Jump.JumpCount);
        Assert.Equal(Vector3d.Right, source.Move.FrameVelocity);
    }

    [Fact]
    public void CreateForActorPreservesAbsentSlotsAndUninitializedSlopeCurve()
    {
        var source = LocomotionProfile.CreateCoreOnly();
        source.Move.ModifySpeedOnSlope = false;
        source.Move.SlopeSpeedMultiplier = default;
        var copy = source.CreateForActor();
        Assert.Equal(LocomotionKind.Core, copy.InstalledKinds);
        Assert.False(copy.Move.ModifySpeedOnSlope);
        Assert.Null(copy.Move.SlopeSpeedMultiplier.Keyframes);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredDefaultCurveDoesNotAliasAnotherActor(bool memoryPack)
    {
        var payload = SerializationUtility.SerializeRecord(new MoveLocomotion(), memoryPack);
        var first = new MoveLocomotion();
        var second = new MoveLocomotion();
        SerializationUtility.PopulateRecord(first, payload, memoryPack);
        SerializationUtility.PopulateRecord(second, payload, memoryPack);
        Assert.Equal(MoveLocomotion.DefaultSlopeSpeedModifier, first.SlopeSpeedMultiplier);
        Assert.NotSame(first.SlopeSpeedMultiplier.Keyframes, second.SlopeSpeedMultiplier.Keyframes);
    }

    [Fact]
    public void Constructor_ShouldThrow_WhenMoveIsNull()
    {
        Action act = () => new LocomotionProfile(
            null!,
            new FallLocomotion());

        act.Should().Throw<ArgumentNullException>()
            .WithParameterName("move");
    }

    [Fact]
    public void Constructor_ShouldThrow_WhenFallIsNull()
    {
        Action act = () => new LocomotionProfile(
            new MoveLocomotion(),
            null!);

        act.Should().Throw<ArgumentNullException>()
            .WithParameterName("fall");
    }

    [Fact]
    public void InstalledKinds_ShouldReflectInstalledModules()
    {
        var coreOnly = LocomotionProfile.CreateCoreOnly();
        var full = LocomotionProfile.CreateDefault();
        var mixed = new LocomotionProfile(
            new MoveLocomotion(),
            new FallLocomotion(),
            jump: new JumpLocomotion(),
            water: new WaterLocomotion());

        coreOnly.InstalledKinds.Should().Be(LocomotionKind.Core);
        full.InstalledKinds.Should().Be(LocomotionKind.All);
        mixed.InstalledKinds.Should().Be(LocomotionKind.Core | LocomotionKind.Jump | LocomotionKind.Water);
        Assert.NotNull(mixed.Platform);
        mixed.Water.Should().NotBeNull();
    }

    [Fact]
    public void CreateBuilder_ShouldSeedDefaultOptionalModules()
    {
        var builder = new LocomotionProfileBuilder();
        var profile = builder.Build();

        profile.InstalledKinds.Should().Be(LocomotionKind.All);
        Assert.NotNull(profile.Platform);
        Assert.NotNull(profile.Jump);
        Assert.NotNull(profile.Slide);
        Assert.NotNull(profile.Water);
        Assert.NotNull(profile.Fly);
        Assert.NotNull(profile.Climb);
    }

    [Fact]
    public void Builder_ShouldRespectWithAndWithoutCompositionChanges()
    {
        var move = new MoveLocomotion();
        var fall = new FallLocomotion();
        var platform = new PlatformLocomotion();
        var jump = new JumpLocomotion();
        var fly = new FlyLocomotion();
        var climb = new ClimbLocomotion();

        var profile = new LocomotionProfileBuilder(includeOptionalLocomotions: false)
            .WithMove(move)
            .WithFall(fall)
            .WithPlatform(platform)
            .WithJump(jump)
            .WithoutJump()
            .WithJump(jump)
            .WithSlide()
            .WithoutSlide()
            .WithWater()
            .WithoutWater()
            .WithFly(fly)
            .WithoutFly()
            .WithFly(fly)
            .WithClimb(climb)
            .WithoutClimb()
            .WithClimb(climb)
            .Build();

        profile.Move.Should().BeSameAs(move);
        profile.Fall.Should().BeSameAs(fall);
        Assert.NotNull(profile.Platform);
        profile.Jump.Should().BeSameAs(jump);
        profile.Slide.Should().BeNull();
        profile.Water.Should().BeNull();
        profile.Fly.Should().BeSameAs(fly);
        profile.Climb.Should().BeSameAs(climb);
        profile.InstalledKinds.Should().Be(LocomotionKind.Core | LocomotionKind.Jump | LocomotionKind.Fly | LocomotionKind.Climb);
    }

    [Fact]
    public void Builder_ShouldThrow_WhenCoreLocomotionsAreNull()
    {
        var builder = new LocomotionProfileBuilder(includeOptionalLocomotions: false);

        Action withMove = () => builder.WithMove(null!);
        Action withFall = () => builder.WithFall(null!);

        withMove.Should().Throw<ArgumentNullException>()
            .WithParameterName("move");
        withFall.Should().Throw<ArgumentNullException>()
            .WithParameterName("fall");
    }

    [Fact]
    public void Builder_ShouldInstallExactOptionalLocomotionInstances()
    {
        var slide = new SlideLocomotion();
        var water = new WaterLocomotion();

        LocomotionProfile profile = new LocomotionProfileBuilder(includeOptionalLocomotions: false)
            .WithSlide(slide)
            .WithWater(water)
            .Build();

        profile.Slide.Should().BeSameAs(slide);
        profile.Water.Should().BeSameAs(water);
        profile.InstalledKinds.Should().Be(
            LocomotionKind.Core | LocomotionKind.Slide | LocomotionKind.Water);
    }

    [Fact]
    public void CreateBuilderFromHandler_ShouldPreserveInstalledInstances()
    {
        var handler = new LocomotionHandler();
        handler.Remove<SlideLocomotion>().Should().BeTrue();
        handler.Remove<WaterLocomotion>().Should().BeTrue();

        var builder = LocomotionProfileBuilder.FromHandler(handler);
        var profile = builder.Build();

        profile.Move.Should().BeSameAs(handler.Move);
        profile.Fall.Should().BeSameAs(handler.Fall);
        profile.Platform.Should().BeSameAs(handler.Platform);
        profile.Jump.Should().BeSameAs(handler.Jump);
        profile.Slide.Should().BeNull();
        profile.Water.Should().BeNull();
        profile.Fly.Should().BeSameAs(handler.Fly);
        profile.Climb.Should().BeSameAs(handler.Climb);
    }

    private sealed class Resolver : IClimbAffordanceResolver
    {
        public bool TryResolveClimbAffordance(TrekRequest request, TransitState currentState, out ClimbAffordanceSnapshot snapshot)
            => throw new InvalidOperationException("A profile must not consult its source actor's resolver.");
    }
}
