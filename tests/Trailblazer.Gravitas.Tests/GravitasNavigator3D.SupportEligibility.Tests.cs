using FixedMathSharp;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Constraints;
using Gravitas.Queries;
using Gravitas.Support;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class GravitasNavigator3DSupportEligibilityTests
{
    private static readonly PhysicsQueryBudget Ample = new(8192, 8192, 8192);
    private static readonly Fixed64 Offset = Fixed64.FromFraction(1, 8);
    private static readonly Vector3d Slab = new(Fixed64.Two, Offset, Fixed64.Two);

    public enum Neighbor { Solid, Trigger, Wall, Dynamic, Ignored, Linked, OutsideMask }

    [Theory]
    [InlineData(Neighbor.Solid)]
    [InlineData(Neighbor.Trigger)]
    [InlineData(Neighbor.Wall)]
    [InlineData(Neighbor.Dynamic)]
    [InlineData(Neighbor.Ignored)]
    [InlineData(Neighbor.Linked)]
    [InlineData(Neighbor.OutsideMask)]
    public void NearerSurface_CompareAdapterCarrierWithPhysicalSupport(Neighbor neighbor)
    {
        Run(false);
        Run(true);

        void Run(bool bounded)
        {
            using var scene = new GravitasNavigatorScenarioFixture(addWall: false);
            var foot = scene.StartFoot;
            var floor = scene.AddBox(foot + Vector3d.Down * Fixed64.FromFraction(3, 8), Slab, layer: 0);
            LSCollider? carrier = null;
            // The probe reaches the side wall while the narrower body remains clear.
            var profile = new NavigationAgentProfile(new KinematicBodyShape(Offset, Fixed64.Quarter, Offset),
                Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
            using var actor = scene.CreateActor(profile: profile, carrierIdResolver: collider =>
            {
                carrier = collider;
                return 7;
            });
            actor.Body.Collider.IgnoredCollisionLayers = PhysicsLayerMask.None;
            if (bounded)
                actor.Navigator.ConfigureSupportQueryBudget(Ample, new PhysicsQueryScratch(128, 16));

            var near = AddNeighbor(scene, actor, neighbor);
            scene.Step(actor);
            Assert.Equal(foot + Vector3d.Up * Offset, actor.Navigator.Position);
            var support = Assert.IsType<Physics3DSupportHit>(PhysicalSupport(scene, actor, foot, bounded));
            Assert.Same(neighbor == Neighbor.Solid ? near : floor, support.Hit.Collider);
            Assert.Equal(Vector3d.Up, support.Hit.Normal);
            Assert.Equal(foot + Vector3d.Down * Fixed64.FromFraction(neighbor == Neighbor.Solid ? 3 : 5, 16),
                support.Hit.Point);

            // Phase 12A records the generic sweep. In 12B the carrier should match the physical hit.
            Assert.Equal(neighbor == Neighbor.Wall ? NavigationSupportStatus.NoSupport : NavigationSupportStatus.Found,
                actor.Navigator.SupportStatus);
            Assert.Same(neighbor switch
            {
                Neighbor.Wall => null,
                Neighbor.OutsideMask or Neighbor.Linked => floor,
                _ => near
            }, carrier);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TiedFloors_ReusingLowerIdChangesOnlyTheSweepWinner(bool bounded)
    {
        using var scene = new GravitasNavigatorScenarioFixture(addWall: false);
        var center = scene.StartFoot + Vector3d.Down * Fixed64.Quarter;
        var first = scene.AddBox(center, Slab, layer: 0);
        var second = scene.AddBox(center, Slab, layer: 0);
        LSCollider? carrier = null;
        using var actor = scene.CreateActor(carrierIdResolver: collider =>
        {
            carrier = collider;
            return 0;
        });
        actor.Body.Collider.IgnoredCollisionLayers = PhysicsLayerMask.None;
        if (bounded)
            actor.Navigator.ConfigureSupportQueryBudget(Ample, new PhysicsQueryScratch(128, 16));
        scene.Step(actor);
        var initial = Assert.IsType<Physics3DSupportHit>(PhysicalSupport(scene, actor, scene.StartFoot, bounded));
        Assert.Same(first, initial.Hit.Collider);
        Assert.Same(first, carrier);

        carrier = null;
        first.Deactivate();
        var replacement = scene.AddBox(center, Slab, layer: 0);
        Assert.True(replacement.Id < second.Id);
        Assert.False(initial.IsCurrentLifetime);
        scene.Step(actor);
        Assert.Same(second, PhysicalSupport(scene, actor, scene.StartFoot, bounded)?.Hit.Collider);
        // SweepSphere breaks the tie by ID. QuerySupport preserves live registration order.
        Assert.Same(replacement, carrier);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SupportMaskIncludesFloorThatActorIgnoresForCollisions(bool bounded)
    {
        using var scene = new GravitasNavigatorScenarioFixture(addWall: false, addSupport: true);
        using var actor = scene.CreateActor();
        if (bounded)
            actor.Navigator.ConfigureSupportQueryBudget(Ample, new PhysicsQueryScratch(128, 16));

        // This fixture intentionally separates collision layers from support layers.
        scene.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, actor.Navigator.SupportStatus);
        Assert.Null(PhysicalSupport(scene, actor, scene.StartFoot, bounded));

        actor.Body.Collider.IgnoredCollisionLayers = PhysicsLayerMask.None;
        scene.Step(actor);
        Assert.Equal(NavigationSupportStatus.Found, actor.Navigator.SupportStatus);
        Assert.NotNull(PhysicalSupport(scene, actor, scene.StartFoot, bounded));
    }

    private static LSCuboidCollider AddNeighbor(GravitasNavigatorScenarioFixture scene,
        GravitasNavigatorActor actor, Neighbor neighbor)
    {
        var near = new LSCuboidCollider
        {
            Layer = new PhysicsLayer(neighbor == Neighbor.OutsideMask ? 1 : 0),
            Size = neighbor == Neighbor.Wall ? Vector3d.One : Slab,
            IsTrigger = neighbor == Neighbor.Trigger,
            IgnoredCollisionLayers = neighbor == Neighbor.Ignored
                ? PhysicsLayerMask.FromLayer(actor.Body.Collider.Layer) : PhysicsLayerMask.None
        };
        var center = neighbor == Neighbor.Wall
            ? scene.StartFoot + Vector3d.Right * Fixed64.FromFraction(3, 4)
            : scene.StartFoot + Vector3d.Down * Fixed64.Quarter;
        var host = new GravitasFixtureMatterAgent(scene.Gravitas,
            new FixedTransform(center, FixedQuaternion.Identity, Vector3d.One));
        if (neighbor is Neighbor.Dynamic or Neighbor.Linked)
        {
            var body = new SolidBody(host, near) { Mass = Fixed64.One, GravityScale = Fixed64.Zero };
            body.Initialize(center, FixedQuaternion.Identity,
                neighbor == Neighbor.Linked ? PhysicsMobilityType.Kinematic : PhysicsMobilityType.Dynamic);
            if (neighbor == Neighbor.Linked)
            {
                var anchor = new FixedTransform(Vector3d.Zero, FixedQuaternion.Identity, Vector3d.One);
                scene.Gravitas.Constraints3D.RegisterJoint(new JointDefinition3D(actor.Body, body, anchor, anchor,
                    JointType3D.BallSocket, JointLimit3D.Unrestricted, JointMotor3D.Disabled,
                    JointCollisionPolicy.SuppressLinked));
            }
        }
        else
            near.InitializeWithNoBody(host);
        return near;
    }

    private static Physics3DSupportHit? PhysicalSupport(GravitasNavigatorScenarioFixture scene,
        GravitasNavigatorActor actor, Vector3d foot, bool bounded)
    {
        var query = new Physics3DSupportQuery(actor.Body.Collider, foot + Vector3d.Up * Offset,
            Fixed64.Quarter, Vector3d.Up, Fixed64.Quarter, Fixed64.MinIncrement, actor.Navigator.SupportLayers);
        if (bounded)
        {
            Assert.Equal(PhysicsQueryExecutionStatus.Completed, scene.Gravitas.Query3D.QuerySupport(
                query, Ample, new PhysicsQueryScratch(128, 16), out var hit, out _));
            return hit;
        }

        var status = scene.Gravitas.Query3D.QuerySupport(query, out var result);
        if (status == Physics3DSupportQueryStatus.NoSupport)
            return null;
        Assert.Equal(Physics3DSupportQueryStatus.Found, status);
        return result;
    }
}
