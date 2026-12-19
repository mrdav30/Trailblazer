# NavTurning

A turret can track a scout without a motor or a navigation map. Give
`NavTurning` the turret's current facing, update the aim each fixed step and
apply the returned rotation. A spatial [Navigator](Navigator.md) owns the same
module when you want to combine aiming with travel.

## What the host supplies

Supply the current rotation and forward direction from the same accepted pose.
Supply the current and previous positions so a collision response can use actual
displacement. A stationary turret can use zero for both.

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

A `false` result means keep your rotation. The example turns halfway through the
remaining angle each step. Pass `Fixed64.One` to finish on the next enabled
step. Both request methods cap a positive override at one. With no positive
override, each step uses `TurnRate * context.DeltaTime` clamped to [0, 1]. The
default rate is one eighth per second. It controls a fraction of the remaining
rotation rather than a speed in degrees per second.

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

| Read or change    | Effect                                                             |
| ----------------- | ------------------------------------------------------------------ |
| `TargetReached`   | No interpolation is active. This can also mean a turn was stopped. |
| `TargetRotation`  | The active or most recent goal. Buffering leaves it unchanged.     |
| `HasPendingTurn`  | One request is waiting to start.                                   |
| `CanTurn = false` | Pause progress. Direct requests can still edit the work.           |
| `StopTurn()`      | End the active turn and keep its successor.                        |
| `CancelTurn()`    | Clear active, waiting and deferred collision work.                 |

## Collision-driven turning

`NotifyCollision()` records that an automatic turn should be considered. It does
not rotate immediately.

On a later idle update, turning compares the frame's actual movement with a
radius- and frame-rate-derived threshold. When the movement is large enough, it
buffers a turn toward that movement direction. The following update may then
begin rotation. This fragment uses the same host snapshots as a manual turn.

```csharp
turning.NotifyCollision();

// The first update may only buffer the collision turn.
turning.TrySimulateTurn(
    position,
    lastPosition,
    forward,
    rotation,
    out _);
```

Set `CanTurnOnCollision` when host state needs to veto automatic collision
turning. Returning `false` defers the pending collision turn; a later idle
update evaluates it again without introducing an engine dependency into
Trailblazer.

When driving a full controller, call `navigator.NotifyCollision()` instead so
the notification remains at the host-facing orchestration boundary.

## Navigator integration

Let the controller advance turning once in `Simulate()`. Follow with
`CommitFrameMotion()` and read the resulting pose. Never step the same module
again yourself.

- A nonzero `facingDirection` on an input request retargets every enabled frame.
  Use it for backpedaling or tracking.
- Ordinary movement and route guidance suggest a turn only when enabled and idle
  with no waiting request. They do not queue past headings.
- Set `navigator.FaceMovement = false` to hold a heading after arrival while
  continuing to move. Explicit aiming and collision responses still work. Veto
  collision turns separately if needed.

A host that can reject rotation should test alignment against the accepted
forward vector after commit. `TargetReached` describes interpolation and can be
true even when the body did not accept the final turn.

## Serialization

Restore into an initialized module with the same fixed clock and accepted pose.
For a Navigator, restore the owning controller once. See
[serialization](Serialization.md#transactional-load) for the saved fields and
[migration](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md#unreleased)
for older saves.

## Common mistakes

### Expecting an immediate turn

`RequestTurnDirection(...)` buffers a target. Rotation happens during
`TrySimulateTurn(...)` or the owning Navigator's simulation.

### Using `TargetReached` as “nothing is pending”

It describes active interpolation only. One buffered target may still exist.

### Expecting collision turning on the notification frame

Collision turning is staged: notify, evaluate and buffer, then simulate the
turn.

### Simulating Navigator-owned turning twice

Navigator already advances its turning controller. Calling the lower-level
method again can make frame behavior diverge from the intended lifecycle.

## Related guides

- [Navigator](Navigator.md)
- [NavSteering](NavSteering.md)
- [NavMotor](NavMotor.md)
- [Gravity](Gravity.md)
