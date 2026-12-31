using System;
using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using Gravitas.Support;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed partial class GravitasNavigator2DSupportTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SideViewSupport_UsesTheChosenSurfaceFrictionInsideACompound(bool bounded, bool withFloor)
    {
        var separate = StepOnRamp(bounded, withFloor, compound: false);
        var compound = StepOnRamp(bounded, withFloor, compound: true);
        compound.Support.Point.Should().Be(separate.Support.Point);
        compound.Support.Normal.Should().Be(separate.Support.Normal);
        separate.Support.Friction.Should().Be(withFloor ? Fixed64.Half : Fixed64.Zero);

        compound.Support.Friction.Should().Be(separate.Support.Friction);
        compound.Travel.Should().Be(separate.Travel);
        if (withFloor)
        {
            separate.Support.Point.Should().Be(Vector2d.Zero);
            separate.Support.Normal.Should().Be(Vector2d.Forward);
            separate.Travel.Should().Be(Vector2d.Zero);
        }
        else
        {
            // At 16 Hz the frictionless part allows the full 1/8-unit downhill step.
            separate.Support.Normal.Should().Be(new Vector2d(Fixed64.FromFraction(4, 5), Fixed64.FromFraction(3, 5)));
            separate.Travel.Should().Be(new Vector2d(Fixed64.FromRaw(322122546), Fixed64.FromRaw(-429496729)));
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void RotatingRamp_CarriesTheRiderAtTheContactRegardlessOfFaceLength(int scale, bool bounded)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var owner = new LSPolygonCollider2D(new[]
        {
            new Vector2d(-3 * scale, -4 * scale), new Vector2d(3 * scale, -4 * scale),
            new Vector2d(-3 * scale, 4 * scale)
        })
        { Material = PhysicsMaterial.Frictionless };
        owner.InitializeWithNoBody(CreateAgent(physics, Vector2d.Zero));
        var start = Vector2d.Forward * Fixed64.FromFraction(11, 8);
        using var actor = CreateNavigator(navigation, CreateCapsule(physics, start, Standing), Standing,
            collider => ReferenceEquals(collider, owner) ? (19, 1L) : null);
        if (bounded)
            actor.ConfigureSupportQueryBudget(SupportBudget, new PhysicsQueryScratch(128, 16));
        actor.RefreshSupport();
        var contact = actor.Support!.Value;
        contact.Point.Should().Be(new Vector2d(Fixed64.FromRaw(-1717986918), Fixed64.FromRaw(2290649224)));
        contact.Carrier!.Value.LocalAnchor.Should().Be(contact.Point);

        owner.Agent.Transform.LocalRotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.FromFraction(1, 128));
        owner.Simulate();
        AdvanceRider(navigation, physics, actor);
        (actor.Pose.Center - start).Should().Be(new Vector2d(Fixed64.FromRaw(17947943), Fixed64.FromRaw(13351731)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MotorlessSideView_UsesTheProfileThresholdEvenWithoutSlide(bool bounded)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        AddSupportSurfaces(physics, withFloor: false, compound: false);
        var start = Vector2d.Forward * Fixed64.FromFraction(11, 8);
        var profile = new NavigationAgentProfile2D(NavigationMode2D.SideView, Standing.Radius, Standing.AxisLength,
            Fixed64.Zero, Fixed64.Zero, Fixed64.FromFraction(3, 4), TraversalMedia.Solid, TraversalCapability.None);
        using var actor = new GravitasNavigator2D(navigation, CreateCapsule(physics, start, profile), MapId,
            new Guid("ee3fb020-48f8-462a-be47-c0e63004ca7a"), profile,
            supportProbeDistance: Fixed64.Half, modules: NavigatorModules.Turning);
        if (bounded)
            actor.ConfigureSupportQueryBudget(SupportBudget, new PhysicsQueryScratch(128, 16));

        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        navigation.Simulate();
        physics.Simulate();
        actor.Simulate(Fixed64.Zero);
        physics.LateSimulate();
        actor.LateSimulate();
        navigation.LateSimulate();

        AssertAcceptedPose(actor, start);
        actor.SupportStatus.Should().Be(NavigationSupportStatus.NoSupport);
        actor.Support.Should().BeNull();
    }

    private static (NavigationSupport2D Support, Vector2d Travel) StepOnRamp(bool bounded, bool withFloor, bool compound)
    {
        using var world = new GridWorld();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        PublishFloorMap(world, navigation, physics);
        var owner = AddSupportSurfaces(physics, withFloor, compound);

        // The downward probe reaches the steep ramp after 1/24 and the walkable floor after 3/8.
        var start = Vector2d.Forward * Fixed64.FromFraction(11, 8);
        using var actor = CreateSlider(navigation, physics, start, Fixed64.Half);
        var probe = new Physics2DSupportQuery(actor.Body.Collider, start - Vector2d.Forward * Fixed64.Half,
            Standing.Radius, Vector2d.Forward, Fixed64.Half, Fixed64.MinIncrement,
            actor.NavigationProfile.MinimumSupportNormalDot, PhysicsLayerMask.All);
        Physics2DSupportHit hit;
        if (bounded)
        {
            var scratch = new PhysicsQueryScratch(128, 16);
            physics.Query2D.QuerySupport(probe, SupportBudget, scratch, out var sampled, out _)
                .Should().Be(PhysicsQueryExecutionStatus.Completed);
            hit = sampled!.Value;
            actor.ConfigureSupportQueryBudget(SupportBudget, scratch);
        }
        else
        {
            physics.Query2D.QuerySupport(probe, out hit).Should().Be(Physics2DSupportQueryStatus.Found);
        }

        hit.Hit.Collider.Should().BeSameAs(owner);
        hit.IsCurrentLifetime.Should().BeTrue();
        hit.Hit.Distance.Should().Be(withFloor ? Fixed64.FromFraction(3, 8) : Fixed64.FromFraction(1, 24));
        hit.Hit.TryGetPoint(out var point).Should().BeTrue();
        var slide = actor.Motor!.Handler.Slide!;
        slide.IsEnabled = false;
        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(withFloor ? NavigationSupportStatus.Found : NavigationSupportStatus.NoSupport);

        slide.IsEnabled = true;
        actor.RefreshSupport();
        actor.SupportStatus.Should().Be(NavigationSupportStatus.Found);
        var support = actor.Support!.Value;
        support.Point.Should().Be(point);
        support.Normal.Should().Be(hit.Hit.Normal);
        actor.IsGrounded.Should().Be(withFloor);
        slide.IsSliding.Should().Be(!withFloor);

        AdvanceRider(navigation, physics, actor);
        AssertAcceptedPose(actor, actor.Body.Position);
        actor.Support!.Value.Friction.Should().Be(support.Friction);
        return (support, actor.Pose.Center - start);
    }

    private static LSCollider2D AddSupportSurfaces(GravitasWorldContext physics, bool withFloor, bool compound)
    {
        var floorMaterial = new PhysicsMaterial(Fixed64.One, Fixed64.Half, Fixed64.Zero);
        var vertices = new[] { new Vector2d(-3, -4), new Vector2d(3, -4), new Vector2d(-3, 4) };
        var size = new Vector2d(9, 1);
        var offset = -Vector2d.Forward * Fixed64.Half;
        if (compound)
        {
            var ramp = CompoundColliderPart2D.ConvexPolygon(vertices, Vector2d.Zero, PhysicsMaterial.Frictionless);
            var floor = CompoundColliderPart2D.AABBox(size, offset, floorMaterial);
            var owner = withFloor ? new LSCompoundCollider2D(ramp, floor) : new LSCompoundCollider2D(ramp);
            owner.Material = PhysicsMaterial.Default;
            owner.InitializeWithNoBody(CreateAgent(physics, Vector2d.Zero));
            return owner;
        }

        var slope = new LSPolygonCollider2D(vertices) { Material = PhysicsMaterial.Frictionless };
        slope.InitializeWithNoBody(CreateAgent(physics, Vector2d.Zero));
        if (!withFloor)
            return slope;

        var flat = new LSAABBoxCollider2D(size) { Material = floorMaterial };
        flat.InitializeWithNoBody(CreateAgent(physics, offset));
        return flat;
    }
}
