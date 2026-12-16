using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed partial class GravitasNavigator2DSupportTests
{
    // At X = 0 the radius-1/2 lower cap touches a 45-degree ramp at height 1/sqrt(2).
    private static readonly Fixed64 Diagonal = Fixed64.FromRaw(3037000500);
    private static readonly Fixed64 RampContactHeight = Fixed64.Half + Diagonal;

    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void SideViewSlide_UsesTheProbedTangentAndLeavesTheRampWhenEvidenceIsLost(int downhill, bool bounded)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var material = downhill > 0 ? PhysicsMaterial.Default : PhysicsMaterial.Frictionless;
        var ramp = AddRamp(physics, downhill, material);
        var start = Vector2d.Forward * (RampContactHeight + Fixed64.FromFraction(1, 16));
        using var actor = CreateSlider(navigation, physics, start, Fixed64.Quarter);
        if (bounded)
            actor.ConfigureSupportQueryBudget(SupportBudget, new PhysicsQueryScratch(128, 16));
        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(NavigationSupportStatus.Found);
        actor.Support!.Value.Normal.Should().Be(new Vector2d(Diagonal * downhill, Diagonal));
        actor.Support.Value.Friction.Should().Be(material.DynamicFriction);
        actor.IsGrounded.Should().BeFalse();
        actor.Locomotion.Slide!.IsSliding.Should().BeTrue();

        AdvanceRider(navigation, physics, actor);

        // Frictionless travel is 2/16 of a unit. The unit-friction material halves it.
        var travel = actor.Pose.Center - start;
        travel.X.Should().Be(-travel.Y * downhill);
        var expectedDrop = Diagonal * Fixed64.FromFraction(1, downhill > 0 ? 16 : 8);
        (-travel.Y - expectedDrop).Abs().Should().BeLessThanOrEqualTo(Fixed64.MinIncrement);
        actor.Velocity.Should().Be(travel * (Fixed64)16);
        AssertAcceptedPose(actor, start + travel);
        actor.IsGrounded.Should().BeFalse();
        actor.Locomotion.Slide.IsSliding.Should().BeTrue();

        ramp.Deactivate();
        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        actor.Support.Should().BeNull();
        actor.Locomotion.Slide.IsSliding.Should().BeFalse();
        AdvanceRider(navigation, physics, actor);
        actor.Velocity.Y.Should().BeLessThan(Fixed64.Zero);
    }

    [Fact]
    public void SideViewSlide_CommitsTheClippedLandingOnAFlatFloor()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddRamp(physics, 1, PhysicsMaterial.Frictionless);
        var start = Vector2d.Forward * (RampContactHeight + Fixed64.FromFraction(1, 128));
        var floorDrop = Fixed64.FromFraction(1, 16);
        AddBox(physics, start - Vector2d.Forward * (Fixed64.One + Fixed64.Half + floorDrop), new Vector2d(9, 1));
        using var actor = CreateSlider(navigation, physics, start, Fixed64.FromFraction(1, 64));
        actor.RefreshSupport();
        actor.Locomotion.Slide!.IsSliding.Should().BeTrue();

        navigation.Simulate();
        physics.Simulate();
        actor.PrepareFrameMotion();
        var target = actor.Body.Agent.Transform.WorldPositionXZ;
        target.Y.Should().BeLessThan(start.Y - floorDrop);
        physics.LateSimulate();
        actor.CommitFrameMotion();
        navigation.LateSimulate();

        actor.Pose.Center.X.Should().BeGreaterThan(Fixed64.Zero);
        AssertAcceptedPose(actor, new Vector2d(actor.Pose.Center.X, start.Y - floorDrop));
        actor.Velocity.Y.Should().Be(-Fixed64.One);
        actor.Support!.Value.Normal.Should().Be(Vector2d.Forward);
        actor.IsGrounded.Should().BeTrue();
        actor.Locomotion.Slide.IsSliding.Should().BeFalse();
        AdvanceRider(navigation, physics, actor);
        actor.Velocity.Should().Be(Vector2d.Zero);
    }

    [Fact]
    public void SideViewSlide_WalkableFloorWinsOverCloserSteepWitnessWithoutExtraWork()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddRamp(physics, 1, PhysicsMaterial.Frictionless);
        AddBox(physics, -Vector2d.Forward * Fixed64.Half, new Vector2d(9, 1));
        var start = Vector2d.Forward * (RampContactHeight + Fixed64.FromFraction(1, 64));
        using var actor = CreateSlider(navigation, physics, start, Fixed64.Quarter);
        actor.ConfigureSupportQueryBudget(SupportBudget, new PhysicsQueryScratch(128, 16));
        actor.Locomotion.Slide!.IsEnabled = false;
        actor.RefreshSupport();
        var firstPass = actor.LastSupportQueryWork!.Value;

        actor.Locomotion.Slide.IsEnabled = true;
        actor.RefreshSupport();
        actor.LastSupportQueryWork.Should().Be(firstPass);
        actor.Support!.Value.Normal.Should().Be(Vector2d.Forward);
        actor.Support.Value.Point.Y.Should().Be(Fixed64.Zero);
        actor.IsGrounded.Should().BeTrue();
        actor.Locomotion.Slide.IsSliding.Should().BeFalse();
    }

    [Fact]
    public void SideViewSlide_WalkableAndSteepProbesShareEveryWorkLimit()
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddRamp(physics, -1, PhysicsMaterial.Frictionless);
        var start = Vector2d.Forward * (RampContactHeight + Fixed64.FromFraction(1, 16));
        using var actor = CreateSlider(navigation, physics, start, Fixed64.Quarter);
        var scratch = new PhysicsQueryScratch(128, 16);
        actor.ConfigureSupportQueryBudget(SupportBudget, scratch);
        actor.Locomotion.Slide!.IsEnabled = false;
        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        var firstPass = actor.LastSupportQueryWork!.Value;
        firstPass.Discovery.Should().BeGreaterThan(0);
        firstPass.Candidates.Should().BeGreaterThan(0);
        firstPass.Geometry.Should().BeGreaterThan(0);

        var profile = actor.Locomotion.Profile;
        actor.SetLocomotionProfile(new LocomotionProfile2D(profile.Settings));
        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        actor.LastSupportQueryWork.Should().Be(firstPass);
        actor.SetLocomotionProfile(profile);

        // Only the normal threshold changes. Both probes visit the same candidates.
        actor.Locomotion.Slide.IsEnabled = true;
        var both = new PhysicsQueryWork(firstPass.Discovery * 2, firstPass.Candidates * 2, firstPass.Geometry * 2);
        foreach (var budget in new[]
        {
            new PhysicsQueryBudget(both.Discovery - 1, both.Candidates, both.Geometry),
            new PhysicsQueryBudget(both.Discovery, both.Candidates - 1, both.Geometry),
            new PhysicsQueryBudget(both.Discovery, both.Candidates, both.Geometry - 1)
        })
        {
            actor.ConfigureSupportQueryBudget(new PhysicsQueryBudget(both.Discovery, both.Candidates, both.Geometry), scratch);
            actor.RefreshSupport();
            actor.LastSupportQueryExecutionStatus.Should().Be(PhysicsQueryExecutionStatus.Completed);
            actor.LastSupportQueryWork.Should().Be(both);
            actor.Locomotion.Slide.IsSliding.Should().BeTrue();

            actor.ConfigureSupportQueryBudget(budget, scratch);
            actor.RefreshSupport();
            actor.SupportStatus.Should().Be(NavigationSupportStatus.Unavailable);
            actor.Support.Should().BeNull();
            actor.Locomotion.Slide.IsSliding.Should().BeFalse();
            actor.LastSupportQueryExecutionStatus.Should().Be(PhysicsQueryExecutionStatus.WorkBudgetExceeded);
            var work = actor.LastSupportQueryWork!.Value;
            work.Discovery.Should().BeInRange(firstPass.Discovery, budget.DiscoveryLimit);
            work.Candidates.Should().BeInRange(firstPass.Candidates, budget.CandidateLimit);
            work.Geometry.Should().BeInRange(firstPass.Geometry, budget.GeometryLimit);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SideViewSlide_VerticalWallCannotSupportASlide(bool minimumThreshold)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddBox(physics, Vector2d.Right, new Vector2d(1, 6));
        using var actor = CreateSlider(navigation, physics, Vector2d.Forward, Fixed64.Quarter,
            minimumThreshold ? Fixed64.MinIncrement : Fixed64.Half);
        actor.ConfigureSupportQueryBudget(SupportBudget, new PhysicsQueryScratch(128, 16));
        actor.Locomotion.Slide!.IsEnabled = false;
        actor.RefreshSupport();
        var firstPass = actor.LastSupportQueryWork!.Value;
        actor.Locomotion.Slide.IsEnabled = true;
        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        actor.Locomotion.Slide.IsSliding.Should().BeFalse();
        if (minimumThreshold)
            actor.LastSupportQueryWork.Should().Be(firstPass);
    }

    private static LSPolygonCollider2D AddRamp(GravitasWorldContext physics, int downhill, PhysicsMaterial material)
    {
        var ramp = new LSPolygonCollider2D(new Vector2d(-3, -3), new Vector2d(3, -3), new Vector2d(-downhill * 3, 3))
        {
            Material = material
        };
        ramp.InitializeWithNoBody(CreateAgent(physics, Vector2d.Zero));
        return ramp;
    }

    private static GravitasNavigator2D CreateSlider(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        Vector2d start, Fixed64 distance, Fixed64? threshold = null)
    {
        var body = new NavigationAgentProfile2D(NavigationMode2D.SideView, Standing.Radius, Standing.AxisLength,
            Fixed64.Zero, Fixed64.Zero, threshold ?? Fixed64.FromFraction(3, 4), TraversalMedia.Solid, TraversalCapability.None);
        var settings = new NavigationMotorSettings2D(Fixed64.One, Fixed64.Zero, (Fixed64)16, Fixed64.Zero);
        var profile = new LocomotionProfile2D(settings).WithSlide(new SlideLocomotion2D(Fixed64.Two));
        return new GravitasNavigator2D(profile, navigation, CreateCapsule(physics, start, body), MapId,
            new Guid("96014b7f-9248-4e58-af0f-350e7e5e8279"), body, supportProbeDistance: distance);
    }
}
