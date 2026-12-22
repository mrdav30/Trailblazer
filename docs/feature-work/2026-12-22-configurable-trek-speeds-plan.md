# Configurable Trek Speeds

**Planned.** A guard patrols at 2 units per second, jogs at 5 and sprints
at 9. A truck follows the same commands with a different set of speeds.
Let the host tune each actor once and issue the same `TrekRate` requests
through a motor, Navigator or Gravitas adapter.

Commit `c641f45d` lets the host [choose a guided rate](../site/guides/Navigator.md#choose-speed-on-a-guided-leg)
from the current heading. This plan defines the speed that rate requests.
The motor still owns acceleration, braking and physical limits. An arbitrary
speed on every request would be a separate API decision.

## T1 — Measure the existing rates

Start with a straight, unobstructed path. Use identical tuning on an isolated
motor and its Navigator. Record desired and accepted displacement over several
frames at 16 and 32 Hz, including a change of rate. Use full input and enough
acceleration to reach the cap, then repeat with gradual acceleration.

| Current path | What to preserve or investigate |
| --- | --- |
| [Spatial Move](../../src/Trailblazer/Navigation/Motor/Locomotion/Movement/MoveLocomotion.cs) | Three forward speeds. Sideways and backward limits have separate rules. |
| [Planar settings](../../src/Trailblazer/Navigation/Motor/Locomotion/Profiles/NavigationMotorSettings2D.cs) | One maximum. [TrekSpeed](../../src/Trailblazer/Navigation/Motor/Trek/TrekSpeed.cs) derives about 20%, 50% and 100% from spatial defaults. |
| [Spatial swim and flight](../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Velocity.cs) | Reduced rates use the actor's configured Move ratios. A nonpositive fast speed has a separate fallback. |
| [Planar swim](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Water.cs) and [flight](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Flight.cs) | Reduced rates use fixed default ratios even when the host wants different proportions. |

Capture exact fixed-point results for defaults, a tuned spatial profile and
a planar maximum of 9. Demonstrate the missing 2/5/9 configuration. Pin the
starting revision, allocation and full-frame timing before changing math.
Use the public composition cases from the [controller plan](done/2026-12-22-controller-composition-and-actor-identity-plan.md)
when available. Speed tuning has no dependency on neighbor discovery.

## T2 — Share a speed definition

- Prototype an immutable `TrekSpeeds` value with slow, moderate and fast
  speeds in world units per second. Keep `Stationary` at zero voluntary
  input. Preserve the existing categories and the single-maximum planar
  factories. A default stationary planar profile must remain valid.
- Use one authoritative value per profile. Trace direct spatial field edits,
  planar settings, handler installation, replacement, `CreateForActor()`
  and record loading. Avoid writable copies in both settings and modules.
  Document source and binary changes if replacing mutable spatial fields.
- Validate proposed nonnegative ordered speeds, allowing equal rates and
  zero. First check callers with independently tuned or unordered values.
  Record the compatibility decision before imposing new constraints.
  Reject invalid replacements before mutating live tuning.
- Keep default fixed-point operation order. Multiplying by the old ratio
  and deriving a ratio again from a rounded speed can disagree at small
  scales. Test one raw unit, a non-divisible maximum, zero and the largest
  supported inputs. Avoid division on the ordinary fast path.

## T3 — Use the same rate for manual and guided motion

1. Wire the shared selection into direct movement and guidance in both
   dimensions. Apply analog magnitude, modifiers, directional limits,
   acceleration and timestep conversion once. Test a temporary slow effect
   and its removal without editing the base speeds. Check the planned
   route distance and the resulting motor proposal at a corner.
2. Drive the guard at Fast, select Slow on approach, hold a turn with
   Stationary and release it. Verify the original Fast intent survives.
   Test planar and spatial braking separately. A stationary request must
   preserve passive gravity, platform travel, drift and external pushes.
3. Exercise backward, lateral, diagonal, airborne and side-view movement.
   Decide explicitly whether each existing directional cap limits or
   replaces the selected speed. Keep valid legacy traces unless a reviewed
   change improves the contract. Check jump and climb permissions separately.
4. Share tuning between two actors. Retune one between frames during
   acceleration. Verify independent velocity, pending intent, spent jumps,
   guide ownership and the next accepted step after clipping or abort.

## T4 — Carry proportions into water and flight

Keep native swim and flight maxima. For a guard with 2/5/9 tuning and a
swim cap of 18, aim for the fixed-point equivalents of 4/10/18 before
drag. Test vertical flight, horizontal flight, strafing and a water entry.
Use an independent expected result for each axis.

- Preserve the default ratios for existing one-maximum configurations.
  Define what zero ground speed means for a swimmer or flyer with no
  walking capability. Never divide by zero or silently disable propulsion.
- Compare inherited proportions with a host that needs slow swimming
  independent of walking. Add an explicit per-medium override only if the
  existing caps and shared proportions cannot express that case. Document
  precedence, disabled modules and replacement behavior before exposing it.
- Verify movement permission, drag, braking, buoyancy, ascent and descent
  remain native. Selecting a rate cannot grant a movement capability.

## T5 — Verify replay, performance and migration

Save two differently tuned actors during a rate change and restore into
existing shells. Compare the next proposal and accepted frames. Cover
missing or malformed tuning, a rejected load into a live actor, default
settings and reattaching the host's rate selector. Version changed records
explicitly and document rebuild and replay consequences.

Run the [repository checks](../../AGENTS.md#testing-workflow) against pinned
siblings on Windows and Linux. Cover both targets, Release and ReleaseLean,
raw core and adapter coverage, JSON and standard MemoryPack, complexity
and DocFX. Compare T1 and each affected phase at one and 64 actors. Separate
profile creation and replacement from warmed walking, alternating rates,
guided corners, swimming and flight. Include Gravitas clipping. Match traces
before timing and preserve zero-allocation paths.

Publish the guard and truck examples in [NavMotor](../site/guides/NavMotor.md)
and link the [guided selector](../site/guides/Navigator.md#choose-speed-on-a-guided-leg).
Update public XML, serialization and [migration](../MIGRATION.md#unreleased)
with the old and new tuning calls. Record the final speed table and any
intentional differences here.
