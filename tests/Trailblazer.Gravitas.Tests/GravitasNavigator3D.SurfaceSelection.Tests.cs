using FixedMathSharp;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using Gravitas.Support;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DSurfaceSelectionTests
{
    private enum Scene { Floor, Separate, Compound, Slope }

    private static readonly PhysicsMaterial FloorMaterial = new(Fixed64.Half, Fixed64.Quarter, Fixed64.Zero);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NearerSteepSurfaceHidesFloorAndChangesTheNextAcceptedStep(bool bounded)
    {
        // At 32 Hz, Slide targets one unit/s along (-3/5, -4/5, 0).
        // The compound parent currently halves that speed despite a frictionless part.
        Assert.Equal(Vector3d.Zero, Observe(Scene.Floor, bounded));
        Assert.Equal(DownhillStep(160), Observe(Scene.Separate, bounded));
        Assert.Equal(DownhillStep(320), Observe(Scene.Compound, bounded));
        Assert.Equal(Vector3d.Zero, Observe(Scene.Separate, bounded, motorless: true));

        static Vector3d DownhillStep(int denominator) =>
            new(Fixed64.FromFraction(-3, denominator), Fixed64.FromFraction(-4, denominator), Fixed64.Zero);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SteepOnlyContactSurvivesWithoutSlideOrAMotor(bool bounded)
    {
        Assert.Equal(Vector3d.Zero, Observe(Scene.Slope, bounded, slide: false));
        Assert.Equal(Vector3d.Zero, Observe(Scene.Slope, bounded, motorless: true));
    }

    private static Vector3d Observe(Scene scene, bool bounded, bool slide = true, bool motorless = false)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        var (floor, sphere) = RegisterSurfaces(world, scene);

        // Match the probe to the actor sphere. Both surfaces are clear of its initial pose.
        var radius = Fixed64.Quarter;
        var root = Vector3d.Up * Fixed64.FromFraction(5, 16);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(radius, Fixed64.Half, radius),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        LSCollider? carrier = null;
        using var actor = world.CreateActor(position: root, profile: profile,
            carrierIdResolver: Resolve, supportProbeOffset: radius,
            modules: motorless ? NavigatorModules.Turning : NavigatorModules.All);
        actor.Body.Collider.IgnoredCollisionLayers = PhysicsLayerMask.None;
        var navigator = actor.Navigator;
        if (navigator.Motor is { } motor)
        {
            motor.Handler.Slide!.IsEnabled = slide;
            motor.Handler.Slide.SlidingSpeed = Fixed64.One;
        }

        var budget = new PhysicsQueryBudget(8192, 8192, 8192);
        var scratch = new PhysicsQueryScratch(128, 16);
        if (bounded)
            navigator.ConfigureSupportQueryBudget(budget, scratch);

        world.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, navigator.SupportStatus);
        Assert.Equal(root, navigator.Position);
        Assert.Equal(bounded ? PhysicsQueryExecutionStatus.Completed : (PhysicsQueryExecutionStatus?)null,
            navigator.LastSupportQueryExecutionStatus);

        var nearest = Probe(Fixed64.Half);
        var preferred = Probe(Fixed64.FromFraction(3, 4));
        if (scene != Scene.Floor)
        {
            Assert.Same(sphere ?? floor, nearest.Hit.Collider);
            Assert.Equal(Fixed64.FromFraction(3, 5), nearest.Hit.Normal.Y);
            // Equal radii place contact halfway between the centers at first touch.
            Assert.Equal(Fixed64.FromFraction(7, 160), nearest.Hit.Distance);
            Assert.Equal(new Vector3d(Fixed64.FromFraction(1, 5), Fixed64.FromFraction(19, 160), Fixed64.Zero),
                nearest.Hit.Point);
            Assert.Equal(PhysicsMaterial.Frictionless, nearest.Material);
            if (floor is LSCompoundCollider compound)
                Assert.Equal(compound.GetPartIdAt(0), nearest.PartId);
        }
        if (floor != null)
        {
            Assert.Same(floor, preferred.Hit.Collider);
            Assert.Equal(Vector3d.Up, preferred.Hit.Normal);
            Assert.Equal(Vector3d.Zero, preferred.Hit.Point);
            Assert.Equal(FloorMaterial, preferred.Material);
            Assert.Equal(floor is LSCompoundCollider owner ? owner.GetPartIdAt(1) : default, preferred.PartId);
            if (scene != Scene.Floor)
                Assert.True(nearest.Hit.Distance < preferred.Hit.Distance);
        }
        else
            Assert.Equal(nearest, preferred);

        // Phase 12A baseline. In 12B compare the accepted sample with the preferred supplier.
        Assert.Same(nearest.Hit.Collider, carrier);
        if (navigator.Motor is { } observed)
        {
            var contact = observed.CurrentState.GroundState!.Value;
            Assert.Equal(nearest.Hit.Normal, contact.SurfaceNormal);
            Assert.Equal(nearest.Hit.Point.Y, observed.CurrentState.SurfaceLevel);
            Assert.Equal(carrier!.Material.DynamicFriction, contact.SurfaceFriction);
            Assert.Equal(carrier == floor ? 7 : 8, contact.Platform.Id);
            Assert.Equal(scene == Scene.Floor, observed.IsGrounded);
            Assert.Equal(slide && scene != Scene.Floor, observed.Handler.Slide!.IsSliding);
        }

        world.Step(actor);
        Assert.Equal(navigator.Position, actor.Body.Position3d);
        floor?.Deactivate();
        sphere?.Deactivate();
        return navigator.Position - root;

        int Resolve(LSCollider collider)
        {
            carrier = collider;
            return collider == floor ? 7 : 8;
        }

        Physics3DSupportHit Probe(Fixed64 preference)
        {
            var query = new Physics3DSupportQuery(actor.Body.Collider, root, radius,
                Vector3d.Up, Fixed64.Quarter, Fixed64.Half, preference, navigator.SupportLayers);
            if (!bounded)
            {
                Assert.Equal(Physics3DSupportQueryStatus.Found,
                    world.Gravitas.Query3D.QuerySupport(query, out var hit));
                return hit;
            }

            Assert.Equal(PhysicsQueryExecutionStatus.Completed,
                world.Gravitas.Query3D.QuerySupport(query, budget, scratch, out var sampled, out _));
            return sampled!.Value;
        }
    }

    private static (LSCollider? Floor, LSSphereCollider? Sphere) RegisterSurfaces(
        GravitasNavigatorScenarioFixture world, Scene scene)
    {
        // A quarter-radius probe touches the sphere at normal (-4/5, 3/5, 0)
        // before reaching the flat surface at Y = 0.
        var size = new Vector3d(3, 1, 3);
        var center = Vector3d.Down * Fixed64.Half;
        var ledge = new Vector3d(Fixed64.FromFraction(2, 5), Fixed64.FromFraction(-1, 32), Fixed64.Zero);
        if (scene == Scene.Compound)
        {
            var owner = new LSCompoundCollider(
                CompoundColliderPart.Sphere(Fixed64.Quarter, ledge, PhysicsMaterial.Frictionless),
                CompoundColliderPart.Cuboid(size, center, FloorMaterial)) { Material = PhysicsMaterial.Default };
            Register(owner, Vector3d.Zero);
            return (owner, null);
        }

        LSCuboidCollider? floor = null;
        LSSphereCollider? sphere = null;
        if (scene != Scene.Slope)
        {
            floor = new LSCuboidCollider { Size = size, Material = FloorMaterial };
            Register(floor, center);
        }
        if (scene != Scene.Floor)
        {
            sphere = new LSSphereCollider { Radius = Fixed64.Quarter, Material = PhysicsMaterial.Frictionless };
            Register(sphere, ledge);
        }
        return (floor, sphere);

        void Register(LSCollider target, Vector3d position) =>
            target.InitializeWithNoBody(new GravitasFixtureMatterAgent(world.Gravitas,
                new FixedTransform(position, FixedQuaternion.Identity, Vector3d.One)));
    }
}
