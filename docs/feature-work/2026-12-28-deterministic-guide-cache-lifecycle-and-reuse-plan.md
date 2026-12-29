# Deterministic Guide Cache Lifecycle and Reuse

**C1–C3 complete.** Keep [the shared lookup mechanics](#c2--keep-lookups-bounded-under-churn)
and [existing eviction policy](#c3--decide-what-earns-cache-space).
Review the findings before [testing nearby joins](#c4--join-a-nearby-a-route).
Finish this plan before
[R6](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication).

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
must run. Compare both with [a single covering Flow field](../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow).

## What we already know

- The [original prototype](https://github.com/mrdav30/Trailblazer/blob/d4d3ed0cc1f1e8f07b14e5617ef3e9fbe6c456a8/src/Trailblazer/PathFinding/PathFinding_Astar/PathPartition.cs#L59-L63)
  described joining the first search at a common node. History shows
  declarations for `CombineTrailNodeCoordinates` and `CombinePathVersion`,
  removed in `69233f95`. No use of either field was found.
- [Spatial A*](../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadKey.cs)
  matches the full query and resolved addresses and media. Changing the
  start can miss even in the same cell. Spatial Flow can serve different
  starts within its proven coverage. Both require independent endpoint
  admission. [Planar routes](../site/guides/Pathing.md#planar-scheduling-rules)
  share within eligible cohorts but have no idle payload after final release.
- [R2's gate](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#replay-the-remaining-losses)
  recorded 4,509 builds and 11 hits for A*, compared with 120 builds,
  981 hits and 776 followers for Flow. The matrices differ. These counts
  motivate a matched comparison. They do not predict a general hit rate.
- [R3](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#keep-release-on-shortcut)
  found legal interior returns for 106 of 111 losses involving a previous
  A* guide. Even a passive five-frame hold raised aggregate lease occupancy
  by 5.2%. Several reuse strategies delayed more crowds than they helped.
  Keep releasing on shortcut. A new request can seek reusable work without
  reserving an idle actor lease.

## C1 — Follow a route from admission to last use

**Complete on `e02fd272` after [#192](done/issue-evidence.md#trb-issue-192---spatial-avoidance-repeatedly-turns-away-and-snaps-back).**
Keep releasing leases on shortcuts. A returning worker can get the
same route hundreds of frames later without keeping a lease. The main
risk to that worker is how many other orders the cache has seen.

### What survives release

Use the three-cell Solid line from the
[scheduling tests](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
in both directions, no transitions, Immediate and
Scheduled. Vary reusable entries (0, 1, 128), keep eight active slots
and set Scheduled node and operation limits to one. Submit two orders
together. Advance only one A* cursor or sample one Flow lease again at
its first target. The second caller still starts at the original step
or target. Release both, reacquire after one quiet frame, release and
repeat after 300. A copied old handle stayed stale even after reuse of
its guide object. Disposing that copy left the new lease usable.

Read the [A*](../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadCache.cs)
and [Flow](../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.cs)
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

Use [the gate and wall procedure](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#reproduce-current-trips)
with the [pins at C1](../../.github/workflows/build-and-test.yml), .NET 10,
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
Use the [recovery fixture](../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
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
[stamps](../../src/Trailblazer/Pathing/Graph/Dependencies/GraphDependencyStamp.cs)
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

Use [overlay transactions](../site/guides/MapPublication.md#overlay-transaction)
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
[grid change buffer](../MIGRATION.md#rebuild-with-gridforge-layouts)
and scan layout fixed when comparing cache setup costs.

## C2 — Keep lookups bounded under churn

**Use [one fixed-capacity index](../../src/Trailblazer/Pathing/Search/NavigationPayloadIndex.cs)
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

Compare `1836dbf1` with C2 on the same [source pins](../../.github/workflows/build-and-test.yml)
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

[Collision and reuse tests](../../tests/Trailblazer.Tests/Pathing/Search/NavigationPayloadIndexTests.cs)
compare victims against an ordered list. The [cache contracts](../../tests/Trailblazer.Tests/Pathing/Search/NavigationSearchContractTests.cs)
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
Keep [the current contract](../site/guides/Pathing.md#stale-requests-and-reset).
Revisit bounded cleanup only with evidence of pressure from idle stale
entries and a way to preserve the first caller's result. No periodic
sweep, lease retention, new host option or serialized state.

## C4 — Join a nearby A* route

Start with two same-profile Solid walkers and one exact depot goal on
a static map. Place B one unit from J on A's route. Run a fresh search
from B in a cold world as the reference. Compare ordinary warm A*,
a bounded join and spatial Flow. Repeat while A is active, after A
releases the lease, after eviction and with no suitable candidate.

Give the approach to J a cost of 1 and the rest of A's route a cost of
9. Joining costs 10. Repeat with independent routes costing 12, 8 and
10. The first case can save search work. The second must find the
cheaper route. The tie must follow the same canonical choice regardless
of which route entered the cache first.

**First experiment.** During ordinary A* expansion, detect an exact
address and medium on a compatible route to the same goal. Start with
unsimplified routes and ordinary nodes. Use a bounded candidate set with
stable ordering. Compare looking up settled nodes with searching a
small goal-indexed set for a direct connection. Charge index construction,
lookup misses and retention. Never scan every path for each request.

- Verify the new origin, endpoint, profile, policy, capabilities, media,
  action permissions, map identity and current dependencies. Include the
  approach direction and swept footprint. A wall, a one-way gate or a
  different floor at J can defeat a one-unit join.
- Compute B's cost to J plus the exact remaining cost to the depot.
  [The payload](../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayload.cs)
  stores a total. Its simplified points alone cannot recover every edge
  charge. Compare retaining selected edges and remaining costs against
  recomputing them. Charge the bytes even on routes nobody joins.
- Use a proved complete candidate as an upper bound. Continue searching
  wherever a cheaper or canonically preferred equal-cost result remains
  possible. Test a nearby expensive bridge, a later better join, equal
  detours, a loop back through B's approach and a cheaper independent
  route. Compare selected steps, cost, action sequence and status against
  fresh A*. A miss cannot consume work a successful ordinary request needs.
  Start with observation only until bounded fallback is proved.
- Only then try an interior join on a simplified segment. Reuse R3's
  directional clearance checks where applicable. A geometric projection
  cannot establish an A* graph cost. Preserve exact and ranged endpoint
  rules. Keep [moved-origin adoption](../site/guides/PathGuides.md#a-steps)
  anchored at the new guide's own step zero.

## C5 — Share the common steps safely

Start with [C1's largest duplicate](#what-could-actually-be-shared).
Compare sharing identical immutable dependency stamps with sharing
points on the wall and gate. Verify full ordered equality including
versions. Keep world sequence and validation with each payload.
Measure low-match maps, ownership overhead, lock duration and peak
retention. Preserve logical admission and active charges while testing
physical savings. Count the last detached owner too.

For Flow, use the moving target as a storage control. Compare identical
node and lookup arrays while retaining each order's exact destination,
endpoint proof and final approach. Test offsets on opposite sides of a
cell boundary, goal regions, actions and partial fields. A common cell
alone cannot establish compatible guidance.

Compare three representations on identical accepted routes. Keep separate
results as the control, copy the verified remainder into B's flat result,
then try B's private approach plus one immutable shared tail. Count
search work saved separately from bytes saved. Include a six-point
simplified wall route where bookkeeping may outweigh all the savings.

Expose one logical guide per request through existing calls. B owns its
start, total cost, cursor, current medium, endpoint proofs and pending
instruction. Bind action completion to the correct acquisition. Never
borrow A's cursor or build chains of leases. Compare retaining all of A's
payload with storing only the common section. Charge any retained prefix,
index, proof and reference until its last owner releases it.

Force opposite release orders, a copied stale handle, independent action
completion, donor eviction and cancellation during a join. Change the
approach, shared section and an unrelated page independently. Revalidate
before publication, transfer and use. A stale candidate cannot supply
new guidance. [R6](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication)
owns rebuilding after invalidation.

Compare top-down centers and circle sweeps, then side-view support,
ordered stages and actions. Use live planar sharing first. Any cache
beyond the final planar lease needs its own measured justification.
Keep spatial Flow's field coverage and selected edges as the many-origin
control. Preserve [cohort order and independent proofs](../site/guides/Pathing.md#ordering-capacity-and-latency).

## C6 — Verify the payoff and hand off to R6

- Compare each candidate and the combined build with C1. Run 1, 2,
  64, 500 and 1,000 requests with identical, overlapping and unrelated
  routes. Separate submission throughput from complete trips. Test tight
  and one-below storage and work limits, one active slot, one operation
  credit, cancellation, reset, save and restore, and publication mid-query.
- Compare direct leases, standalone steering and Navigators. Measure
  builds, exact hits, joins, rejected candidates, new work per miss,
  bytes retained and allocated, first movement, holds, distance, last
  arrival, total cycles and frame p95, p99 and maximum. Use balanced
  launches with diagnostics off for timing. Require deterministic
  replay across peers and preserve existing warm allocation gates.
- Run the [repository checks](../../AGENTS.md#testing-workflow) for both
  profiles and Windows/Linux replays. Verify cold restore without
  serializing caches or proof handles. Update the owning guides and
  migration notes for any accepted behavior change. Leave unsuccessful
  prototypes out of production.
- Record which workloads justify maintenance, joining or shared storage,
  including rejected alternatives. Give R6 measured reuse after edits,
  candidate retention limits and the cost of fresh rebuilding. Repair
  on demand must still beat a shared rebuild and preserve fresh-search
  guarantees.
