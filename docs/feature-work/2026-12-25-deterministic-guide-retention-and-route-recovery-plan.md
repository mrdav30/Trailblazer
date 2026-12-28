# Deterministic Guide Retention and Route Recovery

**[R1](#r1--account-for-every-lost-route) comes first and measures current behavior.**
This plan takes over
[TRB-Benchmark-050](benchmark-signal-hardening-backlog.md#trb-benchmark-050---spatial-crowd-reacquisition).

A squad walks through a gate. One walker sees a clear line to its goal,
leaves its guide and dodges a neighbor. A moment later the shortcut is
blocked. Can it keep moving without asking for the whole route again?

Start with the simplest safe way to keep moving.

| Situation | First question | Evidence of success |
| --- | --- | --- |
| The guide still works | Should steering leave it at all? | A shortcut improves actual travel without giving up a required action or a useful formation target. |
| A dodge or push took the actor off course | Can the current guide still serve the accepted pose? | The actor safely resumes progress sooner or with less work than ordinary reacquisition. |
| A published change invalidated the route | Can pathfinding reuse any work to build a new result? | [R6](#r6--repair-a-popular-route-after-publication) matches a fresh search and beats rebuilding under repeated demand. |

Keeping a lease through arrival is one option. It occupies capacity
another actor might need. Measure what better shortcut choices and
existing recovery already solve before extending any lifetime. A stopped
actor can also be the right outcome. Preserve the host's choice to wait,
retry or change orders.

## What the gate replay tells us

The original [64-walker comparison](done/issue-evidence.md#crowd-recovery-and-cost)
(`a1e64336` → `f8cb0d9f`) accepted every proposal unchanged. Avoidance alone
can disrupt a shortcut. No physics push was needed.

| Immediate A* walker 24 | Accepted X/Z | Observation |
| --- | --- | --- |
| Frame 32 | 10.000, 5.047 | Following the guide toward (10,5). |
| Frame 33 | 10.125, 5.058 | Switched to direct travel and released the guide. |
| Frame 48 | 11.792, 4.286 | The previous waypoint is now behind the walker. |
| Frame 49 | 11.792, 4.286 | Lost direct visibility and held position. |
| Frame 50 | 11.865, 4.185 | Moving again toward (12,4). |

Matching per-actor preparation allocations after frame 16 to heading
and position history suggested a rise in Immediate A* acquisitions
from 35 to 50 across the group, adding 24,184 B in preparation and 3.22%
more cycles per trip. Of the 50, seven followed direct starts and 43
followed a switch away from guidance. For 42 of those 43, the last
sampled waypoint was behind the actor relative to the common goal.
Forty of the 43 switches back followed a heading recheck. Three followed
a refused step. R1 must establish how many searches ran and how many
old routes could still serve those walkers.

These are historical observations. Across the four default-force runs,
local holds fell from 230 to 48 actor-frames. Budget holds rose from 43
to 63, including 6 to 22 for Immediate Flow. Scheduled Flow's median
arrival improved by six frames while its last arrival slipped by 17.
Track both the crowd and the last walker.

## Ownership and parity

The guide service owns immutable route data, dependency checks and the
proof that an actor can rejoin. Each lease owns its cursor, medium and
pending action. A hundred actors may share data while only one rejoins.
An unused cached spatial route can outlive its last lease. Neither sharing nor
exclusive ownership grants permission to edit a published route.

Steering chooses which heading to follow. A Navigator or standalone host
supplies accepted motion. Retaining a guide must never create a second
active cursor, execute a transition twice or require a motor, turning
module or physics adapter. Keep direct path queries independently usable.

| Mode | Starting behavior | What to bring across |
| --- | --- | --- |
| Spatial A* | [Accepting a shortcut](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Acquisition.cs) releases the guide. Scheduled adoption can prove a connector to step zero. | Learn from top-down preview and accepted progress. Prove a safe forward rejoin. |
| Spatial Flow | A [covered field](../../src/Trailblazer/Pathing/Search/Flow/NavigationSelectedEdgeProgressWork.Recovery.cs) can rebase or lead back to an anchor. | Try the retained field after a shortcut. Check actual passage and body clearance. |
| Top-down | [Opt-in Solid lookahead](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Visibility.cs) previews one ordinary leg from the exact center with no connector. | Evaluate forward rejoin after deflection using circle sweeps and addressed centers. |
| Side-view | [Ordered stages](../site/guides/Pathing.md#immediate-side-view-guides) preserve support, lift, crossing and descent. | Recover only at a compatible stage with proved support, capsule clearance and direction. |

Both planar algorithms retain a [selected route](../site/guides/Pathing.md#retained-top-down-guides).
Planar Flow cannot sample arbitrary cells like a spatial field. Both use
[detached payloads](../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadCache.cs)
under the A* capacity limits. A frozen cohort can share them, but there
is no idle planar cache entry to recover after final release. Share rules
where they agree and preserve native geometry and proof requirements.

## R1 — Account for every lost route

Freeze the starting runtime and [CI source pins](../../.github/workflows/build-and-test.yml)
(`e300132c` at review, GridForge `291bedb`). Record the actual loaded
revisions and replay inputs. Keep this baseline for R1–R6. The original
gate predates the [bend search](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#whole-trip-controls)
and [corner optimizations](done/benchmark-signal-evidence.md#trb-benchmark-059---repeated-work-at-open-spatial-corners).

### Reproduce current trips

- **Gate.** Start with the [#058 crowd](done/benchmark-signal-evidence.md#reproduce-the-crowd).
  Run 64 walkers with Immediate and Scheduled acquisition, A* at 1 and
  64 rays and Flow at 64. Include zero-ray A* for the original comparison.
  Start with the default countdown and group weights. Compare zero weights,
  then stable 16-frame slots separately. Shift the opening, reverse the
  starts and combine both. Allow 1,024 frames and report unfinished orders
  separately. The old 384-frame cutoff missed arrivals at 388 and 402.
  Trace the last walker and actors that switch alongside actor 24 (index 23)
  and the old Scheduled Flow tail from (1,9).
- **Wall.** Repeat the [100-walker Scheduled A* trip](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#reuse-and-recovery)
  cold and primed with [Fast tuning and the 10,000-frame guard](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#check-the-actual-trips).
  Match [#060's settings and pool order](done/benchmark-signal-evidence.md#what-to-compare)
  for the warm comparison.
  The [stock episode](../benchmarking.md#navigator-acquisition-and-recovery-episodes)
  stops at readiness. In a disposable replay continue through arrival.
  At `f7201e7b` all 100 hit the cache by frame 202. Walkers 9 and 2
  waited again on frames 921 and 1,004. Only the first started a build.
  Check both losses and whether the next crossing was still usable.
- **Controls.** Include a straight direct start without a guide, the
  [open floor](done/issue-evidence.md#open-floor-detours) after #186, a
  parked neighbor, a physical push and two consumers at different cursors.
  Repeat representative interruptions with standalone and installed
  steering in all three modes. Match accepted motion and occupancy.
  For spatial steering use `GetStuckThresholdSpeed` for parity. Also test
  a positive threshold against repeated vetoes. Two stationary commits
  can return the Navigator threshold to zero.

### Explain each interruption

1. Record actor, frame, accepted pose, heading source, previous and next
   waypoint, cursor, medium, goal, preferred slot and actual target.
   Distinguish a periodic loss of visibility from a refused straight
   stride after any dodge retry. Separate stale evidence, budget or
   capacity pressure, pending work, held actions, vetoes and stuck retries.
2. Trace each request to adoption or failure. Reconcile spatial
   [counter deltas](../../src/Trailblazer/Pathing/Search/NavigationAcquisitionDiagnostics.cs)
   at readiness and arrival with scheduler charges. Read between frames
   with workers idle. Count build starts, cache hits, coverage misses,
   promotions and follower checkouts separately. A cached
   leader can serve followers. Completed queries include cancellations.
   Count direct rays, samples, rejected admissions and planar work at
   their own callers. Allocation spikes alone cannot identify a search.
3. Replay losses separately with the old route at the same cursor and
   snapshot. A copied lease shares state and a Flow sample can advance
   it or claim an action. Keep probes out of live and timed runs. Verify
   the replay matches up to the decision, then count safe returns,
   refusals by reason and actual progress after each return.

**R1 decision.** For each workload, report losses, avoidable waits,
searches, distance, trip time, setup and warm allocations, and peak
retained bytes. Identify which losses warrant a shortcut policy change,
resuming a current leg or field, looking farther ahead or ordinary
reacquisition. Estimate the capacity and work needed before changing
runtime behavior. A safe return that only adds a detour doesn't justify
holding a lease.

## R2 — Decide when a shortcut earns the switch

Compare the current [direct checks](../site/guides/NavSteering.md#direct-travel)
on an open diagonal where a shortcut should win, a narrow gate, a moving
crowd, a persistent wall and repeated vetoes. Measure accepted progress,
reversals, extra distance, switches, stalls and time to arrival. Separate
three effects before choosing a policy.

1. **Choice.** Run the same probes when due but keep following the guide.
   Count forgone formation slots separately. Compare a minimum proved
   saving or a delay before switching again using only current evidence.
2. **Cost of checking.** Skip the optional probe while guided. Compare
   matching paths with the first control before varying cadence.
3. **Cost of recovery.** At matching switches, compare immediate release
   with retaining the lease briefly or through arrival. Include ordinary
   cache lookup from the new origin. An A* request from a different
   start cannot assume the old key will hit.

### Flow at the gate after #186

This [64-walker gate](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#beside-a-vertex)
used Flow and default spatial weights on `121d7755` and `aa93e00b`.
The last column skipped periodic direct checks while guided, preserving
initial direct travel, reacquisition and every step check. That also
removed opportunities to adopt a formation slot.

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
check. Use the R1 gate settings.
Keep [the off-line approach](issue-tracker.md#trb-issue-183---a-walker-keeps-aiming-through-a-gatepost-after-a-simplification)
as a counterexample to assuming a long clear leg guarantees progress.

Preserve the [switch rules](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Validation.cs).
Keep following a working guide while straddling a face. Prove the
common goal before preferring a slot and avoid reversing within one
radius of the active target. Keep initial direct travel cheap and
direct-only orders guide-free. Ranged orders bypass direct shortcuts.
Preserve area costs, media and action order. A physics veto gives no
permission to slide or pick another destination.

### Separate ownership from the active heading

Keep one movement source and at most one ticket or lease. During direct
travel `HasLineOfSightPath` stays true and `HasNavigationGuidance` false.
An idle lease must neither advance nor supply constraints. In particular,
[A* currently checks lease presence after a dodge](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Motion.cs)
while Flow excludes direct travel. Simply skipping disposal would change
the A* step. Compare the same direct steps with and without a held lease.
Keep the route's original query distinct from a recheck at the new foot.

Exercise both loss paths from R1. Resume only from the next accepted
pose with current evidence. A dormant connector must not consume
[validation turns](../../src/Trailblazer/Pathing/Search/Guide/NavigationGuideScheduler.Validation.cs)
or bypass reproof later. Account for slots, pins and proof bytes. Define
a deterministic release rule under pressure, including before replacement
work, and prove a waiting unrelated caller can progress.

Implement the simplest winning choice in steering. Ship extended ownership
only with a recovery path that uses it in R3 or R4. If staying guided
solves the problem, keep the existing release on a successful switch.
Add a host setting only if workloads justify different choices.

## R3 — Rejoin a current A* route ahead

[The simplified gate fix](done/issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
already lets a spatial walker return to its current ordinary leg after
a blocked straight step. Preserve that local option and its cursor.
Measure when looking farther ahead helps, including when the nearest
return is blocked.

Start with the [scheduled connector](../../src/Trailblazer/Pathing/Search/Guide/TrailblazerGuideService.Connector.cs).
Keep moved-origin adoption tied to its exact ordinary index-zero anchor.
For an already adopted route, reuse the addressed ray and proof accounting.
The adoption operation resets its meter and replaces the existing proof.
Calling it for every candidate would both multiply the allowance and
disturb live state.

- From the accepted foot, examine a bounded window of ordinary steps at
  or ahead of the cursor. Define deterministic ranking and tie order.
  Include a nearby waypoint behind the walker and a farther legal one
  ahead. Check map identity, direction, policy, costs, full body and
  current dependencies. Use the lease's current medium after a completed
  transition. Stop at required actions or medium changes. Compare
  simplified bends with unsimplified legs, seams, one-way connections
  and equal positions on different maps.
- Keep the connection local to that lease. Reprove after movement or
  publication. A failed preview leaves the cursor and pending action
  intact. Distinguish a stale local proof from an invalid endpoint or
  route. Commit progress only on accepted evidence. Test clips, pushes,
  aborts and a second actor following the unchanged shared route.
  Keep the original query cost distinct from any new connection cost.
- Share one bounded allowance across scans and proofs per attempt.
  Preserve Scheduled validation turns and query limits.
  Test exact and one-below budgets. Distinguish waiting for work from
  a proved miss. Fall back to ordinary acquisition when necessary.
  Never spin on the same rejected anchor or bypass Scheduled ordering.

Demonstrate the same recovery through public standalone and Navigator
calls. Keep the [gatepost regression](../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
and the long simplified leg clear without tracing the full route per dodge.

## R4 — Resume Flow and prove planar recovery

Try the existing spatial Flow rebase and rejoin from the accepted foot.
Test a covered neighbor, a straddled face, a narrow portal, a one-way
edge and a foot outside the integrated extent. Require coverage, entry
and passage proofs. A failed Scheduled adoption releases the new lease.
An [active sample](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Simulation.cs)
can return `LocalRecoveryRequired` and keep it. Distinguish a deliberate
hold from a failed return. Bound retries and preserve host control after
exhaustion. Never sample twice to preview and then commit an action.

Repeat representative deflections with both planar algorithms. Compare
top-down lookahead disabled and enabled. Test accepted clips, blocks,
deflections and aborts at a center and between centers. On side-view
steps, drops and valleys require compatible support and stage order.
Deflecting a prepared side-view stage or volume step can release the
guide with [`InvalidStart`](../site/guides/NavSteering.md#read-the-result-of-a-step).
Preserve the host's responsibility to reissue from a valid position.

Check Solid, Liquid and Gas where supported. Complete each exact action
once. Spatial steering observes the accepted foot on the next `Simulate`.
Planar steering commits in `LateSimulate`. Verify both through standalone
and integrated calls. Bring stronger rules back across dimensions where
the contracts match and document remaining differences.

## R5 — Verify the whole journey and cost

Repeat R1 against the starting commit and the latest pre-change baseline.
Run 1, 2 and 64 actors. Separately repeat the [500 and 1,000 shared
and distinct orders](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#more-orders-than-slots)
with default and workload-sized pools. Distinguish request throughput
from a crowd moving together. Compare first movement, median and last
arrival, longest hold, searches, swept clearance and peak retained bytes.
Separate startup, setup, warm guide allocations and [occupancy growth](done/benchmark-signal-evidence.md#trb-benchmark-060---occupancy-storage-on-cached-wall-trips).
Use balanced launches and report full-trip cycles, frame p95, p99 and
worst frame. Keep tracing separate. When trajectories change, add a
matched-motion control to isolate the cost of the decision.
Repeat the [step clearance](benchmark-signal-hardening-backlog.md#trb-benchmark-047---reuse-spatial-step-clearance)
and [direct check](benchmark-signal-hardening-backlog.md#trb-benchmark-049---repeated-spatial-direct-checks)
controls to identify where work moved.

Repeat the [shared-payload control from #052](done/benchmark-signal-evidence.md#shared-payload-control).
Deflect one actor while the other advances. Compare independent cursors,
poses, passage choice, charges and arrival against fresh checks before
and after publication. The floor lookup adds no retained bytes. Account
separately for any new lease-local rejoin evidence. Revisit lookahead
only if repeated sweeps still dominate a measured workload.

Exercise a single lease slot and one operation credit, full pools,
evictions, cancellation, rejected and accepted replacements, mode
changes, arrival, stop, manual input, reset and disposal. Include paused
actors and unclaimed results. Verify release exactly once and progress
for other queued actors. Preserve
[bounded stuck handling](../site/guides/NavSteering.md#when-a-clear-route-is-physically-blocked)
and host ownership after exhaustion. Pair the [ranged Gravitas detour](../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.Detour.Tests.cs)
with an exact goal that actually switches to direct travel before a
push or veto. Use the shared prepare, resolve and commit barrier.

Checkpoint during a shortcut and a rejoin. [Leases and proofs are transient](../site/guides/Serialization.md#what-is-not-serialized).
Compare two [equivalent restores](../site/guides/Serialization.md#standalone-steering-records)
in stable host order for identical decisions, poses and arrivals. Against
uninterrupted travel, check durable intent, formation preference, safety
and exactly-once effects. Loading may choose a different direct leg or
wait for Scheduled work. Preserve the live session on failed population.
Test JSON and standard MemoryPack. Document any schema change and migration.

## R6 — Repair a popular route after publication

Warm a cached route through a gate with one bypass. Publish a blocker in
the middle using an [overlay transaction](../site/guides/MapPublication.md#overlay-transaction).
Repeat with no active leases, one actor and a crowd split before and
after the gate. Include new callers requesting the popular route.
Compare with the same physical obstruction without publication. Only
the published change can invalidate map evidence in this example.

1. **Establish the reference result.** Run fresh searches on the new
   snapshot in a cold world. Separately test the normal warm acquisition
   path. [After a Flow rebake](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs),
   Immediate can return `Stale`, Scheduled can rebuild, and a held stale
   lease can exhaust the only slot. Preserve these observable outcomes.
   Record legal endpoints, cost, tie order, dependency changes, builds,
   bytes and time until movement resumes. Include an unrelated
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
   Reject a strategy that consumes the budget a successful fresh query
   needed. Include exact and one-below work and storage limits.
   Never resurrect a stale lease or pending instruction. Force a change
   between proof and publication. Discard the candidate atomically and
   keep the [existing invalidation rules](../site/guides/MapPublication.md#cache-and-lease-effects).
4. **Share the replacement safely.** Publish a new immutable result with
   fresh dependencies under the exact compatible key. Revalidate before
   publication, transfer and use. Test raw world changes during work
   and before transfer separately from a change unrelated to a held
   route. Preserve [frozen cohorts, FIFO and source pins](../site/guides/Pathing.md#ordering-capacity-and-latency).
   Admit endpoints independently, cancel safely and share only compatible
   results. Actors beyond the blocker must not rewind to reuse the start.
5. **Check both directions of parity.** Use live routes and [scheduled
   cohorts](../site/guides/Pathing.md#planar-scheduling-rules) for planar
   comparisons. Charge any proposed storage beyond the last lease.
   For spatial Flow, identify every affected predecessor, cost and
   selected exit. Compare bounded reintegration
   with a fresh field. A single patched path cannot certify a field.
   Measure first use and repeated demand, including the cost of edits
   that nobody requests again.

Retain repair only where it preserves correctness and pays for its
additional work and storage. Record the crossover, fallback and rejected
alternatives even if rebuilding remains preferable. Repeat R5 with
publication during recovery and compare the final result to R1.

## Handoff for each implementation

Record phase decisions and reproducible evidence here. For runtime changes
use the [repository gates](../../AGENTS.md#testing-workflow) with the
pinned source stack, independent review and deterministic Windows/Linux
replays in Release and ReleaseLean. Keep the public examples in
[NavSteering](../site/guides/NavSteering.md), [Navigator](../site/guides/Navigator.md),
[Pathing](../site/guides/Pathing.md) and [Path Guides](../site/guides/PathGuides.md)
aligned with the shipped behavior.
Update XML, publication, restore and migration guidance as contracts change.
Reconcile outstanding evidence with the trackers before archiving the plan.
