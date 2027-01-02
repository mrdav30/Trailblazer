# Deterministic Multi-Origin Guide Acquisition

**[M6 complete](#m6--verify-the-whole-crowd).** Keep the ordinary
per-walker order. Scheduled Flow shares compatible work across starts,
delivers early and leaves each reader in control of its own route.
Use [the measured rebuild](#shared-rebuild-after-publication) for R6.
The earlier phase notes below record the decisions and trials that led
to the final implementation.

Can a host send 100 walkers around a wall in actor order and pay for
one reverse Flow search, even when the nearest walker asks first?
Build on [C6](../done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#c6--verify-the-payoff-and-hand-off-to-r6)
with compatible Scheduled requests. Keep one order and one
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
- **[Movement groups](../../site/guides/NavSteering.md#movement-groups)** shape
  local movement and suggest offsets. Prewarming membership does not request
  a field. Keep the direct travel check before requesting guidance.
- **[Formation placement](2026-12-24-deterministic-formation-placement-plan.md)**
  owns any future promise of distinct places. Keep exact destinations and
  arrival regions intact, including when different places prevent sharing.

## Why investigate

| Existing control | What changed | What it tells us |
| --- | --- | --- |
| [#065, 100 walkers at a wall](../done/benchmark-signal-evidence.md#trb-benchmark-065---repeated-solid-traversal-checks-across-a-requests) | Reversing serial Immediate requests raised builds from 1 to 31 and thread cycles from 430 million to 11,098 million on the optimized build. | Coverage order alone mattered. These calls never had pending peers. |
| [#061, 64 walkers at a gate](../done/benchmark-signal-evidence.md#change-the-first-field) | With reversed starts and the opening at Z = 5, scheduling a known expensive origin first cut builds from 8 to 1. First movement shifted from frames 19–171 to 25–30. | The last walker started much sooner. The first waited six more frames. |
| [Same gate, whole trip](../done/benchmark-signal-evidence.md#what-the-crowd-costs) | Last arrival improved from frame 344 to 208, but frame p99 rose from 1.68 to 3.30 ms. | Measure how many actors begin moving together and what they cost after checkout. |

At M1 the [scheduler](../../../src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.cs)
froze contiguous compatible requests. The oldest build stopped at its
own coverage threshold. Followers proved their endpoints separately and
could use the immutable field if covered. The oldest remaining uncovered
request could start another build. [Priming a covering field](../../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow)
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
  Stop [after a complete cost layer](../../../src/Trailblazer/Pathing/Search/Flow/Integration/NavigationFlowFieldWork.cs),
  before counting transitions. Finalize the current answer independently.
  Keep the frontier private. The old lease must need none of this storage.

The next oldest uncovered request still tries ordinary checkout and
reservation. On a miss, resume only inside that frozen cohort on the same
graph, world sequence, intact workspace and [full resolved key](../../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadKey.cs).
Repeat component checks. If the start already settled, compute its own
inclusive margin immediately. Otherwise let the search reach it. A missing
start in a partial field proves nothing. Keep ordinary acquisition when
reuse cannot be proved, including when [#066](../benchmark-signal-hardening-backlog.md#trb-benchmark-066---moving-flow-field-sort-arrays)
has repurposed settled slots. A cache hit alone supplies no frontier.

**Keep two accounts.** Charge physical frame work once, including copying
evidence. A promoted builder must afford its own admission, the entire
integration through its cutoff and its own finalization. Exclude earlier
publications and other starts' charges. Covered followers keep checkout
rules. Never reset a failed budget. Preserve first-touch dependency order
before certification capture or sorting can change lookup costs. Merge
only search evidence into the next builder's private admission evidence.

This is a feasibility result. No runtime or host contract changed.
The [current scheduler](../../site/guides/Pathing.md#ordering-capacity-and-latency)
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

M3 left production behavior intact. The [scheduler test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
pins early delivery and the difference between an existing and a fresh
lease at the same position.

## M4 — Decide what a host needs to submit

**Keep [ordered requests](../../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow)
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
cannot guarantee progress. See [M5B’s last-slot experiment](#what-to-do-when-leases-run-out)
for the tradeoff when Immediate and Scheduled callers compete.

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

**Experiments complete on `076e3d9c`.** Keep the public per-actor calls.
The biggest wait can happen before the scheduler sees an order. In
[one sustained run](#who-gets-to-submit), 44 of 64 callers never got
a guide. A host using the same settings served each caller 52 or 53
times without a single refusal. More tickets alone cannot give that
guarantee when the host resubmits in the same order.

### B1 — Locate the wait

Separate [submission, search and transfer](#what-limits-throughput)
from [actual movement](#when-walkers-start). Count unclaimed results,
rejections and unfinished orders. A lease held across a journey is often
the limiting resource even after all searches finish. A walker carried
by a platform or stopped by physics has not started following the order.

### B2 — Separate intent, work and ownership

- Hosts own intent, deterministic submission order and replacement.
  A refused submission has no place in the FIFO. Keep
  [ordinary pacing](../../site/guides/Pathing.md#when-orders-keep-arriving)
  available without an additional API.
- Keep synchronous Immediate and existing direct-ticket failures.
  A ticket owner may itself hold the only usable slot. Silently waiting
  would turn an observable refusal into a deadlock. Do not promise the
  next release or reserve every future lease.
- For steering that already retries, prefer keeping the retry's place
  on a **confirmed temporary shortage**. Release search resources.
  Preserve the actor's ability to cancel and report waiting. Require
  [independent progress](#what-to-do-when-leases-run-out) before
  integrating this change. The spatial Flow trial met both
  burst targets. Promising every returning slot to Scheduled callers
  could starve Immediate calls.

### B3 — Start earlier and preserve order

Keep the [current FIFO](../../site/guides/Pathing.md#ordering-capacity-and-latency)
for runnable builds. [Start the leader](#start-before-discovery-finishes)
during a long discovery pass. Keep the submission horizon, first
incompatible boundary, per-origin proof and ordered publication.
Allow a [bounded bypass](#which-orders-can-pass) only for independent
work behind a confirmed resource wait. Prove the direct route first
even when guide leases are exhausted. Reject general time slicing for
now. It reversed the gain when short orders came first.

### B4 — Keep safe movement available

Keep one current intent. [Pace pursuit updates](#when-the-target-changes)
at the host. A retreat must be able to stop the old journey immediately.
Keep transactional planar replacement for callers who want it. Recheck
the accepted foot, medium, action and next step on adoption. While
waiting, keep processing the motor, supports, collisions and commits.
Capacity pressure alone must never consume stuck retries.

Keep partial paths and automatic pursuit on an old guide out of scope.
Reopen only for measured waits after direct, cached and paced acquisition
where a host can specify a safe stopping point and prove handoff without
an obsolete action, false arrival or extra reversal at a dead end.

### B5 — Size for overlap and review cost

Keep [explicit limits and eager storage](#size-for-simultaneous-readers).
M5B kept the defaults unchanged. [M5H](#m5h--size-defaults-for-readers-and-reduce-sampling-storage)
will price the balance between search concurrency and live readers.
Actor count alone cannot size overlap and descriptor storage.
[Price complete trips](#what-the-whole-trip-costs) before choosing a
faster delivery schedule. Earlier starts can put more walkers at the
same gate together.

## Production implementation

M2–M5B used disposable trials. Compare the integrated M6 build with
`845b45b8`, the last commit before M5C, using the same settings.
Each phase delivers a working path through the existing public calls,
behavior tests and a measured comparison with its starting commit.
Review each ownership change independently. Run focused Release and
ReleaseLean checks and preserve warm allocation gates. Use the
[scheduler contract](../../../AGENTS.md#runtime-architecture) and update it,
the owning guides and public XML as behavior lands.

Replay the same command frames and also intervene at equivalent request
phases. Earlier delivery can change which edit, cancellation or capacity
claim wins. Require identical results across peers on the same build,
settings and input order. Document changed timing and upgrade steps in
[Migration](../../MIGRATION.md). Keep tickets, continuations and retry
positions transient on [restore](../../site/guides/Serialization.md#navigator-path-session).

## M5C — Start long cohorts earlier

**Implemented for A* and Flow in all three modes.** The
[scheduler](../../../src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.cs)
freezes the submission horizon and world sequence when it selects the
oldest request. After finding a compatible follower it starts the build
if the remaining submission range exceeds both a full frame’s operation
allowance and four operations. With 64 operations
and no cancellations that means 67 orders. Gaps can overestimate the
range. Later submissions and unclaimed results behind the cursor cannot
extend it. The first incompatible pending order still ends the cohort.

Look ahead before serving the last known reader. A full lease pool
can still force early transfer of the source pin. While the source is
available, offer the field past coverage misses before promoting the
oldest miss.
Each visit, activation and checkout still spends an operation. Explicit
disposal can synchronously release work and drop already visited
references when the last interested reader leaves. No new storage,
reservation or search budget. See [the guide](../../site/guides/Pathing.md#ordering-capacity-and-latency).

**Why a full allowance?** Triggering on leftover credits moved four
small reacquisitions a frame earlier in the 64-walker gate. All starts
were unchanged and the last arrival slipped from 362 to 376. At one
operation per frame, interleaving even a four-order wave moved the last
transfer from 306 to 312 in the [periodic release test](#what-to-do-when-leases-run-out).
The full allowance and four-operation floor restored both controls.
All 28 capacity cases and sustained demand replays matched the baseline.

**Verification against `845b45b8`.** On the
[1,000-order line](#start-before-discovery-finishes), A* and Flow
both moved first / last transfer from 16 / 265 to **1 / 250** at
64 operations and eight candidates. Flow’s median moved from 140
to 125. Collecting only every eighth frame moved first / last
transfer from 16 / 272 to 8 / 256 for both algorithms. With one
operation per frame and collection every frame, Flow’s first transfer
moved from 1,005 to 6 and last stayed at 5,001. With caching off the
Flow wave built once, twice with a late match and three times with an
incompatible order between matches. Cancelled owners, removed cursors,
world edits, independent endpoint checks and one-slot transfer are
covered in [the tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.Discovery.cs).

**Cost.** On Windows x64, .NET 10 Release, pin one core, disable
tiering and concurrent GC, and time submission through the final
late step. Alternate builds in eight process pairs with six warm
rounds per launch. Across 24 line cases, median cycle change was
+0.39% (−1.02% to +1.90%). At 1,000 orders and eight candidates,
warm Flow moved −0.31% and A* +0.74%. Slower polling gave similar
results. Setup and wave allocations matched, including 360 B per
warm ticket. No consistent CPU speedup. The gain is earlier service.

### How much of the crowd has moved?

Count each actor’s first committed displacement from the command frame.
Also count distinct starters at fixed frames. One early departure can
hide a stationary crowd. Use arrival, path shape and resource costs as
checks. Let hosts decide whether to wait for the rest of the group.

For these disposable public replays use Windows x64, .NET 10 Release,
32 Hz and Scheduled spatial Flow. Use a unit rectangular Solid floor,
no transitions, radius ⅜, height 1, root offset ½, speed 4, acceleration
1,024, braking 64 and zero waypoint tolerance. Use steering and motor
with occupancy, no physics. Prepare everyone before committing. Allow
N + 8 tickets and leases per pool, 1 MiB descriptors, 96 MiB active per
pool, eight workspaces and 4,096 nodes per workspace. Use 64 operations,
eight endpoint candidates and 256 nodes and edges per frame unless
varied. Give each query 1,048,576 lookups, 1,024 candidates, 4,096 nodes,
65,536 edges and connection legs, 65,536 trace and covered intervals and
64 rays. These are scaled test settings.

**1,000 registered walkers.** Use `dotnet PublicHost.dll samewide`
with a 44 × 40 floor, wall X = 34 open at Z = 3, and target (41, 3).
Send actor i from (1 + i % 32, 37 − floor(i / 32)), i = 0…999.
Disable local forces, omit groups and retire on arrival. Move order
991 to the front for `samewidenear`. For `samewidewarm`, request and
dispose the first field before frame 1. Priming moves work into setup.

| Order and budget | First / median / last start | Started by frame 64 | Last arrival |
| --- | ---: | ---: | ---: |
| First row first, before M5C | 197 / 446 / 696 | 0 | 1,036 |
| Same, M5C | 182 / 431 / 681 | 0 | 1,021 |
| Near opening first | 17 / 943 / 1,193 | 1 | 1,534 |
| First row first, 4,096 edges | 39 / 288 / 538 | 53 | 878 |
| Also 4,096 nodes | 20 / 269 / 519 | 91 | 859 |
| Also 64 endpoint candidates | 20 / 74 / 129 | 413 | 612 |
| First field primed, original allowances | 3 / 252 / 502 | 124 | 843 |

M5C saved 15 frames per walker at the original settings. By frame 512,
663 had moved, up from 633. Putting the near origin first left **999**
waiting even then. Follow [#068](../benchmark-signal-hardening-backlog.md#trb-benchmark-068---cold-flow-crowd-starts)
through [the later comparison](#what-still-delays-a-crowd). Raising limits shifts work into fewer frames.
Measure peak cost before recommending any setting.

### What changed after the first start?

Use `dotnet PublicHost.dll fwd` and `rev` with a 22 × 20 floor,
wall X = 10 open at Z = 5, goal (16, 5), group 7 and default local
forces. Take the first 96, 112, 120, 124, 127 or 128 actors. For
j = 127 − i, start at (1 + j % 8, 2 + floor(j / 8)). Reverse orders
and the first prepare only. Keep actor IDs and commit order fixed.

All 1,414 started one or two frames earlier. Median and p95 arrivals
improved in all 12 trips. 1,361 arrived earlier, nine tied and 44
arrived later. Nine trips preserved every moving position. No holds
or failures. Across all trips, waiting fell from 437,681 to 435,277
actor-frames and frame allocations fell by 2,336 B.

Only the reversed 128 had a later last arrival. First / median / last
starts moved from 37 / 65 / 515 to 35 / 63 / 513. Median / p95 / last
arrivals moved from 653 / 694 / 757 to 650 / 691 / 782. The next 69
requests started sooner too. The first difference after aligning starts
was actor 97 getting a guide on frame 516 while still pending at the
corresponding old frame 518. Actor 31 dodged differently next. The trip
used 65 more moving steps and 1,408 B more in frames. Two extra idle
frames and scanning while search credits ran out did not fix it.

A control using early discovery only on the initial 128 finished on
755 but added 138 actor-frames of waiting versus M5C. Keep one rule
for all orders. See the [M6 replay](#recovery-and-spacing) for [#069](../benchmark-signal-hardening-backlog.md#trb-benchmark-069---late-arrivals-after-earlier-reacquisition).

## M5D — Reuse endpoint proofs within a cohort

**Implemented for scheduled spatial Flow.** Every follower resolves
its own start and destination. A miss can keep the original first-touch
order and remaining budget before certification or proof sorting. On
promotion, reacquire the graph and policy and replay the reads under
frame credits. Certify each result. See [proof ownership](#who-owns-the-saved-work).

Each ticket owns its start. Probe one previous reader by start page
through at most 64 integer indices. Only identical destination evidence,
ordered reads, world, graph and remaining allowances can share storage.
The directory owns no proof. Cancel either ticket independently. Charge
640 B per proof even when shared, at most eight identities, under a
separate ceiling equal to the descriptor allowance. On shortage or
expiration, resolve again. No snapshot lease spans two builds.

[Rechecking capacity](#who-gets-the-last-lease) includes the possible
undiscovered tail of the frozen queue. An interrupted scan otherwise
stored 244 proofs it could never use. Charging just one maximum field
plus all reader proofs lost two outcomes in 1,152 delayed-release cases.
With the conservative bound all matched, as did 1,944 byte boundaries.
Immediate calls can still compete for a lease. Six timed cancellations
in 349 controls came after successful delivery on the faster build.

## M5E — Continue spatial Flow and publish independent answers

**Implemented for exact spatial destinations.** Try normal checkout
first. Resume only the intact heap for this cohort, workspace, graph,
raw world and resolved key. Account for inherited integration once
against each builder’s query budget. Frame counters measure new work.
Restore search reads in order, including identities the previous
origin also read. Recheck an already settled start’s inclusive margin.

Keep one immutable first block and a private tail. Copy earlier tail
rows under node credits. Merge the previous complete address index with
new ordinals from the back, charging comparisons and writes. Binary
insertion helps sparse additions. The extra array header costs 24 B.
Use contiguous rows for transitions, tight budgets or no matching cache
entry. A cohort can continue even with caching disabled. Goal regions
keep their own seed sets. A* still requires an exact match.

[TRB-Issue-194](../issue-tracker.md#trb-issue-194---extra-start-evidence-blocked-flow-promotion)
showed that a projected origin can touch a map outside the reverse search. Before
this change that could throw on promotion in Immediate and Scheduled.
Verify that the new proof covers the common rows when evidence differs.
Keep an equal or shorter concurrent answer separate if it needs its own
proof. Removing the touching map now invalidates only affected leases.

### What each phase saved

Replay the [mixed burst](#what-limits-throughput) and
[reversed orders](#count-repeated-work-within-a-cohort) against
`9bc2d3cd` on Windows x64, .NET 10 Release. Allow one endpoint
candidate per frame. These are **transfer frames**, before motion.

| Workload | M5C | Admission alone | Combined |
| --- | ---: | ---: | ---: |
| 1 + 2 + 10, first / last | 1 / 16 | 1 / 9 | 1 / 7 |
| 64 gate, first / median / last | 18 / 229 / 527 | 18 / 162 / 290 | 17 / 145 / 155 |
| 100 wall, first / median / last | 1,019 / 19,654 / 37,020 | 1,019 / 17,461 / 34,141 | 918 / 1,231 / 1,304 |
| Wall endpoint candidates | 3,200 | 200 | 200 |
| Wall expansions | 299,925 | 299,925 | 9,895 |
| Wall evaluated edges | 7,049,028 | 7,049,028 | 232,278 |
| Wall lookup credits | 14,246,295 | 14,242,092 | 616,697 |

One wall search produced 31 independent answers. All 299,925 rows
matched separate cold queries. All 100 held leases became stale after
the edit. Across 121 waves, 7,960 first samples matched, 4,488 came
earlier and none later. The [three-page limit](#prove-each-caller-can-afford-its-answer)
still distinguishes 2,968 probes from 2,969 on a shifted start.
Warm gate transfers held at 3 / 65 / 129 and 23,072 B.
The cold wall allocated about 2.8 MB, down from 22.9 MB. On logical
CPU 2 with tiering and concurrent GC off, alternate launch order across
two pairs with one warmup and two measured acquisitions each. Cold wall
cycles fell 95.5–95.8% and gate cycles fell 80.9–82.6%. Warm wall and gate
timings were noisy. A quieter identical-origin comparison found a
[small repeatable cost](../benchmark-signal-hardening-backlog.md#trb-benchmark-070---identical-warm-spatial-flow-orders).
Keep the live headroom check. Skipping it for fresh followers changed
which Immediate calls could run during competition.

With caching disabled the wall transfers were 918 / 2,153 / 3,162.
One intermediate run failed in the separate Immediate comparison
world after field 16. The host did not print the returned status.
Two diagnostic repeats on that build and seven runs on the final
build passed, including three with the original host. The [M6 control](#start-the-second-walker-too) kept the
order index and status on failure. Reproduce with 128 lease slots,
zero cache entries and all 100 independent leases held through the edit.
No cause established.

### What still delays a crowd

Repeat the [1,000-walker replay](#how-much-of-the-crowd-has-moved).
A 96 MiB Flow ceiling covers 245 worst-case readers at 410,160 B each
for these settings. With 1,000 pending, both orders kept the original
timing. At 512 MiB, far first started on 164 / 413 / 663 and finished
on 1,003. Near first started on 16 / 700 / 739 and finished on 1,254.
Only one moved by 512 under either ceiling near first. The second
started on 662 instead of 695. Both waves used up to 256 nodes, 256
edges, 8 candidates, 8,192 lookups and 64 operations in a frame.
See [#068](../benchmark-signal-hardening-backlog.md#trb-benchmark-068---cold-flow-crowd-starts).

A full duplicate read workspace cost 86,752 B on the first covering
build. Start with up to 32 pages and four components and grow once to
the configured limits if necessary. The same trip added about 3 KB.
Near first, sharing only adjacent proofs left 295,632 B of the original
458,240 B increase. One page-indexed comparison reduced the extra trip
allocation to 117,056 B with identical motion. The 96 MiB case skips
these buffers for this wave. Raising the ceiling alone allocates no
fields. Keep these measured storage costs and revisit sizing in M5H.
The line host added 136 B at setup and the first same-start gate
wave added 2,976 B. Lone cold requests and warm tickets held at
2,112 B and 360 B respectively in the line control.

## M5F — Continue top-down and side-view Flow

**Integrated against `a869f7a6`.** [Planar Flow](../../site/guides/Pathing.md#planar-scheduling-rules)
can continue the same reverse search for distinct starts. Each walker
still needs the budget for a cold route. A spatial field finishes an
inclusive cost layer. A planar route can stop at one settled state. Save
its slot before extraction overwrites the settled order and resume its
incoming edges first. A reader already inside the frontier pays for its
own extraction. Restart if the known prefix and an upper bound on the
remaining probes do not fit.

Admit each start before skipping a repeat mismatch. Recheck a match or
promotion. Require the same graph, world and workspace. Keep ordinary
pacing when the shared pin fills the pool. Use ordinary acquisition for
regions and for identical starts. If the scheduler only discovers a
different start after a build begins, reuse can start with a later build.

### What changed for planar walkers

Repeat [the eight starts](#keep-planar-routes-independent) with public
tickets and one node per frame. Compare the last delivery. Release each
result promptly or allow a ninth slot to leave room for a pin.

| Route | Baseline | Hold all eight in eight slots | Prompt release or spare slot |
| --- | ---: | ---: | ---: |
| Top-down flat | 425 | 279 | 237 |
| Top-down jumps | 505 | 375 | 333 |
| Side-view flat | 517 | 371 | 329 |
| Side-view jumps | 467 | 337 | 295 |

Flat searches settled 19 states instead of 92. Jump searches settled 17
instead of 82. At 256 nodes, the first result stayed on frame 2. Holding
all eight still took 72 frames. With room for the pin, endpoint candidates
fell from 72 to 30 and the last result arrived on frame 30. Warm allocation
fell by 17,304 B top-down and 19,992 B side-view in that case. The default
world added 80 B on x64, plus 80 B once for distinct planar Flow starts.
Identical starts kept their original wave allocations. In eight alternating
Release launches on Windows x64 (ABBA BAAB, 60 measured waves per
case per launch), median acquisition time fell 47–58% holding all
eight, 58–71% with prompt release and 44–55% alternating identical
and distinct orders in one world.

One mixed timing run suggested a 5.2% cost on a lone top-down jump
order at 256 nodes. Isolating X = 0 brought that back to 113.1 versus
113.2 µs. Repeat X = 0 and 17 alone, eight identical starts at 17 and
a lone A* with the same launch order, 261 rehearsal waves, 11 warmups
in a fresh world and 200 measured waves. The near top-down jump at
256 nodes went from 16.3 to 16.9 µs with tiering off and 11.4 to
11.1 µs with default tiering. Treat that difference as inconclusive.
Frame counts and cold and warm wave allocations matched.

Repeat [the public journeys](#when-walkers-start) with both steering and
steering-only Navigator2D, accepting every step or declining each first
move. All 312 trips matched between hosts. A* timing, ungrouped routes,
costs, poses and jump order held. Early and duplicate landings still
failed. Measure from command through final late commit in .NET 10
Release on Windows x64, CPU 2, tiering and concurrent GC off. Alternate
builds in ABBA order with one warmup and six fresh worlds per launch.

| Flow trip | First / median / last movement | Last arrival | Median Navigator2D cycles |
| --- | --- | --- | ---: |
| Top-down flat | 2 / 8 / 15 → 2 / 5 / 6 | 52 → 43 | −31.4% |
| Side-view flat | 2 / 8 / 15 → 2 / 5 / 6 | 52 → 43 | −57.9% |
| Top-down jumps | 20 / 73 / 151 → 20 / 63 / 131 | 177 → 157 | −9.6% |
| Side-view jumps | 21 / 70 / 140 → 21 / 60 / 120 | 166 → 146 | −16.7% |
| Top-down group 7 | 2 / 3 / 9 → 2 / 3 / 6 | 46 → 50 | −13.3% |

**Keep the earlier starts.** Group 7 changed formation targets four
times instead of three. At frame 35 the walker from X = 3 headed back
from 17 toward 13. Refusing displacement for starts 4, 3, 2, 1 and 0
through frames 7, 8, 9, 10 and 10 restored all individual arrival frames
and final costs. See the [M6 group replay](#recovery-and-spacing). The repeated
group trip still saved 10,744 B. The eight-origin Navigator2D trips
used 32.0–53.7% fewer cycles.

### What happens under pressure and cancellation

- [Admission replay](#admit-before-filtering). Of 258 fixed-frame cases,
  earlier decisions changed 16 outcomes around four raw edits, seven
  map removals and five cancellations. All 168 phase-aligned comparisons
  matched. The 336 budget and 560 region controls kept their outcomes.
  The 288 [jump-anchor cases](#charge-both-ends-of-a-side-view-jump)
  kept every surviving status. Twenty results beat disposal.
- [Pool competition](#who-gets-the-last-lease). Counting the pin as
  available during fan-out let the fourth order lose its lease to an
  Immediate claim. Counting it as occupied preserved all 412 outcomes,
  including the four-slot claim on frame 13. This check reserves no slots.
- [Cancellation](#hand-off-an-unwanted-route). A single remembered
  successor missed duplicates behind completed or cancelled tickets.
  After a complete fan-out, inspect one remaining reader per operation.
  Keep an exact duplicate's route. Otherwise yield at the next settlement
  or skip unwanted extraction and publication. Across 1,200 original,
  1,680 reordered and 270 double disposals, the last surviving reader
  finished earlier in every case. No survivor changed route. The extra
  controls include `17, 3, 17, 3`, `17, 3, 6, 8` and `17, 3, 8, 1`
  with the last ticket cancelled before the second.
- Charge final clearing to the last publisher. If cancellation interrupts
  it or no build follows, use idle node credits while the workspace still
  belongs to this search. Another owner pays for any remaining reset.
  The 32 duplicate and cleanup controls matched the baseline.

## M5G — Give every waiting Navigator a fair turn

**Implemented on develop.** Give a Scheduled walker one order and keep
the usual actor order. The [host contract](../../site/guides/Pathing.md#when-a-walker-has-to-wait)
applies to standalone steering and both Navigators. Direct tickets
still report refusals and Immediate remains synchronous.

Before admission a session keeps one reusable place, without copying a
moving origin. Count each visit. Offer seats and descriptor bytes for
one frame in registration order. Pass a paused owner, allow smaller
orders beside a slow collector and let surplus serve new requests.
A spatial replacement loses its place. A refused planar replacement
leaves the previous journey and its place intact.

After admission a confirmed temporary reservation failure keeps the
ticket, drops the workspace and waits for the relevant pool. Spatial
A* and both planar searches share a pool. Spatial Flow can also wake
on a new publication. A rejected proof returns its provisional reader
without waking another waiter. Reuse a bounded single-goal spatial
admission only with the same graph and raw world. Recheck the foot at
adoption. A fixed workspace or envelope refusal ends the order.
Both steering modules expose `IsAwaitingGuidance` to distinguish an
active wait from a terminal refusal. See the
[spatial tests](../../../tests/Trailblazer.Tests/Navigation/Steering/ScheduledSteeringAdmissionTests.cs)
and [planar tests](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Admission.cs)
for cancellation, replacement, reset and pressure.

### Who moved under sustained demand

Replay [the direct host control](#who-gets-to-submit) against the M5F
baseline `bf71592d`. Use 16 tickets, eight leases, eight endpoint
candidates, 64 operations and 64 actors. Hold each success 24 frames
and reissue on release through frame 10,000. Direct callers still
left 44 unserved in either fixed order and four with rotation. The
paced direct host got 52–53 transfers per actor. For steering count
from command to first committed movement, including the wait for a
ticket. Keep the spatial detour so a ray cannot skip the search.

| Flow steering | Services | Per actor | Longest wait / gap | Waiting actor-frames before ticket / blocked after / other |
| --- | ---: | ---: | ---: | ---: |
| Spatial | 3,200 | 50 | 179 / 200 | 406,412 / 153,544 / 3,256 |
| Top-down or side-view | 3,336 | 52–53 | 170 / 192 | 403,340 / 153,288 / 3,376 |

All 18 combinations of mode, entry point and fixed, reversed or
rotating order served every actor. At cutoff eight held guides,
40 waited for admission and 16 held blocked tickets. All drained
within 178 more frames including holds. A paced host with the same
spatial detour got 48–49 per actor and a worst gap of 208.

A continuously eligible walker keeps one valid order, steps and
collects each frame and can fit the available resources. For this
homogeneous wave assume eight places open together and a full batch
can start every 25 spatial or 24 planar frames including the hold.
Eight batches bound the return gap at 200 or 192 frames. With other
workloads use the number of preceding eligible walkers plus one,
divide by guaranteed useful starts per window, round up and multiply
by the window length. Include the hold before reissue. There is no
deadline if releases, work or collection can stall indefinitely.

With one ticket and a new target each frame, a steady spatial peer
previously got no service for all 128 frames. It now moves on frame 4.
At one operation with two tickets, 12 alternating A*/Flow orders
gave 112 spatial and 204 planar services in 1,024 frames, matching
M5F. The longest waits rose one frame to 121 and 61. Skipping an
empty frozen tail recovered the extra turn spent on admission.

### First movement from one command per actor

Cycle origins X = 10–13 to keep occupancy within each voxel's limit.
Release on first movement. All 1,000 started without host retries,
with identical module and controller traces.

| Case | Median | p95 | p99 | Last |
| --- | ---: | ---: | ---: | ---: |
| Spatial A* | 128 | 240 | 250 | 253 |
| Spatial Flow | 133 | 246 | 256 | 258 |
| Both planar A* modes | 126 | 239 | 249 | 251 |
| Both planar Flow modes | 306 | 580 | 605 | 610 |

Planar Flow previously finished starting on 595. Offering tickets at
the frame boundary changes which origins share a build. Preventing
same-frame seat reuse on M5F reproduced all 1,000 new starts.
Grouping 250 orders per origin instead gave 256 on both builds.
Keep host order stable. Recheck the interleaved wave in M5H.

On .NET 10 x64, setup grew by 152 B per world and 8 B per actor.
The first ticket shortage adds a reusable 56 B node per session.
Rejected planar replacements allocated 0 B. Tickets stayed at
360 B spatial, 536 B top-down and 592 B side-view.
These storage and start-time tradeoffs were accepted for M5G.

### Cost of waiting

Compare the same 10,000 fixed-order Flow frames with M5F. Time the
standalone host from issuing orders through committing movement,
excluding setup and drain. Use three paired launches (AB, BA, AB)
on Windows x64, .NET 10 Release, one pinned thread and tiering off.
Under sustained pressure a blocked order can now sleep until a
reader returns instead of repeatedly rebuilding its request.

| Mode | Median change in CPU cycles | Allocated bytes M5F → M5G |
| --- | ---: | ---: |
| Spatial | −77.6% | 14,438,112 → 2,377,120 |
| Top-down | −78.5% | 64,353,496 → 11,843,872 |
| Side-view | −85.9% | 71,714,520 → 12,886,624 |

The one-operation mix used similar cycles in spatial and 21% and
29% fewer in top-down and side-view. It allocated an extra 672 B
spatial or 432 B planar over the whole run. With eight walkers and
no pressure, allocations across 2,944 frames after 128 warmup
frames matched M5F in all three modes. The small top-down warm change
reversed on six additional pairs (−0.07% median cycles across nine).

## M5H — Size defaults for readers and reduce sampling storage

**Implemented on develop.** Leave room for walkers using yesterday’s
guides alongside new orders. Keep each cohort small enough to start
delivering early. See [host sizing](../../site/guides/Pathing.md#sizing-a-crowd)
and [migration](../../MIGRATION.md#check-your-crowd-settings-before-resuming-lockstep).

| Resource | M5G | M5H | Deciding control |
| --- | ---: | ---: | --- |
| Concurrent queries / snapshots | 8 / 8 | 8 / 8 | One query slot excluded an opposite-family Immediate request during Scheduled work. Two or four slots truncated an eight-item batch. |
| Tickets / descriptor bytes | 8 / 64 KiB | 65 / 128 KiB | 64 orders and a replacement. With 91-character map and policy IDs, 64 side-view orders used 65,664 B. One byte less admitted 63. |
| Active places per pool | 8 | 128 | A pin can occupy place 64 before delivery. A second wave may start before the first releases. |
| Active bytes per pool | 4 MiB | 80 MiB | 32 MiB held long routes but prevented continuation with transitions enabled. Both pools can cover 65 simultaneous default-sized reservations. |
| Candidates / operations per frame | 1 / 64 | 32 / 96 | Retain early delivery while limiting the cost of larger batches. Keep 256 nodes and 256 edges. |

These are independent ceilings. Explicit limits still apply. On Windows
x64 .NET 10 Release with the pinned siblings and `b5ed8c37` as baseline,
changing the defaults added about 127 kB to 78.19 MB of world setup.
Higher active byte ceilings allocate nothing until used. Retaining data
for that many readers can grow memory substantially. No cache, save,
batch or per-query budget changed. A public client compiled against M5G
picked up the new default world immediately but kept 8 / 65,536 / 1 / 64
when calling the constructor with omitted arguments until rebuilt.

### Sampling and lifetime

Use the [M5B overlap host](#size-for-simultaneous-readers), including
the five-character IDs and 83,400 descriptor bytes. With one, two, four
and eight workspaces, setup dropped from 33.19 / 40.78 / 55.96 / 86.31 MB
to 26.44 / 34.03 / 49.21 / 79.56 MB. At four workspaces, forced collection
after submission found 49,432,368 B above the pre-world baseline. After
release it was 49,324,368 B and after disposal 47,874,120 B with the
context rooted. Release the context too. First / median / p95 / p99 /
last transfers stayed at 1 / 15 / 29 / 30 / 30. Submission cost 108,000 B.
Collection frames, first 1,000 primed leases and warm reuse allocated 0 B.

Alternate X = 22 + i and 39 − i on the same line toward 0. Compare
2,048 samples on each independent reader with parallel execution, dispose
and repeat. Snapshot / reader limits 8/1,300, 8/8, 8/2 and 1/8 matched
target hashes. First displaced sample in a fresh process cost 840 B on
both builds, then 0 B. Three paired launches (AB, BA, AB, tiering off,
one pinned core) measured 256 complete frames per run, sampling up to
64 leases. At 8/1,300 the median frame averaged about 143 → 138 µs.
Smaller controls overlapped. Warm frames allocated 0 B.

[Slot reuse](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationWorldGraphStoreTests.cs)
survives nested acquisition, publication and out-of-order returns.
[Reader tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationFlowFieldGuideTests.cs)
interrupt a rebase, borrow a different checkout, exhaust snapshots,
reset the cache and retry with a recycled handle. Only temporary covered
addresses move between readers. A partial cursor restarts on the next
lookup. Disposal releases the buffers once all active leases detach.

### How much to hold

On a 96-cell Solid line, use the [burst budget](#m5b-burst-baseline)
and five-character IDs. Hold 64 results from 95 to 0 or to 0…63.
Both algorithms in all three modes and a mixed rotation succeeded.
The mixed case used 53 spatial A* or planar places and 11 spatial Flow
places. Keep completed tickets until collection in the
[replacement control](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs).
For eight transition-enabled Immediate requests the 4 MiB limit admitted
three A* or four Flow requests. At 16 MiB all eight fit.

For a 4,096-cell line from 4,095 to 0…63, allow 4,096 expansions,
131,072 edges, two million lookups and no transitions. With 4 / 8 /
16 / 32 MiB active, spatial A* without simplification held 8 / 18 /
36 / 64 guides. Spatial Flow held 13 / 26 / 53 / 64. Top-down A* and
side-view Flow each held 18 / 36 / 64 / 64. Peak active plus reserved
bytes were 29,447,528 / 20,229,080 / 14,597,888 respectively.

The [reversed gate](#what-changed-after-the-first-start) also needs
room for worst-case proofs. At 64 reader slots, 32 MiB and 32 candidates,
the last Flow walker moved on 174. Adding one reader slot let the
scheduler reuse work and cut expansions from 1,674 to 244. Adding only
a ticket did nothing. Enabling transitions in the query, even without
adding any links, raised the worst-case reservation. At 65 MiB the last
start was 175, at 66 MiB it was 51 (64 operations). Keep 80 MiB to fit
a full 65-order wave including the larger A* reservations.

### Starting and moving together

Replay the [M5G cyclic line](#first-movement-from-one-command-per-actor)
with `CreateOwned()` and release on first motion. Standalone and
Navigator traces matched through all six combinations. Each actor got
one order. Holding the old 16 tickets, eight readers and eight candidates
reproduced the original frame 610 planar Flow result.

| Last start | 64 walkers, M5G defaults | 64 walkers, M5H | 1,000 walkers, M5H |
| --- | ---: | ---: | ---: |
| Spatial A* | 130 | 10 | 117 |
| Spatial Flow | 154 | 12 | 99 |
| Top-down A* | 129 | 14 | 197 |
| Side-view A* | 129 | 17 | 246 |
| Both planar Flow modes | 221 | 9 | 129 |

Keep 32 candidates. In the 64-ticket, 64-reader control, doubling
32 to 64 bought one frame on planar Flow and none elsewhere. With the
chosen storage, 64 / 96 / 128 operations moved the last of 1,000
spatial A* walkers on 169 / 117 / 89, spatial Flow on 143 / 99 / 83
and planar Flow on 161 / 129 / 119. The 96 setting kept most of the
total CPU savings. Directional A* frame p99 at 1,000 measured 6.06 /
6.20 / 8.77 million thread cycles. At 64, side-view Flow rose from
1.68 to 2.62 to 2.91 million. Do not assume a lower peak.

In the [10,000-frame hold test](#who-moved-under-sustained-demand),
64 actors each took 385 spatial or 417 planar turns. Longest return
gaps were 28 and 24 frames. No actor missed a turn or lost a hold.
Both algorithms matched between controllers and modules. Explicit
one-operation controls retained their throughput.

For [#068](../benchmark-signal-hardening-backlog.md#trb-benchmark-068---cold-flow-crowd-starts),
keep the [wide gate](#how-much-of-the-crowd-has-moved), group settings
and commands constant. Count the first two starts separately.

| Settings | First / second, far first | First / second, near first | Moving by 512, far / near |
| --- | ---: | ---: | ---: |
| Default world | 164 / 164 | 16 / 170 | 256 / 257 |
| Same queue, 1,008 readers and 96 MiB | 164 / 164 | 16 / 170 | 1,000 / 1,000 |

With 65 tickets, 128 KiB of descriptors, 32 candidates and 96 operations,
the larger pool moved everyone by frame 298 / 300. All arrived on
756 / 762. With 64 operations instead of 96, increasing tickets from
65 to 1,008 delayed near-first second movement from 171 to 320.
Keep the smaller queue when scaling readers.

On the reversed 100-walker wall, first size the map work. Use 10,000
nodes, 10,098 candidate addresses and 4,096 trace intervals, one query
slot, group 7 and the [wall inputs](../issue-tracker.md#trb-issue-195---a-full-direct-ray-workspace-can-strand-a-scheduled-walker).
These measurements predate the direct-ray fix. See [M6](#start-the-second-walker-too) for
4,096 addresses too. If the direct trace exceeds its buffer, the walker
can now request a guide.
With 65 tickets, 128 readers, 80 MiB and 96 operations the first /
median / last starts were 919 / 1,010 / 2,055, arrival 3,907 and
19,764 expansions. Fitting the entire cohort at 100 tickets, 101 readers
and 96 MiB gave 919 / 1,023 / 1,086, arrival 2,955 and 9,895 expansions.
At 64 operations and 100 tickets, 32 MiB forced 299,925 expansions
despite just 2.33 MB peak live and reserved. The scheduler needs room
for worst-case readers before it can safely continue a search.

### Busy frames at the gate

Run [the reversed gate](#what-changed-after-the-first-start) with
group 7, a spatial Navigator per walker and no physics. For N walkers
use eight per row, depth max(12, 4 + N / 8) and the same one-cell opening.
Only the larger scenes extend the approach. Beyond 128 increase the active
reader count to N. Compare whole fixed steps through last arrival, including
controller work. Use a pinned Windows thread, tiering off, one warmup and
medians of three runs. P99 is a frame statistic within each trip.

| Walkers | Last start A* / Flow | Last arrival A* / Flow | Frame p99, million cycles A* / Flow | Frame p99, ms A* / Flow |
| ---: | ---: | ---: | ---: | ---: |
| 8 | 8 / 22 | 180 / 225 | 4.02 / 1.15 | 1.12 / 0.67 |
| 16 | 12 / 23 | 161 / 196 | 5.00 / 2.50 | 1.68 / 1.15 |
| 32 | 15 / 24 | 174 / 169 | 7.49 / 4.41 | 3.05 / 2.70 |
| 64 | 34 / 32 | 184 / 192 | 11.08 / 9.53 | 5.61 / 5.57 |
| 128 | 126 / 56 | 281 / 299 | 27.70 / 22.50 | 10.40 / 9.54 |
| 192 | 291 / 80 | 437 / 402 | 40.97 / 31.78 | 13.96 / 11.82 |

Each group cleared the gate in three identical replays. At 64 the
M5G defaults started the last walker on 787 / 622 and finished on
926 / 1,049. Frame p99 was 3.96 / 2.91 million cycles. The new
defaults spend more on busy frames and less across the trip (1,167 →
1,038 and 1,255 → 985 million cycles). Allocations during the trip
fell from 149,280 to 128,400 B for A* and 240,064 to 155,976 B for Flow.
Keep the earlier starts and the extra world storage. See [M6’s breakdown](#where-the-frame-goes)
and [#071](../benchmark-signal-hardening-backlog.md#trb-benchmark-071---busy-crowd-frames). These measurements include no collisions, game logic or rendering.

At 32 Hz each tick has 31.25 ms for the whole simulation. Repeating
on a second logical processor gave the same starts and arrivals.
Across both runs p99 elapsed time took 15–19% of a tick at 64 walkers,
29–34% at 128 and 38–46% at 192. Measure elapsed time separately from
thread cycles. The deeper scenes also change travel distance and how
walkers queue at the opening, so these ratios describe this gate only.

After [#195](../issue-tracker.md#trb-issue-195---a-full-direct-ray-workspace-can-strand-a-scheduled-walker),
repeat the 64-walker gate against `35b877c9` with the same runner and
four paired launches, reversing the order twice. Across 16 warm trips
per algorithm and build, frame-by-frame position hashes, allocation
counts, search work and arrivals matched. Median trip cycles moved
+0.1% for A* and +0.4% for Flow. Both signs occurred across launches.

## M6 — Verify the whole crowd

**Complete at `40f1b3d3`.** Submit ordinary Scheduled orders, keep
each result independent and let a ready walker leave. A compatible
wave can use one reverse search even if it publishes several fields.
The search still has to fit. Extra tickets can actually delay movement.

The baseline is `845b45b8`, with the same runtime as M1. Use the same
build, settings, stable IDs and command order across peers. Replay
matched within each build. Changed start times can change dodges and
final positions across builds. See [upgrading](../../MIGRATION.md),
[host sizing](../../site/guides/Pathing.md#sizing-a-crowd) and
[fixed-frame ownership](../../site/guides/NavSteering.md#scheduled-acquisition-and-moving-origins).
No new batch API, module requirement or save format. Cold restore keeps
intent and accepted pose. It reacquires guidance and a turn in the queue.

### Start the second walker too

Repeat the [wide gate](#how-much-of-the-crowd-has-moved) at 32 Hz.
First count **committed steps**, then check every arrival. With far
starts first, N + 8 tickets and readers, 96 MiB active, eight candidates
and 64 operations, one field served each trip. At 1, 2, 10, 64, 100,
500, 1,000 and 1,024 actors the last starts changed from 182, 182, 186,
214, 232, 438, 696 and 709 to 182, 164, 168, 196, 213, 431, 681 and
693. Everyone finished, with no second wait.

For 1,000 walkers allow 32 candidates, 96 operations and 256 edges.
Use 1 MiB of descriptors for the two larger-reader cases to isolate
ticket count. The short queue also fit in the default 128 KiB.
Near first moves order 991 to the front.

| Tickets / readers / active MiB | Order | First / second / median / last start | Arrived by | Expansions / edges |
| --- | --- | ---: | ---: | ---: |
| 65 / 128 / 80 (defaults) | Far | 164 / 164 / 880 / 1,366 | 1,718 | 1,715 / 39,024 |
| Same | Near | 16 / 170 / 884 / 1,372 | 1,728 | 1,715 / 39,024 |
| 65 / 1,008 / 96 | Far | 164 / 164 / 231 / 298 | 756 | 1,715 / 39,024 |
| Same | Near | 16 / 170 / 233 / 300 | 762 | 1,715 / 39,024 |
| 1,008 / 1,008 / 96 | Far | 182 / 182 / 244 / 306 | 774 | 1,715 / 39,024 |
| Same | Near | 17 / 320 / 382 / 444 | 912 | 1,878 / 42,569 |

With 65 tickets both fields shared a search and spent 3,430 node
credits. The larger wave fell back to separate builds at this ceiling.
At eight candidates and 64 operations the near-first second start was
195 versus 695 and the last 687 versus 1,193. Even the 170-frame wait is over
five seconds. [#068 isolated both waits](#what-held-up-the-second-walker).

Repeat the [100-walker wall](#starting-and-moving-together) after
[#195](../issue-tracker.md#trb-issue-195---a-full-direct-ray-workspace-can-strand-a-scheduled-walker).
With 4,096 candidate addresses and intervals all arrived. At 65 tickets,
128 readers and 80 MiB, starts were 919 / 1,010 / 2,055, last arrival
3,989 and expansions 19,764. At 100 / 101 / 96 MiB, 31 publications
took one search (9,895 expansions), starts 919 / 1,023 / 1,086 and
arrival 3,024. Peak leased plus reserved was 23,127,672 B. With 10,098
addresses starts matched and arrival was 2,955. The smaller ray buffer
can still change later shortcuts.

The [cache control](#what-each-phase-saved) held all 100 results.
With 64 operations and one candidate, first / median / last transfers
were 918 / 1,231 / 1,304 with caching and 918 / 2,153 / 3,162 without.
All 299,925 rows matched the individual queries and all leases went
stale on edit. The intermediate refusal did not recur with status
logging. Reopen on a captured order, capacity snapshot and status.

#### What held up the second walker

For [#068](../benchmark-signal-hardening-backlog.md#trb-benchmark-068---cold-flow-crowd-starts)
repeat the [wide gate](#how-much-of-the-crowd-has-moved) on `4924dc0c`
with its CI pins, Windows x64, .NET 10 Release, i7-9700K. Use the M6
disposable Navigator replay with 1,008 readers, 96 MiB active, 1 MiB
descriptors, 96 operations and 32 candidates unless specified. Count
from the order frame (1), after committing motion. Trace scheduler
credits separately from timing.

- **65 tickets, near first.** The first 163 expansions and 3,545 edges
  produced a field on 15. One walker moved on 16. Flow checked the 64
  followers on 15–22, then resumed on 22. The remaining 35,479 edges
  alone need 139 frames at 256 per frame. Publication finished on 169.
  Both fields together used 4,000 endpoint candidates and 3,430 node
  credits. Far first needed the same totals in one field.
- **1,008 tickets.** Near first checked 999 followers at four candidates
  each on 16–140. At eight candidates and 64 operations it took 16–515.
  The second starts differed by exactly those 375 frames. Raising only
  operations from 96 to 1,024 moved queue discovery up front but left
  the second start at 320. Raising only candidates to 128 reached 258,
  with operations now limiting offers.
- **Headroom.** At 96 MiB the large wave could not guarantee space for
  continuation. The second build repeated the first 3,545 edges and
  total candidate charges reached 7,996. Even far first spent 6,860
  node credits on the ordinary publication path. At 512 MiB near first
  recovered the single search and 4,000 candidates, but still needed
  125 frames to offer the first field. The second walker moved on 287.

**Opening wave.** Keep actor IDs fixed. Pick the 64 closest starts by
Manhattan distance to (41, 3), breaking ties by ascending actor index.
Send 991 first, then
the other 63 by decreasing distance with the same tie break. Submit
everyone else in index order, so the 65th ticket is the distant start
0. Distance only predicts coverage on this uniform floor. Every start
still needs proof. This host choice produced three fields in one search
(1,715 expansions, 39,024 edges, 3,665 node credits). Changing just
the first Navigator `Simulate()` order reproduced the full trajectory
hash from changing both command and prepare order. Changing only command
order reproduced the far-first control.

Starting with the outermost of those 64 instead delivered the first
two on 38 and all 64 by 45. Filling **all 65** places with nearby
starts instead left no distant request in the cohort. Edges rose to
47,889 and the last start moved from 297 to 334. Sorting nearest first
and reversing every chunk of 65 (including ties) spent 420,221 edges
by frame 2,000 with only 845 arrivals.

**Cost and delivery.** Run the cold map after warming the process,
with tiering and concurrent GC off on logical CPU 6. Include first
commands through the world's late step, excluding setup, order sorting
and instrumentation. Report median nearest-rank frame times across
three trips including reversed case order. First movement counts
include walkers who have since finished. Every listed trip matched
its own replay hash and finished without a second wait.

| Order | Tickets / edges | First / second / median / p95 / last start | Started by 64 / 512 | Last arrival | Frame p95 / p99 ms, 1–512 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Far | 65 / 256 | 164 / 164 / 231 / 292 / 298 | 0 / 1,000 | 756 | 19.43 / 22.45 |
| Near | 65 / 256 | 16 / 170 / 233 / 294 / 300 | 1 / 1,000 | 762 | 19.78 / 22.95 |
| Opening wave | 65 / 256 | 16 / 43 / 232 / 293 / 299 | 64 / 1,000 | 765 | 17.98 / 19.27 |
| Far | 65 / 1,024 | 50 / 50 / 117 / 178 / 184 | 114 / 1,000 | 642 | 18.91 / 20.47 |
| Near | 65 / 1,024 | 6 / 56 / 119 / 180 / 186 | 103 / 1,000 | 648 | 19.61 / 23.21 |
| Near, 64 candidates | 65 / 4,096 | 4 / 24 / 67 / 109 / 113 | 462 / 1,000 | 616 | 22.77 / 25.48 |
| Far | 1,008 / 256 | 182 / 182 / 244 / 300 / 306 | 0 / 1,000 | 774 | 21.55 / 24.04 |
| Near | 1,008 / 256 | 17 / 320 / 382 / 438 / 444 | 1 / 1,000 | 912 | 21.39 / 25.17 |
| Near, 8 candidates, 64 operations | 1,008 / 256 | 17 / 695 / 943 / 1,168 / 1,193 | 1 / 1 | 1,534 | 3.50 / 4.67 |

Keep the [choice with the host](../../site/guides/Pathing.md#sizing-a-crowd).
At 65 tickets near first, raising only edges to 1,024 kept frame
allocations at 1,024,640 B over the trip. Frame p95 over the first 64
rose from 5.28 to 5.91 ms. At 4,096 edges and 64 candidates it reached
15.40 ms. Individual frames could exceed the 31.25 ms step even at
256 edges. The opening wave added 4,656–8,264 B and three frames to the
last arrival. The guide's 128 KiB descriptor setting reproduced the 65-ticket
near and opening results at both 256 and 1,024 edges.

The [split gate](#shared-rebuild-after-publication) reproduced all 192
rows, including first moves beyond the gate on 13–14 for Flow and
46–48 for A*. All 576 [competition cases](#who-gets-the-last-lease)
matched the recorded control, including transfer frames and outcomes.

### Whole trips and busy frames

Use the [64-walker gate](#busy-frames-at-the-gate), reversed starts,
group 7, default weights and one Navigator per actor. Medians of four
complete trips per build across two balanced launch pairs on Windows
x64, .NET 10 Release, logical CPU 6, tiering and concurrent GC off.
Discard one warmup per launch. Include commands through the last
commit, exclude setup. Clock times are machine-specific. Read p95,
p99 and maximum within each trip. The first live guide and first step
coincided here. The fixed comparison allows 65 tickets, 128 readers,
96 MiB, 64 operations and 16 candidates.

| Build and order | First / median / last start | Finish | Builds / node / edge credits | Trip M cycles | Frame p95 / p99 / max ms | Trip B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Original defaults, Flow | 21 / 400 / 858 | 1,112 | 8 / 8,201 / 35,793 | 1,248 | 0.70 / 1.11 / 3.55 | 231,312 |
| Final defaults, Flow | 17 / 25 / 32 | 192 | 8 / 735 / 5,168 | 965 | 2.64 / 4.21 / 5.05 | 152,520 |
| Original defaults, A* | 6 / 277 / 793 | 944 | 65 / 5,679 / 8,574 | 1,701 | 1.15 / 1.85 / 4.72 | 1,154,500 |
| Final defaults, A* | 3 / 21 / 34 | 184 | 60 / 5,449 / 8,299 | 1,048 | 3.67 / 5.11 / 5.66 | 125,388 |
| Original fixed, Flow | 19 / 54 / 197 | 389 | 8 / 8,201 / 35,793 | 938 | 1.60 / 2.56 / 3.40 | 220,112 |
| Final fixed, Flow | 18 / 33 / 44 | 205 | 8 / 735 / 5,168 | 971 | 3.37 / 5.40 / 7.85 | 147,576 |

Default Flow and A* peaked at 57 and 58 active slots, 404,360 and
555,856 B leased plus reserved. Flow held up to 23,680 B of endpoint
proofs. Subsequent waiting fell from 8,098 to 163 actor-frames for Flow
and 3,090 to 13 for A*. With fixed pacing Flow packed more work into
fewer frames. Zero weights cut trip cycles from 362 to 235 million
at that pacing. Veto every seventeenth frame and all 64 still arrived
by 213 (previously 410). At one operation, ten walkers started by
120 versus 164 and finished by 351 versus 363. One walker at fixed
pacing started on 24 and arrived on 168 in both builds.

### Where the frame goes

At default p99 by cycles, Flow rose from 2.75 to 9.06 million and
A* from 4.89 to 11.44 million. Median moving counts on those frames
rose from 17 to 58 and 8.5 to 53. The world step used about 5% for
Flow and 47% for A*. A search-heavy A* frame and a crowded movement
frame have different causes.

Instrument two separate replays of each gate. Take medians across
frames with at least 75% moving. Time the original calls, then run
the local calculation again with zero weights at each identical input
and discard its output. Positions and active counts matched. Times in
µs include instrumentation. The scan is **inside** local steering.

| Walkers | Prepare route | Select target | Local steering | Of which scan | Zero-weight calculation | Check step | Occupancy commit | Update group |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 64 Flow | 196 | 68 | 974 | 942 | 5 | 266 | 16 | 97 |
| 64 A* | 100 | 43 | 1,192 | 1,157 | 5 | 345 | 15 | 100 |
| 128 Flow | 328 | 163 | 3,210 | 3,146 | 11 | 497 | 29 | 343 |
| 128 A* | 290 | 93 | 4,520 | 4,443 | 12 | 680 | 30 | 364 |

**What costs the most inside the scan?** Repeat the calculation after
the real one and discard its result. In a disposable build omit either
registration validation or the call to `LocalSteering.Add` including the
peer direction. Also stop just after collecting residents. Use the same
75% threshold, two launches in reverse order and two measured trips
each after warmup. Positions and moving counts matched throughout.
These medians in µs measure a second call on warm data. Differences
indicate where to investigate. They cannot be added or taken as savings.

| Walkers | Full repeat | Skip registration | Skip group sum | Skip both | Residents only |
| --- | ---: | ---: | ---: | ---: | ---: |
| 64 Flow | 858 | 705 | 427 | 294 | 172 |
| 64 A* | 1,082 | 890 | 503 | 342 | 200 |
| 128 Flow | 3,230 | 2,570 | 1,592 | 1,037 | 659 |
| 128 A* | 5,025 | 3,736 | 2,230 | 1,392 | 800 |

[#071](#what-separation-costs) isolated the shared group calculation
with registration checks enabled in every real step.

**Physics control.** With floor support enabled and
actor-to-actor collisions disabled, toggle a physical blocker in the
opening. Through first contact all 64 proposals matched. Median
Gravitas resolve time on that frame was 856 → 984 µs for A* (38)
and 766 → 731 µs for Flow (36). Four measured runs after warmup,
alternating order. With the blocker, mean resolve over 96 frames rose
from 1.10 to 1.94 ms and 0.95 to 1.03 ms respectively. Routes diverge
after impact. Use the later frames only to compare whole workloads.

Six more alternating launch pairs with one warmup and three measured
trips each isolated the pacing cost. Take the median within each launch,
then across launches. With 65 tickets, 128 readers and 96 MiB,
64 operations / 16 candidates increased median
trip cycles from 903 to 922 million (+2.1%). With 96 / 32 it was
889 to 947 million (+6.5%) with starts complete on 32 versus 174,
arrival 192 versus 348 and distance 1,018 versus 989. Every pair
showed the increase. At 64 / 16 with zero weights, cycles fell 33%
overall and improved in all six pairs. Keep the earlier starts and
compare the accepted cost in [#071](#what-separation-costs).

The [warm line](../benchmark-signal-hardening-backlog.md#trb-benchmark-070---identical-warm-spatial-flow-orders)
kept transfer frames 2–17 and 1–250 for 64 and 1,000 readers,
360 B per ticket and identical costs. Against `9bc2d3cd`, median
cycles per wave went from 1.203 to 1.230 million and 18.874 to
19.037 million. The paired deltas changed sign. With phase clocks
all four pairs cost more. At 1,000, median submit / world step /
collect and dispose went from 98 / 4,963 / 298 to 103 / 5,175 / 309 µs.
The world step dominates. Keep the live capacity guard. The small
difference still needs attribution before changing it.

#### What separation costs

For [#071](../benchmark-signal-hardening-backlog.md#trb-benchmark-071---busy-crowd-frames)
repeat the [reversed gate](#whole-trips-and-busy-frames) on `2addd2f6`
and its CI pins. Keep every real movement calculation intact. After
each one, repeat local steering on warm data and discard its answer.
Time frames with at least 75% moving across two trips after warmup.
Each column removes another part of the repeat only. All four runs
matched on movement, route work and arrival.

| Walkers | Full repeat µs | Without separation | Also omit alignment and center sums | Also omit peer direction and count |
| --- | ---: | ---: | ---: | ---: |
| 64 Flow | 713 | 461 | 445 | 415 |
| 64 A* | 853 | 544 | 525 | 485 |
| 128 Flow | 2,496 | 1,642 | 1,579 | 1,492 |
| 128 A* | 3,580 | 2,309 | 2,248 | 2,096 |

Separation dominated the group arithmetic. Keep the two rounded
products per component. With range 15/4 and offset (9/8, 0, 3/2),
combining the scales first changes both horizontal components by one
raw unit. A disposable 1,024-entry distance and reciprocal cache saved
another 2–4% in early trials but cost 24 KiB per pooled workspace.
Prefer the arithmetic improvement without retained storage.

**Whole trips.** Repeat the balanced launch pairs above on an i7-9700K,
.NET 10.0.16, with the pinned FixedMathSharp `13911fc0` and then both
changes together. FixedMathSharp rounds the signed product to even and
computes a unit reciprocal with one ordinary quotient and remainder.
Trailblazer skips zero vertical terms for level neighbors and reuses
the planar candidate ID for group lookup and ranking. The full scan ran.
Each row gives the median of four measured trips after warmup.

| Defaults | First / last start | Last arrival | Trip M cycles | Frame p99 M cycles | Frame p99 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| 64 Flow | 17 / 32 | 192 | 858 → 752 | 8.27 → 7.81 | 3.13 → 3.06 |
| 64 A* | 3 / 34 | 184 | 911 → 803 | 10.58 → 10.47 | 4.05 → 3.56 |
| 128 Flow | 34 / 56 | 299 | 2,733 → 2,367 | 19.77 → 17.31 | 6.68 → 5.92 |
| 128 A* | 4 / 126 | 281 | 3,200 → 2,771 | 24.09 → 21.29 | 7.95 → 7.91 |

At the fixed 64-walker Flow limits, 96 / 32 and 64 / 16 fell from
861 to 757 and 837 to 736 million cycles. Zero weights at 64 / 16
fell from 230 to 228 million. The earlier M6 percentages used an
older scheduler as the baseline. These comparisons keep the scheduler
fixed. Position hashes, arrival frames, turns, holds, offset finishes,
search work and median allocation totals matched. A separate pair
with tiered compilation enabled saved 14–18% on the default trips.
With only FixedMathSharp updated as the control, the steering edits
saved another 3–4% across the defaults in one pair of three trips.

**Arithmetic control.** On this x64 JIT, asking for both quotient and
remainder emitted two hardware divides. Subtracting quotient times
divisor from the numerator needs just one. That product always fits.
In FixedMathSharp run `fixed64-arithmetic -j Short -i` and compare
`AddSubtractMultiply`, `Divide` and `MultiplyDivideOperatorChainOrdinary`.
Mean times went from 1.63 to 0.99, 4.62 to 3.31 and 4.86 to 3.51 µs
respectively with no measured allocations. Use the complete trips
above to judge the effect on navigation.

**First use.** In a separate process, divide 1,024 signed values by
two before doing any other division. Alternate launch order over 20
pairs. On the .NET 10 JIT the portable `netstandard2.1` build took
4.04 → 4.10 million median cycles, slower in 16 pairs. Keep the
power-of-two helper and accept this one-time cost of about 67,000
cycles (1.7%, roughly 20 µs here). The `net10.0` build took 3.89 →
3.75 million. After warmup, cycling through the same inputs for a
million divisions saved 24% and 36% respectively and 19% under
Windows x64 NativeAOT. This measures scalar arithmetic only.

**Other hosts.** On a flat top-down map, start 64 or 128 steering-only
Navigators in eight columns at (2, 1), radius ¼, with a group 7 Flow
order to cell (22, 1, 9). Accept each ⅛-unit proposal. Over frames
17–80, enabling default local weights gave 349 → 311 and 861 → 753
million cycles. Target hashes and movement counts matched, including
when vetoing all steps or disabling weights. Frame allocations stayed
at 0 and 1,632 B over those 64 accepted frames respectively.

Repeat the 96-frame physics control with the floor enabled in both
the body collision filter and the support mask. With the blocker,
median total time fell from 366 to 335 ms for A* and 271 to 250 ms
for Flow. With the opening clear it fell from 350 to 314 and 271 to
249 ms. Requested and accepted X/Z hashes and counts of bodies with
at least one CCD iteration matched frame by frame. Every body had
support throughout.

### Recovery and spacing

Repeat [the 128 reversed orders](#what-changed-after-the-first-start).
Starts went from 37 / 65 / 515 to 32 / 60 / 106. Median / p95 / last
arrival went from 653 / 694 / 757 to 243 / 334 / 391. Of 128, 108
finished earlier, two tied and 18 later. Subsequent waits fell from
26,930 to 2,360 actor-frames and turns over 90° between moving steps
from 849 to 786. Total distance grew from 2,501 to 2,524. No holds
or failures. After aligning first steps, actor 31 diverged on step
two and 97 after 65 matching frames. They finished on 333 and 199
instead of 670 and 587. The [#069](../benchmark-signal-hardening-backlog.md#trb-benchmark-069---late-arrivals-after-earlier-reacquisition)
tail did not survive integration.

On the [M1 gates](#when-walkers-start), Navigator and standalone
modules matched across 32 pairs of 64-walker trips, including priming,
displacement and replacement. All 4,096 arrived without stuck retries.
Across 312 planar journeys per build the two entry points agreed.
Both planar modes moved the 1,000th Flow walker on frame 129 with
the defaults. The [13-walker replay](#what-changed-for-planar-walkers)
reproduced 52 → 43 ungrouped and 46 → 50 in top-down group 7. Group 7
changed targets four times instead of three. Two walkers turned back
to offsets they had passed.
The defaults finished on 41. All three runs occupied six distinct
positions. Earlier departures cannot guarantee spacing.

For [F1](2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough)
keep fixed pacing, disable groups and local weights and give walker
j = 63 − i a goal (12 + j % 8, 1 + floor(j / 8)) instead of (16, 5).
All 64 reached their exact targets. Flow went from 8 to 64 builds,
last start 44 to 1,143, arrival 196 to 1,281 and 170 to 998 million
cycles. A* went from 56 to 64 builds, 35 to 59, 179 to 202 and 309
to 300 million. This changes travel distances too. Compare exclusive
places with shared approaches before paying for one field per place.

### Boundaries and ownership

- On sparse lines of eight Solid cells with a toll on cell 6, send the
  other seven starts toward the last cell, nearest or farthest first.
  Use rectangular, flat and pointy hex, then two rectangular maps of
  four cells joined automatically. With cache on and off and one
  candidate, node, edge and operation per frame, two runs gave 224
  successful leases. All 896 moving samples and 224 arrivals matched
  uncached Immediate costs, targets and headings. Each wave spent 14
  candidates. Peak proof storage was 3,840 B near first and zero far
  first. All charges drained.
- Replayed the [competition controls](#who-gets-the-last-lease) including
  2,040 frozen waves, 1,680 interleavings, 4,320 spare-capacity cases
  and 576 single or reversed-batch rivals. The latter changed timing in
  520 cases while preserving terminal outcomes. A held Immediate result
  can still take the last reader before a later checkout. Keep that
  outcome visible. Releasing promptly and matching the event rather
  than its frame distinguishes pressure from a change in ownership.
- Repeated 1,485 turnover, 1,152 pressure, 1,944 byte-boundary and 463
  lifecycle cases. Outcomes matched the controls, including expected
  refusals. Checked cancellations, mixed media, regional endpoints,
  publication, reset and cold JSON and MemoryPack restoration. Planar
  checks included 48 restores. With 16 tickets, eight readers and
  24-frame holds, each of 64 planar actors took 52–53 turns in 10,000
  frames across fixed, reversed and rotating order. With defaults each
  took 417. No starvation in these runs.

### Shared rebuild after publication

Repeat [C6](../done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#after-publication)
at 32 Hz with default limits. On a 12 × 12 floor suppress (6, 5),
leaving the bypass at (6, 11). For i = 0…63, j = 5i % 32, use
Z = 2 + floor(j / 4) and index X by j % 4 into [1, 2, 3, 4] before
the gate or [7, 8, 9, 11] beyond it. Target (10, 5), radius ¼ body,
speed four, zero local weights. Compare cold orders on the edited
graph with retaining or releasing the 64 stale results primed through
Immediate before the edit. Measure reacquisition after publication
separately from priming. In two runs of 192 cases (6,336 walkers each),
the moving poses and step counts matched across the three variants.

| Scheduled exact | Builds / followers | Expanded / edges | First steps before / beyond gate | Last arrival | Peak leased B cold → held |
| --- | ---: | ---: | ---: | ---: | ---: |
| A* | 32 / 0 | 2,731 / 11,227 | 4–46 / 46–48 | 199 | 90,880 → 182,424 |
| Flow | 1 / 31 | 127 / 2,502 | 12–13 / 13–14 | 187 | 10,312 → 30,096 |

Only 32 needed graph work. The other half could walk directly but
still waited behind the earlier orders. An arrival radius of ¼ required
all 64 graph answers and 640 endpoint candidates instead of 64.
A* built 64, Flow built one. An edit on a distant map left the exact
leases valid with no rebuild. Regional endpoints depend on the world
stamp and went stale even then. [R6](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication)
compared repair against that single Flow build and the exact A*
routes still in demand.

### Verification

Both profiles built for both targets with pinned sibling sources.
Core and Gravitas tests passed on Windows and Linux (Ubuntu on WSL).
Both raw coverage gates reported every line, branch and executable
method covered. Linux ran the two new early-finish cases separately
after the full suites. DocFX built with warnings as errors. No runtime
or package changes in M6.

## M1 measurements

### Separate readiness from movement

Repeat [C6's line](../done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#a-thousand-orders)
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

Repeat [the gate and wall](../done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#replay-the-gate-and-wall)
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

The [diagnostics](../../../src/Trailblazer/Pathing/Search/NavigationAcquisitionDiagnostics.cs)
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

Repeat [#061](../done/benchmark-signal-evidence.md#where-the-frames-went) on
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
[CI pins](../../../.github/workflows/build-and-test.yml) at `8213edac`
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
  needed cost 6 with margin 1. Check [coverage](../../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.Coverage.cs)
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
  [sampling](../../../src/Trailblazer/Pathing/Search/Flow/Sampling/NavigationSelectedEdgeProgressWork.cs).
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
paired trips. Keep [priming optional](../../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow).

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
  [spatial test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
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
[takeoff and landing](../../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarSearch.Actions.cs).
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
[top-down](../../../tests/Trailblazer.Tests/Pathing/Search/TopDown/NavigationTopDownTests.Scheduling.cs)
and [side-view](../../../tests/Trailblazer.Tests/Pathing/Search/SideView/NavigationSideViewTests.Scheduling.cs)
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
from an invalid map ordinal. The [smaller regression](../../../tests/Trailblazer.Tests/Pathing/Search/TopDown/NavigationTopDownTests.Scheduling.cs)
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

This trial required a single identifiable, already admitted successor
with a different start. [Integration](#what-happens-under-pressure-and-cancellation)
also covers multiple survivors after a complete fan-out.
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

Replay [C4's counterexamples](../done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#what-defeated-the-shortcuts)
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

## M5B measurements

Windows x64, i7-9700K, .NET 10 Release, [M4 dependencies](#m4-measurements)
at `076e3d9c`. Baseline hosts used public calls on one simulation
thread. The fairness comparison also drove experimental scheduler
workers directly. Diagnostic runs inspected operations, phases, query
charges and outstanding leases. Timing runs omitted those probes.
The trials are alternatives, not features of the shipping scheduler.

### What limits throughput

On the [burst line](#m5b-burst-baseline), keep 16 tickets, 16 leases and
eight endpoint candidates. The first walker submitted, built and took
its field on frame 1. The last ten joined on 3. On develop the final
transfer was on 16. The continuation trial matched M4's frame 7, cutting
candidate charges from 118 to 26 and expanded nodes from 130 to 26.
Both published 13 increasingly costly origins. The trial used all 64
operations on frames 5–7, even with no more candidate charges after 5.
Every transferred cost equaled the starting X plus one.

For sustained load, repeat the 1, 2, 10 wave every 8, 4 or 3 frames
for 10,000 frames. Start all at X = 10. Use one 256-node workspace,
32 tickets, 32 Flow leases, 64 operations and eight candidates.
Collect and release after each step unless specified. Count refused
submissions separately from accepted requests ending in capacity failure.
No automatic reissue in this table. Drain includes the first quiet frame
when required. The first five rows matched across develop, M4 and the
trial. Ranks include both submission and transfer frames.

| Workload | Offered | Refused | Failed by 10,000 | Taken by 10,000 | Tickets left | Transfer p50 / p95 / max | Drain frames |
| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: |
| Every 8 | 16,250 | 0 | 0 | 16,250 | 0 | 1 / 3 / 3 | 0 |
| Every 4 | 32,500 | 0 | 0 | 32,498 | 2 | 1 / 3 / 3 | 2 |
| Four each frame | 40,000 | 0 | 0 | 40,000 | 0 | 1 / 1 / 1 | 0 |
| Every 3 | 43,330 | 3,975 | 0 | 39,330 | 25 | 7 / 8 / 9 | 8 |
| Every 3, collect 15 frames late | 43,330 | 23,884 | 0 | 19,416 | 30 | 16 / 17 / 18 | 15 |
| Eight leases held 24 frames, develop and M4 | 43,330 | 3,313 | 36,657 | 3,336 | 24 | 7 / 8 / 8 | 12 |
| Same, park on full pool | 43,330 | 39,962 | 0 | 3,336 | 32 | 96 / 96 / 96 | 18 |

The late collector had **30 ready results** waiting for the host.
In the held case stop retaining new transfers after 10,000. On develop
and M4 the remaining 24 failed by 10,006, for 36,681 failures. Parking
preserved the accepted tickets and cut operations from 261,820 to
41,938. The oldest pending ticket was 87 frames old at cutoff. The
eight-frame maximum on develop counts only successes. Both served
0.334 per frame under load. A larger queue cannot change the release rate.

Repeat in ascending, reversed and rotating order within each burst.
With mixed starts 3…15 every three frames, cancelling the first pending
array slot before every third step removed 3,333 orders. The trial
took 39,988–39,995 by cutoff and drained the last 2–9 within four
frames. Coalescing duplicate orders for 13 actors at X = 10 skipped
3,329 submissions and served 39,995 with six still queued. Two launches
per variant matched on counts, completion hashes and drain across all
27 sustained cases. Every retained ticket and live lease drained.

### Who gets to submit

Give 64 actors identical X = 10 orders, 16 tickets and eight leases.
Every actor requests again when it releases its result 24 frames later.
Retry outstanding intent on each step. Stop offering after 10,000.
All policies transferred 3,336 results by cutoff on develop.

| Where to resume submission | Actors never served | Transfers per actor | Submission refusals | Accepted capacity failures |
| --- | ---: | ---: | ---: | ---: |
| First actor every time, either direction | 44 | 0–209 | 403,340 | 36,676 |
| Shift first actor by one each frame | 4 | 0–105 | 403,340 | 36,676 |
| After last acceptance, stop at first refusal | 0 | 52–53 | 10,000 | 36,676 |
| Same cursor, cap pending plus live at eight | 0 | 52–53 | 0 | 0 |

The last host gave every actor a turn within 170 frames, including the
initial fill. This is an observation with exclusive ownership of eight
places. Keep the cursor at the next unserved actor across frames and
count each pending ticket once until transfer or disposal. Keep world
update order stable. A cursor that advances with the clock can miss
the same actors every release cycle. Parking accepted work alone still
left 40 unserved with fixed order. The scheduler never saw those orders.

### What to do when leases run out

Use 16 tickets, eight Flow leases and one candidate on the mixed burst.
Hold successes through frame 180. Retry refusals on the next frame.

| Policy | Eighth transfer | Accepted capacity failures by 180 | First / last after release |
| --- | ---: | ---: | ---: |
| Develop | 78 | 51 | 182 / 194 |
| M4 | 76 | 52 | 182 / 190 |
| Wait before opening, disable acceleration for cohort on shortage | 76 | 0 | 182 / 210 |
| Recheck remaining cohort headroom on each opening | 76 | 0 | 182 / 190 |
| Check one build at a time, wait after admission | 38 | 0 | 181 / 181 |

The last row kept endpoint evidence and spent 64 operations on 181.
It estimates the upside. Checking one build alone gives up M4's
[competition controls](#who-gets-the-last-lease). Keep the conservative
recheck for integration until those races also pass. Eight tickets
still saw 30 refused submissions in the last variant.

Waiting blindly behind a full pool delayed an invalid start from 1
to 301. Checking admission first returned the error on 1. A 256-node
request with single-payload room for 255 nodes also failed on 1 with
the extra size guard. Use the exact refusal cause from the gate.
Insufficient proof bytes, an exhausted budget, an impossible envelope,
stale evidence and no path must not all become lease waits.

Fill the only Flow slot with X = 6 → 0. Queue four X = 10 orders.
Before frames 101–300, release one held result and try an Immediate
refill whenever possible. Release all on 301. At 64 operations and
eight candidates, live admission let Immediate win 200 times. The
four Scheduled transfers came on 301–304. Giving the oldest blocked
order first use moved them to 101–104 and refused four refills.
At one operation they came on 104 / 108 / 112 / 116 with 13 refused
refills. Cancelling the sole waiter before 101 allowed all 200.
A replacement holding its own only lease could not progress until
release. These serial single-query results do not establish fairness
for competing batches, byte pressure or continuous arrivals in both
directions. Keep host control of release and refill order.

### Start before discovery finishes

Queue 1,000 X = 10 orders with 1,004 tickets and leases, 1 MiB for
descriptors, 256 MiB for live Flow payloads and 64 operations. Freeze
the submission sequence once. After finding two compatible requests,
advance the leader and discover more followers as needed. Charge each
inspection. The trial used retained count above the operation allowance
as a trigger. Completed results can inflate that count.
[M5C](#m5c--start-long-cohorts-earlier) uses the remaining frozen range instead.

| Candidates | First / median / last on develop | Same with incremental discovery |
| ---: | --- | --- |
| 1 | 17 / 1,015 / 2,015 | 2 / 1,000 / 2,000 |
| 8 | 16 / 140 / 265 | 1 / 125 / 250 |
| 1,024 | 16 / 47 / 79 | 1 / 40 / 79 |

At 1,024 candidates both used 5,056 operations. With only one operation
and eight candidates, first delivery moved from 1,005 to 6. Both
finished on 5,001. Check 1, 2, 10, 64 and 1,000 requests at 1 / 64 /
1,024 operations. Cancel the first, second or last pending member during
discovery. With caching disabled, the plain wave built once with 999
followers. One matching submission on frame 2 required a second build.
Appending X = 3 → 14 then another matching order **before** frame 1
required three. Costs, operation ceilings and cleanup held throughout.

### Which orders can pass

On a 201-cell spatial line, submit 180 → 0 on frame 1, then 32
one-edge orders of the other algorithm (11 → 10 through 42 → 41),
one per frame. Disable cache and simplification. Allow 8,192 lookups,
8 candidates, 16 nodes, 64 edges, 64 connections and 64 operations.
Compare FIFO with alternating first access between A* and Flow and
passing unused credits once. Give both two workspaces.

| First search | First transfer | Short p95 wait | Long transfer | Last transfer | Operations |
| --- | ---: | ---: | ---: | ---: | ---: |
| A* | 85 → 2 | 87 → 35 | 85 → 119 | 119 → 119 | 498 → 564 |
| Flow | 57 → 2 | 56 → 13 | 57 → 76 | 81 → 76 | 424 → 493 |

Submit the shorts first and the long order last on frame 1. Short p95
rose from 33 to 65 and 24 to 41 respectively. Alternate the arriving
algorithms and p95 rose from 85 to 99 and 67 to 73. Rotation did nothing
for one slot or same-algorithm builds. Each gate owns one active batch.
Raising concurrency from one to two added 465,208 B at setup even with
batch size one and 256 nodes per workspace.

Hold the only A* lease through 100 and queue one short A* ahead
of 32 short Flow orders. Retrying took 68 refusals. Parking the whole
queue delayed the last Flow transfer from 34 to 135. Skipping only the
blocked family kept frame 34 without retries and served A* on 101.
With Flow held, retries saw 78 refusals. Parking delayed A* from
24 to 126. Bypass restored 24 and served Flow on 102. Require genuinely
independent capacity. Planar Flow also uses the active A* lease pool.

**Progress bound.** With every credit at one, prioritizing time since
the last search charge let discovery of 128 opposite-family orders
hold off a running search for 132 frames. Charge discovery, yields
and cleanup too. A runnable family has work, a usable workspace and
all prerequisites for its next operation. Alternating the first grant
between two continuously runnable families leaves at most two frames
between fresh slices, four if validation takes every other frame.
Replacing the competing order every frame or every seventh through
151 preserved that bound. A grant can advance the queue without
advancing a search.

For FIFO let K bound cohort size including cancelled positions. Let A
bound productive turns per activation, including admission, finalization
and publication. Each member builds at most once and tests each earlier
source at most once.
Budget K inspections plus a boundary, K cleanups plus reset and one
activation visit per attempt. This gives at most
`2K + 2 + (1 + A) × K(K + 1) / 2` turns per cohort under uninterrupted
availability. Multiply by the cohorts through the target at submission
(including any detached work) and by two for alternating validation.
Later submissions cannot take an earlier build turn. Matching arrivals
before the freeze still fit within K and a covered follower may finish
first. This conditional bound needs a proven A, no restarts and
progress on every fresh turn. The 180-edge A* alone
charged 1,354 node steps including postprocessing. A query's expansion
limit cannot stand in for A. Neither bound guarantees a lease or arrival.

All 64 instrumented FIFO controls matched public transfers and charges.
The 512 trial runs replayed identically, checked costs and first samples
and drained graph leases. Two fixed readiness checks outside the trial's
operation count need accounting before adopting a bypass.

### When walkers start

Compare standalone steering with the corresponding Navigator. Position
hashes and arrival counts matched within each build in the paired runs.
Starts count frames from command through first committed displacement,
including the command frame. End is absolute from frame one. No moving
platform, obstacle edits or collision solver.

- Spatial uses the [M4 gate](#m4-measurements) at Z = 5, first 13
  reversed starts to (16, 5), 32 Hz, speed 4, radius ⅜, 16 tickets
  and leases, 64 operations and eight endpoint candidates. Submit
  1, 2, 10 before frames 1–3. Prepare all before committing. Compare
  develop to continuation with discovery starting after two requests.
- Planar uses M5, 16 Hz, X = 12…0 to 18 at half a unit per frame,
  radius ¼, same wave and 256 nodes. Compare direct steering with a
  steering-only Navigator2D. For jumps submit X = 15, 8, 3 on frames
  1, 2, 2 across gaps at 6 and 13 with forward actions of cost 3
  and one node per frame. Both algorithms completed zero, one and two
  actions in order and rejected premature and duplicate completion.

| Trip | First / median / last start | Last arrival ungrouped / group 7 |
| --- | --- | --- |
| Spatial cold A* | 3 / 6 / 10 unchanged | 175 / 153 unchanged |
| Spatial cold Flow | 18 / 59 / 168 → 18 / 39 / 42 | 331 / 340 → 230 / 227 |
| Spatial clear, either algorithm | 3 / 3 / 3 unchanged | 145 / 155 unchanged |
| Spatial Flow with each start primed | 3 / 4 / 7 unchanged | 193 / 189 unchanged |
| Spatial Flow, 64 together, 65 tickets, 128 leases, 1,024 candidates | 19 / 42 / 171 → 17 / 24 / 35 | 350 / 362 → 238 / 205 |
| Flat Flow, both planar modes, ungrouped | 2 / 8 / 15 → 2 / 5 / 6 | 52 → 43 |
| Top-down flat Flow, grouped | 2 / 3 / 9 → 2 / 3 / 6 | 45 → 47 |
| Top-down jumps, Flow | 20 / 73 / 151 → 20 / 63 / 131 | 177 → 157 |
| Side-view jumps, Flow | 21 / 70 / 140 → 21 / 60 / 120 | 166 → 146 |

Spatial steering enqueued after the world step and needed a current-foot
check on adoption. Immediate started on frame 1. Scheduled took three
even in the open. Vetoing the first moving step shifted the earliest
cold Flow start from 18 to 19 without delaying success. Planar submitted
before the step and committed the occupied anchor before moving.
Priming each planar route left all 72 traces unchanged.

At eight spatial Flow leases the trial reduced capacity observations
from 24 / 50 actor-frames to 2 / 9. Waiting after the direct miss cleared
the remainder. With one lease held through 64, order (8,9), (7,9),
(2,5) toward (16,5). Only the third has a clear route. Parking the
first held the third until 195 instead of 3. A counted direct check
restored 3 and the others started on 80 and 202. Keep
[the direct travel test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
green in both algorithms. It leaves a result unclaimed, starts a later
direct order while the earlier walker waits and frees the only lease.

### When the target changes

On frame 40 retarget one spatial gate walker to (16,6). Replacing
immediately held A* / Flow for 3 / 14 frames and ended on 106 / 136.
Prewarming a second ticket during pursuit, releasing it and reissuing
from the current foot held 2 / 2 and ended on 101 / 124. This consumed
extra capacity. No ticket transferred into steering. An urgent retreat
to (1,9) stopped old travel even with the only ticket held through 64.
Both algorithms moved back on 67.

Alternating (16,6) and (16,5) every frame 40–110 caused 73 / 84
stationary frames and arrival on 176 / 206. Send the latest distinct
target on 40, every ninth absolute frame and finally 110. Ten commands
instead of 71 cut holds to 21 / 44 and arrival to 122 / 159. With
one ticket, a second actor ordered from (7,9) to (1,9) on 41 first
moved on 114 / 126 under the original stream, 44 / 49 with pacing and
43 / 43 with two tickets. Keep cadence a host choice.

In both planar modes retreat from X = 5 toward 1 on frame 6 of a trip
from 3 to 18. A Scheduled retreat accepted on the first attempt finished
on 14. Holding the only ticket through 9 and ignoring refusal allowed
two more units of travel or an irreversible jump across a gap. Cancelling on refusal and retrying
on 10 finished on 18. Cancelling first and letting transient retry run
finished on 19. Saved jump tokens became stale after cancellation or
accepted replacement. Preserve [explicit host choice](../../site/guides/NavSteering.md#replace-a-route).
On cold restore reacquire from durable intent and the accepted pose.

### What the whole trip costs

Compare the above grouped 64-walker gate with the trial that starts
early only when retained count exceeds the operation allowance.
At 64 operations this keeps M4's start order. These are medians of
12 measured trips per setting across four launches in alternating
build order, discarding the first round per launch. One pinned thread,
tiering and background GC off. Prepare the map and actors separately.
Measure issue, world, steering, motor, occupancy and commits through
arrival. The world column times `context.Simulate()` including search
and scheduling. No wall time enters the decisions.

| Build, operations / candidates | Start first / p50 / p95 / p99 / max | Arrival | Waiting actor-frames | Trip cycles (M) | World ms | Frame p95 / p99 / max ms | Trip B |
| --- | --- | ---: | ---: | ---: | ---: | --- | ---: |
| Develop 64 / 1,024 | 19 / 42 / 148 / 171 / 171 | 362 | 6,680 | 922 | 25.8 | 1.61 / 2.40 / 6.24 | 223,472 |
| Trial 64 / 1,024 | 18 / 25 / 35 / 36 / 36 | 198 | 1,751 | 984 | 10.9 | 2.79 / 7.38 / 11.24 | 250,488 |
| Develop 64 / 16 | 19 / 54 / 174 / 197 / 197 | 389 | 7,851 | 919 | 26.6 | 1.22 / 3.00 / 5.29 | 221,504 |
| Trial 64 / 16 | 18 / 33 / 43 / 44 / 44 | 205 | 2,178 | 926 | 10.4 | 2.33 / 3.12 / 5.94 | 245,104 |
| Develop 24 / 16 | 20 / 56 / 179 / 204 / 204 | 426 | 7,981 | 927 | 26.1 | 1.17 / 2.61 / 6.09 | 221,432 |
| Trial 24 / 16 | 17 / 38 / 63 / 66 / 66 | 260 | 2,818 | 881 | 12.5 | 2.08 / 3.97 / 7.96 | 248,952 |

Use 64 / 16 as a comparison point in M6. It matched the aggressive
trial's first start and traded seven arrival frames for lower measured
cost. Timing tails varied with machine load. Recheck worst frames on
a quiet host. Each configuration replayed one position hash.

In a separate four-launch comparison (16 trips per build), the grouped
13-order cold trip used 190 → 137 million cycles, p95 / p99 / max
0.33 / 0.53 / 1.38 → 0.33 / 0.60 / 2.71 ms and 155,160 → 173,672 B.
Priming reduced both to about 124 million cycles and 17,904 B.
The single cold walker took 114 frames on both, 10.24 → 10.39 million
cycles and 22,376 → 22,848 B. The entire increase occurred in the
second world step (7,120 → 7,592 B), already present in M4.
`NavigationFlowFieldWork` grew from 240 to 712 B on x64. It carries
continuation fields even for one walker. Repeat the [warm zero-allocation
checks](#m4-measurements) against production layouts.

With early discovery even at 64, the grouped crowd made 240 → 267
turns over 90° between adjacent moving steps and travelled 980 → 1,020
units. Ungrouped changed from 254 to 236 turns and 954 to 949 units.
At 13 the changes were 75 → 79 grouped and 51 → 72 ungrouped.
Track total distance, holds, reversals and finishes in M6. Faster
guide delivery alone cannot establish a better journey.

### Size for simultaneous readers

Use a 64-cell Solid line without tolls, point footprints and the
[burst budget](#m5b-burst-baseline). Use five-character map and policy
IDs, 16-map workspaces, eight snapshot slots and otherwise default
limits except where varied. Prime 20 spatial Flow fields. Hold 1,000
Immediate leases from cell 40 toward 0…19 in rotation. Schedule 15
additional readers per field in destination order. Poll, take and
sample each frame. Keep all 1,300 live, sample again and release.

Defaults filled eight readers. Eight more tickets fit and all eight
failed at checkout. Four workspaces, 1,300 Flow leases, 300 tickets,
83,400 descriptor bytes and 64 candidates delivered all 300 on frames
1 / 15 / 29 / 30 / 30 (first, median, p95, p99, last). One candidate
took 600 frames. At 64 candidates, raising operations from 64 to 256
cut the last transfer to 10.

- One fewer lease failed one result. One fewer ticket or descriptor
  byte admitted 299. Leaving 65,536 bytes admitted 235. The host helper
  reproduced explicit sizing with 278 bytes per ticket for these
  five-character map and policy IDs.
- One, two, four and eight workspaces cost 33.19, 40.78, 55.96 and
  86.31 MB at setup with identical readiness. Defaults used 78.19 MB.
  Swapping to 1,300 A* leases and eight Flow leases cost 47.84 MB and
  allocated 160 B per extra A* reader on first use.

| Flow experiment | Setup B | First 1,000 B after prime | Largest burst frame B | Median worst frame µs |
| --- | ---: | ---: | ---: | ---: |
| Eager | 55,956,712 | 0 | 0 | 90 |
| On-demand sampler | 47,855,112 | 6,225,768 | 87,248 | 114 |
| Slots in pages of 64, on-demand sampler | 47,803,288 | 6,264,528 | 89,832 | 138 |
| Whole pages of 64 samplers | 47,803,288 | 6,021,480 | 401,432 | 175 |

Medians cover 32 warm runs per build across four launches on one
pinned processor with tiering and background GC off. Submission cost
108,000 B separately. Repeating 1,300 Immediate acquisitions, samples
and releases allocated zero. Forced-GC probes found about 56.10 MB
live after release in all variants. Filling only 340 saved about 6 MB
with lazy storage. Disposal allocated 272 B and left about 47.87 MB
with the context still rooted. Drop the context after disposal.

[Price scratch per concurrent graph checkout](../benchmark-signal-hardening-backlog.md#trb-benchmark-067---spatial-flow-sampling-scratch)
separately. It saved 6,749,376 B at setup with no burst allocations.
