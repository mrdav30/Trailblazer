using FixedMathSharp;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DSurfaceSelectionTests
{
    private enum Scene { Floor, Separate, Compound, Slope, CompoundSlope }

    private static readonly PhysicsMaterial FloorMaterial = new(Fixed64.Half, Fixed64.Quarter, Fixed64.Zero);
    private static readonly Vector3d Root = Vector3d.Up * Fixed64.FromFraction(5, 16);
    private static readonly NavigationAgentProfile Profile = new(
        new KinematicBodyShape(Fixed64.Quarter, Fixed64.Half, Fixed64.Quarter),
        Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReachableFloorWinsOverNearerSteepSurfaceAcrossOwnersAndParts(bool bounded)
    {
        Assert.Equal(Vector3d.Zero, Observe(Scene.Floor, bounded));
        Assert.Equal(Vector3d.Zero, Observe(Scene.Separate, bounded));
        Assert.Equal(Vector3d.Zero, Observe(Scene.Compound, bounded));
        Assert.Equal(Vector3d.Zero, Observe(Scene.Separate, bounded, motorless: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingMoveAtTheWalkableBoundaryChangesWhichSurfaceWins(bool bounded)
    {
        using var world = new GravitasNavigatorScenarioFixture(addWall: false);
        var (floor, sphere) = RegisterSurfaces(world, Scene.Separate);
        using var actor = world.CreateActor(position: Root, profile: Profile, supportProbeOffset: Fixed64.Quarter);
        var navigator = actor.Navigator;
        if (bounded)
            navigator.ConfigureSupportQueryBudget(new PhysicsQueryBudget(8192, 8192, 8192),
                new PhysicsQueryScratch(128, 16));

        var motor = navigator.Motor!;
        // Divide the authored center separation by the sum of the radii.
        // Rounding -4/5 directly would move X by one raw unit.
        var normal = new Vector3d(Fixed64.FromFraction(-2, 5), Fixed64.FromFraction(3, 10), Fixed64.Zero)
            / Fixed64.Half;
        var limit = Vector3d.Angle(Vector3d.Up, normal) + Fixed64.Epsilon;
        motor.Handler.Move.SlopeLimit = limit - Fixed64.MinIncrement;
        world.Step(actor);
        Assert.Equal(Vector3d.Up, motor.CurrentState.GroundState!.Value.SurfaceNormal);
        Assert.True(motor.IsGrounded);

        motor.Handler.Replace(new MoveLocomotion { SlopeLimit = limit });
        world.Step(actor);
        Assert.Equal(normal, motor.CurrentState.GroundState!.Value.SurfaceNormal);
        Assert.True(motor.IsGrounded);
        Assert.False(motor.Handler.Slide!.IsSliding);
        floor!.Deactivate();
        sphere!.Deactivate();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SteepOnlySlideUsesTheSameFrictionOnAPrimitiveAndACompoundPart(bool bounded)
    {
        // At 32 Hz, Slide targets one unit/s along (-3/5, -4/5, 0).
        var downhill = new Vector3d(Fixed64.FromFraction(-3, 160), Fixed64.FromFraction(-4, 160), Fixed64.Zero);
        Assert.Equal(downhill, Observe(Scene.Slope, bounded));
        Assert.Equal(downhill, Observe(Scene.CompoundSlope, bounded));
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
        LSCollider? carrier = null;
        using var actor = world.CreateActor(position: Root, profile: Profile,
            carrierIdResolver: Resolve, supportProbeOffset: Fixed64.Quarter,
            modules: motorless ? NavigatorModules.Turning : NavigatorModules.All);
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
        Assert.Equal(Root, navigator.Position);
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
        bool hasFloor = scene is not (Scene.Slope or Scene.CompoundSlope);
        if (hasFloor)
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

        Assert.Same(preferred.Hit.Collider, carrier);
        if (navigator.Motor is { } observed)
        {
            var contact = observed.CurrentState.GroundState!.Value;
            Assert.Equal(preferred.Hit.Normal, contact.SurfaceNormal);
            Assert.Equal(preferred.Hit.Point.Y, observed.CurrentState.SurfaceLevel);
            Assert.Equal(preferred.Material.DynamicFriction, contact.SurfaceFriction);
            Assert.Equal(carrier == floor ? 7 : 8, contact.Platform.Id);
            Assert.Equal(hasFloor, observed.IsGrounded);
            Assert.Equal(slide && !hasFloor, observed.Handler.Slide!.IsSliding);
        }

        world.Step(actor);
        Assert.Equal(navigator.Position, actor.Body.Position3d);
        floor?.Deactivate();
        sphere?.Deactivate();
        return navigator.Position - Root;

        int Resolve(LSCollider collider)
        {
            carrier = collider;
            return collider == floor ? 7 : 8;
        }

        Physics3DSupportHit Probe(Fixed64 preference)
        {
            var query = new Physics3DSupportQuery(actor.Body.Collider, Root, Fixed64.Quarter,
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
        if (scene is Scene.Compound or Scene.CompoundSlope)
        {
            var slope = CompoundColliderPart.Sphere(Fixed64.Quarter, ledge, PhysicsMaterial.Frictionless);
            var owner = scene == Scene.CompoundSlope
                ? new LSCompoundCollider(slope)
                : new LSCompoundCollider(slope, CompoundColliderPart.Cuboid(size, center, FloorMaterial));
            owner.Material = PhysicsMaterial.Default;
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
