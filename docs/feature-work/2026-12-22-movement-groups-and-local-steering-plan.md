# Movement Groups and Local Steering Parity

**In progress for top-down and spatial agents.** Send an RTS squad through a
gate toward a common destination. Let them respond to nearby traffic
without steering through the gateposts, skipping an action or losing their
route. Run the same encounter with spatial walkers. Compare an exact goal
with an arrival radius when the first unit stays at the destination.

A formation offset is a preferred target. Multiple actors may choose the
same place. [Deterministic Formation Placement](2026-12-24-deterministic-formation-placement-plan.md)
owns the separate question of when to assign distinct positions and how
to handle a full formation. Ordinary movement groups remain usable alone.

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
cases. G6 checks what happens under contact. Distinct positions are a
separate placement decision.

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

**Complete.** [FindNearestNeighbor](../site/guides/NavSteering.md#find-a-nearby-actor)
works from standalone and installed sessions without a route or observer
ticket. The other body supplies its last accepted pose, velocity, radius
and identity. Prepare everyone before committing anyone. Controllers keep
their existing occupancy and must still own the exact ticket. A missing
neighbor never certifies clearance.

- The [top-down cases](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Neighbors.cs)
  cover direct registration, dense cells, both preparation orders, blocking,
  crossings, failed handoff, same-address reissue, disposal and ID reuse.
  Use the accepted map and layer. Even actors sharing a destination and
  group across connected sectors meet only after entry. Replacing a bound
  layer at the same embedding invalidates the old observer. Side-view
  performs no scan. G4 owns opt-in top-down forces.
- [Spatial discovery](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs)
  remains world-space across grid boundaries. Group forces require current
  slots on both sides, a shared group, destination and ordinal destination
  map ID. The owner index reads the live session slot used for formation.
  Prewarm everyone on entry or rejoin. Avoidance still works independently.
- At `67ad3667`, [peer-only renewal and rejoining](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
  leaked group forces and [retiring an old session](../../tests/Trailblazer.Tests/Navigation/MovementGroups/MovementGroupCoordinator.Tests.cs)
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

For [#042](benchmark-signal-hardening-backlog.md#trb-benchmark-042---isolate-spatial-group-cost-after-the-actor-split),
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
See the quieter rerun for [ungrouped avoidance](benchmark-signal-hardening-backlog.md#trb-benchmark-044---isolate-ungrouped-spatial-avoidance)
and [top-down formation](benchmark-signal-hardening-backlog.md#trb-benchmark-045---isolate-top-down-formation-cost)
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
[rechecks relative to each block](benchmark-signal-hardening-backlog.md#trb-benchmark-043---keep-movement-group-capture-on-the-same-replay-phase)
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
Keep the single pass. The [replacement case](../../tests/Trailblazer.Tests/Navigation/Navigator/NavigatorOccupancyResolution.Tests.cs)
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
After a gap, [freeze the returning member's peers](../../tests/Trailblazer.Tests/Navigation/MovementGroups/MovementGroupCoordinator.Tests.cs)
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

[Standalone steering and Navigator](../site/guides/NavSteering.md#movement-groups)
now use the same force weights, range defaults and [local calculation](../../src/Trailblazer/Navigation/Steering/LocalSteering.cs).
Spatial weights retain their defaults. Top-down weights start at zero.
A host can opt into avoidance alone and can apply the adjustment to
manual input explicitly. One resident scan covers both ranges. Each
registered peer contributes once, even with multiple tickets. Reuse
a member's direction only while its accepted velocity matches.

- [Top-down](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.LocalSteering.cs)
  checks the accepted map, layer and ticket. A regional member influences
  its peers without moving their formation center. Allowing it to move
  that center redirected an exact-goal peer toward a disconnected slot.
  The standalone velocity overload, motor and host-driven controller
  shape ordinary Solid legs. Keep the original step if a bend cannot
  reduce the remaining distance or the waypoint is already in reach.
  A fallback reuses the host's speed selection. Side-view, connectors,
  actions and planar volume propulsion keep their existing rules.
- [Spatial steering](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
  measures separation and approach in 3D and dodges horizontally, including
  for swimmers and flyers. Reject a nonforward heading after normalization.
  A one-unit raw forward component can round to zero beside a strong dodge.
  Both modes keep distance then GUID ordering. Reversing two equal-distance
  registrations preserved three accepted frames in each mode.
- Two peers ahead at 1.2 billion world units previously pulled the observer
  backwards and down. Average near a whole-unit origin to preserve ties
  to even. [Formation centers](issue-tracker.md#trb-issue-177---formation-centers-saturate-far-from-the-origin)
  need separate treatment because members can be far apart.
  [Recreate planar records](../MIGRATION.md#enable-top-down-local-steering)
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
  [candidate counts after G5](benchmark-signal-hardening-backlog.md#trb-benchmark-046---separate-spatial-crowd-density-from-steering-cost).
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
[formation pair](issue-tracker.md#trb-issue-175) passed a narrow gate.
But with 64 default-weight walkers and every proposal accepted, 55 A*
actors clipped a post after #175. G4 improved that to 34. Seven Flow
actors still clipped a post and the entire Flow group stopped by frame 80.
Rebasing a displaced foot onto the same cell kept asking for an exit
that its current pose could no longer reach.

- [Top-down](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Clearance.cs)
  and [spatial](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs)
  steering try the straight leg once if the actual bend loses progress or
  lacks clearance. The two attempts share the remaining work. Exhaustion,
  capacity pressure and stale evidence hold travel without a fresh attempt.
  Keep speed selection, action ownership and scheduled connector validation
  separate. Side-view still follows its authored actions.
- [SpatialMovement](../../src/Trailblazer/Navigation/SpatialMovement.cs)
  checks voluntary travel after propulsion and braking. The motorless path
  checks the distance-limited suggestion. Both share their checks with
  Navigator. A raw heading still leaves clearance to the host. See
  [checked travel](../site/guides/NavSteering.md#check-the-next-step) and
  [migration](../MIGRATION.md#check-guided-travel-after-steering).
- A Solid Flow proposal must also stay on its selected passage. Only the
  actual foot may recover. An actor can return to its own cell anchor
  without avoidance pushing it away again. Brake at the proved rejoin
  point and keep the selected action pending until the host completes it.
- [Short steps](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationInteriorMotionTests.cs)
  on open rectangular ground can prove the swept box with the live prism
  and passable neighbors. An inconclusive box falls back to exact geometry.
  For [unequal ceilings](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationAutomaticSeamTests.Visibility.cs),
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
[track proof reuse](benchmark-signal-hardening-backlog.md#trb-benchmark-047---reuse-spatial-step-clearance).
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

**In progress at `5db552a6`.** Finish the existing movement contracts before
extending them. A rally can succeed within a radius. A horde following a
moving target can succeed without settling. A squad assigned to guard
specific stations needs a stronger guarantee. Keep that last case in
[Deterministic Formation Placement](2026-12-24-deterministic-formation-placement-plan.md).
G6 supplies the baseline without adding an allocator or changing defaults.

### Observe contention with existing orders

- Send ten actors to one point. Leave the first arrival there and prevent
  physical overlap. Repeat with room for ten bodies, then seven. Compare
  exact requests, a positive `arrivalRadius` and grouped offsets. Include
  a blocked center with a reachable approach. Run top-down and spatial
  actors with stable submissions and reversed registration order.
- Measure who actually arrives, how many distinct positions they occupy,
  how often blocked agents push again and what happens when a place opens.
  Separate waiting for a guide from waiting on another body. Keep a
  stationary blocker and a temporary one as separate controls. Check the
  [proved approach](../site/guides/Pathing.md#endpoints) after accepted
  motion. A stopped or rejected step alone cannot complete the order.
- Repeat the [gate](#gate-replay) with a host moving the target to the
  other side and back. Compare progress through the opening, response to
  the new order and persistent stragglers. Report contention separately
  from pathfinding failures. The host chooses when to retarget, stop or
  resume. Keep attack permission and collision policy outside steering.
- Record the limit of current behavior even when fewer than ten settle.
  [F1](2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough)
  scales the comparison to hundreds and thousands. The placement plan
  owns distinct assignments, capacity reporting and retry on release.

### Verify collision and recovery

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

### Preserve group intent through replacement and restore

- Check spatial admission, sampling, prewarming and profile replacement
  in foot coordinates. Keep body positions for neighbor discovery. With
  a root offset of ½ and a late join one unit to the right, the baseline
  aimed at X = 3 instead of 2.5 on level ground. Isolate regional members
  from the formation center while preserving their local influence, as in
  top-down steering. Test this separately from the
  [large-coordinate issue](issue-tracker.md#trb-issue-177---formation-centers-saturate-far-from-the-origin).
- Checkpoint after only one member moves. On the baseline the spatial pair
  ended at X = 1.375 and 2.625 uninterrupted, but 1.5 and 2.5 after stable
  prewarming on load. Preserve the chosen intent through a fresh route
  proof. Reproduce the top-down case with a passing uninterrupted control
  before attributing a difference to load. Keep transient slots, tickets
  and guide evidence out of saved data.
- Send a compact squad and a dispersed squad through the gate. Check
  slot changes, rejected and successful replacement, an unreachable offset,
  arrival, group switching, cancellation and rejoining. Keep live leases
  and peer offsets intact on refusal. Test a 64-agent sparse group after
  churn and a dense crowd with unrelated traffic.
- Restore mid-approach and while blocked. Rebuild transient membership
  and neighbor evidence in stable order. Compare with uninterrupted
  accepted poses, slot ownership and completion order. Test one shared
  Gravitas resolve, then repeat with host resolution and standalone calls.

### Compare cost and close the plan

- Measure setup, acquisition, first scan, replacement and steady movement
  separately. Compare G1, each phase and the final build for one and 64
  actors. Count candidates, cells, sweeps and budget failures alongside
  complete frame time and bytes. Include disabled steering and side-view
  controls. Revisit [sparse slots](done/benchmark-signal-evidence.md#trb-benchmark-009---large-sparse-movement-groups-warrant-scan-attribution)
  and [membership allocations](done/benchmark-signal-evidence.md#trb-benchmark-008---movement-group-updates-allocate-membership-records).
  Preserve existing warm allocation guarantees. Separate the
  [accepted clearance cost](benchmark-signal-hardening-backlog.md#trb-benchmark-047---reuse-spatial-step-clearance)
  from crowd density and collision work. Retain the
  [registration follow-up](feature-work-overview.md#active-coordination)
  for the GridForge comparison after G6.
- Run [repository validation](../../AGENTS.md#testing-workflow) on Windows
  and Linux with pinned sources, both targets and profiles, raw coverage
  for both assemblies, JSON and standard MemoryPack replay, complexity and
  DocFX. Show the standalone encounter, integrated squad and clearance rules in
  [NavSteering](../site/guides/NavSteering.md#movement-groups) and
  [Navigator](../site/guides/Navigator.md). Update XML, adapter and
  serialization guidance and [migration](../MIGRATION.md#unreleased).
  Record the final interface decisions, local steering owner, spatial
  clearance finding and any changed replay order here.
