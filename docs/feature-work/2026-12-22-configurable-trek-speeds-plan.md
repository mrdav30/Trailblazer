# Configurable Trek Speeds

**Planned.** Give a guard, a truck and a penguin the same Moderate order.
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
are provisional. The examples describe voluntary targets at full input,
before drag, acceleration and collision resolution.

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

## T1 — Measure current behavior and review the design

Finish T1 with evidence and an agreed contract before changing runtime code.
Use the current public API for measurements. Clearly label unsupported cases
and proposed call sites. Keep disposable probes outside the maintained suite.

### T1.1 — Walk through the public calls

Start with the [controller composition cases](done/2026-12-22-controller-composition-and-actor-identity-plan.md).
Trace setup, an order, a one-frame guided change, acceptance, abort and the
next step. Compare a direct host and its Navigator in all three modes.

| Entry point | What to check |
| --- | --- |
| [Spatial request](../../src/Trailblazer/Navigation/Motor/Trek/TrekRequest.cs) and [Navigator](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.Guidance.cs) | Stationary by default, manual and guided orders, changing a live trek's rate, the speed selector and saved intent. |
| [Planar request](../../src/Trailblazer/Navigation/Motor/Trek/TrekRequest2D.cs) and [PlanarMovement](../../src/Trailblazer/Navigation/PlanarMovement.cs) | Fast by default even for a default struct. Check explicit zero, omitted movement, chained input builders, guidance and motorless validation. |
| [Profile copies](../../src/Trailblazer/Navigation/Motor/Locomotion/Profiles/LocomotionProfile.cs) and [planar settings](../../src/Trailblazer/Navigation/Motor/Locomotion/Profiles/NavigationMotorSettings2D.cs) | Compare defaults, one maximum, explicit presets, `CreateForActor()`, installation, replacement and record loading. Find every writable source of a speed. |

Sketch the shortest host calls for Moderate and 3.5 through both requests,
the Navigators, direct guided composition and each selector. Include a
vehicle that sets no presets and a swimmer with walking disabled. Verify
that an order can be broadcast unchanged. Compare public `TrekRate` usage
with the existing internal [TrekSpeed](../../src/Trailblazer/Navigation/Motor/Trek/TrekSpeed.cs)
helper. List the source, binary, record and default-value consequences of
replacing them. Measure current request sizes and estimate the proposed
layout on both targets. Verify actual copy costs once implemented.

Try three ways to configure Water. Start with its defaults, supply only
a maximum, then supply the penguin's full set. Make the selected source
obvious at the call site. Show what happens when the host retunes the
profile, disables Move or replaces Water. Treat an explicit zero as a
real value. Repeat for Fly and Climb, including a climb that currently
uses one speed for every moving rate.

### T1.2 — Establish the movement baseline

Pin the starting commit and sibling revisions. Use a straight, clear route
at 16 and 32 Hz. Run full input with enough acceleration to reach the
target, then repeat with gradual acceleration, half input and braking.
Capture raw fixed-point values for the command, proposed displacement,
accepted displacement, velocity, facing and next step. Include a clipped
step. Compare exact traces for paths with matching contracts.

| Probe | Existing behavior to verify |
| --- | --- |
| Forward travel | Compare defaults, spatial 2/5/9 and planar maximum 9. Planar reduced speeds use roughly 20% and 50%. Show where a single maximum cannot express the guard's tuning. |
| Backward, sideways and diagonal travel | [Spatial Move](../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Velocity.cs) selects the backward maximum for every moving rate. Compare Slow at 2 with a backward limit of 4. Trace both axes of the speed ellipse. |
| Swimming and flight | Compare spatial Move ratios with the fixed ratios in [planar swimming](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Water.cs) and [flight](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Flight.cs). Trace horizontal, vertical and combined input. |
| No walking capacity | Reproduce the [spatial flyer with zero Fast ground speed](../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/Profiles/NavMotorLocomotionProfile.Tests.cs). Moderate still gives full flight speed. Compare zero ground presets, disabled Move and an explicit zero medium speed separately. |
| Climb and slide | Check which commands only distinguish Stationary from moving. Separate climb propulsion and steering on a slide from authored mantle targets and passive downhill motion. |

Measure setup and profile replacement separately from complete warmed
frames at one and 64 actors. Include both world steps, input, preparation,
resolution and commit. Cover steady travel, alternating rates, guided
corners, swimming, flight and Gravitas clipping. Record commands,
environment, sample counts, time per actor and allocated bytes. Alternate
build order and use identical builds to estimate variation for T5.

### T1.3 — Decide which limits and modifiers apply

Trace [MoveSpeedMultiplier](../../src/Trailblazer/Navigation/Motor/Locomotion/Movement/MoveLocomotion.cs)
at zero, half, one and 1.5. Today spatial horizontal swimming passes
through it while vertical swimming and flight take different paths.
Compare `MaxHoritzontalSpeedInDirection` with the motor proposal. Identify
what steering can discover about a directional limit without duplicating
motor math. Keep accepted velocity distinct from a voluntary target.

Use these proposed results to review operation order and rounding.

- Request 90 from the guard during a 50% slow. Bound the base request
  to 9 first so the target is 4.5. Slow at 2 with a backward maximum of
  4 should still target at most 2 before bonuses.
- Compare Fast under 1.5× haste with and without a mandatory ceiling of
  10. The targets are 10 and 13.5 respectively. Classify existing maxima
  as base speeds or hard limits. A separate ceiling API needs a real
  caller. Also test a slope factor of 0.8 with haste to catch replacement
  or double application of modifiers.
- Apply the actor factor to walking, air steering, controlled descent
  steering, swim, flight and climb. At zero, test braking and continued
  gravity, buoyancy, platform travel, external pushes and passive sliding.
  Leave jump impulses, terminal velocity and turn rate independent.
  Decide how to handle active slide control and mantle movement without
  bypassing action or clearance checks.

### T1.4 — Prove the lock-on migration

Replay the [existing spatial sprint tests](../../tests/Trailblazer.Tests/Navigation/Navigator/Navigator.Tests.cs).
Today manual Fast can initiate a travel turn while locked on. Guided
travel bypasses that lock. Explicit facing takes priority. Compare Fast,
Moderate and an equal numeric speed in the proposed workflow.

| Host intent | Existing controls to demonstrate with Turning installed |
| --- | --- |
| Strafe while watching a target | Set `FaceMovement = false` and provide explicit facing toward the target. |
| Suppress new travel turns | Set `FaceMovement = false`. An existing turn can continue. This also affects guided travel. |
| Pause voluntary turning | Set `Turning.CanTurn = false`. Resume with the active turn and its successor intact. |
| Release lock when sprinting or following a guide | Have the host restore its chosen facing policy when changing commands. |

Check [turn ownership](../site/guides/NavTurning.md#buffered-and-active-state),
collision turns, a moving target, a host rotation delta and a controller
without Turning. Verify how a host reproduces the old manual-only lock
and restores its own targeting state across a save. Flag any lost choice
before removing the property or its record.

### T1 exit review

Record the baseline here alongside the proposed public calls. For each
case, show today's result, the proposed result and the reason for any
difference. Settle preset fallback per locomotion, numeric and zero
semantics, modifier order, hard limits and lock-on migration. List affected
callers and saves. Review these decisions before T2.

## T2 — Introduce shared speed configuration and intent

1. Implement the reviewed `TrekSpeeds` and `TrekSpeed` contracts at the
   common motor boundary. Reuse the existing selection math. Keep named
   requests unresolved until the active locomotion is known. Preserve
   one-maximum factories and a valid stationary planar profile.
2. Validate nonnegative presets and numeric input. Allow equal speeds
   and zero. Check independently edited and unordered spatial fields before
   enforcing ordering. Reject invalid configuration and overflow before
   changing live state. Cover one raw unit, a non-divisible maximum and
   the largest supported inputs.
3. Keep one authoritative set per configured source. Ensure replacements,
   actor copies and installed handlers agree. Avoid deriving ratios from
   rounded preset values when that changes existing fixed-point results.
   Keep the ordinary Fast path free of division.

## T3 — Integrate orders, actor effects and facing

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
  2/5/9 proportions with a swim maximum of 18 against fixed-point equivalents
  of 4/10/18 before drag. Compare with the legacy planar default ratios.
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
