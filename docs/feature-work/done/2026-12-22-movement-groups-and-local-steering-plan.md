# Movement Groups and Local Steering Parity

**Completed 2026-12-25 for top-down and spatial agents.** Send an RTS squad through a
gate toward a common destination. Let them respond to nearby traffic
without steering through the gateposts, skipping an action or losing their
route. Run the same encounter with spatial walkers. Compare an exact goal
with an arrival radius when the first unit stays at the destination.

A formation offset is a preferred target. Multiple actors may choose the
same place. [Deterministic Formation Placement](../2026-12-24-deterministic-formation-placement-plan.md)
owns the separate question of when to assign distinct positions and how
to handle a full formation. Ordinary movement groups remain usable alone.

Side-view platformers stay out of scope. A ledge, ladder or jump has
different constraints from free movement on a plane. Keep side-view
guidance working without group registration, neighbor scans or new tuning.
Revisit only for a concrete platformer behavior with its own traversal rules.

## G1 — Separate formation targets from local steering

**Baseline complete at `5df861eb`.** Membership, a reachable destination
and a safe next step are three separate decisions. A group slot guarantees
neither a distinct cell nor clearance. The [avoidance tie](../issue-tracker.md#trb-issue-174)
and [unverified spatial offset](../issue-tracker.md#trb-issue-175) are fixed.
Keep the original measurements below as the pre-fix baseline for G2–G6.

| Existing owner | Starting behavior |
| --- | --- |
| [Shared coordinator](../../../src/Trailblazer/Navigation/MovementGroups/MovementGroupCoordinatorState.cs) | Membership, active slots, history, formation center and offsets. |
| [Top-down steering](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Groups.cs) | Embeds positions at the layer height, previews replacement and resolves offsets to admissible cells. Groups are scoped by destination map. |
| [Spatial steering](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs) | Maintains group targets and combines separation, alignment, cohesion and nearest-agent avoidance using registered neighbors. |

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
cases. G6 checks what happens under contact. Distinct positions are a
separate placement decision.

Preserve these [replacement rules](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.GuidanceFailures.cs)
when aligning the dimensions. An inadmissible slot can fall back before
search. If a valid but disconnected slot consumes the Immediate replacement
attempt, return `NoPath` and retain both actors' journeys and memberships.
A fresh or accepted scheduled request can retry the common goal later
with its own allowance. [Spatial input rejection](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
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

**Complete.** Keep the [two actor roles](2026-12-22-controller-composition-and-actor-identity-plan.md#c3--separate-actor-input-from-neighbor-discovery)
independent. [Rebuild callers](../../MIGRATION.md#split-spatial-route-input-from-neighbor-discovery)
that used `INavigate` or `ISteer.Speed`. No consumer needed the aggregate
in core, Gravitas, tests, benchmarks, public examples or available LSF,
Rimgate, RTS and Unity host sources. Private consumers and precompiled
plugins remain unverified.

| Owner | Who needs the value |
| --- | --- |
| [Navigator](../../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.cs) | Implements both roles directly. The same accepted ID, root and velocity serve both. The controller keeps the prior root for displacement and supplies rotation and facing to movement, turning and host pose readers. |
| [ISteer](../../../src/Trailblazer/Navigation/Steering/Spatial/ISteer.cs) | The route uses the ID for reservations and self exclusion. The profile supplies shape, foot offset and traversal rights. Steering reads accepted root and velocity for heading, acceleration for braking and a host threshold for recovery. |
| [ISteeringNeighbor](../../../src/Trailblazer/Navigation/Steering/Spatial/ISteeringNeighbor.cs) | GridForge needs an `IVoxelOccupant` with ID, position and occupant group for typed discovery. Avoidance reads radius and alignment reads accepted velocity. A body can participate without owning a route. |
| [Navigator2D](../../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs) | The controller owns disposal and occupancy. Planar steering takes native pose and motion inputs. Only the grid sees the embedded position. No aggregate or planar route interface is needed. Introduce a neighbor view with its first scan in G3. |

Read velocity once for an active spatial heading. Use its magnitude for
local forces, recovery and braking. An installed controller already caches
it at commit. The protected `Velocity` setter keeps that cache in sync.
Setup seeds speed and clears acceleration and threshold on reuse.
Loading derives speed from velocity. The [direct host](../../../tests/Trailblazer.Tests/Navigation/Composition/SpatialRouteTests.cs)
can keep an independent recovery policy or save the result of
`GetStuckThresholdSpeed` at commit. Dividing acceleration components by
the integer frame rate before taking magnitude preserves the 60 Hz result.

### Standalone local steering

Keep [ComputeCombinedSteering](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs)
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
[The idle regression](../../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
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
as workload signals. [Separate scan time from commit](../benchmark-signal-hardening-backlog.md#trb-benchmark-042---isolate-spatial-group-cost-after-the-actor-split)
in G3.

## G3 — Discover eligible neighbors once

**Complete.** [FindNearestNeighbor](../../site/guides/NavSteering.md#find-a-nearby-actor)
works from standalone and installed sessions without a route or observer
ticket. The other body supplies its last accepted pose, velocity, radius
and identity. Prepare everyone before committing anyone. Controllers keep
their existing occupancy and must still own the exact ticket. A missing
neighbor never certifies clearance.

- The [top-down cases](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Neighbors.cs)
  cover direct registration, dense cells, both preparation orders, blocking,
  crossings, failed handoff, same-address reissue, disposal and ID reuse.
  Use the accepted map and layer. Even actors sharing a destination and
  group across connected sectors meet only after entry. Replacing a bound
  layer at the same embedding invalidates the old observer. Side-view
  performs no scan. G4 owns opt-in top-down forces.
- [Spatial discovery](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs)
  remains world-space across grid boundaries. Group forces require current
  slots on both sides, a shared group, destination and ordinal destination
  map ID. The owner index reads the live session slot used for formation.
  Prewarm everyone on entry or rejoin. Avoidance still works independently.
- At `67ad3667`, [peer-only renewal and rejoining](../../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
  leaked group forces and [retiring an old session](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/MovementGroupCoordinator.Tests.cs)
  could remove a replacement. Two tickets for one body doubled separation
  from −0.8 to −1.6. Each spatial slot now contributes once per scan and
  reuses its normalized direction only while the exact velocity matches.
- One typed GridForge resident scan covers the largest enabled range.
  Both modes share strict squared-distance and ID ranking. One pooled
  workspace per simultaneous scan grows with the candidate count and
  clears references on return. There is no second spatial index or
  nearest-N truncation. A full voxel (255 registrations) can refuse
  another ticket. A controller retries on the next eligible commit.

### G3 replay and cost

Repeat the [G1 gate](#gate-replay) on Windows x64 Release, 64 Navigators,
Immediate A*, frames 3-16. Pair isolated loads in one process. Alternate
load order and which case warms first. Measure whole frames, preparation
and commit. On a separate replay, sample `ComputeCombinedSteering` and a
typed resident scan at the same precommit positions. The scan is a control
inside the local workload, so do not add their times.

For [#042](../benchmark-signal-hardening-backlog.md#trb-benchmark-042---isolate-spatial-group-cost-after-the-actor-split),
compare `6c922f7e` with `67ad3667` across eight launches of 14 warmed
trials. Default group cycles rose 0.13% and 0.25% by warm order. Four
identical-build controls ranged from -1.73% to +2.05%. The local computation
rose 1.10% across eight pairs, within the control range of -0.86% to
+1.13%. Neither result isolates a regression in commit.

| G2 cycles per spatial actor | Prepare | Commit | Local computation | Scan alone |
| --- | ---: | ---: | ---: | ---: |
| Ungrouped | 22,630 | 5,309 | 12,648 | 9,670 |
| Zero weights | 54,597 | 5,023 | 39,741 | 14,121 |
| Default group | 75,420 | 7,424 | 52,369 | 16,888 |

For G3, rotate two copies of `67ad3667` and the candidate through all
six load orders. Take the median paired change over ten warmed trials
per launch, then the median across launches. The control compares the
two copies. Bytes cover all 896 actor steps per trial, including crossings.
All five motion traces matched the baseline.

| 64 Navigators | Full frame cycles | Control range | Bytes before / after |
| --- | ---: | ---: | ---: |
| Spatial, default group | -4.57% | -0.56% to +2.01% | 44,416 / 44,416 |
| Spatial, zero weights | -72.80% | -2.20% to +0.84% | 41,544 / 40,448 |
| Spatial, ungrouped | +1.80% | -11.40% to +1.47% | 40,448 / 40,448 |
| Top-down, formation | +2.06% | -2.05% to +2.25% | 40,448 / 40,448 |
| Top-down, ungrouped | +0.21% | -1.82% to +3.58% | 40,448 / 40,448 |

The default group improved in every launch. Across four separate
eight-trial runs its local calculation used 9.97% fewer cycles.
Ungrouped spatial and top-down formation frames cost more in all six
launches against the first baseline and five against the second. Small
differences overlap control variation. Gravitas benchmarks ran concurrently.
See the quieter rerun for [ungrouped avoidance](../benchmark-signal-hardening-backlog.md#trb-benchmark-044---isolate-ungrouped-spatial-avoidance)
and [top-down formation](../benchmark-signal-hardening-backlog.md#trb-benchmark-045---isolate-top-down-formation-cost)
below.

With zero weights the old scan collected 26,156 entries over 896 samples.
G3 skips it. Default groups share each peer's exact velocity calculation.
After warming the scan pool, both spatial hosts saved 79,824 B across
setup and the first two frames with 64 group members. A first scan and
a larger crowd can still grow the buffers. Repeat 896 top-down lookups
at ranges 1 1/8 and 3 3/4 with 64 independent observers at the gate
starts and 64 registered controllers moving through the gate. Each
of five warm repeats allocated 0 B at both ranges.

Run `group-capture 1` on the Release benchmark executable. Keep
[rechecks relative to each block](../benchmark-signal-hardening-backlog.md#trb-benchmark-043---keep-movement-group-capture-on-the-same-replay-phase)
and use the same preparation barrier for both builds. Group factors
are zero here. This isolates membership churn from alignment. A first
G3 candidate added 8 B per rejoin. The final session retains at most
one reusable member and clears formation and scan history on insertion.
A released slot conveys no membership. Replaying `Churn8` on the baseline
with the corrected harness cost 36,608 B per 16 frames at 100 actors
and 177,408 B at 500. Both fell to 0 B with unchanged pose hashes. All seven Release
workloads at both sizes reported 0 B in each measured block. ReleaseLean repeated
both `Churn8` sizes with the same hashes and allocations. This excludes
admission and warmup. Tearing down a whole group can still require
storage on recreation.

### G3 follow-up on a quiet machine

Rebuild `67ad3667` and `98c111c4` with the same pinned siblings. Repeat
the 64-actor gate above on one logical processor with tiering and
concurrent GC off. Verify loaded binaries, reverse execution order each
trial and rotate both baseline copies and G3 through all six load orders.
Use 12 warmed trials per launch for whole frames and 10 separate trials
for the prepare and commit batches. Hold group ID at -1 when disabling
spatial avoidance. Setting weights to zero on group 7 tests a different
path.

| Full frame cycles | G3 vs baseline | G3 vs second copy | Identical builds |
| --- | ---: | ---: | ---: |
| Spatial, avoidance on | +2.94% | +3.87% | +0.83% |
| Spatial, avoidance off | -52.68% | -53.37% | +0.74% |
| Top-down, grouped | +1.78% | +3.33% | -1.05% |
| Top-down, ungrouped | +0.63% | +1.06% | -0.01% |

All four cases matched their own route and pose traces. Blocks allocated
40,448 B on both revisions, including occupancy crossings. With avoidance
off, each load saw one 40,536 B block in each timing series.

**Spatial avoidance.** Preparation rose 3.32% while commit moved -1.18%.
Both builds collected 4,054 residents in 896 scans. With avoidance off,
G3 skipped all 896 scans. With it on, two instrumented runs of seven
warmed trials measured about 2.8-2.9 microseconds collecting residents
per actor. The dodge fell from 587 to 509 ns. Renting and clearing the
workspace took about 117 ns. Checking improving candidates took about
206 ns across 1.8 ticket checks per actor. Treat these as approximate
costs with timer overhead.

In four launches of eight warmed trials on known-live registrations,
omitting ticket checks recovered 3.09% of whole-frame cycles. That
diagnostic build would accept a replaced ticket. Checking only the
winner and retrying stale results against the borrowed list changed
cycles by +0.01% across four seven-trial launches (-1.50% to +2.03%).
Keep the single pass. The [replacement case](../../../tests/Trailblazer.Tests/Navigation/Navigator/NavigatorOccupancyResolution.Tests.cs)
requires the exact ticket even at an unchanged address.

**Top-down formation.** Preparation rose 2.73% while commit moved -0.54%.
Every sample already had a chosen goal. All 896 still computed the
center and spread. In the same instrumented runs, resolution rose from
1.57 to 1.66 microseconds per actor. Omitting map equality in a single-map
probe recovered 1.44% of whole-frame cycles. Skipping the second eligibility
check when every slot qualified saved only 0.56%.

Keep destination checks in both dimensions. Publish each planar member's
pose and frame even with a chosen goal. Skip the two formation passes
only while its offset is frozen and its previous sample is still current.
A peer joining during that interval already resolved its first overlap.
After a gap, [freeze the returning member's peers](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/MovementGroupCoordinator.Tests.cs)
before anyone moves again. Spatial steering still consumes the candidate
target each time.

**Final comparison.** Rotate the two commits and the planar change through
all six load orders, nine warmed trials each. Compare complete frames
against committed G3. Both grouped top-down hosts improved in every
launch. Against pre-G3, the controller saved 14.51% and standalone
steering with a motor saved 14.74%.

| 64 actors vs G3 | Paired cycles | Launch range | Bytes per block, unchanged |
| --- | ---: | ---: | ---: |
| Top-down, grouped Navigator | -17.14% | -18.14% to -15.17% | 40,448 |
| Top-down, grouped standalone | -16.54% | -17.41% to -15.55% | 0 |
| Top-down, ungrouped Navigator | -0.32% | -2.04% to +4.20% | 40,448 |
| Spatial, default group | +0.19% | -0.79% to +1.21% | 44,416 |
| Spatial, zero weights | +0.22% | -3.58% to +1.80% | 40,448 |
| Spatial, ungrouped | +1.06% | -2.75% to +3.09% | 40,448 |

Spatial differences against G3 stayed inside identical-build variation.
Ungrouped spatial actors bypass the changed group update. The remaining
ticket cost against pre-G3 was 3.77% in this run. All six traces plus
ungrouped avoidance off and standalone spatial group steering matched
across the three builds.

## G4 — Share decisions and retain native geometry

[Standalone steering and Navigator](../../site/guides/NavSteering.md#movement-groups)
now use the same force weights, range defaults and [local calculation](../../../src/Trailblazer/Navigation/Steering/LocalSteering.cs).
Spatial weights retain their defaults. Top-down weights start at zero.
A host can opt into avoidance alone and can apply the adjustment to
manual input explicitly. One resident scan covers both ranges. Each
registered peer contributes once, even with multiple tickets. Reuse
a member's direction only while its accepted velocity matches.

- [Top-down](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.LocalSteering.cs)
  checks the accepted map, layer and ticket. A regional member influences
  its peers without moving their formation center. Allowing it to move
  that center redirected an exact-goal peer toward a disconnected slot.
  The standalone velocity overload, motor and host-driven controller
  shape ordinary Solid legs. Keep the original step if a bend cannot
  reduce the remaining distance or the waypoint is already in reach.
  A fallback reuses the host's speed selection. Side-view, connectors,
  actions and planar volume propulsion keep their existing rules.
- [Spatial steering](../../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
  measures separation and approach in 3D and dodges horizontally, including
  for swimmers and flyers. Reject a nonforward heading after normalization.
  A one-unit raw forward component can round to zero beside a strong dodge.
  Both modes keep distance then GUID ordering. Reversing two equal-distance
  registrations preserved three accepted frames in each mode.
- Two peers ahead at 1.2 billion world units previously pulled the observer
  backwards and down. Average near a whole-unit origin to preserve ties
  to even. [Formation centers](../issue-tracker.md#trb-issue-177---formation-centers-saturate-far-from-the-origin)
  need separate treatment because members can be far apart.
  [Recreate planar records](../../MIGRATION.md#enable-top-down-local-steering)
  and prewarm group members in stable order after restore.

### G4 replay and cost

Repeat the [G1 gate](#gate-replay) against `5e60f9b3` with the G3 paired
Windows x64 Release setup, 64 actors, Immediate A* and frames 3-16.
Keep the same pinned dependencies. Compare accepted states separately
from timing. The controller and direct top-down formation traces,
ungrouped top-down trace and spatial zero-weight trace matched the
baseline. Both spatial cases with avoidance enabled changed trajectories.

- With proposals accepted unchanged, default spatial groups used 5.33%
  more cycles across two six-trial launches. A four-launch comparison
  before sharing the planar direction cache measured +5.75%. Forcing
  every spatial actor to accept +1/8 along X each frame instead measured
  -0.06% over four eight-trial launches and +0.23% on a final repeat
  with the shared cache. Identical builds varied from
  -1.92% to +1.65% in that control. The changed route matters to cost.
  The 896-step block fell from 44,416 to 40,448 B. Repeat with
  [candidate counts after G5](../benchmark-signal-hardening-backlog.md#trb-benchmark-046---separate-spatial-crowd-density-from-steering-cost).
- Sharing the spatial direction cache with top-down members saved 10.07%
  of full-frame cycles over eight paired trials with all forces enabled.
  The 16-frame trace matched the uncached version. In a separate
  eight-trial comparison, enabling all four weights on top-down
  Navigators raised the median actor step from 8.23 to 29.65 microseconds
  (about 1.37 ms extra per frame for 64 actors). Both blocks allocated
  40,448 B, including crossings. Direct top-down formation stayed at 0 B.
  Tuning adds 48 B per planar session. Across 64 grouped actors, setup
  through frame two allocated about 12-14 KiB more including the owner
  index and reusable members.

In a separate untimed replay the pose and heading hashes matched the
timed builds. For frames 3-16 the default spatial group made 890 scans
on both builds. Mean progress along X since spawn rose from 0.33 to 1.44
units. The scans returned 19,395 then 25,461 residents, with 18,311 then
24,555 eligible peer contributions. The ungrouped control returned
4,054 then 4,052 residents across 896 scans.

Standalone spatial peers and Navigator agreed on all 98,304 accepted
positions over 384 frames in the four 64-actor combinations of A* and
Flow with Immediate and Scheduled acquisition. Compare the same
default-weight group, prepare everyone first and accept every proposal.
Immediate and Scheduled A* finished with 63 and 62 arrivals respectively.
Neither Flow run had an arrival. Use the G5 cases below to investigate.

Windows and Linux passed both profiles on pinned sources. Release ran
5,028 core and 265 adapter tests, ReleaseLean 4,796 and 242. Both
assemblies met the raw coverage gate in every run. DocFX passed with
warnings as errors and the assembled Pages check passed.

## G5 — Verify the adjusted route in both directions

A clear leg can become unsafe when local steering bends it. The
[formation pair](../issue-tracker.md#trb-issue-175) passed a narrow gate.
But with 64 default-weight walkers and every proposal accepted, 55 A*
actors clipped a post after #175. G4 improved that to 34. Seven Flow
actors still clipped a post and the entire Flow group stopped by frame 80.
Rebasing a displaced foot onto the same cell kept asking for an exit
that its current pose could no longer reach.

- [Top-down](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Clearance.cs)
  and [spatial](../../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
  steering try the straight leg once if the actual bend loses progress or
  lacks clearance. The two attempts share the remaining work. Exhaustion,
  capacity pressure and stale evidence hold travel without a fresh attempt.
  Keep speed selection, action ownership and scheduled connector validation
  separate. Side-view still follows its authored actions.
- [SpatialMovement](../../../src/Trailblazer/Navigation/SpatialMovement.cs)
  checks voluntary travel after propulsion and braking. The motorless path
  checks the distance-limited suggestion. Both share their checks with
  Navigator. A raw heading still leaves clearance to the host. See
  [checked travel](../../site/guides/NavSteering.md#check-the-next-step) and
  [migration](../../MIGRATION.md#check-guided-travel-after-steering).
- A Solid Flow proposal must also stay on its selected passage. Only the
  actual foot may recover. An actor can return to its own cell anchor
  without avoidance pushing it away again. Brake at the proved rejoin
  point and keep the selected action pending until the host completes it.
- [Short steps](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationInteriorMotionTests.cs)
  on open rectangular ground can prove the swept box with the live prism
  and passable neighbors. An inconclusive box falls back to exact geometry.
  For [unequal ceilings](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationAutomaticSeamTests.Visibility.cs),
  check the published opening even when only a shoulder has crossed.
  Wide actors may need more work. The generated sector example now uses
  its existing explicit Flow budget for Navigator too.

### G5 replay and cost

Repeat the [gate](#gate-replay) against `d5a230a3`. Use the checked
standalone step and the same accepted velocity as Navigator. All 64
spatial actors arrived in each run. The two hosts matched at all
98,304 default-weight positions. Test each consecutive segment against
both posts at X 9.5–10.5, outside Z 4.5–5.5. Compare minimum squared
distance with (⅜)², allowing tangency. No segment overlapped a post,
including in the four zero-weight controls. The 294,912 rows across
these twelve traces matched after normalizing line endings on Windows
and Linux in both Release and ReleaseLean. Include the frame, actor,
acquisition, arrival, pose, displacement, slot, visibility, goal, approach
target, raw and adjusted headings and movement status in the trace.
Compare the raw heading hook only between standalone hosts.

| Acquisition | Last arrival with defaults | Last arrival with zero weights | Default recovery / budget holds |
| --- | ---: | ---: | ---: |
| Immediate A* | 157 | 153 | 13 / 10 |
| Immediate Flow | 169 | 153 | 44 / 6 |
| Scheduled A* | 184 | 181 | 29 / 10 |
| Scheduled Flow | 218 | 205 | 112 / 16 |

These runs allow actors to share the destination. They establish clearance
through the gate. G6 adds physical rejection and measures contention at
the destination.

On Windows x64 .NET 10 Release, use the pinned siblings, CPU 6, tiering
and concurrent GC off. Compare complete Immediate A* frames 3–16 for 64
actors. Alternate build order across seven measured pairs after two
warmups in each of two opposite-order launches. Report median paired
cycles and median microseconds per actor. For matched movement commit
⅛ unit along +X regardless of the proposal. Count work separately in
untimed runs. Default-weight poses and headings matched the timed builds.

| Mode | G4 µs | G5 µs | Cycles |
| --- | ---: | ---: | ---: |
| Spatial group, defaults | 21.119 | 23.709 | +11.91% |
| Spatial group, zero weights | 4.033 | 5.479 | +34.83% |
| Spatial, ungrouped | 7.253 | 9.754 | +35.59% |
| Matched spatial group, defaults | 14.861 | 18.982 | +28.01% |
| Matched spatial group, zero weights | 4.021 | 7.148 | +76.63% |
| Top-down Navigator, all forces | 30.644 | 30.445 | −0.57% |
| Top-down standalone, all forces | 8.311 | 8.366 | +0.37% |

| Default spatial group, 14 frames | Scans | Residents | Eligible peers | Step checks | Moving steps | ns per eligible peer | µs per moving step |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| G4, accept proposals | 890 | 25,461 | 24,555 | 0 | 890 | 771 | 21.26 |
| G5, accept proposals | 895 | 25,924 | 25,003 | 897 | 895 | 850 | 23.74 |
| G4, matched movement | 896 | 25,704 | 24,808 | 0 | 896 | 537 | 14.86 |
| G5, matched movement | 896 | 25,704 | 24,808 | 896 | 896 | 686 | 18.98 |

Divide full block time by each count. This includes all host work.
The two launches measured +11.85% and +11.98% cycles for the default
spatial group. The matched steps measured +26.14% and +29.89%.

After the unequal-ceiling and refused-heading fixes, repeat against the
final Release binary. The replay matched byte for byte. Default walkers
took 21.722 → 25.169 µs (+14.51% cycles, +0.22 ms per 64 actors).
Zero weights measured +34.38% and ungrouped +42.34%. Matched steps
measured +24.87% with defaults and +77.26% with zero weights. Small
top-down changes (−0.51% Navigator and −1.35% standalone) remain
inconclusive. Even with identical density, checking actual spatial
displacement has a cost.
The initial exact sweep on every step took about 90 µs per actor with
default weights. Keep the faster checked version and
[track proof reuse](../benchmark-signal-hardening-backlog.md#trb-benchmark-047---reuse-spatial-step-clearance).
Frame allocations stayed at 40,448 B per controller block including
crossings and 0 B for direct top-down movement. Over 256 warmed
constructions a standalone spatial session grew from 872 to 984 B.
The Flow sample remains 216 B.

The generated column now exercises both swimming and flight through
Navigator. On Windows and Linux, Release passed 5,100 core and 265 adapter
tests, ReleaseLean 4,868 and 242. Both assemblies met the full raw coverage
gate in every lane. DocFX passed with warnings as errors. The assembled
Pages check verified 561 rendered pages and 36 required files.

## G6 — Verify crowds, recovery and cost

**Complete.** The host chooses a rally radius, a pursuit order or a
specific station. A movement group shapes the journey. It does not
allocate space. [Deterministic Formation Placement](../2026-12-24-deterministic-formation-placement-plan.md)
owns capacity and distinct assignment. The [squad example](../../site/guides/Navigator.md#send-a-squad-through-a-gate)
shows the existing choices.

### Observe contention with existing orders

Start with the [gate replay](#gate-replay) settings, both Navigators,
steering plus motor, all four weights enabled and 384 frames. Remove
the wall. Give actors 1–10 the following X/Z starts, in order.

```text
(12,5) (12,3) (12,7) (16,1) (16,9) (20,5) (20,3) (20,7) (14,1) (18,9)
```

Within two units of (16,5), keep (14,5) and X 15–17 at Z 4–6 for
ten centers. Remove Z 6 within that rectangle for seven. These are authored
centers, not a continuous packing guarantee. For the blocked flag change
the center of the ten layout to Gas only.

Submit and prewarm in ID order. Prepare everyone. In ascending ID order
veto a whole step if relative swept center separation would fall below
¾. Earlier actors follow their accepted segments and later ones stay
put for this test. Commit everyone once. Apply no push or collision signal.
Repeat with reversed registration. All 208 comparisons matched, including
proposals, accepted poses, statuses and arrival order. No veto created an
arrival. No regional arrival was out of range.

Each count below is a distinct arrival with contact enforced. Read each
row as Immediate A*, Scheduled A*, Immediate Flow and Scheduled Flow.

| Layout and order | Top-down | Spatial |
| --- | --- | --- |
| Ten or seven, exact, alone or group 7 | 1 / 1 / 1 / 1 | 1 / 1 / 1 / 1 |
| Ten, radius 2 | 5 / 5 / 5 / 6 | 3 / 3 / 3 / 3 |
| Ten, radius 2, group 7 | 5 / 5 / 5 / 6 | 4 / 4 / 4 / 3 |
| Seven, radius 2 | 4 / 4 / 4 / 4 | 2 / 2 / 2 / 2 |
| Seven, radius 2, group 7 | 4 / 4 / 4 / 5 | 3 / 3 / 2 / 3 |
| Blocked flag, radius 2 | 5 / 5 / 5 / 5 | 3 / 3 / 3 / 3 |

- With overlap permitted, all ten could reach one exact point. Blocking
  that point returned `InvalidEnd` on exact orders. Regional orders with
  overlap permitted admitted all ten even on the blocked layout.
- With the first arrival parked on the ten layout, ungrouped Immediate
  A* reported 3,218 vetoes top-down and 3,243 spatial, including 3,209
  and 3,234 repeats. Nine actors tried every one of the last 32 frames.
  Removing the first arrival after frame 192 added one arrival to every
  ungrouped radius run on ten and none on seven. With just one follower
  from (12,5) behind a leader at (16,5), releasing it brought the follower
  home on frame 199 top-down, 201 spatial A* or 202 spatial Flow.
- Restore the gate. Fill X 8 then 7, each at Z 5, 4, 6, 3 and 7.
  Retarget group 7 from (16,5) to (4,5) then back at frames 161 and
  321. Run 160 frames per leg. Count actors across the far edge of
  the gate at leg end. All ten crossed each way with overlap allowed.
  With contact at most two crossed per leg. Immediate A* gave 1 / 1 / 0
  in both modes. A reachable point and a free approach are separate
  requirements. [F1](../2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough)
  owns larger crowds, alternate radii and moving objectives.

### Verify collision and recovery

Run the [gate replay](#gate-replay) again with groups, accepting the
proposals unchanged. All 64 arrived in each of 28 runs. No swept disk
entered a post in 688,128 actor-frames. The table gives the last arrival
frame. Holds count spatial actor-frames with local recovery required
or budget exceeded. All recovered within the replay.

| Order | Top-down zero / all weights | Spatial zero / default weights | Spatial default recovery / budget holds |
| --- | ---: | ---: | ---: |
| Immediate A* | 161 / 184 | 153 / 157 | 13 / 10 |
| Scheduled A* | 317 / 374 | 181 / 184 | 29 / 10 |
| Immediate Flow | 161 / 184 | 153 / 170 | 44 / 6 |
| Scheduled Flow | 336 / 380 | 205 / 218 | 112 / 16 |

The standalone and Navigator traces agreed on acquisition, accepted
position, slot and arrival each frame for both spatial settings and
top-down zero weights. The standalone top-down crowd omitted registration.
Use the registered Navigator for its all-forces column and the two-body
test below to compare both integrations with avoidance enabled.

- A top-down dodge beside a parked actor cleared the gatepost but left
  the next sweep blocked. [TRB-Issue-178](../issue-tracker.md#trb-issue-178---a-top-down-dodge-strands-the-actor-beside-a-gatepost)
  now reaches the goal in ten frames in the two-body host. Recheck
  [the same leg](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Gate.cs)
  with standalone modules and Navigator. The bend, continuation and
  optional straight retry share the motion budget.
- Spatial direct legs used to wait 13 or 61 frames at this corner.
  [TRB-Issue-180](../issue-tracker.md#trb-issue-180---a-spatial-dodge-can-wait-a-full-visibility-interval)
  retires a refused direct leg and checks the local turn back toward
  the waypoint on Solid A* bends.
- [Gravitas](../../site/guides/Gravitas.md#collision-and-traversal-limits)
  stops inward travel and accepts an explicit tangent. Guided wall
  and corner replays cover both algorithms. A host push changes the
  accepted pose and the next proposal needs fresh clearance.
- A blocked top-down step keeps the route. With a positive threshold,
  [spatial steering](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
  retries four times, raises `OnIsStuck` then `OnStopMove` once and
  awaits a new order. Waiting on a ticket spends no retry. Reaching
  the threshold resets the count. A stationary Navigator's threshold
  can fall to zero and disable this recovery. The host owns that policy.

### Preserve group intent through replacement and restore

- Formation uses feet from admission through prewarm, sampling and
  profile replacement. Neighbor discovery still uses accepted bodies.
  In the late-join case a half-unit root offset used to move the
  target from X 2½ to 3. Ranged members in either dimension retain
  local influence without moving the formation center. An idle actor's
  profile change cannot publish a formation slot.
- A compact group can use its offsets at the exact edge of its spread.
  With foot coordinates the [gate pair](../../../tests/Trailblazer.Tests/Navigation/Navigator/Navigator.Formation.Tests.cs)
  reached that equality at the shared goal. Treating the boundary as
  inside collapsed both targets. The pair still splits to Z 4 and 6.
  The wider approach still takes the common goal.
- After only one member moves, [spatial](../../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
  X 1⅜ and 2⅝ formerly became 1½ and 2½ on load. Restore the frozen
  offset and the pending choice of direct leg. Retry it even after the
  peer arrives. Blocking that offset falls back to X 2. Changing worlds
  releases the old slot and pending choice.
- [Top-down](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Recovery.cs)
  X 2 and 4 formerly became 2 and 3. Reprove the chosen cell, including
  after a radius change. Both traces include a held step at cell centers
  while restored guidance reacquires its source. JSON and standard
  MemoryPack match the uninterrupted accepted poses and completion order
  in these controls.
- [Migrate checkpoints](../../MIGRATION.md#recreate-group-checkpoints).
  Slots, guide leases, proof and tickets remain transient. Fresh evidence
  can change the route. [TRB-Issue-179](../issue-tracker.md#trb-issue-179---a-spatial-direct-leg-can-change-after-saving-across-a-cell-face)
  subsequently fixed spatial direct reproof across a cell face. [TRB-Issue-177](../issue-tracker.md#trb-issue-177---formation-centers-saturate-far-from-the-origin)
  covers large coordinates.

### Compare cost and close the plan

The [actor split](#g2--audit-and-simplify-actor-and-neighbor-contracts)
stands. A route input need not be discoverable and a neighbor need not
own a route. Steering owns the [shared local decisions](#g4--share-decisions-and-retain-native-geometry).
Each dimension owns its geometry. Top-down weights default to zero.
Side-view retains its authored traversal. See
[spatial clearance](../benchmark-signal-hardening-backlog.md#trb-benchmark-047---reuse-spatial-step-clearance),
[top-down clearance](../benchmark-signal-hardening-backlog.md#trb-benchmark-048---reuse-top-down-clearance-work-across-a-dodge)
and [registration-aware queries](../benchmark-signal-hardening-backlog.md#trb-benchmark-079)
for the remaining performance work.

Run `group-capture 1` with the [movement-group fixture](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationMovementGroupFrameBenchmarks.cs).
For the 64-actor check add 64 to the local capture counts alongside 100
and 500. In three warmed 16-frame blocks per size, all seven workloads
repeated their pose hashes and allocated 0 B inside the frames. This
includes both sparse layouts and repeated joins. Initial group creation
and the admission pass still allocate. This fixture isolates membership
and keeps the actors away from the occupancy crossings measured below.

Use the [gate setup](#gate-replay) on Windows x64 .NET 10 Release with
the same pinned sibling assemblies for all six builds. Use Immediate A*,
32 Hz, tiering and concurrent GC off, stable actor order and accepted
proposals. Warm each case twice. Alternate build order over six passes.
Use `5df861eb`, `c6f6cf9a`, `98c111c4`, `d5a230a3`, `5db552a6`
and the G6 fix. The G1 avoidance tie could change the trace
between runs. Treat its times as historical context. After frame 16
replace the order with (15,5) from the accepted pose. All submitted
replacements succeeded. Separate binding, submission and the next frame.
Spatial acquisition starts on frame 1. Top-down Immediate submission
includes acquisition. Spatial scans start on frame 2 and top-down on
frame 3 in the grouped runs.

The first two tables give median wall time per actor per frame for
frames 3–16. Bytes cover all actors over those 14 frames, including
registration crossings. Unmarked rows use Navigator and default weights.
Standalone includes the motor. Motor-only and side-view controls use
manual input. Top-down local forces first shipped in G4. Different poses
and scan densities across phases affect timing. Use the paired controls
below to isolate G6.

| µs per actor at 64 | G1 | G2 | G3 | G4 | G5 | G6 | G6 block B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Spatial group | 22.03 | 23.33 | 22.53 | 23.66 | 26.64 | 26.72 | 40,448 |
| Spatial standalone group | 23.83 | 24.05 | 20.06 | 20.72 | 24.05 | 23.19 | 40,448 |
| Spatial group, zero weights | 18.59 | 17.78 | 4.11 | 4.08 | 5.71 | 8.55 | 40,448 |
| Spatial, ungrouped | 8.13 | 8.34 | 7.19 | 8.13 | 10.15 | 11.06 | 40,448 |
| Top-down group | 10.42 | 11.51 | 11.18 | 9.59 | 9.25 | 9.17 | 40,448 |
| Top-down standalone group | 11.52 | 10.63 | 11.71 | 9.20 | 10.17 | 10.07 | 0 |
| Top-down group, all forces | — | — | — | 34.13 | 34.42 | 37.64 | 40,448 |
| Top-down, ungrouped | 8.75 | 8.73 | 8.88 | 9.83 | 8.99 | 9.37 | 40,448 |
| Spatial motor only | 1.50 | 1.48 | 1.50 | 1.81 | 1.60 | 1.59 | 40,448 |
| Top-down motor only | 1.40 | 1.65 | 1.41 | 1.42 | 1.34 | 1.35 | 40,448 |
| Side-view | 1.63 | 1.70 | 1.90 | 1.58 | 1.57 | 1.87 | 40,448 |

| µs per actor at 1 | G1 | G2 | G3 | G4 | G5 | G6 | G6 block B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Spatial group | 5.67 | 5.90 | 5.90 | 6.19 | 8.05 | 7.93 | 632 |
| Spatial standalone group | 4.84 | 4.73 | 4.91 | 4.97 | 6.88 | 6.86 | 632 |
| Spatial group, zero weights | 5.58 | 6.01 | 4.66 | 4.69 | 6.30 | 6.31 | 632 |
| Spatial, ungrouped | 5.34 | 5.50 | 5.65 | 5.77 | 7.64 | 7.55 | 632 |
| Top-down group | 10.53 | 10.68 | 11.69 | 10.62 | 10.93 | 11.88 | 632 |
| Top-down standalone group | 9.79 | 9.98 | 11.06 | 10.13 | 10.44 | 11.22 | 0 |
| Top-down group, all forces | — | — | — | 13.27 | 14.00 | 14.67 | 632 |
| Top-down, ungrouped | 10.16 | 10.40 | 11.25 | 10.21 | 10.89 | 11.60 | 632 |
| Spatial motor only | 2.74 | 2.76 | 2.76 | 2.87 | 2.82 | 2.86 | 632 |
| Top-down motor only | 3.09 | 2.60 | 2.79 | 2.75 | 2.62 | 2.67 | 632 |
| Side-view | 2.76 | 2.83 | 3.01 | 3.13 | 2.89 | 2.86 | 632 |

| G6 µs per actor | Bind | Submit | Frame 1 | Frame 2 | Frame 3 | Replace | Frame 17 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Spatial group, 1 | 18.25 | 2.15 | 185.90 | 16.80 | 8.70 | 1.40 | 102.55 |
| Top-down group, 1 | 12.90 | 2923.45 | 20.65 | 15.10 | 12.60 | 1906.75 | 16.85 |
| Top-down group, all forces, 1 | 14.45 | 2985.00 | 26.10 | 15.50 | 21.75 | 1906.05 | 21.55 |
| Spatial group, 64 | 3.49 | 1.10 | 241.40 | 18.86 | 22.11 | 1.59 | 207.12 |
| Top-down group, 64 | 2.08 | 4307.28 | 206.68 | 7.58 | 9.24 | 3364.62 | 177.78 |
| Top-down group, all forces, 64 | 2.09 | 4239.60 | 213.30 | 7.57 | 27.51 | 3465.97 | 223.89 |

Counters came from separate untimed copies with matching frame-16 hashes.
Residents include the observer. A spatial check can finish inside one
prism or use an ordinary portal without calling the exact union sweep.
Of 897 G6 spatial checks, 876 used the interior proof. The top-down
group without local forces performed 896 checks and 896 sweeps in
every phase, with no resident scans.

| 64 actors, frames 3–16 | Scans | Residents | Scan cells | Checks | Body sweeps | Budget failures |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| G1 spatial group | 892 | 19278 | 2861 | 0 | 0 | 0 |
| G2 spatial group | 890 | 19395 | 2857 | 0 | 0 | 0 |
| G3 spatial group | 890 | 19395 | 2857 | 0 | 0 | 0 |
| G4 spatial group | 890 | 25461 | 3190 | 0 | 0 | 0 |
| G5 spatial group | 895 | 25924 | 3206 | 897 | 2 | 0 |
| G6 spatial group | 895 | 25924 | 3206 | 897 | 2 | 0 |
| G4 top-down group, all forces | 896 | 32934 | 3154 | 896 | 896 | 0 |
| G5 top-down group, all forces | 896 | 32934 | 3154 | 896 | 896 | 0 |
| G6 top-down group, all forces | 896 | 32934 | 3154 | 896 | 1024 | 0 |

#### Isolate the top-down continuation

Repeat the 64-actor comparison in pairs with a control that skips just
the second sweep. Alternate order over 12 trials, reverse the launch
order and repeat eight times. G5, the control and the first G6 fix took
33.19, 33.91 and 35.22 µs per actor respectively with all forces.
The fix used 6.0% more cycles than G5 in the median pair (20 of 20
higher) and 5.7% more than the control (19 of 20 higher), about 125 µs
extra per group frame over the control. At default top-down weights
the difference from the control was −0.2% (10 of 20 higher). All three
allocated 40,448 B over the block. The first 17 frames matched on
proposals and accepted poses, including the replacement.

Check apparent outliers in the six-pass table with reversed controls.
The spatial zero-weight comparison fell to −1.2% cycles (5 of 12 higher).
Ungrouped spatial and manual side-view controls moved +2.1% and +4.1%.
Solo top-down controls moved +1.5% with formation, +2.2% ungrouped
and +0.7% with all forces. These controls do not isolate a recurring
cost of the continuation. The group member stayed at 176 B after
packing the flags together. The transient planar load record grew
from 224 to 248 B inline on .NET 10 x64.

An isolated trial passed the guide's exact cell to `ValidateMotion`
and reused the first sweep's bound layers. It still traced the full
return leg and charged one probe for the waypoint owner. It matched
all 688,128 gate samples and all 208 contact comparisons. A seam test
confirmed the destination grid, a missing owner returned `Stale` and
the one-probe-short case held the step.

Repeat ten pairs per launch in both orders, pinning the calling thread
and reading thread cycles. Concurrent WSL tests made wall time noisy.
The trial cost +0.56% in one order and −0.79% in reverse relative to
the fix (+0.16% median, 11 of 20 higher). Keep the simpler implementation.
Against the control without the return sweep the retained fix cost
+4.75% with all forces (19 of 20 higher) and +0.07% with default weights.
Allocations stayed flat. [TRB-Benchmark-048](benchmark-signal-evidence.md#trb-benchmark-048---reuse-top-down-clearance-work-across-a-dodge)
later reused the outward sweep for 97 of the 128 return legs.

### Final checks

Windows and Linux (Ubuntu on WSL) used the pinned sibling sources with
`UseLocalLsfStack=true`. Both target frameworks built in each profile.
Release passed 5,137 core and 273 adapter tests per OS. ReleaseLean
passed 4,897 and 250. All four raw gates reported full line, branch
and executable-method coverage for both assemblies. Changed-file
formatting, DocFX with warnings as errors and the assembled Pages
check passed (561 pages and 36 required files).
