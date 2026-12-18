# Gravity, Jumping, and Vertical Motion

To make a moon jump last longer, lower gravity for that world. To slow a single
actor's fall, give it a lower speed limit. Both motors use the same settings.
Your host resolves collisions and tells the motor how far the body actually
moved.

<a id="configure-global-defaults"></a>

## Run two worlds side by side

Gravity sets how quickly a fall speeds up. Terminal velocity limits how fast the
actor can fall. A new world starts at about 9.8 units/s² and 53 units/s.
Side-view and spatial motors inherit both. Top-down movement stays in its plane.

Try a scout and a diver in one world and a second scout in lighter gravity. Here
is the setup for two independent 16 Hz simulations. The fragment uses
`FixedMathSharp`, `Trailblazer`, `Trailblazer.Navigation.Motor` and
`Trailblazer.Pathing`.

```csharp
using var coast =
    TrailblazerWorldContext.CreateOwned();
using var moon =
    TrailblazerWorldContext.CreateOwned();
coast.SetFrameRate(16);
moon.SetFrameRate(16);

coast.Forces.GravityForce = (Fixed64)16;
coast.Forces.TerminalVelocity = (Fixed64)3;
moon.Forces.GravityForce = (Fixed64)8;
moon.Forces.TerminalVelocity = null;

var air = new TrekCondition
{
    Medium = TraversalMedium.Gas
};
var scout = new NavMotor(coast, air);
var diver = new NavMotor(coast, air);
var explorer = new NavMotor(moon, air);
diver.Handler.Forces.TerminalVelocity = null;
```

Each world's `Simulate()` publishes its queued settings together before actors
move. Until then, reads show the current values. Even a change made between two
actors' turns waits until the next frame.

Start at rest, accept every requested step and stay airborne. Here is the
downward speed in units/s after each commit. You get the same numbers with
[side-view motors](NavMotor.md).

| Actor         | First four frames | Frame 5 |
| ------------- | ----------------- | ------- |
| Coast scout   | 1, 2, 3, 3        | 2       |
| Coast diver   | 1, 2, 3, 4        | 2       |
| Moon explorer | ½, 1, 1½, 2       | 2½      |

What changed on frame five? After frame four, lower the coast limit and let the
diver follow it again.

```csharp
coast.Forces.TerminalVelocity = Fixed64.Two;
var forces = diver.Handler.Forces;
forces.ClearTerminalVelocityOverride();
```

## Override one motor

Use `motor.Handler.Forces` in 3D and `motor.Locomotion.Forces` in side-view. For
a Navigator, use `navigator.Motor!.Handler.Forces` or
`navigator2D.Locomotion.Forces`. Edit the actor between steps. A prepared motion
locks its choices until you commit or abort.

- Set `GravityForce` to a nonnegative acceleration. Zero removes acceleration
  and leaves existing momentum alone.
- Set `TerminalVelocity` to a nonnegative speed. Zero stops ordinary descent.
  Set it to `null` to keep accelerating without a speed limit. Stay within the
  fixed-point range. An unrepresentable uncapped fall raises
  `OverflowException`.
- Call `ClearGravityForceOverride()` or `ClearTerminalVelocityOverride()` to
  follow the world's current value again. Each choice survives profile swaps
  independently. Setting a value equal to today's world value still pins it.

## Fixed-step timing

The owning `TrailblazerWorldContext` supplies `DeltaTime`, `InvDeltaTime`, and
wide `ElapsedTime`. Gravity and cooldowns integrate the fixed step. Jump
extension compares the elapsed duration since its wide start time.

Call `context.Simulate()` exactly once for each authoritative fixed frame. Do
not derive motor time from wall-clock time or a rendering frame.

## Grounded motion

A spatial motor on ordinary ground suppresses upward output and applies a small
downward bias to stay attached across uneven surfaces.

The host's refreshed ground contact is what keeps the next frame classified as
Solid. If ground probing is stale or missing, the motor cannot invent that
contact.

## Airborne motion

In Gas, gravity reduces vertical velocity each step. The ordinary fall limit
applies after held jump compensation, even with Fall disabled.
[Controlled descent](Navigator.md#prepare-and-commit-side-view-motion) uses its
own braking target. Flight and climbing can compensate for gravity.

When the host accepts a whole fall step, both motors keep the integrated speed
even if the distance rounds to zero. If a collision cuts downward travel in half
without providing support, the next fall starts from that slower speed. Blocking
it completely stops braking. The actor needs downward motion again before
braking can resume. Report vertical pushes separately when
[finalizing spatial motion](NavMotor.md) so the motor can keep the world
velocity the host actually accepted.

## Jump height and held input

For a spatial actor,
[resolve the requested launch](NavMotor.md#retry-a-blocked-jump) before counting
it. A rising platform or the tail of the previous jump can move the actor upward
without spending another jump. The
[side-view example](Navigator.md#tune-side-view-jumps) shows the same check with
a speed reset.

A spatial motor derives launch speed from the actor's effective gravity and
`JumpLocomotion.BaseJumpHeight`. A side-view motor uses the configured
`JumpSpeed` directly. Lowering gravity can therefore change the spatial launch
speed while giving a side-view actor more time in the air.

While jump input remains held and the extra-height window is active, the motor
partially offsets gravity along the latched jump direction. Releasing input
earlier lets gravity take over sooner.

In 3D, `CanJump` controls new launches. Starting cooldown or spending the last
jump leaves an existing hold intact. Releasing input ends that hold. When
multiple launches are available, requesting and affording a jump on successive
frames can spend successive jumps. In side-view, send `JumpRequested` on the
press and `WithJumpHeld()` on subsequent held frames.

The time window is `ExtraJumpHeight / jumpSpeed`, compared with
`ElapsedTime - JumpStartTime`. It does not depend on how long the world has
already been running. Zero jump speed or non-positive extra height gives no
held-jump extension. Absolute timestamps never enter height or speed arithmetic.

Height settings tune the impulse and hold duration; they are not an exact height
clamp. The fixed-step arc, jump direction, inherited velocity, and host
collisions determine the accepted peak height.

The main tuning values are:

- `BaseJumpHeight`;
- `ExtraJumpHeight`;
- `JumpControlMultiplier`;
- `PerpendicularJumpAmount` and `SteepPerpendicularJumpAmount`;
- jump count and cooldown;
- `WaterLocomotion.BreachJumpMultiplier` for water exits.

Ground jumps can lean with the surface normal. Water-breach jumps use the
Liquid-specific multiplier.

## Liquid and buoyancy

Liquid motion combines gravity-relative buoyancy, water drag, swim input, and
optional breach jumping.

Interpret `WaterLocomotion.BuoyancyFactor` as:

- `1`: neutral relative to gravity;
- greater than `1`: upward acceleration;
- less than `1`: downward acceleration.

Water drag is configured separately on `MoveLocomotion`. Buoyancy does not
replace explicit vertical swim input.

## Ceilings, falls, and platforms

During finalization, a ceiling hit stops upward frame velocity and ends the
active jump extension.

Fall classification is separate from raw gravity. Entering water clears a fall;
landing ends it; ordinary downhill movement should not become a fall solely
because vertical position decreased.

Moving platforms can contribute inherited velocity when a body leaves them and
landing correction when it arrives. Airborne vertical motion therefore starts
from the complete prior frame state, not always from rest.

## Serialization

Save `context.Forces` alongside the clock between frames. Restore both before
loading actors. The world record includes queued changes. Each motor remembers
which values to inherit, pin or leave uncapped. `context.Reset()` restores the
built-in environment and discards queued changes for that world. See
[Serialization](Serialization.md).

## Related guides

- [NavMotor](NavMotor.md)
- [Navigator](Navigator.md)
- [Heightmaps](HeightMaps.md)
- [Serialization](Serialization.md)
