# Deterministic Multi-Origin Guide Acquisition

**Next after [cache verification](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#c6--verify-the-payoff-and-hand-off-to-r6).**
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

Repeat [the 1,000-order line](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#a-thousand-orders)
as an admission control. With one build and 999 followers, the last
Scheduled result took 2,015 frames at one endpoint candidate per frame
and 79 at 1,024. Both counts repeated on a warm cache. Hold search work
constant while varying that allowance. Then track individual departures
and peak frame time on the moving crowd. Report the cost of synchronized
starts separately from the time spent building a field.

1. Repeat [the serial wall and gate](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#replay-the-gate-and-wall)
   on the starting revision. Then schedule the same queries together
   before the first fixed step. Separate serial pumping from a real
   cohort. Report configured ticket, lease, cache and frame limits.
   Compare both orders, a fixed permutation, repeated origins, a known
   covering request first, and unrelated destinations. Use cold, partly
   covered and warm worlds. Include one caller as the overhead control.
2. Trace each request from submission to first sample. Record cohort
   boundaries, admission attempts, cache hits, builds, settled states,
   repeated edge work, first excluded cost, coverage misses, publication
   and transfer frames. Separate endpoint proof, integration, payload
   copying and waits behind unrelated work. Use existing
   [diagnostics](../../src/Trailblazer/Pathing/Search/NavigationAcquisitionDiagnostics.cs)
   and disposable probes. Time separately with tracing off.
3. Repeat [both gate openings](done/benchmark-signal-evidence.md#where-the-frames-went)
   through standalone steering and Navigators, grouped and ungrouped.
   Count direct starters, moved origins, first committed motion and later
   recovery waits. Include a changed target while tickets are pending.

**Review before M2.** Identify how much repeated work is visible within
one frozen cohort. Estimate the best possible savings from one integration
using the measured covering build. Separate opportunities that require the
host to supply several origins together.

## M2 — Continue one spatial Flow search

Start with two origins on a weighted corridor. Put the cheaper one first,
then reverse them. Compare today's rebuild with keeping the
[reverse search](../../src/Trailblazer/Pathing/Search/Flow/NavigationFlowFieldWork.cs)
alive at the first valid cutoff. Try admitting the remaining origins
up front versus admitting them as each cutoff is reached. Keep cache
hits and already covered followers as controls. Measure the admission
delay before the first search, including a cohort of duplicate starts.

- Keep the finite submission horizon, FIFO boundaries and oldest-first
  ownership. Never sort actors by distance or look past an incompatible
  request. Match the [full resolved key](../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadKey.cs)
  on one current graph. Prove each start, medium and destination. Keep
  private endpoint dependencies out of shared coverage.
- Track outstanding origins by admitted state in bounded storage. Compare
  lookup cost with scanning at each cutoff. Avoid a pass over every
  walker per expanded node. Stop when all live eligible requests have
  answers or the applicable work limit is reached. Include duplicates,
  cancellation and an unreachable origin that would drain the frontier.
- Reuse the [coverage rule](../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.Coverage.cs).
  A settled origin at cost 4 with margin ½ fits before excluded cost 5.
  Margin 1 requires the entire cost-5 layer. Check addition overflow,
  equal-cost ties, weighted gaps, transitions and exhausted frontiers.
  A missing origin in a partial field cannot prove `NoPath`.
- Meter actual work once against shared frame allowances. Account for
  each query's own admissible work, including proof, reconstruction and
  publication. Compare with independent cold requests and existing warm
  checkout rules. Never pool budgets, refill a failed query or spend the
  leader's remaining credits on another origin. Test exact and one-below
  limits. A distant origin hitting `BudgetExceeded` or `CostOverflow`
  must leave a nearer success deliverable.

**Decision.** Show which state can survive the first cutoff and how to
retain a publishable answer if further work fails. Keep ordinary acquisition
where continuation cannot preserve those guarantees. The current
[contract](../site/guides/Pathing.md#ordering-capacity-and-latency) explicitly
limits the original build to its own request. Review any proposed change
to that contract or to observable completion order before adopting it.

## M3 — Let ready walkers leave safely

Compare waiting for one final immutable field with publishing a completed
prefix while continuing privately. Also try a bounded number of publication
points if copying every cost layer repeats the original work. Measure
first movement, simultaneous starts, bytes copied, peak retained bytes
and time holding the scheduler lock. Include one near walker ahead of
many distant ones and the reverse.

- Never expose a growing field. Sample an early lease before and after
  expansion, move off its route and try to rejoin. Check selected edges,
  costs, exact action instructions, sampling extent and dependency stamps.
  A larger field can change recovery or make an unrelated edit invalidate
  an early result. Compare both outcomes explicitly.
- Preserve same-pass submission order and the existing ability for a
  covered follower to finish before an uncovered peer. Charge all proof
  storage, temporary pins, pending results, detached prefixes and live
  leases until release. Exercise one active slot, one operation per frame,
  no reusable payload, eviction and a slow caller holding its result.
- Extend the [scheduler cases](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs).
  Cancel the leader, a follower, the last interested member and a request
  after publication. Change the graph or raw world during admission,
  integration and transfer. Verify exactly-once handoff, stale rejection,
  independent action completion, reset, disposal and cold restore.

Keep progressive publication only if earlier useful movement justifies
the extra work and storage. Reject any design that strands a successful
near request behind an invalid, cancelled or unreachable peer.

## M4 — Decide what a host needs to submit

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
