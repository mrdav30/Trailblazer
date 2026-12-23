# Configurable Trek Speeds

**T1 and T2 complete. T3 is next.** See [current setup and examples](../site/guides/NavMotor.md#configure-move-speeds).

Give a guard, a truck and a penguin the same Moderate order.
Each actor should move at its own pace. The penguin should keep the order
when it enters water and start swimming at its usual swimming pace. The
caller should be able to write the order before it knows who will receive it.

Commit `c641f45d` lets a host [choose a guided rate](../site/guides/Navigator.md#choose-speed-on-a-guided-leg).
Define what that choice means on a standalone motor, either Navigator
and the Gravitas adapters. Cover top-down, side-view and spatial actors
before [movement groups and local steering](2026-12-22-movement-groups-and-local-steering-plan.md).
Keep speed resolution independent of neighbor discovery and usable
without a Navigator. A host supplying its own motion can still omit the motor.

## Configure once, issue orders anywhere

These are **proposed API sketches** for T1 review. The names and signatures
are provisional. The examples describe full forward input on level ground
or in open water, before drag, acceleration and collision resolution.

```csharp
// Profile authoring, in world units per second.
var guard = new TrekSpeeds(slow: 2, moderate: 5, fast: 9);
var penguin = new TrekSpeeds(slow: 1, moderate: 2, fast: 3);
var swimming = new TrekSpeeds(slow: 4, moderate: 10, fast: 20);

// Use the same speed choices in planar and spatial profile setup.
var profile = builder.WithSpeeds(penguin).WithWater(speeds: swimming).Build();

// The host can define a pace once and use it in either dimension.
var escort = TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(7, 2));
navigator.ApplyInputTrekRequest(direction: heading, speed: TrekSpeed.Moderate);
navigator2D.Simulate(input.WithSpeed(escort));
```

| Host choice | Expected behavior |
| --- | --- |
| Send Moderate to both actors | The guard targets 5. The penguin targets 2 on land and 10 in water. |
| Send the escort order | The guard targets 3.5. The penguin targets at most 3 on land and 3.5 in water. |
| Retune the guard's Moderate speed to 6 | A continuing Moderate order follows the new preset. Escort still requests 3.5. |
| Apply a 50% slow to the penguin | Moderate targets 1 on land and 5 in water. The guard and shared tuning stay unchanged. |

- **`TrekSpeeds` configures base speeds.** Give the profile an immutable
  default set. Let Water, Fly and Climb supply their own sets. Keep easy
  setup with defaults or a single maximum. An explicit set defines all
  three speeds for that locomotion, including Fast. Avoid a second writable
  maximum for the same axis. Preserve separate lateral and vertical limits.
- **`TrekSpeed` expresses one order.** Prefer replacing the public
  `TrekRate` enum with one immutable choice of Stationary, Slow, Moderate,
  Fast or a nonnegative `Fixed64` speed. Hosts can name any numeric choice
  or vary it each frame. No motor lookup, custom registry or parallel
  rate and override fields. Resolve named intent when preparing the step.
- **`motor.SpeedMultiplier` applies actor-wide effects.** Default to one.
  The host combines haste, slow and equipment effects. The motor applies
  the resulting factor once to voluntary propulsion. Native control,
  friction and drag still apply. Keep effects out of shared profiles.
- **The host owns lock-on.** Speed never selects a facing policy. Prefer
  retiring spatial `IsLockedOn` in favor of existing controls in both
  dimensions, subject to the migration check below.

## T1 — Current behavior and design review

**Measured and agreed on 2026-12-23.** The calls above
are proposals. The measurements below use the existing public API.

### T1.1 — Where the order lives

| Caller | Today | Recommendation |
| --- | --- | --- |
| [Spatial motor](../../src/Trailblazer/Navigation/Motor/Trek/TrekRequest.cs) | `Rate` defaults to Stationary, including on an omitted spatial trek rate. | Preserve the default. Keep movement speed independent of action flags. |
| [Spatial Navigator](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.Guidance.cs) | `ApplyGuidedTrekRequest` stores the rate. `SetGuidedTrekRate` can change it. Manual input ends the trek. | Persist the order. Guard changes against reentrancy and an open frame. Keep accepted `Navigator.Speed` distinct. |
| [Planar motor and Navigator](../../src/Trailblazer/Navigation/Motor/Trek/TrekRequest2D.cs) | Even a default request uses Fast. `WithRate` survives chained builders but affects just that frame. Null movement can follow guidance. | Keep Fast as the default. Let a trek supply a persistent speed. An omitted frame speed inherits it. Explicit Fast and Stationary must both override it. |
| Direct steering | [PlanarMovement](../../src/Trailblazer/Navigation/PlanarMovement.cs) accepts a rate and selector each step. A spatial host passes the heading and `ApproachTarget` to the motor. | A direct host keeps its own order. Share the same choice of speed without requiring a controller or another steering session. |
| Motor omitted | Spatial manual input can carry a rate without driving travel. Planar input rejects non-Fast rates. Both controllers support a distance per frame. | Keep host distance in world units. Reject an explicit motor speed before cancelling a guide. Preserve heading and allow explicit facing with Turning. |

For the proposed calls below, `pace` can be `TrekSpeed.Moderate` or
`TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(7, 2))`. These are
**partial sketches**. The host supplies pose, permissions and resolution.

```csharp
// Direct input
var spatial = new TrekRequest { Direction = heading, Speed = pace };
var planar = new TrekRequest2D(move, jumpRequested: false).WithSpeed(pace);

// Integrated guidance, one order per trek
navigator.ApplyGuidedTrekRequest(query, speed: pace);
navigator2D.ApplyGuidedTrekRequest(goal, policy, algorithm, budget, speed: pace);
sideView.ApplySideViewGuidedTrekRequest(start, goal, policy, algorithm, budget, speed: pace);
navigator.SelectGuidedSpeed = (direction, requested) =>
    Hold(direction) ? TrekSpeed.Stationary : requested;
navigator2D.SelectGuidedSpeed = (leg, requested) =>
    Hold(leg) ? TrekSpeed.Stationary : requested;

// Direct guidance, one order supplied by the host each step
var proposal = PlanarMovement.Simulate(motor2D, steering2D, speed: pace);
spatial.Direction = steering.Simulate(actor, out var action);
if (action is null && motor.Simulate(spatial, out var travel,
    out var carry, out var rotation, steering.ApproachTarget))
{
    ResolveAndCommit(travel, carry, rotation); // Host operation
}
```

Use the direct spatial example on an ordinary leg only. Handle a pending
action before submitting movement. A selector receives the remaining
planar leg or the spatial heading at most once on a nonzero sample. It
chooses a speed for that step. Do not persist the result or overwrite the
original order on a hold, clip or abort. A proposal may still fail clearance.

For both Navigators, install a replacement speed only when the controller
accepts a trek, including scheduled admission. A refused replacement
keeps the prior order. Use `SetGuidedTrekSpeed(pace)` between frames to
change it. A planar frame override feeds the selector for that step only.
Preserve omission through every input builder. Reset the order on trek
retirement. Gravitas should pass through the same commands and commit
the speed derived from resolved motion.

#### Configuration and compatibility

- Today a spatial vehicle starts at 0.1/0.25/0.5. Planar settings require
  a single maximum. Spatial Move exposes mutable Slow, Moderate, Fast,
  lateral and backward fields. Both profile families copy modules with
  `CreateForActor()`. Give each actor its own installed modules while
  sharing immutable tuning.
- **Prefer three unambiguous setup choices.** Omit tuning for native
  defaults. Supply only a maximum for default 20% / 50% / 100% proportions
  in Move, Water and Fly. Keep maximum-only Climb at full speed for all
  moving names. Supply a complete set for independent named speeds.
  Climb applies to side-view and spatial actors only. For example, the
  proposed Water calls are `WithWater()`, `WithWater(maxSpeed: 18)` and
  `WithWater(speeds: swimming)`. Omitting the module keeps it absent.
- Today spatial Water and Fly read live Move ratios. Planar uses fixed
  ratios. Prefer explicit scaling at setup (proposed `guard.ScaleTo(18)`)
  for a guard that should swim at 4/10/18. A maximum of 18 alone gives
  about 3.6/9/18. Retuning or disabling Move should leave the installed
  swim, flight and climb settings alone. Replacing Water changes how the
  next swim step resolves a named order. Keep an explicit zero distinct
  from missing tuning. Scaling an all-zero set to a positive maximum
  has no defined proportions. Ask for an explicit set in that case.
- **Breaking changes.** Inventory enum constants in switches and optional
  arguments, `Rate`, `WithRate`, `SetRequest`, controller methods and
  overrides, `SelectGuidedRate`, `SetGuidedTrekRate`, profile fields,
  factories and `PlanarMovement.Simulate`. Require a downstream rebuild.
  Replace the internal [TrekSpeed](../../src/Trailblazer/Navigation/Motor/Trek/TrekSpeed.cs)
  helper with the shared resolver. Use one selector per controller.
- Version standalone records as well as enclosing records. Spatial
  [Navigator](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.Serialization.cs)
  currently writes schema 11, accepts 10 and saves the request and lock.
  Spatial motor and request have no independent schema guard. Planar
  Navigator schema 6 has no persistent speed. Motor schema 16 checks
  settings against the shell. Stage validation before mutation, including
  changed module records. Reject obsolete shapes explicitly. Document a
  fresh snapshot or host migration, target rebinding and replay implications.

### T1.2 — What moves on each frame

Public direct motors and motor-only Navigators matched across **284 pairs**
of proposals and accepted states, including a half clip, abort and retry.
Use flat Solid support, zero gravity, identity spatial rotation, Forward
in space and Right in both planes. The spatial guard uses 2/5/9, sideways
3 and backward 4. Both planar modes use maximum 9. No planar preset
currently expresses 2/5/9. These are raw Q32.32 displacements for the
first three full-input steps at acceleration 1,024. Instant planar
movement gave the same values.

| Tuning | Hz | Slow | Moderate | Fast |
| --- | ---: | ---: | ---: | ---: |
| Spatial defaults | 16 | 26,843,546 | 67,108,864 | 134,217,728 |
| Spatial defaults | 32 | 13,421,773 | 33,554,432 | 67,108,864 |
| Spatial guard | 16 | 536,870,912 | 1,342,177,280 | 2,415,919,106 |
| Spatial guard | 32 | 268,435,456 | 671,088,640 | 1,207,959,553 |
| Either plane | 16 | 483,183,821 | 1,207,959,552 | 2,415,919,104 |
| Either plane | 32 | 241,591,911 | 603,979,776 | 1,207,959,552 |

At 32 Hz the guard's half-input Fast step was 603,979,777 against
603,979,776 in both planes. Preserve the operation order for existing
traces. A one-unit raw difference can matter on the next frame.

Repeat at acceleration and braking 32 and with instant planar movement.
Send Slow, Moderate, Fast, Fast with half acceptance, Fast, half-stick
Fast, Slow, Stationary, Fast twice, zero-stick Fast, abort Fast and retry.
At 32 Hz the gradual guard and planar proposals start at 1, 2, 3, 4
units/s. Step four accepts 268,435,456 raw units, giving velocity
8,589,934,592 raw. The next two targets produce 3 and 4 units/s.

**Braking needs a decision.** Slow then Stationary produces 3 then 2
in space but about 1.8 then zero in either plane. This is
[documented](../site/guides/NavMotor.md). Releasing input at Fast allows
gradual braking in both. Preserve the existing stop contracts for this
change. Avoid promising that Stationary freezes an actor immediately.
A numeric zero should behave like Stationary in the same mode.

#### Guided acceptance

Replay [controller composition](done/2026-12-22-controller-composition-and-actor-identity-plan.md)
with 64 separate A\* lanes, Steering and Motor. Use Fast 4, select Moderate
2 on frame 3, Stationary on frame 4 and the original order thereafter.
Compare direct modules with each Navigator for 36 steps at 32 Hz.
All 6,912 paired actor steps matched on proposed travel or target and
accepted position. Spatial reached the bend at frame 10 and the end at
18. Top-down reached the bend at 19 and the end at 35. Side-view reached
the end of a supported straight leg at 19.

A direct spatial host must report acceleration from consecutive accepted
velocities. Leaving it zero triggered fallback braking on the second step
and broke parity. Derive velocity from accepted travel, then acceleration
from the velocity change, both multiplied by the inverse step. Pass the
accepted foot and current approach point. Never scale the heading again
to encode a second speed choice.

### T1.3 — Which speed wins?

**Direction can make Slow faster.** At 32 Hz every moving rate on the
[spatial guard](../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Velocity.cs)
gave 4 backward and 3 sideways. Normalized back-right gave raw X/Z
(+322,122,547, −322,122,547) for all three. Forward-right gave equal
components of 223,351,800, 345,272,257 and 381,990,351 in order.
Make direction a constraint. Slow at 2 should stay within 2 regardless
of heading. Preserve the ellipse for directions it already limits.

[TRB-Issue-172](issue-tracker.md#trb-issue-172---zero-sideways-speed-leaves-a-spatial-traversal-open)
fixed division by zero on land and in water after T1. Preserve the
zero-strafe behavior, tiny positive limits and independent lateral
momentum when implementing the shared resolver.

#### Swimming, flight, climbing and sliding

Use fresh motors with gravity and drag zero, deep Liquid (surface 100)
or Gas, speed 18 on available axes, acceleration 2,048 and unit swim
acceleration modifier. At 32 Hz full input on either axis separately
produced these raw steps in both media. At 16 Hz each value doubled.

| Setup | Slow | Moderate | Fast |
| --- | ---: | ---: | ---: |
| Spatial with guard Move | 536,870,912 | 1,342,177,280 | 2,415,919,104 |
| Either plane | 483,183,821 | 1,207,959,552 | 2,415,919,104 |

- Disabling Move left propulsion available. Setting ground Fast to zero
  made spatial Moderate target 18. Planar Moderate still targeted 9.
  Planar volume constructors reject a zero maximum. With spatial
  horizontal maximum zero and lateral capacity 18, swimming stopped on
  both axes but flight still climbed at 10. Keep capabilities separate
  from tuning. Provide independent vertical tuning where supported.
- At 32 Hz spatial Moderate Forward with `MoveSpeedMultiplier` 0, ½, 1
  and 1½ gave ground steps of 0, 335,544,320, 671,088,640 and 1,006,632,960.
  `MaxHoritzontalSpeedInDirection` always returned 21,474,836,481 raw
  speed. It takes local input and omits the actor effect. Share the
  motor's directional calculation with a clearly named query. State the
  input space and return the voluntary target before acceleration. Use
  accepted velocity for actual progress.
- At Moderate with half Forward and half Up the same factors gave
  spatial swim velocities (0, 5), (2.5, 5), (5, 5), (7.5, 5). Flight
  stayed at (5, 5). Half water drag at unit factor yielded (2.5, 2.5).
  Move currently owns spatial water drag as well as the effect.
- At 32 Hz, spatial and side-view actors climbed a ladder at 4 with
  acceleration 2,048. Stationary held and each moving rate rose ⅛.
  On a frictionless slide with normal (0.8, 0.6), speed 5, half control
  and Right input, Stationary gave velocity (3, −4). All moving rates
  gave (4.5, −6). Zeroing the spatial Move multiplier changed neither test.

#### Recommended operation order

1. Resolve the active set. Require `0 ≤ Slow ≤ Moderate ≤ Fast`, including
   equal values and all zero. Reject unordered legacy tuning on migration.
   Bound numeric requests by the active set's Fast. Use one voluntary
   speed budget for combined axes so diagonals cannot exceed it. Preserve
   analog magnitude below one. Give a vertical-only flyer a positive
   flight set and a zero horizontal limit. An all-zero flight set permits
   no voluntary flight on any axis.
2. Constrain by direction and native control, apply the actor factor once,
   then terrain response. A guard requesting 90 with half speed gets
   9 × ½ = 4.5. Fast with 1.5× haste targets 13.5, or about 10.8 on a 0.8
   slope factor. Treat speed presets as base values. A hard limit of 10
   would cap 13.5 at 10 after effects. Defer that extra API until a host
   needs it. Pin fixed-point multiplication order with raw tests.
3. Scale walking, air and controlled descent steering, swimming, flight,
   climbing and voluntary slide control. Bound slide input by its native
   control range. Preserve passive sliding, jump impulse, gravity, terminal
   velocity, buoyancy, platform motion, pushes, turn rate and authored
   mantle targets. Keep acceleration, drag, integration and collision
   resolution in their existing stages. A zero factor removes propulsion
   while momentum and physical forces can still move the actor.

For example, give a flyer 4/10/18 with ascent limited to 6. Full Up at
Moderate targets 6 and a numeric 3.5 targets 3.5, even when horizontal
travel is disabled. With horizontal travel enabled, normalize combined
input above unit length before applying the chosen speed. Limit ascent
without redistributing the excess to horizontal travel. At Moderate,
a unit direction with horizontal and up components 0.6 and 0.8 therefore
targets (6, 6). A numeric 10 gives the same result. This changes the
current independent-axis behavior and needs explicit migration examples.

### T1.4 — Can the host replace lock-on?

**Yes for the tested travel choices.** Eight spatial pairs began facing
Forward with immediate turning and Right travel. Compare `IsLockedOn = true`
with the lock off and the following host rule when Turning is installed.

```csharp
// Host policy reproducing the old exception for manual sprinting
navigator.FaceMovement = usualFaceMovement && (guided || !locked || sprinting);
```

Manual Moderate kept Forward. Manual Fast and both guided rates faced
Right. A Left aim won in all four cases. The host chooses sprinting
independently of the speed value. Verify an equal numeric pace in T3.

- Manual spatial input accepts explicit facing but cancels guidance.
  For guided aim the probe used `Turning.RetargetTurnDirection` before
  sampling. This replaces queued intent immediately and survives an
  aborted movement proposal. Refresh it when the target moves. Planar
  hosts can keep movement null and supply facing. A side-view grip can
  own facing during an action.
- `FaceMovement = false` suppresses new travel turns, including guided
  ones. Existing turns and collision facing can still change orientation.
  Use `Turning.CanTurn = false` to pause voluntary turning and keep the
  [queue](../site/guides/NavTurning.md#buffered-and-active-state).
  Accepted host or platform rotation can still apply.
- Retire the spatial flag and its record. Restore host targeting policy
  separately. A motor alone should never need a target or Turning.
  Preserve tests for paused turns, collision facing, platform deltas,
  omitted peers, restore and explicit facing on retry.

### T1 measurements

Trailblazer `2ecf78f1`, Windows x64, i7-9700K, .NET 10.0.16. Used a
local archive with identical source and tests and the [CI pins](../../.github/workflows/build-and-test.yml)
for Chronicler `0f0b7e44`, FixedMathSharp `d261756f`, SwiftCollections
`bf4613b9`, GridForge `6ac3d326` and Gravitas `60712f33`.

```powershell
$env:UseLocalLsfStack = 'true'
foreach ($cfg in 'Release', 'ReleaseLean') {
    dotnet build Trailblazer.slnx -c $cfg -p:UseLocalLsfStack=true
    dotnet test tests/Trailblazer.Tests -c $cfg --no-build --no-restore --filter 'FullyQualifiedName~Navigation.'
    dotnet test tests/Trailblazer.Gravitas.Tests -c $cfg --no-build --no-restore --filter 'FullyQualifiedName~Gravitas'
}
```

Passed 2,218 navigation and 263 adapter cases in Release, 2,006 and 240
in ReleaseLean. Timing and layout probes used disposable console hosts.
Build with `dotnet build -c Release` against the pinned binaries. Run the
host four times with launch indices 0–3, alternating logical CPU 6 and 7,
tiered compilation and concurrent GC off. Use elapsed ticks, thread cycles
and current-thread allocated bytes. These are local baselines for T5.

**Median ns per actor at 1 / 64 actors.** Include both world steps at
32 Hz, prepare all actors, resolve once and commit all. Separate setup
from motion. All warmed cases except profile copies allocated 0 B.

| Work | Spatial | Top-down | Side-view |
| --- | ---: | ---: | ---: |
| Motor Fast | 1,459 / 600 | 1,081 / 215 | 1,147 / 271 |
| Alternate Fast and Moderate | 1,455 / 610 | 1,007 / 216 | 1,110 / 283 |
| Swim Moderate | 1,321 / 464 | 1,256 / 322 | 1,183 / 354 |
| Fly Moderate | 1,223 / 399 | 1,144 / 274 | 1,190 / 313 |
| Guided Navigator | 4,579 / 3,207 | 95,176 / 111,529 | 3,600 / 2,812 |
| Gravitas clipped flight | 70,911 / 67,316 | — | — |
| Copy profile per actor | 816 / 846 | 42 / 54 | 81 / 72 |
| Replace prebuilt profile | 428 / 499 | 47 / 37 | 45 / 44 |

- **Motor and setup.** Use the guard and instant planar maximum 9,
  full forward or Right, volume settings above. Alternate prebuilt
  profiles with Fast 9 and 8 for replacement. `CreateForActor()` used
  1,752 B for a full spatial profile and 96 / 216 B for planar ground
  settings. Installed module sets differ.
- **Clipping.** Use one Gravitas world, continuous kinematic spheres of
  radius ½ spaced 3 apart, unit cube walls at ±9/8 along Z. Alternate
  Fast flight at 12, acceleration 2,048. After warmup each step requests
  ⅜ and accepts ¼ between ±⅛. Check clipped outcome and body agreement.
- **Sampling.** Interleave two instances of the same build with separate scenes,
  reversing order between launches. Warm 64 steps and discard one batch.
  Take six samples of 32,768 actor steps each, or 2,048 clips, 4,096
  copies or 8,192 replacements. Take the median of per-launch medians
  across both copies. Duplicate cycle differences at 64 actors ranged
  from −3.5% to +5.3% for motors and −29.5% to +39.6% for spatial copies.
- **Guidance.** Time the T1.2 routes separately. Space lanes four cells
  apart. Use spatial legs of one unit, radius zero, height 1, foot offset
  ¼, braking power 64 and zero waypoint tolerance. Planar radius is ¼
  with two-unit legs. Exclude acquisition and return trips. After one
  round trip, measure outbound frames 3–15 (3–30 top-down) on eight
  repeats per launch. Fresh scene pairs spent 632 B per actor over the
  first measured segment. Reusing lanes removed that cost.
- **Top-down control.** Four warm segments per launch in alternating
  order gave 100,395 ns per actor around the bend and 102,187 straight
  at 64. On the straight route, guided versus manual gave 97,639 /
  2,246 ns at one actor and 102,750 / 1,527 at 64. Replay Right with
  the same rates, zero input on frame 1 and half on 11 to match the
  waypoint. All targets and accepted centers matched through frame 30.
  [TRB-Benchmark-038](benchmark-signal-hardening-backlog.md#trb-benchmark-038---isolate-top-down-guided-step-cost)
  tracks this separately. These runs do not isolate selector overhead.

#### Request layout

`Unsafe.SizeOf` on .NET 10 x64 gave 152 B spatial and 136 B planar
for both target assets. A sequential layout probe replacing the rate
in place with a byte tag and `Fixed64` gave 168 / 160 B. Grouping the
planar fields gave 136 B. An eight-byte encoding gave 160 / 152 B,
or 128 B planar after regrouping. Prefer the explicit tag, including
an omitted state distinct from an explicit command. Measure actual
request copies and complete frames before considering packed values.

### T1 exit review

The agreed changes for callers are
persistent guided orders in both dimensions, independent locomotion
tuning, speed limits in every direction, one actor effect and explicit
facing policy. The zero-axis defect is resolved. Keep profiling the
top-down guided step independent of speed design.

## T2 — Introduce shared speed configuration and intent

The [shared set](../../src/Trailblazer/Navigation/Motor/Trek/TrekSpeeds.cs)
owns selection for ground movement and planar guide budgets. The spatial
Move module and planar settings each store one immutable set. A host can
resolve [named or numeric intent](../../src/Trailblazer/Navigation/Motor/Trek/TrekSpeed.cs)
directly. Keep requests and selectors on `TrekRate` until T3 can move
the whole order, including omission, guided persistence and replay.

- Preserve the exact rounded Slow ratio of 858993460 raw units on the
  one-maximum path. `ScaleTo` uses a fused product and division on the
  authored set. Nonnegative ordered inputs bound each result by the new
  maximum. [Boundary tests](../../tests/Trailblazer.Tests/Navigation/Motor/Core/TrekSpeed.Tests.cs)
  include one raw unit, 9, equal speeds, zero and the largest value.
- Zero ground speed now blocks reverse propulsion even with a positive
  backward limit. T3 still owns nonzero directional limits. The flight
  fallback test previously set Fast to zero below 2/5. It now uses an
  ordered all-zero set. T4 retires the spatial flight and swim dependency
  on Move, including the full-thrust fallback on zero Fast.
- [Rebuild and recreate snapshots](../MIGRATION.md#configure-move-speeds-as-a-set).
  A required speed schema distinguishes old spatial records even when
  every preset was written. A planar restore checks the full set against
  its installed profile. Standalone Move stages the whole record before
  updating live state.

### T2 measurements

Compared with `65d1210e` on the [T1 setup](#t1-measurements) and identical
CI pins. All 284 ordinary ground samples matched exactly. A separate
32 Hz host at rest with default lateral and reverse limits, zero Slow and
full Backward input reproduced a raw Z step of −20,132,659 on the baseline.
Both [direct and composed](../../tests/Trailblazer.Tests/Navigation/Motor/Core/SidewaysSpeed.Tests.cs)
ground movement now stay at rest. The guide examples and reverse check
ran against both target assemblies in both profiles on .NET 10.

Warm the motor host for 128 frames, discard one batch, then measure seven batches of
32,768 actor steps per launch. Alternate baseline and candidate in eight
paired launches with the same affinity. The table gives median ns per
actor for 64 actors, including both world steps. All warm cases at 1 and
64 actors allocated 0 B and matched final positions.

| Work | Top-down | Side-view | Spatial |
| --- | ---: | ---: | ---: |
| Fast | 179 → 178 | 230 → 225 | 476 → 476 |
| Alternate Fast and Moderate | 182 → 177 | 235 → 226 | 493 → 488 |

An initial switch showed a 1.4% top-down Fast cycle increase on a repeat.
Checking Fast first removed that signal. Spatial Fast varied in both
directions. Treat small differences as inconclusive. On .NET 10 x64,
grouping the planar fields limited the settings increase to 32 → 40 B,
reflected in the enclosing profile at 96 → 104 B. Accepted the 8 B of
inline storage to keep all three independent values. Actor copies used
the same 96 / 216 / 1,752 B as T1 and prebuilt replacements used 0 B.
Refresh [038 and 039](benchmark-signal-hardening-backlog.md#active-signals)
against matching controls before optimizing either workload.

Windows and Linux passed 4,862 core and 263 adapter tests in Release,
4,636 and 240 in ReleaseLean, with full raw coverage in all four lanes.
Moving limit validation into Move reduced the reported complexity of
`Navigator.ValidateNestedRecords` from 22 to 10.

## T3 — Integrate orders, actor effects and facing

- Move both request types, direct guidance, selectors, controller and
  adapter entry points and saved orders to `TrekSpeed` together. Follow
  [T1.1](#t11--where-the-order-lives) for omission and persistent orders.
- Use the same resolution in manual and guided calls. Apply analog magnitude,
  directional constraints, effects, acceleration and timestep conversion
  once. Check the planned route budget and motor proposal at a corner.
  Select Slow on approach, hold with Stationary and resume the original
  Fast order. Repeat with the numeric escort order and both braking models.
- Move haste and slow from spatial Move to both motors. Reject negative
  factors. Keep the factor stable through preparation, commit and abort.
  Retain it across profile replacement and reset to one on actor reuse.
  Retune one of two actors sharing a template during acceleration. Check
  independent velocity, pending intent, spent jumps, guide ownership and
  the next step after clipping or abort.
- Implement the reviewed lock-on migration. Exercise manual and guided
  facing in all three modes, including a turn paused across a speed change.
  Speed selection must never require a turning module.

## T4 — Give each locomotion independent speeds

- Support explicit Water, Fly and Climb tuning in both dimensions.
  Resolve each named order from its active set. Verify the penguin's
  1/2/3 walk and 4/10/20 swim through entry, exit, replacement and replay.
  Changing walking speeds must leave explicitly configured swimming intact.
  Test a flyer and climber with their own presets and no usable walking speed.
- Keep a simple path for hosts supplying just a maximum. Check the guard's
  explicit 2/5/9 scaled to 18 against fixed-point equivalents of 4/10/18
  before drag. Compare with 3.6/9/18 for a maximum alone.
  Resolve defaults at the shared owner without reading another locomotion's
  live state. Never divide by zero or silently disable propulsion.
- Move spatial water drag and the shared drag default to Water. Remove
  [planar Water's dependency](../../src/Trailblazer/Navigation/Motor/Locomotion/Water/WaterLocomotion2D.cs)
  on the spatial Move default. Keep separate speed, acceleration, drag,
  braking, buoyancy, ascent and descent behavior. Test strafing and combined
  axis input against independent expected results. Changing speed cannot
  grant a capability or complete an authored action.

## T5 — Verify replay, performance and migration

Save two differently tuned actors during a speed change. Restore into
existing shells. Check named and numeric intent, motor effects, medium
presets, water drag and facing. Distinguish persisted orders from temporary
selector results and reattach host policy. Compare the next proposal and
accepted frames. Reject missing or malformed data before live mutation.
Version changed records and document rebuild and replay consequences.

Run the [repository checks](../../AGENTS.md#testing-workflow) with pinned
siblings on Windows and Linux. Cover both targets, Release and ReleaseLean,
raw core and adapter coverage, JSON and standard MemoryPack, complexity
and DocFX. Repeat the T1 workloads after each affected phase and on the
final build. Match traces before timing, explain intentional differences,
measure request copies and preserve zero-allocation paths.

Teach the default setup first in [NavMotor](../site/guides/NavMotor.md).
Show the penguin, the guard and truck receiving one order, an escort pace
and a temporary slow. Verify examples through public calls. Update the
[guided selector](../site/guides/Navigator.md#choose-speed-on-a-guided-leg),
facing guidance, public XML, [serialization](../site/guides/Serialization.md)
and [migration](../MIGRATION.md#unreleased). Show the old and new calls
together. Record the final speed table and compatibility decisions here.
