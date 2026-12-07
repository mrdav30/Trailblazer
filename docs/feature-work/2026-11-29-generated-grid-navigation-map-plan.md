# End-to-End Navigation on Generated GridForge Volumes

Deliver one engine-neutral host example and a focused integration regression
that share the same recipe and use the existing public APIs. GridForge
established the physical fixture and body-clearance reference, and
Trailblazer covers the sparse-hole defect in TRB-Issue-162.

Document one command from a clean Trailblazer
checkout with the local LSF siblings to generate the regions, author and
publish the maps, cross both seams, and verify guide invalidation and
reacquisition after a sector reload. Keep the fixture inputs and expected
results in source control. Treat any gap found by the example as a concrete
reproduction to evaluate before proposing a runtime change.

## Grid, map, and runtime ownership

GridForge's walker returns floor indices for the host to shape and register
as sparse physical cells. The host owns the volume recipe, map authoring,
and the classification of air passages, flooded shafts, and impassable
areas. It supplies explicit semantics to `NavigationMapBuilder` before
publication. The same physical fixture can therefore run as Gas or Liquid.

Trailblazer validates and publishes the host-authored maps against the
registered geometry. It builds the traversal graph, checks body clearance
using GridForge geometry, issues guides, and invalidates those guides when
their dependencies change. Generation and terrain classification run in the
example host before publication.
[GridForge generation record](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/done/deterministic-procedural-grid-generation-plan.md)
and [Trailblazer volume traversal](../site/guides/VolumeTraversal.md).

| Input | How to use it |
| --- | --- |
| Complete local cells and normalized grid configuration | Register the sparse cells in the context's `GridWorld`. Give `NavigationMapBuilder` that configuration and a stable host-owned string `MapId` per sector. The ordinary builder creates a spatial map covering physical Y layers. |
| Sector and recipe identity | Derive the map ID from stable world content and signed sector coordinates. Keep recipe version, settings, edits and bake revision with the content. Runtime grid slots and spawn tokens identify live registrations only. |
| Navigation semantics | For uniform air, use `SetDefaultCell` with Gas and a Fly requirement. For uniform water, use Liquid and Swim. Supply area, enter cost, radius and height clearances. Use `AddCell` for baked exceptions. With heterogeneous sparse semantics, omit the default and emit just the admitted addresses in canonical order. |
| Physical clearance | Lay out the full body-sized approach, turn, shaft and exits. A default supplies traversal semantics for physically present, unlisted cells. An absent sparse address supplies no physical coverage. Blockage, profile clearance and the complete swept body still govern travel. |

Build the example with the existing public map authoring and publication APIs.
[Map builder](../../src/Trailblazer/Pathing/Map/NavigationMapBuilder.cs) and
[authoring guide](../site/guides/MapAuthoring.md).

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

## Phase 1 — Publish and traverse one generated region

Use the small seed-42 fixture as a smoke check of the host's public API
sequence. The existing TRB-Issue-162 regression covers connected and
disconnected sparse columns, both search algorithms, both media, and
invalidation when an absent coverage cell is filled.
[TRB-Issue-162 evidence](done/issue-evidence.md#trb-issue-162---an-absent-sparse-coverage-cell-makes-volume-search-report-stale)

1. Call version 1 `RectangularWalker` with seed 42, sector X=0, a 5×5 domain,
   start (2,0,2), target 9 and a 4,096-step ceiling. Require `Complete`.
   The host extrudes the nine floor addresses at Y=0,1,2 and registers
   the resulting 27 cells in its `GridWorld`.
2. Attach one `TrailblazerWorldContext` to that world. In the host, build one
   immutable map and an exact `NavigationAreaPolicy` revision. Admit the
   policy and a `NavigationMapCommitOperation` carrying `PreparedNavigationMap`.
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
   Drive a guided Navigator with `Simulate()` and `CommitFrameMotion()` in the
   base Trailblazer context. Check its accepted foot and medium at arrival.

## Phase 2 — Cross the generated sector seams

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
cell centers. GridForge certified 54 cardinal sweeps each way. Accept any
legal route that crosses those two sector boundaries, including a shorter one.

Publish one spatial map per grid with radius and height clearances at least
as large as the standing profile on the admitted route. Use **automatic face
seams** for both crossings. The published east/west and north/south face
pairs supply the cross-sector connections. Each crossing needs compatible
faces and complete physical coverage for the swept body. Run separate
Gas/Fly and Liquid/Swim cases with `allowTransitions: false`. Assert that the
route stays in its requested medium, crosses both boundaries, climbs and
descends, and reaches the expected endpoint. Follow at least one of those
routes through committed Navigator motion in the example. Compare each
algorithm's replay with its own result under reversed registration order.
[Volume traversal and seams](../site/guides/VolumeTraversal.md).

| Change one input | Observable result |
| --- | --- |
| Keep the body and required physical volume available | A* and Flow each reach the intended logical endpoint across X, Z and Y in both directions. Repeat each algorithm under reversed registration order and compare its replay. |
| Remove middle local (9,3,8) beside the shaft | Standing fails the physical sweep (24,2,8) → (24,3,8) while both centerline cells remain. An alternate guide is valid if its own sweeps fit. |
| Remove all nine cells on the middle sector's north face | The two physical interiors remain present. A fresh A* or Flow query must report `NoPath` after the graph settles. |
| Remove a required sparse cell under a map default, then restore it | The default cannot bridge the gap. After publication, a fresh query can traverse the restored address. |
| Set the entire crossing of a Gas route to Liquid only, remove the required capability, or deny its area | Isolate each input. A physically connected route still fails semantic admission. Gas/Liquid contact alone does not authorize a change of medium. |
| Exhaust a bounded publication/query allowance | Record pending work, rejected admission, budget/capacity outcomes and geometric rejection separately. A failed acquisition issues no usable guide. |

The integration regression covers the intact route and the removed north
opening. Use the other rows to isolate a failure in the example. The existing
fixtures supply exact body and medium controls for that diagnosis.
[Volume edges](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationVolumeEdgeTests.cs),
[volume rays](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationVolumeRayTests.cs),
and [determinism](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationVolumeTransitionDeterminismMatrixTests.cs).

## Phase 3 — Unload and regenerate the middle sector

1. Retain a guide across the middle sector and unload that sector. Advance
   graph maintenance and verify that the next guide use reports `Stale`.
2. Regenerate the same sorted cells and verify the content hash. Register the
   sector in the same normalized binding, exercise reuse of a grid slot, and
   verify that the new registration has a distinct generation identity. Wait
   for the host-authored map to materialize against that registration.
3. Acquire fresh guidance and verify arrival across both seams. The example
   and regression use the same recipe and public lifecycle. A different
   normalized binding requires a new map for that binding. A same-ID bake
   replacement requires a compatible binding and an increasing bake version.
   [World graph lifecycle tests](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationWorldGraphLifecycleTests.cs).

Verify the example and focused regression with the local develop stack in
`Release` and `ReleaseLean`. Record the provider revisions and check map and
guide replay across both target assemblies on a supported runtime. For source
restore, build, and test, use
`-p:UseLocalLsfStack=true -p:DisableTransitiveProjectReferences=true -p:BuildInParallel=false -m:1`.
Apply the [repository test and coverage gates](../../CONTRIBUTING.md).

## Follow-up scenarios

Consider these once a host needs the specific behavior or the example exposes
a gap. A separately streamed vertical region can use an upper/lower pair with
a shared Y face. A collision-backed example can attach its usual Gravitas
partitions to the same physical world.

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

### Default versus explicit entries

Bake the same uniform fixture once with a default and once with explicit
entries for every admitted address. Compare effective traversal and replay
after both are ready. Measure preparation, admission-to-ready frames, cold
and warm A*/Flow acquisition, guide consumption, and unload/reload. Record
physical and explicit cell counts, dimensions, budgets, allocated bytes,
warmed retained bytes, and peak overlap at handoff. Keep query concurrency
fixed and record its value to separate context workspace cost from map cost.
[Query concurrency measurements](benchmark-signal-hardening-backlog.md#trb-benchmark-010---query-concurrency-sets-the-up-front-cost-of-a-navigation-context).

## Prior evidence

The 2026-11-29 seed-42 walker produced nine floor cells in 17 moves in
both local profiles. Before the TRB-Issue-162 fix, A* traversed the intact
27-cell extrusion while Flow returned `Stale` after publication settled.
Explicit slots for every in-bounds address served as a diagnostic control.
The 2026-12-01 rerun reproduced the result and found both algorithms returned
`Stale` on the smaller bent column. Both succeeded on the straight nine-cell
control. Removing the middle layer produced `NoPath` in all three layouts.
The results held uphill and downhill for both Gas/Fly and Liquid/Swim.
The 2026-12-06 regression verified the fixed bent-column behavior.

The 2026-12-01 replay used Trailblazer `97a2d1945a54` with the GridForge
phase 3 changes applied to `7bbb14210b26`. That base revision was already
selected by [Trailblazer develop CI](../../.github/workflows/build-and-test.yml).
Both binaries targeted net10.0. Each pair ran the 48 grounded seam cases
and the 48 single-region Gas/Liquid guide cases described above.

| Local configuration | GridForge DLL SHA-256 | Trailblazer DLL SHA-256 |
| --- | --- | --- |
| Release | `2EB4D6EAA484A82EB2A9B84E57CF63ABED6A435E3DBCEB97E7C9349BC54F3A19` | `4A9C9353E08CCF89FDF4F70A181B30088BA13AECCA68CA0EAFE658731A0B3AE3` |
| ReleaseLean | `BCE960F29E59C70CAC6D4A9A90BE320EA5CFA9BF4F8645A1BA6204C741BDEFB5` | `221694A792BD6E4448B91D0BE37E9E568CF4ED7874C1832C0CDC2C0101E7E591` |
