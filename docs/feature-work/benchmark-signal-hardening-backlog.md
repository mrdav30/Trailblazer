# Benchmark Signal Hardening Backlog

Track measured performance, allocation, scaling, and benchmark reliability
including observations from active feature plans. Use the [benchmarking guide](../benchmarking.md)
for current workloads and the [issue tracker](issue-tracker.md) for confirmed
correctness defects.

## Intake rules

- Check Git history before assigning the next ID, `TRB-Benchmark-093`.
  Keep the ID and anchor through promotion and closure.
- Put investigations we intend to run in **Active Signals**. Put work
  that needs more evidence in **Experimental Signals** and say what
  would move it into the queue.
- Cite a completed benchmark, allocation guard, profile, or repeatable run.
  Record workload, revision, environment, profile, command, comparison,
  impact, priority, and next isolation step.
- Keep evidence in tracked files. Promote cross-system or multi-phase work
  into a linked feature plan.
- Close with verified evidence or a documented decision. Reopen the same ID
  when a matched run reproduces the signal or meets its stated trigger.

## Active Signals

<a id="trb-benchmark-091"></a>

### TRB-Benchmark-091 - Check many different formation posts

**First.** On the [F5 open floor](done/2027-01-01-formation-placement-controls.md#scale-and-cutoffs)
at 256 distinct goals, one spatial Flow pass used 521 ms and 6.6 MB of
frame allocation versus 25 ms and 0.79 MB with A*. Top-down passes
took 71–76 ms. Even four checks can take 21 ms on a longer approach.
Use the [F5 recipe](done/2027-01-01-formation-placement-controls.md#f5-verification)
on `40fe84e1` with F5 applied. Keep the [64-post warm control](done/2027-01-01-formation-placement-controls.md#matched-orders).
Compare cold, resident and displaced fields. Separate validation, search, route
extraction and retention. Test a proof that avoids retaining unused
guides against paced A*. Preserve station choice, budgets, stale
results and independent travel. Count the next order's cache hits too.

## Experimental Signals

<a id="trb-benchmark-092"></a>

### TRB-Benchmark-092 - Scan sparsely held formation tables

[F5 capacity trials](done/2027-01-01-formation-placement-controls.md#claims-and-vacancies)
put one warm claim and release near 3 µs with 4,096 slots versus
0.1 µs with 64. Promote if large shared tables account for meaningful
work in a crew replay. Compare a high-water mark with the bounded
scan under holes, late vacancies, replacement and full occupancy.
Include setup bytes and the cost of shrinking the occupied range.

<a id="trb-benchmark-082"></a>

### TRB-Benchmark-082 - Retain planar Flow across cohorts

[M5's planar trials](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#keep-planar-routes-independent)
cut settled states from 92 to 19 on the line, but each route still
needed extraction. Finishing the whole search first delayed the first
answer by 17 frames. Promote only if later top-down or side-view orders
repeatedly need the same valid field. Compare storage, extraction,
first movement and independent action progress against on-demand delivery
with [#090’s cheaper sweeps](done/benchmark-signal-evidence.md#first-planar-searches).

### Conditions for another experiment

Keep the original decisions and IDs. Reopen only when the corresponding
condition holds.

| Investigation | What would justify another run |
| --- | --- |
| [First Scheduled trip](done/benchmark-signal-evidence.md#first-use) | A fresh host misses its first movement budget. Profile frame two separately from later empty-cache trips and compare prewarming with a precompiled host before changing scheduler limits. |
| [Sparse region reuse](done/benchmark-signal-evidence.md#sparse-transfer-order) | A host needs one component slot per workspace. Measure whether checking for duplicate dependencies before falling back beats reserving a second slot, including the cost on ordinary requests. |
| [Baseline discovery restart](done/benchmark-signal-evidence.md#trb-benchmark-086---baseline-publication-storage) | A world edit between enumeration and capture causes a second seed pass. Count repeated seed probes before changing restart timing. |
| [Cold Flow starts #068](#trb-benchmark-068---cold-flow-crowd-starts) | A bounded way to overlap endpoint checks with search can preserve early answers, submission order and competition for the last lease. Compare the 65-ticket and 1,008-ticket crowds against host pacing. |
| [Joining nearby A* routes](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#c4--join-a-nearby-a-route) | A bounded join preserves cold failures, ties, dependencies and work charges on hits and misses. Revisit [tail storage](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#why-keep-flat-points) only if long unsimplified routes dominate retained bytes. |
| [Field repair #072](#trb-benchmark-072---large-flow-fields-after-publication) | A candidate covers [reads beyond returned rows](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#why-repair-stays-experimental), fits the new start's budget and beats fresh builds under cache pressure. |
| [Movement while awaiting a guide](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#b4--keep-safe-movement-available) | A host still measures long waits after pacing and can prove a safe stop and handoff without stale actions, false arrival or dead-end reversals. |

## Resolved Signals

<a id="closed-signals"></a>

<a id="trb-benchmark-090"></a>

### TRB-Benchmark-090 - First search costs for a planar crowd

**Resolved 2027-01-01 (high, `af701405`).** [F2's 1,000-member preflight](done/2027-01-01-formation-placement-controls.md#check-route-costs-before-assigning-a-crowd)
exposed repeated eviction on a 52 × 40 floor. [Packing rectangular
directions and sizing by map](done/benchmark-signal-evidence.md#wider-planar-orders)
cut A* and Flow from over 2.4 million sweeps each to 8,018 against
`29f16434`. All 12 movement replays matched. Accepted the extra storage
per used lane, 72 B on F2 and up to 7,616 B on larger maps.
Revisit if alternating orders beyond capacity cause repeated sweeps.

**Retained result.** [Reusing clearance and exact edge lengths](done/benchmark-signal-evidence.md#first-planar-searches)
cut submission time for 1,000 distinct Immediate orders from 8.72 to 0.61 s
for A* and 6.74 to 0.57 s for Flow against `ff47353f`.
All 32 replays matched. Scheduled searches
preserved work charges and first movement. Accepted 1,328 B per eligible
workspace on first use and [higher costs in some mixed startup runs](done/benchmark-signal-evidence.md#scheduled-controls)
for faster crowd searches.

<a id="trb-benchmark-088"></a>

### TRB-Benchmark-088 - Repeated regional scans on partially authored volumes

**Resolved 2027-01-01 (medium, `ff47353f`).** [Sharing within one publication](done/benchmark-signal-evidence.md#partially-mapped-goal-regions)
cut candidate checks from 2,470 to 265 for Scheduled A* and 3,211 to 271 for Flow.
The last of ten walkers started on frame 15 / 12 instead of 80 / 103.
A missing slot still binds every resulting guide to its original graph.
Accepted higher [peak frames](done/benchmark-signal-evidence.md#pacing-the-crowd)
and first-use storage for earlier starts. Reopen if partial maps rescan within the same
queue and publication despite sufficient credits and buffer space.

<a id="trb-benchmark-089"></a>

### TRB-Benchmark-089 - Immediate planar retries with a full reader pool

**Resolved 2027-01-01 (high, `0f493911`).** [F1 retry measurements](done/benchmark-signal-evidence.md#immediate-planar-retries)
confirmed 872 repeated searches per step at 1,000 orders. Immediate
steering now checks the live start, world and exact reservation before
rebuilding. No unchanged wait repeated a search. Fixed search and payload
limits end the order. The accepted cost was 8 B per session and
80 B per temporary payload wait. Each waiting actor saved 1,064–1,096 B
per step. [#090](#trb-benchmark-090) covers the first search.
Reopen if a released reader sits unused or repeated live edits dominate.

<a id="trb-benchmark-081"></a>

### TRB-Benchmark-081 - Repeatable full-crowd baselines

**Resolved 2027-01-01 (medium, `d1f67b1a` plus capture).** The
[whole-crowd command](../benchmarking.md#whole-crowd-replays) reproduced
38 trip cases across Release and Lean. [Evidence and replay hashes](done/benchmark-signal-evidence.md#crowd-baselines)
cover starts, arrivals, steering, edits, sparse transfer order, identical
orders and memory. Flow/500 still exceeds 2 ms under [#005](#trb-benchmark-005---guided-frames-spend-most-time-in-long-blocked-segment-tracing).
Reopen #081 if the same revision diverges or a recurring workload lacks
a reproducible control.

<a id="trb-benchmark-086"></a>

### TRB-Benchmark-086 - Reduce baseline publication storage

**Resolved 2027-01-01 (medium).** [Single-generation output](done/benchmark-signal-evidence.md#trb-benchmark-086---baseline-publication-storage)
removed 8,912,928 B per default world, keeping the 65,536-probe allowance.
Nine scenes matched probe schedules, materialized addresses and frame
allocations. Reopen if publication must combine generations in one pass
or the remaining 1 MiB index buffer dominates small worlds.

<a id="trb-benchmark-087"></a>

### TRB-Benchmark-087 - Size default slots for public acquisitions

**Resolved 2027-01-01 (high).** [Two default slots](done/benchmark-signal-evidence.md#trb-benchmark-087---default-search-capacity)
save 29,305,440 B per world. Public callers can still overlap one A*
and one Flow search across all dimensions. Keep eight snapshot checkouts,
128 readers per pool and explicit wider batches. The slower second creation
from [#085](#trb-benchmark-085) fell below 1 ms at the median in both
replacement patterns. Collections still occurred on longer runs.
Reopen if a public lane can admit multiple searches, batches become
public or a representative replacement still exceeds the host budget.

<a id="trb-benchmark-085"></a>

### TRB-Benchmark-085 - Reserve ray buffers once per concurrent search

**Resolved 2027-01-01 (high, `305b51f8`).** [Both profiles](done/benchmark-signal-evidence.md#trb-benchmark-085---shared-search-ray-buffers)
saved 21,631,392 B per default world versus `01f50a9b`. A* and Flow
take their admitted slots from opposite ends. Limits, dependency
evidence, continuations and the immediate workspace remain independent.
The 1,300-reader wave still finished on frame 30. The [second creation](done/benchmark-signal-evidence.md#search-buffer-timings)
rose from 2.80 to 9.28 ms. We accepted that cost for the memory
savings and 8.7% fewer cycles across three creations. Revisit replacement
timing in [#087](#trb-benchmark-087). Recheck exclusivity if admission
ever allows noncontiguous slots, overlapping batches in one lane or
retaining trace output across a release. See the separate
[baseline incident](issue-tracker.md#trb-issue-202---baseline-search-replay-exited-before-timing-completed).

<a id="trb-benchmark-080"></a>

### TRB-Benchmark-080 - World memory at current reader limits

**Resolved 2027-01-01 (medium, `debba18f`).** [Both profiles](done/benchmark-signal-evidence.md#world-memory)
reproduced [#010](#trb-benchmark-010---query-concurrency-sets-the-up-front-cost-of-a-navigation-context)
at 7.24 MiB per extra search and [#067](#trb-benchmark-067---spatial-flow-sampling-scratch)
at 49,067,880 B for 1,300 Flow readers. Raising both default reader limits
to 1,000 added 833,632 B. Keep the defaults and investigate
[ray buffers](#trb-benchmark-085) and [publication](#trb-benchmark-086).
Repeat the [world capture](../benchmarking.md#world-memory-and-replacement)
when sizing or ownership changes.

<a id="trb-benchmark-079"></a>

### TRB-Benchmark-079 - Registration-aware neighbor discovery

**Resolved 2027-01-01 (high).** [#044](#trb-benchmark-044---isolate-ungrouped-spatial-avoidance)
and [M6](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#where-the-frame-goes)
identified repeated ticket lookups. Reuse the registration and distance
from [GridForge's resident scan](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/benchmark-signal-hardening-backlog.md#gf-benchmark-018--registration-aware-spatial-queries).
Across [64 and 128 walkers](done/benchmark-signal-evidence.md#trb-benchmark-079---registration-aware-neighbor-discovery)
grouped trips saved 11–14% spatial and 3–4% top-down cycles with
tiering off. Accepted 2 KiB extra per pooled 128-hit buffer. Warm
allocations and trajectories matched. Reopen if duplicate registrations
make the fallback common or a shared scan can preserve per-actor order
and eligibility with less total work.

<a id="trb-benchmark-084"></a>

### TRB-Benchmark-084 - Repeated offers of short regional fields

**Resolved 2027-01-01 (high, `7163efb1`).** In the [1,000-reader comparison](done/benchmark-signal-evidence.md#trb-benchmark-084---repeated-offers-of-short-regional-fields),
remembering starts cut candidate checks from 23,607 to 1,086.
Continuing the reverse search cut expansions from 41,681 to 1,415.
First transfer stayed on frame 13 and last moved from 4,911 to 1,426.
Each builder still admits the full goal set.
Accepted the first-use storage, reverse p99 and first reissue costs
for 82% fewer forward cycles and 63% fewer in reverse. Reopen if a
cheaper way to reject the 22,572 misses preserves early answers,
per-reader budgets, lease pressure and publication checks.

<a id="trb-benchmark-083"></a>

### TRB-Benchmark-083 - Restart regional sharing after a planar edit

**Resolved 2026-12-31 (high).** Suppressing the center on frame four of
[D5's Flow trip](done/2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#planar-trips-and-live-edits)
disabled sharing for the rest of the wave. The next builder now proves
the destination again. Each deferred start must qualify on that graph.
At 64 walkers, stationary actor-frames after first movement fell from
540 to 48 top-down and 664 to 52 side-view. Reopen if another edit or
capacity retry makes followers repeat a valid scan despite ample room.
Track the [half-step reversal](issue-tracker.md#trb-issue-198---planar-reversal-after-a-live-edit)
separately.

<a id="trb-benchmark-078"></a>

### TRB-Benchmark-078 - Distant edits invalidate regional guides

**Resolved 2026-12-31 (high).** [D1](done/2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#d1--validate-named-regions-after-publication)
removed all 64 A* or two Flow rebuilds after a distant overlay for fully
tracked, named Solid regions. Reopen if the [same control](done/benchmark-signal-evidence.md#which-edits-matter)
rebuilds again, or if broader reuse can prove missing or masked candidates
within the existing budgets.

<a id="trb-benchmark-077"></a>

### TRB-Benchmark-077 - Repeated discovery of a shared goal region

**Resolved 2026-12-31 (high).** [D2 and D3](done/2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#d2--share-ordered-spatial-candidates)
cut 2,304 spatial checks to 99. The 64-reader planar Flow waves finished
on frame 9 instead of 117 or 144. Earlier delivery concentrated work.
[D4](done/2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#d4--bound-the-work-in-a-busy-frame)
kept the defaults and cut 239 checks to 99 at 240 lookups per frame.
[D5](done/2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#d5--verify-whole-crowds-and-hand-off-to-f1)
verified whole trips. Reopen on repeated scans of eligible goals in
the same frozen queue with enough room for capture and replay.

<a id="trb-benchmark-076"></a>

### TRB-Benchmark-076 - Shared A* checkout validation

**Resolved 2026-12-31 (low).** Shared checkout and guide creation skip
three dependency walks per reader on an unchanged graph. The [paired trial](done/benchmark-signal-evidence.md#trb-benchmark-076---shared-a-checkout-validation)
saved 5.1% of cycles at both sizes with tiering off. Tiered results
were mixed. The final change leaves Flow untouched. Reopen if
matched waves repeat walks within either operation on the same root.

### TRB-Benchmark-070 - Identical warm spatial Flow orders

**Resolved 2026-12-31 (low).** Shared Flow checkout now checks the
field's dependencies once when the graph stays identical. The live
capacity guard stayed in place. [Eight paired replays](done/benchmark-signal-evidence.md#trb-benchmark-070---identical-warm-spatial-flow-orders)
saved a median 3.6% of cycles at 64 readers and 3.8% at 1,000 with
unchanged transfer frames and bytes. Reopen if matched waves again
show sustained extra work during the world step.

### TRB-Benchmark-075 - Reassigning large components after a split

**Resolved 2026-12-31 (medium).** Copy shared tree paths once per
batch of replacement keys. On the [44 × 44 replay](done/benchmark-signal-evidence.md#trb-benchmark-075---reassigning-large-components-after-a-split),
the split fell from 1,164,368 to 242,144 B and removing the
representative from 2,271,320 to 326,752 B. Both still took four
frames. Reopen if frequent map changes or small work allowances
make repeated path copies dominate publication again.

### TRB-Benchmark-073 - Separate periodic checks from Flow guide sampling

**Resolved 2026-12-31 (medium).** On `327599ed`, both profiles repeated
the agent 0 failure seen during #072. All ten direct-visibility controls
also failed in Release. Guide and motion checks reused the immediate
ray meter before the benchmark read it. Both fixtures now [observe
direct checks before sampling](../benchmarking.md#complete-guided-host-frames)
and validate every actor against its assigned schedule.

On Windows x64 .NET 10, run `dotnet Trailblazer.Benchmarks.dll` with
`guided-phase-smoke` and `direct-visibility-smoke` from each profile's
output folder. Both passed all 40 lifecycle samples and ten controls.
A disposable Release replay repeated the orders with ordinary steering
and identical phases. All 64 position, velocity and cell hashes matched
in each of 22 cases (A* and Flow at 100 and 500 in three modes, plus
the ten controls). Swapping actors 0 and 1 kept totals intact and
failed preparation at frame 12. The [32-reader Flow controls](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#what-a-shared-flow-rebuild-costs)
retained their field hashes and transfer frames. Reopen if guidance
changes the observation order or ordinary replay diverges.

### TRB-Benchmark-074 - Publishing one cell on a large Solid floor

**Resolved 2026-12-31 (high).** Keeping unchanged memberships and
indexing the rebuild queue cut the [44 × 44 gate closure](done/benchmark-signal-evidence.md#trb-benchmark-074---publishing-one-cell-on-a-large-solid-floor)
from 4,954,440 to 159,888 B against `faedfbec`. Peak frame time fell
from 7.76 to 3.73 ms. All four publication frames and work counts
held. Reopen for a repeatable spike with a stable representative
and unchanged connectivity. Track genuine reassignments in #075.

### TRB-Benchmark-072 - Large Flow fields after publication

**Resolved 2026-12-31 (medium).** Against `e9ad1c26`, [four 44 × 44 edits](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#what-a-shared-flow-rebuild-costs)
used 28–31% fewer cycles with 32 Scheduled readers and unchanged
allocations. A lone walker started 19 frames earlier. With 32, start
frames held. Accepted the [short burst during tiered startup](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#tiered-startup).
Dense repair missed a dependency when a new start needed just five
rows. Keep fresh rebuilds. Revisit repair only with matching frontier
reads, bounded work for the new start and earlier movement under cache
pressure.

### TRB-Benchmark-071 - Busy crowd frames

**Resolved 2026-12-31 (high).** Earlier starts on the [M6 gate](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#where-the-frame-goes)
cost 6.5% more cycles at matched Flow capacity. [Separation](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-separation-costs)
accounted for about a third of the busy local steering calculation.
Faster exact Fixed64 products and reciprocals plus less work for level
peers cut default 64- and 128-walker trip cycles by 12–13% against
`2addd2f6`. Movement, registration checks and allocation totals held.
[#079](#trb-benchmark-079) subsequently removed repeated registration
lookups. Reopen if a further improvement preserves peer order and
registration evidence across complete trips.

### TRB-Benchmark-068 - Cold Flow crowd starts

**Resolved 2026-12-31 (high).** On the [1,000-walker replay](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-held-up-the-second-walker),
the large queue spent 125 frames checking starts against a short field.
With 65 tickets, the distant start dominated instead. Raising only the
edge allowance from 256 to 1,024 moved the second walker on 56 instead
of 170. An optional [opening wave](../site/guides/Pathing.md#sizing-a-crowd)
did it on 43 at the original limits. Keep submission priority, per-order
checks and shared defaults. Reopen if a bounded way to overlap the search
and endpoint checks preserves early delivery and competition results.

### TRB-Benchmark-069 - Late arrivals after earlier reacquisition

**Resolved 2026-12-30 (medium).** [M5C’s reversed gate](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-changed-after-the-first-start)
delayed the last of 128 walkers from 757 to 782 and added 1,408 B.
[After integration](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#recovery-and-spacing)
the last arrived on 391, median 243 versus 653. Allocations across the first
trip fell from 543,024 to 337,416 B. Eighteen individuals still took
longer. Reopen if the tail grows on the same reversed orders.
Compare moving steps for actors 31 and 97 before changing policy.

### TRB-Benchmark-067 - Spatial Flow sampling scratch

**Resolved 2026-12-30 (medium).** [M5B’s prototype](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#size-for-simultaneous-readers)
saved 6,749,376 B from 55,956,712 B at setup on `076e3d9c`. On
`b5ed8c37`, the [same 1,300-reader wave](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#sampling-and-lifetime)
went from 55,957,360 to 49,206,832 B. The last transfer stayed on
frame 30. Warmed sampling, collection frames and reacquisition allocated
0 B. Each new graph checkout costs 8 B more once.

Keep eager buffers for the smaller of the snapshot and Flow reader
limits. Guide state stays private. Reopen if independent displaced
samples interfere, warm reuse allocates, or concurrent checkout storage
dominates a measured workload.

### TRB-Benchmark-035 - Restore movement-group order preflight

**Resolved 2026-12-29 (P2).** On `d4c4ecbd` and `b9d67080`, Windows x64
.NET 10 Release, `group-capture 1 Ungrouped` stopped before sampling.
The zero-center check depended on saturation. Since
[TRB-Issue-177](issue-tracker.md#trb-issue-177---formation-centers-saturate-far-from-the-origin),
the average is independent of member order. The
[preflight](../benchmarking.md#movement-group-storage-frames) now checks
survivors 0, 2 and 3 by identity, then refreshes the first offset through
`UpdateTarget`. The center is `Fixed64.MaxValue / 3` on X (raw
`3074457345618258602`) and zero on Y and Z. Swapping the two equal-position
members or keeping the original pair's offset failed separate checks.

With the CI source pins, `group-capture 2` in Release and `group-capture 1`
in ReleaseLean each exported 42 complete records across seven cases at
100 and 500 actors. Frame hashes matched across repeats and profiles.
Each launch allocated 0 B inside its 672 timed frames. Reopen if
order, center or replay diverges, or a full launch loses samples.

**Previous resolution · 2026-12-22.** On Windows x64 .NET 10, `group-capture 1 Churn8`
on `4a383fb8` threw `TargetParameterCountException` before sampling. The
[order control](../../tests/Trailblazer.Benchmarks/Pathing/NavigationMovementGroupFrameBenchmarks.cs)
then passed null for the previous member and read the shifted results.
The current check no longer invokes `TryGetFormationMetrics` by reflection.

With that same fixture correction in both arms, Release and ReleaseLean
matched every [C6](done/2026-12-22-controller-composition-and-actor-identity-plan.md#c6--prove-the-complete-host-lifecycle)
frame hash over three 16-frame blocks per size. Churn allocations per
block fell from 38,272 to 36,608 B at 100 actors and from 185,472 to
177,408 B at 500. This workload repeatedly replaces members.

### TRB-Benchmark-066 - Moving Flow field sort arrays

**Resolved locally (P2).** [Sorting workspace ordinals](done/benchmark-signal-evidence.md#trb-benchmark-066---moving-flow-field-sort-arrays)
avoided 157 temporary array pairs in 160 independent builds. Immediate
allocation fell from 3,013,976 to 177,928 B with no extra idle storage.
Reopen if repeated, identical fields still allocate tables or representative
misses show a consistent slowdown under rotated load and execution order.

### TRB-Benchmark-065 - Repeated Solid traversal checks across A* requests

**Resolved locally 2026-12-29 (P2).** [Reusing existing portal geometry](done/benchmark-signal-evidence.md#trb-benchmark-065---repeated-solid-traversal-checks-across-a-requests)
cut acquisition cycles by 45% for A* and 38% for Flow on the
100-walker wall in either order. Each search still checks both cells
and pays the same work charges. Reopen if a representative workload
shows substantial remaining traversal cost and a bounded alternative
can preserve admission, failures and publication timing.

### TRB-Benchmark-064 - Repeated volume traces within one Flow build

**Resolved locally (P2).** [Reusing directed checks](done/benchmark-signal-evidence.md#trb-benchmark-064---repeated-volume-traces-within-one-flow-build)
removed all 12,793 repeats per generated field. Eight acquisitions took
8.5 s instead of 21.7-21.9 s with unchanged charges and Scheduled
publication frames. Reopen if collisions leave substantial repeated
work on a representative volume or a hit changes a budget boundary.

### TRB-Benchmark-063 - Generated sector replay spends minutes crossing two seams

**Resolved locally (P3).** [GridForge body traces](done/benchmark-signal-evidence.md#trb-benchmark-063---generated-sector-replay-spends-minutes-crossing-two-seams)
can reuse the candidate pass inside one rectangular grid and establish
strict contact at either endpoint. The replay used about three quarters
fewer CPU cycles with identical work counts. Reopen if a contained
sweep again walks every neighboring prism or changes sparse evidence.
See [#064](#trb-benchmark-064---repeated-volume-traces-within-one-flow-build) for Flow reuse.

### TRB-Benchmark-062 - Finalization overflow checks walk huge heaps

**Resolved locally (P2).** Spatial A* now [counts comparisons by heap level](done/benchmark-signal-evidence.md#trb-benchmark-062---finalization-overflow-checks-walk-huge-heaps)
before reserving finalization work. At most 30 levels per collection
cover every legal count. Oversized totals return no reservation without
allocating an exception. Reopen if the estimate diverges from the sort
or large counts slow validation again.

### TRB-Benchmark-061 - Scheduled Flow recovery waits behind the first crowd

**Resolved locally (P2).** [Repeated partial fields](done/benchmark-signal-evidence.md#trb-benchmark-061---scheduled-flow-recovery-waits-behind-the-first-crowd)
kept a cache hit queued. Scheduling one high-cost start ahead of the
reversed crowd cut eight builds to one and later waits from 2,906 to
153 actor-frames. Keep this [host choice](../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow)
optional. It delayed first movement and concentrated frame work.
Reopen if covered requests still wait behind repeated builds, or if
bounded reuse could avoid rebuilding prefixes without changing FIFO,
query charges or endpoint proofs.

### TRB-Benchmark-060 - Occupancy storage on cached wall trips

**Resolved locally (P2).** [GridForge's second ticket slot](done/benchmark-signal-evidence.md#trb-benchmark-060---occupancy-storage-on-cached-wall-trips)
cut frame allocations by 63,128 B on the second and third trips for
100 walkers. Scan order and arrivals matched. Reopen if scan cells
can reuse capacity without increasing sparse storage or if many actors
routinely acquire three addresses in overlapping waves.

### TRB-Benchmark-059 - Repeated work at open spatial corners

**Resolved locally (P2).** [The 45-corner ray](done/benchmark-signal-evidence.md#trb-benchmark-059---repeated-work-at-open-spatial-corners)
used 25% fewer cycles with GridForge's point-footprint shortcut and
Trailblazer's face filtering, tied target search and four-cell reuse.
Charges and routes matched. Reopen if repeated faces dominate a matched
trip or a new topology can reuse the same proof without extra storage.

### TRB-Benchmark-058 - Crowded gate after earlier guide adoption

**Resolved 2026-12-27 (P2).** [Stable recheck slots](done/benchmark-signal-evidence.md#trb-benchmark-058---crowded-gate-after-earlier-guide-adoption)
reduced Immediate frame p99 on all 12 gate comparisons. One-ray A*
dropped from 6.86 to 2.33 ms and Flow from 7.88 to 2.77 ms. Keep
phasing opt-in. Scheduled A* at 64 rays often had higher p99 and routes
can change. Reopen if periodic spikes persist with balanced slots
or a cheaper check preserves the same trips and recovery.

### TRB-Benchmark-057 - Wall guard rejects clear corner passes

**Resolved locally (P2, fixture reliability).** The [guard](../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
now sweeps the disc over the full committed step. At `cff22c47` with
runs plus folding and 64 rays, actor 0 stopped the old check at frame
1,339. Its raw XZ step from (211004594783, 406709270676) to
(211539800824, 406751518395) cleared the wall at X 49½–50½ through
Z 94½ with radius ¼. [All 100 arrived by frame 5,434](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#wall-clearance-for-s6).
Reopen if tangency fails or an interior crossing passes.

### TRB-Benchmark-056 - Scheduled A* yields when the ray limit runs out

**Resolved locally (P1).** Spatial A* continues through uncharged stage
changes, skips empty action scans and leaves an untouched suffix in place.
The [one-ray gate replay](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#finalization-integration)
eliminated 75 spare-credit pauses. The last walker started on frame 34
instead of 61 and arrived by 185 instead of 217. Reopen if a switch to
copying or sorting ends a frame with usable credits, or if an untouched
suffix again costs node credits before payload creation.

### TRB-Benchmark-048 - Reuse top-down clearance work across a dodge

**Resolved locally (P2).** The [64-actor gate replay](done/benchmark-signal-evidence.md#trb-benchmark-048---reuse-top-down-clearance-work-across-a-dodge)
skipped 97 of 128 return sweeps and used 2.68% fewer frame cycles with
all local forces enabled. Reuse requires a fully cleared rectangle and
an exact candidate charge. Keep tracing incomplete corners to protect
against [the gatepost trap](issue-tracker.md#trb-issue-178---a-top-down-dodge-strands-the-actor-beside-a-gatepost).
Reopen if those corners dominate a representative crowd or GridForge
changes how it selects or charges planar candidates.

### TRB-Benchmark-055 - Isolate and reduce selected-edge replay costs

**Resolved locally (P2).** Reconstruct native crossings from the selected
cells when the whole crossing fits. [Replay on the wall detour](done/benchmark-signal-evidence.md#trb-benchmark-055---isolate-and-reduce-selected-edge-replay-costs)
fell from 164.5 to 44.3 million thread cycles. The last guide was still
ready on frame 3,773. Reopen if resumable replay dominates a representative
route or the shared portal calculation consistently slows full searches.

### TRB-Benchmark-054 - Measure unsuccessful A* simplification rays

**Resolved locally (P2).** All 100 [wall detours](done/benchmark-signal-evidence.md#trb-benchmark-054---measure-unsuccessful-a-simplification-rays)
exhausted the covered-address budget. Reuse the map ordinal within each
trace. Keep checking nearer candidates because a blocked ray can be
followed by a successful shortcut. Reopen if a cheaper proof can rule out
multiple candidates while preserving their work charges and dependencies.

### TRB-Benchmark-053 - Isolate Scheduled A* node work in a cold crowd

**Resolved locally (P2).** The [phase counts and node sweep](done/benchmark-signal-evidence.md#trb-benchmark-053---isolate-scheduled-a-node-work-in-a-cold-crowd)
account for all 208,374 credits beyond search expansions. At 320 nodes,
edges limited most frames. Keep existing charges and defaults. Reopen
if guide construction dominates a representative workload or its credits
no longer reconcile. [#054](#trb-benchmark-054---measure-unsuccessful-a-simplification-rays)
isolated the cost of testing shortcuts.

### TRB-Benchmark-051 - Scheduled A* leaves 18 cold requests pending

**Resolved locally (P2).** The [edge allowance sweep](done/benchmark-signal-evidence.md#trb-benchmark-051---scheduled-a-leaves-18-cold-requests-pending)
explains the backlog. At 256 edges per frame, 82 of 100 walkers were
ready at the cap. At 1,024 all were ready by frame 3,773 and node work
limited further gains. Recovery records now show each allowance's use.
Keep conservative defaults and fail unfinished runs. Reopen if the same
burst stalls with the required credits available.

### TRB-Benchmark-052 - Reuse guide clearance during movement

**Resolved locally (P2).** [Gate counts, controls and timing](done/benchmark-signal-evidence.md#trb-benchmark-052---reuse-guide-clearance-during-movement).
Reuse current floor visibility for short spatial Solid steps. Immediate
A* needed 89 fresh visibility queries instead of 10,592, with identical
charges and no added storage. Whole-trip gains with default forces
were inconclusive. Keep body sweeps and Flow passage checks. Reopen if
repeated full sweeps dominate [route recovery](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r5--verify-the-whole-journey-and-cost).
The simplified gate hold is tracked in [#183](issue-tracker.md#trb-issue-183---a-walker-keeps-aiming-through-a-gatepost-after-a-simplification).

### TRB-Benchmark-049 - Repeated spatial direct checks

**Resolved locally (P2).** [Matched runs and limits](done/benchmark-signal-evidence.md#trb-benchmark-049---repeated-spatial-direct-checks).
Reuse an exact, current Solid goal check and charge the same work before
testing a formation offset. At 64 walkers the original 67-frame trip used
49% fewer cycles. Rechecking every frame after a veto used 96% fewer
warm cycles. Moving walkers in distinct lanes saw no clear change.
Reopen if misses or evictions dominate a representative crowd frame.
Actual step clearance remains with [#052](#trb-benchmark-052---reuse-guide-clearance-during-movement).

### TRB-Benchmark-047 - Reuse spatial step clearance

**Resolved locally (P1).** [Step counts, replay and cost](done/benchmark-signal-evidence.md#trb-benchmark-047---spatial-step-clearance).
Share published cell lookups across direct rays and short Solid steps.
Keep a fresh sweep and Flow passage check. The table saves 8 KiB per
world and all 393,216 gate samples matched. On overlapping grids the
initial dodge alone needs 166 probes, so the one-frame hold at 128
remains. Reopen if repeated continuations or the initial dodge dominate
a representative crowd frame. Track repeated direct checks under #049.

### TRB-Benchmark-050 - Spatial crowd reacquisition

**Promoted 2026-12-25 (P2).** The [original fix](done/issue-evidence.md#crowd-recovery-and-cost)
raised later Immediate A* acquisitions from 35 to 50 and trip cycles
by 3.22%. [R1](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r1--account-for-every-lost-route)
separated lost shortcuts from displaced cursors. [The final replay](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#compare-the-whole-journey-with-r1)
reduced waits and eliminated stuck retries across the 96 crowds.
Keep the active guide when recovery succeeds. Rebuild on demand after
invalidation. [#072](#trb-benchmark-072---large-flow-fields-after-publication)
records the large-field results. Reopen #050 if repeated reacquisition returns on
a still-valid route.

### TRB-Benchmark-046 - Separate spatial crowd density from steering cost

The [G4 comparison](done/2026-12-22-movement-groups-and-local-steering-plan.md#g4-replay-and-cost)
against `5e60f9b3` found 34% more peer contributions and 5.33% more
cycles. Holding movement fixed removed the signal. The
[G5 repeat](done/2026-12-22-movement-groups-and-local-steering-plan.md#g5-replay-and-cost)
held scans, residents and eligible peers identical and isolated a new
cost even with all forces disabled. Follow #047 for clearance. Reopen
#046 if local force cost increases at matched density and proof counts.

### TRB-Benchmark-045 - Isolate top-down formation cost

At `98c111c4`, all 896 samples recomputed formation targets after the
actor chose its goal. [The quiet replay](done/2026-12-22-movement-groups-and-local-steering-plan.md#g3-follow-up-on-a-quiet-machine)
isolated the cost to preparation. Current members with frozen offsets
now publish their pose and frame without resolving the group again.
This saved 17.14% of controller cycles and 16.54% for standalone actors.
Reopen if a steady chosen goal resumes scanning peers, or if formation
refresh regresses in the G4 gate with local forces disabled.

### TRB-Benchmark-044 - Isolate ungrouped spatial avoidance

The [quiet replay](done/2026-12-22-movement-groups-and-local-steering-plan.md#g3-follow-up-on-a-quiet-machine)
reproduced the increase at `98c111c4`. Exact ticket validation
accounts for about 3% of the 64-actor frame. Deferring it to the winner
gave no reliable saving. Keep the single pass. Reopen if GridForge can
supply exact registration identities with resident results. Compare
complete frames and stale-ticket fallback against the same crowd.

### TRB-Benchmark-043 - Keep movement group capture on the same replay phase

At `67ad3667`, `group-capture 1 Small8` on Windows x64 Release failed its
first replay. Each block advanced 20 frames while absolute rechecks repeated
every 16. Shifting each phase with the block start alone restored the hashes
at 100 and 500 actors. The [capture](../../tests/Trailblazer.Benchmarks/Pathing/NavigationMovementGroupFrameBenchmarks.cs)
now also prepares everyone before any commit. Reopen on a divergent frame
in `group-capture 1`. Compare like schedules and commit order first.
[Workloads and allocation evidence](done/2026-12-22-movement-groups-and-local-steering-plan.md#g3-replay-and-cost)

### TRB-Benchmark-042 - Isolate spatial group cost after the actor split

G2's 0.9-1.5% increase for 64 spatial Navigators with default group forces
did not repeat outside identical-binary variation. Local steering was
slightly slower in isolation. The [G3 comparison](done/2026-12-22-movement-groups-and-local-steering-plan.md#g3-replay-and-cost)
found redundant scans at zero weights and repeated velocity normalization
at default weights. Both are addressed. Reopen if the default group's
complete frame regresses beyond paired controls in the G4 replay.

<a id="trb-benchmark-041"></a>
### TRB-Benchmark-041 - Verify a second formation leg

**Resolved locally 2026-12-24.** Checking the actual offset initially
doubled clear-route work. With cheaper portal checks in Trailblazer
and GridForge, the [paired runs](done/benchmark-signal-evidence.md#trb-benchmark-041---verify-a-second-formation-leg)
beat the original single-ray baseline by 11–13% on clear checks and
37–38% at the gate. Advance the GridForge pin after its commit.
Reopen if either check regresses or allocates on a warm repeat.

### TRB-Benchmark-040 - Isolate repeated diagonal steering limits

**Resolved locally 2026-12-23.** Keep separate limits for horizontal
speed and acceleration. With tiering off, inlining the square accumulation
in FixedMathSharp saved 3.6% of walking cycles and 3.7% in capped flight
at 64 actors. Default-tiering results were mixed.
Proposals, commits and retries matched with 0 B per warm frame. Advance
the FixedMathSharp pin after the upstream commit. Reopen if the
[matched runs](done/benchmark-signal-evidence.md#trb-benchmark-040---isolate-repeated-diagonal-steering-limits)
lose the savings or show a repeatable slowdown on other headings.

### TRB-Benchmark-039 - Measure unrotated approaches with strafing disabled

**Resolved 2026-12-23.** At identity, ignore locked axes directly on the
two waypoint vectors. At 64 actors this saved 36.7% of walking cycles
and 32.5% of swimming cycles. Complete guided frames saved 8.4% through
Navigator and 9.8% directly, with 0 B warm. Reopen if the
[matched controls](done/benchmark-signal-evidence.md#trb-benchmark-039---measure-unrotated-approaches-with-strafing-disabled)
show a repeatable ordinary or rotated slowdown.

### TRB-Benchmark-038 - Isolate top-down guided step cost

**Resolved locally 2026-12-23.** Strict capsule tests dominated live
clearance. GridForge `GF-Benchmark-017` reduced a straight 64-actor frame
from 6.24 to 0.57 ms with the same targets, accepted centers and 0 B warm.
Direct steering and bends saw similar gains. Advance the GridForge pin
after the upstream commit. Reopen if the [matched runs](done/benchmark-signal-evidence.md#trb-benchmark-038---isolate-top-down-guided-step-cost)
lose that benefit or show a repeatable manual slowdown.

### TRB-Benchmark-032 - Isolate a paused spatial turn on one actor

**Resolved 2026-12-23.** The Phase 5C slowdown did not repeat. Manual
input cleared two large steering values on every frame, even when empty.
Skipping those writes saved 34.94% of input cycles at one actor. The
median full-frame change stayed within duplicate variation. At 64
actors paused frames saved 3.37% and tracking frames 2.46%, with 0 B
allocated after warmup. Keep cancellation, callbacks and frame checks.

The [matched runs](done/benchmark-signal-evidence.md#trb-benchmark-032---isolate-a-paused-spatial-turn-on-one-actor)
also found an older idle difference without a map. Reopen if paused
frames regress beyond duplicate variation at both sizes or a host
finds the residual idle cost material.

### TRB-Benchmark-037 - Isolate motorless spatial frame cost

**Resolved 2026-12-23.** A spatial Navigator with no motor was preparing
a displacement suggestion even when its distance budget guaranteed zero.
Skipping that calculation saved 5.31% of complete frame cycles for 64
actors accepting intermittent pushes and 6.25% at rest. Warm frames
allocated 0 B. Keep guidance sampling, callbacks on zero travel, checked
addition and frame validation.

The pushed case still costs 2.90% more cycles than `4a383fb8`, which
skipped the virtual displacement call when no selector was installed.
Reopen if the [matched comparison](done/benchmark-signal-evidence.md#trb-benchmark-037---isolate-motorless-spatial-frame-cost)
shows a repeatable increase beyond duplicate variation or a host measures
a material cost with a nonzero budget.

### TRB-Benchmark-033 - Isolate repeated spatial collision vetoes

**Resolved 2026-12-23.** Recomputing the travel threshold and comparing
lengths dominated the cost of retrying a cheap veto. Both dimensions now
reuse the threshold until radius or frame rate changes. One component can
prove admission. Smaller components still get an exact length check.

At 64 spatial actors a persistent veto fell from 333 to 299 ns per actor
(−8.42% paired cycles). Denying once per push saved 2.61%. Warm frames
allocated 0 B. The accepted x64 cost is 8 bytes per turning module.
Reopen if the [matched comparison](done/benchmark-signal-evidence.md#trb-benchmark-033---isolate-repeated-spatial-collision-vetoes)
shows a repeatable slowdown beyond identical-build variation or retained
memory exceeds a host budget. Always recheck permission on eligible frames.

### TRB-Benchmark-036 - Isolate spatial frame cost at 64 actors

**Resolved 2026-12-23.** At 64 actors, idle preparation and acceptance
varied within the identical-build controls. Supplying the approach point
added 1.50% in median cycles on `434aea1b`, mostly during motor preparation.
The complete bounded step still used 3.94% fewer cycles than C1 without
the point. Keep the short-leg protection. Warm frames allocated 0 B.

For direct-only Flow, periodic visibility checks dominated the cost.
[Stable phases](../site/guides/NavSteering.md#periodic-line-of-sight-rechecks)
spread 64 simultaneous rechecks over 16 frames. Keep the stuck check.
Reopen if [matched measurements](done/benchmark-signal-evidence.md#trb-benchmark-036---isolate-spatial-frame-cost-at-64-actors)
show an idle regression beyond control variation, or if waypoint checks
or staggered rays exceed a host's frame budget.

### TRB-Benchmark-034 - Isolate spatial alignment cost

**Resolved 2026-12-22.** Both the 5° selector and the controller were
measuring the angle between identical headings. At 64 spatial walkers
the selector added 4.1% in median thread cycles before the change and
1.0% after. Skipping identical nonzero headings and normalizing other
inputs in place reduced full-frame cycles by 7.5% with the selector
and 3.9% without it. Warm frames allocated 0 B.

Reopen if the [same comparison](done/benchmark-signal-evidence.md#trb-benchmark-034---isolate-spatial-alignment-cost)
again separates the 5° check from the pass-through or a representative
turning workload shows a repeatable slowdown.

### TRB-Benchmark-031 - Remove first-use allocation on a blocked mantle

**Resolved 2026-12-20.** On Windows x64, .NET 10 ReleaseLean, the first
spatial mantle renewal allocated 88 B in `TryTraversal`. It broke the
[zero-allocation guard](../../tests/Trailblazer.Tests/Navigation/Motor/Core/GripCommit.Tests.cs#L267)
during planar turning work. Run the method alone in a fresh process to
reproduce on `0cda03ee`. A full class run can initialize the comparer earlier.

```powershell
$env:UseLocalLsfStack = 'true'
dotnet test tests/Trailblazer.Tests/Trailblazer.Tests.csproj -c ReleaseLean --filter FullyQualifiedName~RenewingBlockedClearanceUsesOneSamplePerStepWithoutAllocations
```

Eight blocked frames measured 0, 88, then six zeros. Calling
`Nullable.Equals<Vector3d>` first moved all 88 B into that call.
[Compare the actual vectors](../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Climb.cs#L60)
after checking that the host still has a pinned target. A cleared target
must still reject a sample at the origin. All eight frames then allocated 0 B.
The unchanged guard passed in three fresh processes per profile.
Reopen if the first renewal allocates again.

### TRB-Benchmark-029 - Isolate top-down occupancy crossings

**Resolved 2026-12-19.** The original +1% varied by CPU and workload.
For 64 actors moving the same distance on develop, crossing a boundary
added 421 ns per actor without a listener. Ticket handoff accounted for
about 383 ns in the instrumented run. A cell-entry counter added about
16 ns on full crossings. Warmed frames allocated 0 B.

Keep the shared handoff. Extracting its failure warning slowed isolated
solo crossings by 4.93%. Reopen if ticket transfer exceeds a host's
frame budget or a candidate improves both solo and crowd crossings
in [matched runs](done/benchmark-signal-evidence.md#trb-benchmark-029---isolate-top-down-occupancy-crossings).

### TRB-Benchmark-027 - Isolate movement notification cost

**Resolved 2026-12-19.** Across 64 side-view jumpers, counters added
17.4 ns per actor per frame over untouched motors. After unsubscribing,
15.6 ns remained. The motor still checks for transitions every frame.
Motion and callback order matched expectations at 0 B after warmup.

Keep lazy event creation. Reopen if a host frequently removes all
listeners or a cheaper collection path improves the [matched runs](done/benchmark-signal-evidence.md#trb-benchmark-027---isolate-movement-notification-cost)
without slowing untouched motors or changing callback delivery.

### TRB-Benchmark-025 - Isolate default swim frame time

**Resolved 2026-12-19.** The Phase 9 spatial slowdown appeared after flight
and reversed in isolation. Fast rate selection alone did not explain
it. Equal speed limits saved 4.7% with identical rightward travel.
Two shortcuts for unequal limits saved about 5% on default swimming
but slowed tuned swimming 1.9–3.9% in isolation. Keep the existing motor.

Reopen if a [matched comparison](done/benchmark-signal-evidence.md#trb-benchmark-025---isolate-default-swim-frame-time)
shows a consistent rate cost across run orders and profiles, or a
shortcut preserves tuned and partial-input performance.

### TRB-Benchmark-024 - Check swim cost at a quarter turn

**Resolved 2026-12-19.** The historical 90° slowdown repeated in 11 of
12 pairs. Speed selection accounted for part of it. A specialized yaw
inverse cut quarter-turn time 12.7% and alternating turns 12.9%, but a
three-axis rotation slowed swimming 4.7% and walking 2.8%. Motion matched
at 0 B. Keep the existing runtime and the new precision tests.

Reopen when a candidate can avoid the general inverse without adding cost
to the [matched three-axis controls](done/benchmark-signal-evidence.md#trb-benchmark-024---check-swim-cost-at-a-quarter-turn).

### TRB-Benchmark-021 - Isolate tuned side-view Jump time

**Resolved 2026-12-19.** Gradual Move was still calculating travel at
rest. Skipping that work and zero horizontal jump contributions reduced
tuned Jump from 959 to 882 ns for one actor and 294.5 to 226.7 ns per actor
for 64 (7.9% and 22.8% paired). The 26/16 peak, landing and 0 B held.
A nonbinding cap gave similar results. The smaller historical Phase 2
difference appeared across profiles and remains unattributed.

Reopen if the [matched comparison](done/benchmark-signal-evidence.md#trb-benchmark-021---isolate-tuned-side-view-jump-time)
shows a repeatable airborne slowdown on both CPUs with identical Move
tuning. Compare capped and uncapped steps before changing gravity math.

### TRB-Benchmark-030 - Isolate top-down swim time for 64 actors

**Resolved 2026-12-19.** Inlining planar contact construction and skipping
recovery at full breath reduced steady swimming from 374 to 361 ns and
swim/coast switching from 349 to 341 ns per actor per frame at 64 actors.
Motion matched and warmed frames allocated 0 B. The original case never
dispatched callbacks. A separate comparison still put switching 2.0%
above Phase 8 by paired median.

Reopen if the [matched surface loop](done/benchmark-signal-evidence.md#trb-benchmark-030---isolate-top-down-swim-time-for-64-actors)
again shows the original ~4% switching penalty on both CPUs. Compare
freshly constructed and prebuilt conditions before changing history or
dispatch.

### TRB-Benchmark-028 - Blocked side-view mantle cost

**Resolved 2026-12-18.** Before skipping zero-velocity projections, the
[Phase 12 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-12-timing)
against `cc1403d7` showed 1.2–2.3% higher blocked side-view medians without
a validator. The final isolated run took 1,213 / 1,207 ns on CPUs 2 / 3
against 1,214 / 1,219 ns at baseline. Opting in cost 1,225 / 1,225 ns.
The earlier increase did not persist. Timings overlap and warmed steps
allocated 0 B.

The [Phase 14](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-14-timing)
blocked retry rose 3.1% against Phase 8 while moving cycles fell 1.1%. The preceding retry split by CPU. Repeat against the original
Phase 12 baseline with local siblings in WSL .NET 10 Release using
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 131072 Side`
and CPU 3. Reopen if both CPUs consistently show an increase without
validation. Compare stationary retries with moving steps and isolate
host callback cost before changing the admission checks.

### TRB-Benchmark-026 - Guided contact publication

**Resolved 2026-12-18.** The [Phase 10 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-10-timing)
against `e61ab2c9` showed 10.0% and 3.3% higher side-view A* frame times
on CPUs 2 and 3. With guides alone, medians fell from 5,149 / 5,203 to
4,772 / 5,115 ns for A* and from 5,194 / 5,164 to 4,921 / 5,108 ns for
Flow. Ranges overlapped. Arrival, cell and 0 B movement checks held.

Repeat the linked WSL .NET 10 Release comparison with local siblings.
Use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 65536 AStar FlowField`
and repeat on CPU 3. Alternate six pairs per CPU, warming 64 then timing
2,048 six-step legs per algorithm. Exclude acquisition. Reopen if both
CPUs reproduce a slowdown with guides alone. Separate the blocked step
from ordinary advancement before changing contact publication.

### TRB-Benchmark-023 - Spatial platform departure cost

**Resolved 2026-12-17.** Early [Phase 4 runs](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-4-verification)
against `1573432` took 2–10% longer to jump from a translating carrier
and return to the deck. The motor now reuses the transformed anchor and
skips contact refresh during detached drift. The final comparison restored
33 missing steps per cycle at 0 B, with departure medians within 0.7% of
baseline and continuous riding 2.6–3.1% faster. Repeat the linked workload
if the transfer path changes. Reopen if a slowdown repeats on both CPUs
and measure attached and airborne steps separately.

### TRB-Benchmark-022 - Spatial tap timing

**Resolved 2026-12-17.** The [Phase 3 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-3-verification)
against `35deb45` showed a 5.53% tap slowdown on CPU 3 and a 0.26% gain
on CPU 2. Running taps alone for four times as many frames gave +0.50%
and −1.38% on CPUs 2 and 3. Paired median changes were −0.89% and −0.63%.
The 17/16 peak and 0 B held. No consistent cost emerged.

To repeat, time one spatial motor from simulation through late simulation
in a .NET 10 Release driver on WSL with local sources. Use 32 Hz, gravity 8,
base and extra height 1, one press every 64 frames and a flat floor at zero.
Accept all travel down to the floor. Warm up for 64 cycles, then run
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 8192 tap`
and repeat on CPU 3. Alternate revision order for 12 pairs per CPU.
Reopen if taps alone slow on both CPUs across repeated runs. Separate
airborne and grounded frames before changing the motor.

### TRB-Benchmark-017 - Settings-only Jump cost

**Resolved 2026-12-17.** Matching the jump arc and separating airborne
steps from idle showed no repeatable ownership penalty. Reusing accepted
vertical speed without vertical carry saved about 3–4% per motor in the
64-actor runs with a single batch timer. Single-actor timing was mixed.
All runs stayed at 0 B after warmup.
Reopen if the [matched comparison](done/benchmark-signal-evidence.md#trb-benchmark-017---settings-only-jump-cost)
shows a settings-specific slowdown on both CPUs.

### TRB-Benchmark-020 - Profile the two forward scans in cold Flow

**Resolved 2026-12-17.** Deriving the native forward edge from the reverse
direction cut median cold integration time by **19% on a corridor** and
**22% on a filtered map**. Allocations and budget charges held steady.
Reopen if the [paired workloads](done/benchmark-signal-evidence.md#trb-benchmark-020---profile-the-two-forward-scans-in-cold-flow)
regress or a profile shows that merging connections and seams dominates
a representative map.

### TRB-Benchmark-019 - Cold Flow preflight rejects the evaluated edge count

**Resolved 2026-12-17.** The preflight missed the forward traversal scan
added for medium-aware Flow. Counting both scans restored all four cold
benchmarks without changing search or budgets. Reopen if a corridor misses
the [expected counts](done/benchmark-signal-evidence.md#trb-benchmark-019---cold-flow-preflight-rejects-the-evaluated-edge-count)
or stops before timing.

### TRB-Benchmark-015 - Separate guided ladder acquisition and action allocations

**Resolved 2026-12-17.** Reusing query state cut the guided climb pair
from **12,160 B to 4,048 B**. Both requests own independent guides. Holding,
moving and completing the action allocated 0 B. Reopen if the two-point guide
exceeds 2 KiB per acquisition, action steps allocate or lane reuse disturbs
a live guide. [Stage breakdown and controls](done/benchmark-signal-evidence.md#trb-benchmark-015---separate-guided-ladder-acquisition-and-action-allocations).

### TRB-Benchmark-016 - Isolate allocation on planar cell crossings

**Resolved 2026-12-17 in coordinated sources.** SwiftCollections reuses
inactive pool storage. Emptying a cell now allocates **0 B** after warmup,
down from **32 B per crossing** in top-down and side-view flight and swimming.
Shared cells stayed at 0 B. Reopen if returns allocate at stable depth or
occupancy tickets or notifications change.
[Measurements and regression checks](done/benchmark-signal-evidence.md#trb-benchmark-016---isolate-allocation-on-planar-cell-crossings).

### TRB-Benchmark-018 - Spatial liquid entry allocated a module iterator

**Resolved 2026-12-17.** On `f566141`, Windows .NET 10 packages in both
profiles measured 163,840 B per 4,096 dry/wet pairs and per 4,096 isolated
`ClearAllTransientState` calls. Steady wet and dry controls each measured
0 B after warmup. The shared handler now visits installed slots in order
without constructing a discovery iterator. Public enumeration remains available.
The warmed guard measured 10,240 B for 256 entries before the fix and
0 B after it. The final guard includes the late step in both profiles.

- Run `dotnet test tests/Trailblazer.Tests -c Release --filter FullyQualifiedName~RepeatedWaterEntry`
  and repeat in ReleaseLean. Reopen if the [complete frame guard](../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/WaterLocomotion.Tests.cs)
  allocates on repeated crossings or a reset touches disabled modules.

### TRB-Benchmark-014 - Side-view Slide repeats support work on a walkable miss

**Resolved 2026-12-17 in coordinated sources.** Gravitas ranks walkable
and steep hits together. Steep and empty probes each use half the previous
work. Median complete steep frames fell from 165 to 95 µs for one rider and
2.50 to 1.32 ms for 16 riders, at 0 B after warmup. Reopen if Slide repeats
discovery or geometry, hides a walkable floor or publishes an incomplete hit.
[Workloads, controls and regression checks](done/benchmark-signal-evidence.md#trb-benchmark-014---side-view-slide-repeats-support-work-on-a-walkable-miss).

### TRB-Benchmark-013 - Recovery readiness smoke stops at the invalid-end check

Updated the smoke to expect `InvalidEnd`, invalid-path then stop callbacks,
and a clear arrival flag. It verifies that the original success and failure
stay latched across later treks. Reopen if the smoke fails again and record
the failed agent, acquisition status, callbacks, and latched outcome.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-013---recovery-readiness-smoke-stops-at-the-invalid-end-check).

### TRB-Benchmark-012 - Scheduled crowd bursts need first-motion measurements

Measured cold guided starts through first committed movement. In the
100-agent shared burst, larger slices brought P95 from 2,748 to 252 fixed
frames for A* and from 367 to 10 for Flow, at higher per-frame cost. Queue
capacity alone left the movement wait essentially the same. Both launches
matched replay with all 6,808 measured agents moving. Reopen if a
representative host cannot meet its first-motion and frame-time budgets
together with the existing settings. The
[64-actor side-view restart](done/2026-12-20-standalone-navsteering2d-plan.md#s3-restart-comparison)
also found endpoint work limited first movement. Raising that allowance
from one to eight cut P95 from 123 frames to 17 in both integration paths.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-012---scheduled-crowd-bursts-need-first-motion-measurements).

### TRB-Benchmark-009 - Large sparse movement groups warrant scan attribution

Measured a 500-member group with 1,500 empty prefix slots. The extra scan cost
was 1.13 ms per modeled frame. Packing the same members in the same capacity
reduced the median paired full-frame time by 1.50 ms with identical replay.
Retained SlotMap storage. Reopen storage work for a representative workload
with explicit frame, memory, admission, and churn budgets.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-009---large-sparse-movement-groups-warrant-scan-attribution)

### TRB-Benchmark-007 - Heightmap fallback allocation depends on executed codegen

Fixed the boxed enumerator in heightmap fallback. Warmed fallback hits and
misses went from 48 B per sample to zero. Matched full-frame captures preserved
replay, and neither candidate launch showed the spike seen in one empty-registry
baseline run. Reopen if a warmed fallback allocates again or a matched frame
capture reproduces a fallback-correlated allocation.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-007---heightmap-fallback-allocation-depends-on-executed-codegen)

### TRB-Benchmark-008 - Movement-group updates allocate membership records

Fixed by refreshing the existing record for each owner. All four warmed,
steady grouped cases went from 5,600 B/frame at 100 controllers and
28,000 B/frame at 500 to zero, with identical replay hashes. Reopen if a
warmed membership refresh allocates again.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-008---movement-group-updates-allocate-membership-records)

### TRB-Benchmark-011 - Two-worker contention fixtures stop before publication

Fixed the benchmark slices that paused A* in guide replay and reused Flow
workspaces in payload construction. Workers now finish their selected requests
through publication readiness under the original query budgets. Reopen if a
fixture again stops before publication. Record the worker phase, search stage,
and both slice and query allowances.
[Reproduction, traces, and verification](done/benchmark-signal-evidence.md#trb-benchmark-011---two-worker-contention-fixtures-stop-before-publication)

### TRB-Benchmark-010 - Query concurrency sets the up-front cost of a navigation context

Closed after sizing the existing setting. Attachment grows by about 7.41 MiB
per additional query slot. First A* and Flow allocations were constant across
one, two, four, and eight slots, and overlapping A*/Flow reservations completed
up to each ceiling. Use one slot when the host serializes acquisitions. Reopen
for a representative host that needs overlap and exceeds its startup or
two-world handoff memory budget.
[Measurements and reproduction](done/benchmark-signal-evidence.md#trb-benchmark-010---query-concurrency-sets-the-up-front-cost-of-a-navigation-context)

### TRB-Benchmark-005 - Guided frames spend most time in long blocked segment tracing

Closed by maintainer decision. Flow/500 reached a 4.39 ms median and 5.01 ms P95. The [2027 refresh](done/benchmark-signal-evidence.md#the-historical-2-ms-allowance) measured 3.74 / 4.42 ms on a different runtime. The original 2 ms navigation allowance remains unmet. Reopen on a representative budget miss or a matched regression.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-005---guided-frames-spend-most-time-in-long-blocked-segment-tracing)

### TRB-Benchmark-004 - Tiny cold Flow protocol has an iteration-position excursion

Corrected the measurement protocol after isolating the second-iteration excursion without changing runtime code. Repeat the matched ordered protocol if the excursion returns.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-004---tiny-cold-flow-protocol-has-an-iteration-position-excursion)

### TRB-Benchmark-003 - Remaining traversal cost needs focused isolation

Reduced measured traversal work and withdrew prefix skipping. Retained semantic, allocation and cold/warm acquisition checks. Revisit for a matched workload with evidence of remaining traversal cost.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-003---remaining-traversal-cost-needs-focused-isolation)

### TRB-Benchmark-002 - Avoidable controller allocations and A* epoch reads

Removed per-resolution occupancy allocation and avoided unnecessary A* epoch reads. Verified matched acquisition, controller allocation, and topology controls.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-002---avoidable-controller-allocations-and-a-epoch-reads)

### TRB-Benchmark-001 - Guide acquisition exceeds the provisional navigation allowance

Reduced acquisition cost and implemented deterministic fixed-frame scheduling. All 81 scheduled operations met the selected observed P99 allowance. Synchronous cold work still exceeded one frame, and conservative FIFO latency remains material.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-001---guide-acquisition-exceeds-the-provisional-navigation-allowance)
