# Deterministic Multi-Origin Guide Acquisition

**M3 experiments complete. Review before M4 and M5.** Follows
[cache verification](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#c6--verify-the-payoff-and-hand-off-to-r6).

Can a host send 100 walkers around a wall in actor order and pay for
one reverse Flow search, even when the nearest walker asks first?
Start with compatible Scheduled requests. Keep one order and one
independently usable result per walker. Give [R6](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication)
the best verified shared rebuild to compare with repair.

## What the host should be able to do

An RTS squad gets one rally order. A horde chases the same moving player
without forming a squad. Both hosts should be able to submit ordinary Flow
requests in a stable order without estimating who has the most expensive
route. A wall or a toll can make the closest walker the most expensive.

- **Guide acquisition** can share work across compatible requests in one
  world. A group ID is neither required nor sufficient. A swimmer and a
  walker in the same squad can need different fields.
- **[Movement groups](../site/guides/NavSteering.md#movement-groups)** shape
  local movement and suggest offsets. Prewarming membership does not request
  a field. Keep the direct travel check before requesting guidance.
- **[Formation placement](2026-12-24-deterministic-formation-placement-plan.md)**
  owns any future promise of distinct places. Keep exact destinations and
  arrival regions intact, including when different places prevent sharing.

## Why investigate

| Existing control | What changed | What it tells us |
| --- | --- | --- |
| [#065, 100 walkers at a wall](done/benchmark-signal-evidence.md#trb-benchmark-065---repeated-solid-traversal-checks-across-a-requests) | Reversing serial Immediate requests raised builds from 1 to 31 and thread cycles from 430 million to 11,098 million on the optimized build. | Coverage order alone mattered. These calls never had pending peers. |
| [#061, 64 walkers at a gate](done/benchmark-signal-evidence.md#change-the-first-field) | With reversed starts and the opening at Z = 5, scheduling a known expensive origin first cut builds from 8 to 1. First movement shifted from frames 19–171 to 25–30. | The last walker started much sooner. The first waited six more frames. |
| [Same gate, whole trip](done/benchmark-signal-evidence.md#what-the-crowd-costs) | Last arrival improved from frame 344 to 208, but frame p99 rose from 1.68 to 3.30 ms. | Measure how many actors begin moving together and what they cost after checkout. |

Today the [scheduler](../../src/Trailblazer/Pathing/Search/Guide/NavigationGuideScheduler.cs)
freezes contiguous compatible requests. The oldest build stops at its
own coverage threshold. Followers prove their endpoints separately and
can use the immutable field if covered. The oldest remaining uncovered
request can start another build. [Priming a covering field](../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow)
is a useful control when the host already knows an expensive origin.
Increasing everyone's margin also increases everyone's requirement.

## M1 — Account for the work and the wait

On `8213edac` the scheduler already sees all 100 wall orders together.
In reverse order it built 31 fields. A single covering search could avoid
**96.7% of the edge work**. The [measurements](#m1-measurements) also
show two costs that remain even with one search.

- **Repeated admission.** The same ticket proved its endpoints up to
  31 times. A separate limit remained even with a warm covering field.
  At one endpoint candidate per frame, 1,000 identical orders took
  2,015 frames to complete.
- **Crowd movement.** On both reversed grouped gates, priming delayed
  the first departure by six or seven frames and brought the last
  arrival forward by 154 or 186 frames. Total CPU cycles rose.
  Both primed Navigator crowds peaked after the last departure.

## M2 — Continue one spatial Flow search

The [combined trial](#m2-measurements) delivered the first result on
the same frame in every Scheduled Flow wave from M1. At the reversed
wall the last walker got a usable lease on frame 6,394 instead of
37,021. Repeated publication now consumes 99% of the node credits there.

**M2 design.** Start the oldest request immediately
after freezing the cohort. Publish its ordinary immutable result and
serve covered followers in order. Keep two things privately until the
next eligible build.

- **Per pending ticket**, keep successful admission evidence after a
  coverage miss. Include both resolved endpoints, medium, policy, original
  dependency order, world evidence and actual admission charges. Recheck
  ownership and currency. Certify against each new payload and pay for
  any separate proof as today. Each ticket still proves its own start.
- **Per search workspace**, keep the heap, slot index, records, settled
  order, reverse traversal evidence and cumulative integration charges.
  Stop [after a complete cost layer](../../src/Trailblazer/Pathing/Search/Flow/NavigationFlowFieldWork.cs),
  before counting transitions. Finalize the current answer independently.
  Keep the frontier private. The old lease must need none of this storage.

The next oldest uncovered request still tries ordinary checkout and
reservation. On a miss, resume only inside that frozen cohort on the same
graph, world sequence, intact workspace and [full resolved key](../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadKey.cs).
Repeat component checks. If the start already settled, compute its own
inclusive margin immediately. Otherwise let the search reach it. A missing
start in a partial field proves nothing. Keep ordinary acquisition when
reuse cannot be proved, including when [#066](benchmark-signal-hardening-backlog.md#trb-benchmark-066---moving-flow-field-sort-arrays)
has repurposed settled slots. A cache hit alone supplies no frontier.

**Keep two accounts.** Charge physical frame work once, including copying
evidence. A promoted builder must afford its own admission, the entire
integration through its cutoff and its own finalization. Exclude earlier
publications and other starts' charges. Covered followers keep checkout
rules. Never reset a failed budget. Preserve first-touch dependency order
before certification capture or sorting can change lookup costs. Merge
only search evidence into the next builder's private admission evidence.

This is a feasibility result. No runtime or host contract changed.
The [current scheduler](../site/guides/Pathing.md#ordering-capacity-and-latency)
repeats endpoint admission after a follower coverage miss. A Navigator's
direct check stays complete. Review retained state, capacity and any
change in delivery order before adopting the new design.

## M3 — Let ready walkers leave safely

**Keep every ordinary cutoff and share the first field’s rows.** In
[the trial](#m3-measurements) one reverse search produced 31 immutable
fields for 100 walkers. The first result arrived on frame 919
and the last on 1,318. Waiting for just one larger answer changed
what a walker could afford to sample and which edits could stop it.

Carry these rules into the next review.

- Keep M2's private continuation, per-ticket admission and ordered
  fan-out. Publish at the oldest uncovered walker's own complete cost
  layer, including its margin. Keep the first excluded cost and dependency
  stamp for that answer. Serve covered followers in submission order.
  Let them pass uncovered peers. A later failure must leave earlier
  results usable.
- For eligible spatial Flow fields without transitions, share only the
  first immutable row array. Build a private tail and **one complete
  address index per answer**. Each lease can outlive the search and all
  other leases. Avoid chains of earlier fields. Preserve the ordinary
  transition path and any case whose order, budget or ownership is uncertain.
- Keep ordinary acquisition available under pressure. The experiment
  [found a capacity race](#keep-early-results-independent). It checked
  headroom at cohort freeze. That alone cannot guarantee space later.

No runtime change yet. The [scheduler test](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
pins early delivery and the difference between an existing and a fresh
lease at the same position.

## M4 — Decide what a host needs to submit

Start with M3's ordinary publications. Prove bounded ownership before
choosing an API or integrating the optimization.

- Put retained state on the owning ticket and workspace. Account for
  evidence, graph references, pinned rows and ordinals, array headers,
  combined indexes and merge scratch, including the cost to unsplit
  fields. Measure the default settings as well as fully provisioned
  waves. Prefer falling back to a new build over denying an ordinary
  request to keep optional state.
- Test competing Immediate leases and new submissions **after** freeze.
  Fill the last free slots with and without headroom for separate proofs.
  Replay the slow collector, eviction, one slot, one operation and
  disabled caching. Check cancellation of each role, publication and
  raw-world races, single transfer, reset, reuse, disposal and cold
  restore. Cancel immediately before and after the new completion step.
  Verify actual release of every pin and graph reference.
- Bound evidence merges, row checks and index writes across frames.
  Preserve cold affordability, exact and one-below work limits, and
  [#066's storage reuse](benchmark-signal-hardening-backlog.md#trb-benchmark-066---moving-flow-field-sort-arrays).
  Compare repeated samples, held fields and first use. Include actions,
  mixed Solid / Gas / Liquid targets and goal regions before extending
  eligibility. Keep ordinary checkout available without a live frontier.

Use public calls from outside the assembly. Start with ordinary
`context.Guides.Schedule` calls and independent Navigator treks.
Compare with an explicit ordered batch only where knowing the origins
up front changes what the service can do. A synchronous
`RequestFlowField` must return before the next serial call exists.
Keep that path synchronous and measure its warm cost separately.

For a batch prototype, show the entire host loop for a rally and a
retargeted pursuit. Specify ownership of input storage, per-member
admission failures, insufficient capacity, result ordering, cancellation
and disposal. Compare the host code with [priming](../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow).
Keep independent steering and group membership optional. Add a public
operation only if it removes meaningful host work or unlocks measured
savings unavailable through existing calls.

## M5 — Check parity and algorithm boundaries

- **Spatial A*.** Preserve exact-request sharing. Compare destination-side
  work only if it can preserve independent cost, tie order, search failures,
  dependencies and work limits. Replay [C4's counterexamples](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#what-defeated-the-shortcuts).
  Never substitute Flow for a requested A* route.
- **[Planar Flow](../site/guides/Pathing.md#planar-scheduling-rules).**
  Today the result follows a selected route. Compare retaining the live
  reverse search and extracting separate routes with a shared field.
  Test top-down circle sweeps and side-view support, capsule profiles,
  ordered actions and landings. Charge each route extraction. Preserve
  final-release behavior unless measured reuse warrants a separate change.
- Compare all modes through direct calls and composed controllers. Share
  compatible scheduling and lifetime rules. Keep native proofs and route
  representations where their contracts differ. Record the reason and
  reopening condition for each rejected approach.

## M6 — Verify the whole crowd

Compare the selected implementation with M1 at 1, 2, 10, 64, 100, 500
and 1,000 actors. Scale further within stated capacities. Include sparse
and dense maps, rectangular and both hex orientations, mixed profiles,
seams, blocked starts, narrow gates, moving targets and unrelated traffic.
Run constrained capacities separately from configurations that fit the
whole wave. Include zero and default local forces and host-vetoed steps.

For R6, warm the gate, publish a blocker on the shared route and reissue
the same orders from both sides of it. Compare a cold world on the new
graph with reacquisition while stale leases are held, then released.
Repeat with an unrelated edit. Record how many requests actually need
a rebuild and the frames until those walkers resume moving.

Report builds, node and edge credits, failures, first/median/last motion,
holds, recovery waits, last arrival, total cycles, frame p95/p99/max,
allocations and peak retained storage. Use balanced launches, include
submission and any priming, and compare complete fixed frames. Require
stable replay for each submission order across peers. Compare trajectories
between variants separately from replay, including detours and spacing.

Run the [repository matrix](../../AGENTS.md#testing-workflow) in both
profiles on Windows and Linux. Preserve warm allocation gates. Document
the accepted behavior, remaining differences, upgrade implications and
host examples in the owning guides. Remove unsuccessful prototypes.
Give R6 the measured shared rebuild after publication and formation
placement the cost of shared goals versus distinct destinations.

## M1 measurements

### Separate readiness from movement

Repeat [C6's line](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#a-thousand-orders)
with 1,000 identical Scheduled orders from X = 1 to 11. Hold results
until all are ready, sample or read the first step, release and repeat.
Allow 1,024 tickets, 16 MiB of descriptors and 1,024 leases. Use one
workspace, 128 entries, 64 queue operations and the default frame limits
apart from the column varied below. Frames start at one. These are
ticket completion ranks, before any actor moves.

| Endpoint candidates per frame | First | 500th | 950th | Last | Most ready in one frame |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 17 | 1,015 | 1,915 | 2,015 | 1 |
| 8 | 16 | 140 | 253 | 265 | 4 |
| 16 | 16 | 78 | 134 | 141 | 9 |
| 31 | 16 | 48 | 77 | 81 | 16 |
| 32, 33, 40, 64, 128, 1,024 | 16 | 47 | 76 | 79 | 16 |

Cold A* expanded 11 nodes and evaluated 63 edges. Flow needed 21 and
171. Both built once with 999 followers. Warm waves hit once with no
expansions. All four runs had the same readiness distribution at each
allowance. A single request took two frames at one candidate and one
frame at two or more.

The first 15 frames went to scanning the queue. The first endpoint
check ran on frame 16. Every wave used 2,000 candidates. Even with ample
candidates, 1,000 queue inspections, a boundary check and at least four
operations per ticket (activate, admit, search and publish) require
at least 79 frames. At 1,024 candidates, raising only operations to
128 / 256 / 1,024 gave 40 / 20 / 5 frames and peaks of 32 / 64 / 256
ready at once. Cleanup can continue after readiness.

The crossover depends on the inputs. C6's fractional starts needed
2,992 candidates. Flow still built once but took 110 frames at 32
candidates and 79 at 64. A* built 1,000 times. Disjoint orders also
built 1,000 times per wave for each algorithm. Keep these controls
when measuring any new per-origin bookkeeping.

### Count repeated work within a cohort

Repeat [the gate and wall](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#replay-the-gate-and-wall)
with 64 and 100 callers respectively. Run Immediate serially, pump
one Scheduled ticket to completion at a time, then submit the entire
wave before the first step. Use public graph queries without a direct
travel check. After `Simulate`, take ready tickets in submission order,
sample once at the origin, dispose and call `LateSimulate`. Record the
first sample on that frame. Immediate callers sample on return.

Keep C6's budgets, 64 rays, one workspace and 128 cache entries.
Serial uses eight tickets, 64 KiB of descriptors and eight active
leases. Give waves 128 tickets, 16 MiB and 128 leases. Start with one
endpoint candidate, 8,192 lookups, 256 nodes, 256 edges, 64 connection
legs and 64 operations per frame. Repeat waves at 1,024 candidates.
Cross the ten order patterns below with cold, partial and covering
cache states in the three modes plus the higher wave allowance. Add the
A* and zero-ray controls. All 252 cases completed (16,668 orders).

| Cold Flow order | Builds, all three modes | Wave follower misses | Serial Scheduled last | Wave first / median / last | Wave last at 1,024 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Gate, actor order | 2 | 1 | 171 | 24 / 86 / 173 | 49 |
| Gate, reversed | 8 | 126 | 281 | 18 / 244 / 527 | 168 |
| Gate, covering first | 1 | 0 | 150 | 25 / 87 / 150 | 27 |
| Wall, actor order | 1 | 0 | 1,279 | 1,082 / 1,180 / 1,279 | 1,087 |
| Wall, reversed | 31 | 1,500 | 34,050 | 1,020 / 19,667 / 37,021 | 33,950 |
| Wall, covering first | 1 | 0 | 1,279 | 1,082 / 1,180 / 1,279 | 1,087 |

Move only (1, 9) at the gate or (2, 2) at the wall to the front of the
reversed list. This uses hindsight. The first sample costs another seven
or 62 frames. A single covering caller took 24 or 1,081 frames.
Also run one near caller at the partial primer origin below. Repeating
the covering origin for the entire wave matched covering-first results.
The permutation `37 × i mod count` also started at index zero and
matched actor order on builds and last frames at one candidate.

Each cold reversed wave formed **one** frozen cohort. Every earlier
cutoff matched the corresponding prefix signature in the last build.
Hash ordered X/Z, whole integration cost and cumulative edge count at
each settlement. These checks compare search work on the two flat maps.
The first excluded cost advanced from 13 to 20 at the gate and from
205 to 235 at the wall, by one per build. The following estimates use
the observed covering build once. They exclude the overhead of tracking
additional origins and publishing intermediate answers.

| Reversed → covering first | Gate | Wall |
| --- | ---: | ---: |
| Settled states | 1,674 → 244 | 299,925 → 9,895 |
| Evaluated edges | 35,793 → 5,168 | 7,049,028 → 232,278 |
| Admission attempts | 190 → 64 | 1,600 → 100 |
| Endpoint candidates | 380 → 128 | 3,200 → 200 |
| Frame node credits | 8,201 → 976 | 1,490,315 → 39,580 |

The [diagnostics](../../src/Trailblazer/Pathing/Search/NavigationAcquisitionDiagnostics.cs)
count a completed attempt even when an uncovered follower stays pending.
A wall ticket went through admission **31 times**. The scheduler checked
both endpoints on each attempt. Serial requests missed no shared
checkouts because they had no peers. This explains why batching the
same searches can take longer.

Node credits include workspace clearing and three further passes per
settled state for transition counting, replay and payload construction.
In the covering wall run, admission started on frame 2, search on 3,
transition counting on 910, row copying on 987 and sorting on 1,025.
The field published and the first caller sampled on 1,082. Stage
boundaries can share a frame. All 44 detailed traces matched the clean
runs on sample hashes and work charges. Every Scheduled success transferred on
its publication frame.

### Try to break sharing

- Prime a partial field synchronously from (8, 5) or (26, 8) and
  dispose it. In reverse order the gate still built eight fields. The
  wall hit once and built 30 more, with all 1,500 follower misses.
  Priming the covering origin instead gave zero builds and 63 / 99
  followers. Last samples took 129 / 201 frames, or 6 / 8 at 1,024
  candidates. These counts exclude priming.
- Alternate the near and covering starts, near first. Two builds
  caused 32 / 50 misses. Even with the near field cached those misses
  repeated. Identical starts still need independent results.
- Change only the middle reversed order's target by −1 X. The gate
  split into 32 / 1 / 31 tickets. The unrelated order first ran on
  frame 358 and finished on 369. The wall split 50 / 1 / 49 and that
  order waited until 30,760, finishing on 31,830. Alternating the two
  targets eliminated fan-out entirely. Preserve both FIFO boundaries
  and later cache reuse.
- Ordinary A* repeated C6's 64 / 100 builds and 22,240 / 3,067,262
  edges in all three modes. At zero gate rays it used 8,721 edges.
  Flow still used 10,216. Immediate calls returned before any future
  origin was observable. Combining those orders would need advance
  knowledge from the host.

### Measure the whole trip

Repeat [#061](done/benchmark-signal-evidence.md#where-the-frames-went) on
both openings at 32 Hz, 64 walkers, 64 rays, default local forces,
Fast at four units/s, zero gravity, accepted motion and no contact solver.
Compare standalone spatial steering plus motor with the same two
Navigator modules. Use 64 tickets, 1 MiB of descriptors, eight query
workspaces, 128 Flow entries / 32 MiB, 128 active leases / 96 MiB and
1,024 endpoint candidates. Other frame limits match the direct probe.
Check every accepted segment against both posts.

**Prime** schedules one extra public Flow ticket from (1, 9) at Z = 5
or (1, 2) at Z = 6 before submitting any actors. Allow 65 tickets and
include that work. It gets its own turn ahead of the Navigator cohort.
Actors still try direct travel first. Eight started directly at Z = 5
and one at Z = 6, leaving 56 or 63 initial graph requests. This is why
the reversed gate above had 126 follower misses and the walkers had 120.

| Opening and order | Builds / misses | First motion, earliest / median / latest | Peak starts in 1 / 4 frames | Later waits, grouped / ungrouped | Last arrival, grouped / ungrouped |
| --- | ---: | ---: | ---: | ---: | ---: |
| 5 forward | 2 / 1 | 25 / 27 / 53 | 16 / 48 | 228 / 81 | 221 / 215 |
| 5 forward, prime | 1 / 0 | 25 / 27 / 30 | 15 / 47 | 189 / 63 | 195 / 229 |
| 5 reversed | 8 / 120 | 19 / 42.5 / 171 | 13 / 25 | 2,896 / 1,650 | 362 / 350 |
| 5 reversed, prime | 1 / 0 | 25 / 27 / 30 | 14 / 48 | 168 / 108 | 208 / 229 |
| 6 forward | 1 / 0 | 26 / 28 / 31 | 13 / 45 | 6 / 3 | 183 / 227 |
| 6 forward, prime | 1 / 0 | 25 / 27 / 30 | 11 / 44 | 6 / 6 | 180 / 217 |
| 6 reversed | 9 / 172 | 18 / 69 / 188 | 6 / 17 | 212 / 154 | 376 / 369 |
| 6 reversed, prime | 1 / 0 | 25 / 27 / 30 | 12 / 44 | 6 / 6 | 190 / 233 |

The last two columns compare the same crowd with and without a group.
Count the first nonzero committed step per walker. Later waits are
actor-frames awaiting guidance after first obtaining a guide or direct
leg. At Z = 5 reversed, priming increased grouped wait episodes from
37 to 56 but shortened the longest from 136 frames to three. At the same
gate in forward ungrouped travel, last arrival slipped by 14 frames.

On separate unprimed trips, push everyone +⅛ X on frame 4 or change the
target from (16, 5) to (16, 6) before frame 5. All 64 original checkouts
in each push case saw moved feet. Exclude the push from first motion.
Each retarget cancelled all 64 pending tickets and submitted 64 replacements.
The reversed Z = 6 grouped retarget took 2,517 later waiting frames
and finished on 388. Across 32 paired scenarios, standalone and Navigator
matched on departure histograms, XZ trajectory hashes, waits, counters
and arrival frames. All 4,096 walkers arrived without stuck retries.

### Separate search cost from crowd work

On Windows x64 .NET 10 Release use `UseLocalLsfStack=true` and the
[CI pins](../../.github/workflows/build-and-test.yml) at `8213edac`
(Chronicler `9cf9296f`, FixedMathSharp `f038d792`, SwiftCollections
`a2e6b27f`, GridForge `7efa4337`, Gravitas `8948e50b`).
Use disposable hosts and separate traces from timing. Record cohort
membership, activation, admission, field cutoff, copying, publication,
transfer and first sample. Compare against unmodified binaries using
the scheduler counters and raw costs and targets. For timing, disable
tiering and concurrent GC. Pin the direct host to logical CPU 2 and the
moving host to 4. Warm each scenario once per launch. Reverse the initial
order on the second launch and alternate order within launches.

For the direct timing subset, take four measured passes per case from
submission through polling, sample and disposal. Median million thread cycles for
reversed → covering first at one candidate were **57.9 → 10.0** at
the gate and **11,443 → 401** at the wall in one Scheduled wave.
The serial Scheduled wall took 11,266 → 395 and Immediate 10,968 → 372.
One Scheduled covering request alone took 371. Absolute wall frame
maxima were noisy (7–92 ms reversed). Use work counts for repeatability.

For ordinary and primed trips take six passes per case. Include the
primer when present and submission in trip totals. Split each fixed frame into context simulation
(including primer collection), all actor prepares and commits, and late
simulation. Use the median of each run's nearest-rank frame p99 and max.
Times below are milliseconds on reversed Navigator trips.

| Opening | Primer | Context total | Actor total | Trip total | Busiest departure frame | Frame p99 / max |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 5 grouped | No | 23.8 | 229.2 | 253.6 | 1.28 | 1.79 / 1.91 |
| 5 grouped | Yes | 9.5 | 277.6 | 287.3 | 1.70 | 2.87 / 3.66 |
| 6 grouped | No | 24.8 | 199.5 | 224.2 | 1.04 | 1.36 / 1.65 |
| 6 grouped | Yes | 7.0 | 251.4 | 258.5 | 1.07 | 2.48 / 2.67 |
| 5 ungrouped | No | 23.7 | 127.7 | 151.4 | 0.74 | 1.01 / 1.34 |
| 5 ungrouped | Yes | 8.6 | 122.2 | 130.8 | 0.96 | 1.44 / 1.56 |
| 6 ungrouped | No | 24.1 | 128.2 | 152.2 | 0.87 | 0.90 / 0.94 |
| 6 ungrouped | Yes | 6.9 | 127.2 | 134.3 | 0.82 | 1.23 / 1.34 |

Priming raised peak simultaneous movement from 52 / 51 to 64 in the
two reversed grouped cases. Every primed grouped Navigator run
peaked **after** its final departure. At Z = 5 it peaked on frame 57
in five of six runs. Standalone grouped p99 also rose, from 1.67 to
2.69 ms and 1.25 to 2.23 ms. Median grouped Navigator trip cycles rose
from 906 to 1,028 million and from 805 to 922 million. The actors
followed different trajectories. Measure acquisition and whole-trip
changes separately when comparing M2 with this baseline.

### Vary the pace without changing the scheduler

On the two reversed grouped gates, change only the endpoint allowance.
The pairs below are Z = 5 / Z = 6. Each primed trip still built one
field. All start and arrival frames repeated between hosts.

| Candidates | Last first motion, primed | Last arrival, primed | Last arrival, unprimed |
| ---: | ---: | ---: | ---: |
| 1 | 251 / 279 | 860 / 484 | 1,271 / 1,283 |
| 4 | 80 / 87 | 329 / 260 | 555 / 577 |
| 8 | 52 / 56 | 212 / 211 | 420 / 468 |
| 16 | 38 / 40 | 196 / 200 | 389 / 416 |
| 32 | 31 / 32 | 181 / 194 | 368 / 388 |
| 1,024 | 30 / 30 | 208 / 190 | 362 / 376 |

The initial 1,024-frame observation window missed late arrivals at
one candidate. Extending it to 8,192 confirmed completion. At Z = 5
even the primed case accumulated 14,947 later waiting frames at one
candidate. Lowering this shared limit also slows recovery.

At eight candidates the first Z = 5 timing series had p99 outliers up
to 19.2 ms. Repeat the four higher allowances in opposite orders with
four primed passes per launch. Median p99 was 2.41 / 2.23 ms at eight,
2.60 / 2.28 at 16, 3.09 / 2.93 at 32 and 2.88 / 2.54 at 1,024.
One repeat at 32 still hit 18.5 ms at Z = 6. Keep 16 as a pacing
control. The two openings favor different arrival schedules and the
timing spread rules out a universal tuning claim.

## M2 measurements

### Separate admission from integration

Use [M1's direct waves](#count-repeated-work-within-a-cohort) on
`8213edac` and the same pinned sibling sources. In disposable Release
copies, change only spatial Scheduled Flow. Freeze and visit the same
tickets. Keep ordinary reservation, checkout, publication, sampling and
release at **every** original cutoff. Try retaining admission after a
follower miss, resuming integration on the next build, then both. The
last row also retains both but admits everyone before searching.

| Reversed cold wave | Gate at 1 candidate, first / 32nd / last | Wall at 1 candidate, first / 50th / last | Last at 1,024 candidates, gate / wall |
| --- | ---: | ---: | ---: |
| Existing scheduler | 18 / 229 / 527 | 1,020 / 19,655 / 37,021 | 168 / 33,950 |
| Admission only | 18 / 162 / 290 | 1,020 / 17,462 / 34,142 | 168 / 33,950 |
| Continuation only | 18 / 215 / 406 | 1,020 / 5,989 / 9,273 | 47 / 6,202 |
| Both, oldest first | **18 / 148 / 169** | **1,020 / 3,796 / 6,394** | **47 / 6,202** |
| Both, everyone up front | 144 / 153 / 174 | 1,218 / 3,803 / 6,401 | 49 / 6,205 |

At one endpoint candidate per frame, the first node work moved from
frame 3 to 129 / 201 with up-front admission. Even a warm gate delayed
its first sample from 3 to 129. On [1,000 identical tickets](#separate-readiness-from-movement),
both cold and warm, oldest first preserved frames 17–2,015. Up front
gave 2,015–2,077. At 1,024 candidates the ranges were 16–79 and 47–110.
An early version of that control leaked admission graph leases and failed
the second wave. Disposing each resolved query immediately after copying
its evidence fixed the repeat.

**Both, oldest first** matched M1's first sample in all 121 Scheduled
Flow waves. Of 7,960 samples, 1,421 came earlier and 6,539 tied. No pair
reversed strict readiness order. Compared whole integration cost and
raw first target X/Z. These flat maps do not test fractional cost ties.
Every ticket still needed independent checkout. At one candidate the
peak number ready together rose from one to five at the gate and three
at the wall.

| Work at one candidate, existing → both | Gate | Wall |
| --- | ---: | ---: |
| Endpoint candidates | 380 → 128 | 3,200 → 200 |
| Settled states | 1,674 → 244 | 299,925 → 9,895 |
| Evaluated edges | 35,793 → 5,168 | 7,049,028 → 232,278 |
| Frame node credits | 8,201 → 5,266 | 1,490,315 → 909,670 |
| Frame lookups including restores | 45,272 → 44,803 | 14,246,295 → 14,244,975 |
| Median thread cycles, millions | 59.4 → 14.1 | 11,762 → 1,367 |
| Allocated bytes per wave | 163,208 → 191,488 | 22,867,928 → 22,940,952 |

**One search still paid for eight or 31 publications.** The wall spent
899,775 node credits on three finalization passes over 299,925 rows.
A covering start first took 1,279 frames, 39,580 node credits and about
416 million cycles on the baseline. It delayed the first sample by
62 frames. Test fewer publications before tuning individual lookups.

Windows .NET 10 x64, tiering and concurrent GC off. Time from submission
through the last late step without tracing. Pin to logical CPU 2, warm
once per launch and reverse launch and case order for four observations
per variant. The prototype allocated ticket records, dependency arrays
and a second dependency workspace. The warm gate hit took 2.54 vs 2.55
million cycles and 23,072 vs 23,584 B. Treat timings as directional.
These disposable single-world trials did not enforce a retained-byte
limit on the new state or slice every capture. They establish feasibility,
not a production capacity or latency guarantee.

### Prove each caller can afford its answer

Use a Solid corridor X = 0…10, destination 0, a unit toll at X = 2,
radius ¼, height 1. Schedule X = 3 then 8. Costs are 4 and 9. The
combined trial delivered on frames 2 and 4 instead of 2 and 6, with
9 expansions and 65 edges instead of 13 and 90. Far first gave 2 and
4 in both. In the combined near-first run 106 new query lookups plus
four frame credits for restoring evidence gave 110 physical lookups.
The far builder still needed its full 9 nodes, 65 edges and 79 lookups.
One below any limit failed only that builder. Shifting its start by
¼ cell raised the lookup requirement to 80. Shifting only the near
start left it at 79.

- **Inclusive margin.** Add a branch beside X = 3. Margin ½ or one
  raw unit below 1 stopped at four states. Margin 1 settled both cost-5
  ties. On the line, a second start already settled at cost 5 still
  needed cost 6 with margin 1. Check [coverage](../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.Coverage.cs)
  before waiting for another heap pop.
- **Failure after delivery.** With transitions enabled, a disconnected
  X = 12 required draining all 11 reachable states for `NoPath`.
  A high toll at X = 6 overflowed during continuation. A separate
  oversized margin overflowed at checkout on a complete field. All
  preserved the earlier success. With the disconnected start first,
  draining the frontier left a complete cached field for the near
  walker. Replacing X = 6 with an action from 7 to 5 allowed completion
  and a next sample toward 4.
- **Dependency order.** Extend the line to X = 200. Start at 3, 65 and
  128. The leases carried pages 0, then 0–1, then 0–2. Frames 2 / 10 / 18
  became 2 / 7 / 10. The last needed 2,968 lookups, or 2,969 with
  its own quarter-cell shift. Capture the original page order before
  sorting a private proof, even if the set of pages would be identical.

Each of the three oldest-first variants matched the baseline outcomes in
349 corridor cases and 940 multi-page cases. Compare status, cost, sample,
action completion where present and page IDs in the second suite. Vary
order, warm starts, duplicates, exact and one-below work limits. Include
small slices and cancellation in the first suite. Check single transfer
and drain. A result delivered earlier can beat a later cancellation.
These cases do not establish equivalence for every cancellation frame.

### Find outstanding origins

Replay the 39 reversed cutoffs with real state keys, whole costs and
zero margin. Mask a complete workspace by settled cost. Its hash table
can be denser than a live prefix. A stable scan of live tickets at each
cutoff took 190 / 1,600 probes and 280 / 424 B at the gate / wall.
Indexing unresolved states after the first pass with a `SwiftDictionary`
sized for twice the ticket count and duplicate links cost 3,472 / 6,688 B.
Median classification times were 1.88 / 14.35 µs for
scanning and 2.15 / 7.26 µs for indexing. Skip every third ticket and
the wall times nearly tied. On a synthetic line with 1,000 starts in
ascending cost order, one per layer, the scan grew to 500,500 probes.
Indexing cut the time from 4,233 µs to 40 µs.

With only a first and a final publication, scan once, then check each
survivor once in FIFO order. Pause at the first uncovered origin and
continue until it qualifies. This took 104 / 199 probes and 0.94 / 1.81 µs
in the model. It defers intermediate answers. These eight warmed batches
on CPU 4 measured classification alone, excluding admission, expansion
and delivery. Compare actual publication schedules in M3.

### When earlier guidance changes travel

Repeat [M1's 64 trips](#measure-the-whole-trip) with both changes.
All 4,096 walkers arrived. No segment crossed a post and no stuck retry
fired. Position hashes repeated and agreed between standalone steering
and Navigator. First motion per crowd stayed fixed. The last walker
started earlier in 36 trips and tied in 28. Last arrival improved in
30, tied in 28 and slipped in six.

| Reversed grouped Navigator | First / last start | Last arrival | Later waiting frames | Trip cycles, millions | Frame p99, ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| Z = 5 | 19 / 171 → 19 / 50 | 362 → 225 | 2,896 → 241 | 938 → 917 | 3.50 → 2.80 |
| Z = 6 | 18 / 188 → 18 / 54 | 376 → 215 | 212 → 23 | 843 → 877 | 2.93 → 3.40 |

Six timed trips per variant across two opposite-order launches on CPU 4.
Median allocations rose by 118,872 / 111,480 B. At Z = 6 the slowest
frames were dominated by actor work. Combined p99 varied from 2.39 to
14.11 ms. Do not infer smoother frames from faster acquisition.

All six later finishes came from the forward, ungrouped Z = 5 gate in
both hosts. The ordinary order slipped 14 frames, the push three and
the retarget five. Only the last departure changed in the ordinary run.
The walker from (1, 9) started on 33 instead of 53, waited on frames
97–99 and 132–134 and travelled about 22.41 units instead of 20.11.
It reached the gate centerline on 167 instead of 156 and arrived on
229 instead of 215. With local forces off it followed a 19-unit route
in both and improved from 205 to 185. Keep this travel control alongside
the reversed gates. Leave local behavior and host pacing unchanged.

## M3 measurements

Repeat [M1's Scheduled waves](#count-repeated-work-within-a-cohort)
and [M2's continuation](#m2-measurements) in disposable builds of
`7f3949b1` with the [same pins](#separate-search-cost-from-crowd-work).
Use one endpoint candidate per frame, cold reversed starts, zero margin
and Solid travel without transitions. Numbers are **ticket completion
frames** at ranks 1 / 32 / 64 or 1 / 50 / 100. No priming or host sorting.

| Publication rule | Fields, gate / wall | Gate | Wall |
| --- | ---: | ---: | ---: |
| M2 at each oldest uncovered origin | 8 / 31 | 18 / 148 / 169 | 1,020 / 3,796 / 6,394 |
| Same cutoffs, all four publication savings | 8 / 31 | 17 / 145 / 155 | 919 / 1,232 / 1,318 |
| First, then next requested cutoff after ≥256 more edges or last survivor | 4 / 15 | 17 / 145 / 152 | 919 / 1,197 / 1,242 |
| First, then combine up to two requests for more coverage | 5 / 16 | 17 / 145 / 152 | 919 / 1,197 / 1,247 |
| First and final only | 2 / 2 | 17 / 148 / 150 | 919 / 1,174 / 1,177 |
| Admit everyone, then final only | 1 / 1 | 149 / 150 / 152 | 1,173 / 1,176 / 1,179 |

The last four trials used the same row optimization and scanned live
tickets in order. They tested successful waves only. Final-only delayed
the first answer by 132 / 254 frames. Keeping every cutoff with 1,024
candidates gave 16 / 23 / 33 and 918 / 1,040 / 1,126. Put one partial
primer start ahead of identical covering starts at one candidate. First
to last ran 13–151 at the gate and 919–1,177 at the wall. Put it last
and those ranges became 23–148 and 975–1,172.

### Why the field boundary matters

Even first plus final changed the contract for walkers in the middle.

- At the same start, a fresh lease on the final field exceeded the
  original minimum lookup budget for 18 of 40 gate followers tested
  and 40 of 99 at the wall. At (14, 6) three probes became twelve.
  Splitting the wall lookup into two binary searches increased probes
  for 3,688 rows and reduced them for 3,600. Preserve the order used by
  [sampling](../../src/Trailblazer/Pathing/Search/Flow/NavigationSelectedEdgeProgressWork.cs).
- Extend the X = 0–200 line at Z = 1 with a unit toll at 2 and a spur
  from X = 72 through Z = 3. Send 3, 71, 135, 3 to 0. Move the second
  walker to the spur tip. Its own field required local recovery and stayed
  current after editing X = 132. A combined final field steered it to
  (72, 2) and went stale on that edit.
- In 940 multi-page cases, 76 changed only dependency pages and 24
  also let a projected start bypass its cold lookup limit. For 3, 65,
  128 + ¼ toward 0, the last walker succeeded with 2,968 probes where
  [its own proof](#prove-each-caller-can-afford-its-answer) needed 2,969.
- Move the middle start to X = 17. With a spur at 4 or 72 it needed
  seven probes instead of five. Limits of five and six on both maps
  account for the four changed outcomes in 528 sample-budget checks.

With every cutoff preserved, all 39 fields matched M2's rows, costs,
selected edges, lookup order and frontier for all 164 assignments.
Against the unmodified scheduler, lease behavior matched in 192 held
cases, 528 sampling checks and 940 multi-page cases.
Eight tickets in six of [349 corridor cases](#prove-each-caller-can-afford-its-answer)
finished before cancellation at frame 95 or 100. The remaining outcomes
matched.

### Spend less per publication

Each change below includes the preceding ones. The wall still settled
9,895 states and evaluated 232,278 edges.

1. Skip counting and replaying transition instructions when the query
   excludes them. Last ticket on frame 4,052.
2. Verify canonical cost, address and medium order while writing rows.
   Skip sorting by cost when already ordered. Frame 3,162.
3. Copy the preceding rows, sort the new address ordinals and merge
   backwards into a complete index under lookup slices. Frame 2,395.
4. Keep the first immutable array. Write just the tail beyond that
   first cutoff for each subsequent field. Frame 1,318. This rebuilt
   some tail rows while keeping a single shared array alive.

The shortcut required remaining lookup credit after dependency sorting
of at least `6 × N × (floor(log2 N) + 1)` for N rows, an upper bound for
two original heap sorts with at most three sifts per row and two probes
per level. Use ordinary metered work when tight or out of order. Keep
the logical field charge even when sharing. The prototype required at
least one spare 72 B row for 32 B of extra layout. When adding evidence
might overflow, check distinct keys under lookup slices. Two actions
(7 → 5, 66 → 64) fit four component slots this way. Expansion fell from
204 to 134, matching eight slots, with independent action completion.

At the wall, total node credits fell from 909,670 to 30,520. New rows
fell from 299,925 to 20,625. Counting 72 B per written row and 4 B per
ordinal, array contents fell from 22,794,300 to 2,684,700 B across all
fields. At the gate the same measures were 5,266 → 735 credits,
1,674 → 491 rows and 127,224 → 42,048 B. Across all 121 direct waves,
4,488 tickets finished earlier and 3,472 tied M2. No strictly ordered
pair reversed. Costs and first targets agreed with M1.

### Keep early results independent

Schedule X = 3, 5, 9, 3 toward 0 with a unit toll at 2. Allow two
leases, one candidate, node and edge, eight lookups and 64 operations
per frame. Hold the first result for 40 frames after it finishes on 38.
The fourth finishes on 44. M2 tried to reserve the two remaining
results **during that same frame**, before the host could collect the
fourth. Both failed with `CapacityExceeded`. Ordinary acquisition had
enough time to collect it and serve both.

The prototype fell back unless the whole frozen cohort had room for
leases, worst-case payloads, proofs and scratch. This restored all six
differences in 463 lifecycle cases. All 1,485 turnover outcomes matched
the original scheduler, including 532 waves with capacity failures.
Of those 1,485 waves, 1,350 necessarily used ordinary acquisition.
Only 81 showed different work counts, all with a 928 B external lease
and enough remaining space for the cohort. This mostly tests fallback.

The lifecycle cases covered one slot, delayed polling, cancellation,
disposal, eviction, zero cache, one operation, world and map edits,
single transfer, drain and 18 cold JSON and MemoryPack intent replays.

**This guard is too conservative to ship.** It estimated 268,800 B of
scratch for three starts with the default 512 component and 512 page
slots, exceeding the 65,536 B descriptor ceiling. The scheduler test
allows 1 MiB to exercise the candidate. The experiment used one world
and checked space at freeze without reserving it against later arrivals.
Prove actual lifetime and accounting under competition in M4.

### Measure the cost beyond readiness

Compare instrumented M2 → shared rows in four alternating launches,
two warmed trials each, Windows x64 .NET 10 Release, tiering and
concurrent GC off. Use medians. Measure scheduler time inside the
`Advance` lock separately from the full frame. Skip row comparisons
only for identical immutable array references on otherwise compatible
fields. Keep full proof checks.

| Reversed cold wave | Million thread cycles | Allocated B | Cumulative lock, ms | Frame p99, ms |
| --- | ---: | ---: | ---: | ---: |
| Gate | 13.86 → 11.48 | 193,152 → 107,976 | 3.57 → 2.88 | 0.127 → 0.137 |
| Wall | 1,385 → 523 | 22,946,952 → 2,837,352 | 397 → 155 | 0.350 → 0.463 |

Six paired gate lock traces and eight wall traces. Median longest wall
hold fell from 4.60 to 3.76 ms, with an individual hold of 15.82 ms.
Warm gate waves allocated 23,584 B in both. Single warm hits used 368 B
in both and were too short for a reliable timing claim.

Sample cached, detached and reserved payload bytes plus retained proofs,
evidence scratch and the pinned first field at scheduler boundaries.
This estimate rose from 352,128 to 365,688 B at the gate and 1,549,880
to 2,266,640 B at the wall. It can count shared rows twice and omits
graph, ticket and transient storage. Wall proofs peaked at 99 × 400 B.
Validate real peak ownership separately from cumulative allocations.

In an isolated layout replay, 64-row pages reduced array storage across
31 wall fields from 2,686,248 to 2,018,936 B including headers.
Unmetered lookups in the final field along selected paths cost about
520 cycles each against 519 for shared first rows and 483 for flat
storage. Keep the simpler two arrays for evaluation. Measure repeated
public sampling before adoption.

Repeat [the moving gates](#when-earlier-guidance-changes-travel). All
4,096 walkers arrived without a post crossing or stuck retry. Replays
and both hosts agreed. Against M2, the last walker started earlier in
48 trips and tied in 16. The last arrival improved in 42, tied in 18
and slipped in four. Against M1 the split was 44 / 16 / 4.

| Reversed grouped Navigator | First / last start | Last arrival | Million trip cycles | Frame p99, ms |
| --- | ---: | ---: | ---: | ---: |
| Z = 5 | 19 / 50 → 18 / 36 | 225 → 198 | 893 → 971 | 2.44 → 3.02 |
| Z = 6 | 18 / 54 → 17 / 39 | 215 → 212 | 833 → 853 | 2.45 → 2.37 |

Peak starts stayed at 13 and six. At Z = 5 the reversed grouped push
slipped 16 frames and the retarget slipped 17 in both hosts. With local
forces off these finished 14 and 22 frames earlier. With 16 candidates
the push slipped 13 and the retarget improved 21. Keep both controls.
Earlier departures change who meets at the opening. Leave pacing and
local steering with their current owners.
