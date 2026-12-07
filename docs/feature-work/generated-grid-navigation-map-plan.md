# Navigation Maps for Generated GridForge Volumes

**Opened:** 2026-11-29

**Status:** Ready for Trailblazer implementation. GridForge completed the
physical generation and body-clearance proofs on local develop. This plan
owns the runnable host, map publication, guidance, controller motion and
streaming regression.

Start by reproducing TRB-Issue-162 below. Then deliver one engine-neutral
example and a regression that both call the same tracked recipe. Document
one command from a clean Trailblazer checkout with the local LSF siblings
to generate, check, publish and traverse the three regions. All inputs and
expected results must be available from source control.

## What the host supplies

GridForge produces physical cells. The host identifies air passages, flooded
shafts, impassable cells and any other authored areas.
Trailblazer combines those facts with the unit's profile and the published
policy when it acquires a guide. This places generation outside the navigation
query and gives the same geometry a useful Gas and Liquid control.
[GridForge generation record](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/done/deterministic-procedural-grid-generation-plan.md)
and [Trailblazer volume traversal](../site/guides/VolumeTraversal.md).

| Input | How to use it |
| --- | --- |
| Complete local cells and normalized grid configuration | Register the sparse cells in the context's `GridWorld`. Give `NavigationMapBuilder` that configuration and a stable host-owned string `MapId` per sector. The ordinary builder creates a spatial map covering physical Y layers. |
| Sector and recipe identity | Derive the map ID from stable world content and signed sector coordinates. Keep recipe version, settings, edits and bake revision with the content. Runtime grid slots and spawn tokens identify live registrations only. |
| Material policy | For uniform air, use `SetDefaultCell` with Gas and a Fly requirement. For uniform water, use Liquid and Swim. Supply area, enter cost, radius and height clearances. Use `AddCell` for baked exceptions. With heterogeneous sparse semantics, omit the default and emit just the admitted addresses in canonical order. |
| Physical clearance | Lay out the full body-sized approach, turn, shaft and exits. A default supplies traversal semantics for unlisted cells. Physical presence, blockage, profile clearance and swept-prism coverage still govern travel. |

Use the existing [map builder](../../src/Trailblazer/Pathing/Map/NavigationMapBuilder.cs)
and [authoring guide](../site/guides/MapAuthoring.md) for the first integration.
Introduce reusable API only if this host exposes a missing operation.

The three generated sectors have distinct geometry. Unique-geometry map
binding is sufficient for this recipe. If streamed layers share the same
geometry, construct each map builder with its expected geometry and call
`BindGridName` with its registration's distinct ordinal name. Give
overlapping layers distinct priorities when the replay must select the same
physical cells after a different load order. A spatial endpoint's `MapId`
restricts endpoint selection. The body still needs clearance through the
winning cells. A hole in the winner can interrupt the route.
[Named registration and body-clearance contracts](../site/guides/NavigationMaps.md#binding-named-registrations)

A grounded Navigator using spatial Solid/A* crossed both exit cells on a
named overlay under both working-frame origins and load orders. With the
eastern overlay cell removed, a fresh request returned `NoPath` and the
actor's foot held its starting position for eight frames. Removing the
overlay let it cross on the base maps again.
[GridForge streamed seam acceptance case](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/done/named-grids-and-priority-lookup-plan.md#streamed-seam-acceptance-case)

## Phase 1 — Bake and publish one generated region

**Entry evidence, 2026-11-29.** On local develop Release and ReleaseLean,
the seed-42 version 1 walker used sector X=0, a 5×5 domain, start (2,0,2),
target 9 and a 4,096-step ceiling. It finished in 17 moves. The host
registered the same nine addresses at Y=0,1,2. With a Gas/Fly or Liquid/Swim
default, A* guided up and down the central column. Removing the middle layer
produced `NoPath` for A* and Flow. Flow on the intact 27-cell fixture
returned `Stale` despite a settled graph. Giving every in-bounds address a
baked slot was a diagnostic control. The issue tracker's smaller nine-cell
bent-column fixture returns `Stale` for both A* and Flow on a current graph.
Turn that reproduction into a regression. If a required prism has no
physically present alternative, rule out that edge and retain the dependencies
that can make it usable after an edit. Keep
genuine stale-generation and disconnected-route controls. The smoke check
exercised guide acquisition and consumption in one region.
[TRB-Issue-162 reproduction and closure criteria](issue-tracker.md#trb-issue-162---an-absent-sparse-coverage-cell-makes-volume-search-report-stale)

The 2026-12-01 priority review repeated the one-region checks on both local
package variants. The nine-cell bent fixture still returned `Stale` for A*
and Flow. A straight nine-cell control succeeded for both, as did A* on the
27-cell walker. Flow on the walker returned `Stale`. Removing the middle
layer gave `NoPath` in all three layouts. Each result held uphill and downhill
for Gas/Fly and Liquid/Swim. TRB-Issue-162 remains the first implementation
step for this generated-volume plan.

1. Start with a version 1 `RectangularWalker` floor. Require `Complete`,
   then materialize the chosen floor addresses at three physical Y indices in
   a configuration with the corresponding height. Treat extrusion as explicit
   host authoring. Later region recipes can supply their own physical indices.
2. Attach one `TrailblazerWorldContext` to that world. Build one immutable
   map and an exact `NavigationAreaPolicy` revision. Admit the policy and
   a `NavigationMapCommitOperation` carrying `PreparedNavigationMap`.
   Assign unique operation sequences and eligible fixed frames deterministically.
3. Advance `context.Simulate()` with a bounded frame allowance. Check the
   receipts for application or rejection, then check the map's
   `IsMaterialized`, configuration and current grid generation through
   `GetNavigationGraphDiagnostics()`. A default-backed map can finish
   materializing on a later frame. Open the query only when the policy and
   its required maps are ready. [Map publication](../site/guides/MapPublication.md)
4. Request an ordinary spatial `PathQuery` with map-specific endpoints on
   different Y layers, an exact starting medium, matching allowed media,
   capability, body profile and area policy. Acquire and consume A* and Flow
   guides in each direction, once for Gas and once for Liquid. Record logical
   addresses, medium, statuses and arrival. Endpoints and guide samples must
   demonstrate an actual ascent and descent. Use a bounded frame/sample count.
   Drive a guided Navigator with `Simulate()` and `CommitFrameMotion()`.
   Check its accepted foot and medium at arrival.
   Map authoring works with the base Trailblazer context. A collision-backed
   host can attach its usual Gravitas partitions to the same physical world.

## Phase 2 — Cross sectors with a body that fits

Use the seed-42 host volume recipe v1 and `RectangularWalker` v1. Each region
has 16×7×16 unit prisms. Use the recorded seed derivation, 24-cell base floor,
three-layer extrusion, face order and passage stamps. Check each region's
sorted local XYZ byte triples against the provider's SHA-256 before registering
it. If generation exhausts a work or fill limit, keep that region unpublished.
[Recipe and three expected hashes](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/done/deterministic-procedural-grid-generation-plan.md#reproduce-the-physical-fixture)

| Signed sector (X,Z) | World center of local (0,0,0) | Required faces | Standing cells / work |
| --- | --- | --- | ---: |
| (−1,−1) | (0,0,0) | East | 123 / 385 |
| (0,−1) | (16,0,0) | West, north | 303 / 884 |
| (0,0) | (16,0,16) | South | 231 / 604 |

The standing cylinder has radius ¾ and height 1½. The first and last local
cell centers are both (8,1,8), in different sectors. Their world foot points
are (8,¼,8) and (24,¼,24). These feet lie inside the prisms on layer 0.
Check that endpoint discovery includes the intended layer-1 prisms and
assert the resolved map, local address and foot. A half-unit search window
reaches layer 1 here while other centered anchors are at least one unit
away. Exercise bounded `NearestNavigable` resolution and the Flow arrival
radius explicitly on this larger body.

The physical reference crosses east from
(15,1,10) to (16,1,10), climbs in the middle sector, crosses north from
(29,5,15) to (29,5,16), and descends. Those four seam coordinates denote
cell centers. GridForge certified 54 cardinal sweeps each way. Trailblazer
may find a shorter legal path. Assert arrival, both seams and a real climb
and descent, then compare each algorithm's own replay across registration
orders. Give each grid its own spatial map, with radius and height clearances
at least as large as the standing profile on the admitted route. Run separate
Gas/Fly and Liquid/Swim cases with automatic face seams and medium transitions
disabled.

| Change one input | Observable result |
| --- | --- |
| Keep the body and required physical volume available | A* and Flow each reach the intended logical endpoint across X, Z and Y in both directions. Repeat each algorithm under reversed registration order and compare its replay. |
| Remove middle local (9,3,8) beside the shaft | Standing fails the physical sweep (24,2,8) → (24,3,8) while both centerline cells remain. An alternate guide is valid if its own sweeps fit. |
| Remove all nine cells on the middle sector's north face | The two physical interiors remain present. A fresh A* or Flow query must report `NoPath` after the graph settles. |
| Remove a required sparse cell under a map default, then restore it | The default cannot bridge the gap. After publication, a fresh query can traverse the restored address. |
| Set the entire crossing of a Gas route to Liquid only, remove the required capability, or deny its area | Isolate each input. A physically connected route still fails semantic admission. Gas/Liquid contact alone does not authorize a change of medium. |
| Exhaust a bounded publication/query allowance | Record pending work, rejected admission, budget/capacity outcomes and geometric rejection separately. A failed acquisition issues no usable guide. |

Reuse the [volume-edge](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationVolumeEdgeTests.cs),
[volume-ray](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationVolumeRayTests.cs)
and [determinism](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationVolumeTransitionDeterminismMatrixTests.cs)
fixtures for their exact body and medium controls. Drive the generated case
through public publication and guide entry points. If a later fixture streams
vertical regions separately, add an upper/lower pair with a shared Y face.

### Posture-dependent passage

Exercise a low section with standing room on both ends. On the GridForge
fixture, a radius-¾ unit crouches from height 1½ to ¾ at the same foot.
A diameter-¾ ball uses an enclosing cylinder of radius ⅜ and height ¾.
Use the provider's climb for these dimensions. Its separate low-passage
control uses a radius-¼ standing unit. In the entry bay that unit and a wider
ball each fit while a simultaneous linear resize reaches a missing upper flank. Lowering first,
then widening, fits throughout.
[Body sizes, exact anchors and negative controls](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/done/procedural-grid-generation-hardening-plan.md#5-guarantee-body-sized-openings-and-approaches)

At the entry, commit the current motion and call `TryReplaceNavigationProfile`
between frames. Check that success preserves the accepted foot, medium and
destination, then reacquire guidance for the new profile. Gas/Liquid graph
anchors center each profile in its prism, so verify the connection from the
accepted foot as well as the subsequent guided legs. Try standing in the low
section and verify rejection preserves the crouched profile and guidance.
Stand successfully in the exit room and repeat on the return trip. Publish
local clearance limits if a passage requires a particular posture. A host
promising physical fit can check the actual stationary envelope with
`TraceNavigationBodyInto`. Animated resizing needs clearance along its own
shape sequence. [Navigator profile replacement](../site/guides/Navigator.md#runtime-profile-replacement)
and [replacement regressions](../../tests/Trailblazer.Tests/Navigation/Navigator/NavigatorProfileReplacement.Tests.cs).

## Phase 3 — Stream, replay and measure

- Hold a guide through the middle sector and unload that sector. Advance
  maintenance and observe stale guidance at its next use. Regenerate the
  same sorted cells, verify their hash, and recreate the sector in the same
  normalized binding, including a reused grid slot, and verify new generation
  identity, matching canonical content and successful fresh acquisition.
  If a frame handoff changes the normalized binding, rebuild the map in the
  replacement context. A same-ID bake replacement requires a compatible
  binding and an increasing bake version. [World graph lifecycle tests](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationWorldGraphLifecycleTests.cs)
- Bake the same uniform fixture once with a default and once with explicit
  entries for every admitted address. Compare effective traversal and replay
  after both are ready. Measure preparation, admission-to-ready frames,
  cold and warm A*/Flow acquisition, guide consumption and unload/reload.
  Record dimensions, physical/explicit cell counts, configured budgets,
  allocated bytes, warmed retained bytes and peak overlap at handoff.
  Keep query concurrency fixed and record the value to separate context
  workspace cost from map cost. [Benchmark signal tracker](benchmark-signal-hardening-backlog.md#trb-benchmark-010---query-concurrency-sets-the-up-front-cost-of-a-navigation-context)
- Publish one engine-neutral example and focused regressions for the selected
  path. Verify the local develop stack in Release and ReleaseLean, checking
  provider revisions and map/guide replay across both target assemblies on a
  supported runtime. For source restore/build/test use
  `-p:UseLocalLsfStack=true -p:DisableTransitiveProjectReferences=true -p:BuildInParallel=false -m:1`.
  Apply the [repository test and coverage gates](../../CONTRIBUTING.md).

The 2026-12-01 replay used Trailblazer `97a2d1945a54` with the GridForge
phase 3 changes applied to `7bbb14210b26`. That base revision was already
selected by [Trailblazer develop CI](../../.github/workflows/build-and-test.yml).
Both binaries targeted net10.0. Each pair ran the 48 grounded seam cases
and the 48 single-region Gas/Liquid guide cases described above.

| Local configuration | GridForge DLL SHA-256 | Trailblazer DLL SHA-256 |
| --- | --- | --- |
| Release | `2EB4D6EAA484A82EB2A9B84E57CF63ABED6A435E3DBCEB97E7C9349BC54F3A19` | `4A9C9353E08CCF89FDF4F70A181B30088BA13AECCA68CA0EAFE658731A0B3AE3` |
| ReleaseLean | `BCE960F29E59C70CAC6D4A9A90BE320EA5CFA9BF4F8645A1BA6204C741BDEFB5` | `221694A792BD6E4448B91D0BE37E9E568CF4ED7874C1832C0CDC2C0101E7E591` |
