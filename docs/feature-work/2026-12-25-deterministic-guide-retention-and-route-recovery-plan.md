# Deterministic Guide Retention and Route Recovery

**Planned.** Start with R1. This plan takes over
[TRB-Benchmark-050](benchmark-signal-hardening-backlog.md#trb-benchmark-050---spatial-crowd-reacquisition).

A squad walks through a gate. One walker sees a clear line to its goal,
leaves its guide and dodges a neighbor. A moment later the shortcut is
blocked. Can it keep moving without asking for the whole route again?

Keep a useful guide available through arrival when capacity permits.
First ask whether leaving it helps. If a shortcut fails, try to rejoin
from the accepted position. If the host closes the gate on the published
map, the route itself may be stale. [R6](#r6--repair-a-popular-route-after-publication)
handles that different problem.

## What the gate replay tells us

Use `f8cb0d9f` as the starting point. The [64-walker comparison](done/issue-evidence.md#crowd-recovery-and-cost)
against `a1e64336` accepted every proposal unchanged. Avoidance alone
can disrupt a shortcut. No physics push was needed.

| Immediate A* walker 24 | Accepted X/Z | Observation |
| --- | --- | --- |
| Frame 32 | 10.000, 5.047 | Following the guide toward (10,5). |
| Frame 33 | 10.125, 5.058 | Switched to direct travel and released the guide. |
| Frame 48 | 11.792, 4.286 | The previous waypoint is now behind the walker. |
| Frame 49 | 11.792, 4.286 | Lost direct visibility and held position. |
| Frame 50 | 11.865, 4.185 | Moving again toward (12,4). |

Match per-actor preparation allocations after frame 16 to the preceding
heading and position history. The fix raised Immediate A* acquisitions
from 35 to 50 across the group, adding 24,184 B in preparation and 3.22%
more cycles per trip. Of the 50, seven followed direct starts and 43
followed a switch away from guidance. For 42 of those 43, the last
sampled waypoint was behind the actor relative to the common goal.
Forty of the 43 switches back followed a heading recheck. Three followed
a refused step. R1 must establish how many searches ran and how many
old routes could still serve those walkers.

Protect the recovery improvement. Across the four default-force runs,
local holds fell from 230 to 48 actor-frames. Budget holds rose from 43
to 63, including 6 to 22 for Immediate Flow. Scheduled Flow's median
arrival improved by six frames while its last arrival slipped by 17.
Track both the crowd and the last walker.

## Ownership and parity

The guide service owns immutable route data, dependency checks and the
proof that an actor can rejoin. Each lease owns its cursor, medium and
pending action. A hundred actors may share data while only one rejoins.
An unused cached route can outlive its last lease. Neither sharing nor
exclusive ownership grants permission to edit a published route.

Steering chooses which heading to follow. A Navigator or standalone host
supplies accepted motion. Retaining a guide must never create a second
active cursor, execute a transition twice or require a motor, turning
module or physics adapter. Keep direct path queries independently usable.

| Mode | Starting behavior | What to bring across |
| --- | --- | --- |
| Spatial A* | [Accepting a shortcut](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Acquisition.cs) releases the guide. Scheduled adoption can prove a connector to step zero. | Learn from top-down preview and accepted progress. Prove a safe forward rejoin. |
| Spatial Flow | A [covered field](../../src/Trailblazer/Pathing/Search/Flow/NavigationSelectedEdgeProgressWork.Recovery.cs) can rebase or lead back to an anchor. | Try the retained field after a shortcut. Check actual passage and body clearance. |
| Top-down | [Solid lookahead](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Visibility.cs) keeps the guide and commits progress after travel. | Evaluate forward rejoin after deflection using circle sweeps and addressed centers. |
| Side-view | [Ordered stages](../site/guides/Pathing.md#immediate-side-view-guides) preserve support, lift, crossing and descent. | Recover only at a compatible stage with proved support, capsule clearance and direction. |

Both planar algorithms retain a [selected route](../site/guides/Pathing.md#retained-top-down-guides).
Planar Flow cannot sample arbitrary cells like a spatial field. Share
policy, lifetime and result handling where they agree. Keep each mode's
geometry and proof rules. Recheck the other modes whenever one proves a
stronger rule.

## R1 — Account for every lost route

1. Reproduce the [gate replay](done/2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
   for Immediate and Scheduled A* and Flow. Run standalone and installed
   steering with default and zero weights. Include the [open-floor detour](done/issue-evidence.md#open-floor-detours),
   a straight lane, a parked neighbor and a physical push. Trace walker
   24 and the last Scheduled Flow walker from (1,9).
2. Record the accepted foot or center, heading source, previous waypoint,
   cursor, goal, formation preference and reason for each switch. Separate
   a rejected step, exhausted proof, invalid guide, pending ticket,
   physical veto and stuck retry. Count admissions, cache hits, shared
   builds and fresh searches at their owners. Measure setup, warm and
   retained bytes separately.
3. Use a separate replay to test the old route at each loss. Count safe
   forward rejoins, valid Flow samples and refusals by reason. Do not let
   diagnostic leases change cache pressure, scheduling or timed runs.
   Include a direct start with no prior guide and a shared route with
   actors at different cursors. Repeat on top-down and side-view routes
   with a comparable interruption, even where no shortcut exists.

Include the [warm wall trip](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#reuse-and-recovery)
at `f7201e7b`. All 100 Scheduled requests hit the cache by frame 202.
Walkers 9 and 2 later waited again on frames 921 and 1,004. Only the
first started a new build. Trace the reason for leaving each guide
and whether either walker could safely keep its next crossing.

Finish with a reproducible breakdown by mode and workload. Use it to
choose the simplest retention strategy and a bounded rejoin allowance
before changing runtime behavior.

## R2 — Decide when a shortcut earns the switch

Compare the current [direct checks](../site/guides/NavSteering.md#direct-travel)
with staying on a working guide and with previewing a shortcut while
keeping the guide. Include an open diagonal where a shortcut should win,
a narrow gate, a moving crowd, a persistent wall and repeated vetoes.
Measure accepted progress, reversals, extra distance, switches, stalls
and time to arrival. Visibility alone says nothing about future traffic.

### Flow at the gate after #186

Repeat the [64-walker gate](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#beside-a-vertex)
using Flow and the default spatial weights. Compare `121d7755` with
#186. For the last column, skip the periodic visibility switch only
while steering has guidance. Keep initial direct travel, reacquisition
and every step check. This diagnostic also removes opportunities to
adopt a formation slot. Record those separately in R2.

The [#058 replay](done/benchmark-signal-evidence.md#trb-benchmark-058---crowded-gate-after-earlier-guide-adoption)
separates timing from the decision to leave. On Immediate frame 17,
spreading checks over 16 slots cut direct-heading attempts from 64 to
four, but the last arrival moved from 172 to 176. Staying on the field
left eight attempts and finished on 155. Compare the decision at the
same recheck opportunities before varying cadence or lease lifetime.

| Immediate Flow | Last arrival before | After | Staying on the guide |
| --- | ---: | ---: | ---: |
| Gate at Z = 5 | 156 | 172 | 155 |
| Shift only the opening to Z = 6 | 163 | 181 | 162 |
| Assign starts in reverse order | 171 | 189 | 155 |
| Both changes | 195 | 159 | 164 |

On the first layout, walker 22 (zero-based) is heading directly for
(16, 5) but reaches (9.122, 3.848) beside the lower post. Both builds
hold on frame 30. The new check recognizes the obstruction immediately
and heads back toward (9, 4) on frame 31. The old check exhausts its
budget and starts back on frame 32. Forcing a full trace for movement
restores the original last arrival but also restores 11 budget holds.

Across all walkers the sum of first frames reaching X ≥ 10 rises from
4,769 to 5,242. They recover 193 actor-frames after crossing. Before
X = 10, walkers lose direct legs 72 times, up from 53. Guided steps
toward decreasing X rise from 222 to 370.
Keeping the field reduces those counts to 6 and 34, and cuts travel
from 1,075 to 916 units. Scheduled last arrival goes from 231 to 213
with #186 and to 211 with the field kept.

With all weights zero both builds reach X ≥ 10 on identical frames
and finish on 153. Removing formation offsets alone finishes on 170.
Checking a body diameter back toward the direct target after each
dodge finishes on 158 but slips to 214 with reversed starts. Limiting
the combined local force to the path direction's magnitude takes 304
frames. Don't tune weights or suppress all shortcuts for one gate.

### Compare shortcut policies

[TRB-Benchmark-052](done/benchmark-signal-evidence.md#trb-benchmark-052---reuse-guide-clearance-during-movement)
found that steps on guided and direct legs can share a current floor
visibility check. Both still need the actual stride from the accepted
foot. Count its cost separately from any continuation or Flow passage
check. Compare the gate with 0 and 64 simplification rays.
Keep [the off-line approach](issue-tracker.md#trb-issue-183---a-walker-keeps-aiming-through-a-gatepost-after-a-simplification)
as a counterexample to assuming a long clear leg guarantees progress.

Use only information available on that fixed frame. Compare a minimum
proved saving or a delay before switching again against the simpler
stay-on-guide control. Preserve the common goal proof before preferring
a formation slot, exact and ranged arrival, area costs and action order.
Keep direct-only orders guide-free. Never translate a physics veto into
automatic sliding or a change of destination.

Implement the chosen policy in steering. Compare holding the existing
lease through arrival with bounded retention or a checked cache lookup
under pressure. Account for active slots, proof bytes and pinned data.
Prefer a single retained lease with one source of movement per frame.
Define when it yields capacity before requesting replacement work.
Keep initial direct travel cheap. Preserve the current release behavior
as a control. Add a host setting only if measured
workloads justify different choices. Document the default and what
hosts observe when a guide is retained but direct travel is active.

## R3 — Rejoin a current A* route ahead

[The simplified gate fix](done/issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
already lets a spatial walker return to its current ordinary leg after
a blocked straight step. Preserve that local option and its cursor.
Measure when looking farther ahead helps, including when the nearest
return is blocked.

Start with the [scheduled connector](../../src/Trailblazer/Pathing/Search/Guide/TrailblazerGuideService.Connector.cs).
Keep moved-origin adoption tied to its exact index-zero anchor. Reuse
its proof machinery where applicable for an already adopted route.

- From the accepted foot, examine a bounded window of ordinary steps at
  or ahead of the cursor. Define deterministic ranking and tie order.
  Include a nearby waypoint behind the walker and a farther legal one
  ahead. Check map identity, direction, policy, costs, medium, full body
  and current dependencies. Stop at required actions or medium changes.
- Keep the connection local to that lease. Reprove after movement or
  publication. Commit progress only on accepted evidence. Test clips,
  pushes, aborts and a second actor following the unchanged shared route.
  Keep the original query cost distinct from any new connection cost.
- Charge scans and proofs to explicit limits and fair validation turns.
  Test exact and one-below budgets. Distinguish waiting for work from
  a proved miss. Fall back to ordinary acquisition when necessary.
  Never spin on the same rejected anchor or bypass Scheduled ordering.

Demonstrate the same recovery through public standalone and Navigator
calls. Keep the [gatepost regression](../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
and the long simplified leg clear without tracing the full route per dodge.

## R4 — Resume Flow and prove planar recovery

Try the existing spatial Flow recovery from the actual foot before
requesting another field. Exercise a covered neighbor, a straddled face,
a narrow portal, a one-way edge and a foot outside the integrated extent.
Honor the field's coverage and entry proofs. A heading back toward a
cell does not establish physical support for the step.

Repeat R3's deflection and shortcut cases through top-down A* and Flow.
Use side-view steps, drops, valleys and airborne stages to show where
resumption is safe and where reacquisition is necessary. Test Solid,
Liquid and Gas where supported. Keep pending actions exact and complete
them once. Bring stronger accepted-motion rules back to spatial steering.
Record any remaining differences and the contract that requires each.

## R5 — Verify the whole journey and cost

Repeat R1 against the starting commit and the latest pre-change baseline.
Run 1, 2 and 64 actors, then scale shared and distinct orders until
capacity matters. Compare first movement, median and last arrival,
longest hold, completed searches, swept clearance, peak retained bytes,
allocations and complete frame times. Keep timing separate from tracing.
Repeat the [step clearance](benchmark-signal-hardening-backlog.md#trb-benchmark-047---reuse-spatial-step-clearance)
and [direct check](benchmark-signal-hardening-backlog.md#trb-benchmark-049---repeated-spatial-direct-checks)
controls to identify where work moved.

Repeat the [shared-payload control from #052](done/benchmark-signal-evidence.md#shared-payload-control).
Deflect one actor while the other advances. Compare independent cursors,
poses, passage choice, charges and arrival against fresh checks before
and after publication. The floor lookup adds no retained bytes. Account
separately for any new lease-local rejoin evidence. Revisit lookahead
only if repeated sweeps still dominate a measured workload.

Exercise full lease pools, evictions, cancellation, rejected and accepted
replacement, mode changes, arrival, stop, reset and disposal. Verify
release exactly once and progress for other queued actors. Preserve
[bounded stuck handling](../site/guides/NavSteering.md#when-a-clear-route-is-physically-blocked)
and host ownership after exhaustion. Verify Gravitas with the shared
prepare, resolve and commit barrier.

Checkpoint during a shortcut and a rejoin. [Leases and proofs are transient](../site/guides/Serialization.md#what-is-not-serialized).
Rebuild from durable intent in stable order. Compare uninterrupted and
restored choices, accepted poses and arrivals. Resolve any required
record change explicitly with JSON, standard MemoryPack and migration tests.

## R6 — Repair a popular route after publication

Warm a cached route through a gate with one bypass. Publish a blocker in
the middle using an [overlay transaction](../site/guides/MapPublication.md#overlay-transaction).
Repeat with no active leases, one actor and a crowd split before and
after the gate. Include new callers requesting the popular route.
Compare with the same physical obstruction without publication. Only
the published change can invalidate map evidence in this example.

1. **Establish the reference result.** Run fresh searches on the new
   snapshot. Record legal endpoints, cost, tie order, dependency changes,
   builds, bytes and time until movement resumes. Include an unrelated
   edit, a sealed gate, reopening, a cheaper distant bypass and a second
   publication while work is pending.
2. **Prototype bounded repair on demand.** Start with an ordinary A*
   route. Treat the old steps as candidates only. Find valid anchors on
   either side of the affected section, search for a replacement between
   them, and revalidate the retained prefix, joins and suffix on one
   current snapshot. Include clearance off the centerline and changed
   seams, permissions, actions and costs. Account for any old data kept
   for repair even when no actor holds a lease. Bound candidate retention
   and eviction. Compare repair against a cold build and a shared rebuild
   with the same requests. A cache hit on an unaffected route is a control.
3. **Prove the whole result.** A locally shortest patch can miss a better
   path that diverges earlier. Require the same query guarantees as a
   fresh build, including deterministic selection. Use a candidate as a
   search bound if needed. Fall back within the remaining budget or
   report the ordinary bounded outcome if equivalence cannot be proved.
   Never resurrect a stale lease or pending instruction. Force a change
   between proof and publication. Discard the candidate atomically and
   keep the [existing invalidation rules](../site/guides/MapPublication.md#cache-and-lease-effects).
4. **Share the replacement safely.** Publish a new immutable result with
   fresh dependencies under the exact compatible key. Revalidate before
   publication, transfer and use. Admit each caller independently and
   avoid a rebuild per compatible follower. Preserve FIFO, cancellation and capacity
   accounting. Actors already beyond the blocker must not rewind merely
   to reuse the original start.
5. **Check both directions of parity.** Repeat for planar routes under
   their snapshot rules. For spatial Flow, identify every affected
   predecessor, cost and selected exit. Compare bounded reintegration
   with a fresh field. A single patched path cannot certify a field.
   Measure first use and repeated demand, including the cost of edits
   that nobody requests again.

Retain repair only where it preserves correctness and pays for its
additional work and storage. Record the crossover, fallback and rejected
alternatives even if rebuilding remains preferable. Repeat R5 with
publication during recovery and compare the final result to R1.

## Handoff for each implementation

Use the [repository gates](../../AGENTS.md#testing-workflow) with the
pinned source stack, independent review and deterministic Windows/Linux
replays in Release and ReleaseLean. Keep the public examples in
[NavSteering](../site/guides/NavSteering.md), [Navigator](../site/guides/Navigator.md),
[Pathing](../site/guides/Pathing.md) and [Path Guides](../site/guides/PathGuides.md)
aligned with the shipped behavior.
Update XML, publication, restore and migration guidance as contracts change.
Reconcile outstanding evidence with the trackers before archiving the plan.
