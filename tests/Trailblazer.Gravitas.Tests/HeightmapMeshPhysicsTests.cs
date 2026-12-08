using FixedMathSharp;
using FluentAssertions;
using Gravitas;
using Gravitas.Colliders;
using Gravitas.Materials;
using Gravitas.Queries;
using Gravitas.Support;
using GridForge.Configuration;
using GridForge.Grids;
using Trailblazer.Gravitas.Tests.Support;
using Trailblazer.Heightmaps;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Gravitas.Tests;

public sealed class HeightmapMeshPhysicsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeightmapAndMeshActorsCommitToTheirOwnGroundInOneFrame(bool raisedCorner)
    {
        using var world = new GridWorld();
        world.TryAddGrid(new GridConfiguration(new Vector3d(-4, -4, -4), new Vector3d(8, 8, 8)), out _)
            .Should().BeTrue();
        using var navigation = TrailblazerWorldContext.Attach(world);
        using var physics = GravitasWorldContext.Attach(world);
        navigation.SetFrameRate(32);
        physics.SetFrameRate(32);

        Fixed64[,] heights = new Fixed64[2, 2];
        var spacing = (Fixed64)4;
        heights[1, 1] = raisedCorner ? spacing : Fixed64.Zero;
        var heightmap = HeightmapSurface.FromHeights("ground", heights, Vector3d.Zero, spacing,
            new HeightmapCompression(Fixed64.Zero, Fixed64.One));
        navigation.Heightmaps.Register(heightmap, (Fixed64)(-4), (Fixed64)8).Should().BeTrue();
        // Both representations read the same [x,z] samples. The mesh diagonal joins (4,0) and (0,4).
        var mesh = new LSMeshCollider(
            [new(Fixed64.Zero, heights[0, 0], Fixed64.Zero), new(spacing, heights[1, 0], Fixed64.Zero),
             new(Fixed64.Zero, heights[0, 1], spacing), new(spacing, heights[1, 1], spacing)],
            [0, 2, 1, 1, 2, 3], MeshColliderMode.Concave)
        {
            Layer = new PhysicsLayer(0),
            Material = new PhysicsMaterial(Fixed64.Half, Fixed64.Quarter, Fixed64.Zero)
        };
        mesh.InitializeWithNoBody(new GravitasFixtureMatterAgent(physics,
            new FixedTransform(Vector3d.Zero, FixedQuaternion.Identity, Vector3d.One)));

        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Half, Fixed64.One, Fixed64.Half),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.None);
        var start = new Vector3d(Fixed64.One, Fixed64.Two + Fixed64.Half, Fixed64.One);
        var infantry = new HeightGroundedNavigator(navigation);

        try
        {
            infantry.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, start, profile);
            infantry.ConfigureHeightmapGrounding(HeightmapGroundingMode.SurfaceLevelAndPosition, heightmap.Name);
            using var vehicle = CreateVehicle(navigation, physics, start, profile);
            vehicle.Navigator.ConfigureHeightmapGrounding(HeightmapGroundingMode.SurfaceLevelAndPosition, heightmap.Name);

            // Host commands are displacements for the coming frame. Resolve the physics target once.
            vehicle.Navigator.AddPositionDelta(Vector3d.Down * (Fixed64)3);
            navigation.Simulate();
            physics.Simulate();
            infantry.Simulate();
            vehicle.Navigator.Simulate();
            var requested = vehicle.Body.PositionTransform.WorldPosition;
            requested.Y.Should().Be(-Fixed64.Half);
            vehicle.Body.Position3d.Should().Be(start);
            vehicle.Navigator.Position.Should().Be(start);

            physics.LateSimulate();
            var accepted = vehicle.Body.Position3d;
            infantry.CommitFrameMotion();
            vehicle.Navigator.CommitFrameMotion();
            navigation.LateSimulate();

            // On the raised-corner quad the mesh is flat here while bilinear sampling already rises.
            Fixed64 infantryY = raisedCorner ? Fixed64.Quarter : Fixed64.Zero;
            infantry.FootPosition.Should().Be(new Vector3d(Fixed64.One, infantryY, Fixed64.One));
            infantry.HeightmapGrounding.ActiveLayerName.Should().Be(heightmap.Name);
            infantry.Motor!.CurrentState.SurfaceLevel.Should().Be(infantryY);
            var heightmapContact = infantry.Motor.CurrentState.GroundState!.Value;
            heightmapContact.SurfaceNormal.Should().Be(Vector3d.Up);
            heightmapContact.SurfaceFriction.Should().Be(Fixed64.Half);
            vehicle.Navigator.Position.Should().Be(accepted).And.NotBe(requested);
            accepted.X.Should().Be(start.X);
            accepted.Z.Should().Be(start.Z);
            accepted.Y.Should().BeInRange(Fixed64.Half, Fixed64.Half + Fixed64.FromFraction(1, 64));
            vehicle.Navigator.SupportStatus.Should().Be(NavigationSupportStatus.Found);
            vehicle.Navigator.Motor!.CurrentState.SurfaceLevel.Should().Be(Fixed64.Zero);
            var support = vehicle.Navigator.Motor.CurrentState.GroundState!.Value;
            support.SurfaceNormal.Should().Be(Vector3d.Up);
            support.SurfaceFriction.Should().Be(Fixed64.Quarter);

            // Compare the same X/Z with point samples so the vehicle's finite support probe
            // does not influence the interpolation comparison.
            CompareSurfaces(navigation, physics, mesh, new Vector3d(1, 0, 1), infantryY, Fixed64.Zero, Vector3d.Up);
            CompareSurfaces(navigation, physics, mesh, new Vector3d(3, 0, 3),
                raisedCorner ? Fixed64.Two + Fixed64.Quarter : Fixed64.Zero,
                raisedCorner ? Fixed64.Two : Fixed64.Zero,
                raisedCorner ? new Vector3d(-1, 1, -1).Normalized : Vector3d.Up);
        }
        finally
        {
            infantry.Reset();
            mesh.Deactivate();
        }
    }

    private static void CompareSurfaces(TrailblazerWorldContext navigation, GravitasWorldContext physics,
        LSMeshCollider mesh, Vector3d point, Fixed64 heightmapY, Fixed64 meshY, Vector3d meshNormal)
    {
        navigation.Heightmaps.TrySampleGround(point, out var sample).Should().BeTrue();
        sample.GroundY.Should().Be(heightmapY);

        var rayOrigin = point + Vector3d.Up * (Fixed64)6;
        physics.Query3D.Raycast(rayOrigin, Vector3d.Down, (Fixed64)8, out Physics3DHit hit,
            PhysicsLayerMask.FromLayer(0)).Should().BeTrue();
        hit.Collider.Should().BeSameAs(mesh);
        hit.Point.Should().Be(new Vector3d(point.X, meshY, point.Z));
        (hit.Normal - meshNormal).Magnitude.Should().BeLessThan(Fixed64.FromFraction(1, 1024));
    }

    private static GravitasNavigatorActor CreateVehicle(TrailblazerWorldContext navigation,
        GravitasWorldContext physics, Vector3d start, NavigationAgentProfile profile)
    {
        var collider = new LSSphereCollider { Radius = profile.Shape.Radius, Layer = new PhysicsLayer(2) };
        var body = new SolidBody(new GravitasFixtureMatterAgent(physics,
            new FixedTransform(start, FixedQuaternion.Identity, Vector3d.One)), collider)
        {
            GravityScale = Fixed64.Zero,
            ContinuousCollisionMode = ContinuousCollisionMode.Continuous,
            Mass = Fixed64.One
        };
        body.UseManualGrounding();
        body.Initialize(start, FixedQuaternion.Identity, PhysicsMobilityType.Kinematic);
        var adapter = new GravitasNavigator3D(navigation, body, PhysicsLayerMask.FromLayer(0),
            supportProbeRadius: Fixed64.FromFraction(1, 8), supportProbeOffset: Fixed64.Quarter,
            supportProbeDistance: Fixed64.Half);
        adapter.Activate(new TrekCondition { Medium = TraversalMedium.Gas }, start, profile);
        adapter.Motor!.Handler.Forces.GravityForce = Fixed64.Zero;
        return new GravitasNavigatorActor(adapter, body);
    }

    private sealed class HeightGroundedNavigator(TrailblazerWorldContext context) : Navigator(context)
    {
        public override void CheckTrekCondition() => TryApplyHeightmapGrounding(surfaceFriction: Fixed64.Half);
    }
}
