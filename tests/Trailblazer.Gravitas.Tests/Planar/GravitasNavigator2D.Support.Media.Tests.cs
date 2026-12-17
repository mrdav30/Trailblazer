using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;
using static Trailblazer.Gravitas.Tests.Support.GravitasPlanarPhysicsFixture;

namespace Trailblazer.Gravitas.Tests;

/// <content>Guided flight and swimming through one shared Gravitas resolve.</content>
public sealed partial class GravitasNavigator2DSupportTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, TraversalMedium.Gas)]
    [InlineData(PathAlgorithm.FlowField, TraversalMedium.Liquid)]
    public void GuidedVolume_OnlyAcceptedMotionAdvancesPastTheCeiling(PathAlgorithm algorithm, TraversalMedium blocked)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        Configure(navigation, physics);
        var grid = new GridConfiguration(new Vector3d(-1, 0, -1), new Vector3d(3, 0, 2));
        world.TryAddGrid(grid, out _).Should().BeTrue();
        var policy = new NavigationAreaPolicyKey("volume", 1);
        navigation.Pathing.Admit(new NavigationAreaPolicyCommitOperation(
            new NavigationAreaPolicy(policy, new[] { new NavigationAreaRule(true, default) }), 2, navigation.FrameCount + 1))
            .Should().BeTrue();
        var volume = new NavigationCell(TraversalMedia.AnyVolume, TraversalCapability.None,
            default, default, Fixed64.One, Fixed64.Two);
        GravitasPlanarMapFixture.Publish(navigation, physics, new NavigationMapBuilder(MapId, grid)
            .SetPlanarLayer(NavigationMode2D.SideView, 0, Fixed64.Zero).SetDefaultCell(volume).Build());

        // Both routes are clear on the map. Only the right capsule meets a physical ceiling.
        var ceiling = AddBox(physics, new Vector2d(Fixed64.Two, Fixed64.One + Fixed64.Quarter), new Vector2d(1, 1));
        var budget = new NavigationWorkBudget(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);
        var other = blocked == TraversalMedium.Gas ? TraversalMedium.Liquid : TraversalMedium.Gas;
        using var free = Create(0, other, new Guid("daa713c5-11b5-4c70-b320-8a22a50bab6c"));
        using var clipped = Create(2, blocked, new Guid("1130ac72-1efe-4490-af67-e3fe37f26d31"));
        var input = default(NavigationInput2D).WithFlightPermission(true);
        for (int frame = 0; frame < 8 && !free.HasArrived; frame++)
            StepPair(navigation, physics, free, clipped, input);
        free.HasArrived.Should().BeTrue();
        AssertAcceptedPose(free, Vector2d.Forward);
        free.LastCommittedCell!.Value.Medium.Should().Be(other);
        clipped.HasArrived.Should().BeFalse();
        AssertAcceptedPose(clipped, new Vector2d(Fixed64.Two, Fixed64.Quarter));
        clipped.LastCommittedCell!.Value.Address.Should().Be(Address(2, 0));
        clipped.LastCommittedCell.Value.Medium.Should().Be(blocked);
        clipped.Velocity.Should().Be(Vector2d.Forward * (Fixed64)4);

        ceiling.Deactivate();
        for (int frame = 0; frame < 8 && !clipped.HasArrived; frame++)
        {
            navigation.Simulate();
            physics.Simulate();
            clipped.PrepareFrameMotion(input);
            physics.LateSimulate();
            clipped.CommitFrameMotion();
            navigation.LateSimulate();
        }
        clipped.HasArrived.Should().BeTrue();
        AssertAcceptedPose(clipped, new Vector2d(2, 1));
        clipped.LastCommittedCell!.Value.Address.Should().Be(Address(2, 1));
        clipped.LastCommittedCell.Value.Medium.Should().Be(blocked);

        static NavigationCellAddress Address(int x, int y) => new(MapId, new VoxelIndex(x + 1, 0, y + 1));

        GravitasNavigator2D Create(int x, TraversalMedium medium, Guid id)
        {
            var body = new NavigationAgentProfile2D(NavigationMode2D.SideView, Fixed64.Quarter, Fixed64.Half,
                default, default, Fixed64.Half, TraversalMedia.AnyVolume, TraversalCapability.Fly | TraversalCapability.Swim);
            var profile = new LocomotionProfile2D(new NavigationMotorSettings2D((Fixed64)16, default, (Fixed64)16, default))
                .WithFly(new FlyLocomotion2D((Fixed64)16, (Fixed64)256, (Fixed64)16))
                .WithWater(new WaterLocomotion2D((Fixed64)16, (Fixed64)256, Fixed64.Zero, Fixed64.One));
            var capsule = CreateCapsule(physics, new Vector2d(x, 0), body);
            var actor = new GravitasNavigator2D(profile, navigation, capsule, MapId, id, body, medium,
                supportProbeDistance: Fixed64.Quarter, waterContact: _ => medium == TraversalMedium.Liquid
                    ? NavigationWaterContact2D.SideView(Fixed64.Two) : NavigationWaterContact2D.Dry);
            actor.RefreshSupport();
            actor.ApplySideViewGuidedTrekRequest(Address(x, 0), Address(x, 1), policy, algorithm, budget)
                .Should().Be(NavigationGuideStatus.Success);
            return actor;
        }
    }
}
