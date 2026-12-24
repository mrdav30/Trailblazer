# Movement Groups and Local Steering Parity

**In progress for top-down and spatial agents.** Send an RTS squad through a
gate toward a common destination. Give the units distinct legal formation
positions on open ground. Let them respond to nearby traffic without
steering through the gateposts, skipping an action or losing their route.
Run the same encounter with spatial walkers.

Side-view platformers stay out of scope. A ledge, ladder or jump has
different constraints from free movement on a plane. Keep side-view
guidance working without group registration, neighbor scans or new tuning.
Revisit only for a concrete platformer behavior with its own traversal rules.

## G1 — Separate formation targets from local steering

**Baseline complete at `5df861eb`.** Membership, a reachable destination
and a safe next step are three separate decisions. A group slot guarantees
neither a distinct cell nor clearance. The [avoidance tie](issue-tracker.md#trb-issue-174)
and [unverified spatial offset](issue-tracker.md#trb-issue-175) are fixed.
Keep the original measurements below as the pre-fix baseline for G2–G6.

| Existing owner | Starting behavior |
| --- | --- |
| [Shared coordinator](../../src/Trailblazer/Navigation/MovementGroups/MovementGroupCoordinatorState.cs) | Membership, active slots, history, formation center and offsets. |
| [Top-down steering](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Groups.cs) | Embeds positions at the layer height, previews replacement and resolves offsets to admissible cells. Groups are scoped by destination map. |
| [Spatial steering](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs) | Maintains group targets and combines separation, alignment, cohesion and nearest-agent avoidance using registered neighbors. |

### Gate replay

Run standalone steering plus motor and the same modules in Navigator.
Use Windows x64 Release with the pinned siblings, 32 Hz, zero gravity,
Solid travel, radius ⅜ and speed 4. Use spatial height 1, foot offset ½,
facing +X, sideways and reverse speed 4, acceleration 1024, braking power
64 and zero waypoint tolerance. Disable turning and transitions. Publish
a free rectangular floor with unit centers X 0–21, Z 0–11. Omit X 10
except at Z 5. Request (16, 5) after 16 publication frames.

- Start at (7, 4), add (7, 6) for a pair, or fill X 1–8 in each row
  Z 2–9. Assign GUIDs with first field 1 through N and the rest zero.
  Submit, prepare and commit in that order. Prepare everyone before
  accepting every proposal unchanged. This isolates guidance from physics.
- Allow 64 concurrent snapshot leases and 128 active payload leases
  (96 MiB) per algorithm. Retain up to 64 scheduled requests with 1 MiB
  of descriptors and a 1024-step endpoint limit. Use
  `NavigationWorkBudget(1048576, 1024, 4096, 65536, 65536,
  1024, 1024, 1024, 65536, 65536, 0)`. Compare A* and Flow with Immediate
  and Scheduled acquisition for 384 fixed frames after submission.
- Compare ungrouped actors, group 7 with zero weights and group 7 with
  default weights. Spatial ungrouped actors still avoid neighbors. Zero
  weights still scan. Top-down has formation only. Register spatial bodies
  with GridForge and use accepted velocity. Direct spatial steering matched
  the controller's stuck threshold with
  `ShouldMove ? (Acceleration / context.FrameRate).Magnitude : 0`.
  With a constant zero threshold, the grouped Flow pair differed in
  recovery. G2 now shares this calculation through `GetStuckThresholdSpeed`.

### What arrived

The lone actor arrived on frame 81 in both modes. Scheduling changed A*
to 83 and Flow to 82 top-down or 96 spatial. Both top-down group members
reached (16, 4) and (16, 6) on frame 89, or 92 and 94 when scheduled.
Spatial A* with zero weights reached the common goal twice on frame 85
or 89. With default weights only one arrived. Neither spatial Flow actor
cleared the gate in any pair run.

For 64 actors the counts below are **standalone / Navigator** arrivals
by frame 384. These runs predate the tie fix. Equal counts can hide
different accepted poses.

| Mode and acquisition | Ungrouped | Formation only | Formation with local forces |
| --- | --- | --- | --- |
| Top-down, either algorithm and acquisition | 64 / 64 | 64 / 64 | Unavailable |
| Spatial A* Immediate | 8 / 6 | 64 / 64 | 7 / 7 |
| Spatial A* Scheduled | 7 / 9 | 64 / 64 | 4 / 4 |
| Spatial Flow, either acquisition | 0 / 0 | 13 / 13 | 0 / 0 |

The 64 top-down memberships produced 33 distinct arrival centers. Sharing
a snapped cell is currently allowed. Decide how to handle conflicts before
promising distinct positions, especially when fewer cells are reachable.
Spatial A* with zero weights finished at one center. Only 18 of 64
spatial Flow members with zero weights crossed X 10.5. Direct and
integrated proposals and accepted poses matched exactly for the solo
and pair runs, top-down crowds and spatial crowds with zero weights.

For the Immediate spatial pair with default group weights, slot 0 on
frame 2 shows why the distinction matters. A* changed (+1, 0) to
(0.898384, −0.439210), proposed (0.112298, −0.054901) and committed
(7.237298, 3.945099). Flow reversed (0, +1) to approximately (0, −1)
and moved back ⅛ to its start. Values are rounded in XZ. Capture the
ordinary heading in a standalone `FindTargetDirection` override and
the final `TargetDirection` before commit. Read planar `PreparedHeading`
before commit as well. Slot indices and planar route goals were inspected
separately for diagnosis.

### Slot admission and replacement

Remove the wall and start at (6, 4) and (8, 6). Leave (17, 6) open,
remove it, then restore it with its four cardinal neighbors missing.
Top-down fresh requests reached the right slot when open and the common
goal in both failure cases. Spatial steering used (17, 6) as a direct
`ApproachTarget` even when missing. A* eventually reached the common
goal. Flow still stalled near (10.985, 5.248) on open ground by frame 192.
After #175 both walkers finish at the common goal in all three spatial
cases. Keep this separate from gate clearance and from the distinct
positions still to be decided in G6.

Preserve these [replacement rules](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.GuidanceFailures.cs)
when aligning the dimensions. An inadmissible slot can fall back before
search. If a valid but disconnected slot consumes the Immediate replacement
attempt, return `NoPath` and retain both actors' journeys and memberships.
A fresh or accepted scheduled request can retry the common goal later
with its own allowance. [Spatial input rejection](../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
preserves both targets for a mismatched start. Spatial submission otherwise
replaces intent before proving the new route. Revisit that boundary before
adding spatial slot admission.

### Frame cost for comparison

Windows x64, .NET 10.0.16 Release, logical CPU 6, tiering and concurrent
GC off. Run the Immediate A* cases twice per process in fresh worlds.
Take the median of complete frames 3–16 on the second pass, then the
median of four launches alternating case order. Include occupancy and
the world steps. Exclude trace capture. Times in µs per actor per frame
are workload references only. Trajectories and scan radii differ.

| Actors and mode | Standalone | Navigator |
| --- | ---: | ---: |
| 1 top-down | 11.15 | 11.78 |
| 1 spatial | 5.40 | 6.43 |
| 64 top-down, ungrouped / grouped | 8.66 / 10.53 | 8.71 / 10.33 |
| 64 spatial, ungrouped / zero weights / default group | 7.10 / 16.35 / 21.66 | 7.65 / 17.81 / 23.09 |

Standalone top-down had no registration and allocated 0 B. In the timed
spatial host, releasing before registration cost 88 B per solo crossing.
Switching only the handoff to register first matched Navigator's 632 B
on the first crossing and 0 B on the next three. With 64 spatial members
and zero weights, both then spent 41,544 B total over frames 3–16.
Use register-first in G2 comparisons. Separate first-use storage from
reused lanes and isolate the zero-weight scan in G3 before attributing
the group cost to neighbor discovery.

## G2 — Audit and simplify actor and neighbor contracts

**Complete.** Keep the [two actor roles](done/2026-12-22-controller-composition-and-actor-identity-plan.md#c3--separate-actor-input-from-neighbor-discovery)
independent. [Rebuild callers](../MIGRATION.md#split-spatial-route-input-from-neighbor-discovery)
that used `INavigate` or `ISteer.Speed`. No consumer needed the aggregate
in core, Gravitas, tests, benchmarks, public examples or available LSF,
Rimgate, RTS and Unity host sources. Private consumers and precompiled
plugins remain unverified.

| Owner | Who needs the value |
| --- | --- |
| [Navigator](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.cs) | Implements both roles directly. The same accepted ID, root and velocity serve both. The controller keeps the prior root for displacement and supplies rotation and facing to movement, turning and host pose readers. |
| [ISteer](../../src/Trailblazer/Navigation/Steering/Spatial/ISteer.cs) | The route uses the ID for reservations and self exclusion. The profile supplies shape, foot offset and traversal rights. Steering reads accepted root and velocity for heading, acceleration for braking and a host threshold for recovery. |
| [ISteeringNeighbor](../../src/Trailblazer/Navigation/Steering/Spatial/ISteeringNeighbor.cs) | GridForge needs an `IVoxelOccupant` with ID, position and occupant group for typed discovery. Avoidance reads radius and alignment reads accepted velocity. A body can participate without owning a route. |
| [Navigator2D](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs) | The controller owns disposal and occupancy. Planar steering takes native pose and motion inputs. Only the grid sees the embedded position. No aggregate or planar route interface is needed. Introduce a neighbor view with its first scan in G3. |

Read velocity once for an active spatial heading. Use its magnitude for
local forces, recovery and braking. An installed controller already caches
it at commit. The protected `Velocity` setter keeps that cache in sync.
Setup seeds speed and clears acceleration and threshold on reuse.
Loading derives speed from velocity. The [direct host](../../tests/Trailblazer.Tests/Navigation/Composition/SpatialRouteTests.cs)
can keep an independent recovery policy or save the result of
`GetStuckThresholdSpeed` at commit. Dividing acceleration components by
the integer frame rate before taking magnitude preserves the 60 Hz result.

### Standalone local steering

Keep [ComputeCombinedSteering](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs)
on the actor's steering session. It already owns tuning and scan storage.
The world coordinator owns slot and membership evidence. Rebuild that
evidence after restore. A second module would duplicate binding and reset
work. In G4 share the calculation between direct and guided calls with
one scan. Keep the explicit speed argument on the direct operation so
a host can suppress local forces independently.

A public host at (2, 0, 0) moving along +X dodged toward +Z when a
registered body was one unit ahead. It needed no route. With radius 0.5, group
factor 4, group 7 and matching prewarmed treks, unit weights in isolation
gave separation -0.5X, alignment +Z and cohesion +X before guide acquisition.
[The idle regression](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
prevents a group number alone from matching a peer headed to the origin.

### G2 replay and cost

Against `6c922f7e` with its CI pins, the G1 spatial encounter produced
identical traces across 617,472 actor-frames. Compare both hosts at 1, 2
and 64 actors over 384 frames with each acquisition mode, algorithm and
group setting. The public host registered each new cell before releasing
the old ticket. Trace capture included slot, destination, approach target,
heading, proposal, accepted pose and route status.

In the G1 Immediate A* window, alternate six pairs of fresh processes.
Warm twice and compare 48 solo or eight crowd runs per process.
Actor setup and complete frame allocations matched the baseline. Across
frames 3-16 each host spent 632 B solo and 40,448 / 41,544 / 44,416 B
total for 64 ungrouped / zero-weight / default group members, including
first crossings. Copying the six actor inputs into a 144 B value and
passing it as `ISteer` added 160 B per sample through boxing on x64.
Reuse the existing actor.

Separate launches showed 2-5% higher median cycles on several cases,
including a noisy solo control. Repeat in one process using isolated
assembly loads, reverse load order, prepare both worlds before timing
and alternate which world runs frames 3-16 first. Take the median paired
cycle change over 14 warmed trials per crowd and six launches. Repeat
with the 64-member default group first instead of the solo walker.

| 64 spatial actors | Standalone, solo / group first | Navigator, solo / group first |
| --- | ---: | ---: |
| Ungrouped | -1.9% / -1.5% | -0.6% / +0.2% |
| Group, zero weights | +1.8% / +0.7% | +0.9% / +0.5% |
| Group, default weights | +1.1% / +0.4% | +1.5% / +0.9% |

The default Navigator group cost more cycles in 11 of 12 launches.
Group-first time was 20.84 to 21.20 microseconds per actor. Loading
the baseline twice moved that case by -0.3% to +0.8% across four
controls. Solo changes reversed with load order. Treat small differences
as workload signals. [Separate scan time from commit](benchmark-signal-hardening-backlog.md#trb-benchmark-042---isolate-spatial-group-cost-after-the-actor-split)
in G3.

## G3 — Discover eligible neighbors once

Keep direct route following usable without registration. Let a host
register its own discoverable body. An installed controller uses its
existing occupancy. Never create a second actor or ticket for the scan.

- Read the last committed identity, position, radius and velocity. Use
  GridForge for lookup and Trailblazer for eligibility. Keep planar steering
  in native coordinates. Filter unrelated worlds, layers, modes and retired
  lifetimes before ranking. Test equal group numbers across maps, including
  connected sectors. State when neighbors on opposite sides of a seam can
  interact. Avoidance can include agents outside the movement group.
- Check both sides of group eligibility before shaping. Today an active
  caller can see a recently prewarmed peer after its own slot expires.
  Compare first-frame order, peer-only refresh and rejoining a group.
  Keep avoidance available without membership.
- Verify a batch observes a consistent set of poses through preparation.
  Exercise a cell crossing, failed occupancy handoff, stale registration,
  disposal, reuse and a blocked actor. A missed ticket cannot grant passage.
- Trace actual scan work and storage. Check zero radii, disabled influences,
  empty cells, dense cells and coincident actors. Specify capacity and
  exhaustion behavior. Avoid a scan when no influence can contribute.
  Measure before adding a second index or cache.

## G4 — Share decisions and retain native geometry

1. Start with the [spatial steering tests](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs).
   Drive the G2 encounter through public calls in both modes, then supply
   the same accepted states and intended headings through route following.
   Compare the local adjustment before route clearance. Verify one scan
   per active evaluation and no change to lease or slot ownership. Exercise
   a host that omits local steering entirely. Give top-down callers
   independent group and avoidance controls. Preserve the spatial defaults.
   Start planar avoidance as opt-in to protect existing replay trajectories.
   Drive the same manual input past a neighbor with steering omitted,
   installed but idle, then explicitly applied by the host. The first
   two proposals must match. In the third, verify the host can apply
   avoidance once with group forces disabled.
2. Share neighbor eligibility, influence ranges, weighting and cancellation
   rules where equivalent. Keep native vector math and body clearance.
   Inspect spatial vertical separation and horizontal dodge behavior before
   reusing it for ground, flying or swimming agents.
3. Test separation, alignment, cohesion and avoidance separately, then
   together. Cover opposing forces, stationary starts, zero weights,
   very small speeds and exact overlap. A local force may shape a heading
   without owning throttle or erasing valid progress indefinitely.
4. Repeat [the spatial tie](issue-tracker.md#trb-issue-174) in both modes.
   Reverse insertion order and compare accepted traces. Establish stable
   tie selection and accumulation order. Preserve
   intentional slot ordering and document any change to spatial ties.
   Check that the first eligible candidate cannot hide a closer one.

## G5 — Verify the adjusted route in both directions

Use the [passing formation pair](issue-tracker.md#trb-issue-175) as the
control. Both actors can now cross on the shared line and split beyond
the gate without a second work allowance. Then vary
local forces on a proven leg to isolate their effect. Trace the leg through
[spatial adjustment](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Simulation.cs),
[planar step validation](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Steps.cs),
the motor's travel limit and the final accepted motion.

After #175, both hosts cleared the gate with all 64 zero-weight actors.
Immediate A* and Flow finished by frame 153, Scheduled A* by 181 and
Scheduled Flow by 205. No accepted center put the radius inside a post.
All 64 finished at one center. With default group weights, only 7 of
64 A* actors and no Flow actors arrived in either mode by frame 384.
For Immediate A*, 55 actors overlapped a gatepost at least once. Use
that contrast to isolate the effect of local steering. Keep endpoint
contention in G6.

- Put a neighbor on one side of a narrow passage and a blocked cell on
  the other. Keep the original leg clear. Make the adjusted centerline
  clear while the actor's radius overlaps the obstacle. Repeat in open
  ground and with no neighbor. Include a low ceiling for spatial bodies.
- Identify exactly which segment each entry point certifies. A heading
  alone has no travel distance. Where movement is certified, check the
  actual bounded voluntary segment after steering and before submission.
  Reuse the owning sweep, profile, medium, publication and work budget.
  Keep collision resolution, passive carry and host deviations explicit.
- Try the original leg only if it remains proven and eligible. Otherwise
  hold or return the existing retry or budget status. Rejecting an
  adjustment must never invent a detour or slide along the wall. Verify
  an explicit tangent independently for clearance. Never treat exhausted
  work as clear, restart the allowance or advance a cursor on an unproved
  deviation. Compare one-below and sufficient budgets.
- Exercise a scheduled moving-origin connector, stale publication,
  approach to a transition, arrival radius and accepted off-route push.
  No formation offset may replace a requested goal region. Preserve
  action ownership and require route evidence for advancement.

Keep the proven leg as a passing control. Correct any remaining clearance
gaps at the responsible owner and expose the same bounded operation to
direct hosts. Document where a host that
requests only a direction must supply its own clearance check.

## G6 — Verify crowds, recovery and cost

- Drive manual and guided actors into a wall head-on, at a glancing
  angle and into a corner. Compare the requested direction, proposal,
  accepted pose, route progress and next step. With [Gravitas](../site/guides/Gravitas.md#collision-and-traversal-limits),
  verify the actor can stop, then move along the wall on explicit input.
  Repeat with a host-resolved deflection. Commit the displaced pose
  and require fresh clearance before steering from it.
- Separate a [blocked step](../site/guides/NavSteering.md#read-the-result-of-a-step)
  from exhausted recovery. A blocked top-down step preserves the route.
  For [spatial steering](../site/guides/NavSteering.md#when-a-clear-route-is-physically-blocked),
  keep a clear route physically blocked with automatic stopping enabled
  and a fixed positive threshold. Verify four retries, then `OnIsStuck`
  followed by `OnStopMove` once, without arrival. Remove the blocker.
  The trek must stay stopped until the host issues a new order.
  Check that scheduled waiting consumes no retries and that reaching the
  threshold resets recovery. Repeat with the Navigator's threshold falling
  to zero after stationary commits. Verify that zero disables speed-based
  stopping even while the body remains blocked.
- Send ten agents to one point and leave the first arrival there. Use
  collision resolution that prevents overlap. With room for ten, verify
  that the others settle at distinct reachable positions near the goal.
  Then limit the area to fewer than ten legal positions. Decide how hosts
  see that the formation is full and when a released position permits a
  retry. Verify that overflow agents neither keep pushing toward the
  occupied center nor report arrival outside the allowed area. Repeat in
  top-down and spatial modes with different registration orders.
- Send a compact squad and a dispersed squad through the gate. Check
  slot changes, rejected and successful replacement, an unreachable offset,
  arrival, group switching, cancellation and rejoining. Keep live leases
  and peer offsets intact on refusal. Test a 64-agent sparse group after
  churn and a dense crowd with unrelated traffic.
- Restore mid-approach and while blocked. Rebuild transient membership
  and neighbor evidence in stable order. Compare with uninterrupted
  accepted poses, slot ownership and completion order. Test one shared
  Gravitas resolve, then repeat with host resolution and standalone calls.
- Measure setup, acquisition, first scan, replacement and steady movement
  separately. Compare G1, each phase and the final build for one and 64
  actors. Count candidates, cells, sweeps and budget failures alongside
  complete frame time and bytes. Include disabled steering and side-view
  controls. Revisit [sparse slots](done/benchmark-signal-evidence.md#trb-benchmark-009---large-sparse-movement-groups-warrant-scan-attribution)
  and [membership allocations](done/benchmark-signal-evidence.md#trb-benchmark-008---movement-group-updates-allocate-membership-records).
  Preserve existing warm allocation guarantees.
- Run [repository validation](../../AGENTS.md#testing-workflow) on Windows
  and Linux with pinned sources, both targets and profiles, raw coverage
  for both assemblies, JSON and standard MemoryPack replay, complexity and
  DocFX. Show the standalone encounter, integrated squad and clearance rules in
  [NavSteering](../site/guides/NavSteering.md#movement-groups) and
  [Navigator](../site/guides/Navigator.md). Update XML, adapter and
  serialization guidance and [migration](../MIGRATION.md#unreleased).
  Record the final interface decisions, local steering owner, spatial
  clearance finding and any changed replay order here.
