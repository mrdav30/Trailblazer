# Deterministic Path Simplification and Corridor Optimization

**S1 and S2 complete. Ready for S3–S5.** Start with finalization and
[TRB-Benchmark-056](benchmark-signal-hardening-backlog.md#trb-benchmark-056---scheduled-a-yields-when-the-ray-limit-runs-out).
Then compare candidate selection, obstruction reuse and corridor
construction in one batch. Review the results before S6 integration.
Use the [top-down dodge comparison](done/benchmark-signal-evidence.md#trb-benchmark-048---reuse-top-down-clearance-work-across-a-dodge)
when measuring the cost of following a changed route.

A* found a way around a wall. How much work should it spend trying to
walk straight through it? Use what the search already learned to build
a guide that agents can follow cheaply and safely. Judge success from
the order through arrival, including the cost of getting back on course.

## Why revisit the algorithm?

The [current builder](../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
tries the farthest eligible path node first, then backs up one node per
miss. After a successful shortcut it starts again from the new anchor.

- In [TRB-Benchmark-054](done/benchmark-signal-evidence.md#trb-benchmark-054---measure-unsuccessful-a-simplification-rays),
  100 wall detours spent 32 million covered-address credits. Of 7,455
  attempts, 7,355 were blocked and 100 exhausted that budget. Every
  guide kept its raw path. Reusing map lookups cut mapping cycles by
  14%, but the last guide was still ready on frame 3,773. Disabling
  simplification brought that down to 3,458.
- On an open 64-cell route, one ray reduced 127 points to two and
  allocation from 8,080 to 1,080 B. Keep that opportunity.
- [The gatepost regression](done/issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
  shows how a valid long leg can become hard to follow after a dodge.
  Measure accepted movement even when every guide looks correct.

Keep #054 closed. This plan owns how a new guide is built.
[Guide retention and route recovery](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md)
owns the decision to leave, rejoin or repair a guide in use.

## What can change?

Treat the current algorithm as a control. Replace it outright if a
simpler or more capable approach wins. S3–S5 are competing experiments.
They need not become successive layers in the shipped implementation.
Try new algorithms and combinations when they make a testable prediction.
Record what each saves, what it adds and what would disqualify it.
Run the open route, wall, four-cell bend and displaced walker after
each experiment. Pair acquisition with the gate trips. Compare against
the original builder and the best simpler alternative. Report CPU work,
scheduled readiness and arrival separately. A reduction in one can
hide a regression in another.

- **Internal optimization.** Match guide points, status, dependencies,
  counters, readiness and replay against the starting build.
- **Algorithm change.** Identify intended differences in points, work
  accounting, invalidation and readiness before adoption. Charge the
  bounded work actually required, including candidate selection and
  fallback. Review observable changes and measured tradeoffs with the
  user. Require identical replay for identical inputs on the new contract.

Both approaches must preserve exact endpoint and medium, selected actions
in order, body clearance and traversal permissions. Apply the
[existing cost rule](../../src/Trailblazer/Pathing/Search/NavigationSearchFinalizationRules.cs)
to each replacement. A shorter line through expensive terrain can cost
more than the original leg. Keep authoritative search costs distinct
from the cost of following the emitted guide.

## S1 — Establish the baseline

**No single ray limit won every trip.** Zero rays cleared the wall queue
first. At 1,024 rays per request, 7,455 attempts removed **zero points**
across 100 guides. Disabling simplification made the last guide usable
315 simulation frames earlier. That measures queue delay under the
specified frame limits. It tells us neither CPU time saved nor when
the agents would have arrived.

One ray was enough for the open lane. At the gate, 64 matched
1,024 and beat every smaller positive budget on last arrival. Keep 0, 1,
64 and 1,024 as controls. A new default would be premature.

### Cold wall

Windows x64, .NET 10 Release, Trailblazer `eceafde2`, local sources at
the [CI pins](../../.github/workflows/build-and-test.yml) Chronicler `9cf9296f`,
FixedMathSharp `b2cf4205`, SwiftCollections `ca432c1d`, GridForge
`4173835e` and Gravitas `0915f871`. Tiering and concurrent GC off.

Run the [recovery benchmark](../benchmarking.md#navigator-acquisition-and-recovery-episodes)
with `recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100`.
The stock launch passed all five episodes. For the sweep, run only
`ColdInitial` twice per limit
in fresh contexts. In a disposable copy of [the fixture](../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
vary only the final `NavigationWorkBudget` argument. Keep the 320,000
address cap per request, 10,000-frame guard and FIFO settings fixed.
Each row completed 100 requests with identical replay on repeat, no
failures and 3,542,360 B in the measured frames. Readiness means usable
guidance. This episode ends before measuring travel.

| Ray limit | Attempts | Address credits | Emitted intervals | Address stops | Spare-credit yields | First / median / last ready |
| ---: | ---: | ---: | ---: | ---: | ---: | --- |
| 0 | 0 | 0 | 0 | 0 | 0 | 38 / 1751.5 / 3458 |
| 1 | 100 | 417,600 | 13,060 | 0 | 100 | 41 / 1909 / 3773 |
| 4 | 400 | 1,668,300 | 52,108 | 0 | 100 | 41 / 1909 / 3773 |
| 8 | 800 | 3,365,000 | 104,284 | 0 | 100 | 41 / 1909 / 3773 |
| 16 | 1,600 | 6,830,800 | 208,558 | 0 | 100 | 41 / 1909 / 3773 |
| 64 | 6,376 | 28,149,984 | 834,102 | 14 | 86 | 41 / 1947 / 3859 |
| 1,024 | 7,455 | 32,000,000 | 957,182 | 100 | 0 | 41 / 1909 / 3773 |

**Why one ray still costs frames.** Every budget produced the same
43,900 raw points. Enabling simplification raised scheduler node credits
from 869,698 to 935,398. The [transition scan](../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
spent 21,900 on a route set that disallowed transitions. The
[raw fallback](../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
spent 43,800 copying each point after the start to its own slot.
The write cursor and raw cursor never diverged.

A ray limit can also delay publication. Once the last miss is complete,
the next call switches to `CopyRaw` without spending a credit. The
[scheduler](../../src/Trailblazer/Pathing/Search/Guide/NavigationGuideScheduler.cs)
sees the same search phase and remaining credits and ends the frame.
An address stop enters fallback during the charged ray itself. At 64 rays
the 86 extra yields coincided with 86 extra frames versus 1,024. Other
limits reached the same last frame despite different yields. Do not
infer one frame saved per yield. Isolate this in
[TRB-Benchmark-056](benchmark-signal-hardening-backlog.md#trb-benchmark-056---scheduled-a-yields-when-the-ray-limit-runs-out).

**What actually blocked the rays?** In separate diagnostic runs, log the
source and candidate path ordinals, addressed cells, meter deltas, missing
map intervals and terminal stage around each ray. Check frame hashes,
readiness and counters against the uninstrumented runs. Every smaller
budget followed a prefix of the same farthest-first attempts from node
zero. At 1,024, 100 traces exhausted the address budget. All other 7,355
failed in chain evaluation. None reached the final address or cost test.

- 7,352 crossed the interior of an absent wall cell at X = 50 below
  Z = 95. Check positive-length intervals against exact line clipping
  on the unit grid. Exclude 470 point contacts. Only 1,210 rays crossed
  exactly one missing cell. Another 6,142 crossed several.
- 7,246 hit at least one missing cell already crossed from that source.
  Only 1,619 repeated the entire same set. This is possible reuse on
  this particular map. A generic blocked result supplies no such proof.
- Three chain failures from (26, 8) to (49, 95), (49, 94) and (49, 93)
  had no missing centerline interval. Leave these unclassified and keep
  the full body and chain checks.

**Keep the easy wins.** In the [64-cell open lane](../../tests/Trailblazer.Benchmarks/Pathing/NavigationRayBenchmarks.cs),
every positive limit used one ray, 64 addresses and 64 intervals.
Warm search allocation fell from 8,080 to 1,080 B and 127 points became
two. In the [four-cell bend](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.cs)
the ray from (0, 0) to (2, 1) failed. Zero or one ray kept seven points.
The second attempt to (2, 0) succeeded and left four points including
the raw suffix. With room for a third ray the guide had three points.
Search cost stayed three. A miss cannot rule out the nearer candidate.

### Gate trips

Repeat the [64-walker gate](done/2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
with spatial Navigator, A*, group 7 and default weights for 384 frames.
Vary the same ray limit. Triples are first / median / last frame. First
usable guidance and first committed displacement coincided for every
actor. All 896 orders ended in arrival. The host accepted every proposal
unchanged. No orders failed or remained pending at the cap. The two
highest limits produced identical trip metrics.

| Mode | Rays | Ready and moving | Arrived | Waiting | Other holds | Straight retries | Stuck repaths |
| --- | ---: | --- | --- | ---: | ---: | ---: | ---: |
| Immediate | 0 | 1 / 1 / 1 | 76 / 145 / 158 | 0 | 83 | 849 | 0 |
| Immediate | 1 | 1 / 1 / 1 | 78 / 140 / 156 | 0 | 71 | 906 | 0 |
| Immediate | 4 | 1 / 1 / 1 | 79 / 141 / 166 | 0 | 83 | 840 | 4 |
| Immediate | 8 | 1 / 1 / 1 | 79 / 143 / 169 | 0 | 81 | 854 | 4 |
| Immediate | 16 | 1 / 1 / 1 | 94 / 146.5 / 170 | 0 | 90 | 556 | 4 |
| Immediate | 64, 1,024 | 1 / 1 / 1 | 95 / 141.5 / 154 | 0 | 88 | 715 | 2 |
| Scheduled | 0 | 3 / 16 / 34 | 91 / 161 / 185 | 1,246 | 24 | 872 | 2 |
| Scheduled | 1 | 4 / 27.5 / 61 | 123 / 168 / 217 | 2,145 | 33 | 778 | 1 |
| Scheduled | 4 | 4 / 27.5 / 61 | 123 / 167 / 217 | 2,150 | 32 | 715 | 0 |
| Scheduled | 8 | 4 / 28 / 62 | 121 / 168 / 206 | 2,171 | 42 | 810 | 0 |
| Scheduled | 16 | 4 / 28 / 62 | 124 / 169.5 / 214 | 2,174 | 28 | 613 | 1 |
| Scheduled | 64, 1,024 | 3 / 17 / 36 | 84 / 157 / 186 | 1,225 | 43 | 641 | 3 |

Count waiting actor-frames including reacquisition. Other holds are
stationary frames before arrival outside that wait. Count a second
`CheckStep` in one actor-frame as a straight retry and increases in the
stuck retry counter separately. Individual steps could still exhaust
their budget or require recovery. Diagnostic replays matched the original
movement. At one ray, Scheduled frame 2 finished in `CopyRaw` after
7 of 64 operations with 107 node and 11 edge credits left. The shorter
median trip at 64 rays also came with more holds than the raw route.

## S2 — Inspect the corridor A* already provides

**Use the selected nodes first.** The [workspace](../../src/Trailblazer/Pathing/Search/AStar/NavigationAStarWorkspace.cs)
already holds ordered node and medium pairs, their raw guide ordinals and
a table with cumulative costs, parents, edge kinds and structural
ordinals. S3 can inspect bends here with no new portal array. Account
for the scan, including across scheduler yields.

### Where the geometry goes

1. [Reconstruction](../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
   reverses the parent chain. Planar search leaves here. Spatial replay
   emits node feet and intermediate crossings. In the wall capture,
   21,618 selected edges took the native fast path. The other 282 went
   through resumable replay. Both paths matter even on one flat grid.
2. On a native-only row with enough credits, slots and no overlapping
   registrations, the [selected pair](../../src/Trailblazer/Pathing/Graph/NavigationWorldGraph.NativeEdges.cs)
   recovers the face template. Inspect the **resolved** portal in
   `AppendNativeCrossing`, after [translation or reconstruction](../../src/Trailblazer/Pathing/Graph/Traversal/TraversalEvaluator.cs).
   It has the face segment, direction and size limits. For resumable
   replay inspect `evidence.Portal` once in [CompleteSimple](../../src/Trailblazer/Pathing/Graph/Surface/NavigationSurfaceEdgeRouteWork.cs)
   before yielding individual points. An explicit connection may have
   several witness portals.
3. `AppendGuidePoint` folds coincident anchors while preserving distinct
   addressed nodes. A single crossing point loses the opening's width.
   The [published guide](../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayload.cs)
   keeps addressed points, media, ordered actions, total search cost,
   result, key and validity stamps. Parents, spans and per-node costs
   remain search scratch.

Transitions partition simplification. For a flat native experiment also
split at unproved changes of medium, height, grid or explicit witnesses.
Today's ray is seeded at the source and can leave the selected corridor.
Require the exact end address and cost at most the difference between
the two search costs. Keep clearance, permissions, ordered witnesses,
dependencies and epoch checks, including completed rejected proofs.
Keep the raw suffix available through interruption and rejection.

### How much would retaining openings cost?

Measure warm x64 array allocations at node capacity minus one, including
the 24 B header. One entry per native edge cannot cover arbitrary explicit
witness chains. Figures exclude the owning reference and any cursor.

| Scratch choice | Bytes per edge | Default lane (4,096 nodes) | All 8 default lanes | Wall lane (10,000 nodes) |
| --- | ---: | ---: | ---: | ---: |
| Resolved portal | 104 | 425,904 | 3,407,232 | 1,039,920 |
| Two XZ endpoints | 32 | 131,064 | 1,048,512 | 319,992 |

The [admission gate](../../src/Trailblazer/Pathing/Search/AStar/NavigationAStarAdmissionGate.cs)
provisions workspaces up front. The wall uses one lane for 100 requests.
Actual paths used 204–234 crossings, averaging 219. That is only 7,008 B
of endpoint pairs on average. Eager scratch would also burden planar
callers. Query scratch would leave lease and cache byte limits unchanged.

**Cost of a second pass.** In a disposable zero-ray wall run, just before
simplification, revisit all 21,900 selected pairs. Resolve the native
template and both prisms, apply the profile and checksum the endpoints.
Compare reading the same endpoints from already populated arrays. On
CPU 6, reverse order each repetition, warm twice per path and total the
same repetition across all paths. Median milliseconds over ten repetitions
in each of two launches were 6.74 and 6.31 for re-resolution (range
5.74–7.61), 0.077 and 0.082 for portal reads, 0.069 and 0.057 for pair
reads. Checksums matched. These are hot reads. They omit storage writes,
scheduler accounting and leg validation. They cannot predict a trip win.

### Who owns the crossing evidence?

One A* search owns its unfinished corridor. In S5, read each opening as
the selected edges are replayed, before it becomes a point. For example,
carry the current anchor and the openings limiting the next straight
leg across a scheduler yield. Resume only that search against its valid
graph. Discard this state on completion, cancellation, invalidation or
reset. A later query can reuse the workspace storage with fresh state.

Keep the existing [guide cache and lease rules](../site/guides/PathGuides.md#acquisition).
Compatible requests can reuse a valid, published guide with independent
cursors. A common destination alone does not establish the same A* route.
Do not introduce a shared cache of intermediate crossings or blocked rays.

### Two checks for corridor proposals

- **One-unit doorway.** At X = 0 the gap runs from Z = −½ to ½. A body
  of radius ¼ crossing normally can center within ±¼. The line
  `z = x + 3/16` passes that inset test. At (5/32, 11/32) its squared
  distance to the upper post (0, ½) is 50/1024, below the required
  64/1024. Sweep the body through the approach and departure.
- **Equal corners.** Block the center of a 3×3 unit grid. From (0, 1)
  to (2, 1), the two four-edge routes via Z = 0 and Z = 2 cost four
  with uniform costs. Estimated cost and heuristic tie. Address order
  picks lower Z and an equal cost cannot replace the first parent.
  Use that selected side for the corridor. Shortening the guide keeps
  the authoritative cost of four.

## S3 — Spend rays where they can help

### Isolate finalization first

Hold candidate order fixed. Measure these changes independently and
then together so any scheduling gain can be attributed to its cause.

1. For [#056](benchmark-signal-hardening-backlog.md#trb-benchmark-056---scheduled-a-yields-when-the-ray-limit-runs-out),
   test whether A* can spend the next available credit when it enters
   raw copying. Preserve the scheduler's progress guard, FIFO order and
   slice limits. Check zero remaining credits and an exact last credit.
2. Skip the transition scan when the request prohibits transitions.
   Verify a route with a required action still stops at that action.
3. Leave an unchanged suffix in place when read and write positions
   coincide. Test the opposite case where an accepted shortcut has
   moved the write position and the suffix still needs copying.

Keep a control with the original charges. Compare charging only the
work performed as a separate scheduling change. Record spare-credit
yields, readiness, worst-frame work and arrivals before selecting the
strongest finalization control for the next experiment.

### Choose candidates

Compare the current order with checking the destination once, then
prioritizing bends, portal changes and endpoints of straight runs. Try
exponentially increasing the distance skipped after misses, then refining
promising spans within budget. Include a useful shortcut between bends.

Visibility can fail, succeed and fail again along one route. A failed test
cannot justify discarding an entire interval by binary search. Distinguish
a candidate omitted by a bounded policy from one proved unreachable.
Specify deterministic ties, progress after rejection, and what happens
when the last allowed test fails. Compare rays saved against useful
shortcuts lost, guide size, travel cost and arrival.

## S4 — Prove when one obstruction rules out several candidates

Start with a flat rectangular surface and one fixed source. Can a known
impassable region prove that several candidate segments must cross it?
Try a conservative range of blocked directions **and distances**. A
candidate in front of the wall or through a gap must remain eligible.

Test tangency, one fixed-point increment of clearance, different radii,
overlapping floors, seams and a grid replacement. A failed cost check,
budget stop or generic blocked status supplies no geometric proof.
Scope evidence to its source, body, policy, medium and valid snapshot.
Track dependencies for the decision and fall back to ordinary validation
when uncertain. Keep the proof only if it beats S3 after construction,
invalidation and storage costs.

## S5 — Build a guide from the corridor

Compare consuming each opening once on both replay paths with recovering
selected spans on demand. Measure the state retained across yields,
workspace capacity, extra passes and fallback cost. Check that a yield
between points of the same crossing cannot feed the opening twice.

Try pulling a taut path through the ordered portal openings using a
funnel algorithm. Compare with directly emitting validated straight runs
and the strongest earlier candidate. Also test whether reconstruction
can avoid writing points that simplification immediately discards. For
example, maintain the range of headings that can still pass through
every opening since the last anchor. When the range closes, test a turn
at the limiting opening. Count any replay needed to recover the raw
route if the turn fails or the scheduler yields.

Start on a flat surface. Derive
body-safe openings from GridForge geometry and verify the swept body
through turns. Define stable handling of collinear edges, pinched portals,
repeated points, reversed travel and overflow using FixedMathSharp.

Test weighted areas, one-way edges, steps, slopes, mixed grids, rectangular
and both hex orientations. Split at mandatory witnesses and transitions.
Prove the resulting addresses, costs and dependencies before publication.
Where the corridor cannot establish a safe leg, keep the validated raw
section within the remaining budget or return the appropriate failure.
Never publish a partially proved shortcut. Compare against independent
small-map examples and measure worst-case work on long zigzags.

**Decision.** Select the simplest approach that wins across representative
trips. A smaller budget, a new algorithm or retaining the existing builder
are all valid outcomes. Remove losing prototypes and superseded paths.

## S6 — Integrate the winner and check dimensional parity

- Start with spatial A* through public queries and guide leases. Keep
  [shared ray callers](../site/guides/PathGuides.md#internal-direct-path-simplification)
  working independently. Spatial Flow selects exits from a field. Verify
  its sampling and rejoin behavior separately.
- Review [top-down routes](../site/guides/Pathing.md#retained-top-down-guides)
  and [side-view stages](../site/guides/Pathing.md#immediate-side-view-guides)
  for both algorithms. Compare top-down lookahead with spatial shortcuts.
  Preserve addressed centers, circle sweeps, capsule support, ordered lift,
  crossing and descent, and native Gas and Liquid checks. Share policy
  where contracts match. Document deliberate differences.
- Keep zero rays meaningful. Prefer the existing [work budget](../site/guides/Pathing.md#work-budget).
  Add a host choice only if measured use cases need one. Check defaults,
  validation, cache keys, compatible followers, query records and restore.
- Bound scans, scratch and atomic work. Preserve [scheduler fairness](../site/guides/Pathing.md#spreading-acquisition-across-fixed-frames),
  cancellation, capacity and independent cursors. Test exact and one-below
  limits, yielding mid-build, changing a blocker or policy before publication,
  stale results, reset and disposal. Invalidate every decision that depends
  on changed evidence, including rejections that affected route selection.

## S7 — Verify the whole trip and hand off

Repeat S1 against the starting build and the best simpler control.
Run Immediate and Scheduled, cold and warm, one actor, the gate crowd
and the 100-agent wall. Scale to 500 and 1,000 actors with shared and
distinct requests where capacity permits. Report admission limits and
queue delays separately from work per guide. Include a narrow
opening, an open lane, an unreachable target and a physical deflection.
Compare standalone guidance with Navigator, including the Gravitas barrier
where physical resolution matters. Check accepted poses, action order,
recovery and terminal outcomes. Never count a stopped actor as arrived.

Use balanced launches and report dispersion, frame p95/p99 and worst
frames, CPU per trip, guide points, distance, turns, setup and warm
allocations, workspace and retained bytes. Explain conflicting results.
Require a demonstrable benefit on the target workload without hiding
costs in movement, memory or rare frames. Resolve regressions or obtain
explicit acceptance before keeping them.

Run the [repository gates](../../AGENTS.md#testing-workflow) and compare
fixed-input replay on Windows and Linux in Release and ReleaseLean.
Get independent review of the first shared change and the complete diff.
Update guides, XML and [migration notes](../MIGRATION.md) for changed
contracts, including whether hosts must rebuild or restart saved replays.
Record decisions and rejected alternatives here, reconcile the trackers
and give route recovery the winning guide behavior and trip baselines.
