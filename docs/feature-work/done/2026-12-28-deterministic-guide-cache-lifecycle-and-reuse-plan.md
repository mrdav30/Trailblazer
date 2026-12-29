# Deterministic Guide Cache Lifecycle and Reuse

**Complete.** Keep [bounded lookup](#c2--keep-lookups-bounded-under-churn)
and [the existing eviction policy](#c3--decide-what-earns-cache-space).
On a miss, [search independently](#what-defeated-the-shortcuts) and
[share identical storage](#what-the-memory-saved). [C6](#c6--verify-the-payoff-and-hand-off-to-r6)
verified the journeys and fixed teardown. Measure
[Multi-Origin acquisition](../2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md)
before [repair after publication](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication).

A worker already knows the way home through a gate. A second worker
is one unit from that route. Can it find a short way onto the route
and use the rest, even after the first worker has arrived?

```text
Worker A ────────────────┐
                         J ─── gate ─── depot
Worker B ── one unit ────┘
```

Give B its own order, cost and progress. Investigate two savings
independently. Finding a valid continuation may reduce search work.
Storing the common steps once may reduce memory even when both searches
must run. Compare both with [a single covering Flow field](../../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow).

## What we already know

- The [original prototype](https://github.com/mrdav30/Trailblazer/blob/d4d3ed0cc1f1e8f07b14e5617ef3e9fbe6c456a8/src/Trailblazer/PathFinding/PathFinding_Astar/PathPartition.cs#L59-L63)
  described joining the first search at a common node. History shows
  declarations for `CombineTrailNodeCoordinates` and `CombinePathVersion`,
  removed in `69233f95`. No use of either field was found.
- [Spatial A*](../../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadKey.cs)
  matches the full query and resolved addresses and media. Changing the
  start can miss even in the same cell. Spatial Flow can serve different
  starts within its proven coverage. Both require independent endpoint
  admission. [Planar routes](../../site/guides/Pathing.md#planar-scheduling-rules)
  share within eligible cohorts but have no idle payload after final release.
- [R2's gate](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#replay-the-remaining-losses)
  recorded 4,509 builds and 11 hits for A*, compared with 120 builds,
  981 hits and 776 followers for Flow. The matrices differ. These counts
  motivate a matched comparison. They do not predict a general hit rate.
- [R3](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#keep-release-on-shortcut)
  found legal interior returns for 106 of 111 losses involving a previous
  A* guide. Even a passive five-frame hold raised aggregate lease occupancy
  by 5.2%. Several reuse strategies delayed more crowds than they helped.
  Keep releasing on shortcut. A new request can seek reusable work without
  reserving an idle actor lease.

## C1 — Follow a route from admission to last use

**Complete on `e02fd272` after [#192](issue-evidence.md#trb-issue-192---spatial-avoidance-repeatedly-turns-away-and-snaps-back).**
Keep releasing leases on shortcuts. A returning worker can get the
same route hundreds of frames later without keeping a lease. The main
risk to that worker is how many other orders the cache has seen.

### What survives release

Use the three-cell Solid line from the
[scheduling tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
in both directions, no transitions, Immediate and
Scheduled. Vary reusable entries (0, 1, 128), keep eight active slots
and set Scheduled node and operation limits to one. Submit two orders
together. Advance only one A* cursor or sample one Flow lease again at
its first target. The second caller still starts at the original step
or target. Release both, reacquire after one quiet frame, release and
repeat after 300. A copied old handle stayed stale even after reuse of
its guide object. Disposing that copy left the new lease usable.

Read the [A*](../../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadCache.cs)
and [Flow](../../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.cs)
counters after each operation and fixed frame. Count unique payload
charges as `CachedBytes + DetachedBytes`. Leased bytes overlap these
and can also include private proofs. Reservations are ceilings. These
figures exclude tables and pooled objects. They describe logical
capacity, not the managed heap.

| Two consumers, retention enabled | A* | Flow |
| --- | ---: | ---: |
| One shared payload, also idle after last release | 880 B | 776 B |
| Peak cold reservation | 508,352 B | 360,896 B |
| Frame ends with a Scheduled source pin | 26–28 | 19–21 |
| Both unclaimed / single warm checkout, relative frames | 31 / 7 | 24 / 7 |
| Cold → warm graph lookup probes | 9 → 11 | 15 → 11 |
| Expansions / edges saved per hit | 3 / 6 | 3 / 14 |

- Immediate built once and hit once. Scheduled built once and served
  one follower. The pin and first result used two slots with one payload
  charge. Once both completed, two unclaimed results held those slots
  and 604 descriptor bytes without a pin. Transfer succeeded once.
  Disposing an untaken ticket freed its slot and 302 descriptor bytes.
- Each hit still admitted two endpoints. A* reserved the same ceiling
  before a warm lookup. Flow hit before reserving. After waves of two
  then eight simultaneous leases, the A* pool held two then eight guide
  and payload-lease objects apiece and one reservation shell. Flow reused
  eight preallocated guides and slots. Active charges drained on release.
- At zero entries, Immediate built twice. Scheduled still shared one
  detached payload within the cohort. Neither retained data after release.
  At one entry, hold forward, acquire and release reverse, then repeat
  forward. The first lease remained usable but its evicted payload could
  no longer serve the repeat. Two copies cost 1,760 / 1,552 B until release.
- Rebake without the middle cell. A* reused a 616 B `NoPath` result.
  Flow rejected the disconnected components twice with no retained
  field. Allow transitions with 4,096 credits per work category except
  zero simplification rays. Flow retained a 664 B complete field and
  the second rejection counted **neither a hit nor a build**. No negative
  issued a lease. Compare terminal status and work alongside counters.
  `Pathing.Reset()` left idle entries in the tables. Use new worlds for
  cold references.

### Repeat the same orders

Use [the gate and wall procedure](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#reproduce-current-trips)
with the [pins at C1](https://github.com/mrdav30/Trailblazer/blob/e02fd27251f324e327c258165fc9c854b5e6a8b4/.github/workflows/build-and-test.yml), .NET 10,
`UseLocalLsfStack=true` and disposable observation hosts. Use the original
gate at Z = 5, Solid radius ⅜, no transitions, 64 simplification rays
unless specified. Vary entries per algorithm (0 / 8 / 128), keeping
the gate's active capacity. Start each trace in a new world. For direct
calls dispose each success before the next request, except in a burst.
Pump both fixed phases until Scheduled completion. Wait 300 more frames
at the end. Active charges drained and idle bytes stayed put.

- **Circuit.** Run eight laps. From X = 1 and Z = 2, 4, 6, 8 request
  (16, 5) in order, then reverse each route in the same order. Allow
  128 idle steps per direction, one after each request and the balance
  after the fourth. The first outbound order recurred after 256 frames
  Immediate, 264 Scheduled A* or 337 Scheduled Flow (398 with caching off).
- **Moving.** From (1, 2) request (16, 5 + i/64), i = 1…160, one idle
  step between calls. **Mixed** inserts eight successive such orders
  after the returns each lap, using eight of the remaining idle steps.
- **Convergence.** Submit X = 1…8 within each Z = 2…9 to (16, 5), one
  idle step after each. Wait 300 more frames and repeat in the same or
  reverse order. Also try both waves as batches without interleaved
  idle steps. Submit all Scheduled tickets before pumping, then take
  all results after completion. Repeat forward and batch with zero rays.

| Sequential trace | Orders | A* builds at 0 / 8 / 128 | Flow builds at 0 / 8 / 128 | Idle bytes at 128, A* / Flow |
| --- | ---: | ---: | ---: | ---: |
| Circuit | 64 | 64 / 8 / 8 | 64 / 5 / 5 | 7,264 / 69,320 |
| Mixed | 128 | 128 / 128 / 72 | 128 / 104 / 69 | 65,376 / 1,267,912 |
| Moving | 160 | 160 / 160 / 160 | 160 / 160 / 160 | 119,808 / 2,397,184 |
| Convergence | 128 | 128 / 128 / 64 | 128 / 2 / 2 | 54,808 / 19,256 |
| Reverse repeat | 128 | 128 / 120 / 64 | 128 / 2 / 2 | 54,808 / 19,256 |

These build counts matched both modes. With caching enabled, sequential
convergence extended Flow coverage on order 57. In the two Scheduled
batches at 128 entries, A* took 35 then
8 frames, Flow 49 then 6. Flow counted two builds, **one** hit and 125
followers. The same batches at zero entries still served 124 followers.

The first A* start recurred after 364 Immediate or 430 Scheduled frames
and 63 other keys. At eight entries only the last eight survived until
the next wave. Forward order evicted all eight before use. Reverse order
hit all eight. On the circuit, seven keys intervened between exact A*
orders. Adding eight moving orders made that 15.

At 128 entries, run two laps and insert **120** distinct moving targets
between them within the first lap's return pause. All eight A* repeats
hit. At **121**, the first miss evicted the next needed route. All
eight missed. Flow has five recurring keys. At 123 targets they all
survived. At 124 all five rebuilt, with three outbound hits still possible.
These traces distinguish admission and eviction from lookup cost.

### What reuse saved

For timing, remove circuit pauses. Warm two laps, then time eight
laps including admission, Scheduled pumping, first step or sample,
and disposal. Exclude world setup and movement. Windows x64 Release,
one logical CPU, tiering and concurrent GC off. Rotate and reverse
capacity order for eight passes, discard two, repeat in a second process.
Ranges span the two medians for 64 calls. The eight-entry case also hit
every time.

| Mode | Disabled → 128 entries, million thread cycles | Allocated bytes | Expansions avoided |
| --- | ---: | ---: | ---: |
| Immediate A* | 174–175 → 1.24–1.27 | 83,712 → 0 | 2,272 |
| Scheduled A* | 175.8–176.2 → 1.82–1.86 | 106,752 → 23,040 | 2,272 |
| Immediate Flow | 665–669 → 1.57–1.69 | 1,003,264 → 0 | 12,288 |
| Scheduled Flow | 675–676 → 2.26–2.31 | 1,026,304 → 23,040 | 12,288 |

Now run the actual 64 Navigators with default weights and rechecks.
On the original gate at 64 rays, Immediate and Scheduled A* started
57 and 62 builds with **zero** hits at every size. Immediate Flow went
from 112 builds disabled to two builds and 110 hits at either enabled
size. Last arrival stayed at 179. Scheduled Flow went from 11 builds,
115 followers and 4,896 waiting actor-frames to two builds, 29 hits,
85 followers and 1,926 waiting actor-frames. Last arrival fell from
276 to 221. Changing timing can change later requests.

For the 100-walker Scheduled wall, prime in actor order via Immediate,
dispose each lease, then issue all Navigator orders in the same order.
Use the [recovery fixture](../../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
with 100 active slots and its byte limits scaled by entry count. Allow
intentional misses during priming checks. Count after priming through
last arrival on the first trip.

| Entries | Hits / builds | Last ready / arrival | Waiting actor-frames | Peak live leases | Peak cached / detached B |
| --- | ---: | ---: | ---: | ---: | ---: |
| 0 | 0 / 100 | 3,290 / 4,753 | 166,372 | 35 | 0 / 332,640 |
| 8 | 0 / 100 | 3,290 / 4,753 | 166,372 | 35 | 76,032 / 256,608 |
| 128 | 100 / 0 | 202 / 1,801 | 10,200 | 100 | 950,400 / 0 |

Between priming and checkout, 99 other keys intervened for each walker.
All walkers arrived. Every arm admitted 200 endpoint candidates and
reserved up to 1,129,392 B in one
slot. At 128 entries graph lookups fell from 447,235 to 2,448. Hits
avoided 727,024 expansions, 3,067,262 edge evaluations and 400 rays.
Frame allocations fell from 1,108,376 to 200,576 B.

### What could actually be shared

Compare public A* step sequences backwards on one unchanged Solid floor
with the same goal and profile. Verify the matching positions against
the stored address, medium and transition ordinal, including half-cell
points. Matching geometry cannot establish the price of a graph edge.
For each later origin, take
the longest match among earlier routes still cached at submission.

| First pass | Pairs sharing a final segment | Median / longest common segments across pairs | Later orders with a donor at 8 / 128 entries |
| --- | ---: | ---: | ---: |
| Gate, zero rays | 2,016 / 2,016 | 14 / 36 | 63 / 63 |
| Gate, 64 rays | 1,012 / 2,016 | 1 / 1 | 52 / 54 |
| Wall, 64 rays | 4,950 / 4,950 | 4 / 4 | 99 / 99 |

At 128 entries the summed gate matches covered 1,572 of 1,728 segments
without simplification, only 54 of 120 with it. No completed peer was
available at submission in a cold Scheduled burst. At zero entries
released serial donors were gone too. On the wall all routes ended at
XZ (49, 95) → (49½, 95) → (50, 95) → (53, 95) → (98, 50).
Sharing five 56 B points across 99 repeats could avoid 27,720 B before
overhead.

**The larger wall opportunity is identical dependency evidence.** Compare
[stamps](../../../src/Trailblazer/Pathing/Graph/Dependencies/GraphDependencyStamp.cs)
by policy, required graph version, transition flag and version, and
ordered component and page values. All 100 had identical stamps with
one component and 154 pages, but 100 distinct page arrays. Each stamp
accounted for 8,776 of 9,504 B. Sharing 99 duplicates has an upper bound
of **868,824 B** before ownership and lookup costs. On the simplified
gate 64 stamps had two distinct values (19,416 B total, 584 B distinct).

The moving target left 128 Flow entries but only two distinct sets of
237 nodes, lookup ordinals and frontier cost, with no actions. All
stamps matched. The exact destinations still differ. Test immutable
storage independently of key equivalence. None of these upper bounds
is a measured heap saving or permission to skip validation.

### After publication

Use [overlay transactions](../../site/guides/MapPublication.md#overlay-transaction)
on two 12 × 12 unit floors at XZ (0, 0) and (100, 100). On the first omit
X = 6 except Z = 5 and 11. Walk from (2, 5) to (10, 5), radius ¼,
height one, zero step, no transitions or simplification. Use budget
`(65536,4096,4096,65536,4096,0,0,0,256,500,0)`. Request twice, suppress
the distant map's (6, 0, 5), request once, suppress the near gate,
wait 300 frames, request three times, revert the gate and request three
times. Dispose before each new order. Use fresh worlds with the same
publication sequence as references.

- The distant edit hit. Closing left the idle stale payload unchanged
  for 300 frames without a build. Skipping all demand until reopening
  did not revive it. At one and 128 entries A* and Scheduled Flow
  rebuilt on first demand. Immediate Flow first returned `Stale` at
  each change, then rebuilt. Nine requests produced three builds
  (nine with retention disabled). Scheduled acquisition took 19 vs
  21 frames for A* and 37 vs 75 for Flow, enabled vs disabled.
- The bypass changed cost from 8 to 20. A* expanded 9 → 93 nodes and
  retained 1,608 → 2,952 B. Flow expanded 76 → 106 and retained
  6,432 → 8,712 B. Holding the stale result through replacement charged
  4,560 / 15,144 B for A* / Scheduled Flow. One active slot instead
  gave `CapacityExceeded`. Releasing the old lease restored progress.
- Sealing both gates gave a reusable 672 B A* negative. Flow counted
  another build per rejection with zero expansions. Compare actual
  work before using build count to justify repair.

Across 36 publication controls, all 251 successes matched cold cost and
every A* step or Flow target. Separately, the eight direct traces above
(11,904 calls per environment) matched across Windows and Linux under
WSL in Release and ReleaseLean on costs, A* steps, first Flow targets,
frames and work counters. The edit, lifetime, Navigator and storage
observations used Windows Release. All demand was scripted. Measure
host workloads before choosing new defaults.

### Grid layout migration control

On Windows x64 Release, replaying the eight direct traces at 0, 8 and
128 entries matched the C1 outputs on each of four dense layouts
(8³, 1³, 8 × 3 × 8 and 16 × 4 × 16). At 128 entries, all 12 gate runs
per layout retained their movement hashes, arrival frames and work counts.

- Use 64 walkers with Immediate and Scheduled acquisition. Run A* with
  0, 1 and 64 simplification rays and Flow with 64.
- Repeat Scheduled Flow with reversed starting positions at both gate
  openings (Z = 5 and 6). Run each with and without an extra request
  queued before submission (zero-based actor 7 and 63 respectively).

C2 and C3 repeated these controls on the integrated stack. Hold the
[grid change buffer](../../MIGRATION.md#rebuild-with-gridforge-layouts)
and scan layout fixed when comparing cache setup costs.

## C2 — Keep lookups bounded under churn

**Use [one fixed-capacity index](../../../src/Trailblazer/Pathing/Search/NavigationPayloadIndex.cs)
per spatial cache.** The old tables had two independent problems. The
[moving target](#repeat-the-same-orders) used only five starting buckets
in each table. Separately, enough evictions could leave no never-used
bucket to end a miss. Changing the hash distribution alone made this
second problem easier to trigger.

The index mixes the hash before choosing a bucket. Each bucket links
only live slots. Compare full hashes first, then the exact key on the
payload. Even identical hashes visit at most the live count. Once the
cache checks for an incumbent, insertion uses that hash directly. A
known victim unlinks from both the bucket and recency order without a
search. No entry moves or migration buffer is needed. A lease or pin
owns its entry independently of slot reuse.

### Reproduce lookup pressure

Compare `1836dbf1` with C2 on the same [source pins](https://github.com/mrdav30/Trailblazer/blob/1836dbf133c0ed68896d63b0707a12ae0c0e3a11/.github/workflows/build-and-test.yml)
including Gravitas `8948e50b`. Use C1's gate, 128 entries, dispose after
each request. Reconstruct visits from the populated tables outside timing.
`LookupProbes` measures graph work. Old counts include the terminating
slot. New counts are candidates **after one bucket read**.

| Lookup | A* old → new mean | Flow old → new mean | Worst old → new, A* / Flow |
| --- | ---: | ---: | ---: |
| Last 128 moving targets, hits | 48.39 → 1.11 | 31.42 → 1.11 | 128 → 2 / 96 → 2 |
| Clean misses | 6.81 → 0.52 | 6.56 → 0.45 | 13 → 3 / 15 → 4 |
| Aged misses | 256 → 0.52 | 256 → 0.45 | 256 → 3 / 256 → 4 |
| Aged hits | 3.14 → 1.21 | 3.13 → 1.29 | 11 → 3 / 13 → 4 |

For the clean control, offset (16, 5) by raw X/Z units
`1 + ((i * k) & 0x3fffffff)` with 64-bit products and k = 83119279 /
2654435761. Insert i = 0…127. Look up those hits and i = 128…255
misses. For the aged table first insert 2,048 offsets
`(9*i*i + 13, 2000000 + 41*i)` from i = 0. That left 128 removed
markers and zero empty slots in each old table. C2 made clean and
aged visits identical.

### Alternatives and total cost

- Replay 3,072 distinct clean offsets while keeping the newest 128.
  Modeling linear probing with the mixed hashes, shifting keys back
  on deletion moved 2,849 A* / 2,775 Flow entries. Rebuilding in
  recency order at 64 markers moved 4,191 each, up to 127 at once.
  Leaving markers instead reached 256 visits per miss. The live
  chains averaged 0.51 / 0.49 candidates on insertion misses, at most four.
- On Windows x64 .NET 10 Release the new index allocated 5,224 B per
  algorithm, including recency. For the same keys and prebuilt entry
  references, `SwiftDictionary` at 256 slots allocated 79,992 / 59,512 B
  before recency. Starting at 128 grew to 512 during rotation.
  `Dictionary` at 128 allocated 41,528 / 31,048 B before recency.
  Both would duplicate the 296 / 216 B keys.
- The [grid layout controls](#grid-layout-migration-control) matched
  on all four layouts. Default setup allocated **129,672 B less**
  per world in all 12 gate trips, with unchanged submission and frame
  allocations. C1's 11,904 direct calls per environment matched on
  Windows and Linux (WSL) in Release and ReleaseLean.

### What a caller saves

Measure the actual lookup under its uncontended lock using prebuilt
keys. Run 8,192 checks per sample, two warmups then seven timed samples,
on one logical CPU with tiering and concurrent GC off. Run baseline,
candidate, candidate, baseline. Ranges span the two process medians in
thread cycles **per check**, including lock and delegate overhead.
All allocated zero bytes.

| Lookup | A* before → after | Flow before → after |
| --- | ---: | ---: |
| Moving hits | 8,535–8,722 → 662–716 | 1,505–1,528 → 418–455 |
| Aged misses | 23,768–23,922 → 353–366 | 7,712–7,984 → 240–243 |

For full warm requests, load each build separately in the same process.
Alternate batches of 1,024 requests on one thread. Reverse load order in
a second launch. Discard four warmup pairs per launch, leaving 40 pairs.
Include endpoint admission, Scheduled pumping, first step or sample and
disposal. At 128 entries, cycle through the last 128 moving targets.
All requests hit. Repeat after the concurrent upstream tests finish.
The table gives median paired changes in thread cycles for the latter run.

| Algorithm | Immediate | Scheduled | Worst observed Scheduled frame |
| --- | ---: | ---: | ---: |
| A* | −25.7% | −20.6% | 0.41 → 0.54 ms |
| Flow | −4.5% | −3.3% | 8.87 → 8.12 ms |

Under concurrent load, savings were 26.5% / 21.7% for A* and
5.0% / 3.5% for Flow. The worst Scheduled frames moved in opposite
directions (46.15 → 14.59 ms and 13.21 → 18.45 ms). Maxima include
preemption. Do not infer lower worst-case latency. Warm allocations
stayed at 0 B Immediate and 360 B Scheduled per request. The 3,072
fresh searches also matched work, results and allocation. Their total
cycle changes ranged from −3.9% to +1.3% across modes under load.

On the small circuit a separate-process comparison put Scheduled Flow
up 5.9% at 128 entries. Alternating builds reduced that to 1.2%.
Repeat with two copies of each build, rotating execution order each
round, reversing load order between launches. Across 64 measured rounds
the difference was +0.1% at 128 and +0.3% at eight, inside variation
between identical copies. At 128 entries the Immediate A* circuit
varied from +0.1% to +2.1% between paired runs. Treat small-circuit
changes as inconclusive. Recheck with host traces if this dominates.

[Collision and reuse tests](../../../tests/Trailblazer.Tests/Pathing/Search/NavigationPayloadIndexTests.cs)
compare victims against an ordered list. The [cache contracts](../../../tests/Trailblazer.Tests/Pathing/Search/NavigationSearchContractTests.cs)
cover exact hash collisions, byte pressure, detached leases and promoting
a middle Flow prefix. Both caches keep their own dependency checks,
lease accounting, publication and locks. Planar cohorts have no idle
index to replace.

## C3 — Decide what earns cache space

**Admit eligible results on first use. Keep least-recently-used
eviction and validate on demand.** A worker returning to the depot benefits from protecting
familiar routes. A crowd that keeps its new orders can pay much more.
The two cases have identical histories until the next order arrives.

Run three [circuit](#repeat-the-same-orders) laps, then 121 new A*
destinations or 124 Flow destinations from the moving sequence. The 129
keys exceed 128 slots. Ordinary eviction drops the oldest recurring key
first. A disposable prototype marked each hit and gave a marked
victim one move to the back of the queue, clearing its mark. Count
builds on three repeats **after** the new orders. Immediate and
Scheduled agreed. For the disjoint control, prime clean offsets 0…95
three times, request 96…191 once, then repeat 96…191 three times.

| Repeat | A* ordinary → second chance | Flow ordinary → second chance |
| --- | ---: | ---: |
| Return to the circuit | 8 → 0 | 5 → 0 |
| Keep the new orders, same order | 0 → 120 | 0 → 123 |
| Switch between disjoint sets of 96 instead | 0 → 32 | 0 → 32 |

With just one lap before the burst, A* rebuilt all eight on return
either way. Flow rebuilt five → four because four outbound walkers
had already shared one field.

In the second case Scheduled Flow took 372 → 2,955 frames for those
sequential requests. Even returning to the circuit saved no Scheduled
A* frames (24 either way). Second chance can also rotate an entire
cache before choosing a victim. Keep the simpler rule unless a
representative workload can predict reuse before admission.

Further comparisons used a sequential model calibrated against C1
builds, expansions, entries and bytes. They exclude leases and publication.

- Protecting half the entries and bytes for repeat hits rebuilt all
  363 / 372 requests when repeating the new orders. A saturating two-bit
  counter rebuilt 240 / 246 of those. At byte limits of just one circuit
  (7,264 / 69,320 B), half protection still rebuilt 5 / 4 on return
  after 160 moving targets.
- Waiting for a second use before admission lost all 100 first repeats
  on the wall with serial requests, even with an exact history.
  Simulating 160 distinct 616 B A* negatives or 664 B complete Flow
  fields displaced the circuit by entry count alone. A repeated
  negative can itself save work.
  Keep exact negatives eligible and distinguish a complete field from
  [a rejection without a field](#what-survives-release).

Replaying [the publication controls](#after-publication) matched all
420 observations. As a control, remove the one known-stale idle entry
immediately after each gate change. This freed 1,608 / 6,432 B during
the quiet interval and saved no builds. Immediate Flow changed from
`Stale` to a synchronous rebuild and success on both first requests.
Keep [the current contract](../../site/guides/Pathing.md#stale-requests-and-reset).
Revisit bounded cleanup only with evidence of pressure from idle stale
entries and a way to preserve the first caller's result. No periodic
sweep, lease retention, new host option or serialized state.

## C4 — Join a nearby A* route

**Observation complete on `be0e0a6f`. Keep fresh A* on a miss.** B can
stand exactly on A's best path and still need a different answer.
The experimental joins sometimes returned success where a cold search
reported `BudgetExceeded` or `CostOverflow`. An unrelated worker ordering
a route first must never decide whether B succeeds.

### A one-unit approach

Use a single static rectangular unit grid, Solid cells, radius ¼,
height 1, zero step, no transitions, exact goal and zero simplification
rays. Coordinates below are XZ at cell centers. Charge one per edge
plus the destination cell's toll. Keep the perimeter of X = 1…7,
Z = 1…3 and add A at (0, 2). J = (1, 2), B = (1, 1), goal = (7, 1).
Entering B costs one extra. A always goes through J and around Z = 3.
B settles J immediately after its start. Via J costs 1 + 9 = 10.

| Tolls at (2, 1) and (6, 1) | Straight cost | Fresh B | Flow from B |
| --- | ---: | --- | --- |
| 2 and 4 | 12 | Via J | Via J |
| 2 and 0 | 8 | Straight | Straight |
| 2 and 2 | 10 | Straight | Via J |
| 4 and 0 | 10 | Via J | Via J |

[A*](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
keeps the first parent on equal cost. Both ties survived reversing the
order of donors A and (2, 1) before B in Immediate and Scheduled, with
0 and 64 rays. Preserve each algorithm's own choice. Even giving A*
the winning cost in advance and pruning heap inserts with higher
estimated totals saved only 1, 2, 0 and 0 inserts respectively at zero
rays. It saved **no expansions or edge evaluations**.

On a straight row (0, 1)…(10, 1), put B at (1, 0) one step off
J = (1, 1). A starts at (0, 1). At zero rays fresh B took 11 pops
and 40 edge evaluations. Joining at J took 2 and 21. A's Flow build
took 12 and 88, then B needed zero of either. With 64 rays A's guide
drops J and B turns there. Fill the surrounding 11 × 6 rectangle and
B goes straight to the goal despite the same projection onto A's route.
The
[payload](../../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayload.cs)
has only a total. The experiments kept raw graph steps before
simplification. Leave interior joins out until graph joins preserve
fresh results. [Moved-origin adoption](../../site/guides/PathGuides.md#a-steps)
still needs B's own step zero.

### What defeated the shortcuts

In a disposable build, consider only the last successful cached route
on the same graph. Allow only the start to differ in the query.
Match the resolved goal and media, revalidate the donor's dependencies
and admit B normally. Compare testing B's start against A's first
successor with probing each settled non-goal cell for a match on
A's raw path. For the latter, let R be the remaining
cost from J and U be B's cost to J plus R. Try joining only if the
remaining heap is empty or its best (estimated total, heuristic)
exceeds (U, R) in lexicographic order. Also try requiring that gap
at J in A's search using A's total. These are experimental filters.

Copy the remaining nodes and edge ordinals into B's predecessor chain,
merge A's dependency set and run ordinary finalization from B.
Guard against loops. On the straight row with B at (1, 1), routing
back to A would revisit B. Compare stored cumulative costs with
replaying selected edges. The following failures occurred in both modes.

- **One credit short.** On the sparse row start A at J. A needs ten
  expansions. B needs eleven. At ten B must report `BudgetExceeded`.
  Both heaps were empty at J and the join succeeded after two pops.
  At eleven the two searches agreed on B's path and cost.
- **An unexplored branch.** Keep only B = (0, 1), A = J = (1, 1),
  goal (2, 1) and (1, 2). Charge `Fixed64.MaxValue − 3` extra at
  (1, 2). B's extra step makes cost plus heuristic overflow there.
  Both heap checks let the join skip the failure.
- **Already on the route.** Keep (0, 0)…(3, 0), (0, 1), (1, 1) and
  (0, 2). A and B start at X = 0 and 1 on Z = 0. Charge eight extra
  at goal (3, 0) and `Fixed64.MaxValue − 6` at (0, 2). A succeeds
  at 11. B reaches the side branch one step later and reports
  `CostOverflow`. Even repricing every selected edge returned success
  at 10. The failing edge lies outside the shared path.

A held or released lease allowed reuse while the entry remained.
Disabling retention or evicting the entry with a different route at
capacity one prevented reuse even with the lease held. Changing radius,
goal range, transition permission or suppressing (5, 1) also prevented it.
On the row raised one level with B directly below J, only a forward
connection with step 1 and clearance ¼ worked. Reverse it, omit it or
lower either limit by one raw unit and B got `NoPath`.

### Replay the gate and wall

Use the [C1 convergence wave](#repeat-the-same-orders) once and the
[100 wall starts](../../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
in actor order. For the wall omit X = 50 below Z = 95, start at
(2 + i % 25, 2 + 2 × floor(i / 25)) and target (98, 50).
Use 128 entries, eight active slots, one query at a time, four
component slots and 64 rays. Allow 4,096 / 10,000 expansions and
65,536 / 320,000 edge evaluations for gate / wall. Call
`RequestGuide` or `RequestFlowField`, read the guide or sample the
field and dispose before the next request. Repeat the gate with zero
rays and via `Schedule`, pumping both phases to completion. No movement.

| Serial acquisition | Gate joins or hits | Gate nodes / edges | Wall joins or hits | Wall nodes / edges |
| --- | ---: | ---: | ---: | ---: |
| Ordinary A* | 0 | 1,548 / 22,240 | 0 | 727,024 / 3,067,262 |
| First successor | 56 | 335 / 17,671 | 96 | 29,256 / 311,938 |
| Reprice that suffix | 56 | 335 / 20,289 | 96 | 29,256 / 378,466 |
| Both heaps | 59 | 1,119 / 20,642 | 0 | 727,024 / 3,067,262 |
| B's heap only | 63 | 286 / 17,489 | 96 | 29,256 / 311,938 |
| Ordinary Flow | 62 | 481 / 10,216 | 99 | 9,895 / 232,278 |

All four prototypes matched ordinary A* status, cost and XZ steps on
these crowds. Scheduled gate pumps totaled 130 for A*, 129 for the
first-successor shortcut and 171 for Flow. Serial pumps include
independent admissions. See [C1](#repeat-the-same-orders) for batching.
Bulk copies and index work had no scheduler charges. These are optimistic
experiments, with no bounded fallback or concurrency guarantee.

- **Which route to inspect.** Replay raw traces, indexing the newest
  donor per non-goal cell. Probe the origin and each legal outgoing
  neighbor, choosing lowest combined cost then probe order. In 315 / 495
  probes, the origin won on all 56 / 96 qualifying requests. Probing
  neighbors or four recent routes added no qualifying requests.
  Taking the first settled match instead changed
  three equal-cost gate paths and cost more on three wall paths.
  From (2, 4) the first match at (26, 2) cost 236. Waiting for
  (49, 4) recovered the fresh cost of 232.
  Checking both heaps took 719,635 probes for zero wall joins.
- **Cost of a miss.** Reverse either wave or visit index
  `37 × i mod count` and first-successor hits fell to zero. Capturing
  one array per route (24 B plus 16 B per raw node for slot, ordinal
  and cost) still allocated 16,384 / 354,400 B per wave. The largest
  single wall array was 3,784 B. The indexed experiment also used
  210,096 B of workspace and cleared 10,000 slots per capture.
  Merging whole donors widened page dependencies for 19 gate routes
  with first-successor reuse. Logical cached bytes rose from 54,808
  to 55,872. This can invalidate more results after an edit.
- **Timing control.** Windows x64 .NET 10 Release, CI sibling pins,
  one logical CPU, tiering and concurrent GC off. Warm on the row.
  Include acquisition through first step or sample and disposal.
  Exclude setup and tracing. In the same experimental build, median
  Immediate gate thread cycles fell from 124 to 101 million with the
  first-successor check, or 106 million with repricing (four launches
  × three waves, alternating variant order). Reversed, 122 to 123
  million. Two wall passes averaged 15.60 to 1.99 billion, or 2.15
  with repricing. One Flow pass used 27 million / 0.61 billion.
  These figures compare feasibility, with no runtime change.

**Verification.** Replayed 856 A* requests per profile on unmodified
Release and ReleaseLean builds. Both matched the instrumented control
on status, cost, XZ steps, expansions, evaluated edges, frame counts
and logical cached bytes. This included the sparse controls, changes
to eligibility, lease and eviction cases, gate and wall.

**Better lead.** Record each non-goal expansion and compare its
outgoing edges in order with the preceding request at that source.
On the wall, 719,308 of 726,924 expansions repeated a source, only
21,696 of them on the previous route. The gate repeated 1,288 of
1,484. All repeated rows matched on emitted target, ordinal and raw
cost. [TRB-Benchmark-065](benchmark-signal-evidence.md#trb-benchmark-065---repeated-solid-traversal-checks-across-a-requests)
found that a rectangular map already stores the reusable geometry.
Recheck both cells and charge each directed edge on every search.
Keep the post-#065 build as the immediate control for C5 so the
cost of storage sharing stays separate from traversal savings.

Reopen joining only with bounded work that preserves cold failures,
tie order, dependency validity and Scheduled accounting even on a
miss. For C5 compare independent successful results. Storage sharing
can stand on its own.

## C5 — Share the common steps safely

**Decision.** Keep each A* route flat. Share verified map evidence
across spatial searches and identical field arrays across Flow searches.
A match saves memory. It cannot grant passage or finish a search early.
[C4](#c4--join-a-nearby-a-route) still rules out taking a nearby route
as the answer to a new order.

### What we kept

- At dependency capture, peek at the most recently used entry in the
  same cache without promoting it. Release the lock before comparing.
  [Capture](../../../src/Trailblazer/Pathing/Search/Dependencies/NavigationDependencyStampWork.cs)
  checks policy, graph and transition versions, lengths and each ordered
  component and page against this search's own graph. Charge every lookup.
  On a mismatch, copy just the verified prefix into private arrays and
  continue. No second index, hash shortcut or chain of owners.
- After both metered Flow sorts, independently peek for a matching
  [field](../../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.Coverage.cs).
  Require identical lookup ordinals, addresses, media, costs, selected
  edges, goal flags and action ordinals. Each order keeps its exact
  destination, arrival test, instructions, cutoff, endpoint proof and
  publication checks. Each lease keeps its progress and action authority.
- Skip each peek when caching is disabled or its input exceeds 256 rows.
  That covers the wall's 155 dependencies and moving field's 237 nodes.
  One slice could copy 255 verified rows (at most 14,280 B) and compare
  256 lookup integers and 256 nodes. Larger inputs keep private storage.
  No search credits, logical byte charges or eviction decisions change.
  A donor can leave the cache during capture. The new owner only needs
  the matching data, never a lease on the donor or its other arrays.

### What the memory saved

Repeat [C1](#repeat-the-same-orders) on `206cfa8d` and C5 with the
pinned siblings, Windows x64 .NET 10 Release, 128 entries, serial orders,
one cold pass per world. Read the first A* step or sample Flow at the
origin, then dispose before the next request. Pump only to complete
Scheduled work. Count each shared object once by reference
using the existing x64 payload sizes. **Distinct** is the resulting
storage estimate at the end of the pass. **Allocated** is measured
current-thread allocation across Immediate orders, including the first
request. Neither column estimates the whole managed heap.

| Workload | Logical B | Distinct B | Allocated B before → after |
| --- | ---: | ---: | ---: |
| A* wall, 100 walkers | 950,400 | 81,576 | 994,152 → 125,328 |
| A* gate, 64 walkers | 54,808 | 40,064 | 84,160 → 69,416 |
| A* moving target, last 128 of 160 | 119,808 | 79,168 | 215,720 → 164,840 |
| Flow moving target, last 128 of 160 | 2,397,184 | 73,368 | 3,073,760 → 3,013,976 |
| Flow wall, 100 walkers | 761,192 | 761,192 | 776,672 → 776,672 |

Sampling after every Immediate release, the moving Flow cache peaked
at 91,432 distinct bytes on order 128. At that point three sets of field
arrays were live. Eviction left two. The other rows peaked at their
final values. These samples exclude in-flight search work.

The wall shared all 99 duplicate stamps. The gate matched 48 of 62
possible repeats. Looking beyond the newest entry there could save at
most another 4,088 B. Flow kept two node/lookup pairs for 128 moving
targets. At C5 each matching build still allocated 18,064 B before
sorting. [TRB-Benchmark-066](../benchmark-signal-hardening-backlog.md#trb-benchmark-066---moving-flow-field-sort-arrays)
later eliminated that temporary pair. The wall already used one covering field.

### Separate first use from repeated cost

Use .NET 10 x64 Release, affinity to logical CPU 2, tiering and
concurrent GC off. Warm both modes and algorithms with two orders on
a ten-step line. Run four paired launches in alternating order without
storage inspection. Median Immediate cycles moved between −6.2% and
+5.1% across the five workloads and two algorithms. Each comparison
changed sign between pairs. The wall A* pairs ranged from −0.8% to
+11.6%. Treat this as inconclusive for CPU time. Allocation deltas
repeated. An uncontended cache peek including enter and exit measured
about 23 ns (median of seven 500,000-call batches after warmup).
Row and field comparisons run outside that lock.

On the disjoint line, measure the first mismatch separately. In two
instrumented launches `JitInfo` reported one newly compiled method each
on the second A* and Flow orders (0.16–0.19 ms and 0.62–0.65 ms
of compilation respectively). Neither baseline launch compiled one
at that point. Subsequent comparisons did not repeat that cost.
Combining lookup and node comparisons in one loop still produced the
first-use spike. Four more fresh lines per process showed no consistent
change across modes. Accept the one-time compilation cost for these
memory savings. C6 measures warmed throughput separately.
These measurements end after acquisition, one sample and release.

### Why keep flat points

In a disposable replay compare each completed A* route with its
predecessor backwards by address, position, medium and transition
ordinal. Copy matching suffixes of at least two points into fresh flat
arrays. This reproduces the same points and saves **0 B**. Model a
private prefix and one shared immutable tail instead. Allow the first
donor to split retroactively, never split a shared tail again, count
array headers and an extra 8 B reference per route. This estimates storage only. Both
searches already finished before splitting.

| First pass | Gate | Wall |
| --- | ---: | ---: |
| Estimated saving with 64 rays | 4,584 B | 26,896 B |
| Estimated saving with zero rays | 47,872 B | 1,217,600 B |

The simplified wall has six points. Retaining an entire 9,504 B
payload for the five common points would couple eviction to just 280 B
of step data. Even retaining only the tail adds a second representation
for every cursor. With no matches, 64 routes cost 512 B more. Revisit
split storage if long unsimplified guides dominate real retained bytes.

### Check the boundary

- Replay Immediate and Scheduled with both algorithms on the gate,
  moving target, wall, varied destinations and short local trips. For
  zero-based gate order `i`, use XZ (16 − i % 6, 2 + floor(i / 6) % 9)
  or (1 + (i + 4) % 8, 2 + (floor(i / 8) + 3) % 8). Add both zero-ray
  A* trips and a 4,096-cell line with 64 four-step trips starting at
  X = 4 + 64i. All 2,392 statuses, costs, builds, hits, expansions,
  edge counts, completion frames and logical byte records matched.
  Neither algorithm shared anything on the line. The initial A* order
  once allocated an extra 24,624 B before any donor existed. Eight
  balanced launches with two fresh lines per case matched at 4,864 B
  for that order. Recheck if the difference repeats.
- [Storage tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.Storage.cs)
  cancel at successive slice boundaries, force a final-page mismatch,
  evict the first payload, release in both orders and check independent
  prices, arrival radii and staleness. With one cached entry, a detached
  owner stays fully charged until its own release.
  [Action tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationTransitionGuideTests.cs)
  cross a cohort with an independent field and reject foreign and stale
  completion tokens, including removal during a climb.
- Top-down and side-view already share compatible live results. Keep
  native circle sweeps, supported stages and action cursors. Neither
  retains idle payloads after the last release. There is no corresponding
  spatial stamp or field array to recover by adding a planar cache.

## C6 — Verify the payoff and hand off to R6

**Keep the memory savings.** All walkers took the same steps. A* gained
the most on the wall, Flow on a moving destination. Each order still pays
for its own endpoint proof. A shared field alone cannot make a large
crowd start together.

### Follow the walkers

Use [C1's gate](#repeat-the-same-orders), 128 entries, default local forces,
one group and 1,024 endpoint candidates per frame. Use steering and
motor at speed four with turning omitted. Repeat with a Navigator
and with standalone spatial steering, motor and host occupancy. Take
both fixed phases.
Compare `65c569b1` (C1 sources), `1836dbf1` (layouts), `be0e0a6f` (index),
`206cfa8d` (portal changes), `7bdcfc39` (storage) and C6 with each
revision's CI siblings. Use .NET 10 Release, Windows x64, local sources
and disposable hosts. Repeat C6 in ReleaseLean and both profiles on
Linux under WSL.

- Send one or two walkers from X = 7, Z = 4 then 6, then all 64 in
  convergence order. Run both algorithms Immediate and Scheduled.
  Repeat the 64-walker A* trips with zero and one ray. For Scheduled Flow,
  reverse the 64 actors at Z = 5 and 6 gate openings, with and without
  the covering request first. Advance until all arrive. Compare the
  rolling hash of every accepted X/Z, check each sweep against the
  posts and count waits separately from other holds.
- All 1,560 arrivals per run matched on movement hashes, work, holds,
  distance and timing in simulation frames. The table shows the ordinary
  64-walker cases. Read the cache after each late step. Count references
  [as in C5](#what-the-memory-saved). Detached payloads have a separate
  charge. The three peaks can occur on different frames.

| Order | First move / last arrival | Waits / holds | Distance | Builds / hits / followers | Peak cache B charged / distinct | Peak detached B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Immediate A* | 1 / 152 | 0 / 6 | 871.775 | 57 / 0 / 0 | 49,208 / 36,008 | 0 |
| Scheduled A* | 3 / 171 | 1,106 / 3 | 876.072 | 62 / 0 / 0 | 53,216 / 38,696 | 0 |
| Immediate Flow | 1 / 179 | 0 / 56 | 1,064.983 | 2 / 110 / 0 | 19,256 / 19,256 | 18,728 |
| Scheduled Flow | 25 / 221 | 1,926 / 0 | 1,022.820 | 2 / 29 / 85 | 19,256 / 19,256 | 18,728 |

With the shifted opening and reversed order, Scheduled Flow built nine
fields, recorded 172 coverage misses and peaked at 100,128 B detached.
Offering the covering origin first reduced those figures to one build,
zero misses and zero detached bytes. First movement moved from frame
18 to 25, last arrival from 376 to 190. Measure both ends of the trip.

Repeat the [serial wall](#replay-the-gate-and-wall) and moving target
at zero and 64 rays in both modes. On the 100-order A* wall, distinct
cache storage fell from 3,375,200 to 2,506,376 B at zero rays and from
950,400 to 81,576 B at 64. The same 99 shared stamps save 868,824 B
even when the route lists are long. Flow still needs 761,192 B on the
wall. Its last 128 moving orders need only 73,368 of 2,397,184 charged
bytes at either ray limit. For the subsequent allocation fix see
[#066](../benchmark-signal-hardening-backlog.md#trb-benchmark-066---moving-flow-field-sort-arrays).

### A thousand orders

Use a rectangular Solid line X = 0…4,095 at Z = 1 with one branch at
(1, 0). Use radius ¼, height one, zero step, no transitions, 64 rays,
one workspace, 128 entries, 1,024 active leases and 1,024 tickets with
16 MiB of descriptor storage. Submit 1, 2, 64, 500 and 1,000 direct
orders in index order. Hold the whole wave until ready. Check status,
cost and the first step or sample, release in order, verify all active
charges drain and repeat in the same world.

| 1,000 Scheduled orders, zero-based i | Builds first / repeat | Frames at 1 / 1,024 endpoint candidates |
| --- | ---: | ---: |
| Both algorithms, 1 → 11 | 1 / 0 | 2,015 / 79 |
| A*, 1 + i % 8 + floor(i / 8) / 512 → 11 | 1,000 / 1,000 | 2,992 / 161 |
| Flow, same overlapping starts | 1 / 0 | 3,007 / 79 |
| Both algorithms, 4i → 4i + 3 | 1,000 / 1,000 | 2,000 / 141 A*, 2,000 / 219 Flow |

The columns measure when **all results are ready**. The repeat took
the same frames. At the default allowance the 37,608 orders across both
modes matched on cost and first-target hashes, completion frames,
builds, hits, followers, expansions, edges and logical cache bytes.
Windows Release allocated 31,335,216 B through the portal changes,
27,788,384 B at C5 and 27,713,168 B at C6 from submission through
release. The repeated identical Immediate wave allocated 0 B. Scheduled
retained a ticket cost of 360 B per order.

### Complete frame cost

On Windows x64 .NET 10 Release, pin to logical CPU 2 with tiering and
concurrent GC off. Load each build separately in the same process.
Warm each case once, then rotate all six builds through six rounds.
Reverse launch order in a second process. For each trip start with a
fresh world. Time submission and both fixed phases through last arrival
on the Navigator path. Keep setup, position hashing and counter reads
outside the timer. Disable per-frame tracing. The [first comparison
compilation costs](#separate-first-use-from-repeated-cost) stay separate.

| 64 walkers | Median million cycles, C1 / layouts / index / portals / C5 / C6 | Frame B, C1 → C6 | Median trip p95 / p99 / max frame ms, C1 → C6 |
| --- | ---: | ---: | ---: |
| Immediate A* | 1,063 / 1,029 / 1,025 / 995 / 994 / 991 | 93,340 → 79,684 | 3.63 / 5.61 / 44.69 → 3.02 / 5.18 / 36.43 |
| Scheduled A* | 1,125 / 1,105 / 1,101 / 1,045 / 1,061 / 1,055 | 128,696 → 113,696 | 3.28 / 4.51 / 7.48 → 2.97 / 3.52 / 4.51 |
| Immediate Flow | 1,050 / 1,013 / 1,002 / 991 / 980 / 981 | 54,360 → 53,984 | 3.38 / 8.39 / 13.91 → 2.99 / 7.49 / 10.72 |
| Scheduled Flow | 1,079 / 1,049 / 1,056 / 1,010 / 1,017 / 1,024 | 122,444 → 122,068 | 2.85 / 3.60 / 4.52 → 2.72 / 3.20 / 3.90 |

Combined cycle savings were 5.1–6.8%. C6 alone moved −0.5% to +0.7%
against C5 and changed sign between launches in every case. Treat that
as inconclusive. Submission allocated 13,360 B in each case. Setup
fell by 1,321,560 B at the layout migration and 129,672 B at the index
change. C6 saved another eight bytes per new A* guide object, 456 B
Immediate and 480 B Scheduled. Eleven Immediate A* pairs saved
13,656 B each. The other C1 run included an extra 98,352 B. Use
the medians above for comparison.

Repeat the rotation with the 1,000-order waves. The second pass over
1,000 overlapping origins still missed on A* as the keys cycled out.
Immediate A* went from 309.17 to 242.98 million cycles and Scheduled
from 353.59 to 287.36 million. Flow served the repeat without building.
Its Scheduled submission took 0.37 million cycles and the entire wave
took 54.38 million, including host polling of all tickets, one sample
each and release. Disjoint orders took 14–24% fewer cycles across both
algorithms and modes on the second pass.

The repeated identical Immediate wave used 1.5% more cycles for A*
and 2.3% more for Flow than C1. Isolating that line with two copies
of each build and 12 rotations in each direction reversed both results
(−1.7% and −0.6%). Scheduled A* still merited a closer look.

With duplicate C5 and C6 builds, 18 rotations each way, Scheduled A*
used 1.5–1.8% more cycles at C6 whether polling all tickets or just
the last. Poll only the last ticket on this identical wave and verify
all 1,000 transfers on frame 2,015. Rotate **load order** as well as
execution across four launches of 12 rounds. The difference ranged
from −0.5% to +0.9% (+0.5% pooled). Separating result transfer,
sampling and disposal into three passes gave −0.2% overall. No
consistent attribution to release. Recheck the identical wave in
[M1](../2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#m1--account-for-the-work-and-the-wait)
if the wait changes. Keep host polling separate from scheduler work.

### Leave a world safely

On `7bdcfc39`, keep only a disposed A* lease copy alive after disposing
the context. Weak references to its cache and GridWorld survived two
collections around finalization. Flow released both. Keeping a live A*
lease instead left one cached entry and reported `CapacityExceeded`.
[Teardown tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.Storage.cs)
now verify retirement in either order. A held guide reports `Stale` and
keeps its detached charge until release. Neither released copy kept the
world or cache alive. Connector reservations stay with the proving cache
even when a rental changes during the check.

[Restore](../../../tests/Trailblazer.Tests/Navigation/Navigator/RouteCheckpointTests.cs)
the same guided order at a held foot in two fresh worlds and one warm
world. Both cold peers built once and agreed on the frame and proposal.
The warm peer hit once without building. A* and Flow passed both modes,
JSON and standard-profile MemoryPack. Keep caches and proof handles out
of saves. See [cold restart](../../site/guides/Serialization.md#standalone-steering-records) and
[teardown guidance](../../MIGRATION.md#release-guides-when-retiring-a-world).

The [scheduling tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
cover one-below descriptor, endpoint and node budgets, single-slot
ownership, publication, cancellation and reset. Together with the
[storage boundaries](#check-the-boundary), these passed on Windows
and Linux under WSL. Each ran 5,515 core and 279 adapter tests in
Release, 5,268 and 256 in ReleaseLean. Both assemblies passed the
full line, branch and executable-method gates in every run.

### What repair has to beat

All 420 observations in [the publication replay](#after-publication)
matched, including statuses, work, charges and replacement routes.
Add an arrival radius of ¼. A distant edit now invalidates the regional
order even when the winning cost stays eight. Separately, reset pathing
and republish the same identifiers with the gate closed. The held guide
goes stale and the bypass still costs 20. Keep the first Immediate Flow
stale response and the one-slot refusal in the comparison.

Give [Multi-Origin M6](../2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#m6--verify-the-whole-crowd)
the covering-first and endpoint controls above. Give
[R6](../2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication)
its best shared rebuild, including actual departure times on both sides
of the gate. Budget zero extra bytes for speculative repair. During
300 idle frames the cache did no rebuild work. On demand compare against
93 A* or 106 Flow expansions on the bypass and include the cost of
holding the old result. Reopen retention only if measured repeat demand
pays for the additional state without weakening fresh-search guarantees.
