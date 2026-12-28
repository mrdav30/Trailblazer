# Deterministic Path Simplification and Corridor Optimization

**[S7 verification](#s7--verify-the-whole-trip-and-hand-off) complete.**
[Spatial A* now targets a bend](#s6--integrate-the-winner-and-check-dimensional-parity)
when the direct leg is blocked and the selected route doubles back.
On the 100-walker wall, four rays per guide reduced 43,900 points to
600 and kept all 100 search costs. The [full trip](#whole-trip-controls)
finished 1,274 frames earlier than the starting build.

Use the [top-down dodge comparison](benchmark-signal-evidence.md#trb-benchmark-048---reuse-top-down-clearance-work-across-a-dodge)
when measuring the cost of following a changed route.

A* found a way around a wall. How much work should it spend trying to
walk straight through it? Use what the search already learned to build
a guide that agents can follow cheaply and safely. Judge success from
the order through arrival, including the cost of getting back on course.

## Why revisit the algorithm?

At the start, the [builder](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
tried the farthest eligible path node first, then backed up one node per
miss. After a successful shortcut it started again from the new anchor.

- In [TRB-Benchmark-054](benchmark-signal-evidence.md#trb-benchmark-054---measure-unsuccessful-a-simplification-rays),
  100 wall detours spent 32 million covered-address credits. Of 7,455
  attempts, 7,355 were blocked and 100 exhausted that budget. Every
  guide kept its raw path. Reusing map lookups cut mapping cycles by
  14%, but the last guide was still ready on frame 3,773. Disabling
  simplification brought that down to 3,458.
- On an open 64-cell route, one ray reduced 127 points to two and
  allocation from 8,080 to 1,080 B. Keep that opportunity.
- [The gatepost regression](issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
  shows how a valid long leg can become hard to follow after a dodge.
  Measure accepted movement even when every guide looks correct.

Keep #054 closed. This record covers how a new guide is built.
[Guide retention and route recovery](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md)
owns the decision to leave, rejoin or repair a guide in use.

## What can change?

Treat the original algorithm as a control. Replace it outright if a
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
[existing cost rule](../../../src/Trailblazer/Pathing/Search/NavigationSearchFinalizationRules.cs)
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
the [CI pins](../../../.github/workflows/build-and-test.yml) Chronicler `9cf9296f`,
FixedMathSharp `b2cf4205`, SwiftCollections `ca432c1d`, GridForge
`4173835e` and Gravitas `0915f871`. Tiering and concurrent GC off.

Run the [recovery benchmark](../../benchmarking.md#navigator-acquisition-and-recovery-episodes)
with `recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100`.
The stock launch passed all five episodes. For the sweep, run only
`ColdInitial` twice per limit
in fresh contexts. In a disposable copy of [the fixture](../../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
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
from 869,698 to 935,398. The [transition scan](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
spent 21,900 on a route set that disallowed transitions. The
[raw fallback](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
spent 43,800 copying each point after the start to its own slot.
The write cursor and raw cursor never diverged.

A ray limit can also delay publication. Once the last miss is complete,
the next call switches to `CopyRaw` without spending a credit. The
[scheduler](../../../src/Trailblazer/Pathing/Search/Guide/NavigationGuideScheduler.cs)
sees the same search phase and remaining credits and ends the frame.
An address stop enters fallback during the charged ray itself. At 64 rays
the 86 extra yields coincided with 86 extra frames versus 1,024. Other
limits reached the same last frame despite different yields. Do not
infer one frame saved per yield. Isolate this in
[TRB-Benchmark-056](../benchmark-signal-hardening-backlog.md#trb-benchmark-056---scheduled-a-yields-when-the-ray-limit-runs-out).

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

**Keep the easy wins.** In the [64-cell open lane](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationRayBenchmarks.cs),
every positive limit used one ray, 64 addresses and 64 intervals.
Warm search allocation fell from 8,080 to 1,080 B and 127 points became
two. In the [four-cell bend](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.cs)
the ray from (0, 0) to (2, 1) failed. Zero or one ray kept seven points.
The second attempt to (2, 0) succeeded and left four points including
the raw suffix. With room for a third ray the guide had three points.
Search cost stayed three. A miss cannot rule out the nearer candidate.

### Gate trips

Repeat the [64-walker gate](2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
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

**Use the selected nodes first.** The [workspace](../../../src/Trailblazer/Pathing/Search/AStar/NavigationAStarWorkspace.cs)
already holds ordered node and medium pairs, their raw guide ordinals and
a table with cumulative costs, parents, edge kinds and structural
ordinals. S3 can inspect bends here with no new portal array. Account
for the scan, including across scheduler yields.

### Where the geometry goes

1. [Reconstruction](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
   reverses the parent chain. Planar search leaves here. Spatial replay
   emits node feet and intermediate crossings. In the wall capture,
   21,618 selected edges took the native fast path. The other 282 went
   through resumable replay. Both paths matter even on one flat grid.
2. On a native-only row with enough credits, slots and no overlapping
   registrations, the [selected pair](../../../src/Trailblazer/Pathing/Graph/NavigationWorldGraph.NativeEdges.cs)
   recovers the face template. Inspect the **resolved** portal in
   `AppendNativeCrossing`, after [translation or reconstruction](../../../src/Trailblazer/Pathing/Graph/Traversal/TraversalEvaluator.cs).
   It has the face segment, direction and size limits. For resumable
   replay inspect `evidence.Portal` once in [CompleteSimple](../../../src/Trailblazer/Pathing/Graph/Surface/NavigationSurfaceEdgeRouteWork.cs)
   before yielding individual points. An explicit connection may have
   several witness portals.
3. `AppendGuidePoint` folds coincident anchors while preserving distinct
   addressed nodes. A single crossing point loses the opening's width.
   The [published guide](../../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayload.cs)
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

The [admission gate](../../../src/Trailblazer/Pathing/Search/AStar/NavigationAStarAdmissionGate.cs)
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

Keep the existing [guide cache and lease rules](../../site/guides/PathGuides.md#acquisition).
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

**Take the direct shot once. If it misses, use the bends A* already
found.** On the wall, three more long, straight legs per walker did
most of the useful work. Repeatedly aiming at the destination after
every turn made the same guide much more expensive.

These were disposable .NET 10 Release experiments at `cff22c47` with
the [S1 sources and limits](#cold-wall).
Run the same 100 queries individually to count points and compare raw
A* costs, then through the scheduler to measure work and readiness.
Use the [gate](#gate-trips) to catch costs transferred to steering.
Keep the original builder as a control throughout.

### Isolate finalization first

[TRB-Benchmark-056](../benchmark-signal-hardening-backlog.md#trb-benchmark-056---scheduled-a-yields-when-the-ray-limit-runs-out)
reproduced with candidate order fixed. The table shows the last frame
with newly usable guidance. Each wall run still emitted 43,900 points.

| Change | Wall, 1 ray | Wall, 64 rays | Gate, 1 ray Scheduled | Last gate arrival |
| --- | ---: | ---: | ---: | ---: |
| Original | 3,773 | 3,859 | 61 | 217 |
| Skip operations but keep their charges | 3,773 | 3,859 | 61 | 217 |
| Continue through an uncharged stage change | 3,700 | 3,773 | 39 | 197 |
| Skip empty transition scan | 3,685 | 3,771 | 61 | 217 |
| Skip self-copy | 3,573 | 3,659 | 61 | 217 |
| Skip both | 3,485 | 3,571 | 61 | 217 |
| Both skips plus continuation | 3,458 | 3,485 | 34 | 185 |

Keep these three changes together as the **finalization control**.

1. Within one [A* advance](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs),
   continue only if simplification changed stage while pending and spent
   neither a node nor a lookup. End on charged work. Keep the outer
   scheduler guard, FIFO order and slice limits. Skipping the copy alone
   moved all 75 spare-credit gate pauses from copying to dependency sorting.
2. Reuse the selected transition count from reconstruction. Zero means
   no barrier to find even if the query allowed actions. Preserve the
   yield before the first ray if replay spent the final node credit.
   Without it, two existing tests missed the window to change the world
   or policy and observe a stale result.
3. Leave a whole remaining suffix in place only when read and write
   cursors coincide. After compaction, still copy the displaced suffix.
   On a local miss keep the adjacent raw leg and resume at the next
   anchor. Abandoning the whole suffix lost a later shortcut in the
   [first-source regression](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.cs).

This removed 65,700 wall node charges. Peak operations per frame stayed
10 at one ray and 64 at 64 rays. At one ray, gate waits fell from 2,145
to 1,213 actor-frames, other holds rose from 33 to 43 and straight
retries from 778 to 845. Scheduling changes can alter the crowd even
with the same guide builder.

### Finalization integration

Against `29cb4493`, keep the no-node check **before** skipping the
transition scan. The scheduler can call the same search again with
spare lookups after replay has exhausted its node allowance. Both
calls must stop before the first proof. Once a proof has started,
continue to respect atomic ray accounting and the usual stale checks.

The [scheduled bend regression](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
allows transitions but selects none. A miss at one ray publishes seven
points using 27 nodes, the same as disabling rays. Two rays compact
the prefix, move two suffix points and publish four points using 26
nodes. With one fewer credit, exactly one payload copy remains for
the next frame in each case. The old build stopped at 23 nodes with
both positive limits.

Repeat the [gate trips](#gate-trips) with the same seven limits. All
896 orders arrived on each build. At 1, 4, 8 and 16 rays, spare-credit
copy pauses fell from 75, 76, 57 and 57 to zero. None moved to sorting.
Movement and status hashes matched across builds for Immediate at every
limit and Scheduled at 0, 64 and 1,024. The other Scheduled runs started
earlier and changed the crowd. Last arrivals were 185, 189, 184 and 183
respectively. Each build matched its own diagnostic replay.

For the [cold wall](#cold-wall), repeat both builds in reverse order
on CPU 6 at 64 rays with a warmup and a measured run per launch.
Readiness moved from 41 / 1,947 / 3,859 to 38 / 1,762.5 / 3,485.
Both used 6,376 rays, 28,149,984 address credits and 3,538,736 B
through readiness. Node charges fell from 935,398 to 869,698. Peak
operations stayed at 64. Timed frames totaled 11.33 / 11.58 seconds
before and 10.88 / 10.72 after. Frame p99 stayed near 10 ms.
The worst observed frame fell from 27.07 to 13.22 ms across these
two launches. Atomic rays can still dominate individual frames.
With one ray, a single paired launch moved readiness from
41 / 1,909 / 3,773 to 38 / 1,751.5 / 3,458 with the same 417,600
address credits and ten peak operations. Frame p99 rose from 5.99 to
6.29 ms and the observed maximum from 7.13 to 14.47 ms.

For the gate, time submission through last arrival on CPU 6. Run two
forward and reverse pairs, each with one warmup and four measured trips
per case. Alternate the ray limits. The first baseline warmup and some
samples overlapped another suite finishing. The fully isolated second
pair reproduced the one-ray Scheduled increase (+5.4% cycles).

| Gate | Median million thread cycles | Median frame p99 (ms) | Worst frame (ms) | Median trip bytes |
| --- | ---: | ---: | ---: | ---: |
| Scheduled 1 | 1,109 → 1,166 | 4.86 → 5.96 | 17.57 → 14.61 | 326,932 → 322,036 |
| Immediate 1 | 1,086 → 1,103 | 6.47 → 6.34 | 25.40 → 24.79 | 269,176 → 271,156 |
| Scheduled 64 | 1,346 → 1,354 | 5.93 → 6.38 | 14.10 → 25.78 | 224,396 → 226,184 |
| Immediate 64 | 1,384 → 1,397 | 7.04 → 6.78 | 51.21 → 50.20 | 185,652 → 184,680 |

Only the one-ray Scheduled case changed movement in this timing set.
It finished 32 simulation frames earlier with 67 more straight retries
and 5.1% more median cycles. The other three cases shifted by 0.6–1.5%
with overlapping ranges. These totals include guide creation and
recovery. They cannot isolate the cost of the finalizer itself.

### Why the one-ray gate costs more

**Earlier guidance changes how many walkers meet at the gate.** In a
disposable build, switch the three changes together within one process.
Time the fixed step in four parts using thread cycles, reversing the
variant order each trial. With default forces, eight trips per variant
put the context step at 71 → 70 million median cycles, preparing motion
at 956 → 1,005 million and committing it at 58 → 54 million. The late
context step stayed below one million. Enabling only the stage change
also raised trip cost. Skipping fewer operations did not remove it.

In separate instrumented runs, neighbor scans visited 405,285 → 418,925
entries. Step checks rose from 9,329 to 9,541, including 1,573 → 1,927
checks that a dodge still allows a return toward the A* waypoint.
Moving the opening one cell either way and reversing the assignment of
starts to actors also produced earlier arrivals with higher median cycles.
With zero local weights the trip instead took fewer cycles and ended
on frame 181 versus 205.

For a timing control, record each actor's guide adoption frames on the
old algorithm. In a diagnostic replay with the new one, defer validation
registration until the frame before the corresponding adoption. Matching
only the initial 64 starts left a different trajectory. Matching all 106
adoptions, including later reacquisitions, reproduced the XZ position
hash through arrival on frame 217. Median trip cycles were 1,074 versus
1,077 million over eight trials each. The normal new run took 1,119
million and ended on frame 185. This control introduces no runtime delay
or per-actor history in the library.

Hosts can trade some of this earlier movement for lower total CPU use.
Repeat with the two uninstrumented builds, six trips per launch in both
orders. With one ray and the default 256 edge credits the old build
took 1,073 million median cycles and the new one 1,144 million.
At 128 edge credits the new build took 1,074 million and finished on
frame 208. At that same limit the old build took 1,063 million and
finished on frame 267. This setting changes the whole queue and does
not guarantee lower frame tails. Measure the host's actual population.
Keep the existing defaults and the faster finalizer. Track the cost of
the additional movement in
[TRB-Benchmark-058](../benchmark-signal-hardening-backlog.md#trb-benchmark-058---crowded-gate-after-earlier-guide-adoption).

### Choose candidates

Wall totals at 1,024 rays per request, including unsuccessful attempts.
Every variant below preserved the 100 authoritative A* costs. Several
were unsuitable for other reasons. Early prototypes predate the
last-credit guard and local fallback correction above.

| Policy after a miss | Rays | Address credits | Points | Last ready |
| --- | ---: | ---: | ---: | ---: |
| Original | 7,455 | 32,000,000 | 43,900 | 3,773 |
| Finalization control | 7,455 | 32,000,000 | 43,900 | 3,485 |
| Back up by 1, 2, 4, 8, … | 9,756 | 32,000,000 | 42,863 | 3,686 |
| Also refine a hit up to three times | 29,226 | 32,000,000 | 17,018 | 3,795 |
| Largest deviation from chord | 1,292 | 2,090,904 | 18,154 | 3,768 |
| Scan to next bend, retry goal | 18,500 | 8,550,000 | 9,400 | 3,591 |
| Halve span to estimate axis run, retry goal | 700 | 1,188,600 | 18,400 | 3,423 |
| Follow successive runs | 9,400 | 567,000 | 9,400 | 3,398 |
| Also fold exact midpoints | 400 | 459,000 | 9,400 | 3,402 |

The deviation scan ranked the absolute XZ cross product on eighth-unit
coordinates, earliest tie first, with at most four visits per path node
on average. It spent 949,460 scheduler node credits. Repeated midpoint
refinement sampled between a miss and a success. Visibility along the
path can change repeatedly, so neither a miss nor a hit certifies a range.
The halving variant stopped at a single-edge run after the first anchor.
It left most of the staircase after the wall raw.

### How to reproduce the combined candidate

- Preserve zero rays and the first eligible destination test. After a
  miss, try runs only on one rectangular Solid map without overlaps,
  explicit connections, seams or selected actions. Else keep the
  ordinary candidate order. Do not store openings or share scratch.
- Start one node ahead. Probe offsets 2, 4, 8, … clamped to the end,
  then halve the bracket between the last match and first mismatch.
  Match equal Y and a common X or Z index with absolute index distance
  equal to the offset. Widen differences before subtracting. Charge one
  scheduler node per probe and save the bracket across yields.
  This selects a candidate. It proves nothing about traversability.
- Test that endpoint with the existing ray, body, cost and dependency
  rules. On success look for the next run from there. On a failed
  run keep one raw leg and resume ordinary selection. Respect the
  remaining finalization allowance. When rays run out, keep the suffix.
- After reaching an interior anchor, a one-edge run can contain exactly
  three raw points at one height on the same X or Z line. If the middle
  coordinate is strictly between the others, keep the endpoint and the
  replayed edge evidence. Charge a node instead of recasting that same
  segment. Keep this optional fold behind the positive ray allowance.
  Limits of 2, 3, 4 and 5 produced 37,000, 19,100, 18,400 and 9,400
  wall points respectively. The fifth ray lets folding continue even
  though none of those edges needs it. Preserve this as a control.
  Test a separate node charge for compaction after ray exhaustion.

The last change removed 9,000 rays for 9,000 more node charges and
four later readiness frames versus runs alone. The combined build
used 855,926 nodes and emitted 26,260 trace intervals. Frame allocations
through readiness fell from 3,542,360 to 1,611,960 B. The 64-cell
open lane still took one ray, 64 addresses and two points, but allocated
1,096 instead of 1,080 B. Even zero rays paid the extra 16 B per search.
S6 dropped the fold and its cursors. The open lane returned to 1,080 B.

## S4 — Prove when one obstruction rules out several candidates

**Retire the obstruction cache.** It saved work on a fixed list of rays.
In a real search the original order spent the freed budget on more
unsuccessful candidates. Better candidate selection largely removed the
opportunity.

For a fixed source on one flat rectangular Solid map, keep the last
absent cell from a completed blocked trace with positive crossing
length. Exclude overlap, seams, explicit links and transitions. For
centered endpoints, first require the cell center inside the segment's
inclusive index bounds. With displacement `(dx,dz)` and cell offset
`(x,z)` from the source, require
`2 × abs(dx × z − dz × x) < abs(dx) + abs(dz)`. This excludes tangency.
Spend a lookup per check. Only a proven interior crossing skips a ray.
Keep the graph version and world stamp for decisions using that cell.
Never infer a blocker from cost, budget or a generic refusal.

- Independent rational clipping agreed on 128,520 tuples, including
  9,528 strict crossings. Across 94 paired cases, costs and addressed
  points matched. Include widths ½, 1 and 2, offsets, radii ⅛ through ½,
  raw neighbors of ¼, tangency, openings, stacked floors, explicit links,
  seams, transition permission enabled and a four-ray cap. Replacing
  the grid after a skip returned stale.
- The original wall prefix offered 4,917 skips worth 21,180,114 address
  credits. With the same **limits**, 13,540 actual rays still used all
  32 million credits. The guides retained 31,032 points and finished on
  frame 3,790. The search and ray objects grew by 16 and 8 B respectively
  on x64, even without an extra array.
- On the small paired cases this cut 10,794 rays to 8,530 with the old
  order, but only 1,164 to 1,161 with deviation selection. Combining
  both on the wall changed none of the deviation row's results. The
  proposed run strategy changes anchors after the first useful leg,
  further limiting reuse from the same source.

## S5 — Build a guide from the corridor

**Use the selected route as a source of candidates. Keep its original
witnesses until each replacement is proved.** The radius-inset funnel
failed the body check. The fastest reconstruction failed fallback
and publication checks.

### What the crossings can tell us

Capture the portal at [direct replay](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
and at evidence resolution in [resumable replay](../../../src/Trailblazer/Pathing/Graph/Surface/NavigationSurfaceEdgeRouteWork.cs),
before emitting its points. Compare both endpoints in order with
re-resolution from the selected node pairs. All 21,900 matched once
each, including 282 resumable and 21,618 direct crossings. See the
[storage and second-pass comparison](#how-much-would-retaining-openings-cost).
None of the recommended changes needs a second portal array.

- Pulling a taut string through portals inset by the radius gave 800
  points but cut the post on **all 100** wall paths. Between (49¼, 94½)
  and (49½, 94¾) the squared distance to the post reaches 1/32. The
  body needs 1/16. The [equal-corner control](#two-checks-for-corridor-proposals)
  also clipped. Increasing the inset to ⅜ worked here but cannot cover
  every body or angle. Collapsing each opening to its midpoint raised
  the wall total to 22,100 points.
- Snapping the limiting turns to route nodes produced 600 points in an
  independent wall geometry check. The unsnapped funnel selected the
  same points in reverse at insets ¼, ⅜ and ½.
  On a 2,048-edge alternating staircase, snapping took 2,052
  portal visits and four points versus 2,049 points for axis runs.
  On 128 repetitions of east 4, north 8, east 4, south 8, both emitted
  513 points. Pulling revisited portals for 4,095 visits versus 3,072
  edges. These numbers cover geometry alone.
- With ordinary navigation validation, a funnel limited to flat unit
  cells on eighth-unit coordinates recovered openings on demand. Charge
  one node per read, allow four visits per remaining node per proposal
  and fall back on a pinch, unsupported span or unsafe cross product.
  It took 500 rays and 684,600 credits, retained 18,400 points and
  finished on frame 3,499. It also failed the
  first-source regression. A narrowing heading window produced 9,400
  points but took 18,500 rays. These runs predate the
  [open-corner fix](../issue-tracker.md#trb-issue-185---spatial-movement-rejects-an-open-four-cell-corner).
  Never round past an unproved corner.
- Folding collinear points **during reconstruction** finished on frame
  3,303 with 100 rays and 9,400 points. It failed seven of 70 existing
  A* checks, including blocked and overpriced shortcuts, exhausted
  allowance, portal handling and mutation. This motivated the narrower
  post-replay fold in S3.

### Check the actual trips

Across 25 builds including controls, 228 distinct build, mode and limit
combinations completed **14,592 of 14,592** gate orders. No acquisition
failed or remained pending. Separate diagnostic replays matched the
pose, displacement and status hashes within each combination. All 100
[displaced-walker cases](issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
passed. These checks alone would have accepted the unsafe fallback
changes above. On Windows x64 Release all 2,614 tests under
`Trailblazer.Tests.Pathing.*` passed independently on the original
build, the finalization control and runs plus folding. Repeat on both
profiles and operating systems after integration.

At 64 rays, Immediate runs plus folding matched the original trajectory.
For Scheduled the last start moved from 36 to 34. Arrivals moved from
84 / 157 / 186 to 96 / 158.5 / 188. Waiting fell from 1,225 to 1,169,
other holds rose from 43 to 46 and stuck repaths fell from three to
two. Retrying the goal after long runs pushed last arrival to 199.
Keeping the original order on paths up to 16 nodes brought it to 185
but added 12 holds and two repaths over baseline.

For a second check, extend the [wall fixture](#cold-wall) to exact
arrival. Keep the 10,000-frame guard and 32 Hz clock. The original
Slow speed cannot finish in that time. Request Fast, use
`TrekSpeeds.FromMaximum(4)`, sideways and backwards maxima of 4 and
ground acceleration 1,024. Compare the same 100 orders per row.

| Policy | Rays allowed | First / median / last arrival | Waiting | Other holds |
| --- | ---: | --- | ---: | ---: |
| Original | 1,024 | 2,561 / 4,251.5 / 5,937 | 190,970 | 0 |
| Original, disabled | 0 | 2,558 / 4,094 / 5,622 | 175,192 | 0 |
| Finalization control | 1 | 2,558 / 4,094 / 5,622 | 175,192 | 0 |
| Halve span, retry goal | 1,024 | 2,171 / 3,820.5 / 5,406 | 174,036 | 61 |
| Successive runs | 1,024 | 2,158 / 3,814 / 5,430 | 172,452 | 62 |
| Runs plus folding | 64 | 2,158 / 3,816 / 5,434 | 172,612 | 64 |

All reached the exact destination. The halving variant won last wall
arrival but moved Immediate gate arrival from 154 to 162 and repaths
from two to eight. Check both populations. A smaller guide alone cannot
predict when the last walker will arrive.

### Wall clearance for S6

[TRB-Benchmark-057](../benchmark-signal-hardening-backlog.md#trb-benchmark-057---wall-guard-rejects-clear-corner-passes)
replaced the square corner test with FixedMathSharp's strict sweep of
the current disc against the wall. The [recovery benchmark](../../benchmarking.md#navigator-acquisition-and-recovery-episodes)
checks every committed step outside the frame timer and still stops at
readiness. Extend it to arrival only for the trip comparison above.

In the 64-ray runs-plus-folding replay, the old guard would reject 137
of 197 nearby segments. The closest center stayed 0.250243 units from the
wall with a radius of 0.25. To check independently, split the segment
at each wall face coordinate. Minimize squared distance to the rectangle
on each interval using exact fractions, including both endpoints.
The sweep agreed on all 581 nearby segments from the original, halving,
successive runs and combined trips. All four replays matched their
previous frame hashes and arrival records.

For a boundary check, start at (−r, r/2) and finish at (0, 5r/4)
relative to the upper left corner in XZ, with r = ¼. This grazes the
corner two fifths of the way through the step. Lowering both Z values
by one raw unit must fail even though both endpoints remain clear.
Both profiles matched the independent calculation on 36 boundary cases
and 8,000 generated sweeps in addition to the recorded segments.

With the integrated finalizer at `aab470f5` and 64 rays, the first
walker arrived on frame 2,558, the median was 4,105 and the last of
100 arrived on frame 5,649. The group accumulated 176,275 waiting
frames and zero other holds.

### CPU and frame cost

Run on CPU 6 in forward and reverse build order. Warm each case once
per launch. The Pathing suite was running concurrently, generally on
CPU 2. Treat timings as directional. Repeat in isolation before adoption.

For the wall, take one measured cold run per launch through readiness.
Sum the timed frames. Process CPU includes validation. The table shows
both runs and the larger frame percentiles and maximum in milliseconds.

| Wall policy | Frame sum (s) | Process CPU (s) | p95 / p99 / worst (ms) | Frame bytes |
| --- | --- | --- | --- | ---: |
| Original, 1,024 | 12.32 / 12.52 | 9.70 / 10.22 | 7.28 / 12.15 / 27.66 | 3,538,736 |
| Original, zero | 10.63 / 10.68 | 8.70 / 8.91 | 6.44 / 7.97 / 23.86 | 3,538,736 |
| Runs, 1,024 | 10.80 / 10.86 | 8.88 / 9.08 | 6.38 / 7.36 / 20.27 | 1,608,336 |
| Runs plus folding, 1,024 | 10.74 / 11.12 | 8.89 / 9.06 | 6.53 / 8.03 / 20.20 | 1,608,336 |

Both run variants approached the cost of disabling simplification.
Their timings overlap. The extra 9,000 short rays mattered much less
than the long misses. Frame bytes in this table exclude the first
invocation, which added 3,624 B to each positive-limit row.

For the gate, measure submission plus complete frames through the last
arrival. Use medians of six trips per row, three per launch, alternating
limit order. The final column gives the worst individual frame across
those trips. Compare against the [S1 arrival and recovery counts](#gate-trips).

| Gate | Million thread cycles (range) | Trip ms | Frame p95 / p99 ms | Worst ms |
| --- | --- | ---: | --- | ---: |
| Scheduled 1, original | 1,140 (1,097–1,159) | 396 | 4.81 / 6.05 | 19.81 |
| Scheduled 1, finalization | 1,167 (1,150–1,181) | 387 | 4.93 / 6.00 | 6.97 |
| Scheduled 1, combined | 1,155 (1,141–1,197) | 383 | 4.88 / 5.93 | 9.12 |
| Scheduled 64, original | 1,353 (1,339–1,421) | 454 | 5.65 / 7.03 | 11.49 |
| Scheduled 64, combined | 1,274 (1,269–1,359) | 423 | 5.29 / 6.33 | 15.54 |
| Immediate 64, original | 1,411 (1,378–1,452) | 476 | 5.74 / 7.50 | 61.27 |
| Immediate 64, combined | 1,328 (1,322–1,374) | 438 | 5.93 / 7.62 | 33.41 |

Starting sooner at one ray still cost more median cycles. At 64 rays
the combined build saved about 6% median cycles in both modes, with a
worse Scheduled outlier. Median trip bytes moved from 224,600 to 226,320
Scheduled and 186,648 to 186,440 Immediate. These trips include guide
creation, movement and recovery.

### Open corner control

With [#185](issue-evidence.md#trb-issue-185---spatial-movement-rejects-an-open-four-cell-corner)
on `8ceae464`, the 100-walker Scheduled wall at 64 rays matched all
5,649 original frame checksums, ready frames and waiting counts. First,
median and last arrivals stayed at 2,558 / 4,105 / 5,649. Query work
rose by 76,220 lookups and 41,800 edges. Scheduler lookup charges went
from 1,033,880 to 1,106,422. Frames at the lookup ceiling rose from
64 to 95. The two captures allocated 3,570,512 and 3,570,960 B across
the trip. Eight frames differed by 224 B in either direction. Repeat
before attributing the small net difference to the ray change.

Repeat the [gate trip](#why-the-one-ray-gate-costs-more) with 64 walkers
and default weights. All 64 arrived in each run. Arrival frames below
give first / median / last.

| Acquisition | Rays | Before | Open corners |
| --- | ---: | --- | --- |
| Immediate | 1 | 78 / 140 / 156 | 78 / 143 / 157 |
| Scheduled | 1 | 94 / 160.5 / 185 | 94 / 159 / 183 |
| Immediate | 64 | 95 / 141.5 / 154 | 81 / 138 / 161 |
| Scheduled | 64 | 84 / 157 / 186 | 111 / 151 / 202 |

At 64 rays Scheduled, the last start stayed on frame 36. Total
distance fell from 997.335 to 980.523 and stuck repaths from three
to two. Waiting rose from 1,225 to 1,247 actor-frames and other
holds from 43 to 49. Diagnostic builds enabled the proof separately
by caller. Motion alone matched the original checksums. Simplification
alone stranded 10 Scheduled and nine Immediate walkers at 64 rays,
and four Scheduled at one ray, by frame 384. Keep motion and shortcut
clearance aligned when comparing new builders.

Compare `8ceae464` → #185 on Windows x64 Release, .NET 10.0.16,
the CI sibling pins, CPU 6, tiering and concurrent GC off. Use the
same 64-walker gate, one warmup per case, then four trips alternating
ray limits per launch in baseline / candidate / candidate / baseline
order. Take medians of eight trips including submission. The frame
percentile excludes submission.

| Gate | Rays | Million thread cycles | Trip ms | Frame p99 ms | Trip bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Immediate | 1 | 1,022 → 1,041 | 285.1 → 291.5 | 3.84 → 3.91 | 271,156 → 269,392 |
| Scheduled | 1 | 1,075 → 1,092 | 300.3 → 304.7 | 2.79 → 2.83 | 322,036 → 321,736 |
| Immediate | 64 | 1,303 → 1,286 | 363.0 → 359.0 | 4.18 → 4.94 | 184,680 → 181,804 |
| Scheduled | 64 | 1,254 → 1,313 | 349.5 → 365.7 | 3.28 → 3.59 | 226,184 → 233,316 |

Scheduled at 64 rays used 4.6% more cycles. Trips ranged from 1,236
to 1,279 million before and 1,300 to 1,329 million after. The other
ranges overlap. Isolate changed crowd motion and guide acquisition
under [#058](../benchmark-signal-hardening-backlog.md#trb-benchmark-058---crowded-gate-after-earlier-guide-adoption).

### Beside a vertex

With [#186](issue-evidence.md#trb-issue-186---an-open-ray-past-a-rectangular-vertex-still-fails)
the open span (53, 95) → (98, 51) takes two points instead of 179,
still at cost 89. The center crosses two different faces near each
corner. Count each entered cell even when the leg between faces is short.

Repeat the [open corner control](#open-corner-control) against `121d7755`.
On the 100-walker Scheduled wall at 64 rays, all arrived with no
non-wait holds. First / median / last arrival improved from
2,558 / 4,105 / 5,649 to 2,256 / 3,887.5 / 5,511. Last readiness
slipped from 3,485 to 3,662. Waiting increased from 176,275 to 185,496
actor-frames. Both runs spent 6,376 simplification rays and expanded
727,024 nodes. More rays now continue past the first face. Scheduler
lookups rose from 1,106,422 to 2,708,603 and frames at the limit
from 95 to 277. Checking the vertex and leg separately had required
3,455,251 lookups and delayed readiness to frame 3,750.
Across the two different trips the recorder counted 3,570,960 →
3,573,480 B in frames, including acquisition. After last readiness
it counted 8,456 → 5,824 B. Use the [matched warm probes](issue-evidence.md#trb-issue-186---an-open-ray-past-a-rectangular-vertex-still-fails)
to isolate the cost of an individual step.

For the 64-walker gate use the same eight-trip medians as #185.
Run the two builds in baseline, candidate, candidate, baseline
order with four trips after warmup per launch. Compare full steps
through the last arrival. Keep instrumentation and the independent
swept-disc check against both posts in separate replays.

| Gate | Rays | First / median / last arrival | Million thread cycles | Trip ms | Frame p99 ms | Trip bytes |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| Immediate A* | 1 | 78 / 143 / 157 → 79 / 137.5 / 156 | 1,010 → 924 | 281.6 → 257.7 | 3.82 → 6.33 | 269,392 → 234,512 |
| Scheduled A* | 1 | 94 / 159 / 183 → 85 / 148 / 184 | 1,055 → 925 | 293.7 → 257.7 | 2.74 → 2.52 | 321,736 → 268,220 |
| Immediate A* | 64 | 81 / 138 / 161 → 74 / 121 / 147 | 1,235 → 1,072 | 343.5 → 298.5 | 4.85 → 4.57 | 181,804 → 157,652 |
| Scheduled A* | 64 | 111 / 151 / 202 → 110 / 145.5 / 175 | 1,271 → 1,112 | 354.1 → 309.9 | 3.66 → 3.48 | 233,316 → 192,696 |
| Immediate Flow | 64 | 79 / 150 / 156 → 78 / 154.5 / 172 | 1,094 → 1,011 | 305.2 → 282.0 | 6.37 → 7.77 | 111,108 → 109,908 |
| Scheduled Flow | 64 | 107 / 192.5 / 231 → 93 / 180 / 213 | 1,257 → 1,091 | 350.4 → 304.1 | 3.10 → 3.41 | 203,232 → 182,984 |

All 64 walkers arrived in every case. At 64 rays Scheduled A*,
waiting fell from 1,247 to 1,149 actor-frames and other holds from 49
to 5. Immediate Flow still took 16 frames longer despite fewer holds
(131 → 88). See [the Flow controls in R2](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#flow-at-the-gate-after-186)
for the effects of leaving a field near a bottleneck.

In Immediate A*, frame 81 set the one-ray p99 in all eight candidate
runs. The count traveling directly rose from 18 to 40 in that frame
without new completed queries or allocations. The baseline rose from
13 to 19. With 64 rays both builds finished 56 queries on frame one,
evaluating 14,962 → 21,184 edges in 35.49 → 45.26 ms.

As a control set `ConfigurePathRechecks(16, i % 16)` before submission
in the same actor order. Immediate one-ray p99 was 3.44 → 2.74 ms.
This changes the route and leaves initial acquisition together. At 64
rays Immediate the first frame still took 47.61 ms. Scheduled p99 at
64 rays went from 3.70 to 3.97 ms. Keep pacing host-controlled.

#### Resolving gaps in the same grid

The first version fell back to GridForge's full body trace whenever
the shoulder box couldn't prove clearance. One-ray Immediate p99
rose from 3.77 to 9.27 ms. At 64 rays Immediate frame one took
62.04 ms. Scheduled spent 4.8% more trip cycles and had 85 non-wait
holds including 77 samples that reported `BudgetExceeded`.

Count calls to the body trace separately from timings. Immediate frame
one at 64 rays needed 175 full traces. Frame 81 at one ray needed 26
alongside 95 direct rays, including formation checks. In this gate the
blocked cells exist in GridForge but have no navigation data. Once the
center is proven and the shoulders fit the local rectangle, the only
remaining question at such a cell is whether the swept disc overlaps it.

Test three alternatives in the same gate. Rejecting an unavailable
vertex early left 12 traces on frame one and 12 on frame 81. Checking
the actual segment against the unauthored prism eliminated all of
them. Keeping single-face clearance for optional guide replacements
as well reduced the one-ray Immediate p99 from 6.47 to 5.73 ms across
six trips per build. It left the 64-ray first frame above 46 ms and
introduced a second rule for legal crossings. Skipping backward faces
after charging each portal saved about 2 ms on that frame. Keep one
geometry rule and revisit repeated portal work under
[#059](../benchmark-signal-hardening-backlog.md#trb-benchmark-059---repeated-work-at-open-spatial-corners).

### Decision before S6

Keep the [one-raw-unit offset](issue-evidence.md#trb-issue-188---distinct-crossings-can-lose-the-interval-between-faces)
beside the 45 by 44 and exact 45 by 45 open controls. A candidate
must charge the actual side cell even when crossing times coincide
after rounding.

For [authored connections](issue-evidence.md#trb-issue-187---rounding-rejects-an-aligned-authored-entry),
check the selected edge in isolation. A parallel native route can hide
a rejected entry. Preserve anchor order on vertical chains too.

Repeat the control, snapped funnel and successive runs with the same
integrated finalizer, [swept wall check](#wall-clearance-for-s6) and
[open-corner proof](../../site/guides/PathGuides.md#crossing-a-corner-on-an-open-floor).
On an open floor the 45-pair staircase from (53, 95) to (98, 50)
now simplifies to two points at cost 90 with one ray. Measure how often
each builder actually selects that span on the wall trip. Keep blocked
and missing neighbors as controls.

Keep successive runs as the simpler challenger. Compare folding the
redundant midpoint with leaving that single edge raw. Keep zero rays
as an explicit opt-out. For positive limits, try charging only a node
for a proven redundant point even after the final ray. On a zero-node
slice yield before inspecting the three points. Still require a
dedicated matrix for weights, one-way permissions, steps, slopes,
overflow, page boundaries, repeated points, mixed grids, both hex
orientations and mandatory actions. A geometric match alone
never grants a new crossing. Reject added complexity if the simpler
builder wins the full trip.

S6 chose the bend search and left individual midpoint folding out.
The additional proof matrix above applies if that experiment reopens.

## S6 — Integrate the winner and check dimensional parity

### Choosing a bend

Keep the first attempt at the goal. After a blocked ray, find the
earliest foot from which the remaining route never doubles back.
For native rectangular Solid steps, that suffix has exactly as many
edges as the Manhattan distance between its end cells. Once true, the
equality holds for every shorter suffix. Search that boundary by
bisection. This says nothing about visibility.

Prove the approach with the existing ray. Keep the next raw crossing
and foot, then find the end of the following straight run. Its axis
test works because the suffix cannot reverse. Try that leg and then
the goal. An unsuccessful proposal can still try nearer feet.
Each probe costs one scheduler node, can pause before reading the
route and needs no additional buffer. Keep every completed ray's
evidence, including a miss. Retain exact endpoint and cost checks,
transition barriers, dependency reservations and the raw fallback.

An early version only tried bends if the first miss suggested that
testing all nearer feet would exceed the remaining address budget.
On the small wall, raising that limit from 1,539 to 1,540 with four
rays changed six points back to 41. Choosing by route shape removed
that threshold and kept the gate replays identical.

### Why retain a crossing

Repeat the [swept wall trip](#wall-clearance-for-s6) from `4f66a67b`
with the earlier builders on the same finalizer and corner rules.
Use 100 cold Scheduled orders and 64 rays per order. Count holds
outside the acquisition wait. All 100 arrived in each row.

| Builder | Points | Rays | Covered addresses | Last ready | Last arrival | Holds |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Farthest first | 43,900 | 6,376 | 28,149,984 | 3,662 | 5,511 | 0 |
| Successive runs | 12,400 | 6,400 | 531,000 | 3,393 | 5,179 | 64 |
| Runs with midpoint folding | 9,400 | 400 | 459,000 | 3,402 | 5,094 | 63 |
| Snapped funnel | 600 | 600 | 685,800 | 3,377 | 5,075 | 59 |
| Bend without a raw crossing | 400 | 400 | 1,003,500 | 3,289 | 4,758 | 56 |
| Bend with one raw crossing | 600 | 400 | 1,003,200 | 3,290 | 4,749 | 0 |

Only the bend variants in this table selected the full (53, 95) to
(98, 50) diagonal on all 100 routes. Folding after the final ray
reproduced the folded trip at four rays. The simpler bend search
avoids a separate proof for deleting individual midpoints.

A walker at about (49.20, 94.60) could enter waypoint tolerance
beside the post. Aiming straight across from there cut into the wall.
Keeping the portal and foot gave it room to turn. Keeping **two**
raw crossings finished two frames earlier but spent another 252,600
addresses and added 100 points. One crossing also had fewer total
waiting frames. Against the original builder the first, median and
last arrivals moved from 2,256 / 3,887.5 / 5,511 to 1,560 / 3,096 /
4,749. The scheduler spent 827,981 node credits instead of 869,698.

### Scope and controls

- [Public leases](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationDirectRayDetourTests.cs)
  agree across Immediate and Scheduled, dense and sparse walls and
  a disconnected second map. The two scheduled leases advance
  independently. Closing the opening invalidates both.
- [Slice checks](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.Detours.cs)
  pause both searches, rotate the wall, block the approach and close
  the opening mid-scan. With four rays, 185 address credits finish
  the guide and 184 keep the unproved suffix. Zero rays keep all raw
  steps. No change to query keys, defaults, records or host choices.
- Keep the ordinary shortcut order across seams, on maps with authored
  connections, on hex grids, for Gas and Liquid, and on routes with
  actions. Retain the [corner and authored-entry controls](#decision-before-s6).
  The route's own map changes matter. An unused second map does not.
- Spatial Flow samples and rejoins selected exits independently.
  Both planar algorithms keep addressed steps. Top-down steering
  checks lookahead from accepted progress with a circle sweep.
  Side-view retains supported lift, crossing and descent. None of
  those contracts allows discarding steps using a spatial guide's
  bend search. Keep the shared clearance rules with their existing
  owners.

### Timing and replay

Compare `4f66a67b` with `f7201e7b` to isolate the bend search on
the same corner rules. In two balanced launches per build, a fresh
100-walker wall in a warmed process took 14.34–14.37 → 9.03–9.15 s
of simulation time summed over frames. Process CPU including checks
fell from 14.28–14.39 to 9.14–9.30 s. Frame p95 fell from 11.52–12.52
to 3.20–3.23 ms, p99 from 15.71–15.73 to 4.33–4.41 ms and the worst
frame from 39.00–58.49 to 5.46–6.66 ms. Frames allocated 3,542,752 →
1,124,680 B. All 100 guides matched across 4, 64 and 1,024 rays.
The gate kept its trajectories, with trip cycles within 0.6% at
one and 64 rays. See [startup](#first-use-cost) for the exception.

## S7 — Verify the whole trip and hand off

### Whole trip controls

Compare the [S1 build](#cold-wall) `eceafde2` with `f7201e7b`.
This includes finalization, corner and authored-entry fixes and the
bend search. Use the same pinned stack, Windows x64 Release and one
logical processor. In the [swept wall fixture](#wall-clearance-for-s6)
use the [Fast tuning](#check-the-actual-trips) and follow each order
through exact arrival with 64 rays per request. Count
accepted XZ distance, changes over one degree between successive
nonzero steps and stationary frames outside acquisition waits.
Time only simulation, with validation outside the clock. Alternate
build order and discard the first trip in each process.

| Cold Scheduled wall, 100 walkers | Start | Final | Final, zero rays |
| --- | ---: | ---: | ---: |
| First / last ready | 41 / 3,859 | 36 / 3,290 | 38 / 3,458 |
| Last arrival | 6,023 | 4,749 | 5,313 |
| Distance / turns | 20,233 / 37,388 | 16,528 / 14,799 | 19,667 / 17,424 |
| Non-wait holds | 0 | 0 | 0 |
| Thread cycles, billions | 38.77–39.54 | 32.40–32.67 | 35.32 |
| Total frame time, s | 10.80–11.11 | 9.05–9.21 | 9.84 |
| Frame p95 / p99, ms | 3.04–3.15 / 7.67–7.85 | 3.19–3.25 / 4.41–4.50 | 3.32 / 3.58 |
| Worst frame, ms | 9.69–14.03 | 11.77–33.01 | 4.87 |
| Setup / frame allocations, B | 94,252,344 / 3,544,128 | 94,250,528 / 1,124,680 | 94,252,336 / 3,543,088 |
| Cached / still leased, B | 3,375,200 / 0 | 950,400 / 0 | 3,375,200 / 0 |

Two launches per build, one for the zero-ray control. The shorter
trip wins on CPU, distance and storage. Its p95 rose slightly and
its maximum varied more than in S6. Zero rays still give a lower
p99 here. No additional route buffer or workspace limit was needed.

- A single walker arrived on frame 2,520 → 1,549 Immediate and
  2,559 → 1,574 Scheduled. Cold trip cycles fell from 407 to 317
  million and 410 to 331 million respectively. Repeating a cached
  order allocated 632 B Immediate or 1,064 B Scheduled on either build.
  Immediate p99 rose from 0.08 to 0.37 ms.
- Issuing all 100 Immediate orders together took 39.96 → 33.49
  billion cycles through arrival, with the last arrival on frame
  2,522 → 1,673 and eight → two holds. The busiest frame still
  took 4.12 s (previously 4.67 s). Use Scheduled for a bounded
  burst. Single-walker and Immediate times are single-launch observations.
- On the [64-walker gate](#gate-trips), the median of two launch
  medians (three trips each) fell from 1,000 to 935 million cycles
  Immediate and 1,021 to 939 million Scheduled with one ray. At
  64 rays the corresponding figures were 1,296 → 1,088 and
  1,253 → 1,126. All arrived. Immediate one-ray p99 still rose
  from 3.82 to 6.46 ms and the 64-ray peak from 36.62 to 45.51 ms.
  [#058 and #059](../benchmark-signal-hardening-backlog.md#active-signals)
  own the crowd and corner checks. Keep the host's pacing choices.

### First use cost

In a fresh process with tiering off, frame 35 first reached the
successful detour. Compare per-thread `JitInfo` deltas around that
frame. Before S6, 102 methods compiled in 94–95 ms of 107–109 ms.
After S6, 172 compiled in 133–140 ms of 137–145 ms. In a fresh
world on the second run that frame took 3.65–3.67 ms with no
compilation. Even on first use, time through the first ready guide
fell from 406–410 to 382–397 ms in the S6 comparison.

With default tiering, frame 35 went from about 91 to 54–55 ms.
The worst frame varied and occurred elsewhere on one run. These
are startup observations on this runtime. Exercise a representative
detour in a disposable world if the host needs a smooth first frame.
Keep warmup outside simulation and leave defaults alone.

### Reuse and recovery

Prime the same orders with `WarmCompatible`. Check the counters at
first readiness and again at arrival. Both builds had 100 cache
hits and zero builds by Scheduled frame 202. The original trip
then started three builds and ended on frame 2,603. The final trip
started one and ended on 1,797. Walker 9 waited at (47.51, 92.49)
on frame 921, requested from that foot on 922 and started the build
on 927. Walker 2 waited near (51.45, 94.47) on 1,004 and headed
directly for the goal by 1,007. [R1](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r1--account-for-every-lost-route)
owns the choice to keep or replace these guides.

On the second trip in fresh worlds, Scheduled thread cycles fell
from 24.09–24.91 to 18.89–19.15 billion. Both had two non-wait
holds. Frame p99 rose from 4.35–4.43 to 5.96–6.21 ms and frame
allocations from 187,376 to 219,504 B. Counting bytes only around
`base.CheckVoxelOccupancy` in the benchmark Navigator showed
80,256 → 151,704 B. Other frame work saved 39,320 B. Immediate
cache hits also finished sooner (2,522 → 1,673) with 138,840 →
199,344 B on a warm-only launch. Running a cold trip before priming
the cache changed the latter to 121,160 B. Keep pool history fixed
when comparing [occupancy growth](../benchmark-signal-hardening-backlog.md#trb-benchmark-060---occupancy-storage-on-cached-wall-trips).

### More orders than slots

Use a 12 × 12 rectangular Solid floor with a Jump-only wall at X 6
through Z 10, radius ¼, no Jump or transitions, four rays and 500
address credits. For order i take k = (317i + 613) mod 1,024.
Decode low to high bits in groups of 2, 3, 2 and 3. Add them to
(1, 1) and (7, 1) for start and goal in XZ. Repeat order zero for
shared keys. Hold leases through the burst, check every step and
exact cost, dispose and repeat in the same world.

Defaults admitted eight of 1,000 held requests. For the scale run
allow 1,000 tickets and cache entries, 1,001 active leases, 16 MiB
each for cached and leased data and scheduler limits
`8192,128,256,1024,64,64`. All guides had six points. Closing the
gap gave `NoPath` on both builds for four orders at zero, four and
64 rays in both modes. Check the last guide separately from travel.

| Orders | Scheduled last lease, cold / repeat | Last standalone arrival, cold / repeat |
| --- | ---: | ---: |
| 500 shared | 40 / 40 | 132 / 132 |
| 500 distinct | 359 / 63 | 504 / 166 |
| 1,000 shared | 79 / 79 | 180 / 180 |
| 1,000 distinct | 717 / 125 | 912 / 239 |

With one endpoint credit per frame, even cached leases took 2,015
frames shared or 2,000 distinct at 1,000. With 128 endpoint credits,
raising operation credits from 64 to 1,024 cut that wait to 17 or
16. Cold distinct orders stayed at 717. Measure the busiest frames
before changing either allowance. Capacity and work limits are separate.

For movement, run independent `NavSteering` sessions at 32 Hz, apply
up to ¼ unit per frame and require arrival within 1/16. No mutual
avoidance or physics in this test. All 500 and 1,000 moved on the
first Immediate frame and arrived by frame 106. Neither mode had
non-wait holds. Use the gate and swept wall above for crowd behavior.

### Cost of a small detour

Use the distinct 1,000-order burst above. Divide total submission,
simulation and polling time by successful leases. Inspect and advance
the returned guides outside timing. Two launches per build on the
same pinned processor, following a 16-order warmup. Treat times as
local observations. Each setup allocated 18,006,424 B.

| Cold Scheduled | S1 start | Before S6 | Final |
| --- | ---: | ---: | ---: |
| µs per lease | 454–459 | 606–607 | 597–612 |
| Last lease frame | 1,616 | 808 | 717 |
| Points | 38,978 | 38,978 | 6,000 |
| Burst bytes | 3,784,384 | 3,784,384 | 1,937,616 |
| Last standalone arrival | 1,925 | 1,003 | 912 |

The extra search CPU was already present before S6. In a separate
standalone replay, cold Scheduled frames through arrival used
3.87 → 4.27 → 4.02 billion cycles and 3,751,960 → 3,759,016 →
1,912,752 B (one isolated launch per build). Immediate used
3.17 → 3.70 → 3.72 billion cycles. With zero rays the final build
matched the pre-S6 points, pose hash and arrival frame.

To isolate the change, repeat the lease test at 1,000 orders only.
Run builds in commit order and reverse order, once each, in a quiet
window. Exclude overlapping launches from other projects. With four
rays, `8ceae464` took 451–462 µs per lease, `121d7755` took 471–476
and `aa93e00b` took 609–610. All three emitted the same points and
finished on frame 808. The large jump coincides with #186's adjacent
face checks. At zero rays all six versions took 369–382 µs. With
four rays `9eb487a4` varied from 605 to 664 µs, `4f66a67b` took
604–613 and `f7201e7b` took 583–586. Only the last build shortened
the guides. On this small map, zero rays are a useful CPU control
if the host can afford the extra storage and later arrival.
[#059](../benchmark-signal-hardening-backlog.md#trb-benchmark-059---repeated-work-at-open-spatial-corners)
owns the remaining cold cost.

Repeated orders took about 6–7 µs per lease and 360,000 B per burst across
all three builds. Immediate repeats allocated zero. Guide hashes
matched across modes and cache states per build. All builds agreed
on costs. The standalone pose hashes matched by order set, mode
and cache state across launches.

### Replay and handoff

[Equal-cost detours](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.Detours.cs)
keep the same side in reverse authoring order. The
[Gravitas trip](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.Detour.Tests.cs)
compares independent steering with installed steering through a
physical stop, sideways displacement and arrival. Keep action
boundaries, planar steps and Flow sampling with their existing owners.

Windows and Linux matched on all 24 gate replays (A* at 0, 1, 4,
64 and 1,024 rays plus Flow, Immediate and Scheduled, synchronized
and staggered checks). The 4,749-frame wall matched checksums,
readiness, waiting, scheduler work and acquisition counters across
both platforms and profiles. Both [coverage gates](../../../AGENTS.md#testing-workflow)
passed on each OS. Release ran 5,365 core and 274 adapter tests,
ReleaseLean 5,123 and 251. The stock Windows Release readiness
check and all five AStar100 recovery episodes passed, including
rebake, profile replacement and restore on repeat.

[Upgrade peers together](../../MIGRATION.md#replay-spatial-a-detours).
There is no new public setting, dependency or save format.
