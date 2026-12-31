# Deterministic Goal-Region Acquisition and Reuse

**D1 complete. D2 next.** [#078](benchmark-signal-hardening-backlog.md#trb-benchmark-078)
and [#077](benchmark-signal-hardening-backlog.md#trb-benchmark-077) were
investigated together on `da3cde1c`. The [experiments](done/benchmark-signal-evidence.md#goal-region-experiments)
used disposable builds. Only the published-guide change is implemented.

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

**Implemented.** A* and Flow now use the same decision from
[spatial admission](../../src/Trailblazer/Pathing/Search/Admission/NavigationEndpointResolutionWork.cs).
A named Solid region can rely on its candidate pages when transitions
are off, registrations cannot overlap, the graph has no closed structural
scope and every enumerated address has a slot. Record the page before
testing eligibility. Otherwise keep the exact graph version, including
for planar regions. Keep raw world, policy, component and route checks.

Each scan reads GridForge's overlap flag once. Registration changes advance
the world sequence. Admission still rejects a graph change mid-scan and
checks the raw sequence around dependency validation. Removing the redundant
result flag recovered 128 B per 128-reader test world. D1 adds no cache or
per-guide storage.

### D1 replay

Repeat the [gate and publication controls](done/benchmark-signal-evidence.md#goal-region-experiments)
against `5184875d` with the same CI pins. All 24 trips repeated with the
same movement hashes, step counts and final positions as the baseline.
The table shows a distant overlay at radius three, A* / Flow.

| 64 walkers | Baseline | D1 |
| --- | ---: | ---: |
| Stale leases | 64 / 64 | 0 / 0 |
| New builds | 64 / 2 | 0 / 0 |
| Frame when the last walker started | 76 / 93 | 74 / 74 |
| Final arrival frame | 106 / 173 | 104 / 104 |

Closing the actual gate still invalidated all 64 readers per algorithm
and required 64 / 1 builds. All 40 combinations of edit, map qualification
and algorithm matched fresh-world status and raw cost on reissue in both
Immediate and Scheduled modes. Only the two fully covered named distant
cases retained a guide. Rebaking the gate map invalidated both algorithms.
With one cache entry, requesting radius one after the distant edit
evicted the radius-three result. The original lease stayed valid and
reissuing radius three rebuilt the route.
The [regressions](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.RegionalPublication.cs)
also cover a rejected page becoming usable, a blocked route reopening,
a second Flow origin, one-below capacity, registration during discovery,
policy changes and reuse of the same admission workspace.

Use the [direct ticket timing method](done/benchmark-signal-evidence.md#delivery-and-frame-cost)
on Windows x64, .NET 10.0.16 Release, four alternating pairs of tiered
processes pinned to CPU 2. Prime 64 starts, then toggle (6, 5) on the
distant map before each wave. Exclude publication itself. Measure 160
waves after 350 warmups. For unchanged regional and exact controls,
measure again after 2,390 warmups. Each entry is the median of process
medians. Frame cost covers acquisition and transfer without movement.

| Scheduled wave | Million cycles, baseline → D1 | Busiest frame, thousand cycles | Allocated bytes |
| --- | ---: | ---: | ---: |
| A* distant edit | 12.75 → 5.50 | 353 → 98 | 103,768 → 23,040 |
| Flow distant edit | 8.81 → 4.74 | 273 → 87 | 43,392 → 23,040 |
| A* unchanged | 4.57 → 4.17 | 71 → 65 | 23,040 → 23,040 |
| Flow unchanged | 4.54 → 4.11 | 73 → 67 | 23,040 → 23,040 |

Warm Immediate checkout allocated 0 B. Earlier short trials of the first
implementation measured 69% more median cycles for exact Flow after repeated
edits. The increase disappeared in exact-only and reversed runs. With
the final scan and longer warmup, exact waves fell from 947 to 889
thousand cycles for A* and 897 to 873 for Flow. Keep both warmup windows
in D4. Avoid attributing startup variation to a specific JIT decision.

Earlier delivery returned end-of-frame lease counts to the unchanged
control. At radii ¼ and one that meant one more simultaneous A* reader
than after a forced rebuild (up to 1,440 B more live payload). Keep
reader pressure in D4. **D2 still has 2,304 candidate visits to address**
at radius three. D1 shares no discovery work between orders.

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
