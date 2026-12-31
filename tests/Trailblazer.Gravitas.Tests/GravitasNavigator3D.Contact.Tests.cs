using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas.Queries;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Heightmaps;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DContactTests
{
    [Theory]
    [InlineData(HeightmapGroundingMode.SurfaceLevelOnly)]
    [InlineData(HeightmapGroundingMode.SurfaceLevelAndPosition)]
    public void HeightmapSettings_ShouldPreserveAcceptedPoseAndPhysicalSupport(HeightmapGroundingMode mode)
    {
        CommitWithHeightmap(mode).Should().Be(CommitWithHeightmap(HeightmapGroundingMode.Disabled));

        static (Vector3d Root, Fixed64 Surface, Vector3d Normal, Fixed64 Friction)
            CommitWithHeightmap(HeightmapGroundingMode groundingMode)
        {
            using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
            using GravitasNavigatorActor actor = fixture.CreateActor();
            var origin = new Vector3d(fixture.StartFoot.X, Fixed64.Zero, fixture.StartFoot.Z);
            HeightmapSurface heightmap = HeightmapSurface.FromHeights(
                "conflicting-ground",
                new Fixed64[,] { { Fixed64.One } },
                origin,
                Fixed64.One,
                new HeightmapCompression(Fixed64.Zero, Fixed64.One));
            fixture.Trailblazer.Heightmaps.Register(heightmap, (Fixed64)(-2), (Fixed64)2).Should().BeTrue();
            fixture.Trailblazer.Heightmaps.TrySampleGround(actor.Navigator.FootPosition, out var sample)
                .Should().BeTrue();
            sample.GroundY.Should().Be(Fixed64.One);
            actor.Navigator.ConfigureHeightmapGrounding(groundingMode, heightmap.Name);

            fixture.Step(actor);

            actor.Navigator.HeightmapGrounding.Mode.Should().Be(groundingMode);
            actor.Navigator.HeightmapGrounding.LayerName.Should().Be(heightmap.Name);
            actor.Navigator.Position.Should().Be(actor.Body.Position3d).And.Be(fixture.StartRoot);
            NavMotor motor = actor.Navigator.Motor!;
            motor.IsOnSolid.Should().BeTrue();
            motor.CurrentState.SurfaceLevel.Should().Be(-Fixed64.Half);
            GroundCondition ground = motor.CurrentState.GroundState.GetValueOrDefault();
            ground.SurfaceNormal.Should().Be(Vector3d.Up);
            ground.SurfaceFriction.Should().Be(Fixed64.Quarter);
            return (actor.Navigator.Position, motor.CurrentState.SurfaceLevel, ground.SurfaceNormal, ground.SurfaceFriction);
        }
    }

    [Fact]
    public void SupportWithoutCarrierIdentity_ShouldGroundWithoutEnablingPlatformCarry()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            addWall: false,
            addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor();

        fixture.Step(actor);

        NavMotor motor = actor.Navigator.Motor!;
        motor.IsOnSolid.Should().BeTrue();
        GroundCondition ground = motor.CurrentState.GroundState.GetValueOrDefault();
        ground.SurfaceNormal.Should().Be(Vector3d.Up);
        ground.Platform.Id.Should().Be(0);
        ground.Platform.Inert.Should().BeTrue();
        motor.Handler.Platform.ActivePlatform.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DownwardFacingContactShouldClearOldSupportOnACompleteMiss(bool bounded)
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            addWall: false,
            addSupport: true,
            supportCenterY: Fixed64.Zero);
        // Probe from beneath the slab without embedding the actor in it.
        using GravitasNavigatorActor actor = fixture.CreateActor(
            position: Vector3d.Down * Fixed64.One,
            supportProbeOffset: Fixed64.One,
            carrierIdResolver: _ => 3);
        if (bounded)
            actor.Navigator.ConfigureSupportQueryBudget(new PhysicsQueryBudget(8192, 8192, 8192),
                new PhysicsQueryScratch(128, 16));

        fixture.Step(actor);

        actor.Navigator.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        actor.Navigator.LastSupportQueryExecutionStatus.Should().Be(bounded
            ? PhysicsQueryExecutionStatus.Completed : null);
        actor.Navigator.Motor!.IsInGas.Should().BeTrue();
        actor.Navigator.Motor.CurrentState.GroundState.Should().BeNull();
        actor.Navigator.Motor.Handler.Platform.ActivePlatform.Should().BeNull();
    }

    [Fact]
    public void NegativeCarrierIdentity_ShouldRejectTheResolvedContactBeforeCommit()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            addWall: false,
            addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor(
            carrierIdResolver: _ => -1);
        fixture.Prepare(actor);
        fixture.Gravitas.LateSimulate();

        Action commit = actor.Navigator.LateSimulate;

        commit.Should().Throw<ArgumentException>();
        var motor = actor.Navigator.Motor!;
        motor.TraversalInProgress.Should().BeTrue();
        actor.Navigator.Reset();
        actor.Navigator.Motor.Should().BeNull();
        motor.TraversalInProgress.Should().BeFalse();
    }

    [Fact]
    public void SupportProbe_ShouldPublishTheResolvedGroundContactAndCarrier()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            addWall: false,
            addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor(
            carrierIdResolver: _ => 7);

        fixture.Step(actor);

        actor.Navigator.Motor!.IsOnSolid.Should().BeTrue();
        GroundCondition ground = actor.Navigator.Motor.CurrentState.GroundState.GetValueOrDefault();
        ground.SurfaceNormal.Should().Be(Vector3d.Up);
        ground.SurfaceFriction.Should().Be(Fixed64.Quarter);
        ground.Platform.Id.Should().Be(7);
        PlatformSnapshot platform = actor.Navigator.Motor.Handler.Platform.ActivePlatform.GetValueOrDefault();
        platform.Id.Should().Be(7);
        platform.SupportsKinematicMotion.Should().BeTrue();
    }

    [Fact]
    public void MovingSupport_ShouldApplyPlatformTranslationBeforeTheAcceptedRotation()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            addWall: false,
            addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor(
            carrierIdResolver: _ => 11);
        fixture.Step(actor);

        Vector3d initialRoot = actor.Navigator.Position;
        Vector3d supportLocalRoot = fixture.SupportTransform!.InverseTransformPoint(initialRoot);
        FixedQuaternion supportLocalRotation =
            fixture.SupportTransform.WorldRotation.Inverse() * actor.Navigator.Rotation;

        FixedQuaternion platformRotation = FixedQuaternion.FromAxisAngle(
            Vector3d.Up,
            Fixed64.PiOver4);
        fixture.SupportTransform.LocalPosition += Vector3d.Right * Fixed64.Quarter;
        fixture.SupportTransform.LocalRotation = platformRotation;

        Vector3d expectedRoot = fixture.SupportTransform.TransformPoint(supportLocalRoot);
        FixedQuaternion expectedRotation = (
            fixture.SupportTransform.WorldRotation * supportLocalRotation).Normalized;
        fixture.SupportTransform.TryGetLocalToWorldMatrix(out Fixed4x4 expectedSupportTransform)
            .Should().BeTrue();

        fixture.Step(actor);

        PlatformSnapshot refreshed = actor.Navigator.Motor!.Handler.Platform.ActivePlatform.GetValueOrDefault();
        refreshed.Transform.Should().Be(expectedSupportTransform);
        actor.Navigator.Motor.CurrentState.SurfaceLevel.Should().Be(Fixed64.FromFraction(-1, 2));

        fixture.Step(actor);

        actor.Navigator.Position.Should().NotBe(initialRoot);
        actor.Navigator.Position.Should().Be(expectedRoot);
        actor.Body.Position3d.Should().Be(expectedRoot);
        FixedQuaternion.Angle(actor.Navigator.Rotation, expectedRotation)
            .Should().BeLessThan(Fixed64.FromFraction(1, 1000));
        actor.Navigator.Rotation.Should().Be(actor.Body.Rotation);

        FixedQuaternion acceptedRotation = actor.Navigator.Rotation;
        fixture.Step(actor);
        fixture.Step(actor);

        actor.Navigator.Turning!.TargetReached.Should().BeTrue();
        FixedQuaternion.Angle(actor.Navigator.Rotation, acceptedRotation)
            .Should().BeLessThan(Fixed64.FromFraction(1, 1000));
    }

    [Fact]
    public void CarrierYawFollowsVoluntaryPitchAndKeepsTheDeflectedGoalActive()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = fixture.CreateActor(rotation: FixedQuaternion.Identity, carrierIdResolver: _ => 11);
        var navigator = actor.Navigator;
        fixture.Step(actor);
        fixture.SupportTransform!.LocalRotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.PiOver4);
        fixture.Step(actor);

        // The sampled yaw drives this frame. Pitch makes reversing the product observable.
        var platform = navigator.Motor!.Handler.Platform;
        platform.GetPlatformInfluence(navigator.FootPosition, navigator.Rotation, out _, out var yaw);
        var direction = Vector3d.Forward + Vector3d.Up;
        var pitch = FixedQuaternion.FromDirection(direction);
        navigator.Turning!.RetargetTurnDirection(navigator.Forward, direction, Fixed64.One);
        var composed = (pitch * yaw).Normalized;
        Assert.NotEqual((yaw * pitch).Normalized, composed);

        fixture.Prepare(actor);
        Assert.Equal(composed, actor.Body.RotationTransform.WorldRotation);
        Assert.Equal(FixedQuaternion.Identity, navigator.Rotation);
        fixture.Resolve(actor);
        Assert.Equal(actor.Body.Rotation, navigator.Rotation);
        Assert.Equal(composed.Rotate(Vector3d.Forward), navigator.Forward);
        Assert.False(navigator.Turning.TargetReached);

        fixture.Step(actor);
        // Reattaching in carrier space can round quaternion components by one fixed-point unit.
        Assert.Equal(actor.Body.Rotation, navigator.Rotation);
        FixedQuaternion.Angle(navigator.Rotation, pitch)
            .Should().BeLessThan(Fixed64.FromFraction(1, 1000));
        Assert.True(navigator.Turning.TargetReached);
    }

    [Fact]
    public void SupportedInputTurn_ShouldCommitTheTurnedPoseAndRefreshContact()
    {
        using var fixture = new GravitasNavigatorScenarioFixture(
            addWall: false,
            addSupport: true);
        using GravitasNavigatorActor actor = fixture.CreateActor(
            rotation: FixedQuaternion.Identity,
            carrierIdResolver: _ => 13);
        fixture.Step(actor);

        actor.Navigator.ApplyInputTrekRequest(facingDirection: Vector3d.Right);
        fixture.Prepare(actor);
        FixedQuaternion requestedRotation = actor.Body.RotationTransform.WorldRotation;
        requestedRotation.Should().NotBe(FixedQuaternion.Identity);

        fixture.Resolve(actor);

        actor.Navigator.Rotation.Should().Be(requestedRotation);
        actor.Body.Rotation.Should().Be(requestedRotation);
        GroundCondition ground = actor.Navigator.Motor!.CurrentState.GroundState.GetValueOrDefault();
        ground.Platform.Id.Should().Be(13);
        ground.SurfaceNormal.Should().Be(Vector3d.Up);
    }
}
