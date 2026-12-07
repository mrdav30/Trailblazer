# Heightmap Grounding Alongside Mesh Physics

Build one engine-neutral example with height-grounded infantry and
physics-driven vehicles or debris in the same simulation. The example should
show which system supplies ground placement, collision, support, friction,
and impacts for each actor.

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
  [Adapter behavior and verification](issue-tracker.md#trb-issue-164---gravitasnavigator3d-exposes-inactive-heightmap-settings).

[Heightmap sampling and grounding](../site/guides/HeightMaps.md) ·
[Gravitas ownership and frame lifecycle](../site/guides/Gravitas.md#who-owns-what).

## First slice

1. Run one heightmap-grounded Navigator and one body over authored ground
   with a Gravitas mesh. Verify accepted positions, contact ownership, and
   that the scene exercises the fixed prepare, resolve, and commit order.
2. If the example needs agreement on shared ground, build both representations
   from one small authored sample set in the host. Compare a flat patch and
   points between the samples of a nonplanar quad. Bilinear height sampling
   and triangular faces can disagree even when their vertex heights match.
3. Document the setup and representational difference. Record which surface
   owns each result and any tolerance the host accepts. Keep the example on
   existing APIs. Use a narrow sample-to-mesh authoring path if needed.

## Decision before extending the runtime

Name the host behavior that requires closer agreement and define the accepted
height and normal error. Evaluate the existing mesh route for that workload
before proposing an adapter change or specialized physics heightfield backend.
