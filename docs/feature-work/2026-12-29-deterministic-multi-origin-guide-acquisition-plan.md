# Deterministic Multi-Origin Guide Acquisition

**M4 and M5 experiments complete.** Next, [M5B](#m5b--deterministic-scheduling-under-sustained-demand)
tests sustained demand before runtime integration and M6. Follows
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

**Keep [ordered requests](../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow)
and independent results.** The [public host trial](#m4-measurements)
needed no extra operation to share work. A wrapper around the same calls
bought no earlier delivery. An atomic group reservation would offer a
different guarantee. Reopen that option only if a host needs it enough
to withhold slots from other callers. Keep Immediate synchronous.

M4 favored [live capacity checks](#who-gets-the-last-lease), oldest-first
builds, early checkout for covered followers and independent cancellation.
Faster work can change who gets a lease on a particular frame. Require
identical outcomes on peers with the same build, settings and inputs.
The [burst](#m5b-burst-baseline) showed why availability checks alone
cannot guarantee progress. M5B will test how to serve accepted waiters
fairly when Immediate and Scheduled callers compete for returning capacity.

## M5 — Check parity and algorithm boundaries

- **Spatial Flow.** Carry forward M3's separate immutable publications,
  with [bounded evidence and no additional pin](#who-owns-the-saved-work).
  When uncertain, use ordinary admission, integration or publication.
- **Top-down and side-view Flow.** [Resume the reverse search](#m5-measurements)
  on demand, then extract and charge each selected route independently.
  Keep both modes' native geometry, action ordering and final release.
  Check every ticket's start before skipping a repeated mismatch. Bring
  the same early rejection and live capacity checks to all three modes.
- **A\*.** Keep exact-request sharing across modes. A common destination
  alone does not preserve origin-specific work, failure, ties or dependencies.
  [Reopen](#when-exact-sharing-matters) only with a proof of those properties
  and measured savings over exact sharing. Never silently choose Flow.

## M5B — Deterministic scheduling under sustained demand

**Can walkers start promptly while new orders keep arriving?** An RTS
player sends one scout, then two escorts, then ten reinforcements on
successive simulation frames. A horde is already pursuing a moving target.
A search slot may be busy for a few frames. A walker can keep a guide
for an entire journey. Treat these as different demands on the world.

Keep ordinary per-actor calls, independent leases and synchronous Immediate
queries. The [current FIFO](../site/guides/Pathing.md#ordering-capacity-and-latency)
is the reference contract. Evaluate alternatives in isolation. Decide
ordering, failure and replacement semantics before changing that contract.

### B1 — Locate the wait

1. Reproduce the [13-order burst](#m5b-burst-baseline) with public calls.
   Trace command, queue acceptance, first work, endpoint proof, publication,
   transfer, adoption, first **committed movement toward the order** and
   arrival. Separate time waiting for a ticket, workspace, lease, proof
   bytes or validation turn from search work and physical holds. A platform
   carrying a waiting walker does not count as a start.
2. Repeat with standalone steering and both Navigators. Test spatial,
   top-down and side-view A* and Flow. Include a direct trip, a cache hit,
   a cold gate and a supported jump. Compare the same orders with and
   without movement groups where supported. Use the same host order and
   accepted poses. Separate a host veto from inability to acquire a guide.
3. Run at least 10,000 fixed frames below, near and above measured service
   capacity. Alternate bursts, trickle in unrelated short orders behind
   a long search, then stop arrivals and measure drain. Reverse submission
   order and rotate which actor submits first. Run a slow collector, a
   paused actor and a host holding every lease, then release one at a time.

Record per-frame arrivals, admissions, completions, cancellations, refusals,
retries, oldest wait and remaining backlog. Include unfinished orders in
the report. Compare identical replay traces per build. Identify the first
limiting resource before tuning any setting.

### B2 — Separate intent, work and ownership

| Owner | Responsibility | Pressure case to prove |
| --- | --- | --- |
| Actor or direct host | Current command and replacement policy | A superseded result cannot take over the new order. |
| Scheduler | Bounded tickets, descriptors and order | A refused submission returns promptly. An accepted waiter keeps its place through a temporary shortage. |
| Search workspace | Bounded progress for one compatible build | A busy lane can resume without monopolizing unrelated work. |
| Guide service | Immutable payloads, pins, individual lease slots and proof bytes | A thousand readers of one field need independent cursors and lifetimes. Count shared storage once. |

Compare current retry behavior with retaining a blocked ticket until
the missing resource becomes available. Preserve age without resubmitting,
rescanning the whole queue or spending search credits on the same refusal.
Separate a temporarily busy slot from a request that cannot fit even in
an empty world. Keep impossible work, exhausted budgets, stale evidence
and unreachable destinations distinguishable. Never promise completion
while a host holds every slot. Keep cancellation, status and teardown usable.

Replay [the last-lease races](#who-gets-the-last-lease) with continual
Immediate traffic. Compare live admission with giving the oldest eligible
scheduled waiter the next released slot. Measure the impact on Immediate
callers. Include the case where a waiting replacement holds the very
lease it needs to release. Prove progress or an explicit refusal without
requiring another actor to finish. Do not reserve every future result
at submission.

### B3 — Get useful work started and keep it fair

- **Start sooner.** [M1](#separate-readiness-from-movement) spent 15 frames
  scanning 1,000 orders before checking one endpoint. Freeze the submission
  horizon, then compare today's full scan with starting the leader while
  discovering compatible followers under counted slices. Preserve contiguous
  membership, independent admission and the first incompatible boundary.
  Test cancellation of the leader while discovery is incomplete.
- **Share turns.** Compare FIFO, skipping only resource-blocked work and
  bounded round-robin turns across runnable searches. Try age as a tie
  breaker with stable submission sequence. Count queue visits, yields and
  cleanup within the same frame allowances. Compare equal workspace counts
  first, then price extra resumable searches separately. Preserve per-query
  totals, native proofs, immutable early results and fair adoption.
- **Prove progress.** Derive a maximum gap between useful turns for a
  continuously eligible order under stated queue, credit and availability
  assumptions. Define eligibility independently of selection. Count time
  blocked on resources separately so starvation cannot hide there.
  Try to break the bound with new arrivals, a large cohort, mixed
  A* and Flow, one credit, cancellation and repeated retargets. Show which
  visits actually advance work. A turn bound alone cannot bound arrival.

Use deterministic work counts for scheduling. Wall time and thread
completion order must never select the next walker. Replay both exact
command frames and equivalent acquisition phases to expose changed winners.

### B4 — Keep safe movement available

Compare [spatial replacement](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Requests.cs)
with [planar admission](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Guidance.cs).
Today spatial replacement releases guidance up front. Planar can retain
the previous order when a replacement is refused. Define what happens
on acceptance, refusal, cancellation, a new command and cold restore.

Keep one current intent per actor. Coalesce superseded work without
letting rapid retargets starve other actors or inherit unrelated priority.
Compare stopping immediately on a retreat order with explicitly allowing
a pursuit to follow a still-valid route while awaiting replacement. Recheck
the current foot, medium, action and next step. Never continue through a
new blocker, execute an obsolete action or report arrival at the old goal.

Try validated direct travel and usable cached guidance first where the
request allows them. Evaluate partial delivery separately only if these
leave a measured wait. Require a provable stopping point, safe handoff,
no premature arrival and no extra reversals at dead ends. With no safe
step, preserve waiting, motor and physics processing and host control.
Keep capacity waits separate from stuck recovery.

### B5 — Pick the simplest policy that meets the workload

Compare the defaults, explicit tuning and a sizing helper based on
simultaneous guide users, peak submissions and search concurrency.
Measure preallocated versus lazily allocated bounded lease storage,
including first-use spikes, retained bytes, warm reuse and shutdown.
Price an example with 1,000 active walkers, 300 new orders, 20 shared
fields and four workspaces. Keep advanced limits available. Require a
public host example before adding any new setting or API.

Report first, median, p95, p99 and worst command-to-motion frames,
longest eligible wait, useful turns, drain time and sustained completions
per frame. Pair these with total cycles, frame p95/p99/max, allocations,
peak bytes, route costs, reversals, holds and last arrival. Include cold
and warm runs and the [moving gate controls](#measure-the-cost-beyond-readiness).
Compare at equal work and memory limits, then compare the cost of reaching
the same response target. A faster median cannot hide stranded walkers.

Start with two concrete targets on the [13-order line](#m5b-burst-baseline).
Match or beat frame 7 for all transfers with 16 tickets, 16 Flow leases
and eight endpoint candidates per frame. With only eight leases, aim
for zero repeated capacity failures on accepted tickets while the pool
is full. Report the first and last service after release. Keep these
as experiment targets alongside the full-frame cost and movement checks.

Require deterministic replay, no lost accepted intent, no starvation
under the stated assumptions, bounded overload and clean drain after
resources return. Preserve one-request performance, warm allocation gates
and exact work boundaries. Present any measured tradeoff for review.
Keep FIFO if a more complex policy cannot demonstrate a better outcome.

Report search time separately from the full simulation frame. Record
the build, hardware, thread count, map preparation, agent clearance,
goals, update rate, obstacle changes and any steering or physics costs.

**Review before integration.** Select admission, fairness, movement and
sizing policies together. Identify any change to FIFO, public statuses,
replay, migration or host ownership. Record rejected options and the
evidence that would reopen them. Carry the winning cases into M6.

### Integration checkpoint before M6

M2–M5 were disposable trials. Integrate the selected M5B policy with
the winning acquisition changes in reviewable steps. Confirm every
change to the [scheduler contract](../../AGENTS.md#runtime-architecture)
with the host-facing guides, public XML, behavior tests and contributor
instructions. Give each changed boundary an independent review.

1. Give the scheduler one bounded continuation per compatible frozen
   cohort. Recheck capacity under the owner's lock with the actual
   reservation. Avoid callbacks from the gate to the scheduler. Fall
   back under pressure without adding charges to the ordinary path.
   Prove workspace identity, reuse and invalidation on every entry.
2. Integrate spatial continuation and immutable publication. Use a
   type-safe layout, meter evidence merges, row comparisons and index
   writes, and account for every allocation including scratch and array
   headers. Preserve [#066](benchmark-signal-hardening-backlog.md#trb-benchmark-066---moving-flow-field-sort-arrays).
   Check exact and one-below cold affordability even on hits. Verify
   ordinary and shared sampling, native actions, extra margins, goal
   regions and all media. Keep flat fields cheap.
3. Integrate the planar first-check rule and continuation together.
   [Include action anchors](#charge-both-ends-of-a-side-view-jump) in
   each ticket’s independent work budget.
   [Retire saved state](#cancel-a-publisher-with-another-start-waiting)
   before reset. Keep endpoint validation and extraction separate
   from frontier storage. Share scheduling and lifetime rules only where they
   match. Exercise both controllers and standalone steering on the same routes.
4. Replay the [competition cases](#who-gets-the-last-lease) and B1 demand
   traces. Check delayed collection, one slot, proof bytes, eviction,
   disabled caching, one operation,
   cancellation around each publication, stale transfer, raw-world
   changes, reset, reuse, disposal and cold JSON and MemoryPack restore.
   Require actual release of graph references, scratch, pins and leases.
   Verify first use, repeated sampling and warm Immediate allocations
   in both profiles before the full crowd comparison.

## M6 — Verify the whole crowd

Repeat B1 and B5 against the pre-integration build, including overload
and recovery. Compare the selected implementation with M1 at 1, 2, 10,
64, 100, 500 and 1,000 actors. Scale further within stated capacities.
Include sparse and dense maps, rectangular and both hex orientations,
mixed profiles, seams, blocked starts, narrow gates, moving targets and
unrelated traffic.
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
## M4 measurements

Use the [pinned source stack](#separate-search-cost-from-crowd-work)
on Windows x64 .NET 10 Release. Compare `da0ed1f3` with an experimental
scheduler in a separate build. All frames below are simulation frames.
The tracked runtime still has the original behavior.

### Send a rally or replace it

Drive the reversed 64-walker gate at Z = 5 from outside the assembly.
Allow 65 retained tickets, 128 active leases, 1,024 endpoint candidates
and 64 operations per frame. Accept proposed motion without physics or
semantic actions. For the grouped Navigator, compare ordinary actor
order with an extra request from the known costly start at index 7.

| Observation | Current | Resume on demand | Resume with primer |
| --- | ---: | ---: | ---: |
| First / last direct ticket ready | 17 / 168 | 16 / 33 | 22 / 26 |
| First / last walker moving | 19 / 171 | 18 / 36 | 25 / 30 |
| Last arrival | 362 | 198 | 208 |
| Last arrival after retarget before frame 5 | 367 | 221 | 212 |
| Last arrival after retarget before frame 40 | 387 | 245 | 216 |

Priming helped the grouped pursuit and delayed the grouped rally.
Without a group, priming improved the rally from 236 to 229.
Priming index 0 left ordinary ticket readiness unchanged. Across 48 trips per build
all 3,072 walkers arrived. The 24 paired Navigator and standalone
steering traces agreed within each build, with and without a group.
A host wrapper over the ordered calls matched the loop in all 12
paired trips. Keep [priming optional](../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow).

The direct host passed a span of queries, cleared it immediately, and
kept parallel ticket, status and lease slots per actor. It polled all
members, took each success once and disposed old tickets and leases
before replacing the wave. Retargeting before frame 5 cancelled all
64 original requests. Before frame 30 the ordinary loop cancelled 40
and released 24 fields on the current build, versus 12 and 52 in the
trial. For the final orders, statuses, costs and first targets agreed across
builds in all 15 waves, including three synchronous controls.
With three ticket slots, a legal request, a default query,
a blocked start and two legal requests yielded success, immediate
`InvalidProfile`, deferred `InvalidStart`, success and immediate
`CapacityExceeded`. This wrapper tested ownership and order. It made
no atomic reservation.

In a separate direct walk at ⅛ unit per step, the last walker arrived
on frame 320 on the current build and 185 in the trial. Departing on
readiness and waiting for all fields gave the same last arrival within
each build. Both used 6,976 samples including terminal observations.
Repeating each sample immediately at the same foot allocated 0 B total.

### Who owns the saved work

- **Ticket.** Save at most eight component and page identities in total.
  Reserve 640 B per saved proof under a separate scratch ceiling set
  to the descriptor limit in the trial. Keep descriptor admission
  independent. Skip retention when full. Drop evidence on completion,
  cancellation and teardown. Typical proofs used 392 B each, or 38,808 B
  for 99. Recomputing descriptor size before clearing the request
  recovered the extra 8 B per ticket in the first trial. Warm scheduling
  allocated the original 360 B each for one, three and eight requests.
- **Workspace.** Retain the live frontier and work counts for one cohort.
  Match the owner, complete resolved key, graph version and raw-world
  stamp. Reacquire the graph and resolve policy under lookup credit.
  Never hold a graph open between builds for optional reuse. Invalidate
  the continuation if another search takes the workspace. Keep inherited
  charges in each request's affordability check.
- **Cache and leases.** Borrow the first immutable rows from the current
  validated cache entry only on an exact continuation. Match the previous
  settled extent. Rebuild the private tail and merge its address ordinals
  with just the first rows from the previous index under lookup slices.
  Use [M3's sort bound](#spend-less-per-publication), no transitions and
  room for another array header. Retain no extra pin. On eviction or
  disabled caching, materialize rows from the available search. Preserve
  the ordinary same-size storage reuse path.

On the [reversed wall](#count-repeated-work-within-a-cohort) with one
endpoint candidate per frame, tickets 1 / 50 / 100 finished on frames
919 / 1,232 / 1,319. M3 finished on 1,318. The 31 publications still
used one search, 9,895 settled states, 232,278 edges, 30,520 node
credits and 2,684,700 B of row and ordinal contents. Lookup credits
rose from 747,085 to 757,815. Estimated peak storage at scheduler
boundaries fell from 2,266,640 B to 1,549,488 B including cache,
detached and reserved storage, saved proofs and workspace bookkeeping.
This estimate excludes transient peaks between observations and is
not a heap measurement.

On logical CPU 2 with tiering and concurrent GC off, reverse the launch
order twice across four launches per build. After warmup, measure 15
sets of 512 × 8 Immediate cache hits, first samples and disposals per
launch. Median cycles per call were 25,485 and 25,383 with 0 B allocated.
Repeated public sample timings overlapped. No clear warm speed change.

### Who gets the last lease

A capacity check at freeze went stale. Use four slots, X = 3, 5, 9, 3
or 3, 5, 7, 9 toward 0 with a unit toll at 2. Allow eight lookups,
one node and edge, one or 16 candidates and 1, 5, 6, 7 or 8 operations.
After stepping, queue X = 12 → 14 and try one to three Immediate leases.
Vary release across 17 delays from 42 to 120 frames and collect the
first result promptly or seven frames late. With the first order, one
candidate and five operations, holding two from frame 1 through the
step on 43 denied the second walker on frame 43. It ordinarily succeeded
on 118.

Recheck free slots and worst-case payload and proof bytes for outstanding
members when opening the gate. Drop acceleration under pressure. Checking
only at freeze changed 37 of 2,040 waves. Rechecking matched all 2,040
and all 1,680 with competition after first delivery, largely by falling
back. With one to three spare slots, vary launch after zero, one or two
observed completions, 1 / 5 / 8 / 64 operations and release after
1 / 40 / 52 / 80 / 240 frames. All 4,320 matched. Of the 1,440 waves
granting Immediate leases, 912 also expanded fewer nodes.

**A live check cannot guarantee the old winner on a fixed frame.**

- Spatial Flow, first three reversed gate starts, four slots. Before
  frame 20, request an Immediate retarget then queue a copy of the
  first order. Hold every result. The current workspace was busy and
  all four scheduled orders succeeded. The trial accepted the retarget
  and the fourth scheduled order hit `CapacityExceeded`. Prompt release
  let all four succeed. Triggering competition by observed completions
  instead matched all 48 public controls.
- Planar Flow uses the A* lease pool. With four slots hold results for
  24 frames, starts 17, 15, 11, 8 toward 18. Hold an Immediate A* route
  from 1 to 2 after frame 13 through the step on 15. Ordinary delivery
  succeeded on 2, 10, 16, 20. Skipping repeated mismatches moved the
  last two checks to 12 and 14. The fourth **already queued** request
  lost its slot. In a separate two-slot sweep, a live guard restored
  all 17 differences across 360 trials.

### Challenge the ownership boundaries

- On the tolled line, dispose each of four tickets just before or after
  its measured completion step. Vary cache entries 0 / 1 / 128, operations
  1 / 64 and candidates 1 / 16. All 96 disposals per build gave
  `Cancelled` before or unclaimed `Success` after, with no second take
  or retained lease after drain. Six more runs interleaved a top-down
  Flow query on a second map after the first publication. The
  [spatial test](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
  overwrites the workspace and evicts a live field with a reverse query.
- Cross Solid, Gas and Liquid, single or mixed media, exact or unit
  arrival region, zero or one cache entry, tiny or ordinary slices,
  optional Immediate competition and 6 / 32 / 256 nodes with transitions
  enabled. Across 288 waves status, cost and first targets matched.
  Completion frames changed in 120 without reversing a strictly ordered
  pair. With all media, 256 nodes and one cache entry, an exact trip
  fell from 60 expansions to 30 and 14 frames to eight. The region
  stayed at 60 expansions and 49 frames.
- Repeat the M2 and M3 controls. Outcomes matched for 463 lifecycle,
  1,485 turnover, 192 held-lease, 940 page and 528 budget cases.
  Fixed-frame cancellation still observed earlier completions in six
  of 349 corridor cases. Preserve both the host command frame and
  observed request state when comparing builds.

## M5 measurements

### Keep planar routes independent

Use X = 17, 15, 11, 8, 5, 3, 1, 0 toward 18 with one endpoint
candidate per frame, radius ¼ and a side-view capsule axis of ½
on a floor at Y = −½. Use `NavigationWorkBudget(65536, 128, 128,
1024, 512, 128, 128, 128, 8192, 16384, 0)`. For jumps remove 6
and 13 and add cost-three actions from 5 to 7 and 12 to 14. Compare the last result
at one node per frame. Each column includes the preceding change.

| Mode and route | Current | Skip repeated mismatches | Resume on demand |
| --- | ---: | ---: | ---: |
| Top-down, flat | 425 | 383 | 237 |
| Top-down, jumps | 505 | 463 | 333 |
| Side-view, flat | 517 | 475 | 329 |
| Side-view, jumps | 467 | 425 | 295 |

At 256 nodes per frame the first result stayed on frame 2. The last
moved from 72 to 30 in all four cases. Skipping repeat checks of
already admitted, different starts reduced admissions from 36 to 15.
Resuming reduced settled states from 92 to 19 on the line and 82 to
17 with jumps. Extraction still visited 92 and 82 states respectively.
Keep charging extraction. Planar search stops **before** processing
incoming edges at the reached start. Resume those edges first. Extraction
can overwrite `SettledSlots`. Save the state needed to resume elsewhere.
The final column charges the sliced workspace reset on last promotion.
For an already settled start, bound lookup cost by prior integration
plus up to one lookup per settled state top-down or three side-view.
Restart when that proof cannot establish affordability.

Finishing one shared search before extracting any route delayed the
first answer by 17 frames on the line and 15 with jumps at one node
per frame, with no earlier last answer. On a three-walker jump trip
from 15, 8 and 3, the last arrival moved from 163 to 157 top-down and
152 to 146 side-view with on-demand delivery. Revisit a retained planar
field if enough later cohorts would reuse it to pay for its storage.

The trials exercised circle clearance, capsule size and support,
ordered jumps and rejection of early landing. In 336 budget cases the
outcomes matched, with 268 waves finishing sooner and 68 tied.

### Charge both ends of a side-view jump

Repeat the two-jump map with endpoint budgets 2–9 and starts
`[11, 3]`, `[3, 11]`, `[17, 3, 1]` and `[17, 11, 3, 8]`. For
`[17, 3, 1]` also dispose the second ticket before step 12, 15, 18,
20 through 32 by twos, 36, 40, 60 or 80. Run both modes.

A side-view Solid jump spends two endpoint candidates on its
[takeoff and landing](../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarSearch.Actions.cs).
A start at 11 needs four candidates including ordinary endpoints.
A start at 3 needs six. Reusing the first jump without its charges
allowed an incorrect success at four and five. The prototype missed
ten failures across 288 trials, including six after cancellation.

Carry **all** integration charges from the work meter into the next
ticket's affordability check, even for an already settled start.
Separate those logical charges from physical work this frame. The
corrected trial matched every surviving status. In 20 trials a result
finished before disposal where the current build cancelled it.

### Admit before filtering

Run both modes with starts 17, 3, 13, 17 then 17, 3, 6, 3 and
17, 3, 8, 17. Before step 5, 12, 16, 18, 22, 40 or 95, add a raw
grid, remove the map or dispose one of four tickets. Include an
unchanged control. Skipping **all** different starts changed 57 of 258
outcomes. The gap at 13 failed on frame 90 instead of 12 top-down
and 83 instead of 13 side-view. A raw grid addition before 16 turned
`InvalidStart` into `Stale`. Removing the map gave `NoMap`.

Check each ticket's start first. Skip only a repeated mismatch while
graph and raw-world identity still agree. Recheck on promotion or an
exact match. This filter alone matched all 258 outcomes. The
[top-down](../../tests/Trailblazer.Tests/Pathing/Search/TopDown/NavigationTopDownTests.Scheduling.cs)
and [side-view](../../tests/Trailblazer.Tests/Pathing/Search/SideView/NavigationSideViewTests.Scheduling.cs)
tests require early rejection even when a covered peer can leave.

Resuming the search also changed **when** decisions finished. Even
after correcting cleanup, 16 outcomes differed at fixed command
frames, four with raw edits, seven with map removals and five with
cancellation. For example, top-down rejected 13 on frame 10 before
a raw edit on 12, where the current build reported `Stale`.
Keep first checks and compare both fixed command frames and equivalent
request phases during integration.

### Cancel a publisher with another start waiting

With starts 17, 3, 8, 17, cancel the second ticket before step 16
top-down. An early trial cleared the workspace then tried to resume
from an invalid map ordinal. The [smaller regression](../../tests/Trailblazer.Tests/Pathing/Search/TopDown/NavigationTopDownTests.Scheduling.cs)
sends 3, 0, 2, 3 toward 4 and cancels the second during publication
after both matching starts finish. It passed on the current scheduler,
failed on the trial and passed on the corrected trial.

One pending request can be the **other** walker. Check whether the
publisher still owns a ticket before treating it as the last. Invalidate
the continuation before the first destructive reset slice. At teardown
account for residual cleanup even when all remaining requests check
out a matching route, cancel or fail without a new publication.

### Hand off an unwanted route

The fix still spent frames building a route that nobody could take.
In the frame-16 example, the last remaining order finished on frame
124 versus 70 on the current build. Dropping the unwanted work moved
it to 74. Finishing the next settlement and resuming there reached 66.

Repeat in both modes, targeting the second ticket for disposal before
each frame from 1 through 120. Append `[8, 17]`, `[3]`, `[8]`, `[3, 8]`
or `[8, 3]` to the first two starts `[17, 3]`. Stop once all tickets finish.
Compare the last surviving result with the current scheduler.

| Trial | Earlier | Later | Largest delay |
| --- | ---: | ---: | ---: |
| Finish the cancelled publisher's route | 1,192 | 8 | 54 frames |
| Drop it for a known different start | 1,192 | 8 | 5 frames |
| Hand off at the next settlement | 1,200 | 0 | None |

All 3,120 surviving routes kept their starts and exact costs. The last
trial saved a median 26 frames, range 2–84. Only 717 of the 1,200
disposals still found the second ticket pending in that trial. In 180
cases delivery beat a cancellation that had succeeded on the current
build. Compare command timing separately from route correctness.

Carry this **narrow handoff** into integration. Require a single
identifiable, already admitted successor with a different start.
If expanding, stop just after the next state settles, before its
incoming edges. Skip unwanted extraction or publication. Keep serving
an exact duplicate. Recheck graph version, raw world, key and workspace
generation on resume, even if current at cancellation. On mismatch or
failure before the next settlement, discard the continuation and admit
the survivor independently. Use an explicit internal yield. Never
report a failed route to signal handoff.

### When exact sharing matters

Submit eight requests toward X = 10 on a line with a spur, radius ¼,
zero simplification rays and default scheduling. Digits denote starting
X. All waves finished on frame 16.

| Algorithm and order | Builds | Shared followers | Cache hits | Expansions |
| --- | ---: | ---: | ---: | ---: |
| A* 00000000 | 1 | 7 | 0 | 11 |
| A* 00001111 | 2 | 6 | 0 | 21 |
| A* 01010101 | 2 | 0 | 6 | 21 |
| A* 01234567 | 8 | 0 | 0 | 60 |
| Flow 01234567 | 1 | 7 | 0 | 12 |

Replay [C4's counterexamples](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#what-defeated-the-shortcuts)
across 13 scenarios, zero or 64 rays, repeated and interleaved starts,
cancellation and disposal of ready results. For each algorithm 702
retained outcomes agreed with its own Immediate status, cost and target
sequence in XZ. With tolls 2 and 2, A* went straight and Flow went via
the junction at cost 10. With tolls 4 and 0 both used the junction.
One A* start needed 11 nodes, where Flow still failed. On a
line to X = 200, changing the toll at 5 invalidated the route from 0
but spared the one from 135. Suppressing the cell invalidated both.
Check held and unclaimed results independently.

Use the Z = 5 gate with 64 rays, 1,024 candidates and current feet on
retarget. In 24 spatial A* trips all 1,536 walkers arrived across
ordinary, pushed and retargeted runs. Per-frame XZ hashes matched
between standalone steering and Navigator
with and without groups. The last arrival ranged from frame 171 to 221.
Keep A* as the exact-sharing control for M6.

## M5B burst baseline

Use the [M4 stack](#m4-measurements) and a public host. On the 17-cell
Solid line X = 0…16 with a unit toll at 2, submit one spatial Flow order
before frame 1, two before 2 and ten before 3. Use ascending starts
3…15 toward 0, point footprints, no transitions and
`NavigationWorkBudget(65536, 256, 256, 8192, 1024, 1024, 1024, 1024,
65536, 65536, 64)`. Retry capacity refusals in actor order before the
next step. Collect after each step and hold successes until just before
frame 181. Vary only the three settings shown from the world defaults.

| Tickets | Flow leases | Endpoint candidates/frame | Current last transfer | M4 trial last transfer |
| ---: | ---: | ---: | ---: | ---: |
| 8 | 8 | 1 | 192 | 190 |
| 16 | 8 | 1 | 194 | 190 |
| 8 | 16 | 1 | 76 | 26 |
| 16 | 16 | 1 | 118 | 28 |
| 16 | 16 | 8 | 16 | 7 |
| 16 | 16 | 32 | 7 | 6 |

These are absolute simulation frames for direct tickets. Neither run
moved actors. Two launches per build reproduced the same results.
With eight leases, both builds served eight callers by frame 180.
Doubling tickets alone left five waiting. Repeating X = 10 for all
13 starts had the same constraint even on one shared field. With 16
tickets and eight leases that control saw 82 completed capacity failures
through frame 180 on each build. With 16 of each and eight candidates
all 13 succeeded by frame 5.

A larger queue also changed which starts arrived together. With 16
leases and one candidate, the smaller queue on the current build saw
38 rejected submission attempts yet finished earlier. Compare cohort
boundaries, repeated admission and work per successful transfer before
drawing conclusions about queue size.
