# Dimensional Locomotion Parity

A host should recognize the same choices in top-down, side-view and
spatial simulations. Query paths directly, run a standalone motor with
host-resolved motion, or let a Navigator compose both with occupancy.
Use the stronger contract from either dimension. Keep differences grounded
in physical evidence. A top-down swimmer can drown without a vertical fall.

**Complete.** [Phase 14](#phase-14--verify-the-whole-journey) brings the three host choices together. This work follows
[Planar and Spatial Locomotion Parity](2026-12-07-planar-locomotion-profiles-plan.md).

<a id="further-parity-findings"></a>

## Implementation sequence

| Phase | What a host should be able to do |
| --- | --- |
| [1. Jump commitment](#phase-1--commit-only-accepted-jumps) | Retry a blocked jump without spending it. |
| [2. Environmental forces](#phase-2--share-environmental-forces) | Give two worlds different gravity and let an actor opt out of the fall speed limit. |
| [3. Jump lifetime](#phase-3--separate-jump-input-from-actor-state) | Hold a jump or ask for another one, even across a profile change. |
| [4. Platforms](#phase-4--carry-momentum-through-takeoff) | Predict how far an actor drifts after leaving a moving platform. |
| [5. Water](#phase-5--enter-water-and-breach-the-surface) | Swim out of a fast entry and retry a blocked breach. |
| [6. Flight](#phase-6--commit-flight-changes) | Cancel a proposed takeoff without losing the current movement state. |
| [7. Climbing](#phase-7--validate-grips-and-mantle-exits) | Replace a ladder or block a ledge safely. |
| [8. Guidance](#phase-8--complete-guided-actions) | Poll and complete an action once the actor reaches an eligible destination. |
| [9. Motor contracts](#phase-9--align-motor-inputs-and-physical-conditions) | Supply intent and physical evidence through familiar entry points. |
| [10. Transit state](#phase-10--publish-committed-transit-state) | Inspect current and previous physical conditions independently of guidance. |
| [11. Events](#phase-11--notify-hosts-of-committed-movement) | React once to an accepted change in movement. |
| [12. Mantle validation](#phase-12--validate-active-mantles-in-both-dimensions) | Recheck clearance while climbing over a ledge. |
| [13. Occupancy](#phase-13--align-occupancy-after-accepted-motion) | Recover when the accepted destination has no free occupant slot. |
| [14. Closeout](#phase-14--verify-the-whole-journey) | Replay the same journey through the supported integrations. |

<a id="first-priority--commit-only-accepted-jumps"></a>

## Phase 1 — Commit only accepted jumps

**Complete.** A blocked jump leaves the actor free to retry. At `959052e`
the spatial motor spent a jump and fired its start event before the host
accepted any travel. A settings-only side-view actor could spend a second
jump on the upward motion left from the first.

### What counts as a launch

[Spatial Jump](../../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Jump.cs)
stages the proposal on the motor. Use `HasPendingLaunch` to check separation
from support. Finalization excludes accepted host travel, requires an airborne
result (Gas) and commits the launch before notifying observers. A rejected
proposal still advances an existing cooldown. Aborting discards the timer
step and proposal. A stale frame or clock lifetime cannot commit either.

- Both motors use [JumpAllowance](../../../src/Trailblazer/Navigation/Motor/Locomotion/Jump/JumpAllowance.cs)
  to require positive travel beyond the unassisted ascent. One fixed-point
  increment suffices. Carrier lift, slope correction and lateral motion alone
  do not. A horizontal climb detach requires extra outward travel and grants
  no hold. A rejected detach preserves a valid grip.
- [Side-view speed resets](../../site/guides/Navigator.md#tune-side-view-jumps)
  still precede gravity. At 16 Hz, gravity 16 and speed 4, accepting only
  2/16 of the requested second 3/16 step preserves the second launch. Tuned
  impulses retain their own timing. Top-down has no vertical jump.
- [Spatial hosts](../../site/guides/NavMotor.md#retry-a-blocked-jump) supply the
  accepted part of any external displacement. Since [Phase 4](#phase-4--carry-momentum-through-takeoff)
  the motor includes the last attached step even on a proposed jump.
- [Gravitas](../../site/guides/Gravitas.md#jump-under-a-low-ceiling) checks foot
  separation even within probe range. On clipped axes it credits known
  external motion first, bounded by actual travel. An unreported push cannot
  be identified from the pose alone.

### Verification

The [motor tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/JumpLocomotion.Tests.cs)
cover retry, abort, cooldown, ceiling interruption, landing and restore.
At 32 Hz with gravity 8, speed 4 and extra height 1, tap and eight held steps
still peak at 17/16 and 33/16. The [shared physics batch](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.AcceptedMotion.Tests.cs)
restores a blocked actor and an airborne one, clears the ceiling and compares
the retry against uninterrupted motion. A start callback cannot simulate or
commit again. A throwing observer leaves the accepted frame closed.
See [migration](../../MIGRATION.md#commit-jumps-after-resolving-motion) for
rebuild and replay guidance.

Windows and Linux passed Release and ReleaseLean with local LSF sources.
Per OS, 4,411 Release and 4,248 Lean tests passed. Both assemblies met the
100% line, branch and executable-method gates. DocFX built without warnings
and the assembled site passed link and anchor checks.

The first pass slowed walking. Passing the 152-byte `TrekRequest` by
read-only reference and skipping admission when no jump was requested
removed that cost.

Standalone motor timings include context simulation, preparation, commit
and late simulation. The table shows the range of two CPU medians in
**ns per frame** against `959052e` on WSL Linux (.NET 10 Release, tiering
off). Each pinned CPU ran eight processes per revision, alternating revision
and scenario order, with 131,072 measured frames per run after warmup.
All measured loops allocated **0 B**.

| Workload | Baseline | Phase 1 |
| --- | ---: | ---: |
| Spatial walk at 8 units/s | 1,622–1,637 | 1,521–1,539 |
| Spatial tap every 64 frames | 1,148–1,159 | 1,037–1,053 |
| Spatial hold every 64 frames | 1,148–1,150 | 1,021–1,052 |
| Side-view settings | 876–888 | 877–880 |
| Side-view matched impulse | 914 | 906–907 |
| Side-view tuned hold | 1,006–1,018 | 1,001–1,005 |

The [planar controls](benchmark-signal-evidence.md#trb-benchmark-017---settings-only-jump-cost)
retained their traces. Their small timing differences varied across runs.

## Phase 2 — Share environmental forces

**Complete.** Each context publishes its own
[gravity and ordinary fall speed](../../site/guides/Gravity.md) at the start of
`Simulate()`. The [world record](../../../src/Trailblazer/Navigation/Motor/Locomotion/Forces/WorldForces.cs)
keeps current and queued settings. Reset restores about 9.8 units/s² and
53 units/s in that world. Top-down never integrates vertical gravity.

### What the actor inherits

Both handlers use [LocomotionForces](../../../src/Trailblazer/Navigation/Motor/Locomotion/Forces/LocomotionForces.cs).
An actor can pin gravity and fall speed independently. A null limit means
uncapped, zero stops ordinary descent and negative values throw. Clear an
override to inherit again. Changing the profile keeps the overrides.
Prepared motion locks actor edits through commit or abort.

The [two-world test](../../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/Forces/LocomotionForces.Tests.cs)
reverses actor order at 16 Hz. At gravity 16 and limit 3, both motors give
the scout speeds 1, 2, 3, 3 and the uncapped diver 1, 2, 3, 4. The other
world's scout reaches 2 under gravity 8. Lowering the first limit to 2 and
clearing the diver's override gives 2, 2 and 2½ on step five.

### Accepted motion and replay

- Both motors use [FallSpeed](../../../src/Trailblazer/Navigation/Motor/Locomotion/Fall/FallSpeed.cs)
  after held input. Keep planar fused rounding and spatial step rounding.
  Full acceptance retains integrated speed even when travel rounds to zero.
  Halving a 1/16 fall without support yields speed 1½ on the next step,
  including after restore. A blocked descent clears braking. Grounding,
  carrier motion and explicit host pushes retain their own evidence.
- Fall controls braking and reporting. Gravity and its ordinary cap still
  apply when Fall is disabled. An unrepresentable uncapped fall rejects
  preparation. Phase 7 moves release observers after acceptance.
- Restore the clock and environment before actors. JSON and MemoryPack
  preserve inherited, pinned and uncapped choices. The
  [Gravitas tests](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Forces.Tests.cs)
  check gravity once per actor across restore in separate physics worlds.
  See [migration](../../MIGRATION.md#check-falling-speed-and-replay) for
  settings factories, changed defaults and snapshot requirements.

### Phase 2 verification

On both Windows and Linux (WSL), 4,420 Release and 4,253 ReleaseLean tests
passed per OS with local LSF sources. Both assemblies met the 100% line,
branch and executable-method gates. All four planar frame scenarios passed
a dry run in each Windows profile. The guide example reproduced all 15
steps in both profiles. DocFX built without warnings and the assembled
Pages check passed for 509 pages and 36 required files.

### Full-frame comparison

Compared with `3233abf` on WSL Linux, .NET 10 Release, local LSF sources,
tiering off. Each pinned CPU ran eight processes per revision, alternating
order. Timing included simulation through late simulation after warmup. Each
fall run used 4,096 cycles of 32 accepted steps and one stationary landing
at 16 Hz, gravity 16, limit 3. Each cycle descended 93/16 units. The Phase 1
controls used 131,072 frames. All traces matched and allocated **0 B** in
the measured loops.

| Workload | Baseline CPU 2 / 3 (ns per frame) | Phase 2 CPU 2 / 3 |
| --- | ---: | ---: |
| Side-view fall | 859 / 866 | 837 / 839 |
| Spatial fall | 950 / 958 | 954 / 952 |
| Spatial walk | 1,502 / 1,507 | 1,483 / 1,487 |
| Spatial tap | 1,023 / 1,028 | 1,025 / 1,026 |
| Spatial hold | 999 / 1,005 | 1,001 / 1,002 |
| Side-view settings | 859 / 855 | 864 / 854 |
| Side-view matched impulse | 878 / 884 | 895 / 882 |
| Side-view tuned hold | 988 / 952 | 993 / 990 |

The initial spatial fall cost prompted reuse of the validated world and
passing traversal conditions by reference. Final spatial fall differences
were under 1%. [TRB-Benchmark-021](../benchmark-signal-hardening-backlog.md#trb-benchmark-021---isolate-tuned-side-view-jump-time)
tracks the smaller, variable tuned Jump signal.

## Phase 3 — Separate jump input from actor state

**Complete.** A spatial press requests a launch. A hold extends one the
host already accepted. At `35deb45` a held button could spend both jumps,
a press at the apex could add a launch and removing Jump could refund it.

- [Direct motors](../../site/guides/Gravity.md#jump-height-and-held-input) and
  [Navigators](../../site/guides/Navigator.md#manual-input) use separate inputs.
  Affordability and capability govern new launches. Blocking ascent ends
  the hold even without a ceiling sample. Abort discards a proposed release.
- Both handlers use the same [actor allowance](../../../src/Trailblazer/Navigation/Motor/Locomotion/Jump/JumpAllowance.cs).
  Extra airborne launches require positive accepted ascent after a launch.
  Exhaustion or crossing into descent starts a positive cooldown, even
  without Fall reporting. Landing restores launches without cancelling
  an active timer. Top-down has no vertical jump.
- Spatial height still derives speed from gravity. Tuned side-view Jump
  starts from speed. Both capture the hold window at launch. Replacing
  enabled Jump with enabled Jump preserves the window and cooldown.
  Removing or disabling Jump clears both and keeps the spent count.
- [Lifetime tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/JumpLifetime.Tests.cs)
  cover replacement, removal, retry and rejected restores. The spatial
  handler now requires the count even without Jump. Installed Jump records
  require schema 2. See [migration](../../MIGRATION.md#separate-spatial-jump-presses-from-holds)
  before rebuilding callers or resuming a replay.

### Phase 3 verification

On both Windows and Linux (WSL), 4,441 Release and 4,270 ReleaseLean tests
passed per OS with local LSF sources. Both assemblies met the 100% line,
branch and executable-method gates. DocFX built without warnings and
Pages validation checked 509 rendered pages and 36 required files.

The guide's 16 Hz example gives upward speeds of 4, 3½, 7½ and 8 for hold,
release, press and both after takeoff. Only the last two spend another
launch. The [Gravitas batch](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.AirborneTraversal.Tests.cs)
checks one and two presses through collision resolution. The
[Navigator replay](../../../tests/Trailblazer.Tests/Navigation/Navigator/NavigatorSerialization.Tests.cs)
checks the next step after restore.

Compared with `35deb45` using the Phase 1 workload and local sources on
WSL Linux, .NET 10 Release, tiering off. Each pinned CPU ran eight processes
per revision in alternating order, 131,072 frames per case after warmup.
All six traces matched. Spatial taps and eight held steps still peaked at
17/16 and 33/16. Measured loops allocated **0 B**.

| Workload | Baseline CPU 2 / 3 (ns per frame) | Phase 3 CPU 2 / 3 |
| --- | ---: | ---: |
| Spatial walk | 1,552 / 1,531 | 1,520 / 1,510 |
| Spatial tap | 1,050 / 1,026 | 1,047 / 1,082 |
| Spatial hold | 1,020 / 1,015 | 1,022 / 1,027 |
| Side-view settings | 879 / 872 | 868 / 869 |
| Side-view matched impulse | 906 / 899 | 904 / 888 |
| Side-view tuned hold | 1,015 / 1,001 | 1,000 / 1,006 |

Spatial tap timing changed by −0.26% and +5.53% in this comparison.
[The longer tap-only run](../benchmark-signal-hardening-backlog.md#trb-benchmark-022---spatial-tap-timing)
did not reproduce the slowdown. The separate tuned side-view comparison
against Phase 1 remains open under TRB-Benchmark-021.

## Phase 4 — Carry momentum through takeoff

**Complete.** At `1573432` a jump proposal skipped the last attached step.
Clearing the contact then discarded the sampled velocity before transfer.
At 32 Hz on a platform moving at 4 units/s, that lost 33 steps of ⅛ unit
from takeoff through landing.

- The [spatial motor](../../site/guides/NavMotor.md#leaving-the-platform)
  carries the rider once on the launch step. A blocked rider stays on
  the deck without spending a jump. Aborting preserves the anchor history.
  The previous carrier's hold and speed cannot follow a new ID.
- `InitTransfer` gives Move the initial speed. `PermaTransfer` keeps
  horizontal speed on Platform. The motor includes it in locomotion
  until landing, water, flight, climbing or another accepted launch.
  Keep Platform installed to preserve drift through retuning. Replacement,
  disablement or a velocity override clears it.
- Both dimensions use [MotionAcceptance](../../../src/Trailblazer/Navigation/Motor/Locomotion/MotionAcceptance.cs)
  to scale independent velocity contributions on clipped axes. Spatial
  riders also inherit speed on a walk off the edge and can take accepted
  vertical lift into the first airborne step. Side-view transfers X on
  a native jump. Top-down has no vertical departure.
- [Gravitas](../../site/guides/Gravitas.md#contacts-and-moving-platforms)
  accepts an explicit rider policy. The [shared batch](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.PlatformReplay.Tests.cs)
  resolves a blocked and a free rider together, then replays the airborne
  trace without a carrier. The [motor tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/PlatformDeparture.Tests.cs)
  cover steering, clipping, rotation, carrier replacement, rate changes,
  missing records and coincident targets. See [migration](../../MIGRATION.md#carry-platform-motion-through-takeoff)
  for host input and save changes.

### Phase 4 verification

Windows and Linux (WSL) each passed 4,473 Release and 4,300 ReleaseLean
tests using local LSF sources. Both assemblies met the 100% line, branch
and executable-method gates. The ferry example reproduced both steps in
both profiles. DocFX built without warnings and Pages validation checked
510 rendered pages and 36 required files.

Compared with `1573432` on WSL Linux, .NET 10 Release with local sources
and tiering off. Eight processes per pinned CPU and revision alternated
revision and case order. Each measured 131,072 frames from simulation
through late simulation after warmup. The Phase 3 controls keep their
original inputs. The rider tests use 32 Hz, gravity 8 and a carrier moving
at 4 units/s. In each 64-frame departure cycle the actor jumps at frame 0,
lands at 32 and reattaches at 37. Carry resumes at 39. The attached control
rides continuously. The probe checks every step of a cycle and compares
vertical motion, contact and the unaffected traces with the baseline.

For a repeat, use a disposable .NET 10 driver with the inputs above.
Run `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 2048 ride depart`
and repeat on CPU 3. Warm up 64 cycles. Count one launch per departure
cycle and require 58 horizontal steps of ⅛ unit, up from 25. Each ride
cycle has 64. All eight measured loops allocated **0 B**.

| Workload | Baseline CPU 2 / 3 (ns per frame) | Phase 4 CPU 2 / 3 |
| --- | ---: | ---: |
| Continuous ride | 2,243 / 2,239 | 2,174 / 2,181 |
| Departure cycle | 1,540 / 1,546 | 1,550 / 1,548 |
| Spatial walk | 1,584 / 1,540 | 1,499 / 1,495 |
| Spatial tap | 1,068 / 1,080 | 1,014 / 1,024 |
| Spatial hold | 1,058 / 1,050 | 1,014 / 986 |
| Side-view settings | 882 / 883 | 884 / 886 |
| Side-view matched impulse | 917 / 913 | 914 / 914 |
| Side-view tuned hold | 1,021 / 1,014 | 1,022 / 1,026 |

Earlier comparisons ranged from about 2% to 10% slower on departures.
Reusing the transformed attachment point and skipping contact refresh
during detached drift brought median differences to +0.65% and +0.14%
(paired changes −0.22% and +0.52%). The corrected cycle does more travel.
Continuous riding improved by 3.1% and 2.6%. Recheck with separately
timed attached and detached steps if repeated runs slow on both CPUs.
The planar controls varied across runs. [TRB-Benchmark-021](../benchmark-signal-hardening-backlog.md#trb-benchmark-021---isolate-tuned-side-view-jump-time)
still tracks the earlier tuned jump signal.

## Phase 5 — Enter water and breach the surface

**Complete.** At `f41e972` an accepted velocity of (4, −4, 2) became zero
on spatial entry. Even a disabled Water module or a root one raw unit
underwater could propose a breach. A still-wet partial rise retained
1.66 units/s from an unconfirmed launch. The
[regressions](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/WaterEntry.Tests.cs)
cover the next stroke, retry and restore.

### What carries into the next stroke

- [Water entry](../../site/guides/Gravity.md#liquid-and-buoyancy) keeps all
  reconciled spatial Move axes. Targeted cleanup on commit or pre-step sync
  ends competing modes without erasing speed or refunding cooldown. Separate
  platform drift ends on immersion. Planar entry uses accepted world travel.
  Top-down now brakes gradually even when entry exceeds swim speed. Enabled
  Water owns passive braking in all modes.
- [Breach](../../site/guides/Navigator.md#breach-the-surface-in-3d) needs a wet
  root at or above the waterline, permission and accepted ascent into Gas.
  Side-view uses the center and explicit dry evidence. Both use
  `JumpAllowance` for ascent and `WaterControl` to discard excess speed on
  rejection. Top-down has no vertical launch.
- [Retuning](../../site/guides/NavMotor.md#liquid) preserves wet speed and
  compatible exposure, including direct handler edits. Preparation can show
  swim intent for facing. Abort restores the prior mode until motion is
  accepted. Direct loading of Water, Jump or Platform cannot change a
  prepared proposal. The record layout stays unchanged.
- [Gravitas](../../site/guides/Gravitas.md#resolve-a-swimmer-under-a-ceiling)
  samples a host pool at the resolved root. The shared batch tests accept
  one swimmer and clip another, then retry after JSON or MemoryPack restore.
  A failed lookup can retry before publishing the pose.

### Phase 5 verification

Windows and Linux (WSL) each passed 4,504 Release and 4,327 ReleaseLean
tests with local LSF sources. Both assemblies reached 100% reported
line, branch and executable-method coverage in every run. The Navigator
and Gravitas examples compiled in both profiles. DocFX built without
warnings. Pages validation checked 510 rendered pages and 36 required
files. The pool lookup fits the 390 px and 1,280 px guide previews.

Compared complete motor frames against `f41e972` on WSL Linux, .NET 10
Release with local LSF sources. Alternate revision and case order for
eight process pairs per CPU. Warm up 64 cycles and time 2,048 cycles
of 64 frames from `Simulate` through `LateSimulate`. For a disposable
driver use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 2048 enter steady turned yaw accept blocked wet`
and repeat on CPU 3. All 16 cases, including the six Phase 3 controls
and three planar water cases, measured **0 B**.

At 32 Hz use gravity 8, swim speed 2 on both axes, acceleration 8,
neutral buoyancy and no drag. Swim right with identity rotation, then
repeat at 180° and 90° yaw. Match the straight swim in both planar
modes. For entry alternate dry and wet steps at ground speed 8. The
first stroke travels 31/128 unit instead of 1/128. With base jump height
1, press at the start of each cycle and accept the rise until re-entry
on step 24. For a blocked exit press every step while moving right and
hold height fixed. For a partial exit swim up, press every other step,
accept 1/16 unit and keep the surface at the root, then hold height.
The next proposal rises 1/64 unit, matching side-view.

| Median ns per frame | Baseline CPU 2 / 3 | Phase 5 CPU 2 / 3 |
| --- | ---: | ---: |
| Entry and first stroke | 1,850 / 1,871 | 1,353 / 1,365 |
| Steady swim | 1,417 / 1,410 | 1,038 / 1,029 |
| 180° yaw | 1,358 / 1,389 | 1,364 / 1,370 |
| 90° yaw | 1,414 / 1,385 | 1,400 / 1,396 |
| Accepted breach and re-entry | 981 / 996 | 990 / 975 |
| Blocked breach | 1,547 / 1,564 | 1,169 / 1,187 |
| Partial exit | 1,670 / 1,629 | 1,291 / 1,297 |
| Top-down swim | 996 / 1,029 | 961 / 978 |
| Side-view swim | 1,028 / 1,035 | 1,025 / 1,049 |
| Side-view partial exit | 1,370 / 1,388 | 1,344 / 1,369 |

Skipping identity transforms sped up straight swimming. A 9–11% slowdown
at 180° disappeared after reusing the encoded rotation and simplifying
unit input with equal speed limits. With default water tuning, six more
pairs per CPU matched the original traces and saved 25–27% on straight
swimming. The smaller 90° difference is tracked in
[TRB-Benchmark-024](../benchmark-signal-hardening-backlog.md#trb-benchmark-024---check-swim-cost-at-a-quarter-turn).

## Phase 6 — Commit flight changes

**Complete.** At `716b3b4` a discarded flight step erased a fall, shortened
the next held jump step from ¼ to 7/32 unit and exposed flight before the
host accepted it. [Standalone tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/FlightCommit.Tests.cs)
compare the denied retry with an actor that never tried to fly.

- [Spatial flight](../../site/guides/NavMotor.md#controlled-flight) now follows
  the planar prepare and commit boundary. `HasPendingFlight` replaces the
  eager mode change during steering, approach and support checks. Finalizing
  in Gas publishes flight and ends the fall or hold without refunding a jump.
  An accepted hover can have zero displacement. Abort keeps the prior mode.
- [Navigator](../../site/guides/Navigator.md#recognize-a-flight-change-in-3d)
  faces the proposed direction immediately. Hosts read `IsFlying` after
  commit. A pre-step sync can end flight. Immediate sync during resolution
  rejects before changing the contact. Phase 7 extends the same commitment rule to grips.
- Both vertical modes use `FlightControl` for ascent, descent and gravity
  compensation. Neither treats a floor correction as takeoff speed. Spatial
  steering still uses the actor's local axes and trek rate. Top-down uses a
  planar speed limit and has no vertical support test.
- [Gravitas](../../site/guides/Gravitas.md#fly-clear-of-a-nearby-floor) resolves
  a ceiling-clipped takeoff beside an identical host lift. Only the actor
  separating under its own power leaves support. The test restores the
  clipped flyer and withdraws permission on the next step.
- Compatible profiles and direct slot edits keep committed flight and Move
  velocity. JSON and MemoryPack restore the accepted state. The proposal
  needs no new record. See [migration](../../MIGRATION.md#commit-flight-after-resolving-motion).
  Landing ends airborne braking even on a steep ramp. Failed landing or
  fall-stop observers no longer leave a completed fall blocking a jump.

### Phase 6 verification

Windows and Linux (WSL) each passed 4,518 Release and 4,339 ReleaseLean
tests with local LSF sources. Core and Gravitas reached 100% reported
line, branch and executable-method coverage in all four runs. DocFX
built without warnings. Pages validation checked 510 rendered pages and
36 required files. The updated guides and motor reference fit both
390 px and 1,280 px previews.

Compared full steps against `716b3b4` on WSL Linux, .NET 10 Release with
local LSF sources. Use a disposable motor driver in Gas at 32 Hz with
gravity 8, default Fly tuning, Fast rightward input and full acceptance.
Repeat with 180° yaw and hover with stationary input. Alternate the request
or `CanFly` on odd frames to get 32 flight steps per 64-frame cycle. For
denial hold `CanFly` off. Reuse the Phase 5 walk, hold and swim controls.

Run `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 2048 fly hover toggle deny loss turned`
and repeat on CPU 3. Warm 64 cycles, then time 2,048 cycles from
`Simulate` through `LateSimulate`. Eight process pairs per CPU alternated
revision and case order. All nine loops measured **0 B** and matched
their baseline traces. These workloads exclude the corrected landings
and aborts. Flight now skips ordinary steering and the identity rotation
path avoids two transforms.

| Median ns per frame | Baseline CPU 2 / 3 | Phase 6 CPU 2 / 3 |
| --- | ---: | ---: |
| Straight flight | 1,456 / 1,441 | 1,007 / 1,007 |
| Hover | 967 / 945 | 890 / 907 |
| Alternating request | 1,249 / 1,251 | 1,010 / 1,044 |
| Alternating permission | 1,250 / 1,236 | 1,028 / 1,059 |
| Denied | 1,174 / 1,138 | 1,110 / 1,137 |
| 180° yaw | 1,447 / 1,416 | 1,374 / 1,394 |
| Walk | 1,157 / 1,153 | 1,113 / 1,134 |
| Held jump | 1,013 / 1,005 | 1,012 / 1,023 |
| Swim | 1,056 / 1,043 | 1,040 / 1,025 |

Held jump varied by CPU with overlapping ranges. Paired median changes
were +1.25% and −0.06%. Recheck the control if a slowdown repeats across
both CPUs after a change to flight admission or jump timing.

## Phase 7 — Validate grips and mantle exits

**Complete.** On `bde6a7d`, aborting a grab ended flight, a ladder ID
admitted a ledge and either early ground or unsupported proximity completed
a mantle. The four [standalone regressions](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/GripCommit.Tests.cs)
failed on that revision.

- Bind a resolver per actor. `HasPendingClimb` controls steering and facing.
  Commit publishes the grip before notifying observers. An aborted grab
  preserves flight, and an aborted release on a steep shelf leaves Slide off.
  A throwing start observer cannot reopen a committed step. An accepted
  detach releases once. A blocked detach retains a valid grip.
- Both motors use `ClimbControl` for grip identity and the speed limit.
  Accepted forward movement now builds speed up to the configured maximum.
  At 32 Hz the default spatial ladder accelerates through ¼, ½, ¾ and 1
  unit/s. Previously each step restarted at ¼. A blocked step restarts
  acceleration. Spatial hosts decide initial reach. Named grips may move
  and rotate. Anonymous grips check distance and axes. Side-view keeps its
  finite segment and explicit ID.
- [Renew clearance](../../site/guides/NavMotor.md#retry-a-blocked-ledge)
  to the same root on every mantle step. Optional validation now runs
  before travel, including on Solid. Ordinary climb gravity and foot
  steering cannot divert the cleared step. [Navigator](../../site/guides/Navigator.md#grab-a-ledge-in-3d)
  takes contact at the accepted pose. An early shelf cannot carry the
  climber. A [Gravitas pair](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.LadderAcceptance.Tests.cs)
  stays attached through a clipped step and an unsupported arrival, then
  exits once each with walkable support at the target.
- Compatible retuning retains the accepted grip and mantle. Bind the new
  resolver before continuing. JSON and MemoryPack require the spatial
  lifetime. [Rebuild and regenerate affected records](../../MIGRATION.md#commit-spatial-grips-and-renew-mantle-clearance).
  Restore the same host generations. An incomplete mantle rejects before
  changing the live actor or module.

### Phase 7 verification

Windows and Linux (WSL) each passed 4,538 Release and 4,356 ReleaseLean
tests with local LSF sources. Core and Gravitas reached 100% reported
line, branch and executable-method coverage in all four runs. DocFX built
without warnings. Pages checked 510 rendered pages and 36 required files.
The updated guides and motor reference fit 390 px and 1,280 px previews.

Compared complete frames to `bde6a7d` on WSL Linux with .NET 10.0.7 Release
and local siblings. Use a disposable standalone driver at 32 Hz, gravity 8,
speed 1, acceleration 32 and tolerance 1/64. In Gas, follow the root with an
Up axis and Backward normal. Hold Fast upward input with ladder ID 7, then
repeat anonymously. For release, alternate four attached and four released
steps. For the ledge, grab at rest, block one rise, accept two half steps
of 1/64 and four full steps of 1/32. Renew the target and approve validation.
Report walkable support only at +5/32. Expect one mantle start and one stop.

Use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 2048 named anonymous release ledge`
and repeat on CPU 3 with the Phase 6 controls. Warm 64 cycles of 64 frames.
Time 2,048 cycles from `Simulate` through `LateSimulate` in eight alternating
process pairs per CPU. The seven matched traces measured **0 B**. These
cases use equivalent motion and exclude the corrected acceleration and
aborts. The vertical ladder avoids constructing lateral axes. Anonymous
grips compare projections directly.

| Median ns per frame | Baseline CPU 2 / 3 | Phase 7 CPU 2 / 3 |
| --- | ---: | ---: |
| Named ladder | 1,221 / 1,233 | 1,046 / 1,054 |
| Anonymous ladder | 1,373 / 1,395 | 1,068 / 1,078 |
| Grab and release | 1,127 / 1,136 | 1,035 / 1,027 |
| Clipped mantle | 1,333 / 1,338 | 1,296 / 1,301 |
| Flight | 1,021 / 1,017 | 986 / 976 |
| Held jump | 1,044 / 1,042 | 995 / 992 |
| Walk | 1,135 / 1,131 | 1,004 / 1,002 |

The clipped mantle ranges overlapped. Keep that case as a correctness
and allocation control. The first walking results were inconclusive.
After keeping slide selection local during a proposed grip release, a
longer walk-only comparison (14 pairs per CPU, 4,096 cycles) showed
3.3–3.8% slower frames. `TransitState.Apply` now uses zero slope directly
for an exact unit-up support normal on landings and ordinary steps.
Every incline still uses `Vector3d.Angle`. The table shows the final rerun.
Repeat the flat walk alongside a ramp if support classification changes.

## Phase 8 — Complete guided actions

**Complete.** At `509db6a3`, spatial A* called a valid action hold stale.
Both algorithms also let a spatial Navigator complete a clipped takeoff
or a blocked Gravitas ladder. Follow a [takeoff through retry](../../site/guides/Transitions.md#guide-completion).

### Who confirms arrival

- [Direct leases](../../site/guides/PathGuides.md#transition-barrier) remain
  host-controlled. One A* advance path now serves all three modes. It
  returns `Pending` at a live action. Flow sampling at the source returns
  the same instruction with `Success`. Copies share one cursor. Separate
  acquisitions keep independent stamps even on a shared payload.
- [Navigator](../../site/guides/Navigator.md#pending-transition) commits the
  exact exit foot and medium before completion. A voxel match can be early.
  A cell lookup can be unavailable. The actor and committed cell use the
  same contact snapshot even when a motor callback reports the next contact.
  Solid shares the motor's walkable mantle test. Gas and Liquid require the
  profile capability and current permission from Fly or Water. Hosts can
  supply the trajectory without engaging either module for propulsion.
- A rejected landing leaves the instruction and source route medium intact.
  Restore permission or commit a corrected landing. A valid completion
  advances the lease once, updates steering and applies the exit hint.
  Stale dependencies take precedence over retry. Capacity pressure can
  defer validation without consuming the action.
- [Restore](../../site/guides/Serialization.md#pending-actions) clears the hold
  and its arrival evidence. Spatial guidance resumes from the recorded
  physical medium, even after a clipped takeoff. Planar guidance keeps
  its source medium until completion. No wire change.

### Phase 8 verification

[Lease tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationTransitionGuideTests.cs)
cover copied, foreign, duplicate, invalidated and disposed actions.
[Navigator tests](../../../tests/Trailblazer.Tests/Navigation/Navigator/Navigator.Tests.cs)
exercise scheduled holds, callbacks and publication pressure. The
[takeoff and shoreline cases](../../../tests/Trailblazer.Tests/Navigation/NavigationTransitionSimulationTests.cs)
check open frames, support, permissions, occupancy and save boundaries.
The [Gravitas ladder](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.LadderAcceptance.Tests.cs)
checks blocked travel in the shared physics step.

With `UseLocalLsfStack=true`, Windows and WSL Linux built both targets
without warnings. Per OS, Release passed 4,355 core and 203 adapter tests.
ReleaseLean passed 4,187 and 185. Both assemblies passed the raw 100% line,
branch and executable-method gates in every lane. The two new or expanded
Navigator checks scored 16 (completion) and 22 (admission). Shared support
reduced `NavMotor.CommitClimb` from 24 to 20. See the
[complexity register](../../complexity-exceptions.md).
DocFX passed with warnings as errors. Pages validation checked 510 pages
and 36 required files. The changed guides and Navigator API fit 390 px and
1,280 px previews.

### Phase 8 timing

Compare with `509db6a3` using a disposable .NET 10 Release driver on WSL
with local siblings. Run
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 4096 AStar FlowField`
and repeat on CPU 3. Alternate build and algorithm order across eight
process pairs per CPU. Warm each workload 512 times.

At 32 Hz use a 3×3×1 unit grid, Solid cells (1,0,0) and (1,2,0), two
Climb links requesting climb, ladder 41, Up support and a body of radius
¼, height ½ and root offset ¼. Alternate directions with arrival radius ⅛
and the [ladder budget](../../../tests/Trailblazer.Tests/Navigation/NavigationLadderAcceptanceTests.cs).
For direct leases, acquire, poll a copy eight times, complete, reject a
duplicate and dispose. For Navigator time `Simulate` through `LateSimulate`
including the request. Accept the whole move or interpolate at j/7 for
j = 0…7. Complete once at the exit and check occupancy. Also hold stationary
at the lower foot and poll a copied side-view ladder eight times per batch.

The accepted traces matched. All ten workloads measured **0 B** after
warmup. Times are medians in ns per frame, per direct lease cycle or per
individual side-view poll.

| Workload | Baseline CPU 2 / 3 | Phase 8 CPU 2 / 3 |
| --- | ---: | ---: |
| A* direct | 13,021 / 12,988 | 12,717 / 12,719 |
| Flow direct | 19,937 / 20,434 | 20,162 / 19,831 |
| A* one frame | 17,306 / 17,371 | 17,350 / 17,595 |
| Flow one frame | 24,833 / 24,948 | 25,160 / 24,998 |
| A* eight frames | 4,714 / 4,692 | 4,671 / 4,766 |
| Flow eight frames | 5,419 / 5,447 | 5,396 / 5,410 |
| A* hold | 2,266 / 2,274 | 2,256 / 2,258 |
| Flow hold | 1,950 / 1,923 | 1,963 / 1,936 |
| A* side-view poll | 120 / 119 | 119 / 118 |
| Flow side-view poll | 118 / 122 | 121 / 119 |

Ranges overlapped throughout. Earlier runs showed up to 4% slower Flow
cases. Reusing the accepted foot across motor and action checks avoided
recomputing it. In the final run paired medians for one-frame actions
were 0.9–1.1% slower. The eight-frame and stationary controls varied in
both directions. Recheck a burst of one-frame exits separately from
acquisition if the host sees a frame-budget issue.

## Phase 9 — Align motor inputs and physical conditions

**Complete.** Start with [the two host loops](../../site/guides/NavMotor.md#choose-a-frame-owner)
and [the migration steps](../../MIGRATION.md#update-motor-calls-and-swimming-rates).
Both entry points use the same motor implementation. Choose one frame owner per actor.

| Host task | Planar | Spatial |
| --- | --- | --- |
| Describe intent | Immutable `TrekRequest2D` for this step | `TrekRequest` retains rate, facing and held permissions across guided steps |
| Resolve motion | Absolute `NavigationMotionRequest2D.Target` | Displacements and rotation from `TryTraversal` |
| Commit evidence | `NavigationMotionResult2D` pairs accepted pose with `TrekCondition2D` | Accepted transform, external travel and `TrekCondition` |
| Inspect the motor | `Navigator2D.Motor.Handler` | `Navigator.Motor!.Handler` after initialization |

- The two Trek pairs live under Motor. Existing pose, settings and contact
  types retain their imports. Planar input carries no duplicate origin.
  Omit Move to follow a guide, send zero to take manual control. Spatial
  input stays mutable because the controller updates its origin and clears
  transient edges separately from persistent intent.
- `TrekRate` scales requested speed once, before acceleration. Planar Fast
  preserves the previous default. A half stick at Moderate requests a
  quarter of maximum. Passive buoyancy, platform carry and gravity remain.
  A stationary grip can hold while an active mantle keeps its exit.
- A [wet floor](../../../tests/Trailblazer.Tests/Navigation/Motor/Trek/TrekCondition2D.Tests.cs)
  can coexist with liquid control. Unsampled water differs from dry.
  Unavailable support differs from an observed miss. Top-down has no vertical
  probe. Spatial Gravitas already reports probe status separately from its
  active medium. Keep its native ceiling and platform evidence.
- A [controller-owned motor](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Contracts.cs)
  rejects direct preparation, commit, abort, refresh and population.
  Replace planar profiles through the controller between frames. Spatial
  profile changes require closed traversal. Restore the validated spatial
  record into the same motor, preserving handler, state and subscriptions.
  No record shape changed.

### Phase 9 verification

At `83fadd76` direct calls could bypass controller ownership. Regression
tests also caught a spatial swimmer rising 1/8 unit at 16 Hz at both
Stationary and Moderate. The [rate test](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/WaterEntry.Tests.cs)
now expects zero and 1/16. The backward speed query returned one for a
stationary actor with a reverse limit of one. It now reports zero for a
stationary or unknown rate.

Windows and Linux (WSL) with local sibling sources each passed 4,372 core
and 203 Gravitas tests in Release, 4,203 and 185 in ReleaseLean. Both
assemblies reported full line, branch and executable-method coverage in
all four runs. DocFX built without warnings. The assembled site passed
514 rendered page and 36 required file checks. Reviewed the guides and
new API pages at 390 and 1,280 pixels.

### Phase 9 timing

Compared with `83fadd76` on WSL .NET 10 Release with local siblings.
All 344 sampled frames matched at default planar rate and spatial Fast,
including proposed and accepted motion. Request and result stayed at 136
and 168 bytes on x64. Warm movement allocated **0 B per frame**.
Measure acquisition separately. A* still used 1,840 B and Flow 1,808 B
per alternating solid request. See [the acquisition breakdown](benchmark-signal-evidence.md#trb-benchmark-015---separate-guided-ladder-acquisition-and-action-allocations).

Recreate with temporary console drivers using
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll` and the arguments
below. Repeat on CPU 3. Alternate build and case order. Time complete
steps from context simulation through late simulation. The table shows
median ns per frame on CPU 2 / 3 with overlapping ranges in each pair.

- Planar, six process pairs per CPU. Run `8192 Side Top Swim Fly AStar FlowField`.
  Warm 512 eight-frame cycles at 16 Hz with gravity 16 and speed 4.
  Reverse half input every four frames. Reject the second step of each
  four and release on the third for ground. Use acceleration 256 for
  side-view flight and top-down swimming, zero drag and unit buoyancy.
  For each guide warm 64 then measure 256 alternating six-step legs on two
  level adjacent cells. Accept the anchor, block the next step, then take
  four quarter steps. Check arrival and committed cell.
- Spatial, eight process pairs per CPU. Run `131072 Air AirTuned Pool PoolTuned`.
  Warm 4,096 frames at 32 Hz with gravity 8. Steer right at identity
  rotation, allow flight and hold swimmers at surface Y zero. Compare
  defaults with Move fast and sideways speeds 8, zero drag, flight and
  swim speeds 2 including sideways swim, acceleration 8.

| Workload | Baseline CPU 2 / 3 | Phase 9 CPU 2 / 3 |
| --- | --- | --- |
| Side-view ground | 1,033 / 992 | 1,034 / 936 |
| Top-down ground | 998 / 966 | 1,003 / 921 |
| Side-view flight | 1,022 / 1,021 | 1,034 / 959 |
| Top-down swim | 1,078 / 1,065 | 1,141 / 1,056 |
| Side-view A* | 4,522 / 4,523 | 4,483 / 4,392 |
| Side-view Flow | 4,668 / 4,510 | 4,452 / 4,381 |
| Spatial flight | 997 / 983 | 1,008 / 983 |
| Tuned flight | 1,005 / 996 | 1,000 / 1,002 |
| Spatial swim | 1,032 / 1,055 | 1,087 / 1,084 |
| Tuned swim | 1,012 / 1,018 | 1,001 / 1,019 |

A first pass showed a 4–7% top-down swim difference in mixed runs.
Keeping Fast separate from the reduced-rate calculation avoided a profile
lookup. Default spatial swimming still varied more than tuned swimming.
Isolating each workload for 12 process pairs per CPU reversed the signal.
With `131072 Pool`, spatial medians went from 1,080 / 1,077 to 1,063 / 1,057 ns.
With `32768 Swim`, top-down went from 1,109 / 1,122 to 1,070 / 1,111 ns.
Ranges overlapped. Track the effect of workload order in [TRB-Benchmark-025](../benchmark-signal-hardening-backlog.md#trb-benchmark-025---isolate-default-swim-frame-time).

## Phase 10 — Publish committed transit state

**Complete.** Inspect the [accepted contact](../../site/guides/NavMotor.md#read-the-last-accepted-contact)
through either motor's `CurrentState`. A scout can touch a submerged floor
while swimming and still have a Solid action pending. The contact, the
active module and the guide each answer a different question.

- Both transit views live under Motor/Trek. The motor owns publication.
  Retain the view across steps or take a value snapshot with
  `ToTrekCondition()`. Only acceptance advances `PreviousState`. An explicit
  refresh corrects the current sample while preserving the prior one.
  A repeated spatial refresh at `e61ab2c9` previously erased the dry floor.
- Planar support, grounding, slope, immersion and carrier rebinding moved
  out of the handler. Modules still own grip, water exposure and jump
  continuation. Wet contact takes precedence even without Water. A dry
  top-down observation or unavailable support cannot establish Gas.
  [The adapter comparison](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs)
  follows a rising pool through a standalone motor and Gravitas.
- A spatial actor can hold a grip above a shelf without being grounded.
  Requiring released grips for the exit itself stalled both A* and Flow
  ladder tests. Keep the walkable landing check independent of the grip
  until completion releases the hint.
- Gravitas now preserves the spatial floor witness under water. A submerged
  `PermaLocked` deck previously carried a swimmer 1/4 unit after repeated
  sampling. [The deck regression](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/PlatformDeparture.Tests.cs)
  checks zero carry. A failed observer cannot advance published contact
  twice, even when the host must abort an open step.
- [Restore](../../site/guides/Serialization.md#restore-contact-history) preserves
  the spatial pair. Planar hosts sample fresh support and water after load.
  A matching next step reconstructs the same history. No schema change.
  See [migration](../../MIGRATION.md#read-contact-history-through-the-motor).

### Phase 10 verification

[Grip tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/GripCommit.Tests.cs)
cover a ladder over a moving deck. The actor remains grounded during the
proposal, receives no deck carry and retains the deck as the prior contact
once the grip commits.

Windows and Linux (WSL) with local sibling sources each passed 4,380 core
and 204 Gravitas tests in Release, 4,210 and 186 in ReleaseLean. Both
assemblies reported full line, branch and executable-method coverage in
each run. DocFX built without warnings. The assembled site passed 517
rendered page and 36 required file checks. Reviewed the guides and transit
API pages at 390 and 1,280 pixels.

### Phase 10 timing

Compared with `e61ab2c9` on WSL .NET 10 Release with local siblings.
All 360 sampled frames matched. Warm movement allocated **0 B per frame**.
Acquisition stayed at 1,840 B for A* and 1,808 B for Flow. Each planar
motor retains a live state object with one extra contact for history.

The first implementation slowed side-view movement about 10% on both
CPUs. The JIT emitted three bulk copies when publishing a sample.
Using Found for support presence, keeping a distinct water presence bit
and wrapping history only when read removed all three calls. On x64 the
contact now occupies 128 bytes, the result fell from 168 to 152 bytes
and the request stayed at 136 bytes.

Repeat the [Phase 9 controls](#phase-9-timing) with six alternating pairs
per CPU. Add `Shore` before AStar. Use the same half input and reversal,
accept X and hold Y at zero. For each four steps report surface water
over a floor, submerged without a floor, then two dry landings. Steer
with Swim on steps two and three. Median ns per frame on CPUs 2 / 3
follow. Ranges overlap throughout.

| Workload | Baseline CPU 2 / 3 | Phase 10 CPU 2 / 3 |
| --- | --- | --- |
| Side-view ground | 1,052 / 1,023 | 1,033 / 993 |
| Top-down ground | 1,030 / 1,046 | 1,031 / 1,001 |
| Side-view flight | 1,136 / 1,079 | 1,084 / 1,018 |
| Top-down swim | 1,207 / 1,175 | 1,164 / 1,118 |
| Shore | 1,195 / 1,170 | 1,161 / 1,131 |
| Side-view A* | 5,129 / 5,356 | 5,642 / 5,530 |
| Side-view Flow | 5,326 / 5,735 | 5,560 / 5,614 |
| Spatial flight | 1,034 / 1,002 | 1,052 / 1,018 |
| Tuned flight | 1,044 / 996 | 1,028 / 980 |
| Spatial swim | 1,101 / 1,060 | 1,092 / 1,105 |
| Tuned swim | 1,040 / 1,059 | 1,069 / 1,079 |

The A* increase reversed in [longer guide-only runs](../benchmark-signal-hardening-backlog.md#trb-benchmark-026---guided-contact-publication).
Keep the [swim controls](../benchmark-signal-hardening-backlog.md#trb-benchmark-025---isolate-default-swim-frame-time)
when comparing workload order. These timings establish no consistent speedup.

## Phase 11 — Notify hosts of committed movement

**Complete.** Subscribe on the actor's `motor.Events`. Standalone motors,
Navigators and Gravitas use the same [delivery order and recovery rules](../../site/guides/NavMotor.md#events).
`NavMotorEventsBase<TGrip>` shares the callback contract. Only the grip
snapshot needs a dimension-specific type. The motor compares accepted
states and hands one stack-local set of signals to its owner. No queue or
observer is shared between actors.

- [One blocked launch and one accepted launch](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Events.cs)
  prove actor isolation and retry. A landing on a moving deck used to leave
  an open traversal when an observer threw. The [deck regression](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/PlatformDeparture.Tests.cs)
  checks attachment, a closed frame and the next step's carry.
- Cell observers run first. A cell exception still permits motor delivery.
  Motor exceptions stop delivery and propagate. Both leave the actor ready
  for the next frame. A callback cannot reenter the frame or reset the actor.
- Active flight and swimming have start and stop signals. An interrupted
  mantle can slip and release without announcing a start. Replacing a
  profile or disabling a module reports control actually lost. Reset,
  explicit refresh, abort and load stay silent.
- [Spatial Fall](../../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/FallLocomotion.Tests.cs)
  uses accepted airborne speed and keeps a continuing drop across retuning.
  [Side-view Fall](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DFall.Tests.cs)
  keeps the origin through a blocked step and save/load. See
  [schema 13 and host migration](../../MIGRATION.md#observe-committed-motion-in-both-dimensions).

### Phase 11 verification

Windows and Linux (WSL) passed with local siblings. Release passed 4,405
core and 204 adapter tests. ReleaseLean passed 4,233 and 186. Both
assemblies reached 100% reported line, branch and executable-method
coverage in all four runs. DocFX, the assembled Pages check and desktop
and mobile previews passed. Independent review verified the fixes for
upward corrections, incomplete fall records and retuning mid-drop.

### Phase 11 timing

Compare `dffdc37f` and Phase 11 using a temporary standalone .NET 10
Release driver with local siblings on WSL. Time `Simulate` through
`LateSimulate` with a single timer after 4,096 warm steps. Run
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 65536 XYZWalk XYZJump SideWalk SideJump Pool PoolFlip`.
Repeat on CPU 3. Balance revision, listener and case order over eight groups
per CPU. Subscribe counters before warmup for jump and fall starts, stops
and landings or swim starts and stops. Repeat SideJump and XYZWalk with 64
actors sharing one clock, 128 warm frames and 2,048 timed frames.

At 16 Hz with gravity 16, walk right at speed 4 on level ground with spatial
acceleration 256. Jump in place every 16 steps with spatial base height 225/512 or side-view speed
15/4. Clip to the floor at zero. Each arc peaks at 36/64 and reports
35/64 from the first descending sample. Always immerse top-down swimmers,
reverse every eight steps at speed 4 with acceleration 256 and zero drag.
PoolFlip coasts for the last four steps of each eight.

All 384 sampled motion frames matched. Every timed run allocated 0 B on
the measuring thread. Medians below are ns per actor per frame on CPUs
2 / 3. The baseline and default columns have no listeners.

| Case | Baseline | Default | Subscribed |
| --- | --- | --- | --- |
| Spatial walk | 950 / 1,016 | 993 / 1,050 | 1,051 / 987 |
| Spatial jump | 1,011 / 1,037 | 1,001 / 1,027 | 1,040 / 981 |
| Side-view walk | 987 / 1,021 | 1,035 / 1,001 | 1,087 / 1,045 |
| Side-view jump | 973 / 967 | 987 / 1,021 | 1,079 / 1,058 |
| Pool | 1,075 / 1,132 | 1,084 / 1,129 | 1,152 / 1,104 |
| PoolFlip | 1,029 / 1,111 | 1,087 / 1,128 | 1,150 / 1,083 |
| 64 side-view jumps | 308 / 319 | 319 / 317 | 334 / 341 |
| 64 spatial walks | 342 / 352 | 346 / 341 | 353 / 361 |

Spatial listeners already existed. Their baseline walk and jump cost
1,032 / 1,009 and 1,021 / 1,021 ns respectively. After 128 warmups, constructing 1,024 default
motors on one context cost 3,056 → 2,936 B each in spatial, 1,312 B
unchanged in side-view and 1,096 → 1,072 B in top-down. Reading `Events`
adds 160 B once per observed motor on x64. Subscribe during setup. Single-actor increases without listeners varied
in batches. Track that uncertainty separately from the measured cost of
delivery in [TRB-Benchmark-027](../benchmark-signal-hardening-backlog.md#trb-benchmark-027---isolate-movement-notification-cost).

## Phase 12 — Validate active mantles in both dimensions

**Complete.** Both motors renew the grip before optional host approval.
[Retry a blocked ledge](../../site/guides/NavMotor.md#retry-a-blocked-ledge)
covers setup, clipping, veto and supported arrival. Side-view uses
`IActiveMantleValidator2D` and a fresh `ActiveMantleState2D` with the native
segment and target center. Spatial uses the renewed anchor and proposed
root target, including on the first step. Top-down has no mantle.

- Shared `ClimbControl` rules and `MantleValidationSnapshot` keep identity,
  eligibility and the host verdict consistent. Each typed callback consumes
  its motor's committed contact and the current resolver sample. Validation
  adds no durable grip or geometry query.
- The [planar motor](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DClimb.Tests.cs)
  now reports slip before release if the resolver is missing after a retune.
  The [spatial motor](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/GripCommit.Tests.cs)
  keeps approval on the original resolver even if the host rebinds mid-sample.
  A throwing check cannot leave an unapproved proposal open for commit.
- [Two side-view actors](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs)
  each needed three samples, two clearance queries and two validations.
  An obstruction stopped only the affected actor halfway through its exit.
  [Spatial actors](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.LadderAcceptance.Tests.cs)
  demonstrated short travel with support and exact arrival without support.
  Neither finished early.
- [Restored grips](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.ClimbSerialization.cs)
  need a fresh resolver. Changed exits and reused IDs with new lifetimes
  invalidate the grip before approval. Missing spatial flags previously
  allowed a record to lose the pin or validation policy. See
  [record migration](../../MIGRATION.md#renew-mantle-clearance-at-each-step).

### Phase 12 verification

Windows and Linux (WSL) passed using local siblings. Each ran 4,417
core and 207 Gravitas tests in Release, then 4,244 and 189 in ReleaseLean.
Both assemblies reached 100% reported line, branch and executable-method
coverage in every lane. The format, DocFX and assembled Pages checks passed.
Desktop and mobile previews covered both validator APIs and the ledge guide.

### Phase 12 timing

Compare `cc1403d7` and Phase 12 with a temporary .NET 10 Release driver,
local siblings and a single timer around full standalone steps from
`Simulate` through `LateSimulate`. On WSL run
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 65536 XYZ Side XYZCycle SideCycle`.
Append `+` to enable validation (spatial only on the baseline). Warm
4,096 steps, then balance revision, validation and case order across
eight groups on each of CPUs 2 and 3.

At 16 Hz use speed 4, acceleration 64, ledge ID 7 and lifetime 2. For
a blocked retry, grab at zero and accept two quarter steps toward x=1.
Then keep accepting x=1/2 against x=3/4 proposals. For a cycle, alternate
a grab and a supported quarter-step exit between zero and x=1/4. The
resolver checks that the larger of the current and target x is below 2.
The validator reuses this result and checks actor contact, ID, lifetime
and target. Count one resolver and one clearance check per step, with
one optional validation per proposed mantle step.

Median ns per actor per frame on CPU 2 / 3. The spatial baseline already
supported opt-in approval. The side-view baseline used the resolver alone.

| Case | Baseline | Phase 12 | Baseline with veto | Phase 12 with veto |
| --- | --- | --- | --- | --- |
| Blocked side-view | 1,234 / 1,209 | 1,175 / 1,187 | — | 1,223 / 1,210 |
| Blocked spatial | 1,225 / 1,216 | 1,186 / 1,190 | 1,216 / 1,225 | 1,245 / 1,231 |
| Side-view cycle | 1,119 / 1,108 | 1,126 / 1,126 | — | 1,115 / 1,127 |
| Spatial cycle | 1,195 / 1,145 | 1,150 / 1,157 | 1,165 / 1,181 | 1,204 / 1,201 |
| Moving side-view | 1,195 / 1,197 | 1,208 / 1,212 | — | 1,220 / 1,234 |
| Moving spatial | 1,233 / 1,212 | 1,226 / 1,235 | 1,275 / 1,259 | 1,255 / 1,262 |

For the moving control run `dotnet Probe.dll 65536 XYZMove SideMove`
under the same conditions. Grab, accept three quarter steps and supply
support only on the last. Reverse between zero and x=3/4. Validation
runs on 49,152 of the 65,536 steps when enabled. Default moving medians
varied by −0.6% to +1.9% with overlapping ranges and one 2,035 ns
side-view outlier. No consistent overall speedup is established.

All 384 sampled rows matched (288 against the baseline and 96 comparing
new side-view validation with the same steps without it). Every timed
run allocated 0 B after warmup. A first pass showed higher blocked
side-view times. Both motors now skip the exact projection when accepted
velocity is zero. See [TRB-Benchmark-028](../benchmark-signal-hardening-backlog.md#trb-benchmark-028---blocked-side-view-mantle-cost)
for the isolated comparison and reopening criterion.

## Phase 13 — Align occupancy after accepted motion

**Complete.** At `32cd4900`, both controllers accepted the move into a
voxel with all 255 slots taken and published its cell. The spatial
[regression](../../../tests/Trailblazer.Tests/Navigation/Navigator/NavigatorOccupancyDiagnostics.Tests.cs)
confirmed one warning and the original ticket still live at the exited
address. The [side-view case](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Occupancy.cs)
retired the ticket silently and recovered when a slot opened. Throwing from
the spatial warning interrupted the commit before cell publication.

[NavigatorOccupancyTracker](../../../src/Trailblazer/Navigation/Navigator/NavigatorOccupancyTracker.cs)
now owns the capacity check, handoff, exit check and warning. No new setting
or motor input is needed. A controller adopts a destination ticket on entry
and releases only its exact ticket on exit. Both controllers finish accepted
motion, warn on failed admission and retry at rest. Physical admission and
semantic cell entry are independent. A throwing warning still allows cell
and motor notifications. Standalone motors have no occupancy obligation.

- Planar commits use the accepted map and layer. Spatial commits sample
  the root on the body side of a shared floor and pick again after the
  virtual occupancy hook. A callback can invalidate a borrowed voxel or
  replace the grid. Reusing it would require a new lifetime proof.
- A sparse hole proves absence. Ambiguous spatial geometry and unavailable
  planar publication provide no new cell evidence. The old prism can still
  prove exit. Heightmap projection follows the same ticket rules.
- Both controllers preflight capacity for load and profile replacement.
  Same-ID restore keeps independent host registrations and rebuilds the
  cell silently. Spatial reset and changed-ID load retire all registrations
  for that identity. A reentrant registration during snapshot removal now
  stops teardown before the ID can change and strand the replacement.
  See [occupancy](../../site/guides/Navigator.md#heightmaps-and-occupancy),
  [restore](../../site/guides/Serialization.md#transactional-load) and
  [migration](../../MIGRATION.md#check-occupancy-after-accepted-motion).

### Phase 13 verification

Coverage includes stationary recovery, coincident layers, a map seam, grid
replacement, suppressed navigation, a sparse hole and reveal, ambiguous
geometry, removal callbacks, and rejected and successful restores. The
[Gravitas integration](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.RestoreLifecycle.Tests.cs)
checks that a blocked registration cannot roll back the resolved body or
repeat the cell entry on retry.

Windows and Linux built both targets with the local stack. Release passed
4,425 core and 208 adapter tests per OS. ReleaseLean passed 4,251 and 190.
Both assemblies met the raw 100% line, branch and executable-method gates
in all four runs. After adding a shared-floor variant, the focused Navigator
and occupancy suites passed 755 / 666 cases on each OS. No runtime changes
followed the full runs. DocFX passed with warnings as errors. The assembled
site passed 524 rendered-page checks and 36 required-file checks.

### Phase 13 timing

Compare `32cd4900` with Phase 13 in a temporary .NET 10 Release driver on
Linux under WSL with the same sibling sources and tiering off. Use one
actor at 16 Hz on two adjacent solid cells. Advance the context, simulate
or prepare, accept the same center or alternate centers, commit and run
the late step. Check 32 frames of cell, ticket, owner, velocity and event
evidence before timing. Warm 4,096 frames per case, then measure 65,536
complete frames per process. Balance baseline and candidate order and
reverse case order across eight pairs pinned to CPUs 2 and 3.

| Median ns per frame | Stationary baseline | Stationary Phase 13 | Crossing baseline | Crossing Phase 13 |
| --- | ---: | ---: | ---: | ---: |
| Spatial | 1,661 | 1,648 | 2,603 | 2,507 |
| Top-down | 2,216 | 2,165 | 2,865 | 2,916 |
| Side-view | 2,293 | 2,265 | 2,980 | 2,913 |

All six traces matched. Every timed batch allocated **0 B** on the
calling thread. Top-down crossing was slower in four of eight pairs
(median paired delta +0.4%). CPU medians differed in direction. These
runs measure successful admission, excluding failure logging and teardown.

Repeat top-down crossing alone for 12 pairs per CPU at 131,072 frames.
CPU 2 went from 2,831 to 2,873 ns and CPU 3 from 2,819 to 2,810 ns.
The median paired change was +1.0% with 16 of 24 pairs slower and
overlapping ranges (2,699–3,642 vs 2,678–3,727 ns). Allocation stayed at
0 B. The cause and crowd impact remain uncertain. See
[TRB-Benchmark-029](../benchmark-signal-hardening-backlog.md#trb-benchmark-029---isolate-top-down-occupancy-crossings).

## Phase 14 — Verify the whole journey

**Complete.** Compare the [motor loop](../../site/guides/NavMotor.md#choose-a-frame-owner),
[guided journey](../../site/guides/Navigator.md#follow-an-actor-from-a-ferry-to-shore)
and [shared physics step](../../site/guides/Gravitas.md#one-fixed-frame).
Each example lives in the test project that exercises the public integration.

### Replay the journey

Use `UseLocalLsfStack=true`. Filter the core tests by `ShoreJourney`,
`MaplessMotorReplays`, `ShoreExitIsAvailable`, `CarrierSwimAndBlockedMantleReplay`
or `TopDownFlightJourney`. Run A* and Flow with immediate and scheduled
acquisition. Run JSON in both profiles and MemoryPack in Standard.

- [Spatial](../../../tests/Trailblazer.Tests/Navigation/NavigationTransitionSimulationTests.Journey.cs).
  The controller-free control acquires each guide at the waterline. At 16 Hz
  a quarter-unit deck carry puts the actor at (0, −½, 0). Remove Fly between
  steps, save while swimming, and request the bank one unit right. The host
  supplies the path out of Liquid. The first bank sample has no usable normal.
  The held exit succeeds once after support and grip return. Immediate targets,
  accepted motion, motor velocity, contact history and events also match the
  map-free motor. Scheduled waits add committed strokes at the source.
- [Planar](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Journey.cs).
  In side-view, leave a carrier, swim, install Climb and retry a blocked
  mantle before a guided entry. In top-down, renew permission to fly and
  follow four quarter-unit steps. Compare the standalone and composed
  traces. Refresh physical evidence on planar restore. In both dimensions,
  a checkpoint at a held action requires a new instruction. Reject the old
  stamp even when the authored action ID matches.
- [Gravitas side-view ladder](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Traversal.Tests.cs)
  and [paired spatial mantles](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.LadderAcceptance.Tests.cs).
  Prepare both actors, solve once and commit in order. Resume both bodies
  and Navigators at the checkpoint. Reaching the target over a gap and
  stopping short on solid ground each fail for different reasons. Compare
  accepted pose, support, progress and actual GridForge occupancy after retry.

### Final review

Independent review covered the feature range from `959052ea` through
`3cbf2bd3` and the pending changes. Regressions were reproduced before
correction. See [Migration](../../MIGRATION.md#unreleased) for the public changes.

- [Attachment](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/PlatformDeparture.Tests.cs).
  With a foot at x = 1, the first ¼-unit shift produced −¾ unit of carry.
  Seed the rider against the initial deck pose. Aborting and retrying after
  another shift now yields ½ unit. Returning to the start yields zero.
  Preserve an explicit initial velocity on unchanged contact.
- [Contact](../../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/JumpLifetime.Tests.cs).
  A grounded refresh left Fall active and denied a jump. Walkable refresh
  ends it silently. A steep ramp ends braking alone. Refresh and commit now
  share jump replenishment across a missing sample. Only a committed landing
  reports an impact. The completed drop lives in the event. Removed the
  unused spatial end elevation and the derived height.
- [Restore](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotorLifecycle.Tests.cs).
  Parse both contact samples before installing slots. Both dimensions check
  every installed child and prevent isolated population from separating a
  held jump from its allowance. A present [nested motor](../../../tests/Trailblazer.Tests/Navigation/Navigator/NavigatorSerialization.Tests.cs)
  must be initialized. Partial records can still omit the whole motor.
- [Ownership](../../../tests/Trailblazer.Tests/Navigation/Navigator/Navigator.Tests.cs).
  A resolver or observer could remove a ticket even though reset or identity
  replacement threw. Check callback ownership before retiring any registration.

### Phase 14 verification

Windows and WSL Linux each built both target frameworks with local siblings
and no warnings. Release passed 4,488 core and 210 adapter tests per OS.
ReleaseLean passed 4,295 and 190. All four raw gates reported 100% lines,
branches and executable methods for each assembly. Reviewed the changed
[complexity exceptions](../../complexity-exceptions.md), including the first
attachment sample. These are source-stack checks. Package promotion remains
a release task.

Ran the Getting Started route and both standalone examples with host
placeholders supplied in each profile. Compiled the side-view request and
Gravitas frame excerpts. Formatting and DocFX with warnings as errors passed.
Checked 524 rendered pages and 36 required files. Previewed the four changed
guides and Fall reference at 390 and 1,280 pixels.

### Phase 14 timing

**Matched work.** Compared the Phase 8 baseline `ee7485c5` with Phase 14
using temporary Release drivers, WSL Linux x64, .NET 10.0.7 and
`UseLocalLsfStack=true`. Sibling binaries matched byte for byte. The
36 common cases matched all 15,124 trace lines before timing. Extra
listeners and host validators also preserved motion. All **40** warmed
cases measured **0 B** on the calling thread. This covers the loops
below, excluding actor creation, subscription, recording and trace output.

Run four process pairs per CPU, alternating revisions and reversing case
order. Use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll` plus
the corresponding workload arguments below and repeat on CPU 3. The
numbers are pooled medians in ns per actor per fixed frame, including
context simulation and late simulation. Direct lease cycles and individual
side-view polls time the service call instead. A slash separates cases in
the stated order. The comparison covers the measured motion paths. The
final fallback for a manually assigned deck without prior history is
outside these workloads. Repeating the trace comparison after adding it
again matched all 15,124 lines.

| Workload | Phase 8 | Phase 14 |
| --- | ---: | ---: |
| Spatial walk / jump / jump with listeners | 335 / 292 / 289 | 320 / 270 / 286 |
| Side-view walk / jump / jump with listeners | 351 / 283 / — | 336 / 293 / 309 |
| Top-down swim / switch / switch with listeners | 356 / 331 / — | 382 / 353 / 371 |
| Side-view Jump settings / matched / tuned | 871 / 893 / 1,008 | 854 / 898 / 1,026 |
| Spatial swim default / tuned / 90° / 180° | 983 / 955 / 1,503 / 1,356 | 1,011 / 962 / 1,531 / 1,424 |
| Spatial blocked mantle / with validator | 1,174 / 1,149 | 1,170 / 1,204 |
| Spatial mantle cycle / with validator | 1,160 / 1,145 | 1,147 / 1,155 |
| Side-view blocked mantle / with validator | 1,101 / — | 1,122 / 1,188 |
| Side-view mantle cycle / with validator | 1,096 / — | 1,087 / 1,095 |
| Spatial stationary / crossing | 1,921 / 2,815 | 1,743 / 2,613 |
| Top-down stationary / crossing | 2,152 / 2,821 | 2,255 / 2,909 |
| Side-view stationary / crossing | 2,220 / 2,917 | 2,354 / 3,013 |
| A* / Flow ladder, direct | 12,514 / 20,218 | 12,235 / 19,628 |
| A* / Flow ladder, complete every frame | 17,193 / 25,128 | 16,784 / 24,529 |
| A* / Flow ladder, complete every eighth frame | 4,678 / 5,469 | 4,558 / 5,249 |
| A* / Flow hold | 2,146 / 1,880 | 2,143 / 1,826 |
| A* / Flow side-view poll | 115 / 113 | 112 / 112 |

- [Phase 11](#phase-11-timing). Run 64 actors, 128 warm steps and
  `2048 XYZWalk XYZJump XYZJump+ SideWalk SideJump Pool PoolFlip`.
  Add `SideJump+ PoolFlip+` for planar listeners. Jump every 16 frames.
  Switch between four swim and four coast frames.
- [Jump](benchmark-signal-evidence.md#matching-the-arc). At 16 Hz use
  `2048 settings match tuned` after 128 warm cycles of 32 frames.
  The tuned peak stays at 26/16. [Spatial Water](#phase-9-timing)
  uses 32 Hz, 4,096 warm steps and `65536 Pool PoolTuned yaw turned`.
- [Mantles](#phase-12-timing) and [occupancy](#phase-13-timing).
  Warm 4,096 steps. Run `32768 XYZ XYZ+ XYZCycle XYZCycle+ Side SideCycle`
  and add `Side+ SideCycle+` for planar validators. For occupancy use
  `32768 XYZ XYZCross Top TopCross Side SideCross`.
- [Ladder](#phase-8-timing). Warm 512 requests before
  `2048 AStar FlowField`. Compare one completion per step with
  the eight-step route, a stationary hold and service-only controls.

### What to recheck

Use the [benchmark backlog](../benchmark-signal-hardening-backlog.md#active-signals)
for the next isolates. These cumulative comparisons cannot assign a cost
to any single phase. Paired percentages below compare revisions within
the same process pair before taking the median.

- **Swimming.** Isolate the 64-actor top-down loop with eight pairs per
  CPU and `4096 Pool PoolFlip`. Steady swimming went from 365 to 373 ns
  (+2.4%, 12/16 slower). Switching went from 338 to 349 ns (+3.9%, 15/16).
  Track the repeated group cost under 030. For a single spatial actor,
  default and quarter-turn cases rose 2.7% and 1.2%. Keep the distinct
  yaw and tuning comparisons under 024 and 025.
- **Jump and callbacks.** Tuned single-actor Jump rose 0.9% (6/8).
  The group jump increased 3.2% without listeners. With listeners,
  the side-view group cost another 16 ns per actor by pooled median.
  Keep tuning and notification costs separate under 021 and 027.
- **Occupancy.** Stationary frames also rose in both planar modes.
  A preceding pass saw side-view and top-down crossing changes of
  −2.9% and −0.7%. Compare both modes at rest under 029 before
  attributing the latest increase to crossing.
- **Resolved controls.** Isolating `65536 SideCycle Side` over eight
  pairs per CPU gave +3.1% for blocked retries and −1.1% for cycles.
  The earlier isolated retry split by CPU. Recheck against the Phase 12
  baseline before reopening 028. Neither ladder burst showed a repeated
  increase that warrants reopening 026.
