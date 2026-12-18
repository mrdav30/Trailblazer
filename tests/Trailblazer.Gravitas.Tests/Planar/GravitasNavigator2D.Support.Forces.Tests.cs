using System;
using FixedMathSharp;
using Gravitas;
using GridForge.Grids;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

/// <content>Compares side-view and spatial environments across synchronized physics steps.</content>
public sealed partial class GravitasNavigator2DSupportTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(false, true)]
    [InlineData(true, true)]
#endif
    public void BothAdaptersApplyGravityOnceAndResumeWorldLimitsAfterRestore(bool planarDiver, bool memoryPack)
    {
        // GravitasNavigator2D requires a pure 2D world. Advance both worlds at the same rate.
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        navigation.Forces.TerminalVelocity = (Fixed64)3;

        using var fixture = new GravitasAirborneScenarioFixture();
        var spatialWorld = fixture.Trailblazer;
        spatialWorld.SetFrameRate(16);
        fixture.Gravitas.SetFrameRate(16);
        spatialWorld.Forces.GravityForce = (Fixed64)16;
        spatialWorld.Forces.TerminalVelocity = (Fixed64)3;

        using var spatial = fixture.CreateAirborneActor();
        var body = CreateCapsule(physics, new Vector2d(0, 2), Standing);
        using var planar = new GravitasNavigator2D(navigation, body, MapId,
            new Guid("65c4c1cc-aea6-45c1-9be7-1091dbba9d17"), Standing, NavigationMotorSettings2D.SideView(default),
            supportProbeDistance: Fixed64.Quarter);
        planar.RefreshSupport();

        var actor3D = spatial.Navigator;
        var diver = planarDiver ? planar.Motor.Handler.Forces : actor3D.Motor!.Handler.Forces;
        diver.TerminalVelocity = null;
        Step(Fixed64.One, Fixed64.One);
        Step(Fixed64.Two, Fixed64.Two);
        Step((Fixed64)3, (Fixed64)3);

        // At the cap both actors have the same speed. Restoring the choice determines the next step.
        var worldRecord = GravitasRecordSnapshot.Save(navigation.Forces, memoryPack);
        var planarRecord = GravitasRecordSnapshot.Save(planar, memoryPack);
        var spatialRecord = GravitasRecordSnapshot.Save(actor3D, memoryPack);
        navigation.Forces.GravityForce = Fixed64.Zero;
        spatialWorld.Forces.GravityForce = Fixed64.Zero;
        planar.Motor.Handler.Forces.TerminalVelocity = Fixed64.Zero;
        actor3D.Motor!.Handler.Forces.TerminalVelocity = Fixed64.Zero;
        GravitasRecordSnapshot.Load(navigation.Forces, worldRecord);
        GravitasRecordSnapshot.Load(spatialWorld.Forces, worldRecord);
        GravitasRecordSnapshot.Load(planar, planarRecord);
        GravitasRecordSnapshot.Load(actor3D, spatialRecord);
        planar.RefreshSupport();
        Step((Fixed64)(planarDiver ? 4 : 3), (Fixed64)(planarDiver ? 3 : 4), lowerLimit: true);

        (planarDiver ? planar.Motor.Handler.Forces : actor3D.Motor!.Handler.Forces).ClearTerminalVelocityOverride();
        Step(Fixed64.Two, Fixed64.Two);
        navigation.Forces.GravityForce = (Fixed64)8;
        navigation.Forces.TerminalVelocity = null;
        Step(Fixed64.FromFraction(5, 2), Fixed64.Two);

        void Step(Fixed64 planarSpeed, Fixed64 spatialSpeed, bool lowerLimit = false)
        {
            var center = body.Position;
            var root = spatial.Body.Position3d;
            navigation.Simulate();
            physics.Simulate();
            spatialWorld.Simulate();
            fixture.Gravitas.Simulate();
            planar.PrepareFrameMotion();
            if (lowerLimit)
            {
                navigation.Forces.TerminalVelocity = Fixed64.Two;
                spatialWorld.Forces.TerminalVelocity = Fixed64.Two;
            }
            actor3D.Simulate();
            physics.LateSimulate();
            fixture.Gravitas.LateSimulate();
            planar.CommitFrameMotion();
            actor3D.CommitFrameMotion();
            navigation.LateSimulate();
            spatialWorld.LateSimulate();

            AssertAcceptedPose(planar, center - Vector2d.Forward * (planarSpeed / 16));
            Assert.Equal(-Vector2d.Forward * planarSpeed, planar.Velocity);
            Assert.Equal(root - Vector3d.Up * (spatialSpeed / 16), spatial.Body.Position3d);
            Assert.Equal(spatial.Body.Position3d, actor3D.Position);
            Assert.Equal(-Vector3d.Up * spatialSpeed, actor3D.Velocity);
        }
    }
}
