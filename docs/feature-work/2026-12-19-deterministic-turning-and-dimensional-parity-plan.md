# Deterministic Turning and Dimensional Parity

**Phase 5 committed at `60fd733c`.** Next, [separate motor and turn ownership](#phase-5b--compose-independent-motors-and-turns).
[Optional modules](#phase-5c--choose-controller-modules) follow before collision response.
This follows [Dimensional Locomotion Parity](done/2026-12-16-dimensional-locomotion-parity-plan.md).

A turret can track a moving target without a motor or a map. A scout can
backpedal while watching an enemy. A tank can turn in place until its hull
points along the route. Give each host the same deterministic turning
component the Navigator uses. The host decides when facing limits travel.

## What the host controls

Target after 5B and 5C. The [Phase 5 record](#phase-5--compose-turning-with-planar-motion)
and [current guide](../site/guides/NavTurning.md#turn-with-planar-motion)
describe the motor-owned planar turn available today.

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
the proposed displacement to zero. In [Navigator2D](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs),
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

[NavTurning](../../src/Trailblazer/Navigation/Turning/NavTurning.cs) now
keeps a separate interpolation override for each request. On `5598884f`,
queuing an immediate left turn after a half-step right accelerated the
next rightward step to 90° instead of 67.5°. The direct control and
[paused replay](../../tests/Trailblazer.Tests/Navigation/Turning/NavTurningSerialization.Tests.cs)
now agree through arrival. The successor starts on the next enabled step.

- Use [buffering](../site/guides/NavTurning.md#buffered-and-active-state)
  for a sequence and retarget for tracking. Stop preserves a successor.
  Cancel drops both requests and deferred collision work. A zero direction
  leaves valid work intact. An aligned retarget retires obsolete intent.
- `TargetReached` means no active interpolation. Check `HasPendingTurn`
  separately. `IsAligned` uses the supplied headings, independent of the
  queue. Comparing canonical rotations gave 120° for perpendicular Right
  and Up. Using only a cosine lost a 1/100,000 sideways offset at zero
  tolerance. The cross and dot products retain both angle and quadrant.
- [Navigator](../site/guides/Navigator.md#face-a-target-while-moving)
  tracks explicit facing. Ordinary travel suggests a goal only while
  enabled and idle with no successor. `FaceMovement = false` lets a
  host hold a heading while following a route. A restored zero facing
  follows the same rule as a zero supplied by the host.
- [Migration](../MIGRATION.md#unreleased) covers the new turning record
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
- The [turret example](../site/guides/NavTurning.md#request-then-simulate)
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
accepted frame turned left. The [Gravitas regression](../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.AcceptedMotion.Tests.cs)
now observes forward, right, then left without reissuing the goal.

- [NavTurning](../site/guides/NavTurning.md#when-a-host-can-block-a-turn)
  prepares a proposal from accepted snapshots. Full acceptance matches
  `TrySimulateTurn`. Clipping and deflection resume from the returned pose.
  Abort preserves active, buffered and deferred collision intent.
- [Navigator](../site/guides/Navigator.md#resolve-a-spatial-turn) owns its
  module's frame. Adapters submit voluntary rotation multiplied by platform
  delta. Commit publishes rotation, forward, arrival and queue together.
  Travel can succeed while facing is held, or the reverse.
- [Gravitas](../site/guides/Gravitas.md) uses the resolved body rotation.
  Failed submissions release the proposal. A failed lookup can retry.
  Once the pose is published an observer exception cannot reopen that frame.
  The host owns rollback of an abandoned physics submission.
- Proposals are transient. The [migration guide](../MIGRATION.md#unreleased)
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

[NavTurning2D](../site/guides/NavTurning.md#aim-a-top-down-turret) runs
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

[TurnSettings](../site/guides/NavTurning.md#choose-how-to-turn) is an
immutable value shared by top-down and spatial callers. A replacement
applies at the next proposal unless the request owns an override. Spatial
overrides remain per-step fractions and top-down overrides remain radians
per second. Both require a positive value. See the
[migration steps](../MIGRATION.md#choose-a-turning-mode) for the replaced
rate members and the version 2 turning records.

| Choice | Fixed-step rule |
| --- | --- |
| Immediate | Propose the target. Side-view supports only this mode. |
| Interpolated | Multiply the rate by the fixed timestep, cap at one, then take that fraction of the remaining shortest arc. Snap the final 0.0001° in the proposal. |
| Angular speed | Limit travel to radians per second times the fixed timestep. A final rounding step can remain. |

Request filtering and host alignment stay independent of completion.
Both gradual modes hold orientation when a step rounds to zero. A clipped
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
  1.0000002477. A step too small to represent now holds the accepted pose.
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
  [Flow race missed one branch](issue-tracker.md#trb-issue-169--flow-transition-race-can-miss-the-final-stale-check).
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

[NavMotor2D](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Frame.cs)
owns the [planar turn](../site/guides/NavTurning.md#turn-with-planar-motion).
`Navigator2D.Turning` and `FaceMovement` forward to it. The spatial motor
still takes host-supplied rotation. Use `Turning.Settings` after construction.
[Rebuild peers and recreate planar snapshots](../MIGRATION.md#configure-planar-turning-on-the-motor).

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

Independent review exposed three [Gravitas cases](../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.AcceptedMotion.Tests.cs).
Aiming at (2, 1) reached a different raw angle after conversion. A one-unit
final step could also encode the prior quaternion, so Gravitas retained the
previous scalar. Both blocked the next request. Check the exact submitted
representation only for a final proposal. Keep the body's actual angle.
At 16 Hz, interpolating at one per second toward (3, 7) or (−21, 10) could
stall earlier. Correct the encoding error once for tiny intermediate steps.
This adds no persistent state or extra physics pass.

The Windows ReleaseLean allocation guard exposed a separate first-use
cost on a spatial mantle. [TRB-Benchmark-031](benchmark-signal-hardening-backlog.md#trb-benchmark-031---remove-first-use-allocation-on-a-blocked-mantle)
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

**First prove the choice Phase 5 removed.** A host with its own aim should
be able to run a planar motor without constructing, advancing or saving
a turn. A second host should be able to add lock-on without rewriting
the Navigator's priority rules. Keep the spatial motor independent too.

### Start with an abort

Capture the [Phase 5 controller traces](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Turning.cs)
and the direct motor equivalents before changing ownership. Buffer a
successor while turning, aim elsewhere for one frame, then fail submission.
The original active and waiting turns must survive. Repeat with a bad read,
explicit abort, rejected final angle and accepted retry. Public
`RetargetTurnDirection` changes requests immediately. Calling it before
submission would spend state too early.

1. **Prove public composition.** Give direct callers the same staged
   operation as the controller for a one-frame facing and a voluntary
   travel heading. Reuse [planar selection](../../src/Trailblazer/Navigation/Turning/NavTurning2D.Frame.cs)
   and compare [spatial selection](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.Guidance.cs).
   Keep persistent commands distinct from transient intent. Demonstrate
   both modes and spatial with no Navigator, map or internal test access.
2. **Separate ownership.** Move the live `NavTurning2D` and `FaceMovement`
   policy from `NavMotor2D` to `Navigator2D` for integrated actors. Remove
   the reverse motor reference from the turn. Keep one queue, one radius
   update and one frame owner. The direct host owns independently created
   modules. Prevent double stepping or loading an installed module.
   Preserve tuning and queues across locomotion replacement. Check two
   actors sharing settings and a failed body replacement.
3. **Compose one target.** Start from accepted pose. Let the motor
   calculate movement using the original body basis, including spatial
   swim and flight limits. Capture voluntary heading before speed limiting,
   even when stationary. Apply grip, mantle and authored action authority
   before selecting a turn. Otherwise explicit aim wins, then active,
   buffered and finally eligible travel. Preserve lock-on, zero-rate and
   paused behavior. Keep platform carry, sliding and gravity out of travel
   intent. Side-view must expose and commit a logical sign independently
   of translation while keeping the collider upright, including motor alone.
4. **Resolve once.** Preserve [spatial composition](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.cs)
   as `voluntary * queuedDelta`. The host can supply orientation in place
   of a turn. Prove the order with noncommuting rotations and a moving
   off-center anchor. Send the same accepted pose to each participant,
   then publish occupancy and notifications. Clipping and rejection are
   committed outcomes. Aborts cancel only staged work. Preserve exact
   Gravitas final-angle recognition, tiny steps and quaternion sign
   equivalence. Compare the combined proposal with the result to detect
   deflection. Compare accepted facing with the active world-space goal
   to judge completion. Test a deck carrying a rider onto that goal and
   a fully accepted composite rotation that still misses it. A passive
   delta must never spend a waiting request.
   [Top-down carriers](2026-12-20-top-down-platforms-plan.md)
   use this boundary later.

### Phase 5B exit checks

- Compare direct, controller and Gravitas runs through backpedaling,
  moving aim, side-view flips, blocked travel, profile replacement,
  clock reset and mid-turn restore. Test both existing top-down startup
  rates. Document the equivalent explicit setup for former motor users.
- Move the planar `Turning` child and `FaceMovement` out of motor schema
  15. Bump affected motor and Navigator schemas together. Save standalone
  peers separately and installed peers once under their controller. Stage
  every child before publishing. Reject old shapes and mismatched snapshots
  without changing the live shell. Show the replacement for `motor.Turning`
  and how to recreate saves and replays in the migration guide.
- Apply the [verification matrix](#phase-8--verify-replay-cost-and-migration)
  against `60fd733c`. Compare motor alone, direct composition and default
  controllers. Revisit the load-order-sensitive Phase 5 cases. Get an
  independent review of the first direct and integrated pair before
  expanding the change.

## Phase 5C — Choose controller modules

A vehicle can follow a route while host physics supplies propulsion. A
player can use the motor with host aim. Both need the same frame and
accepted-pose guarantees as a fully equipped NPC.

### Establish the controller boundary first

- Trace spatial `_motionConsumed`, `Motor.TraversalInProgress` and
  `Steering.ShouldMove`, planar pose and pending motion on `_motor`, and
  [Gravitas 3D readiness](../../src/Trailblazer.Gravitas/GravitasNavigator3D.cs).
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
  omitted. Complete the [standalone steering journey](2026-12-20-standalone-navsteering2d-plan.md)
  before shipping combinations that depend on independently installable
  steering. Avoid a temporary second implementation of guidance.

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
  [spatial partial-load semantics](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.Serialization.cs).
  An omitted child in a supported partial payload does not uninstall it.
  Reject malformed required records atomically. Test omitted, paused and
  active instances separately. Compare startup allocations and warmed
  frame costs per row against full composition and direct calls.
- Run the [phase gates](#phase-8--verify-replay-cost-and-migration).
  Publish the supported matrix, defaults, replacement calls and measured
  differences. Flag lost integration choices before starting Phase 6.

## Phase 6 — Respond to accepted collision motion

Expose the same host notification and veto choices in both dimensions.
Retain the [existing collision sequence](../site/guides/NavTurning.md#collision-driven-turning).
While idle, evaluate accepted displacement against the radius and current
frame-rate threshold. Buffer an eligible response for the next update.
Explicit requests take priority. Test veto and retry, negligible movement,
repeated contacts, cancellation and changes in radius or frame rate.

Exercise installed, paused and omitted turning. A motorless host must
be able to report accepted external motion. Use the relevant movement
plane. Falling straight down must never flip a side-view actor.
Distinguish carrier travel and physical clipping from ordinary steering.
In [GravitasNavigator2D](../../src/Trailblazer.Gravitas/GravitasNavigator2D.cs)
compare requested and accepted motion in the adapter's native convention.
Avoid treating angle wrapping or conversion rounding as a collision.
Exercise both adapters through all-prepare, one-resolve, all-commit with
two actors, a blocked turn, a partial turn and a successful retry.

## Phase 7 — Prove the host workflows

Use the existing test projects for end-to-end examples. Run the
[turn-before-moving workflow](#turn-before-moving) through direct requests
and guided controllers. Include a route corner, scheduled waiting, an
explicit facing override, loss of alignment and recovery. Verify that
turning alone consumes no guide step or authored action. Check accepted
movement and occupancy when the host pushes an actor during a hold.

Show a standalone turret retargeting every frame, a scout moving backward
while watching a target and an upright character changing facing on a
platform. Compare exact accepted trajectories and next-frame intent.
Keep the alignment rule in the host example. Avoid a built-in tank mode,
an extra steering pass or a new pathfinding permission.

## Phase 8 — Verify replay, cost and migration

Apply these checks as each phase lands. Finish with a review of the full
change across standalone, integrated and adapter callers.

- **Replay.** Record each module once through Chronicler. Persist tuning,
  active and pending targets with their own overrides, pause state and
  deferred collision evidence. Follow the existing deep-record pattern.
  After 5B each Navigator records its own installed turn once, alongside
  the motor when present. Direct hosts record their peers separately.
  Restore into existing shells. Keep clocks, callbacks and host
  bindings local. Reject invalid or incompatible data before mutating
  live actors. Verify JSON and standard-profile MemoryPack
  from mid-turn, buffered and collision-veto checkpoints. Compare the next
  accepted frame and completion order against uninterrupted runs.
- **Cost.** Capture a committed baseline before each hot-path change.
  Compare warmed complete fixed frames for one and 64 actors, with turning
  disabled, idle, tracking, crossing the angle seam and repeatedly blocked.
  Include ordinary walking and the [rotated swim control](done/benchmark-signal-evidence.md#trb-benchmark-024---check-swim-cost-at-a-quarter-turn).
  Match traces, report time and allocations separately, and retain zero
  warm allocations on existing paths. Investigate regressions before moving on.
- **Host documentation.** Update [NavTurning](../site/guides/NavTurning.md),
  [Navigator](../site/guides/Navigator.md), [NavMotor](../site/guides/NavMotor.md),
  [Gravitas](../site/guides/Gravitas.md), [serialization](../site/guides/Serialization.md)
  and affected API pages with each public change. Lead with runnable host
  examples and explain units, defaults, frame ownership and rejection.
  In [migration](../MIGRATION.md#unreleased), show old and new calls,
  rebuild requirements, changed replay behavior and affected save schemas.
- **Verification.** Use local LSF sources for coordinated development.
  Run focused tests, then the Release and ReleaseLean matrix on Windows
  and Linux. Build both library targets, enforce full raw coverage for core
  and adapter, review complexity and build DocFX with warnings as errors.
  Verify links and examples. Record outcomes here, route distinct findings
  to the [issue tracker](issue-tracker.md) or [benchmark backlog](benchmark-signal-hardening-backlog.md),
  and archive only after the final parity review.
