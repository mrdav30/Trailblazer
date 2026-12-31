# Deterministic Goal-Region Acquisition and Reuse

**Planned.** [#078](benchmark-signal-hardening-backlog.md#trb-benchmark-078)
and [#077](benchmark-signal-hardening-backlog.md#trb-benchmark-077) were
investigated together on `da3cde1c`. The [experiments](done/benchmark-signal-evidence.md#goal-region-experiments)
used disposable builds. Start with D1. No runtime change has shipped.

When 64 walkers head for the same patch of ground, let them share the
work of finding possible destinations. Each still needs a legal start,
a reachable goal and an independent guide. A radius grants permission to
finish nearby. [Formation Placement](2026-12-24-deterministic-formation-placement-plan.md)
owns any promise of distinct places.

## Two lifetimes

- A **published guide** may outlive a graph revision when all its reads
  remain valid. Prove that an edit could neither change the candidate set
  nor invalidate the route.
- A **destination scan** can serve compatible orders in one scheduling
  wave on the same graph and raw world. Discard it across publication,
  even if some published guides survive. Keep it out of saves and the
  long-lived guide cache.

Preserve [arrival semantics](../site/guides/Pathing.md), deterministic
ordering, public APIs, exact orders, defaults and early delivery. A clear
ray to the nearest point can miss a cheaper goal. Keep graph selection.

## D1 — Validate named regions after publication

Reproduce the [distant edit and local counterexamples](done/benchmark-signal-evidence.md#which-edits-matter)
with live leases and fresh acquisition in Immediate and Scheduled A* and
Flow. Compare each answer with a fresh world containing the final map.

1. Trace [endpoint reads](../../src/Trailblazer/Pathing/Search/Admission/NavigationEndpointResolutionWork.cs)
   into [A* finalization](../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
   and [Flow publication](../../src/Trailblazer/Pathing/Search/Flow/NavigationFlowFieldWork.cs).
   Keep the raw GridWorld stamp. Decide separately whether the graph
   version must match exactly for a published result. Preserve the
   current-graph check and both epoch checks in `Finish` while admission
   is in progress. Default pooled state to strict validation on every
   bind, abandon and return.
2. Start with a named, non-overlapping spatial map, Solid only, transitions
   disabled, no closed structural scope. Require complete page evidence
   for every enumerated address, including rejected candidates. Retain
   normal start, policy, component, route and epoch dependencies.
3. Keep exact version checks on missing slots, ambiguous maps, unrestricted
   regions, volume traversal and all unproved cases. Leave planar payload
   validation intact. Test suppression, restoration, insertion, clearance
   changes, policy replacement, competing maps, raw edits and reset.
   Exercise one-below dependency capacity and publication mid-build.

Pass when the eligible distant edit causes zero rebuilds and all affected
readers still reject stale answers. Verify repeated checkout, eviction,
lease isolation and warm allocation before widening the fast path.

## D2 — Share ordered spatial candidates

Use the [64-order controls](done/benchmark-signal-evidence.md#sharing-destination-work)
to separate the start scan from destination discovery in
[admission](../../src/Trailblazer/Pathing/Search/Admission/NavigationQueryAdmissionWork.cs).
Begin with D1's narrow scope. Keep origin resolution and all subsequent
reachability, clearance, route ranking and adoption checks per order.

- Match graph identity and generation, world sequence, algorithm, exact
  destination and resolution, inclusive radius, body, effective media,
  traversal and policy settings. Verify the full key on a hit.
- Retain a complete ordered set with deterministic ties and first-touch
  evidence for accepted and rejected reads. Account for reads shared with
  the leader's start. Replay against each reader's own dependencies.
  Never share a winning terminal, cursor, action or admission status.
- Compare one bounded scheduler-owned entry with a lazy second for
  alternating goals. Start at 32 legal candidates, eight pages and eight
  components per entry. Stop capture before growing any buffer. On
  overflow, incompatible keys or insufficient room, use ordinary
  admission without changing observable failures.
  Keep follower evidence independent of the leader's workspace.
- Clear references on idle, invalidation, reset and teardown. Test leader
  cancellation during capture and replay, abandoned tickets, slot reuse
  and interleaved worlds. Preserve the FIFO horizon, fair turns, proof
  ownership and existing exact Flow continuation. Detach only the
  dependency recorder installed by this capture.

Require the same per-ticket results and route costs at budget boundaries.
Check the 99 physical candidate visits against the 2,304 baseline. Count
lookup, replay and storage costs as well as scans.

## D3 — Avoid repeated planar admission

Reproduce the [eight-origin replay](done/benchmark-signal-evidence.md#planar-fan-out)
in [planar scheduling](../../src/Trailblazer/Pathing/Search/Planar/NavigationGuideScheduler.Planar.cs).
After an order's first admission, skip a repeat only when an unchanged
graph and world prove the pinned route starts elsewhere. Recheck matches,
promotions and invalidated proofs. Include regional data in the active
byte estimate. Keep ordinary admission when a source pin fills the last
slot. Preserve failure order and first delivery under workspace pressure.

Try sharing destination enumeration only where the native rules agree.
Keep top-down footprint and side-view support, action and one-way rules.
Compare both algorithms with exact, blocked, missing and in-range goals.
Do not enable regional frontier continuation or [cross-cohort retention](benchmark-signal-hardening-backlog.md#trb-benchmark-082)
on the strength of the mismatch result.

## D4 — Bound the work in a busy frame

Use [matched pacing trials](done/benchmark-signal-evidence.md#delivery-and-frame-cost).
Keep each query's logical work charges, including lookups, even on reuse.
Meter physical capture, copying and replay under shared frame allowances.
Fall back before changing a result when proof or budget is insufficient.
Test one credit, limits just below and at success, cancellation and queue
drain, competition with exact orders, tiny reader pools and two worlds.

Compare current pacing with smaller operation allowances and bounded
replay per turn. Repeat exact-only waves before and after ranged orders
with equal warmup, then interleave both kinds in one queue. Isolate the
cost of passing the proof through shared scheduler state if the slowdown
repeats. Measure first and last transfer, fair service, peak live
leases, scratch bytes, cold and warm allocation, full-wave cycles and
p95, p99 and maximum frame time. Reject wins that hide uncharged copying,
starve unrelated work or depend on increasing global limits.

## D5 — Verify whole crowds and hand off to F1

Repeat the [M6 gate](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#shared-rebuild-after-publication)
and planar routes with original, reversed and grouped submissions. Include
standalone tickets and Navigators, one and many origins, cold and warm
worlds, live edits, blocked centers, default local forces and zero weights.
Compare 64 and 128 actors before a 1,000-reader pressure run. Check
rectangular, sparse and both hex topologies where supported.

Track first committed movement separately from transfer and arrival.
Compare route costs, selected terminals, accepted trajectories, holds,
late searches, overlap and spacing. Require repeatable same-build replay,
explain any timing-induced movement differences and agree on measured
tradeoffs. Rerun exact controls, both profiles, full coverage and guide
checks. Document any changed behavior and send the results to
[F1](2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough).
