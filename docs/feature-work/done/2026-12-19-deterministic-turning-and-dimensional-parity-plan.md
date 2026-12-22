# Deterministic Turning and Dimensional Parity

**Complete.** See the [final review](#phase-8--verify-replay-cost-and-migration)
and the [upgrade checklist](../../MIGRATION.md#upgrade-a-turning-actor).
This follows [Dimensional Locomotion Parity](2026-12-16-dimensional-locomotion-parity-plan.md).

A turret can track a moving target without a motor or a map. A scout can
backpedal while watching an enemy. A tank can turn in place until its hull
points along the route. Give each host the same deterministic turning
component the Navigator uses. The host decides when facing limits travel.

## What the host controls

[Phase 5](#phase-5--compose-turning-with-planar-motion) put planar turning
inside the motor. [Phase 5B](../../site/guides/NavTurning.md#turn-with-planar-motion)
separates the modules. Both controllers now let hosts omit either one.

| Host choice | Who advances the turn | Where orientation comes from |
| --- | --- | --- |
| Turning alone | The host steps `NavTurning` or `NavTurning2D` once per fixed frame. | Host snapshots and the accepted result. |
| Motor alone | The host supplies orientation. Neither motor requires a turning module. | The accepted body pose and, in side-view, logical facing. |
| Direct composition | The host steps the same independent motor and turn used by the controller. | One resolved result goes to both. |
| Integrated controller | `Navigator` or `Navigator2D` advances each installed module once. | The controller commits host or Gravitas results. |

Keep pathfinding independent. Turning needs a world clock and actor
snapshots. It has no dependency on a guide, terrain, physics engine or
render clock. One actor owns each live module. Share immutable tuning.
Keep steering responsible for the desired travel direction, turning for
the proposed orientation and the motor for displacement. The host or
physics adapter resolves the proposal. Only commit publishes the result.

### Turn before moving

Prove this workflow through public APIs before adding movement policy.

1. Choose a desired facing and read alignment against the last **accepted**
   orientation. Allow a caller-supplied tolerance. The query must be pure,
   usable before the first turn and independent of the buffered target.
2. Keep requesting that facing. While outside tolerance, choose stationary
   voluntary travel. Within tolerance, supply the desired travel rate.
   A host can also slow down near a turn or reverse while facing forward.
3. Resolve and commit the whole frame. If the body first reaches tolerance
   on frame N, this policy permits travel on N+1. A rejected turn keeps
   the gate closed. A host that never asks about alignment moves as usual.

For guided travel, retain the heading before speed limiting can reduce
the proposed displacement to zero. In [Navigator2D](../../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs),
an explicit zero `Move` can replace guidance. Exercise null movement
with an explicit facing and `TrekRate.Stationary` first. Verify the
spatial request path too. If an internally chosen heading is unavailable
at the decision point, expose the smallest way to use that same heading
before travel is prepared. Never sample a guide twice to recover it.

Stationary input can still leave momentum, gravity, buoyancy, sliding,
platform carry or host displacement. Demonstrate a turn from rest and a
moving actor that must brake. Keep advancing the clock, scheduled work,
support, accepted motion and occupancy. Preserve route and action ownership.

For a concrete check, start facing Right at 16 Hz. Turn toward Forward at
π/2 radians per second. With a 5° tolerance, full acceptance brings the
actor into tolerance on step 16. Reject that step and the actor should
still be outside tolerance. Accept the retry on step 17 and allow the
first voluntary movement on step 18. Use fixed-point inputs throughout.

## Implementation sequence

| Phase | Deliverable |
| --- | --- |
| [1. Request lifetime](#phase-1--separate-active-and-buffered-requests) | A spatial turn keeps its own target and tuning through retargeting and replay. |
| [2. Accepted facing](#phase-2--commit-the-accepted-spatial-turn) | A blocked turn can retry, including through Gravitas. |
| [3. Planar turning](#phase-3--run-navturning2d-independently) | Run a top-down turret or a side-view flip without a Navigator. |
| [4. Turning modes](#phase-4--offer-the-same-turning-modes) | Choose immediate, interpolated or constant angular motion where physically meaningful. |
| [5. Composition](#phase-5--compose-turning-with-planar-motion) | Direct motors and Navigators produce the same facing from equivalent input. |
| [5B. Independent modules](#phase-5b--compose-independent-motors-and-turns) | Direct hosts and controllers can combine turning and motion without either module owning the other. |
| [5C. Optional installation](#phase-5c--choose-controller-modules) | Install only the required modules and prove the host contract for each combination. |
| [6. Collisions](#phase-6--respond-to-accepted-collision-motion) | Drive automatic turning from accepted motion in both adapters. |
| [7. Host workflows](#phase-7--prove-the-host-workflows) | Demonstrate independent aiming, guided travel and host-controlled alignment. |
| [8. Closeout](#phase-8--verify-replay-cost-and-migration) | Verify replay, performance and migration across all entry points. |

## Phase 1 — Separate active and buffered requests

[NavTurning](../../../src/Trailblazer/Navigation/Turning/NavTurning.cs) now
keeps a separate interpolation override for each request. On `5598884f`,
queuing an immediate left turn after a half-step right accelerated the
next rightward step to 90° instead of 67.5°. The direct control and
[paused replay](../../../tests/Trailblazer.Tests/Navigation/Turning/NavTurningSerialization.Tests.cs)
now agree through arrival. The successor starts on the next enabled step.

- Use [buffering](../../site/guides/NavTurning.md#buffered-and-active-state)
  for a sequence and retarget for tracking. Stop preserves a successor.
  Cancel drops both requests and deferred collision work. A zero direction
  leaves valid work intact. An aligned retarget retires obsolete intent.
- `TargetReached` means no active interpolation. Check `HasPendingTurn`
  separately. `IsAligned` uses the supplied headings, independent of the
  queue. Comparing canonical rotations gave 120° for perpendicular Right
  and Up. Using only a cosine lost a 1/100,000 sideways offset at zero
  tolerance. The cross and dot products retain both angle and quadrant.
- [Navigator](../../site/guides/Navigator.md#face-a-target-while-moving)
  tracks explicit facing. Ordinary travel suggests a goal only while
  enabled and idle with no successor. `FaceMovement = false` lets a
  host hold a heading while following a route. A restored zero facing
  follows the same rule as a zero supplied by the host.
- [Migration](../../MIGRATION.md#unreleased) covers the new turning record
  and trajectory changes. Phase 2 still owns the gap between interpolation
  finishing and physics accepting the result. Extract shared request
  state and validation when the second dimension consumes them.

### Phase 1 verification

- The live control and both transports reproduced the accelerated turn.
  Independent reviews also exposed the perpendicular and tiny angle cases
  and the restored zero-facing bypass. The regressions passed after fixes.
- With the develop CI source pins, Windows and Linux each passed 4,521 core
  and 210 adapter tests in Release, 4,326 and 190 in ReleaseLean. Both
  targets built and both assemblies passed all four raw 100% coverage
  gates. The new turning methods stay at or below complexity 10.
- The [turret example](../../site/guides/NavTurning.md#request-then-simulate)
  produced identical output in both profiles. DocFX with warnings as errors,
  Pages validation, repository links and formatting passed.

### Phase 1 frame costs

Compared `5598884f` with the final source on Windows x64, .NET 10 Release,
32 Hz, with the same CI pins. Each scenario used 64 paired batches of
4,096 actor-frames, alternating build order and reversing load order.
All warm samples allocated 0 B. Median paired time changes for **one /
64 actors** were −14.1% / −15.2% for immediate tracking, −16.5% / −15.8%
across the seam, −13.7% / −15.2% for blocked travel, −6.8% / −8.7% walking
and −10.1% / −15.7% swimming at a quarter turn. Disabled turning skipped
work. Idle and direct motor yaw controls varied with run or load order.

For alternating left/right facing at one eighth per step, the old controller
kept chasing a stale heading. Following the latest input cost 12.8% more
per 64-actor frame than that different trajectory (12.7% on repeat).
Calling `StopTurn()` before each old request reproduced the new trajectory.
Against that matched control, tracking took 7.4% / 8.9% less time
(6.2% / 8.5% less over 56 longer pairs). Retain both comparisons in
Phase 8. Recheck accepted rotation, active targets and allocations when
Phase 2 changes the commit boundary.

## Phase 2 — Commit the accepted spatial turn

On `13fa40d9`, blocking the last right turn left the body facing forward
while the controller reported arrival. With a queued left turn, the next
accepted frame turned left. The [Gravitas regression](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.AcceptedMotion.Tests.cs)
now observes forward, right, then left without reissuing the goal.

- [NavTurning](../../site/guides/NavTurning.md#when-a-host-can-block-a-turn)
  prepares a proposal from accepted snapshots. Full acceptance matches
  `TrySimulateTurn`. Clipping and deflection resume from the returned pose.
  Abort preserves active, buffered and deferred collision intent.
- [Navigator](../../site/guides/Navigator.md#resolve-a-spatial-turn) owns its
  module's frame. Adapters submit voluntary rotation multiplied by platform
  delta. Commit publishes rotation, forward, arrival and queue together.
  Travel can succeed while facing is held, or the reverse.
- [Gravitas](../../site/guides/Gravitas.md) uses the resolved body rotation.
  Failed submissions release the proposal. A failed lookup can retry.
  Once the pose is published an observer exception cannot reopen that frame.
  The host owns rollback of an abandoned physics submission.
- Proposals are transient. The [migration guide](../../MIGRATION.md#unreleased)
  covers controller read timing, ownership and adapter calls. The turn
  record remains at version 1.

### Phase 2 verification

- Independent review found two clock changes outside the motor's normal
  validation window. A steering reset could still submit a turn. A surface
  lookup reset could publish support on a rejected commit. Both regressions
  failed before the fixes and now pass in both profiles.
- The develop CI source pins built for both library targets on Windows and
  Linux. Each OS passed 4,531 core and 217 adapter tests in Release and
  4,335 core and 196 adapter tests in ReleaseLean. Both assemblies passed
  all four raw 100% line, branch and executable-method gates.
- The full-acceptance turret and the blocked-step example each produced
  identical output across profiles. DocFX with warnings as errors, rendered
  Pages checks, repository links and formatting passed. `dotnet format`
  reported workspace metadata warnings for project references and no edits.

### Phase 2 frame costs

Compared `13fa40d9` with the final core on Windows x64, .NET 10 Release,
32 Hz and the develop CI pins. Measured complete warmed frames in 64
paired batches of 4,096 actor-frames, alternating execution order and
reversing assembly load order. Every sample allocated **0 B**.

The first implementation added 3.5% to a 64-actor idle frame, 4.9% on
repeat. Idle turns now skip collision work, and foot coordinates only
need a Y offset. Full steps take the target directly. For the small
default threshold, a negative normalized dot product already rules out
alignment. Wider host tolerances still use the full angle.

| Workload | Median paired time change, 1 actor | 64 actors |
| --- | ---: | ---: |
| Disabled / idle | −3.6% / −3.5% | −3.9% / −2.5% |
| Immediate tracking / angle seam | −22.5% / −21.8% | −30.1% / −26.8% |
| One-eighth tracking / buffered turn | −9.8% / −6.8% | −11.6% / −6.9% |
| Blocked translation / travel and rotation both blocked | −3.5% / −22.2% | −1.9% / −32.0% |
| Three rejected turns before acceptance / buffered successor | −20.1% / −21.8% | −26.0% / −27.9% |
| Walking / quarter-turn swimming | −2.9% / −6.1% | −3.3% / −2.6% |

Position, rotation, forward, target and queue traces matched over 32 frames.
For rejected turns the baseline host had to reissue intent to match the
new retry behavior. The unmodified host reproduction above shows why.
The unchanged direct motor yaw control varied by −2.3% / −0.5%, so treat
small changes cautiously. These timings cover core controllers. The
adapter tests verify resolved poses and ordering separately.

## Phase 3 — Run NavTurning2D independently

[NavTurning2D](../../site/guides/NavTurning.md#aim-a-top-down-turret) runs
without a controller shell. Both dimensions share active and buffered
request ownership and the standalone clock guard. They expose request,
retarget, stop, cancel, alignment, prepare, commit, abort and direct steps.
Each keeps its own geometry and accepted orientation.

| Mode | Authoritative orientation | Native behavior |
| --- | --- | --- |
| Top-down | Accepted `NavigationPose2D.RotationRadians` | Rotate from Right toward Forward. Keep the existing shortest arc and half-turn tie in `[-π, π)`. |
| Side-view | Committed horizontal facing | Flip left or right immediately. Keep collider rotation zero. Vertical travel alone preserves facing. |
| Spatial | Accepted `FixedQuaternion` | Preserve ground projection and full flight, swimming and climb orientation where applicable. |

Use the host's accepted angle or horizontal direction on every step.
Top-down speed defaults to zero. A positive request override belongs to
its own target. Side-view accepts horizontal directions and flips without
waiting for translation. Existing motors retain their own frame ownership,
including grip facing. Composition belongs to Phase 5 and collision
responses to Phase 6. Timed sprite flips remain outside this plan.

An early implementation compared reconstructed directions exactly. After
aiming at (2, 1), requesting `TargetFacing` could queue the same turn again.
Sharing the spatial request threshold in radians resolved the regression.
The default check passed for all 960 nonzero integer directions in
[-15, 15]². Committing an active turn still uses exact accepted radians.
Phase 4 should preserve the distinction between filtering a new request,
finishing existing work and the host's independent alignment tolerance.

### Phase 3 verification

- The focused turning, planar motor and Navigator runs passed 642 Release
  and 583 ReleaseLean tests. Independent review checked the wrap, request
  filtering and rejected final steps. No new complexity exception was needed.
- Both targets built with the develop CI pins on Windows and Linux. Each
  OS passed 4,553 core and 217 adapter tests in Release and 4,353 core and
  196 adapter tests in ReleaseLean. Both assemblies passed all four raw
  100% line, branch and executable-method coverage gates.
- The four turning examples produced identical output across profiles.
  DocFX with warnings as errors, the assembled Pages checks, guide links
  and formatting passed. `dotnet format` reported sibling project metadata
  warnings and no edits.

### Phase 3 frame costs

Compared `c03fa08a` with Phase 3 on Windows x64, .NET 10 Release at
32 Hz using the develop CI pins. Ran two local probes from the repository root,
`./artifacts/turn3perf/measure.ps1 -tag run2 -order A4,B4,B6,A6` and
`./artifacts/turn3perf/planar.ps1 -tag run2 -cores 4,5,6,7`.
Each case used 64 warmed batches of 4,096
actor-frames, alternating execution and reversing assembly load order
for comparisons. All 64 workload and actor-count combinations allocated
**0 B**. Existing paths matched their 32-frame traces and final poses.

The first shared angle helper slowed 64-actor motor tracking by 6.1%.
Inlining recovered that loss. Skipping the remainder for angles already
in range reduced median paired frame time further. Idle, tracking and
seam crossings improved by 14.9%, 19.8% and 4.3%. A repeat with 56
batches of 8,192 actor-frames measured 14.6%, 19.4% and 5.4%. One
actor crossing the seam went from 7.1% slower to 3.0% faster on repeat.

Standalone planar medians below include the whole frame. Tracking
alternates Forward and back at π radians per second. Seam targets use
(-1, ±1/32). The rejection case holds the initial pose on each retry.

| Workload | 1 actor (ns) | 64 actors (ns) |
| --- | ---: | ---: |
| Idle / tracking | 666 / 701 | 1,788 / 3,262 |
| Seam / rejected rotation | 823 / 688 | 10,749 / 2,357 |
| Side-view flip / rejected flip | 654 / 674 | 2,363 / 2,093 |

Spatial buffered aiming for one Navigator measured +8.4%, +1.6% and
+6.8% under varying machine load. After the test suites finished, we
alternated Right and Left with `RequestTurnDirection` and a full-step
override. In 128 pairs of 16,384 actor-frames, the median changed by
+1.0% (66 slower pairs) for one actor and −0.9% for 64. The larger
slowdown did not reproduce. Recheck alongside idle, explicit facing
and one-eighth interpolation when Phase 4 changes how rates are applied.

## Phase 4 — Offer the same turning modes

[TurnSettings](../../site/guides/NavTurning.md#choose-how-to-turn) is an
immutable value shared by top-down and spatial callers. A replacement
applies at the next proposal unless the request owns an override. Spatial
overrides remain per-step fractions and top-down overrides remain radians
per second. Both require a positive value. See the
[migration steps](../../MIGRATION.md#choose-a-turning-mode) for the replaced
rate members and the version 2 turning records.

| Choice | Fixed-step rule |
| --- | --- |
| Immediate | Propose the target. Side-view supports only this mode. |
| Interpolated | Multiply the rate by the fixed timestep, cap at one, then take that fraction of the remaining shortest arc. Snap the final 0.0001° in the proposal. |
| Angular speed | Limit travel to radians per second times the fixed timestep. A final rounding step can remain. |

Request filtering and host alignment stay independent of completion.
Both gradual modes hold orientation at a zero rate. A clipped
final turn keeps its place ahead of the successor. The spatial default
remains interpolated at one eighth per second. For Phase 5, distinguish
standalone `NavTurning2D` and `NavigationMotorSettings2D.TopDown(speed)`
(zero angular speed) from the existing `NavMotor2D` constructor without
a profile (one radian per second).

### Phase 4 verification

- At `18a89070` a half turn from Backward toward Forward went through
  Right or Left depending on the quaternion sign. Both gradual modes now
  choose the same arc. A sign change alone also caused a false collision
  callback in Gravitas. The regression observed one call instead of zero.
- Zero interpolation could change the identity quaternion's W component to
  1.0000002477. See [Phase 8](#replay-and-acceptance) for the final snap at tiny rates.
  The quarter-turn test compares each orientation directly with a reference
  rotation at 16, 32 and 60 Hz. This avoids subtracting independently
  approximated large angles.
- The focused Release run passed 376 core and 16 adapter tests.
  ReleaseLean passed 299 and 14. Independent review checked replay,
  override lifetime, the half-turn tie and collision notification.
  Request priority is unchanged. No new complexity exception was needed.
- Both library targets built on Windows and Linux with the develop CI
  pins. Each OS passed 4,570 core and 219 adapter tests in Release and
  4,368 core and 198 adapter tests in ReleaseLean. Both assemblies reached
  100% raw line, branch and executable-method coverage in each lane.
  Windows ReleaseLean needed a fresh full run after the unrelated
  [Flow race missed one branch](../issue-tracker.md#trb-issue-169--flow-transition-race-can-miss-the-final-stale-check).
- The four guide examples matched across profiles. DocFX with warnings
  as errors, 530 rendered pages, guide links and formatting passed.
  `dotnet format` reported sibling metadata warnings and no edits.

### Phase 4 frame costs

Compared `18a89070` to Phase 4 with the develop CI pins on Windows x64,
.NET 10 Release, 32 Hz. Local probes under `artifacts/turn4perf` ran
`measure.ps1 -tag run2 -order A4,B4,B6,A6` and `modes.ps1 -tag run2`.
Each case used 64 warm batches of 4,096 actor-frames. Comparisons
alternated execution and assembly load order. All 64 existing workload
and actor-count combinations matched 32-frame traces and final poses.
Every measured case allocated **0 B** after warmup.

Standalone actors alternated quarter-turn targets each frame. The
medians below include the clock, retarget, proposal and full acceptance.
Spatial callers also derived the next forward vector. Settings change the
distance traveled, so these numbers describe the cost of each behavior.

| Setting | Top-down ns/frame, 1 / 64 actors | Spatial ns/frame, 1 / 64 actors |
| --- | ---: | ---: |
| Immediate | 688 / 2,837 | 1,087 / 24,145 |
| Interpolated at 4 per second | 703 / 3,531 | 2,768 / 109,297 |
| Angular speed π rad/s | 685 / 3,111 | 1,674 / 51,991 |

Early samples suggested slower planar tracking and spatial facing.
Inlining `NavTurning2D.BeginStep` and `NavTurning.Propose` helped more
than inlining their larger callers or the full interpolation routine.
With 64 actors, final planar tracking changed by +2.4% then −3.6%
in a 56-pair repeat with 8,192 actor-frames. Full-step buffered spatial
aiming changed by +3.3% then −0.6%. The one-eighth override measured
+6.2% then +4.1% elapsed time but only +0.4% in a 48-pair thread-cycle
check. Other work on the machine overlapped part of the repeats.

After the coverage recheck, `measure64.ps1 -tag isolated -count 16384
-loops 8 -order A2,B2,B4,A4,A6,B6,B3,A3 -filters tracking,aim,slew,s-queue,p-track,p-direct,m-track`
compared another 128 pairs. The one-eighth override measured +1.0%
(+3.6% and −2.3% by load order), full-step aim −0.5% and spatial tracking
−2.7%. Top-down tracking and direct steps measured +2.4% and +3.1%,
against +2.2% for the unchanged motor control. The small differences
remain inconclusive. Repeat these controls at fixed CPU frequency when
measuring planar composition in Phase 5.

## Phase 5 — Compose turning with planar motion

This is the baseline for 5B. It proved shared behavior but coupled the
planar motor's construction, frame and record to turning.

At `60fd733c`, `NavMotor2D` owned the planar turn.
`Navigator2D.Turning` and `FaceMovement` forwarded to it. The spatial motor
took host-supplied rotation. See [Phase 5B](#phase-5b--compose-independent-motors-and-turns)
for the current ownership and migration.

- Movement modules supply centers. Stage one turn after selecting the
  final movement, including when the guide discarded a volume candidate.
  A grip or authored action keeps priority without consuming a request.
  A manual heading or a certified guide leg supplies intent before speed
  limiting. Carry, gravity, sliding and braking alone supply none.
- Explicit facing replaces requests on commit. Otherwise finish the active
  turn and then the waiting one before starting a travel turn. Disabled
  turning and zero-rate travel preserve the queue. Top-down commits accepted
  radians. Side-view commits logical facing independently of translation.
- An abort, a failed submission or a failed read drops only the proposal.
  Direct motors check clock and world lifetime before accepting a new
  request after reset. Profile replacement preserves turning. A successful
  body change updates the radius. Motor schema 15 stages the one version 2
  `Turning` child and `FaceMovement` before publishing restored state.

### Phase 5 verification

Independent review exposed three [Gravitas cases](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.AcceptedMotion.Tests.cs).
Aiming at (2, 1) reached a different raw angle after conversion. A one-unit
final step could also encode the prior quaternion, so Gravitas retained the
previous scalar. Both blocked the next request. Check the exact submitted
representation only for a final proposal. Keep the body's actual angle.
At 16 Hz, interpolating at one per second toward (3, 7) or (−21, 10) could
stall earlier. Correct the encoding error once for tiny intermediate steps.
This adds no persistent state or extra physics pass.

The Windows ReleaseLean allocation guard exposed a separate first-use
cost on a spatial mantle. [TRB-Benchmark-031](../benchmark-signal-hardening-backlog.md#trb-benchmark-031---remove-first-use-allocation-on-a-blocked-mantle)
records the baseline reproduction and the exact vector comparison fix.

With the develop CI source pins, Windows and Linux each passed 4,581
core and 223 adapter tests in Release and 4,379 core and 202 adapter
tests in ReleaseLean. Both assemblies reached 100% reported line, branch
and executable-method coverage in all four runs. Five guide examples
matched across profiles. DocFX built without warnings and the assembled
site passed checks for 530 pages and 36 required files. Formatting passed
with sibling metadata warnings from `dotnet format`.

### Phase 5 frame costs

Compared `0cda03ee` with the same source pins on Windows x64, .NET 10
Release at 32 Hz. The local probe (`artifacts/turn5perf/final10.ps1`)
alternated execution and assembly load order for 48 pairs of 4,096
actor-frames per case. Each frame included the clock, preparation,
acceptance or rejection and late step.

A first version added work when aiming in place. A longer check with
64 motors and 128 pairs of 16,384 actor-frames confirmed +2.5% thread
cycles on rejection and +3.1% while aiming with Move disabled. The
motor now reads clock identity once per validation. Inlining aim selection
and using a single wrap for a bounded step also helped. Both endpoints
are canonical, so a clamped shortest-arc step can cross ±π only once.

All 74 cases with one or 64 actors matched the baseline over 128 pose
snapshots apiece and allocated **0 B** in every warmed batch. Times are
median nanoseconds for a complete frame of 64 actors. The last column
uses the median change in thread cycles within each pair.

| Workload | Before | Phase 5 | Paired cycles |
| --- | ---: | ---: | ---: |
| Direct motor, walking | 13,798 | 12,795 | −5.7% |
| Direct motor, tracking across ±π | 16,225 | 14,796 | −8.6% |
| Direct motor, rejected turn | 9,664 | 9,783 | +0.8% |
| Direct motor, aiming with Move disabled | 10,507 | 10,570 | +0.7% |
| Direct motor, side-view flip | 11,658 | 11,286 | −2.8% |
| Navigator2D, tracking | 72,564 | 73,489 | +0.8% |
| Navigator2D, rejected turn | 71,272 | 72,800 | +2.4% |
| Spatial Navigator, rotated swimming | 86,059 | 84,725 | −0.9% |

Standalone top-down turns used 5.3–6.7% fewer cycles across the three
modes. In a 128-pair repeat (`measure.ps1 -tag run10b -count 16384
-loops 8` with `MANY=yes`), walking and seam crossing used 6.9% and
7.1% fewer motor cycles. Rejection and aiming with Move disabled changed
by +0.4% and +0.2%. The corresponding Navigator2D cases measured +2.1%
and +2.5%, then −0.2% and +0.6% when running just the controller cases
in reversed load order (`run10c`). Single-actor figures were −1.5% and
−0.1%. The controller differences remain inconclusive. Repeat with
separate processes and fixed CPU frequency when measuring the additional
collision response in Phase 6.

## Phase 5B — Compose independent motors and turns

A host can now run either motor alone, supply its own facing, or add a
standalone turn without a map. Each Navigator owns the turn, queue, radius
and `FaceMovement` policy beside its motor. Commands and settings stay
public. The controller alone steps and restores installed modules.

### How to compose the frame

- Start movement from the accepted basis, including swim and flight.
  Pass explicit aim and voluntary travel before speed limiting to
  [`PrepareTurn`](../../site/guides/NavTurning.md#turn-with-planar-motion).
  The turn stages explicit aim ahead of active, buffered and idle travel
  requests. Public `RetargetTurnDirection` replaces requests immediately
  and cannot roll back a failed submission.
- For planar travel read `PreparedTravelHeading`. Braking, carry, gravity
  and slide alone supply no heading. A grip or mantle supplies its own
  `PreparedGripFacing`. Leave requests alone on these and authored actions.
  Otherwise a side-view actor can flip while blocked, with an upright
  collider. Commit the accepted sign or keep the last one.
- Combine spatial rotation as `voluntary * queuedDelta` and resolve once.
  [The rider test](../../../tests/Trailblazer.Tests/Navigation/Turning/SpatialTurnComposition.Tests.cs)
  checks noncommuting turns at a moving off-center anchor. A deck can land
  a rider on a world goal or rotate an accepted turn away from it.
  [Top-down carriers](../2026-12-20-top-down-platforms-plan.md) can reuse
  that boundary independently of steering.
- Check the result before committing either peer. Publish the turn before
  standalone motor notifications. A clipped pose is a commit. Discard
  both proposals on failure. The
  [controller tests](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Turning.cs)
  cover failed submission, bad reads, abort, rejection and retry.
- [Rebuild and recreate planar saves](../../MIGRATION.md#compose-planar-turning-with-movement).
  Motor 16 owns only movement. Navigator2D 6 restores the motor, turn 2
  and `FaceMovement` together after validation. Independent hosts save
  both peers at the same boundary. A default top-down turn holds its
  angle. Choose one radian per second for the old profile-free behavior.

### Phase 5B verification

Two defects reproduced against `60fd733c` with the develop source pins.
A zero-rate spatial frame aim replaced active and buffered requests.
The shared settings check now holds aim without consuming them. A raw
`GridWorld.Reset()` between prepare and commit left spatial traversal
and standalone turns valid. Both motors and turns now check frame, clock
lifetime and world reset. Independent review also caught a reentrant
side-view commit that could write the sign before the busy guard.

Windows and Linux (WSL) each passed 4,591 core and 223 Gravitas tests in
Release and 4,389 core and 202 Gravitas tests in ReleaseLean. Both targets
built. All four raw gates reported 100% line, branch and executable-method
coverage in both assemblies. Six guide examples and fragments agreed across
profiles, using host stubs for the direct motor. DocFX passed with warnings
as errors. The assembled site check passed for 530 pages and 36 required
files. Reviewed the guides at 390 and 1,280 pixels. C# formatting, Prettier
and [complexity review](../../complexity-exceptions.md) passed.

### Phase 5B frame costs

On Windows x64, .NET 10 Release, compare `60fd733c` with the same pinned
siblings at 32 Hz. Alternate the build and load order for one and 64
actors. Include context simulation, preparation, resolution, commitment
and late simulation. The local probe (`artifacts/turn5bperf/final3.csv`)
matched 128 snapshots in each of 74 cases. All 296 warmed allocation
batches reported **0 B**.

Initially direct composition added 3–8% in several 64-actor cases.
The generated code repeatedly called small sign, proposal and clock
helpers. Inlining those helpers kept both modules' independent validity
checks. Here are median nanoseconds per full 64-actor frame and median
paired thread-cycle changes across 48 pairs of 4,096 actor-frames.

| Workload | Before | Phase 5B | Paired cycles |
| --- | ---: | ---: | ---: |
| Motor alone, walking | 12,746 | 11,434 | −10.3% |
| Motor alone, side-view walking | 15,861 | 14,040 | −9.7% |
| Direct composition, walking | 13,650 | 13,437 | −2.8% |
| Direct composition, crossing ±π | 15,884 | 15,475 | −2.9% |
| Direct composition, rejected turn | 10,444 | 9,873 | −5.1% |
| Direct composition, aiming with Move disabled | 11,375 | 11,055 | −2.6% |
| Direct composition, side-view flip | 12,547 | 12,163 | −3.7% |
| Navigator2D, side-view flip | 86,448 | 85,143 | +1.3% |
| Spatial Navigator, rotated swim | 91,702 | 95,750 | +0.5% |

A separate-process repeat (80 pairs of 8,192 actor-frames) put the
Navigator flip at −0.7% and rotated swim at −1.8%. Concurrent work
affected some runs. Treat small changes that reverse across repeats as
inconclusive.

**Accepted tradeoff.** On a quiet machine, a batch of one side-view
actor cost +3.8% for flips and +3.9% for blocked motion with motor-first
commit. Repeating with the documented turn-first order and local accepted
results gave the following figures. This comparison includes the host
loop and both modules. It does not isolate any one check.

| Direct side-view composition | Before | Phase 5B | Paired cycles |
| --- | ---: | ---: | ---: |
| One actor, flip | 880 ns | 885 ns | +2.1% |
| One actor, blocked | 912 ns | 925 ns | +1.7% |
| 64 actors, flip | 12,638 ns | 12,373 ns | −0.6% |
| 64 actors, blocked | 15,636 ns | 15,638 ns | +0.3% |

Keep independent preparation and stale-frame checks in both modules.
The small single-actor cost was accepted in review. Recheck if either
guard or the side-view composition changes. The quiet comparison used
the local `artifacts/turn5bperf/processes.ps1` probe (`3quiet` and
`3guide`), 96 pairs of 4,096 actor-frames across four cores in both
process orders. Alternate the horizontal aim each frame at rest for
flips. For blocked travel alternate horizontal movement and accept the
prior pose on flat support. Both use a 32 Hz clock with zero gravity.

## Phase 5C — Choose controller modules

A vehicle can follow a route while host physics supplies propulsion. A
player can use the motor with host aim. Both need the same frame and
accepted-pose guarantees as a fully equipped NPC.

### Establish the controller boundary first

- Trace spatial `_motionConsumed`, `Motor.TraversalInProgress` and
  `Steering.ShouldMove`, planar pose and pending motion on `_motor`, and
  [Gravitas 3D readiness](../../../src/Trailblazer.Gravitas/GravitasNavigator3D.cs).
  None can establish whether an arbitrary controller has a prepared frame.
  Give the controller its own frame and lifetime checks, accepted state,
  busy guard, commit and abort. Keep standalone guards local. Preserve
  any host-only commits supported today and distinguish them from retries.
- Use one installation choice at initialization in both dimensions. Start
  with a shared flags proposal (`Steering`, `Motor`, `Turning`, default
  `All`). Prove it against the table before fixing names or signatures.
  The proposed contract rejects unknown bits and an empty set before
  registration. Keep the set fixed until teardown or reinitialization.
  A missing module has no instance, hooks, work or child record. Pausing
  an installed module preserves its state. Expose absence clearly and
  reject unsupported commands before mutating another module.
- First test the default controller, then manual travel with steering
  omitted. Repeat the [standalone steering journey](2026-12-20-standalone-navsteering2d-plan.md)
  through a motorless Navigator. Check profile replacement, cancellation and
  checkpoint recovery with only steering installed. Reuse the existing session.

### Installation matrix to prove

| Installed | Host exercise and observable outcome |
| --- | --- |
| Motor | Manual movement with host aim. No guide requests or automatic turns. |
| Turning | Aim on a host-positioned body. External motion still updates occupancy. |
| Steering | Read a certified leg or action, submit host travel and report the resolved pose. A blocked step cannot advance. |
| Motor + Turning | Backpedal and aim without a guide. Manual input never touches absent steering. |
| Steering + Motor | Follow a route while host aim and passive rotation remain authoritative. |
| Steering + Turning | Aim along a route while host propulsion brakes or deflects. Advance only on accepted evidence. |
| All | Replay existing manual, scheduled and guided traces with default setup. |

A controller still owns its world binding and occupancy. For map-free
use, run the peers directly. With no motor, specify where velocity,
support, movement limits, medium and landing evidence come from. Give
the host one opportunity to supply movement before resolution. Replace
the assumption in `UsesThreeDimensionalFacing` that an absent motor
permits pitch. Prove horizontal aim for a grounded vehicle and full aim
for an airborne one using explicit host evidence. With no steering,
reject guided requests without acquiring tickets. With no turning,
retain external orientation and skip collision-turn work.

### Phase 5C exit checks

- Exercise each row in top-down, side-view and spatial through public
  callers. Include duplicate or stale frames, failed submission and read,
  callbacks throwing after commit, cancellation, reset, replacement,
  disposal and reuse. Prove exactly one occupancy handoff and no stale
  subscriptions, tickets or pooled state.
- Check both adapters for motor-dependent support, slide, jump and flight
  evidence. Implement supported combinations through the shared-world
  barrier. Demonstrate a host-propelled vehicle through a motorless
  controller after the direct steering proof. If an adapter lacks the
  required evidence, reject that setup before registration and explain
  the constraint. Include mixed actors.
- Validate installed kinds against the restore shell and stage only
  installed records. Replace `_isInitialized = Motor != null` on spatial
  restore with a check of the configured shell. Preserve
  [spatial partial-load semantics](../../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.Serialization.cs).
  An omitted child in a supported partial payload does not uninstall it.
  Reject malformed required records atomically. Test omitted, paused and
  active instances separately. Compare startup allocations and warmed
  frame costs per row against full composition and direct calls.
- Run the [phase gates](#phase-8--verify-replay-cost-and-migration).
  Publish the supported matrix, defaults, replacement calls and measured
  differences. Flag lost integration choices before starting Phase 6.

### Phase 5C handoff

Both Navigators and both Gravitas adapters support all seven rows above.
Use [`NavigatorModules`](../../site/guides/Navigator.md#choose-controller-modules).
Full controllers remain the default. [Checkpoint rules](../../site/guides/Serialization.md#match-the-controller-installation)
and [rebuild steps](../../MIGRATION.md#choose-which-controller-modules-to-install)
cover the new selection and existing full saves.

- The controller owns readiness. The installed planar motor observes the same
  submission slot, and a motorless actor stores it beside host motion.
  Spatial actors validate a prepared traversal or the host frame stamp.
  Direct peers retain their own guards. Both dimensions share lifetime
  checks and the synchronous profile publication guard.
- A planar route suggests a bounded displacement. Spatial steering supplies a
  direction and an optional foot-space approach target. The host owns speed,
  clearance and physical evidence. Accepted motion drives progress. A braked
  target can succeed while the steering leg is still clipped.
- Without Turning, host orientation wins. Side-view commits can supply a
  horizontal facing as on the standalone motor. Prepared grips keep priority.
  Without Motor, spatial aim follows the reported medium. A motorless spatial
  action requires explicit exit permission as well as landing evidence.
- The adapters now verify [one collision pass](../../site/guides/Gravitas.md#one-fixed-frame)
  after submission and recheck after contact callbacks. The old spatial path
  could publish before resolution. Support within probe range can be a floor
  the actor is leaving. The adapters retain tangential and touching support.
- Existing recovery differs. A planar preparation spends the step. A spatial
  actor can prepare again after finishing or aborting the previous proposal.
  The spatial adapter can retry an early commit after resolution in that same
  step. Planar commit consumes the request on read, including a failed read.
- Both profile publishers reject calls outside the physical commit and
  duplicate publication. [TRB-Issue-171](../issue-tracker.md#trb-issue-171--align-posture-requests-from-physical-exit-callbacks)
  tracks the existing difference in *new* requests during contact callbacks.

### Phase 5C verification

Windows and Linux (WSL) built `netstandard2.1` and `net10.0` from matching
sources with `UseLocalLsfStack=true` and the CI sibling pins. On each OS,
Release passed 4,728 core and 246 adapter tests. ReleaseLean passed 4,511
and 225 respectively. All four raw gates reached 100% line, branch and
executable-method coverage in both assemblies. Tests exercise absent, unrelated
and subscribed steering listeners independently.

The three new guide fragments compiled against both profiles with host inputs
supplied. DocFX passed with warnings as errors. The assembled Pages check
verified 544 rendered pages and 36 required files. C# formatting, Prettier,
local Markdown links and the [complexity review](../../complexity-exceptions.md)
passed. This checks the coordinated sources only.

### Phase 5C frame costs

Windows x64, .NET 10 Release at 32 Hz with the pinned siblings. Compare
`d7d425fa` to the selected modules with a thread pinned per process, tiering
and concurrent GC off. Run opposite process and build orders (ABBA and BAAB).
Preflight matched 599,040 actor observations across 18,432 complete candidate
frames. All warmed samples allocated **0 B**. Ordinary walking, a quarter-turn
swim, paused and tracking turns, angle wrap, blocked motion and retries were
also checked. The final notification-guard edit runs only during body replacement,
outside these probes.

**Read each pair as controller / direct host.** S is steering, M motor, T
turning. Setup is bytes for one actor excluding world, arrays, identity,
acquisition and subscriptions. The direct host already exists. Its timings exclude
controller occupancy. Full setup fell from 3,016 to 2,984 B top-down, 3,136 to
3,104 B side-view and 6,184 to 6,056 B spatial. Planar peers share one
binding and submission slot. Spatial default profiles skip a temporary
builder. First access to spatial steering events costs 64 B.

Times are median elapsed **ns per actor per complete frame** for one or 64
actors. Include both context steps, input, preparation, resolution and commit.
Blocked uses immediate A* acquired before timing, or manual intent without
steering. After warmup, take six samples per launch and implementation,
1,024 actor steps per sample. For active top-down and spatial guides use 42
single-actor or eight 64-actor frames. These short timings describe the
workloads. They cannot establish a throughput ranking.

| Mode | Modules | Setup B | Blocked 1 | Blocked 64 | Idle 1 | Idle 64 |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Top | S | 2080/1504 | 80954/167033 | 83435/152037 | 2038/1794 | 1316/1169 |
| Top | M | 2152/1080 | 2381/1094 | 1191/190 | 2010/899 | 1110/186 |
| Top | SM | 2840/2584 | 74662/186679 | 73339/214396 | 2121/2029 | 1224/1198 |
| Top | T | 1536/144 | 2122/797 | 1082/60 | 1997/738 | 1149/54 |
| Top | ST | 2224/1648 | 77296/151346 | 77976/199351 | 2515/1897 | 1165/1005 |
| Top | MT | 2296/1224 | 2116/967 | 1246/198 | 2112/923 | 1155/203 |
| Top | SMT | 2984/2728 | 85356/182892 | 100440/160119 | 2145/2159 | 1228/1225 |
| Side | S | 2080/1504 | 3034/2686 | 3116/2195 | 3400/2029 | 1432/1391 |
| Side | M | 2272/1200 | 2765/955 | 1621/274 | 2705/1090 | 1914/236 |
| Side | SM | 2960/2704 | 3172/3223 | 2262/2187 | 2460/2696 | 1600/1515 |
| Side | T | 1536/144 | 2072/800 | 1713/88 | 3074/800 | 1302/154 |
| Side | ST | 2224/1648 | 2973/2780 | 2116/1980 | 2310/2350 | 1470/1287 |
| Side | MT | 2416/1344 | 3039/1061 | 1518/263 | 3347/1136 | 1515/265 |
| Side | SMT | 3104/2848 | 3532/3029 | 2216/2117 | 3185/4180 | 2157/2048 |
| Spatial | S | 3000/1288 | 2440/1815 | 1681/1111 | 1274/951 | 530/70 |
| Spatial | M | 4520/2864 | 1822/1085 | 958/369 | 1631/979 | 783/249 |
| Spatial | SM | 5808/4152 | 3101/2667 | 2629/1666 | 1718/1039 | 1031/312 |
| Spatial | T | 1960/248 | 2422/1703 | 2281/898 | 1348/913 | 591/56 |
| Spatial | ST | 3248/1536 | 3581/3057 | 3036/3230 | 1288/886 | 576/105 |
| Spatial | MT | 4768/3112 | 3289/2300 | 3518/1315 | 1658/1012 | 814/294 |
| Spatial | SMT | 6056/4400 | 4510/3427 | 3308/2894 | 1786/1135 | 839/357 |

Elapsed timings varied with launch order. Identical binaries shifted up to
11.5% in single-actor planar cycle comparisons. Larger focused runs reversed
several apparent changes. [TRB-Benchmark-032](../benchmark-signal-hardening-backlog.md#trb-benchmark-032---isolate-a-paused-spatial-turn-on-one-actor)
tracks a possible small single-actor cost for a paused spatial turn. No
speedup or throughput-equivalence claim.

## Phase 6 — Respond to accepted collision motion

Report the accepted displacement to either standalone turn or Navigator.
Both controllers can also use their last committed movement. The host
retains control of aim through a veto, explicit facing or cancellation.
[The guide](../../site/guides/NavTurning.md#collision-driven-turning) shows the
two-step response and [migration](../../MIGRATION.md#report-the-movement-accepted-during-a-collision)
covers the spatial snapshot API.

- Both dimensions now share admission, callback protection and commitment of
  a staged turn. Orientation and carrier attribution stay with their native
  owners. A veto or pause retains the latest reported displacement. Aborting
  never promotes a collision goal. A motorless planar host that supplied
  carry reports the independent push explicitly.
- Three red tests on `fd434ad8` exposed two spatial defects. Carry alone
  started a turn, and carry queued for the next frame could hide a real
  impact. The controller now excludes accepted external movement from the
  reported frame. At 64 Hz a radius-one actor also admitted a step one raw
  bit short of 1/128 unit. Both turns now compare squared lengths without
  rounding them to Fixed64.
- Each Gravitas batch clips two actors against a wall, blocks one proposed
  turn and partially accepts the other. Both retry from their resolved
  orientation. Separate controls cover yaw conversion, quaternion sign,
  vertical-only landing while strafing and a clipped rider versus a walker.

### Phase 6 frame costs

Windows x64 .NET 10 Release at 32 Hz against `fd434ad8`, with the CI sibling
pins, tiering and concurrent GC off. Use one pinned thread per process and
reverse build and workload order across two launches (ABBA and BAAB).
Warm complete frames, then take four samples of 4,096 actor steps per
version per launch. Match 673,920 actor observations including the focused
runs below and check 66,560 new planar observations. All 10,092,544 timed
actor steps across both builds allocated **0 B** after warmup. One turn
adds 32 B at setup. Full controllers including their turn add 48 B planar
and 56 B spatial for accepted history, callback and retry state.

These are median elapsed **ns per actor per complete frame** for the new
build. Push a motorless actor by ¼ unit on X every fourth frame, alternating
direction. Use immediate turning and run both context steps, preparation,
resolution and commitment. Quiet skips the report. Veto returns false.

| Mode | Actors | Quiet | Report | Veto |
| --- | ---: | ---: | ---: | ---: |
| Top-down | 1 | 2005 | 1957 | 2029 |
| Top-down | 64 | 1149 | 1128 | 1153 |
| Side-view | 1 | 1988 | 1971 | 1963 |
| Side-view | 64 | 1160 | 1174 | 1169 |
| Spatial | 1 | 886 | 1153 | 956 |
| Spatial | 64 | 235 | 473 | 288 |

Controls included paused, idle, tracking, seam, blocked, walking and
quarter-turn swimming. The latter measured 1,495 to 1,483 ns with one
actor and 759 to 752 ns at 64. Four further launches with six samples of
16,384 actor steps each reversed several apparent differences. For example,
one top-down actor retrying a rejected turn used 4.1% and 4.7% more cycles
in the first comparison, then +4.0%, +3.7%, −8.8% and −0.1%. Direct planar
seam turns at 64 ranged from −2.4% to +2.4%. No throughput conclusion.

Another four launches at 16,384 steps reproduced the spatial veto cost at
64 actors. Top-down walking changed from 1,516 to 1,518 ns and tracking
from 1,242 to 1,238 ns. Their cycle differences changed sign across runs.
All 9,437,184 timed steps allocated 0 B. The host supplied motion results
in all timings, so these figures exclude the Gravitas physics step.

[TRB-Benchmark-033](../benchmark-signal-hardening-backlog.md#trb-benchmark-033---isolate-repeated-spatial-collision-vetoes)
records the longer veto comparison. A separate counter showed why a host
may see more calls. At 64 actors over 256 frames the old veto ran 4,096
times. The new one ran 16,320 times, once per actor after the first push
on every eligible frame. The host can now release a veto while stationary.

### Phase 6 verification

Windows and Linux (WSL) built both targets with the pinned CI siblings
and `UseLocalLsfStack=true`. On each OS, Release passed 4,756 core and
255 adapter tests. ReleaseLean passed 4,537 and 234. The raw gate reported
100% lines, branches and executable methods for both assemblies in every
run. The guide example printed `Buffered` and `Facing forward` in both
profiles. Formatting and DocFX with warnings as errors passed. The assembled
Pages check verified 545 rendered pages and 36 required files.

## Phase 7 — Prove the host workflows

The [host chooses when to drive](../../site/guides/NavTurning.md#turn-before-moving).
The same [rate selector](../../site/guides/Navigator.md#choose-speed-on-a-guided-leg)
works with steering and a motor on either controller. Turning stays optional.
Motorless controllers already have `HostDisplacement`. Direct hosts choose
their own rate before stepping the motor. Steering still samples once.

- [Direct scouts, turrets and a rider](../../../tests/Trailblazer.Tests/Navigation/Turning/TurnHostWorkflow.Tests.cs)
  prove the [16 Hz sequence](#turn-before-moving). Both scouts retry on 17,
  move on 18 and recover on 36 after a deflection on 19. At ½ unit/s with
  4 units/s² acceleration, releasing the stick at Fast adds 1/64 unit of
  braking travel in both dimensions. Stationary caps planar Move immediately.
  Spatial walking still brakes over that step. Keep those speed contracts
  explicit when a host chooses its stopping distance.
- [Top-down](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.TurnBeforeMoving.cs)
  and [spatial](../../../tests/Trailblazer.Tests/Navigation/Navigator/Navigator.TurnBeforeMoving.Tests.cs)
  actors wait for scheduled A* and Flow, aim independently and take a corner
  with and without a motor. An explicit zero Move can cancel planar guidance.
  Leave Move null to keep the trek. Spatial steering can scale a heading
  during braking. The example uses zero waypoint tolerance and enough
  braking power to hold the exact corner. A push still changes occupancy.
  Turning in place preserves the held action until explicit completion.
- [Side-view and volume routes](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.TurnBeforeMoving.cs)
  preserve the leg through a flip, vertical descent, swim or flight.
  Planar selection runs before the sweep since the rate determines the
  distance to check. The sweep still owns clearance.
- The selector belongs to the host. Loading preserves the shell binding.
  Selecting Stationary for a step leaves the original spatial trek rate
  intact for replay. Cancelling inside a spatial selector originally passed
  a stale direction to the motor. A regression test now verifies rejection
  before traversal. A separate red test caught a negative spatial tolerance
  silently denying alignment. [Both angular queries reject it](../../MIGRATION.md#choose-speed-from-the-current-guided-heading)
  for nonzero directions.
- Four disposable Windows adapter checks per profile held a top-down and
  spatial actor through a rejected turn with each algorithm. The next solve
  accepted rotation and the following frame drove the body forward.

### Phase 7 frame costs

Windows x64 .NET 10 Release against `fb4dc169` with the same CI sibling
pins. Use the Phase 6 timing setup with one and 64 actors at 32 Hz. For
guided frames use a separate horizontal A* lane per actor. Face Right and
accept Fast travel at 1/4096 unit/s to keep each actor on the same leg.
Include both context steps and all prepares and commits. Supply support
directly. Compare unchanged inputs, a pass-through and an alignment check
(5° or matching horizontal sign). Check poses and motion before timing.

Two launches reversed order on cores 6 and 7, with four samples of 4,096
actor steps per build per launch (512 top-down). Median elapsed ns per
actor at 64, comparing each variant with its own original-build control.

| Guided movement | No selector | With alignment |
| --- | ---: | ---: |
| Top-down | 67,163 → 65,815 | 67,187 → 67,998 |
| Side-view | 2,335 → 2,327 | 2,280 → 2,320 |
| Spatial | 3,361 → 3,358 | 3,406 → 3,616 |

Repeat spatial and side-view controls and selected unguided steps across
four launches with six samples of 8,192 steps. At 64 the default spatial
route moved from 3,444 to 3,420 ns. The optional angular check added about
11 µs per batch. [TRB-Benchmark-034](../benchmark-signal-hardening-backlog.md#trb-benchmark-034---isolate-spatial-alignment-cost)
tracks that work. Single-actor spatial walking went from 1,459 to 1,522 ns.
At 32,768 steps, paired cycles ranged from −1.6% to +3.3% for walking,
−1.5% to +3.2% for planar seam turns and −1.4% to +3.5% for flips.
Even identical binaries varied by up to 7.3% across those controls.
No consistent default-path change established.

Across the three comparisons, 692,096 actor observations matched and
15,368,192 timed actor steps allocated 0 B after warmup. Setup added 8 B
per controller and another 64 B when binding an instance method once.
Exclude earlier exploratory runs that overlapped Gravitas benchmarks.

### Phase 7 verification

Windows and Linux (WSL) built both targets with `UseLocalLsfStack=true`
and the CI sibling pins. On each OS, Release passed 4,779 core and 255
adapter tests. ReleaseLean passed 4,559 and 234. The raw gate passed at
100% lines, branches and executable methods in all four runs. No new
complexity exception was needed. Formatting, DocFX with warnings as errors
and the Pages check passed (546 pages, 36 required files). The three setup
fragments compiled in both profiles and the turret printed `Ready on step 18`.

## Phase 8 — Verify replay, cost and migration

Reviewed `5598884f` through `c641f45d` and the final changes. Steering,
motor and turning remain independent. Both controllers install the same
seven [module combinations](../../site/guides/Navigator.md#choose-controller-modules).
Share immutable settings. Save each installed peer once through its owner.
Direct hosts save the separate peers and the accepted pose at the same
frame boundary. See [upgrade a turning actor](../../MIGRATION.md#upgrade-a-turning-actor)
before rebuilding a host.

### Replay and acceptance

Independent review and counterexamples on `c641f45d` exposed these cases.

- [Final interpolation](../../../tests/Trailblazer.Tests/Navigation/Turning/TurnMode.Tests.cs)
  could stall after a resolver left one raw bit. At 16 Hz a half step
  stranded the planar successor. A one-bit fraction stranded either
  dimension. A positive fraction now proposes the final snap within
  0.0001°. A zero fraction holds. Only acceptance retires the goal.
- [Parented spatial bodies](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.AcceptedMotion.Tests.cs)
  could accept the full encoded rotation and never finish. A rotated
  parent can round a goal away or round an intermediate pose onto it.
  Check both outcomes. Retain the exact body rotation. A carrier or host
  correction of 32 raw quaternion units still held the successor.
- Standalone spatial and top-down hosts can pass the same evidence to
  [CommitTurn](../../site/guides/NavTurning.md#when-the-host-rounds-rotations).
  The turn knows which step would finish a request. This includes holding
  an already aligned aim. Both the direct and integrated top-down paths
  used to retry a hold that changed by one raw unit during conversion.
- A derived spatial host could assign another actor's turn and change its
  queue. Steering and turning now have the same installation boundary as
  the motor. An external host failed to compile both assignments after the
  change and retained independent queues when copying settings. The spatial
  shortcut now keeps a nonidentity pose on idle frames like the planar one.
- Saving a prepared spatial controller without Turning succeeded in both
  transports. The controller now guards the frame independently. A direct
  spatial motor and its handler also reject saves during traversal.
  Rejected saves leave the frame usable. Validated loads keep the existing
  [recovery rules](../../site/guides/Serialization.md#match-the-controller-installation).

[Spatial](../../../tests/Trailblazer.Tests/Navigation/Navigator/Navigator.TurnReplay.Tests.cs)
and [side-view](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.TurnReplay.cs)
motorless runs restored before a collision report and again after a veto.
Both matched uninterrupted poses and queue order. The spatial run also
excluded deck travel from the collision heading.
The restored shell's callback ran once. Gravitas replay covered a blocked
[top-down turn](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.AcceptedMotion.Tests.cs)
and a vetoed [spatial wall clip](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.CollisionTurning.Tests.cs).
JSON ran in both profiles and MemoryPack in Release. No record version changed
in this phase.

### Phase 8 frame costs

Compared Windows .NET 10 Release builds with the same pinned dependencies
(`dotnet build Trailblazer.slnx -c Release -p:UseLocalLsfStack=true`).
A temporary host ran whole 32 Hz fixed frames for one and 64 actors.
Each process checked 128 frames before timing. Each process pinned one thread.
Four launches used ABBA and BAAB sample orders and reversed the scene
order halfway through.
Tiered compilation and concurrent GC were off. Each version ran six samples
of 8,192 actor steps per core case per launch. Physics used four
samples of 2,048 with one shared resolve per frame.

The 25 cases against `c641f45d` matched 208,000 actor observations per run.
Nine spatial controls against `5598884f` matched another 74,880. For the
parented bodies, compare poses and separately require completion on the
fixed build. All 25,427,968 timed actor steps across both sides allocated
**0 B** after warmup. Setup for 64 idle spatial actors was unchanged from
Phase 7. Against the start of the series, that fixture allocated 80 B more
per actor at creation and the direct motor control allocated 64 B less.

Median elapsed **ns per actor per frame**. Each pair is baseline / final.
Cycle deltas use the median of four paired thread-cycle comparisons on
the 64-actor batch. Another benchmark shared the machine. Times are
descriptive. Recheck small differences on a quiet machine before changing
a hot path.

| Against | Fixed-frame workload | One | 64 | 64 cycles |
| --- | --- | ---: | ---: | ---: |
| Phase 7 | Spatial tracking at 4/s | 3660 / 3549 | 2542 / 2514 | +0.4% |
| Phase 7 | Reject three spatial steps, accept one | 2545 / 2539 | 1522 / 1456 | −0.6% |
| Phase 7 | Top-down tracking at 4/s | 2716 / 2689 | 1762 / 1755 | −0.7% |
| Phase 7 | Top-down across ±π | 2827 / 2860 | 1795 / 1872 | −0.3% |
| Phase 7 | Reject every top-down step | 2888 / 2664 | 1660 / 1637 | −1.0% |
| Phase 7 | Direct side-view flip | 1083 / 1051 | 202 / 210 | +0.8% |
| Phase 7 | Direct side-view blocked | 1146 / 1207 | 255 / 283 | +2.1% |
| Phase 7 | Gravitas spatial turn | 18003 / 16540 | 13645 / 13996 | +0.5% |
| Phase 7 | Same body under a 45° parent | 30157 / 27710 | 23426 / 22056 | −1.7% |
| Start | Spatial idle | 1299 / 1303 | 517 / 567 | +5.9% |
| Start | Disabled, alternating aim | 2004 / 1376 | 1140 / 640 | −44.2% |
| Start | Track alternating Left and Right | 2487 / 1847 | 1686 / 1012 | −39.0% |
| Start | Same inputs at ⅛ per step, matched | 3640 / 3255 | 2849 / 2215 | −19.8% |
| Start | Alternate either side of Back | 3348 / 2335 | 2462 / 1409 | −39.0% |
| Start | Block rightward travel | 2696 / 2349 | 1733 / 1439 | −16.6% |
| Start | Walk forward | 1774 / 1740 | 998 / 973 | −7.1% |
| Start | [Quarter-turn swim](benchmark-signal-evidence.md#trb-benchmark-024---check-swim-cost-at-a-quarter-turn) | 2802 / 2494 | 1918 / 1673 | −13.9% |

- The [Phase 1 comparison](#phase-1-frame-costs) against a stale heading
  cost 12.8% more time at 64 actors. For the same path, call `StopTurn()`
  before each old input. This control matched rotation and completion on
  every observed frame. All four launches used fewer cycles for that path.
- A 64-actor idle repeat with 32,768 steps per sample changed −1.1% to
  +1.0% in cycles. Identical builds varied −1.7% to 0%. The earlier +5.9%
  did not repeat. A single paused top-down actor also changed sign on
  longer samples (−2.2%, +1.3%, +9.1%, −3.0%). Keep these controls beside
  the [spatial pause investigation](../benchmark-signal-hardening-backlog.md#trb-benchmark-032---isolate-a-paused-spatial-turn-on-one-actor).
- The 64-actor blocked side-view repeat reversed to −2.9% through −0.6%.
  Identical builds varied −1.7% to +1.2%. Spatial blocking, swimming
  and idle frames also changed sign by run order against Phase 7.
  No Phase 8 slowdown held across repeats. To recheck Gravitas, alternate
  immediate Left and Right turns on kinematic spheres three units apart
  with Turning alone, then add a fixed parent facing Forward + Right.

### Remaining observations

- Keep [032](../benchmark-signal-hardening-backlog.md#trb-benchmark-032---isolate-a-paused-spatial-turn-on-one-actor)
  open for the inconclusive single-actor pause,
  [033](../benchmark-signal-hardening-backlog.md#trb-benchmark-033---isolate-repeated-spatial-collision-vetoes)
  for the accepted stationary retry cost (0.73 µs per 64 actors), and
  [034](../benchmark-signal-hardening-backlog.md#trb-benchmark-034---isolate-spatial-alignment-cost)
  for the optional 5° alignment check (about 11 µs per 64). The accepted
  [direct side-view cost](#phase-5b-frame-costs) warrants another comparison
  if either frame guard or the composition order changes.
- [Top-down platform rotation](../2026-12-20-top-down-platforms-plan.md)
  remains a distinct feature. Side-view keeps the collider upright. The
  [Flow coverage race](../issue-tracker.md#trb-issue-169--flow-transition-race-can-miss-the-final-stale-check),
  [steering investigation](../issue-tracker.md#trb-issue-170--compare-blocked-direct-only-spatial-steering-across-acquisition-modes)
  and [physical exit callbacks](../issue-tracker.md#trb-issue-171--align-posture-requests-from-physical-exit-callbacks)
  have separate owners and checks. [031](../benchmark-signal-hardening-backlog.md#trb-benchmark-031---remove-first-use-allocation-on-a-blocked-mantle)
  retains the resolved mantle allocation evidence.

### Phase 8 verification

Built both library targets from the pinned sibling sources on Windows
and Ubuntu under WSL. Counts below are per OS, with no skips.

| Profile | Core | Gravitas adapter | Raw coverage in each assembly |
| --- | ---: | ---: | --- |
| Release | 4,797 | 261 | 100% lines, branches and executable methods |
| ReleaseLean | 4,574 | 238 | 100% lines, branches and executable methods |

Reviewed the [complexity exceptions](../../complexity-exceptions.md).
Sharing the final-step test lowered planar clipping from 14 to 12.
The tiny-fraction interpolation check rose from 8 to 12. Spatial save
validation and adapter acceptance each added two points.

The turning guide examples compiled in both profiles and the five complete
examples ran. Formatting, DocFX with warnings as errors and the assembled
Pages check passed (546 pages and 36 required files). Checked guides at
390 and 1,280 pixels. Package promotion remains a separate release check.
