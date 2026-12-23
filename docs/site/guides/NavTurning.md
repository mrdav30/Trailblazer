# NavTurning

Aim a turret or flip a character without a motor or a map. Use `NavTurning2D`
for [top-down angles](#aim-a-top-down-turret) or
[horizontal facing](#flip-a-side-view-character). Use `NavTurning` for
[spatial rotation](#request-then-simulate). Each module belongs to one actor.
The host owns the accepted pose. [Choose a turning mode](#choose-how-to-turn) to
snap, ease into a turn or limit angular speed. For a moving body, start with
[planar motion](#turn-with-planar-motion) or
[spatial navigation](#navigator-integration). A vehicle can also
[turn before moving](#turn-before-moving) along a route.

[Choose controller modules](Navigator.md#choose-controller-modules) when the
body already has a Navigator. Keep Turning installed and set `CanTurn = false`
to pause an active request without losing its successor. Omit Turning when the
host always owns aim. No turn queue exists on that actor.

## Aim a top-down turret

This console example turns from Right toward Forward at π/2 radians per second.
The hatch blocks step 16. A firing decision made at the start of each frame
first sees the turret within five degrees on step 18.

```csharp
using System;
using FixedMathSharp;
using Trailblazer;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

using var context = TrailblazerWorldContext.CreateOwned();
context.SetFrameRate(16);
var turret = new NavTurning2D(context, NavigationMode2D.TopDown)
{
    Settings = TurnSettings.AngularSpeed(Fixed64.HalfPi)
};
var angle = Fixed64.Zero;
var aim = Vector2d.Forward;
turret.RequestTurnDirection(angle, aim);

for (int step = 1; step <= 18; step++)
{
    context.Simulate();
    if (NavTurning2D.IsAligned(angle, aim, Fixed64.Deg2Rad * 5))
        Console.WriteLine($"Ready on step {step}");

    var proposed = turret.Simulate(angle);
    var accepted = step == 16 ? angle : proposed;
    turret.LateSimulate(accepted);
    angle = accepted;
    context.LateSimulate();
}
```

In a game, pass the body's accepted `NavigationPose2D.RotationRadians` to
`LateSimulate`. If the host always accepts the proposal, use
`turret.TrySimulateTurn(angle, out angle)` instead of the prepare and commit
pair. Positive angles turn from Right toward Forward. Each step follows the
shortest arc in `[-π, π)`. An exact half turn takes the negative arc.

Top-down aiming starts with angular speed zero. Set the speed as above or choose
[another mode](#choose-how-to-turn). A positive third argument on a request
supplies radians per second for that goal alone. For a moving target, call
`RetargetTurnDirection(angle, aim)` before preparing each step. Use
`RequestTurnDirection` to buffer a successor instead.

`IsAligned` and `NeedsTurn` take a tolerance in **radians**. The default matches
the spatial request threshold (about 0.036°). It filters small differences when
you convert an angle to a direction and back. A stricter tolerance affects the
query only. Repeatedly retargeting inside the request threshold can leave an
exact check waiting. Let an active turn finish to reach the exact target angle.
Rounding can leave a small final step even when the actor can already fire.

## Flip a side-view character

A character can face a wall even when the wall blocks every step. This console
example accepts the flip while the upright collider stays still.

```csharp
using System;
using FixedMathSharp;
using Trailblazer;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

using var context = TrailblazerWorldContext.CreateOwned();
var sprite = new NavTurning2D(context, NavigationMode2D.SideView);
var facing = Vector2d.Right;

context.Simulate();
sprite.RequestTurnDirection(facing, -Vector2d.Right);
facing = sprite.Simulate(facing);
sprite.LateSimulate(facing);
context.LateSimulate();
Console.WriteLine(facing == -Vector2d.Right);
```

Pass a nonzero horizontal vector as the current and accepted facing. The module
uses its sign and returns a unit direction. The flip is immediate. Side-view
accepts only `TurnSettings.Immediate`. If the host rejects a flip, commit the
previous facing and retry next frame. Vertical travel supplies no facing
request. Keep a grip's required facing while climbing. Both planar modes ignore
zero targets.

Finish every preparation, including an idle step. Use `AbortTurn()` when the
host discards a proposal. Pending requests survive. Edit requests and save
[turn state](Serialization.md#standalone-planar-turns) between steps. These
examples drive independent actors. To move and aim in the same step,
[pair a motor with a separate turn](#turn-with-planar-motion).

## Choose how to turn

Set `Settings` on a top-down `NavTurning2D` or a spatial `NavTurning`. For a
spatial Navigator, use `navigator.Turning!.Settings`. Here’s how each choice
behaves at 16 Hz.

- **Snap to a target.** `TurnSettings.Immediate` proposes the whole turn this
  step. A wall can still block it.
- **Ease toward a subject.** `TurnSettings.Interpolated((Fixed64)8)` covers half
  the remaining angle each step.
- **Limit a turret’s speed.** `TurnSettings.AngularSpeed(Fixed64.HalfPi)`
  travels up to 5.625° per step along the shortest arc.

Share the immutable settings across actors. Each actor owns its own requests.
Replacing `Settings` changes the next proposal, even mid-turn. A request with an
explicit override keeps it until that goal ends. Omit the override to follow
live settings. If supplied, it must be positive.

The spatial default is `TurnSettings.Interpolated(Fixed64.One / 8)`.
Interpolation multiplies the rate by the fixed timestep and caps the fraction at
one. A positive step fraction snaps the last 0.0001° to the goal even if the
increment rounds to zero. A fraction that rounds to zero holds the pose. Angular
speed uses radians per second and can leave a final rounding step. Outside the
final interpolation snap, a step that rounds to zero leaves the request active.
Raise the rate or change modes to make progress. Use `CanTurn = false` to pause
even a turn with an override.

Spatial turns treat a quaternion and its negative as the same pose. For an exact
half turn, both gradual modes choose the same arc by giving each endpoint a
positive first nonzero component in W, X, Y, Z order. Top-down half turns keep
the negative arc. In every mode, commit the orientation the actor actually
reached.

## What the host supplies

For spatial turning, supply the current rotation and forward direction from the
same accepted pose. Supply the current and previous positions so a collision
response can use actual displacement. A stationary turret can use zero for both.

## Request, then simulate

Run this example in a .NET console project with Trailblazer installed. The
turret tracks a moving target for eight fixed frames. The host accepts each turn
in full.

```csharp
using System;
using FixedMathSharp;
using Trailblazer;
using Trailblazer.Navigation.Turning;

using var context = TrailblazerWorldContext.CreateOwned();
var turning = new NavTurning(context, Fixed64.One);
var rotation = FixedQuaternion.Identity;

for (int frame = 0; frame < 8; frame++)
{
    context.Simulate();
    var forward = rotation.Rotate(Vector3d.Forward);
    var toScout = new Vector3d(frame + 1, 0, 4);
    turning.RetargetTurnDirection(forward, toScout, Fixed64.Half);
    if (turning.TrySimulateTurn(Vector3d.Zero, Vector3d.Zero, forward,
        rotation, out var next))
        rotation = next;
    context.LateSimulate();
    Console.WriteLine(rotation.Rotate(Vector3d.Forward));
}
```

A `false` result leaves the input rotation in the output, just as it does for
planar turns. The example turns halfway through the remaining angle each step.
Pass `Fixed64.One` to finish on the next enabled step. The spatial override is a
fraction per step, capped at one. Omit it to use the
[actor's settings](#choose-how-to-turn).

## When a host can block a turn

A hatch blocks the first step as the turret tracks the scout. Replace the `if`
statement and its assignment inside the loop above with this fragment. On the
next step the turret tracks the scout from the angle it actually reached. In a
game, read the rotation back from the resolved body.

```csharp
var proposed = turning.Simulate(Vector3d.Zero, Vector3d.Zero, forward, rotation);
var accepted = frame == 0 ? rotation : proposed;
turning.LateSimulate(accepted);
rotation = accepted;
```

For a moving body, use the overload that takes `facing` and `travelHeading`
after `rotation`. Pass world-space directions. To match the spatial Navigator,
use horizontal travel on the ground and full travel while flying, climbing or
swimming. Omit travel to strafe. Prepare locomotion from the original
orientation, then multiply the proposed rotation by the
[platform delta](NavMotor.md#moving-platforms-attachment-and-momentum) in that
order. The deck can carry a rider onto the goal or past it. Judge arrival from
the accepted world facing.

### When the host rounds rotations

A parent transform can change the last few bits of a rotation. Keep the exact
value submitted to physics. For a standalone spatial or top-down turn, use
`LateSimulate(accepted, acceptedTurnProposal: true)` only when the resolver
accepted that representation unchanged and no carrier rotation intervened. Pass
the **actual** rotation or angle, even when reporting full acceptance.

This lets an encoded final step finish. An intermediate step can also round onto
the goal. A real deflection still needs `LateSimulate(accepted)`, however small
the difference. The [Gravitas adapter](Gravitas.md#one-fixed-frame) handles this
comparison for its Navigator.

### Finish or discard the step

Supply a nonzero spatial quaternion. Zero is a valid top-down angle. Even an
idle step returns the current pose and opens a proposal. While `IsTurnPrepared`
is true, finish the step before editing requests or saving. A clipped turn
starts its next step from the accepted pose. A rejected turn keeps its goal. The
successor waits until the first enabled step after arrival.

If the host cannot submit a proposal, call `AbortTurn()` to discard it. The
active and queued requests survive. A frame advance, clock reset or world reset
makes a proposal stale. Abort it before preparing again. If the host already
moved the body, it also owns restoring that pose.

## Simulation turning versus visual smoothing

Not every interpolation belongs in the renderer. NavTurning's fixed-step
quaternion interpolation determines authoritative facing, so it is part of the
deterministic simulation. The same inputs and interpolation settings must be
used on every peer.

A host can interpolate a visual transform between committed simulation snapshots
to smooth rendering. Keep presentation separate. Use only simulation snapshots
for Navigator position and rotation, motor finalization and collision movement.
Render timing must never control turning or platform motion.

The distinction is what interpolation changes: smoothing a displayed pose is
host presentation; changing an authoritative pose is simulation behavior and
must follow the fixed-step contract.

## Small changes are ignored

Use `NavTurning.IsAligned(forward, toScout, (Fixed64)5)` to check whether your
**accepted** facing is within five degrees of the target. This works before the
first turn and ignores queued work. You can use the result to decide when to
move or fire. Both directions must be nonzero. Their lengths can differ.

By default, `IsAligned` and `NeedsTurn` compare the angle between headings
against the same small threshold (about 0.036°). With a zero direction both
queries return false and both request methods leave existing work intact. Use
`Vector3d.Forward` to ask for positive Z.

## Buffered and active state

Use `RequestTurnDirection` for a sequence. In this fragment, a second request
arrives **during** a right turn.

```csharp
turning.RequestTurnDirection(forward, Vector3d.Right, Fixed64.Half);
if (turning.TrySimulateTurn(position, lastPosition, forward, rotation, out var next))
{
    rotation = next;
    forward = rotation.Rotate(Vector3d.Forward);
}
turning.RequestTurnDirection(forward, Vector3d.Left, Fixed64.One);
```

The right turn keeps its half steps. The left turn starts on the first enabled
step after the right turn finishes and completes in one step. Another valid
buffered request replaces only the waiting turn. Requests inside the threshold
leave the buffer alone.

Use `RetargetTurnDirection` for tracking. It replaces the active goal and clears
the buffer and deferred collision. If the target comes back within the
threshold, the actor stops turning immediately.

| Read or change    | Effect                                                         |
| ----------------- | -------------------------------------------------------------- |
| `TargetReached`   | No turn is active. This can also mean a turn was stopped.      |
| `TargetRotation`  | The active or most recent goal. Buffering leaves it unchanged. |
| `HasPendingTurn`  | One request is waiting to start.                               |
| `CanTurn = false` | Pause progress. Direct requests can still edit the work.       |
| `StopTurn()`      | End the active turn and keep its successor.                    |
| `CancelTurn()`    | Clear active, waiting and deferred collision work.             |

## Collision-driven turning

A guard slides along a wall. To face along the slide, report the displacement
the guard **actually covered** after resolution. Subtract any platform carry. A
blocked guard with no movement has no new heading.

For a custom controller, call `navigator.NotifyCollision()` just after
`LateSimulate()`. Both Navigators use the last accepted movement. If you know
the exact contribution of a push, call `navigator.NotifyCollision(acceptedPush)`
instead. Both calls work without a motor and do nothing without turning.
[Gravitas](Gravitas.md#one-fixed-frame) reports physical clipping automatically.

For a standalone actor, pass a `Vector2d` or `Vector3d` to its turn. In this
console example a wall redirects the guard from Right to Forward. The first idle
frame buffers the turn. The next frame applies it.

```csharp
using System;
using FixedMathSharp;
using Trailblazer;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

using var context = TrailblazerWorldContext.CreateOwned();
context.SetFrameRate(32);
var guard = new NavTurning2D(context, NavigationMode2D.TopDown, Fixed64.Half)
{
    Settings = TurnSettings.Immediate
};
var angle = Fixed64.Zero;
guard.NotifyCollision(Vector2d.Forward * Fixed64.Quarter);

for (int step = 1; step <= 2; step++)
{
    context.Simulate();
    guard.TrySimulateTurn(angle, out angle);
    Console.WriteLine(guard.HasPendingTurn ? "Buffered" : "Facing forward");
    context.LateSimulate();
}
```

Use these rules to decide which way an actor will face.

- **Direction.** Top-down uses both axes. Side-view uses horizontal travel only,
  so falling straight down never flips the actor. Spatial walkers use X/Z.
  Flight, climbing and swimming can use vertical travel too. Standalone spatial
  callers choose the plane by passing the appropriate vector.
- **Distance.** The minimum travel in world units is half the body radius
  divided by the current frame rate. Equality qualifies. A radius of ½ at 32 Hz
  gives 1/128 unit. The two-argument planar constructor uses zero radius. Zero
  displacement never starts a turn.
- **Priority.** Active and buffered turns go first. A voluntary heading that
  starts a turn also leaves the report waiting. Explicit frame aim replaces
  deferred work on commit, even when already aligned. A paused turn or zero rate
  waits. Use `CancelTurn()` or retarget to clear a deferred report.
- **Retry.** Set `CanTurnOnCollision` to a predicate such as `() => !isAiming`.
  Returning false keeps the report. The predicate can run on every eligible idle
  step, even while stationary, so keep it cheap and free of side effects. The
  latest nonzero report replaces the previous one. Unrelated movement cannot
  redirect it. An aligned report is consumed without rotating. Abort leaves the
  decision uncommitted.

The parameterless **standalone** spatial `NavTurning.NotifyCollision()` keeps
sampling the position pairs you pass on idle steps until movement qualifies. Use
the displacement overload to keep the heading of one specific impact through a
veto or pause.

## Turn with planar motion

A guard can follow a patrol route while watching a doorway. Set
`navigator.Turning!.Settings = TurnSettings.AngularSpeed(Fixed64.Pi)` for a
top-down guard that can turn half a revolution per second. Send a
`TrekRequest2D` with a null `Move` and the direction to the doorway as `Facing`.
Update that direction each frame to track a moving target. A zero `Move` would
replace the route.

`Navigator2D` owns both the turn and the motor. With a
[standalone motor](NavMotor.md#drive-a-planar-motor-directly), choose the
orientation yourself or give the actor a separate `NavTurning2D`. Share
`TurnSettings` across actors. Keep each queue with its actor.

Here a guard backs away from a threat. This standalone example accepts the whole
step. In a game, resolve the combined pose once and use the accepted angle for
both commits.

```csharp
using System;
using FixedMathSharp;
using Trailblazer;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;

using var context = TrailblazerWorldContext.CreateOwned();
var start = new NavigationMotionResult2D(
    default, NavigationSupportStatus.NotApplicable);
var motor = new NavMotor2D(context, NavigationMode2D.TopDown, start);
var turn = new NavTurning2D(context, NavigationMode2D.TopDown)
{
    Settings = TurnSettings.Immediate
};

context.Simulate();
var input = new TrekRequest2D(-Vector2d.Forward, false, Vector2d.Forward);
var motion = motor.Simulate(input);
var angle = turn.Simulate(
    motor.Pose.RotationRadians, input.Facing, motor.PreparedTravelHeading);
var accepted = new NavigationPose2D(motion.Target.Center, angle);
turn.LateSimulate(accepted.RotationRadians);
motor.LateSimulate(new NavigationMotionResult2D(
    accepted, NavigationSupportStatus.NotApplicable));
context.LateSimulate();
Console.WriteLine($"Moving {motor.Velocity}, facing {motor.Facing}");
```

- **Choose a goal.** Pass explicit aim to `Simulate` to replace the active and
  waiting goals on commit. Otherwise an active turn finishes before the waiting
  request starts. Only an idle turn follows travel. The heading comes from
  voluntary movement before speed limiting. Braking, sliding, buoyancy, gravity
  and platform carry alone supply no heading.
- **Strafe or pause.** Omit the travel heading or set
  `navigator.FaceMovement = false` to keep moving without starting a travel
  turn. An existing goal still runs. Set `CanTurn = false` to pause voluntary
  turns. Disabling Move still allows aiming.
- **Resolve once.** A blocked angle is a committed result. The goal stays
  active, even when the body moved. Validate the resolved result before either
  commit and publish the turn first so motor observers see the new facing. An
  observer exception after publication does not undo the step.
- **Discard a step.** If submission or reading the result fails, cancel the host
  work and abort each open proposal with `AbortTurn()` and `AbortFrameMotion()`.
  The old queue survives. Discard stale proposals after a clock or world reset.
  With a Navigator, use its frame methods alone.

For side-view, keep the collider upright. When `motor.PreparedGripFacing` has a
value, skip turning and call `motor.LateSimulate(result)`. The grip supplies its
sign through the mantle. Otherwise prepare with `motor.Facing` instead of an
angle. Pass the accepted horizontal sign to both `turn.LateSimulate(sign)` and
`motor.LateSimulate(result, sign)`. A flip can succeed even if translation was
blocked. Integrated controllers also leave the queue alone during host-authored
action poses.

Top-down starts at zero radians per second. Set
`TurnSettings.AngularSpeed(Fixed64.One)` to match the former direct motor
without a profile. At zero rate, frame aim holds the pose and preserves both
requests. A queued request with its own positive speed can run when frame aim is
absent. Side-view flips immediately. Save
[standalone peers](Serialization.md#standalone-planar-motor-records) together
between frames.

## Navigator integration

Let the spatial controller prepare the turn in `Simulate()`. The current
rotation, forward vector and turn state still describe the last commit. Call
`LateSimulate()` to publish the accepted pose. Use `AbortFrameMotion()` if
submission fails. You can command the exposed module, but only its Navigator can
step or restore it.

- To backpedal or track a target, supply a nonzero `facingDirection` each frame.
  An enabled turn retargets in immediate mode or at a positive rate. At zero
  rate, frame aim holds the pose and preserves both requests.
- Ordinary movement and route guidance suggest a turn only when enabled and idle
  with no waiting request. They do not queue past headings.
- Set `navigator.FaceMovement = false` to hold a heading after arrival while
  continuing to move. Explicit aiming and collision responses still work. Veto
  collision turns separately if needed.

Check `IsAligned` against the accepted forward vector after commit to decide
when to fire. A blocked final turn stays active even when translation succeeded.
Conversely, a stationary body can finish turning. See the
[custom adapter workflow](Navigator.md#resolve-a-spatial-turn).

## Turn before moving

A tank reaches a corner facing north. Its guide now points east. Use the **last
accepted facing** to decide whether the motor can drive this step. Keep turning
toward the new leg while you wait. If physics blocks the turn, the tank waits
again. Accept the turn on step 17 and it can drive on step 18.

The host decides when to face a target. Choosing Fast, a numeric speed or a
temporary boost never breaks aim. To keep watching a target, disable
`FaceMovement` and supply aim. Pause `Turning.CanTurn` to hold voluntary turns
already queued. Restore your usual policy when the target changes.

These setup fragments assume a guided actor with steering, motor and turning.
Bind the callback once between frames. Top-down angles use radians.

```csharp
tank.Turning.Settings = TurnSettings.AngularSpeed(Fixed64.HalfPi);
tank.SelectGuidedSpeed = (leg, speed) =>
    NavTurning2D.IsAligned(tank.Pose.RotationRadians, leg, Fixed64.Deg2Rad * 5)
        ? speed : TrekSpeed.Stationary;
```

For a spatial walker, compare directions on the ground plane. The spatial
tolerance is in degrees. Keep all three axes when a flyer can pitch.

```csharp
walker.Turning!.Settings = TurnSettings.AngularSpeed(Fixed64.HalfPi);
walker.SelectGuidedSpeed = (heading, speed) =>
{
    heading.Y = Fixed64.Zero;
    return NavTurning.NeedsTurn(walker.Forward, heading, (Fixed64)5)
        ? TrekSpeed.Stationary : speed;
};
```

A side-view rider only needs to flip when horizontal travel changes sign. A
vertical step has no horizontal target, so the rider can continue.

```csharp
rider.SelectGuidedSpeed = (leg, speed) =>
    NavTurning2D.NeedsTurn(rider.Facing, new Vector2d(leg.X, default))
        ? TrekSpeed.Stationary : speed;
```

Keep [preparing and committing](Navigator.md#fixed-step-lifecycle) every step.
Leave automatic facing on and give angular turns a positive speed. A paused
turn, competing aim or a tolerance tighter than the turn threshold can leave the
vehicle waiting. Use a nonnegative tolerance.

If the host already knows the aim, it can choose a speed before preparation. For
example, a top-down guard watching a doorway can hold the route with
`new TrekRequest2D(null, false, aim).WithSpeed(TrekSpeed.Stationary)`. A zero
move takes manual control. In 3D use `SetGuidedTrekSpeed` and
[retarget the installed turn](Navigator.md#face-a-target-while-moving). Restore
the spatial speed when ready to travel.

See
[how the controller picks a speed](Navigator.md#choose-speed-on-a-guided-leg) or
follow the complete examples for
[direct motors and turrets](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Turning/TurnHostWorkflow.Tests.cs),
[planar routes](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.TurnBeforeMoving.cs)
and
[spatial routes](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Navigator/Navigator.TurnBeforeMoving.Tests.cs).

## Serialization

Save after commit or abort. For a standalone turret, save the turn and the
host's accepted orientation at the same step. Restore both before advancing the
clock. For a Navigator, restore the owning controller once. Rebind any collision
predicate on the new actor. A vetoed slide can still turn the actor after
loading, even if it has since stopped moving. See
[serialization](Serialization.md#transactional-load) for the saved fields and
[migration](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md#unreleased)
for older saves.

## Common mistakes

### Expecting an immediate turn

`RequestTurnDirection(...)` buffers a target. Rotation happens during
`TrySimulateTurn(...)`, `LateSimulate(...)` or the owning Navigator’s commit.

### Using `TargetReached` as “nothing is pending”

It describes the active turn only. One buffered target may still exist.

### Expecting collision turning on the notification frame

Collision turning is staged: notify, evaluate and buffer, then simulate the
turn.

### Simulating Navigator-owned turning twice

Send requests to `Turning` and let the Navigator step it. Calling `Simulate`,
`LateSimulate`, `TrySimulateTurn` or `AbortTurn` directly on an owned module
throws.

## Related guides

- [Navigator](Navigator.md)
- [NavSteering](NavSteering.md)
- [NavMotor](NavMotor.md)
- [Gravity](Gravity.md)
