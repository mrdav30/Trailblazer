# Heightmap Grounding Alongside Mesh Physics

The engine-neutral example in `Trailblazer.Gravitas.Tests` runs height-grounded
infantry and a kinematic vehicle through one shared simulation frame. Both
actors use ground authored by the host.

## Ownership

- The host authors and publishes the ground data. Trailblazer samples its
  registered heightmaps for actors that opt into heightmap grounding.
- Gravitas owns mesh contacts and the accepted body pose. Use the existing
  `Trailblazer.Gravitas` adapter for any guided actor whose motion Gravitas
  resolves. The adapter commits that pose and translates physical support.
- The scene can use either representation independently. Where actors need
  matching ground elevations, the host owns the shared data and agreement
  policy. The 3D adapter's configured heightmap settings leave physics in
  charge of ground contact and pose.
  [Adapter behavior and verification](../issue-tracker.md#trb-issue-164---gravitasnavigator3d-exposes-inactive-heightmap-settings).

[Heightmap sampling and grounding](../../site/guides/HeightMaps.md#alongside-mesh-physics) ·
[Gravitas ownership and frame lifecycle](../../site/guides/Gravitas.md#who-owns-what).

## Verified example

The test registers a 2×2 heightmap and a bodyless concave mesh from the same
four samples. Both contexts advance at 32 Hz. The host prepares both actors,
resolves Gravitas once, and commits both motions. A three-unit downward request
would move the vehicle's sphere center from `Y = 2½` to `Y = −½`. Continuous
collision detection clips the motion at the mesh, and the adapter commits the
Gravitas pose. Its support is at `Y = 0` with dynamic friction ¼. Infantry
projects its foot to the sampled Y and uses host friction ½.

The flat control agrees at both sample locations. Raising only the `(4,4)`
corner to `Y = 4` gives heightmap and mesh elevations of ¼ and 0 at `(1,1)`,
and 2¼ and 2 at `(3,3)`. The latter mesh face has a normal along `(-1,1,-1)`.
The vertical point queries isolate the interpolation difference from the
vehicle's finite support probe. The nonplanar example makes no gameplay
agreement claim. A host that needs contact agreement chooses its own tolerance.

[Integration test](../../../tests/Trailblazer.Gravitas.Tests/HeightmapMeshPhysicsTests.cs)

```sh
dotnet test tests/Trailblazer.Gravitas.Tests/Trailblazer.Gravitas.Tests.csproj -c Release --filter FullyQualifiedName~HeightmapMeshPhysicsTests
```

## Verification

The December 8 validation used Trailblazer `b27bdb3` with this fixture.
Windows package mode used Gravitas `3.0.0`. Ubuntu source mode used the
[CI sibling pins](../../../.github/workflows/build-and-test.yml), including
Gravitas `58771f9b`. Each environment passed 3,877 core and 154 adapter tests
in Release and 3,763 core and 143 adapter tests in ReleaseLean. All four runs
passed the raw coverage gate for both assemblies. DocFX built with zero warnings.

## Decision before extending the runtime

Name the host behavior that requires closer agreement and define the accepted
height and normal error. Evaluate the existing mesh route for that workload
before proposing an adapter change or specialized physics heightfield backend.
