# Standalone NavSteering2D and Spatial Steering Parity

**Complete.** S1 landed in `e7de5dab` and S2 in `730049d7`. S3 verifies recovery.
Built on [turning Phase 5B](../2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5b--compose-independent-motors-and-turns).
The next integration step is
[Phase 5C](../2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5c--choose-controller-modules)
with steering and no installed motor.

**Deliver a public `NavSteering2D`** for top-down and side-view. A direct
caller supplies actor state and movement, while `Navigator2D.Steering`
exposes the same implementation for integrated actors. Keep direct
[guide leases](../../site/guides/Pathing.md) available to hosts that want
their own steering algorithm.

## S1 — Prove a route from public calls

The [guide](../../site/guides/NavSteering.md) runs a top-down example. Three
public-call tests compare a host-owned vehicle with a controller from
stationary aiming through a rejected step, retry, bend and arrival.

- [Top-down](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Steering.cs)
  uses A* and Flow. From (1, 0), turn at (1, 1) and arrive at (2, 1) in
  11 frames. Both report cost 2 and propose the same quarter-unit steps.
- [Side-view](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Steering.cs)
  accepts the raised bend before travelling horizontally. Both algorithms
  arrive in 13 frames with cost 5/4. The host supplies actual support.
- [Spatial](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
  reads the accepted root and motion through `ISteer`. Match ID, profile,
  shape, start foot and medium. Preserve a held instruction until the
  correct exit is accepted. Stop before teardown.

Planar route state moved into [NavSteering2D](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.cs)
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
[acquisition separate from movement](benchmark-signal-evidence.md#trb-benchmark-015---separate-guided-ladder-acquisition-and-action-allocations).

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

The [steering guide](../../site/guides/NavSteering.md#read-the-result-of-a-step)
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
  [tests](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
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
Pages checks passed. [Rebuild callers](../../MIGRATION.md#unreleased).
No saved-data conversion is needed.

| Case | Behavior to preserve |
| --- | --- |
| [Top-down](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Visibility.cs) | Resolve the source from the accepted center. Retain phased lookahead, connector checks, map-scoped groups and regional arrival. A formation offset cannot expand the arrival region. |
| [Side-view](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.SideViewGuidance.cs) | Validate the source and support, finite track, bends, rounded steps and carrier motion. Keep vertical control and accepted landing evidence outside steering. |
| [Gas and Liquid](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Media.cs) | Check graph capability separately from current flight permission and water contact. Losing eligibility cannot consume an unexecuted leg. |
| [Actions](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Actions.cs) | Deliver one exact instruction. The host executes the action. Complete only on matching accepted landing and medium evidence. Exercise mismatch, stale, retry and duplicate completion. |
| Spatial | Preserve direct routes, group behavior, recheck timing, collision feedback and existing profile and transition guards. |

## S3 — Verify scheduling, ownership and recovery

### What changed

A failed immediate redirect used to discard an active planar journey.
A refused new member could even change another member’s destination by
one cell. Both planar hosts now [preview the slot](../../../src/Trailblazer/Navigation/MovementGroups/MovementGroupCoordinatorState.cs)
without enrolling an actor or freezing peer offsets. They keep the old
route until the replacement owns a lease or a FIFO ticket. A later
scheduled failure belongs to the new journey. Leave capacity for the
handoff. Call `CancelGuidance()` first to deliberately give up the old route.

Spatial hosts still validate the query and vessel before the first
heading performs acquisition. Direct-only actors now check a replacement
immediately and recognize exact arrival. Visibility evidence
cannot survive a clock reset, even in unphased Immediate mode. A zero
trace allowance can exhaust a Scheduled direct-first request. Immediate
graph-enabled steering can fall back to a guide after the optional test.

- [Planar handoff](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Steering.cs)
  covers both algorithms, a full queue, completed unclaimed work, repeated
  movement, a mode switch, failed replacement, abort and rejoining the route.
  [Planar](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Connectors.cs)
  and [spatial](../../../tests/Trailblazer.Tests/Navigation/Steering/NavSteeringConnectorTests.cs)
  connectors keep their own evidence and validation turns. The scheduler,
  byte ceilings and native lease types are unchanged.
- [Planar checkpoints](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Serialization.cs)
  retain actor, pose, policy and eligible trek. A [side-view actor](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Steering.cs)
  can resume between anchors with fresh support. A cold planar shell needs
  its initial binding. The host owns physical profile changes when driving
  a body directly. Recreate a planar session for a different body profile.
- [Spatial checkpoints](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
  keep the active query and actor ID. Supply the matching vessel with
  accepted pose and medium. Installed steering restores its query once
  from `PathSession`. Nested population during a heading is rejected.
  The [ray determinism record](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationRayDeterminismMatrixTests.cs)
  changed only in the restored visibility bit. The first heading still
  matches and proves visibility again.
- [Both](../../site/guides/Serialization.md#standalone-steering-records)
  stage the record before releasing live work. Restore rebuilds membership
  from IDs and reacquires guidance. Tickets, leases, cursors, connector
  proofs, physical witnesses and pending instructions are transient.
  [Rebuild callers](../../MIGRATION.md#unreleased) and replace old standalone
  spatial settings snapshots. Controller schemas 6 and 11 are unchanged.

### S3 restart comparison

Compare `730049d7` with the S3 working tree on Windows x64, .NET 10
Release, CI-pinned sources, tiering and concurrent GC off. Use separate
processes with reversed load order. Warm both builds and alternate complete
frames in both directions. Measure elapsed time, thread cycles and current
thread allocation around all work from `Simulate` through `LateSimulate`,
including orders, all preparations, then all commits. Match proposals,
accepted positions, status and arrival. Use the public hosts linked above.

For the burst, put 64 side-view capsules two rows apart on supported Solid
anchors at x = 0, 1 and 2. Set radius and axis length to ¼, speed 4, gravity
zero and 32 Hz. After one eighth-unit step and two half clips, push the
actors from ¼ back to zero. Reissue A* together in frame zero. For Scheduled,
allow 64 retained requests and 1 MiB of descriptors. Vary only the endpoint
candidate limit. The first motion columns count fixed frames since reissue.

| Policy | Admission ms, Navigator / direct | First / median / P95 / last | Last arrival | Bytes through arrival |
| --- | ---: | ---: | ---: | ---: |
| Immediate | 37.36 / 37.48 | 1 / 1 / 1 / 1 | 16 | 121,344 |
| Scheduled, 1 | 4.70 / 4.48 | 3 / 65 / 123 / 129 | 144 | 159,232 |
| Scheduled, 8 | 4.67 / 4.49 | 2 / 9 / 17 / 17 | 32 | 159,232 |

The table gives medians before the final group preview change. Repeating
on the final runtime gave 43.22 / 43.80, 6.30 / 4.94 and 4.76 / 4.62 ms
at submission respectively. Peak frames took 43.22 / 43.80, 6.30 / 5.74
and 5.46 / 5.74 ms. The unchanged baseline also varied from about 37 ms
to 76.66 / 64.55 ms for Immediate. Compare workload shape within a run.

Both hosts matched timing in frames and allocations. Scheduled submission
used 37,888 B and shifted the rest into later frames. Integrated total
time through arrival was 40.19 / 53.87 / 42.57 ms respectively. Measure
both queue latency and peak frame time before tuning. The 31.25 ms
frame budget applies to this fixture. No default changed.

### S3 group handoff

Use 64 top-down circles of radius ⅛ on an 8 by 8 grid starting at (1, 1)
with quarter-unit spacing. Request A* to (4, 2) in group 8, hold, switch
to group 9, hold, repeat group 9 and move seven frames. Replacing at the
64-lease ceiling refused the first replacement without discarding the
active guide. At 65, the first extra lease cost 168 B once. Acquiring the
common goal before selecting a slot cost 210,032 B on a warmed group
switch. Previewing the slot restored the baseline of 127,192 B. A warmed same-group
replacement used 123,136 B and subsequent movement used 0 B. Both integration
paths matched 37,440 actor observations across 1,152 frames. With one actor, all three warmed
orders used 2,968 B each. Median paired admission cycle changes stayed
within 0.9% at one actor and 0.6% at 64.

A first direct 64-actor moving comparison rose 2.65% in paired cycles.
Repeat with 48 stationary frames and seven moving frames after a single
group join, alternating build order across three processes. The repeat
matched 43,680 actor observations. Moving changed +0.87% / −0.25%
(Navigator / direct) versus +1.06% / −0.15% comparing identical builds.
Single-actor runs varied −5% to +14.5%, including −3.6% to +10.3% on
identical builds. No repeatable slowdown was isolated.

### S3 steady frames

In the same Release setup, test a two-unit route with one and 64 actors.
Use separate rows for the planar vehicles above. For spatial, use the
[blocked bend test](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
at 4 Hz, speed 2 and four rows between actors. Hold, reject the first
proposal, retry and travel to arrival. Blocked and warm moving frames
allocated 0 B. The final ordinary and restart pass matched 269,184 actor
observations over 6,096 frames. Median batches in microseconds follow.

| Mode | 64 moving, Navigator / direct | 64 blocked, Navigator / direct |
| --- | ---: | ---: |
| Top-down | 7,320 / 6,900 | 4,140 / 3,930 |
| Side-view | 159.9 / 132.1 | 154.6 / 126.3 |
| Spatial | 224.7 / 130.6 | 134.5 / 70.8 |

The initial 64-actor top-down comparison changed sign across
process orders. One integrated run rose 180% and the repeat fell 64%.
The outlier moved to the other build. Run one assembly per process and
sample individual stages before attributing a timing change.

### Verification and handoff

Both targets built with `UseLocalLsfStack=true` and the five CI-pinned
sibling revisions on Windows and Linux. Per platform, Release passed 4,665
core and 223 adapter tests. ReleaseLean passed 4,452 and 202. Both
assemblies reached 100% reported lines, branches and executable methods
in each raw gate. The guide example produced identical output in both
profiles. Formatting and DocFX with warnings as errors passed. The
assembled site passed checks for 537 rendered pages and 36 required files.

Use `dotnet test` with the repository coverage settings and the
[repository checks](../../../AGENTS.md#testing-workflow). The focused tests
above reproduce ownership and movement behavior. Timings used a disposable
Release probe. Repeat with one and 64 actors before drawing conclusions
about a different workload.

The [issue tracker](../issue-tracker.md#trb-issue-170--compare-blocked-direct-only-spatial-steering-across-acquisition-modes)
records a separate question about automatic stopping during prolonged
physical blockage on an otherwise visible route.

[Phase 5C](../2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5c--choose-controller-modules)
can now compare steering-only Navigators with these standalone hosts.
Repeat the [guided rider journey](../2026-12-20-top-down-platforms-plan.md#guided-rider-journey)
when top-down platforms land.
