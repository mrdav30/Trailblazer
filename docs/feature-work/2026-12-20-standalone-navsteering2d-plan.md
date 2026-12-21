# Standalone NavSteering2D and Spatial Steering Parity

**S2 in review.** S1 landed in `e7de5dab`. S3 covers scheduling and recovery.
Built on [turning Phase 5B](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5b--compose-independent-motors-and-turns).
Prove the direct workflow in S1–S3 before
[Phase 5C](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5c--choose-controller-modules)
offers steering without an installed motor.

**Deliver a public `NavSteering2D`** for top-down and side-view. A direct
caller supplies actor state and movement, while `Navigator2D.Steering`
exposes the same implementation for integrated actors. Keep direct
[guide leases](../site/guides/Pathing.md) available to hosts that want
their own steering algorithm.

## S1 — Prove a route from public calls

The [guide](../site/guides/NavSteering.md) runs a top-down example. Three
public-call tests compare a host-owned vehicle with a controller from
stationary aiming through a rejected step, retry, bend and arrival.

- [Top-down](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Steering.cs)
  uses A* and Flow. From (1, 0), turn at (1, 1) and arrive at (2, 1) in
  11 frames. Both report cost 2 and propose the same quarter-unit steps.
- [Side-view](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Steering.cs)
  accepts the raised bend before travelling horizontally. Both algorithms
  arrive in 13 frames with cost 5/4. The host supplies actual support.
- [Spatial](../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
  reads the accepted root and motion through `ISteer`. Match ID, profile,
  shape, start foot and medium. Preserve a held instruction until the
  correct exit is accepted. Stop before teardown.

Planar route state moved into [NavSteering2D](../../src/Trailblazer/Navigation/Steering/NavSteering2D.cs)
during S1 so the examples exercise the production algorithm. The controller
forwards commands and supplies motor travel limits. A direct host supplies
a distance cap and commits its result. Neither direct path requires body
registration. Group participation is opt-in and the host owns occupancy.
The installed session remains bound to its actor and world.

At `c3182bcb` a spatial actor could lose its action to stuck recovery at
1 Hz or receive a dead instruction after cancelling in a traversal callback.
The regression tests cover both. A held action also clears the A* approach
target, matching Flow. Both planar paths expose the sampled volume heading
and apply the motor's water freshness window.

### S1 frame comparison

A Release .NET 10 probe compared `c3182bcb`, the integrated candidate and
standalone hosts over ordinary A* routes with 1 and 64 actors. It checked
5,016 frames (258,276 actor observations). Targets, accepted positions,
status, arrival and allocation counts matched. Acquisition, scheduled
waiting, blocked steps, retries and travel were measured separately.
Action handoffs use the functional tests above.

| Per batch, steady movement | Baseline cycles | Integrated cycles | Direct cycles |
| --- | ---: | ---: | ---: |
| Top-down, 1 / 64 | 381,311 / 23,697,964 | 390,026 / 24,002,923 | 378,525 / 23,461,457 |
| Side-view, 1 / 64 | 18,195 / 623,134 | 18,161 / 691,856 | 14,411 / 541,363 |
| Spatial, 1 / 64 | 23,240 / 1,113,300 | 29,840 / 1,054,980 | 15,200 / 565,320 |

Medians varied with concurrent builds. A longer side-view run mixed
64 rejections, 64 retries and 192 ordinary frames per trek. The paired
integrated cycle changes for 1 / 64 actors were +0.5% / −0.4% immediate
and −2.1% / +1.6% after scheduled adoption. No reliable timing conclusion.
Repeat on a quiet machine with S2's deflection and recovery cases.

Warm travel, blocking, recovery and arrival allocated 0 B. Top-down and
side-view immediate requests allocated 1,768 and 1,896 B per actor.
Scheduled submission allocated 536 and 592 B per actor plus 884 and
948 B per waiting frame across twice as many frames as actors. Spatial
direct acquisition allocated 0 B in this scene. Keep
[acquisition separate from movement](done/benchmark-signal-evidence.md#trb-benchmark-015---separate-guided-ladder-acquisition-and-action-allocations).

### S1 verification

Windows and Linux built both targets with the CI-pinned source stack.
Each passed 4,611 core and 223 adapter tests in Release and 4,409 core
and 202 adapter tests in ReleaseLean. The raw gates reported full line,
branch and executable-method coverage for both assemblies in each run.
The final posture case changes the body after arrival and checks that the
next frame preserves the completed trek. Controller schemas did not change.
The guide example produced identical output in both profiles. Formatting,
DocFX with warnings as errors and the assembled Pages checks passed.

## S2 — Extract one steering session per actor

The [steering guide](../site/guides/NavSteering.md#read-the-result-of-a-step)
separates accepted movement from route progress. A pushed actor can move
without earning a waypoint. The controller owns occupancy and notifications.
A direct caller can still omit both, along with the motor and turning.

- **Planar.** A standalone session and a Navigator reserve the same actor ID
  in one world. Both measure the current flight or swim leg once and pass
  it to the chosen travel policy. A stationary side-view rider can aim at
  a connector only after earning a validation turn. A carrier still moves
  when steering cannot advance the track.
- **Spatial.** `ISteer` hosts keep IDs unique and report accepted motion
  through the next actor snapshot. `NavSteering` owns the instruction for
  both paths. The Navigator checks landing evidence. A nested heading read
  cannot spend a second proof. Reinitialization releases the prior lease
  and disconnects the old session. A trek started in `OnStopMove` keeps
  its own request. A direct caller should cap travel at
  `ApproachTarget` as the Navigator does. At 4 Hz, speed 3 used to cross a
  bend half a unit away and reverse on the next frame.
- **Both.** `MotionAcceptance.Classify` compares the actual position with
  the requested segment. Controllers include carrier travel in the request.
  A planar host adding its own carry to a stationary proposal can see
  `Deflected` instead. A top-down push keeps the waypoint for a fresh proof.
  An off-track side-view or volume step can require a new request. The
  [tests](../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
  cover blocked steps, clipped travel, callback cancellation, abort and retry.

### S2 frame comparison

A paired Windows .NET 10 Release probe compared `e7de5dab` with S2 for direct and
integrated A* routes with 1 and 64 actors. Across 7,744 frames, 378,688
actor observations and allocation counts matched on the ordinary routes.
The faster bend above is a separate intentional correction. Timings predate
the final callback and reinitialization fixes. Neither runs on steady frames.

Warm travel, blocking, clipping, deflection, retry and arrival cost 0 B.
After a top-down push, 64 actors took 5.36 ms integrated and 4.95 ms
direct to recover. After pushing side-view actors back to the start,
explicitly requesting 64 new routes took 41.21 and 41.15 ms respectively
and still allocated 1,896 B per actor. Keep admission separate from travel.
For 64 spatial actors two runs measured 6.8–8.0% fewer cycles integrated
and 13.7–14.9% fewer direct on steady frames. Planar timings varied with
run order. These local measurements do not establish a planar speed change.

### S2 verification

On Windows and Linux, both targets built with the pinned sibling sources.
Release passed 4,627 core and 223 adapter tests. ReleaseLean passed
4,425 core and 202 adapter tests. Both assemblies reached 100% raw line,
branch and executable-method coverage in each run. Formatting, the guide
example in both profiles, DocFX with warnings as errors and the assembled
Pages checks passed. [Rebuild callers](../MIGRATION.md#unreleased).
No saved-data conversion is needed.

| Case | Behavior to preserve |
| --- | --- |
| [Top-down](../../src/Trailblazer/Navigation/Steering/NavSteering2D.Visibility.cs) | Resolve the source from the accepted center. Retain phased lookahead, connector checks, map-scoped groups and regional arrival. A formation offset cannot expand the arrival region. |
| [Side-view](../../src/Trailblazer/Navigation/Steering/NavSteering2D.SideViewGuidance.cs) | Validate the source and support, finite track, bends, rounded steps and carrier motion. Keep vertical control and accepted landing evidence outside steering. |
| [Gas and Liquid](../../src/Trailblazer/Navigation/Steering/NavSteering2D.Media.cs) | Check graph capability separately from current flight permission and water contact. Losing eligibility cannot consume an unexecuted leg. |
| [Actions](../../src/Trailblazer/Navigation/Steering/NavSteering2D.Actions.cs) | Deliver one exact instruction. The host executes the action. Complete only on matching accepted landing and medium evidence. Exercise mismatch, stale, retry and duplicate completion. |
| Spatial | Preserve direct routes, group behavior, recheck timing, collision feedback and existing profile and transition guards. |

## S3 — Verify scheduling, ownership and recovery

- Exercise A* and Flow with immediate and scheduled acquisition. Compare
  [planar connectors](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Connectors.cs)
  and [spatial connectors](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteeringConnectorTests.cs).
  Preserve native lease types, FIFO fairness, validation turns, byte
  ceilings and each algorithm’s adoption rules. Move the origin repeatedly
  while waiting. Keep support, carry, gravity and occupancy live with zero
  guided intent. Test budget boundaries and two actors sharing a payload
  with independent cursors. Compare the 64-actor immediate restart above
  with scheduled recovery, including frame cost and first accepted motion.
- Cancel, replace a profile or trek, switch acquisition mode, invalidate
  the map, reset and dispose. Release resources exactly once, including
  completed unclaimed results. A failed replacement or load must leave the
  active journey usable. In particular, planar request admission can clear
  the current trek before a new endpoint fails. Test this before making
  replacement transactional. Check direct `RecordData` population during
  a steering callback alongside controller loads.
- Persist durable trek and acquisition policy once. Restore eligible
  group IDs and rebuild live membership. Reacquire guidance from accepted
  state after world restore. Keep tickets, leases, cursors, proofs, live
  bindings and pending actions transient. Compare subsequent behavior
  with a host that reacquires from the same checkpoint.
- Exit when a direct host without a motor and the existing default
  Navigator complete equivalent journeys without duplicate sampling.
  Phase 5C then proves the same vehicle with a motorless Navigator.

## Verification and handoff

Capture a committed baseline and compare direct and integrated frames for
one and 64 actors. Measure time and allocations during acquisition, waiting,
steady travel, blocked steps and recovery. Match exact fixed-point traces
and retain zero allocations on existing warm paths.

Run the [repository checks](../../AGENTS.md#testing-workflow) for both
profiles and targets. Verify transactional JSON and standard MemoryPack
restore, core and adapter coverage, complexity and DocFX. Publish runnable
examples in [NavSteering](../site/guides/NavSteering.md) and
[Navigator](../site/guides/Navigator.md). Update XML, serialization and
[migration](../MIGRATION.md#unreleased) with call, schema and rebuild changes.

Record results, remaining differences and ownership changes here. Once
both features land, repeat the [guided rider journey](2026-12-20-top-down-platforms-plan.md#guided-rider-journey)
with the standalone steering session. S3 can close independently of platform work.
