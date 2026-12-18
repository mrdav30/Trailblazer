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

Give an actor two jumps. Hold the button after the first jump and it rises
longer. Release and press again while rising and it can spend the second launch.
At the apex or on the way down, a fresh press has no effect.

For a standalone spatial motor, use one of these requests per fixed frame. This
fragment shows just the jump inputs. Supply your usual pose and movement data
before [resolving each step](NavMotor.md#retry-a-blocked-jump).

```csharp
var press = new TrekRequest
{
    IsRequestingJump = true
};
var hold = new TrekRequest
{
    IsHoldingJump = true
};
var release = new TrekRequest();
```

At 16 Hz with gravity 8, base height 1 and extra height 1, a vertical launch
gives a speed of 4 units/s. Compare the next frame for each input when the host
accepts the whole step.

| Input after takeoff     | Upward speed | Launches spent |
| ----------------------- | -----------: | -------------: |
| Hold                    |            4 |              1 |
| Release                 |           3½ |              1 |
| Press again             |           7½ |              2 |
| Hold and press together |            8 |              2 |

A hold offsets gravity along the launch direction. It never requests a launch by
itself. Spending the last jump or losing permission to launch leaves the current
hold available. Releasing or blocking ascent ends it. A later hold alone cannot
restart it.

The motor captures `ExtraJumpHeight / jumpSpeed` at takeoff. In this example the
window includes four more steps. Change extra height to zero during the first
jump and those four steps still work. The next launch gets no extension. The
motor compares elapsed simulation time, so a change in frame rate can change the
number of steps within the same window.

A spatial motor derives launch speed from effective gravity and
`JumpLocomotion.BaseJumpHeight`. A
[tuned side-view jump](Navigator.md#tune-side-view-jumps) uses the configured
`JumpSpeed` directly. Lowering gravity can therefore change the spatial launch
speed while giving a side-view actor more time in the air. Collisions, slopes
and inherited velocity also affect peak height.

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

A swimmer entering a pool at 4 units/s keeps moving. At 16 Hz with
`MaxSwimAcceleration` of 16 and no input, the next stroke slows the actor to 3
units/s. This works in all three modes. The swim speed setting limits the
target. It takes time to brake from a faster entry.

In side-view and 3D, steering works on vertical speed too. Then buoyancy adjusts
it. Set `BuoyancyFactor` to 1 for neutral buoyancy, below 1 to sink or above 1
to rise. Neutral buoyancy balances gravity while steering can still slow a dive.
Top-down has no vertical axis.

For a standalone spatial motor, supply the accepted root in `TrekRequest.Origin`
and the pool height in `TrekCondition.SurfaceLevel`. A root below the surface
can swim up. At or above it, press Jump while still in Liquid to request a
breach. Keep Water and Jump enabled and set `CanBreachWater` on Water.

The extra speed is the launch speed times `BreachJumpMultiplier`. The motor
spends a jump only if you report Gas and the accepted upward travel exceeds the
ordinary stroke after excluding host movement. A blocked or still-wet exit keeps
the accepted position and drops the extra speed. Press again when clear. See
[the Navigator example](Navigator.md#breach-the-surface-in-3d).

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
