# Deterministic Turning and Dimensional Parity

**Phase 1 in review.** Next, [commit the accepted spatial turn](#phase-2--commit-the-accepted-spatial-turn).
This follows [Dimensional Locomotion Parity](done/2026-12-16-dimensional-locomotion-parity-plan.md).

A turret can track a moving target without a motor or a map. A scout can
backpedal while watching an enemy. A tank can turn in place until its hull
points along the route. Give each host the same deterministic turning
component the Navigator uses. The host decides when facing limits travel.

## What the host controls

| Host choice | Who advances the turn | Where orientation comes from |
| --- | --- | --- |
| Turning alone | The host steps `NavTurning` or `NavTurning2D` once per fixed frame. | Host snapshots and the accepted result. |
| Standalone motor | The host coordinates turning with motor input and resolution. A planar motor can still produce a turned target directly. | The same accepted body pose used for locomotion. |
| Integrated controller | `Navigator` or `Navigator2D` advances its exposed `Turning` module once. | The controller commits host or Gravitas results. |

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

Today [Navigator.Simulate](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.cs)
can advance turning and write rotation before
[GravitasNavigator3D](../../src/Trailblazer.Gravitas/GravitasNavigator3D.cs)
returns the accepted rotation. Prove the rejected-final-step case first.

1. Prepare a proposed orientation from committed snapshots. Keep the
   committed rotation, forward vector, arrival and successor observable
   together until resolution. Give adapters access to the proposed pose.
2. Commit the accepted orientation once. Recompute remaining error from
   that result. A clipped or deflected turn resumes from the accepted
   orientation. Rejected travel can still allow a turn, and vice versa.
3. Abort discards proposed progress. Cover stale clock, reset, disposal,
   duplicate preparation or commit, callback reentry and failure before
   versus after publication. A failed submission must leave a usable retry.
4. Keep `TrySimulateTurn` as a convenient prepare-and-accept path for
   standalone hosts. Compare it step for step with full acceptance.

Preserve the order of voluntary rotation and platform rotation. Test a
rotating carrier, return to identity, a blocked final turn and a buffered
successor. A callback must see a coherent committed pose and facing.

## Phase 3 — Run NavTurning2D independently

Add public `NavTurning2D` beside `NavTurning`. Give both the same
request, retarget, stop, cancel, alignment, prepare, commit and direct-step
choices. Use native planar snapshots. A direct caller needs no controller
shell. Make the following differences visible in the public contract.

| Mode | Authoritative orientation | Native behavior |
| --- | --- | --- |
| Top-down | Accepted `NavigationPose2D.RotationRadians` | Rotate from Right toward Forward. Keep the existing shortest arc and half-turn tie in `[-π, π)`. |
| Side-view | Committed horizontal facing | Flip left or right immediately. Keep collider rotation zero. Vertical travel alone preserves facing. |
| Spatial | Accepted `FixedQuaternion` | Preserve ground projection and full flight, swimming and climb orientation where applicable. |

Check the wrap in both directions, an exact half turn, non-unit directions,
zero input, explicit facing while stationary, a rejected last step and a
side-view turn with blocked translation. Keep grip-required facing and
horizontal input validation. Timed sprite flips remain outside this plan.

## Phase 4 — Offer the same turning modes

Share mode selection, rate validation, arrival rules and request lifetime.
Use FixedMathSharp for fixed-point vector, angle and quaternion operations.
Only add reusable math there if the existing operations cannot express
the required behavior. Avoid projecting planar work through quaternions.

| Choice | Rule | Existing behavior to preserve |
| --- | --- | --- |
| Immediate | Propose the target this step. Completion still requires acceptance. | Side-view flip and full spatial interpolation. |
| Interpolated | Clamp the per-step fraction of remaining rotation to [0, 1]. | Spatial `TurnRate * DeltaTime` and the positive per-request fraction override. |
| Angular speed | Limit the shortest rotation by radians per second times the fixed step. | Top-down `TurnRateRadians`. Zero preserves orientation. |

Keep the spatial default of one eighth per second, top-down turning
disabled by default and side-view upright. Label units in names and XML.
Separate request jitter filtering from arrival tolerance and host alignment.
Treat equivalent quaternion signs as the same orientation. Test a fixed
quarter turn at two frame rates, mid-turn rate changes, antipodal inputs,
rounding near arrival, invalid rates and overflow. Define what happens when
the next representable step is zero. Never spin to force convergence.

## Phase 5 — Compose turning with planar motion

Replace the turning calculation in [NavMotor2D](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Frame.cs)
and audit every facing producer. Let the planar motor's direct path use
one turning instance. Expose that same instance through `Navigator2D.Turning`.
The frame owner advances it once. Keep the spatial motor usable with a
host-supplied rotation. Prove direct and integrated parity in each mode.

- Move turning tuning out of locomotion settings. Give callers a direct
  replacement for `NavigationMotorSettings2D.TopDown(speed, turnRateRadians)`.
  Replacing a locomotion profile must no longer overwrite an independent
  turning configuration. Update collision radius on body replacement while
  preserving valid turn state. Verify two actors using the same tuning.
- Preserve explicit facing over ordinary travel, including strafing,
  backpedaling, lock-on and guided movement. Check gradual Move, sliding,
  swimming, flight, grip facing, mantling and platform carry. Keep
  host-authored action rotations authoritative. Passive displacement alone
  must not manufacture a voluntary turn.
- Keep movement and turning independently controllable. Test a disabled
  motor with active turning and disabled turning with active motion.
  Preserve spatial body-relative speed limits and the orientation used
  for this frame's locomotion. Avoid applying rotation twice.
- Verify direct motor and controller traces through profile replacement,
  loss of support, abort, failed submission, accepted pose and next frame.
  Remove superseded calculations and redundant mutable facing state.

## Phase 6 — Respond to accepted collision motion

Expose the same host notification and veto choices in both dimensions.
Retain the [existing collision sequence](../site/guides/NavTurning.md#collision-driven-turning).
While idle, evaluate accepted displacement against the radius and current
frame-rate threshold. Buffer an eligible response for the next update.
Explicit requests take priority. Test veto and retry, negligible movement,
repeated contacts, cancellation and changes in radius or frame rate.

Use the relevant movement plane. Falling straight down must never flip
a side-view actor. Distinguish carrier travel and physical clipping from
ordinary steering. In [GravitasNavigator2D](../../src/Trailblazer.Gravitas/GravitasNavigator2D.cs)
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
  The planar Navigator delegates to its motor's record for the shared
  instance. Never serialize a second copy through the forwarding property.
  Restore into existing shells. Keep clocks,
  callbacks and host bindings local. Reject invalid or incompatible data
  before mutating live actors. Verify JSON and standard-profile MemoryPack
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
