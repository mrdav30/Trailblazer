# Planar and Spatial Locomotion Parity

Give planar and spatial callers the same integration choices. Hosts can
run public `NavMotor2D` or `NavMotor` directly, or use `Navigator2D` or `Navigator`
to combine the motor with guidance, map proofs, and occupancy. Both motor
paths let hosts select and tune locomotion modules through a profile and replace
that profile at the supported fixed-frame boundary. Agents can move, jump,
fall, ride platforms, slide, swim, fly, and climb in the modes that represent
those behaviors. Ship usable defaults and cover setup, accepted motion, and
module transitions through both entry points.

[Spatial profile setup](../../site/guides/NavMotor.md#setup-and-locomotion-profiles) ·
[Planar profile setup](../../site/guides/Navigator.md#configure-planar-locomotion) ·
[Original 2D parity contract](twoDimensionalNavigationPlan.md#records-proof-identity-and-parity-gates).

## Standalone components and shared rules

Treat both dimensions as first-class consumers of the same deterministic
contracts. Hosts can query paths without a controller and drive a motor
without a navigation map. Navigators compose those components into a controller.
Give each component its own entry point, state owner, and lifecycle so the
integrated path can call the same implementation the standalone path uses.

For every slice, trace the equivalent planar and spatial callers before adding
logic. Move matching policies, validation, and fixed-point algorithms to the
closest common owner and replace the duplicate paths in the same change.
`JumpAllowance`, `LocomotionProfileLifecycle`, and `ControlledDescent` are
examples. Share a rule when its inputs, result, ordering, and lifecycle agree.
Keep geometry, input axes, support witnesses, and any differing frame boundaries
with their owning mode. The [module matrix](#locomotion-module-matrix) identifies
where those differences matter for locomotion.

## Implementation status

| Slice | Status on `develop` | Result |
| --- | --- | --- |
| [Profile setup](#profile-setup) | Done (`2469b35`) | `LocomotionProfile2D` configures independent actor state through `LocomotionHandler2D`. |
| [Runtime replacement](#runtime-replacement) | Done (`8e21e48`) | Both motors reject swaps during a motion transaction. Direct spatial handler edits now [follow the same rule](../issue-tracker.md#trb-issue-167--spatial-handler-can-remove-jump-during-traversal). Planar swaps also wait for the context's late step and preserve accepted continuation. |
| [Internal motor](#navmotor2d-extraction) | Done (`d50935a`) | `NavMotor2D` handles both planar modes. `Navigator2D` runs the host transaction and guidance. |
| [Controlled-descent speed](#side-view-controlled-descent) | Done (`c39bb28`) | Side-view and spatial motors share the scalar downward response. |
| [Public `NavMotor2D`](#1-public-navmotor2d-and-profile-composition) | Done (`6ab1f17`) | Hosts can step a planar motor directly. `Navigator2D` composes the same motor and stores its record under `Motor` in schema 4. |
| [Steering](#2-side-view-controlled-descent-steering) | Done (`5aaf335`) | Side-view controlled descent can limit manual horizontal speed. |
| [Move, Jump, and Fall](#3-move-jump-and-fall) | Done (`66ba25d`) | Both planar modes have gradual movement and braking. Side-view adds held jumps, cooldown, directed launch and ordinary fall limits. |
| [Carrier departure](#4-side-view-carrier-departure) | Done (`f38b92e`) | Side-view Platform can transfer horizontal anchor speed after an accepted jump. |
| [Slide](#5-side-view-steep-slope-sliding) | Done (`1c5d29c`) | Optional side-view Slide uses a steep witness, braking and clipped downhill travel. |
| [Fly](#6-flight) | Done (`acc88c6`) | Both planar modes accept host-admitted flight, including hover and side-view ascent and descent. |
| [Water](#7-swimming) | Done (`73ac5f0`) | Both modes swim from fresh contact. Side-view adds buoyancy and a confirmed surface breach. |
| [Climb](#8-climbing-and-mantling) | Done (`3275c32`) | Side-view actors can grab, climb, jump away and mantle onto supported exits. |
| [Navigator integration](#9-navigator-integration-across-modules) | Done (`f566141`) | Both planar modes follow mixed routes through explicit action handoffs and accepted flight or swimming. |

## Profile setup

`LocomotionProfile2D` works through both a profile constructor and the existing
settings constructor. The planar handler owns facing, vertical motion,
jump usage, and support continuation. Planar and spatial jump accounting use
the same launch allowance. Planar launch eligibility, accepted-motion
clipping, gravity, and carrier geometry stay native to 2D. The planar
profile can opt out of native jump input while retaining the same body
capabilities. This phase stored effective settings and continuation in the
original Navigator2D schema 2 record.

The existing settings and new profile constructors match the pre-extraction
32-frame single-jump and extra-jump traces exactly. Host-resolved tests cover
independent jump usage, gravity and carrier motion with jumping disabled,
and active continuation through JSON and MemoryPack. The Gravitas adapter
commits a jumping and a walking actor in one resolve. The warmed host step
still reports zero allocated bytes. `Release` and `ReleaseLean` pass all
tests and the raw coverage gate in Windows package mode and Ubuntu
pinned-source mode.

The `NavigationPlanarFrameBenchmarks` comparison against `7588638` ran in
both orders on the same Ubuntu pinned-source stack. Each revision completed
600 measured operations per scenario across six launches. Open and blocked
top-down motion and side-view support each measured 0 B per pair. The ladder
pair measured 12,560 B on both revisions. Timing varied substantially by
launch, so these runs establish allocation parity and leave timing inconclusive.

## Runtime replacement

`Navigator2D.SetLocomotionProfile` shares the spatial rule that an open motion
frame rejects a profile swap. Planar callers also wait for the navigation
context's late step to finish, so every actor in the batch prepares and commits
under its original tuning. Apply valid tuning synchronously at that boundary.
Keep accepted pose, motion, support, carrier anchors, guidance, and held
authored actions. Side-view launches already spent belong to the actor until its
next grounding, and changing jump speed or limits governs future launches.
The schema 2 records used at the time matched the installed tuning and
validated accepted continuation independently of current jump settings.

The host-resolved tests reject swaps after clock advance, with a pending target,
after commit before the late step, and during late hooks. A top-down actor uses
the new speed and turn rate on its next frame. Side-view tests preserve attached
carry, a held authored jump, and spent launches across JSON and MemoryPack
restore. Two Gravitas actors swap profiles between shared resolves and commit
their new motion on the next batch. Both build profiles pass the full suites and
raw coverage gate in Windows package mode and Ubuntu pinned-source mode.

The Ubuntu `NavigationPlanarFrameBenchmarks` comparison against `2469b35`
completed 300 measured operations per scenario per revision across three
launches. The three ordinary motion pairs stayed at 0 B per pair and the
ladder pair stayed at 12,560 B. The supported side-view pair's median was
511 µs before and 509 µs after, within the observed launch variation.

## Locomotion module matrix

Spatial profiles require Move, Fall, and Platform. The default also installs
Jump, Slide, Water, Fly, and Climb as optional modules. The planar columns
describe existing behavior and the corresponding behavior this plan delivers.
“N/A” marks mechanics that require an axis or support model the mode lacks.
[Spatial profile and module contracts](../../site/guides/NavMotor.md#setup-and-locomotion-profiles).

Both planar modes use an X/Z map layer at a fixed world Y embedding. The host
owns the body's physical world Y. Top-down uses both planar axes for movement
and turns in the plane. Side-view treats planar Y as gameplay height, with
horizontal input and an upright body.

| Module | Spatial behavior | Top-down 2D | Side-view 2D | Reuse |
| --- | --- | --- | --- | --- |
| Move | Directional acceleration, friction, slope projection, and speed limits. | Analog translation with configurable acceleration and braking. Yaw follows intent. | Walkable tangent and airborne motion use separate rates and an optional air cap. | Reuse spatial rate defaults. Both planar modes share vector limits and accepted-motion reconciliation. |
| Fall | Gravity, terminal speed, landing state, and opt-in controlled descent. | **N/A** for elevation-based fall. | Gravity, optional terminal speed, controlled descent and Move air control. | Share the ordinary speed clamp and controlled descent response. Keep support and landing native. |
| Platform | Attachment-point carry, orientation change, and configured departure-velocity transfer. | **N/A** for support-based carry. | Upright anchor carry with optional horizontal transfer on accepted jumps. | Use one local anchor and the prepared inverse timestep. Keep native transforms, clipping and transfer rules. |
| Jump | Launch and hold, cooldown, directed impulses, and special launches from water or climbing. | **N/A** for native jumps. Authored actions can move an actor across a gap. | Hold, cooldown, and surface-directed launch are implemented. Breach and climb-off follow their respective modules. | Both motors use `JumpAllowance`, `JumpTiming`, and the same angular interpolation. Keep accepted clipping native. |
| Slide | Steep-support sliding with downhill motion, friction, and steering. | **N/A** for slope-driven sliding. | Slide along the downhill tangent, brake, and recover walkable grounding. | Share speed defaults, braking and friction. Side-view uses the host probe and has no sideways axis. |
| Water | Surface and depth tracking, swimming, buoyancy, drag, and breach. | In-plane steering and drag with host-supplied exposure. | Two-axis swimming, depth, buoyancy, drag and breach. | Share breath timing, buoyancy and scalar drag. Keep immersion and surface geometry native. |
| Fly | Controlled airborne movement, including ascent, descent, and gravity compensation. | Fly across the plane with a host grant. Vertical flight is **N/A**. | Fly horizontally or vertically, hover and return to fall or landing. | Share vertical steering and residual gravity. Both planar modes reuse Move acceleration and clipping. |
| Climb | Host-probed attachment, climbing, detach, and mantle validation. | Use authored transitions for projected height changes. | Manual grip, finite travel, detach jumps and confirmed ledge exits. | Share descent permission, ledge eligibility and detach steering. Keep geometry and authored-action handoff with their owners. |

`Navigator2D` starts in the configured medium and changes it on accepted
host action completion. It samples physical support separately. Treat liquid and gas route eligibility as routing policy.
Swimming and flight use explicit host-supplied physical state.
Likewise, an authored jump or ladder uses the guide's exact action token and the
host's accepted landing before guidance advances. [Planar routing and actions](../../site/guides/Pathing.md#retained-top-down-guides) ·
[Side-view guide lifecycle](../../site/guides/Navigator.md#following-a-side-view-guide).

Both dimensions share the closed-motion-frame replacement guard, jump allowance,
and [module ownership](#module-ownership). Replacement clears outgoing module
transients and retains unchanged slots. The planar motor preserves accepted
motion, spent launches, and support. Spatial and side-view motors require `LocomotionKind.Core`
(Move, Platform and Fall). Side-view adds Jump at positive jump speed and optional Slide. Top-down
starts with Move. Both planar modes can add Water and Fly. Check enablement separately.
[Spatial lifecycle owner](../../../src/Trailblazer/Navigation/Motor/Locomotion/LocomotionHandler.cs) ·
[Planar continuation owner](../../../src/Trailblazer/Navigation/Motor/Locomotion/LocomotionHandler2D.cs).

## NavMotor2D extraction

The extraction established one internal `NavMotor2D` step for both planar modes.
It combined native target synthesis and accepted-motion reconciliation over the
same per-actor `LocomotionHandler2D`. `Navigator2D` initially stored the motor
inline. This was the starting point for the public motor phase.
[Planar motor](../../../src/Trailblazer/Navigation/Motor/NavMotor2D.cs).

At extraction, `Navigator2D` retained the fixed-frame transaction, host callbacks,
guide selection and proofs, authored-action tokens, accepted pose and velocity
publication, occupancy, and the schema 2 record shell. Pass bounded guided
intent to the motor and preserve the existing treatment of certified side-view
stages and authored action targets. Sample side-view carrier motion once before
the guide check and reuse that displacement in the fallback if the stage
rejects. Stage checked reconciliation before publishing any accepted state.
The host resolves the Gravitas bodies once per batch. `GravitasNavigator2D`
binds each body, verifies the resolve and samples support and carrier identity.
[Planar prepare and commit](../../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs) ·
[Gravitas frame order](../../site/guides/Gravitas.md#one-fixed-frame).

### First implementation checks

- Compare exact requested and accepted motion against the committed baseline
  through `Navigator2D` and `GravitasNavigator2D`. Exercise top-down yaw and
  clipping, side-view jump allowance and landing, carrier rebind and carry,
  and guided slope and authored-action motion.
- Verify rejected and stale commits preserve the transaction contract, and
  replay schema 2 continuation through JSON and MemoryPack, including a
  mid-ascent tuning swap. Keep the existing two-actor Gravitas resolve check.
- Keep the warm allocation check and compare the existing
  `NavigationPlanarFrameBenchmarks` before and after. Run the applicable
  `Release` and `ReleaseLean` suites and raw coverage gates.

The extraction matches the existing exact side-view traces and Gravitas
accepted-motion cases. The native target overflow test passes on the baseline
and the extraction, with zero carrier callbacks before rejection. The
accepted-displacement overflow test verifies that failed reconciliation
consumes the prepared result and preserves committed pose, velocity, and
support. The extraction's JSON and MemoryPack continuation checks used
schema 2.
Both build profiles pass the full test suites and raw coverage gates in Windows
package mode and Ubuntu pinned-source mode.

The Ubuntu `NavigationPlanarFrameBenchmarks` comparison against `6a3b03a`
completed 300 measured operations per scenario per revision across three
launches. The three ordinary pairs stayed at 0 B per pair and the ladder pair
stayed at 12,560 B. The supported side-view pair's median was 517 µs before and
467 µs after. This was one before-and-after timing run.

## Side-view controlled descent

Use the parachute case to share the scalar fixed-step response with the spatial
motor. The host opts in through `LocomotionProfile2D.WithControlledDescent`
and holds the request through ordered `NavigationInput2D` values. Side-view
uses committed downward motor velocity and support to admit the request.
Horizontal control, ordinary gravity, and accepted landing stay native to
each dimension. Certified planar guide stages and authored actions keep their
existing motion. Verify both motor callers through the host and Gravitas
entry points, including fixed-point rounding and release and redeployment.

When controlled descent landed, ordinary planar profiles wrote schema 2 and
opt-in profiles wrote schema 3. The record captured committed vertical
continuation and the tuning needed to match the installed profile. Hosts
replay the request as input. [Side-view input and tuning](../../site/guides/Navigator.md#prepare-and-commit-side-view-motion) ·
[Planar records](../../site/guides/Serialization.md#planar-navigator-records).

The host-resolved tests cover release, redeployment, a fixed-point half-unit
rounding tie, runtime profile disable, and continuation with matching tuning
through JSON and MemoryPack. A Gravitas batch compares exact accepted
controlled and free-fall motion before both actors land. The existing spatial
controlled-descent trace still passes. Windows package mode and Ubuntu
pinned-source mode passed both profiles and the raw coverage gates.

The ordinary planar frame benchmarks against `d50935a` completed 600
measured pairs per scenario per revision across both run orders. The three
ordinary pairs stayed at 0 B and the ladder pair stayed at 12,560 B.
Supported side-view timing moved in opposite directions between run orders,
so these runs establish allocation parity and leave timing inconclusive.

## Implementation phases

### 1. Public NavMotor2D and profile composition

Build the same integration seam as spatial `NavMotor`. A host creates a
per-actor `NavMotor2D` with a world context, planar mode, initial physical state,
and optional profile. The direct path works with zero admitted navigation maps.
Use a reference owner for the live motor so copying a value cannot duplicate
prepared state while sharing the handler.
[Spatial two-phase contract](../../site/guides/NavMotor.md#the-two-phase-frame-contract).

1. Expose one prepare, accept, and abort lifecycle. The host supplies intent and
   current evidence, resolves the target, and returns the accepted pose and
   fresh support or other physical evidence. Define neutral input for standalone
   use and document output units. A prepared frame captures the fixed timestep
   and lifetime and can be consumed once. Validate stale, rejected, and duplicate
   operations before publishing motor continuation.
2. Move the planar motion transaction and locomotion state behind that public
   motor. `Navigator2D` composes it and retains guide and action proofs, map
   routing, occupancy, and ordering of host requests. `GravitasNavigator2D`
   provides the physics resolve and samples. Keep the existing Navigator setup
   and profile replacement entry points. Route both entry points through the
   same motor preparation and reconciliation. Keep the integrated ordering of
   post-resolve validation, checked reconciliation, and accepted publication.
3. Keep the current compatibility profile and provide ready-to-use default
   tuning for each new module. Expose module selection,
   tuning, and active state through the planar profile and handler APIs as the
   modules land. Keep live state per actor and make replacement and reset rules
   explicit. Use the same versioned motor record standalone and under `Motor`
   in each Navigator snapshot. `Navigator2D` reads and writes schema 4.
   Restore host bindings from fresh evidence after loading.
4. Prove a standalone top-down and side-view step with no admitted maps,
   including accepted clipping, abort, stale frames, profile replacement, and
   snapshot continuation. Replay the equivalent frames through `Navigator2D`
   and Gravitas. Use the existing test projects for both integration examples
   and link them from the guides when the public API lands.

`NavMotor2D` now owns the prepared request, accepted pose and velocity, and
locomotion continuation. `Navigator2D` uses the same preparation and checked
reconciliation and keeps host callbacks, guide and action progress, and
occupancy. A context-owned reset counter detects raw GridForge resets that keep
the world token and clock frame. Invalid carry input can be corrected before
preparing the same frame. Rejected commits consume their pending request.

The initial standalone record used schema 1. Navigator schema 4 stores the motor
payload under `Motor` using `RecordDeep.Look` and keeps Navigator-owned identity,
binding, and session fields in the outer record. Population validates the
complete controller state before applying it. Standalone recording rejects
reentrant motor operations and a changed frame or world before applying the
snapshot. The current reader rejects schemas 2 and 3. Hosts continue to
refresh physical support after loading.
[Direct motor guide](../../site/guides/NavMotor.md#drive-a-planar-motor-directly) ·
[Planar save migration](../../MIGRATION.md#recreate-or-migrate-planar-navigator-saves).

The standalone tests cover map-free motion, clipping with the captured step,
carrier admission, and JSON and MemoryPack continuation. The warmed standalone
step is allocation-free. The top-down Navigator and side-view Gravitas traces
match direct motor targets and accepted motion. JSON and MemoryPack tests verify
that a missing or invalid motor, an old schema, and an invalid Navigator binding
leave live state intact. Windows package mode and Ubuntu pinned-source mode
each passed 4,069 `Release` tests, 3,938 `ReleaseLean` tests, and the full raw
coverage gates. DocFX and the assembled Pages checks passed.

The Ubuntu pinned-source `NavigationPlanarFrameBenchmarks` comparison against
`b6444bf` completed 600 measured pairs per scenario per revision across both run
orders. Open and blocked top-down motion and side-view support stayed at 0 B
per pair. The ladder pair stayed at 12,560 B. Side-view support medians were
553 to 487 µs and 486 to 463 µs, comparing baseline to candidate in each order.
Ladder medians were 2.39 to 3.19 ms and 3.77 to 3.72 ms. The ladder result varies
by run order, so timing remains inconclusive.

### 2. Side-view controlled-descent steering

Like spatial `FallLocomotion`, `LocomotionProfile2D` now exposes
`ControlledDescentControlMultiplier`. The three-argument
`WithControlledDescent` validates the fraction from zero to one. The original
overload retains full steering.
[Spatial descent contract](../../site/guides/NavMotor.md#fall-preserving-controlled-descent)
· [Original gameplay requirement](issue-evidence.md#trb-issue-104---falling-has-no-fall-preserving-controlled-descent-contract).

`NavMotor2D.PrepareTarget` now builds manual targets for both entry points.
The same held request, installed profile, and negative committed motor speed
govern both axes. Grounding clears that speed. The motor scales manual speed
before rounding frame travel and keeps the original facing intent. The shared
`ControlledDescent.Step` still governs vertical speed. Spatial steering uses
its native directional speed limits. Planar guidance and authored actions keep
their certified or host-supplied targets.

Swap tuning between fixed frames. Steering introduced motor schema 2 for
all profiles. Move introduced motor schema 3 and Jump introduced schema 4. Navigator schema 4 stays
unchanged. The host restores matching tuning and replays held intent.
[Side-view input](../../site/guides/Navigator.md#prepare-and-commit-side-view-motion) ·
[Motor records](../../site/guides/Serialization.md#standalone-planar-motor-records).

At 16 Hz, the shared Gravitas resolve accepted horizontal speeds of 8, 3,
and 0 for full, 3/8, and zero control. The free-fall actor retained speed 8.
Tests cover takeoff, descent admission, clipping, release, redeployment,
landing, and profile swaps. A manual command cancels the guide even at zero
travel. Cancellation now follows construction of the complete native target,
so a vertical overflow leaves the guide intact.

Mid-descent replay and transactional tuning rejection passed with JSON and
MemoryPack. Windows package mode and Ubuntu pinned-source mode each passed
4,076 `Release` tests and 3,945 `ReleaseLean` tests, including spatial descent
controls and both raw coverage gates. DocFX and assembled Pages checks passed.

On Ubuntu with pinned sources, a direct motor at 16 Hz held right and descent
with speed 8, gravity 16, terminal speed 1, and deceleration 4. The host accepted
each target without support. Six runs per case measured 32,768 full frames
after 4,096 warmup frames with tiered compilation off. Median times were
863 ns on `a1cc901`, 854 ns with full control, and 849 ns at 3/8 control.
All runs matched the expected pose and velocity and allocated 0 B.

`NavigationPlanarFrameBenchmarks` ran in both orders against the same baseline
with 600 measured pairs per scenario per revision. The three ordinary pairs
stayed at 0 B and the ladder pair stayed at 12,560 B. The ladder medians changed
from 3.02 to 3.65 ms in one order and 7.50 to 2.53 ms in the other. Timing
remains inconclusive. Local captures are under `artifacts/descent-steering`.

### 3. Move, Jump, and Fall

#### Move

[`WithMove()`](../../site/guides/Navigator.md#tune-planar-movement) opts into
the spatial Move acceleration defaults. Existing settings retain immediate
response. `MoveLocomotion2D` adds separate ground and air rates for acceleration
and braking, plus an optional air speed cap. Top-down uses the whole vector.
Side-view preserves tangent speed and applies the air cap before descent control.

Both motors bound the change toward desired velocity per fixed step. A direct
comparison covers ground acceleration, reversal, and release. Spatial Move
keeps its directional limits, friction response, and `Vector3d`
clamp. Planar support supplies a walkable normal and host-owned contact
properties. `NavMotor2D.ApproachVelocity` serves both planar modes and guided
legs. The motor's `LimitStep` replaces the Navigator's separate waypoint clamp
and bounds velocity changes with the same planar rounding rules.

The handler keeps voluntary velocity separate from accepted body velocity.
Commit scales clipped components and excludes carry, gravity, and authored
actions. Replacing gradual tuning preserves that state. Disabling it clears
the state. Move introduced [motor schema 3](../../site/guides/Serialization.md#standalone-planar-motor-records)
with matching tuning, superseded by Jump. Tests cover carrier replay and transactional rejection
through JSON and MemoryPack.

At 16 Hz with acceleration of 16 raw units, deriving speed from rounded travel
held the guide at one raw unit per step. Feeding the rounded projection back
into the next step also stalled diagonal acceleration. Both regressions now
exercise the retained vector. The guide projects it only for the proved step,
stays still while waiting, and bounds travel at the waypoint. Certified bends
use ground rates even when the air cap is zero. Gravitas checks wall clipping,
restarts, separate ground and air responses, braking, and landing.

Windows package mode and Ubuntu pinned-source mode each passed 4,098
`Release` tests and 3,965 `ReleaseLean` tests. Both assemblies passed the
full raw coverage gate in every run. DocFX and assembled Pages checks passed.

On Ubuntu, a direct top-down motor at 16 Hz alternated eight frames of full
right input and eight neutral frames with speed 8 and full host acceptance.
With tiered compilation off, six runs per case measured 32,768 frames after
4,096 warmup frames. All ended at (9216, 0) at rest and allocated 0 B.
Median time per frame was 814 ns on `5aaf335`, 813 ns with immediate response,
and 1,153 ns with `WithMove()`. The extra 340 ns applies to this opt-in
workload.

`NavigationPlanarFrameBenchmarks` ran in both orders against the same
baseline with pinned sources, 48 successful launches and 600 measured pairs
per scenario per revision. The three ordinary pairs stayed at 0 B and the
ladder pair at 12,560 B. Ladder medians went from 3.66 to 3.35 ms in one
order and 3.80 to 4.03 ms in the other. Timing remains inconclusive.
Local captures are under `artifacts/planar-move`.

#### Jump

[Side-view jump tuning](../../site/guides/Navigator.md#tune-side-view-jumps)
opts into the spatial impulse order. Gravity applies before launch. An extra
jump adds to remaining ascent. Settings-only jumps retain their previous arc.
A press requests a launch. Held frames extend an accepted jump without
spending another launch. The original hold window survives tuning changes.

`JumpAllowance.RegisterLaunch` reports exhaustion to both motors.
`JumpTiming` owns the inclusive wide-clock hold check and cooldown expiry.
Both dimensions use `Vector3d.Slerp` for angular interpolation. Side-view
embeds its normal in XY and can launch exactly along that normal. Extra
launches keep the original axis. The planar motor stages the timer before
guide admission and publishes it only on commit. Landing replenishes the
allowance and keeps a running cooldown.

A host accepting only the ascent remaining after gravity rejects the extra
impulse. It costs no launch. A sub-step impulse that rounds away leaves
gravity intact. Tests cover both, horizontal clipping, profile replacement,
clock changes, and malformed records. Jump introduced motor
[schema 4](../../site/guides/Serialization.md#standalone-planar-motor-records).
JSON and MemoryPack replay the launch axis, remaining horizontal motion,
hold window and cooldown. The outer Navigator stays at schema 4.

At 32 Hz with gravity 8, launch speed 4 and extra height 1, both motors peak
at 17/16 units after a tap and 33/16 after eight held steps. At 16 Hz a
shared Gravitas batch checks tap, hold, ceiling contact, fall and landing.
Repeated direct launch and hold cycles allocate 0 B after warmup.

Windows package mode and Ubuntu pinned-source mode each passed 4,120
`Release` tests and 3,984 `ReleaseLean` tests. Both assemblies passed the
full raw coverage gate in every run. DocFX and assembled Pages checks passed.

On Ubuntu, a standalone motor at 16 Hz launched every 32 frames with gravity
16, speed 4, full acceptance above the floor and a clamp on landing. The
tuned case added four held steps, extra height 1, cooldown 1/2 second and
zero surface influence. With tiered compilation off, six runs per case
measured 32,768 frames after 4,096 warmup frames. All ended grounded at rest
and allocated 0 B. Median time per frame was 840 ns on `2d4405f`, 821 ns
with settings only and 933 ns with tuning. The 112 ns difference includes
the longer airborne interval.

`NavigationPlanarFrameBenchmarks` ran in both orders against the same
baseline with 48 successful launches and 600 measured pairs per scenario
per revision. The three ordinary pairs stayed at 0 B and the ladder pair at
12,560 B. Side-view support medians went from 500 to 545 µs per pair in
one order and 523 to 522 µs in the other. Timing remains inconclusive.
Local captures are under `artifacts/planar-jump`.

#### Module ownership

Keep `ILocomotion : ITransient, IRecordable`. Hosts use the installed instances
to toggle modules, inspect continuation, and clear transient state. Move and
Jump now implement this contract in both dimensions. Share tuning through
[`CreateForActor()`](../../site/guides/NavMotor.md#share-tuning-across-actors).
A second handler cannot claim live modules or rebind their clock. The shared
handler owns discovery and retirement. A pooled spatial activation clears even
retained state. An ordinary profile edit preserves retained slots.

`JumpState2D` stages a candidate launch until the host accepts motion. A blocked
launch must cost nothing in either dimension. Spatial Jump currently registers
during traversal. [Dimensional Locomotion Parity](../2026-12-16-dimensional-locomotion-parity-plan.md)
owns the change to commit on acceptance and the review of shared jump state.

Planar motor schema 5 introduced child records for Move and installed Jump
with restore into the existing modules. Navigator schema 4 is unchanged. Tests
cover both entry points, both planar modes, Gravitas, and failed population.
Spatial regressions cover shared slope keys, disabled steering, and a disabled
Move restored mid-fall. At 16 Hz with gravity 8 the next speed was −0.5 instead
of −1 before preserving accepted velocity.

Windows package mode and Ubuntu pinned-source mode each passed 4,145
`Release` tests and 4,006 `ReleaseLean` tests. Core and Gravitas passed
all raw coverage gates. DocFX and the assembled Pages checks passed.

Compared with `1dd3084` on Ubuntu, the same 16 Hz jump workload above used
0 B after warmup with matching peak sums and final rest. Six runs per case in
alternating order measured median ns/frame of 876 → 917 with settings alone
and 1,156 → 1,141 with gradual Move and tuned Jump. The settings-only increase
did not repeat consistently in [TRB-Benchmark-017](../benchmark-signal-hardening-backlog.md#trb-benchmark-017---settings-only-jump-cost). The spatial flat-ground control
at 32 Hz with speed 8, acceleration 1,024 and full horizontal acceptance
measured 1,622 → 1,632 ns/frame and 0 B. All three used 4,096 warmup and
32,768 measured complete frames with tiering off. Setup allocates separate
modules and spatial slope keys.

`NavigationPlanarFrameBenchmarks` completed 48 launches and 600 measured
pairs per scenario per revision. The three ordinary pairs stayed at 0 B and
the ladder pair at 12,560 B. Side-view support medians changed from 774 to
476 µs per pair in one order and 470 to 512 µs in reverse. Timing remains
inconclusive. Local captures are under `artifacts/module-parity`.

#### Fall

[Side-view Fall](../../site/guides/Navigator.md#limit-side-view-fall-speed)
owns an optional terminal speed and the existing controlled descent tuning.
Positive gravity installs `FallLocomotion2D`. Top-down excludes it. The handler
retains signed vertical motion and Move controls horizontal response. Fall
derives `IsFalling` from that continuation and publishes the controlled flag
on commit. The ordinary cap remains physical when Fall is disabled.

Both motors use [FallSpeed.Clamp](../../../src/Trailblazer/Navigation/Motor/Locomotion/FallSpeed.cs)
after gravity and held-jump compensation. Planar gravity keeps its single fused
rounding. Spatial gravity keeps its rounded speed step. The old spatial check mixed
travel and velocity. At `6c796e3`, lowering the limit to 2 while falling at −10
produced +8. The new result is −2. At 16 Hz and gravity 8 both motors reach a
5/4 limit on step three, brake to 1/2 under control and return to 5/4 on release.

Gravitas covers air control, braking and a landing that accepts 2/16 of a
requested 3/16 step. [Motor schema 6](../../site/guides/Serialization.md#standalone-planar-motor-records)
requires vertical continuation and a side-view Fall child. JSON and MemoryPack
tests cover mid-fall replay, tighter limits and failed population. The outer
Navigator stays at schema 4. [Partial clipping without support](../2026-12-16-dimensional-locomotion-parity-plan.md#further-parity-findings)
remains a separate parity question.

Windows package mode and Ubuntu pinned-source mode each passed 4,162
`Release` and 4,021 `ReleaseLean` tests with full raw coverage for both
assemblies. DocFX passed with warnings treated as errors. The assembled
Pages check covered 490 rendered pages and 36 required files.

On Ubuntu with tiering off, six runs per case alternated baseline and candidate
at 16 Hz, gravity 8, with 4,096 warmup and 32,768 measured complete steps.
All measured 0 B. Four ordinary steps alternating with four controlled steps
(target 1/2, braking 8) covered 3,072 units uncapped in both builds. Median
time went from 890 to 893 ns/frame. Opting into the 5/4 limit covered 1,792
units at 868 ns/frame. Ordinary spatial fall at that limit went from 1,280 to
the expected 2,560 units and from 1,093 to 1,091 ns/frame.

`NavigationPlanarFrameBenchmarks` completed 48 launches and 600 measured pairs
per scenario per revision. Ordinary pairs stayed at 0 B and the ladder pair
at 12,560 B. Side-view support medians were 507 → 509 µs per pair in one
order and 509 → 490 µs in reverse. Timing remains inconclusive. Local captures
are under `artifacts/fall`.

### 4. Side-view carrier departure

[Side-view Platform](../../site/guides/Navigator.md#jump-from-a-moving-carrier)
keeps grounded carry by default. `WithPlatform()` opts into horizontal speed
transfer for native jumps only. The motor uses the same accepted launch that
spends the jump and requires exact horizontal acceptance. The launch step
already includes carry. Later steps add inherited speed to air input and
directed impulses, with all three using the same accepted travel fraction.
An accepted second jump, landing, disable, Platform replacement or reset ends
the transfer. Replacing only other modules preserves it.

Both dimensions sample a single attachment point and use the prepared inverse
timestep. The shared handler lifecycle owns module lookup and retirement.
[Spatial transfer](../../site/guides/NavMotor.md#leaving-the-platform) uses a
ground condition and medium transitions. Side-view has no gas transition on
takeoff and uses checked arithmetic on the horizontal anchor displacement.
Walking off gets no extra velocity. See the
[parity follow-up](../2026-12-16-dimensional-locomotion-parity-plan.md#further-parity-findings)
for the lifetime of the airborne contribution.

[Direct motor tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DPlatform.Tests.cs)
cover blocked and repeated jumps, clipping, air input, ownership, replay and
landing. Navigator tests exercise a rotating anchor, stale registration and
midair reload. Gravitas resolves a translating floor through launch, flight
and landing. Motor schema 7 requires the side-view Platform child and rejects
prior schemas. The outer Navigator stays at schema 4.

Windows package and Ubuntu pinned-source runs each passed 4,179 `Release`
and 4,036 `ReleaseLean` tests with full reported coverage in both assemblies.
DocFX passed with warnings treated as errors. Pages validation checked 492
rendered pages and 36 required files.

Against `66ba25d` on Ubuntu, one rider jumped from an anchor moving 1/8 unit
on launch, landed on step seven and rested for one step at 16 Hz. Six runs
per case alternated revisions with tiering off, 4,096 warmup and 32,768
measured complete steps. Default travel remained 512 units. Transfer covered
3,584 units. All runs allocated 0 B. Default median time went from 924 to
935 ns/frame, with transfer at 944. On one CPU the same medians were 921,
919 and 934 ns/frame.

`NavigationPlanarFrameBenchmarks` ran 600 pairs per scenario per revision.
Ordinary pairs stayed at 0 B and ladder pairs at 12,560 B. Side-view support
medians varied from 486 → 832 µs/pair to 542 → 515 in reverse order. A
single-CPU control with another 600 support pairs per revision gave 808 → 803
and 804 → 812 µs/pair. Timing differences were inconclusive. Local captures
are under `artifacts/carrier`.

### 5. Side-view steep slope sliding

[Side-view Slide](../../site/guides/Navigator.md#slide-down-a-steep-ramp)
is opt-in. A stationary or descending rider uses the latest steep, upward
witness within host probe range. A walkable floor wins. The
[Gravitas adapter](../../../src/Trailblazer.Gravitas/Planar/GravitasNavigator2D.cs)
only broadens the normal threshold on a completed miss. Both passes share
the work allowance. Incomplete sampling clears evidence.

The motor bounds travel along the downhill tangent. Input scales speed
by up to `SpeedControl` in either direction. Dividing by one plus material
friction keeps the Gravitas default useful and prevents reversal above unit
friction. A slide spends no jump, restores none, and adds no carrier motion.
On leaving the ramp, gravity resumes from the clipped downward speed. Only
the host can renew the witness. Motor schema 8 checks `InstalledKinds` and
the optional Slide record. The outer Navigator stays at schema 4.

Both motors share module ownership, tuning defaults and the downhill speed
and friction calculation. The planar motor keeps its vector bound, logical
facing and vertical reconciliation. [Spatial Slide](../../site/guides/NavMotor.md#slide-on-steep-ground)
retains ground acceleration and lateral steering. [TRB-Issue-166](issue-evidence.md#trb-issue-166---spatial-slide-reverses-under-braking-and-survives-support-loss)
covers braking and support loss.

[Standalone](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DSlide.Tests.cs),
[Navigator](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Slide.cs)
and [Gravitas tests](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Slide.Tests.cs)
cover both directions, clipped and blocked travel, floor preference, budget
exhaustion, evidence loss, landing, certified stages and replay.

Windows package and Ubuntu pinned-source runs each passed 4,204 `Release`
and 4,059 `ReleaseLean` tests with full reported coverage in both assemblies.
DocFX passed with warnings treated as errors. Pages validation covered 494
rendered pages and 36 required files.

#### Slide measurements

Compared with `f38b92e` on Ubuntu in Release at 16 Hz. The direct motor
and Gravitas runs alternated revisions in six runs per case with tiering
off and 0 B allocated after warmup. Times are medians of complete steps.

- **Direct motor.** Each eight-step cycle enters a frictionless ramp with
  normal (4/5, 3/5), spends five steps on it at speed 5 when enabled, falls
  one step and rests one step. With gravity 16, 4,096 warmup and 32,768
  measured steps, the ordinary profile traveled (0, −5,376) at 958 → 962
  ns/frame. Slide traveled (3,840, −6,400) at 1,069 ns/frame.
- **Bounded Gravitas.** One upright radius-1/2 capsule held still 1/16 unit
  above a 45° polygon with probe distance 1/4. Use zero Move speed, minimum
  positive gravity, full uphill braking and speed control 1 to hold identical
  poses. Use a 4,096 limit for each work counter and query scratch (128, 16).
  On one CPU with 128 warmup and 512 measured frames, a walkable hit
  (threshold 1/2) took 89 → 89 µs/frame. At threshold 3/4 an ordinary miss
  took 89 → 87 µs/frame. Enabling Slide found the steep face at 160 µs/frame.
  The second pass increased discovery/candidate/geometry work from 23/17/139
  to 46/34/278. [TRB-Benchmark-014](../benchmark-signal-hardening-backlog.md#trb-benchmark-014---side-view-slide-repeats-support-work-on-a-walkable-miss)
  later removed the second pass by ranking both kinds of support together.
- **Existing planar benchmarks.** `NavigationPlanarFrameBenchmarks` completed
  600 pairs per scenario per revision. Ordinary pairs stayed at 0 B and the
  ladder at 12,560 B. Blocked top-down medians varied from 383 → 346 to
  352 → 526 µs/pair. Another 600 pairs per revision on one CPU gave
  530 → 518 and 523 → 517 µs/pair. Supported side-view pairs on one CPU
  measured 797 → 796 and 792 → 798 µs/pair. Ordinary timing differences
  were inconclusive. Local captures are under `artifacts/slide`.

### 6. Flight

[Manual flight](../../site/guides/Navigator.md#fly-in-either-planar-mode)
requires an enabled Fly, body capability and a fresh host grant.
`NavMotor2D.TryPrepareFlight` handles both entry points before guidance or
carrier sampling. A denied or unavailable grant leaves ordinary input and
guidance in effect. Admitted flight cancels the route without completing a
held action. Guided Gas proofs landed in [phase 9](#9-navigator-integration-across-modules).

[FlightControl](../../../src/Trailblazer/Navigation/Motor/Locomotion/FlightControl.cs)
replaces the spatial motor's inline vertical speed and gravity compensation
calculations and serves side-view flight. Spatial rotation and trek rate stay
local. Both planar modes reuse Move acceleration, facing and clipped velocity
reconciliation. Top-down uses the same rounded distance bound as Move.
Side-view flight takes independent axes. Ordinary Move and Facing remain
horizontal. The first flight step uses accepted body velocity and a walkable
floor cannot turn a height correction into a launch.

The motor publishes flight at commit. An accepted landing ends it. A jump
hold and carrier transfer yield to Fly. Spent launches still count. Entering
unsupported descent after a jump starts an idle cooldown even under flight control.
[Motor schema 9](../../site/guides/Serialization.md#standalone-planar-motor-records)
retains active hover and clipped velocity. The outer Navigator stays at schema 4.
A host must renew its grant after restore.

[Direct tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DFlight.Tests.cs)
compare spatial and planar steering and exercise release and clipping.
[Profile tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DFlightProfile.Tests.cs)
cover ownership, retuning, transactional replay and incompatible state.
[Navigator](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Guidance.cs)
and Gravitas fixtures cover guide cancellation,
[wall contact](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.AcceptedMotion.Tests.cs),
and [two riders under one resolve](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs).

Windows package and Ubuntu pinned-source runs each passed 4,244 Release
and 4,095 ReleaseLean tests. Both assemblies reached 100% reported line,
branch and executable-method coverage. DocFX passed with warnings treated
as errors. Pages validation checked 498 rendered pages and 36 required files.

#### Flight measurements

Compared with `1c5d29c` on Ubuntu in Release on one CPU. The standalone
probe ran at 16 Hz with tiering off, 4,096 warmup frames and 32,768 measured
frames per process. Medians use six processes per case with paired
revisions in ABBA order. Each frame advances the context, prepares and
accepts the entire request, then closes the frame. All cases allocated 0 B.

Use speed 4, with full gravity compensation for flight. For the first
workload use acceleration 128, right, forward twice, neutral, then mirror
the inputs. Substitute right for forward on grounded Move. All cases
traveled 6,144 units. For sustained steering reverse horizontal input
every eight frames. Planar motors at acceleration 16 traveled 4,096 units.
Spatial flight at acceleration 128 traveled 8,192 units without hovering.

| Motor | Direction changes and hover (ns/frame) | Sustained steering (ns/frame) |
| --- | ---: | ---: |
| Top-down Move | 1,322 → 1,046 | 1,398 → 1,254 |
| Side-view Move | 1,341 → 1,134 | 1,489 → 1,317 |
| Spatial Fly | 1,494 → 1,465 | 1,559 → 1,506 |
| Top-down Fly (new) | 992 | 1,234 |
| Side-view Fly (new) | 1,095 | 1,384 |

Early controls showed a 2–4% increase for side-view Move and spatial flight
across both run orders. Skipping a zero vertical multiply alone left a
spatial increase. Neutral spatial flight now skips both basis transforms.
Move and Fly preserve velocity on exact acceptance and compare squared
speeds before computing a length for rescaling. Spatial timing ranges
still overlap, so the small differences are inconclusive.

`NavigationPlanarFrameBenchmarks --filter "*TopDownBlocked*" "*SideViewSupport*"`
ran 600 pairs per scenario per revision on one CPU with 0 B allocated.
Blocked top-down varied from 534 → 543 to 554 → 541 µs/pair. Supported
side-view measured 807 → 799 and 824 → 814 µs/pair. These runs do not
establish a general Navigator speedup.

### 7. Swimming

[Planar Water](../../site/guides/Navigator.md#swim-in-either-planar-mode) uses
the accepted host contact in both entry points. A wet actor can brake,
float or sink without active swim permission. Fresh contact takes priority
over manual flight and guidance. A stale or absent sample cannot drive
the next swim. Unknown contact suspends elapsed exposure and a dry result
clears it. Guided Liquid traversal landed in [phase 9](#9-navigator-integration-across-modules).

[WaterControl](../../../src/Trailblazer/Navigation/Motor/Locomotion/WaterControl.cs)
owns drag, buoyancy and exposure timing for both dimensions, replacing inline
math in spatial traversal and `WaterLocomotion.UpdateDiveTime`. Spatial exit
clears Water once. Planar Move, Fly and Water share bounded acceleration and
component clipping. The host reports top-down exposure or side-view surface
height. Gravitas samples once at the resolved pose.

Side-view breach uses the existing launch checks, jump direction and hold
lifecycle. A jump spends a launch only on a confirmed dry exit beyond the
unassisted step. A wet result preserves the accepted pose without banking
a second impulse. The [parity follow-up](../2026-12-16-dimensional-locomotion-parity-plan.md#further-parity-findings)
covers entry speed and breach commitment.

[Direct tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DWater.Tests.cs)
compare spatial and planar swim forces and timing.
[Profile tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DWaterProfile.Tests.cs)
and [Navigator replay](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.WaterSerialization.cs)
cover replacement, clipped continuation, transactional rejection and fresh
contact after loading. This phase used motor schema 10 for both entry points. The
outer Navigator stays at schema 4.
[Gravitas](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs)
checks two swimmers under one resolve.

Windows package and Ubuntu pinned-source runs each passed 4,270 Release
and 4,118 ReleaseLean tests. Both assemblies reached 100% reported line,
branch and executable-method coverage. DocFX passed with warnings treated
as errors. Pages validation checked 503 rendered pages and 36 required files.

#### Swimming measurements

Compared with `acc88c6` on Ubuntu in Release. Run one standalone motor on
one CPU at 16 Hz with tiering off. Advance the context, prepare, accept the
full target and close each frame. The medians below use six processes per
case with paired revisions in ABBA order, 4,096 warmup and 32,768 measured
frames. All runs allocated 0 B and matched exact travel.

Use Move speed 4 on dry ground or in top-down play. For swimming, keep the
actor submerged with swim speed 8, half drag and neutral buoyancy.

- **Changing direction.** At acceleration 128 use right, forward twice,
  neutral, then mirror the commands. Use right for forward on grounded
  side-view Move. Each actor traveled 6,144 units.
- **Sustained input.** Reverse horizontal input every eight frames.
  Planar actors at acceleration 16 traveled 4,096 units. The spatial
  swimmer at acceleration 128 traveled 8,192 units.

| Motor | Changing direction (ns/frame) | Sustained input (ns/frame) |
| --- | ---: | ---: |
| Top-down Move | 1,006 → 1,008 | 1,222 → 1,234 |
| Side-view Move | 1,053 → 1,046 | 1,298 → 1,266 |
| Spatial Water | 1,624 → 1,456 | 1,564 → 1,508 |
| Top-down Water (new) | 1,011 | 1,237 |
| Side-view Water (new) | 1,007 | 1,206 |

An early side-view Move run went from 1,159 to 1,243 ns/frame. Reversing
the order on two CPUs narrowed the increase to 1–3%. Planar steering now
returns an admitted target directly, skips rate selection at steady speed
and avoids slope projection on flat ground. Spatial steering skips basis
transforms on neutral input. The final ordinary Move ranges overlap.

`NavigationPlanarFrameBenchmarks --filter "*TopDownBlocked*" "*SideViewSupport*"`
completed 600 pairs per scenario per revision on one CPU with 0 B allocated.
Blocked top-down medians varied from 526 → 516 to 496 → 499 µs/pair.
Supported side-view measured 797 → 783 and 761 → 753 µs/pair. These
specific workloads do not establish a general Navigator speedup.

### 8. Climbing and mantling

[Side-view Climb](../../site/guides/Navigator.md#climb-a-side-view-ladder)
runs through `NavMotor2D` with or without a Navigator. Bind a resolver per
actor and send signed input each step. Enabled Water with fresh contact takes
priority over Climb, then Fly. A grip bypasses ordinary travel and carry.
An active mantle needs fresh clearance to the pinned target and ends on exact
accepted arrival with walkable support.

[`ClimbControl`](../../../src/Trailblazer/Navigation/Motor/Climbing/ClimbControl.cs)
replaces inline spatial descent filtering, ledge eligibility and detach
direction calculations. Planar travel reuses the motor's step limit and
the same accepted-segment check as guidance. Reach applies on entry.
Rechecking exact reach after every rounded step dropped a zero-tolerance
grip on an incline. Continued travel requires the same kind, ID, lifetime and
host permission. A displaced rejection releases the grip without spending
a jump. The [parity follow-up](../2026-12-16-dimensional-locomotion-parity-plan.md#further-parity-findings)
tracks identity reuse and early shelf contact.

[Motor tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DClimb.Tests.cs)
exercise finite travel, rounding, clipping, detach commitment and reset.
[Profile tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DClimbProfile.Tests.cs)
and [Navigator replay](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.ClimbSerialization.cs)
cover replacement and transactional restore. Motor schema 11 requires center
and velocity, preserves the grip and exit, and leaves host probes on the live
shell. Navigator remains at schema 4. Both planar modes retain once-only
authored actions. The [Gravitas ladder](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Traversal.Tests.cs)
also verifies that a manual grab cancels the action, then commits occupancy
on the shelf through collision resolution.

Windows with packages and Ubuntu with CI-pinned sources each passed 4,303
Release and 4,148 ReleaseLean tests. Both assemblies passed the full raw
line, branch and executable-method gate in every lane. The subsequent
clock-reset case passed in all four focused reruns. DocFX built without
warnings. Pages validation checked 509 rendered pages and 36 required files.

#### Climbing measurements

Compared with `73ac5f0` on Ubuntu, .NET 10 Release, with the pinned stack.
For one standalone actor at 16 Hz, advance the context, prepare, accept the
full target, commit and close the step. Use speed 4, acceleration 128 and
three positive inputs, neutral, three negative inputs, neutral. Warm 4,096
frames and measure 32,768 with tiering off. Each process traveled 6,144 units
and allocated 0 B. A side-view ladder from (0, 0) to (0, 1) with a fresh
probe each frame measured **1,132 ns/frame** across six runs (median).

For existing paths use one caller binary against both revisions, with six
processes each in ABBA order on one CPU and BAAB on another. Top-down Move
first measured 938 → 960 ns/frame with separate caller builds. The identical
caller comparison gave 953 → 979 and 968 → 955 ns/frame. Grounded side-view
Move measured 1,048 → 1,028 and 1,029 → 1,036. Spatial ladder travel measured
1,318 → 1,298 and 1,318 → 1,291. These timings do not establish zero overhead.

`NavigationPlanarFrameBenchmarks --filter "*SideViewLadder*" "*SideViewSupport*" "*TopDownBlocked*"`
measured 600 pairs per scenario per revision. Authored ladder medians were
5.96 → 6.06 and 6.05 → 6.05 ms/pair. Both revisions allocated 12,560 B for
two immediate A\* requests, six physics steps and two completions.
[TRB-Benchmark-015](../benchmark-signal-hardening-backlog.md#trb-benchmark-015---separate-guided-ladder-acquisition-and-action-allocations)
tracks isolation of those costs.

The ordinary pairs allocated 0 B, including a reverse-order rerun on another
CPU. Blocked top-down medians ranged from 495–510 to 502–511 µs/pair.
Side-view support rose from 761–770 to 788–801 µs/pair in BenchmarkDotNet.
To isolate that increase, call the same fixture's `Setup`, `SimulatePair`
and `Cleanup` directly from one fixed executable. Alternate the two builds
in BAAB order, six processes per revision. The median of process medians
reversed to 680 → 657 µs/pair with 10 warmup and 100 measured pairs.
Swapping only the core DLL with 128 warmup and 400 measured pairs gave
672 → 660 with tiering on and 140 → 131 with it off. The timing difference
depends on the harness. Recheck with a representative host before drawing
a throughput conclusion.

### 9. Navigator integration across modules

[Guide a swimmer or flyer](../../site/guides/Navigator.md#guide-a-swimmer-or-flyer)
walks through the host contract. Both modes use the existing A* and Flow
medium-state graph, action tokens and scheduler. The planar request now
distinguishes each endpoint medium and the media allowed along the way.
Ordinary edges retain their medium. Side-view Solid uses a supported capsule
anchor. Gas and Liquid use the cell center with a full-body sweep. The
profile-based [direct APIs](../../site/guides/Pathing.md#planar-guides-across-media)
work without a motor.

`Navigator2D` also filters intermediate legs by the body's Fly and Swim
capabilities. It passes guided intent to the motor's existing flight and
water controls. Water, grip and flight outrank ordinary jump and fall.
Only an admitted manual override leaves the route. A missing module or grant
can pause guidance while passive movement continues. Accepting a clip updates
pose and occupancy. Only an accepted anchor or proved final region advances
the lease. `AcceptPlanarAnchor` replaces separate top-down and side-view
action holds and advancement. The controller retains its medium until the
host completes the exact action with fresh evidence and a resolved cell.

Spatial and planar routes share `NavigationMediumStateRef` and the retained
lease's transition validation. Spatial `NavSteering` receives the physical
medium separately. The [parity follow-up](../2026-12-16-dimensional-locomotion-parity-plan.md#further-parity-findings)
records the accepted-landing comparison. The planar motor record stays at 11.
[Navigator schema 5 and trek schema 3](../../site/guides/Serialization.md#planar-navigator-records)
restore current and requested media independently. After a free leg crosses
a seam, capture uses the accepted cell so the host can unload the old sector.

[Round trips](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Media.cs),
[recovery](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.VolumeRecovery.cs)
and the [shared Gravitas batch](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Media.Tests.cs)
cover both modes, failed admission, blocked and partial motion, stale
publication and exactly-once completion. Replay includes JSON and Standard
MemoryPack, rejected records and removal of the departure map.

Both profiles built and passed on Windows with published packages and
Ubuntu under WSL with pinned sources. Each Release lane passed 4,170 core
and 180 adapter tests. Each ReleaseLean lane passed 4,022 and 169.
All four raw coverage gates reported full lines, branches and executable
methods for both assemblies. DocFX, the assembled Pages checks, formatting
and independent review passed. Rebuild consumers of the extended trek
overloads. The old ladder caller produced `MissingMethodException` until
paired with the matching build.

#### Navigation measurements

Compared the working tree with `3275c32` on Ubuntu under WSL, .NET 10
Release, pinned sibling sources, one CPU and tiered compilation disabled.
A temporary console probe used the real `Navigator2D` frame sequence
at 16 Hz, one radius-¼ actor, two adjacent unit cells, full target
acceptance and no cell event listeners. Warm 4,096 frames, then measure
32,768 with `GC.GetAllocatedBytesForCurrentThread`. Run both modes with
Gas and Liquid. Use speed 4, acceleration 128, zero drag, neutral buoyancy
and full gravity compensation.

- Grant manual flight or supply wet contact and manual swim. Alternate
  right and left every frame inside the cell, then repeat in a separate
  run with four right and four left frames per cycle. The first pattern
  allocated 0 B and the second 262,144 B on **both revisions** across
  two processes each in baseline, candidate, candidate, baseline order.
  [TRB-Benchmark-016](../benchmark-signal-hardening-backlog.md#trb-benchmark-016---isolate-allocation-on-planar-cell-crossings)
  isolates the cost to returning empty occupancy buckets.
- For the new A* legs, use speed 1/4096 and the same frame counts to
  travel exactly ½ unit during measurement. The first 24,576 measured
  frames stayed inside one cell and allocated 0 B. The last 8,192 included
  the first crossing and allocated 664 B, or 1,008 B in the first case
  of each process. Manual movement reproduced that split on both revisions.

  The median of three process means per case ranged from 100 to 101 µs
  per guided frame, including the actual swept proof. The baseline has no
  equivalent guided volume path.

Run `NavigationPlanarFrameBenchmarks` with the three Phase 8 filters in
baseline, candidate, candidate, baseline order. Each revision measured
600 pairs per scenario. Blocked top-down and side-view support stayed at
0 B with medians of 515–526 → 513–519 and 783–803 → 784 µs per pair.
Ladder trips initially grew from 12,560 to 12,592 B. The search now owns
the immutable route request and the route worker reads it by reference.
Removing that second copy reduced each pair to **12,288 B**.

Ladder medians moved from 5.97–6.10 to 6.16–6.18 ms per pair. On another
CPU, drive the same fixture directly with each revision's rebuilt benchmark
and core assemblies. Warm 64 pairs and time 120 per process, six processes
per revision in reverse order. Median process medians reversed from
6.18 to 6.04 ms with tiering and from 1.51 to 1.49 ms without. Allocations
matched BenchmarkDotNet. The timings do not establish a consistent change.

### Whole-feature review

Reviewed `7588638..f566141` through standalone, Navigator and adapter callers.
The [guide](../../site/guides/Navigator.md#guide-a-swimmer-or-flyer) covers
three corrections. Passive water suspends a Solid route, including scheduled
requests. A displaced swimmer or flyer can return to an unstarted action.
Moving toward a volume waypoint preserves gravity, buoyancy and momentum on
the perpendicular axis. A reached anchor still holds for acceptance. Tests
compare the standalone and guided targets and complete the displaced action
under both A* and Flow.

The shared handler now walks its fixed slots for reset, spatial reactivation
and planar staged transfer. Each mode retains its discovery order. Repeated
spatial liquid entry dropped from 40 B to 0 B per entry
([TRB-Benchmark-018](../benchmark-signal-hardening-backlog.md#trb-benchmark-018---spatial-liquid-entry-allocated-a-module-iterator)).
The public planar `Locomotion.JumpCount` reports the actor's spent allowance.
Grounding skips the impulse state reset for settings-only Jump. The
[matched comparison](../benchmark-signal-hardening-backlog.md#trb-benchmark-017---settings-only-jump-cost)
retained the jump peaks and 0 B per warmed frame. No record shape changed.

The [parity plan](../2026-12-16-dimensional-locomotion-parity-plan.md) owns jump
commitment, including the settings-only planar comparison, and the remaining
module and handoff decisions. [TRB-Issue-167](../issue-tracker.md#trb-issue-167--spatial-handler-can-remove-jump-during-traversal)
closed the gap for direct spatial handler edits during traversal. The
[resolved signals](../benchmark-signal-hardening-backlog.md#closed-signals)
cover ladder trips, empty occupancy buckets and settings-only Jump timing.

On Windows with packages and Ubuntu under WSL with pinned sources, each
Release lane passed 4,178 core and 180 adapter tests. ReleaseLean passed
4,030 and 169. Both assemblies met the full line, branch and executable-method
gate in all four lanes. Reran the extended action and complete-frame
allocation checks in each lane after independent review.

#### Hardening measurements

Repeat the [navigation workloads](#navigation-measurements) against
`f566141` in baseline, candidate, candidate, baseline order on CPU 3.
Each process ran both modes in Gas and Liquid, with exact travel, 0 B
before crossing and the same 664 B first crossing (1,008 B in the first
case). Process means ranged from 96–108 µs/frame before and 99–110 after.

BenchmarkDotNet measured 600 pairs per revision per scenario. Blocked
top-down and supported side-view stayed at 0 B and the ladder at 12,288 B
per pair. Median µs/pair ranged from 522–533 → 523–531, 779–790 → 794–810
and 6,165–6,197 → 6,158–6,373 respectively. Drive the same three fixtures
directly on CPU 2 in reverse order, six processes per build with 64 warmup
and 240 timed pairs. With tiering, median process medians were 410 → 410,
678 → 669 and 5,751 → 5,836 µs/pair. Without tiering they were 75 → 76,
129 → 136 and 1,426 → 1,418. The support difference reversed with the
harness. These timings do not establish a consistent throughput change.

### Checks for each runtime slice

When a planar slice reveals a better host contract for 3D, capture the
scenario and proposed verification under [further parity findings](../2026-12-16-dimensional-locomotion-parity-plan.md#further-parity-findings).
Resolve regressions introduced by the current slice before closing it.

Exercise exact requested and accepted motion through direct `NavMotor2D`,
`Navigator2D`, and the Gravitas prepare/resolve/commit batch. Where logic is
shared, verify both dimensions through their production entry points and
name the common owner and the paths it replaces in the phase record. Cover
enabled and disabled profiles, support or permission loss, fixed-frame
replacement, reset, and transactional population for new durable state. Run both
build profiles and the full raw coverage gate. Compare warmed allocation and frame measurements
with the committed baseline when a motor hot path changes. Update the matching
guide and public XML for each new API or behavior and record the result here.
