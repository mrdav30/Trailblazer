# Deterministic Guide Cache Lifecycle and Reuse

**Planned after [R5](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r5--verify-the-whole-journey-and-cost)
and before [R6](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication).**
Start from R5's measured build. Establish which work is worth keeping
before paying to repair it after a publication.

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

Trace [A*](../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadCache.cs)
and [Flow](../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.cs)
through public Immediate and Scheduled calls. Start with two consumers,
advance only one, release both, then request again after one frame and
after 300. Repeat with eviction while one is active. Distinguish the
pooled guide instance, the lease's private evidence and the immutable
payload. Verify generation safety after reuse. Include negative results.

Track distinct payloads, checkouts, live leases, source pins, reservations,
unclaimed results, idle entries, detached bytes and pool high-water marks.
Count shared storage once when reporting physical retention. Keep each
[capacity charge](../site/guides/Pathing.md#sizing-concurrent-acquisitions)
visible. Determine how much work a hit actually saves after validation.

Run the [gate and wall](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#reproduce-current-trips)
alongside workers repeating a circuit, many origins converging on a gate,
a moving target generating one-off orders, and a quiet world after a burst.
Replay the same demand with caching disabled, default limits and a small
cache. Record time to next use in simulation frames and intervening unique
keys, eviction before reuse, and requests following invalidation. Carry
the same traces through C2–C5.

Before building a route index, compare the selected routes offline.
Group compatible requests by goal and count how many end in identical
directed edges, how long that common section is and whether the first
result was still available when the second request arrived. Separate
simultaneous cold orders from later arrivals. A large shared section
found only after both searches finish can save storage but no search
work on that pair.

## C2 — Keep lookups bounded under churn

Both spatial tables use linear probing. Removing an entry leaves a marker
so lookup can reach colliding keys. A miss can visit every slot if no
never-used slot remains. With the [default limits](../../src/Trailblazer/Pathing/Query/NavigationQueryLimits.cs)
of 128 entries per cache, each table has 256 slots. The timing impact
of visiting them all is still unmeasured.

1. Hold live size constant and rotate distinct keys through many cache
   capacities. Compare clean and aged tables with the same live keys.
   Test clustered hashes, wraparound, repeated keys, zero and one entry,
   byte pressure, stale replacement and a held evicted result.
2. Count probes per hit, miss, insertion and removal. Record removed and
   empty slots, lock duration and worst containing frame. Pool growth and
   payload construction need separate controls.
3. Compare targeted deletion repair, bounded rebuilding and suitable
   SwiftCollections storage against the current tables. Check stable entry
   references, LRU links, source pins and exact eviction order after moves.
   Include scratch bytes, peak old-plus-new storage and migration work.
   Keep shared mechanics only where both owners benefit.

A change must preserve the lookup result, dependency checks, charges and
order through collisions, cancellation, reset and disposal. Keep the
current tables if the maintenance cost outweighs the measured savings.

## C3 — Decide what earns cache space

Use existing entry and byte limits with least-recently-used eviction
as the control. Compare admitting every eligible result with protecting
repeatedly used routes from one-off requests. Include the cost of
tracking frequency and the first repeat lost by delaying admission.
Evaluate A*, Flow and exact no-path results separately. Compare short
routes and large fields under their respective byte limits.

Compare cleanup on demand with reclaiming proven stale idle entries
after publication. Test unrelated edits, a hot gate that closes and
reopens, and edits followed by no requests. Preserve [observable stale
and reset behavior](../site/guides/Pathing.md#stale-requests-and-reset),
including the Immediate and Scheduled Flow difference. Never use
maintenance as permission to skip dependency validation.

Avoid a global end-of-frame sweep. If reclamation earns regular work,
test a resumable per-context pass at a defined frame boundary with a
fixed inspection limit and stable cursor. Charge work even on an empty
or pinned slot. Use simulation frames for age. Check the cost to idle
worlds and competing requests. Consider explicit host trimming only
for a demonstrated memory-pressure case. Keep ordinary disposal immediate.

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
