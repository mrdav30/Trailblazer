# Navigation motors

<a id="navmotor"></a>

Use a motor directly when your host supplies movement input and resolves body
motion. [`NavMotor2D`](xref:Trailblazer.Navigation.Motor.NavMotor2D) handles
top-down and side-view movement. `NavMotor` handles spatial movement, including
jumping, falling, sliding, water, flight, climbing, and moving platforms.

Use [Navigator or Navigator2D](Navigator.md) to add guide following, authored
actions, and cell occupancy. For a manual player with host aim,
[install just the motor](Navigator.md#choose-controller-modules) and keep
controller occupancy. The motors also work without a navigation map.

## Choose a frame owner

If you created the motor, drive it directly. If you created a Navigator, let it
drive the motor. Both expose the actor's modules through `motor.Handler`. A
composed motor rejects direct frame operations and population. Use the
[controller loop](Navigator.md#fixed-step-lifecycle) for that actor.

- **Planar.** Pass a `TrekRequest2D` to `Simulate`. Resolve the absolute target.
  Pair the accepted pose with a `TrekCondition2D` in a
  `NavigationMotionResult2D` and call `LateSimulate`.
- **Spatial.** Pass a `TrekRequest` to `Simulate`. Resolve the displacements and
  rotation. Call `LateSimulate` with the accepted transform and a
  `TrekCondition`. A standalone [NavTurning](NavTurning.md) can supply the
  voluntary rotation. [Choose its mode](NavTurning.md#choose-how-to-turn), then
  call `Simulate` from the committed pose, compose the result with the platform
  delta in that order and resolve once. Pass the same accepted rotation to
  `turn.LateSimulate` and `motor.LateSimulate`. If submission fails, abort both
  open steps.

Both motors accept host orientation. For automatic facing,
[compose a turn](NavTurning.md#turn-with-planar-motion) alongside the motor.
Replacing locomotion leaves the turn settings and queue intact. For a
[collision response](NavTurning.md#collision-driven-turning), report accepted
travel without carry to the turn after committing both modules. The motor does
not own the facing decision.

### Follow a guide with independent modules

When a turn or a short leg limits travel, feed steering and the motor the same
accepted pose. These examples run alongside equivalent Navigators in the test
suite.

- [Top-down vehicle and side-view walker](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Composition/PlanarRouteTests.cs).
  For ordinary Solid travel, `PlanarMovement.Simulate(motor, steering, speed)`
  prepares **both** peers. It uses the motor's support and acceleration and asks
  steering to check only the distance the actor can travel. Pass
  `selectGuidedSpeed` to aim before moving. Resolve the absolute target once.
  Give `motor.LateSimulate` and `steering.LateSimulate` the same result.
- [Spatial walker](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Composition/SpatialRouteTests.cs).
  Call `steering.Simulate(actor, out var action)` once. On an ordinary step,
  set `request.Direction` to that heading and `request.FootPosition` to the
  sampled foot. Use `SpatialMovement.Simulate(motor, steering, request,
  out var travel, out var carry, out var rotationDelta)`. It
  [checks voluntary travel](NavSteering.md#check-the-next-step) without
  shortening carry, gravity or a jump. Use `steering.TargetDirection` for
  automatic facing after a retry. Use the motor directly while waiting or
  executing a host action. The next sample observes the accepted position.

For either route, prepare the optional turn independently and return its
accepted rotation or facing. Abort each open proposal if submission fails.

## Drive a planar motor directly

Create one motor per body. Begin with the body's accepted pose and physical
support. A top-down motor takes two-axis analog input in world X/Z and uses
`NotApplicable` for support. A side-view motor uses horizontal Move and logical
facing. Its second component represents elevation along world Z.

This top-down example assumes an existing `TrailblazerWorldContext` and a host
body at the plane's origin. `ResolveBodyTarget` stands for the host's motion
solver, which returns the actual pose after applying collision constraints.

```csharp
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;

var pose = new NavigationPose2D(Vector2d.Zero, Fixed64.Zero);
var condition = new TrekCondition2D(
    NavigationSupportStatus.NotApplicable);
var initial = new NavigationMotionResult2D(
    pose, condition);
var motor = new NavMotor2D(
    context, NavigationMode2D.TopDown, initial);

// Each fixed frame:
context.Simulate();
var input = new TrekRequest2D(Vector2d.Right,
    jumpRequested: false).WithSpeed(TrekSpeed.Moderate);
var request = motor.Simulate(input);
var accepted = ResolveBodyTarget(request.Target);
motor.LateSimulate(new NavigationMotionResult2D(
    accepted, NavigationSupportStatus.NotApplicable));
context.LateSimulate();
```

Here the actor requests [its Moderate pace](#configure-move-speeds). Apply
`WithSpeed` to a fresh request each frame. Without a speed override,
`default(TrekRequest2D)` uses Fast. Half stick requests half the selected speed.
Stationary asks the actor to stop steering. A moving swimmer can still coast or
rise under buoyancy. A side-view flyer may need more thrust to offset gravity. A
stationary climber holds the grip and a mantle already underway continues toward
its cleared exit.

`request.Target` contains an absolute center in world units and a rotation in
radians. `motor.Pose` and `motor.Velocity` describe committed motion. Velocity
is the accepted displacement divided by the prepared step, in world units per
second. A null `Move` requests a stop. The motor stops immediately by default or
brakes with [gradual movement](Navigator.md#tune-planar-movement). Jump and
descent inputs still apply where supported.

When you [turn before moving](NavTurning.md#turn-before-moving), allow room to
brake. Stationary caps planar Move at zero immediately. A spatial walker can
keep moving while it decelerates. For gradual braking on a direct planar motor,
release the stick at Fast. On a Navigator a null move follows any active guide.

A direct motor leaves `Facing` intent to you. Top-down holds the last angle
until you supply a different resolved pose. In side-view, pass the accepted
horizontal sign to `LateSimulate(result, sign)` or omit it to keep facing. A
prepared grip overrides that sign.

For a shared physics world, prepare all motors, resolve once, then commit every
accepted result within the same context frame. Call `AbortFrameMotion()` if the
host discards the prepared frame. Wait until the next fixed step before
preparing again.

Discard pending motion after a context or world reset. Refresh side-view support
at the accepted pose before preparing the first step after reset.

A side-view motor inherits [world gravity and fall speed](Gravity.md). Override
one actor through `motor.Handler.Forces`. A top-down motor never applies
vertical forces.

The commit above uses the compact result constructor. If the host samples
contacts separately, pass `new NavigationMotionResult2D(accepted, condition)`
with fresh evidence at the accepted pose. Inspect it through `result.Condition`.
A wet floor can supply support and water together. A missing water sample leaves
contact unknown. `NavigationWaterContact2D.Dry` confirms an exit.

For side-view, supply a fresh `Found` witness at the accepted pose, `NoSupport`
for a completed miss, or `Unavailable` when the host could not sample support.
The motor compares the upward component of the sample's normal with its
walkability threshold, which defaults to `1/2` in side-view. It uses walkable
support for slope movement and jump admission. To replace the sample at the
current accepted pose outside a prepared motion, call `RefreshSupport`. For a
grounded motor riding a registered carrier, pass the host's fixed-frame anchor
displacement to `Simulate`. Transform the same local anchor through the previous
and current poses of the same live registration. Pass zero if the carrier is
unavailable or replaced. The target already includes enabled carry. Use
[`WithPlatform()`](Navigator.md#jump-from-a-moving-carrier) to retain the
anchor's horizontal speed after a jump. Supply no further carry in the air. See
[tuned jumps](Navigator.md#tune-side-view-jumps) for press and hold inputs and
[side-view motion](Navigator.md#prepare-and-commit-side-view-motion) for gravity
and controlled descent. Side-view target rotation is zero.

For [swimming](Navigator.md#swim-in-either-planar-mode), pass a profile with
`WithWater()` and add `TraversalCapability.Swim` to the motor's capabilities.
Supply `water` on the initial `NavigationMotionResult2D` and each accepted
result. Pass `TrekRequest2D.WithSwim` to `Simulate`. If contact changes between
steps, use `RefreshSupport` to replace both physical samples. The
[standalone pool tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DWater.Tests.cs)
show surface crossing, breath recovery and clipped breaches.

For a [side-view ladder or ledge](Navigator.md#climb-a-side-view-ladder),
install `WithClimb()`, include `TraversalCapability.Climb` and bind
`motor.Handler.Climb!.ClimbResolver` between frames. Pass
`default(TrekRequest2D).WithClimb(Fixed64.One)` to `Simulate` to ascend. Return
the actual accepted pose and support to `LateSimulate`. The
[standalone climb tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DClimb.Tests.cs)
cover inclined ladders, clipped jumps and blocked exits without a map.

For [guided swimming or flight](Navigator.md#guide-a-swimmer-or-flyer), let
`Navigator2D` supply direction to these same modules and prove each requested
step against the published map.

For [manual flight](Navigator.md#fly-in-either-planar-mode), pass a profile with
`WithFly()` and include `TraversalCapability.Fly` in the motor's `capabilities`.
Send the same `TrekRequest2D.WithFlight` command to `motor.Simulate` as a
Navigator would receive. The host grants flight each frame and resolves
collisions. Both modes enter flight from accepted motion and retain the
unblocked components on commit. See the
[standalone flight tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DFlight.Tests.cs)
for hover, clipping and the first step after permission loss.

For [steep slopes](Navigator.md#slide-down-a-steep-ramp), install `WithSlide()`
and supply the host's current `NavigationSupport2D` witness after each step.
Prefer a walkable floor if both surfaces are in range. A completed miss or an
unavailable sample ends the slide. The
[standalone Slide tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DSlide.Tests.cs)
show how clipping affects the first airborne step.

Pass a `LocomotionProfile2D` when constructing the motor or call
`SetLocomotionProfile` after `LateSimulate()` and before the next `Simulate()`.
Read the installed profile through `motor.Handler.Profile`.

The
[direct planar motor tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2D.Tests.cs)
show clipped top-down motion and side-view carrier motion with no navigation
map. The
[carrier jump tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DPlatform.Tests.cs)
cover launch, air input, clipping, landing, and replay.

## Drive a spatial motor directly

Start with the host's current `TrekCondition`, then resolve and finalize each
frame using the [two-phase frame contract](#the-two-phase-frame-contract). For
example, this fragment requests forward swimming at the actor's Moderate swim
speed. Supply the current root and rotation from the host.

```csharp
var frameRequest = new TrekRequest
{
    Origin = root,
    Rotation = rotation,
    Direction = Vector3d.Forward,
    Speed = TrekSpeed.Moderate,
    IsRequestingSwim = true
};
```

Choose a speed explicitly. A new spatial request defaults to Stationary. The
[active module](#configure-move-speeds) supplies the presets. The same Moderate
order can slow a walker and speed up a swimmer on entering water. A numeric
request keeps its original value and each module caps it at Fast.

To preview horizontal steering, call
`motor.GetHorizontalTargetSpeed(localDirection, speed)` in the actor's local
coordinates. It includes analog input, direction limits, air control, the actor
effect and swimming drag. For diagonal input, the preview uses ordinary
`Vector2d.Magnitude` rounding. A speed just below one can display as one.
Slopes, acceleration and collisions can change the result. Read committed
velocity to measure progress.

Walking and ordinary air control use horizontal facing, even when the body
pitches or rolls. If forward points straight up or down, the right axis supplies
the heading. Swimming and flight keep the full rotation.

For a vehicle that must turn before it can drive sideways, set
`motor.Handler.Move.MaxSidewaysSpeed` to zero. A diagonal command keeps its
forward or reverse input and drops the sideways part. The motor can stop at the
forward distance of a waypoint without snapping sideways onto it. Turn toward
the actual waypoint to finish the approach.

Set `MaxSwimSidewaysSpeed` on the installed Water module separately. A swimmer
can still dive or surface with strafing disabled. These settings limit voluntary
steering. Existing momentum and platform motion can still carry the actor
sideways.

When [turning alongside the motor](NavTurning.md#when-a-host-can-block-a-turn),
use the same starting rotation for both. Resolve the combined pose once. Finish
the turn and motor before saving either. For an abandoned step, call
`AbortTurn()` and `AbortTraversalFrame()` on the open proposals.

## Read the last accepted contact

Imagine a scout walking into a pool. The floor is still within reach, the scout
is swimming and the guide is waiting for the host to finish a transition. Each
answer comes from a different part of the actor.

```csharp
// After navigator2D.LateSimulate()
var motor = navigator2D.Motor;
var state = motor.CurrentState;
var floor = state.Support;
bool wet = motor.IsInLiquid;
bool swimming =
    motor.Handler.Water?.IsSwimming == true;
var action = navigator2D.PendingTransition;
```

The [planar state](xref:Trailblazer.Navigation.Motor.TransitState2D) and
[spatial state](xref:Trailblazer.Navigation.Motor.TransitState) stay live. Keep
`state.ToTrekCondition()` if you need a snapshot. Installing or removing modules
doesn't erase a contact. Use the same reads on a standalone motor.

### Follow one step

1. At initialization, `PreviousState` is null. Preparing motion leaves both
   observations alone. A discarded proposal or invalid result can't create a
   landing.
2. Commit the accepted motion. On entering the pool, `PreviousMedium` can still
   be Solid while `Medium` is Liquid. Check `motor.IsGrounded` to see whether
   walkable ground supports movement. A steep ramp, held grip or swimmer above a
   floor can have a support witness without being grounded.
3. Refresh contact at the accepted pose if the water rises between steps.
   `RefreshSupport` in 2D and `SyncTraversalState` on a standalone spatial motor
   update the current sample only. The next commit uses that corrected sample as
   its starting point. Refreshing onto walkable ground ends a fall silently. In
   3D, a steep ramp ends airborne braking but can leave the fall active. A
   missing sample (`Unknown`) cannot refund a spent jump. Solid or Liquid
   contact restores the allowance and keeps the cooldown.

`motor.StateChanged` compares two known media. It can stay true across
refreshes, so don't count it as a new event on every read.
[Route progress](Navigator.md#inspect-a-controller-owned-motor) follows the
action contract. The host can still owe the guide a Solid departure after the
body has entered Liquid.

### Interpret the evidence

- **Planar.** Wet contact wins even without Water installed. Check
  `state.IsSubmerged` and `state.WasSubmerged` for immersion, and
  `state.WaterContact` to distinguish an unsampled surface from dry. Otherwise a
  side-view floor indicates Solid and a completed support miss indicates Gas.
  Unavailable support and a dry top-down sample give Unknown. Neither
  establishes flight. `SlopeAngle` measures the support normal's inclination in
  degrees. Check `SupportStatus` before interpreting zero.
- **Spatial.** The host supplies the medium. A Liquid sample can include a floor
  in `state.GroundState`. The floor cannot attach a swimmer to a deck. Check
  `state.IsSubmerged(root.Y)` with the accepted root. A Gas sample can retain
  the launch surface, so use `motor.IsGrounded` for current grounding.

See [restoring contact history](Serialization.md#restore-contact-history) before
replaying a saved step.

## What the motor owns

`NavMotor` owns:

- current and previous traversal state;
- installed locomotion modules and their tuning;
- deterministic movement output for the current fixed frame;
- jump, fall, swim, flight, climb, slide, and platform lifecycle state;
- locomotion events.

The host still owns:

- collision detection and environment probing;
- the authoritative transform or kinematic body;
- applying returned motion deltas;
- producing the refreshed `TrekCondition` after movement;
- engine-specific physics and animation.

The motor never performs a raycast or reads an engine object implicitly.

## Motion quantities and units

Use consistent world units for distance and the context's fixed `DeltaTime` for
elapsed simulation seconds. These quantities are related, but not
interchangeable:

| Quantity                                   | Meaning over one fixed step                        | Units                          |
| ------------------------------------------ | -------------------------------------------------- | ------------------------------ |
| Displacement                               | `currentPosition - previousPosition`               | world units                    |
| Frame-average velocity                     | `displacement / DeltaTime`                         | world units per second         |
| Velocity change from constant acceleration | `acceleration * DeltaTime`                         | world units per second         |
| Next velocity under constant acceleration  | `previousVelocity + acceleration * DeltaTime`      | world units per second         |
| Frame acceleration                         | `(currentVelocity - previousVelocity) / DeltaTime` | world units per second squared |

The shorthand `velocity = acceleration * time` assumes constant acceleration and
an initial velocity of zero. It is not the general velocity update.

`Simulate(...)` returns `locomotionDisplacement` for the current fixed step: the
motor has already multiplied its resolved velocity by `DeltaTime`.
`platformDisplacement` is additional platform displacement, and
`platformRotationDelta` is the platform rotation delta. The built-in Navigator
adds both displacement outputs to position during `LateSimulate()`. Do not
multiply either displacement by time again.

These outputs are not physical forces or impulses. A host using mass-based
physics must explicitly convert between its body's quantities and Trailblazer's
motion contract. Inverse mass converts force to acceleration (`a = F / m`) or
impulse to a velocity change (`deltaVelocity = impulse / m`); it must not be
applied to an already computed velocity or displacement. The core motor does not
require a rigid body or an assumed physical mass of one.

### One-step corrections and gradual response

Dividing a velocity change by the timestep does not make the response gradual.
For a positive `DeltaTime`, consider this one-step calculation:

```text
acceleration = (desiredVelocity - currentVelocity) / DeltaTime
nextVelocity = currentVelocity + acceleration * DeltaTime
             = desiredVelocity
```

With ordinary, unclamped integration and no other contributions, this reaches
the target in one step, subject to fixed-point rounding. Canceling velocity with
`-currentVelocity / DeltaTime` is the same calculation with a target of zero;
both expressions compute acceleration, not force. Canceling downward velocity
uses the vertical component of that equation.

The spatial motor gives steering one velocity-change budget per frame,
`maxAcceleration * DeltaTime`. For example, with a limit of 2 units/s per frame,
a requested change of (3, 0, 4) scales to about (1.2, 0, 1.6). The axes share
the limit. The motor checks the combined length after rounding. A zero budget
leaves no steering adjustment. Gravity, contact response and platform motion
still apply independently.

Spatial acceleration can be zero, and a small rate can round to zero for the
chosen step. Gradual planar Move requires positive rates and allows at least one
raw unit of change. When climbing in either dimension, a clipped step only
contributes the speed the host accepted. Reversing direction starts from rest.

If a spatial velocity difference or the length needed to scale it cannot fit in
`Fixed64`, `NavMotor.Simulate` throws `OverflowException` and cancels the
proposal. Reduce the target or correct the starting velocity before retrying. Do
not commit a failed proposal.

Neither acceleration nor an immediate velocity change is inherently more
deterministic. Lockstep peers need the same authoritative inputs, timestep,
fixed-point calculations, state, and execution order. A gradual response that
lags behind a platform may be undesirable gameplay, but identical lag on every
peer is not itself a desynchronization.

## The two-phase frame contract

Direct motor integration has two phases in the same simulation frame:

1. Call `Simulate(...)` with the frame's `TrekRequest`.
2. Apply its locomotion/platform displacements and rotation delta.
3. Refresh contact, medium, surface, ceiling, and platform state.
4. Call `LateSimulate(...)` with the resulting snapshots.

```csharp
context.Simulate();
if (motor.Simulate(
        frameRequest,
        out Vector3d locomotionDisplacement,
        out Vector3d platformDisplacement,
        out FixedQuaternion platformRotationDelta))
{
    ApplyMotion(locomotionDisplacement, platformDisplacement, platformRotationDelta);
    TrekCondition refreshed = ProbeTraversalState();

    motor.LateSimulate(
        newPosition,
        lastPosition,
        newRotation,
        refreshed,
        newFootPosition,
        acceptedExternalDisplacement: acceptedCarry);
}
context.LateSimulate();
```

`ApplyMotion(...)` and `ProbeTraversalState()` are host placeholders. They are
where an engine adapter or simulation body performs its own work. Here
`acceptedCarry` is the part of the returned platform travel that survived
collision resolution. Include any other accepted host displacement too. Pass
`Vector3d.Zero` when none was accepted. If omitted, the motor assumes the full
carrier motion when the pose matches the target and zero otherwise.

Pass the actual accepted positions to `LateSimulate(...)`, after the host has
resolved movement and collisions. The motor derives frame velocity from that
displacement, not from an unfulfilled requested destination. See
[Navigator's committed motion](Navigator.md#committed-motion-and-locomotion-state)
for the distinction between observed controller motion and locomotion state.

Calling `Simulate(...)` again while the traversal is open returns `false` so
motion is not accumulated twice. Leaving a traversal open across a frame
boundary is an error: finalize it in the opening frame or call
`AbortTraversalFrame()` when the host intentionally discards that frame.

For a [flight step](#controlled-flight), read `HasPendingFlight` between
preparation and finalization to decide how to resolve the motion. Read
`IsFlying` after finalization to choose the animation. An actor can steer up on
the first step and still end it standing under a low ceiling.

With `Navigator`, the equivalent public lifecycle is simpler:

```csharp
context.Simulate();
navigator.Simulate();
navigator.LateSimulate();
context.LateSimulate();
```

Navigator owns the motor ordering and feeds its own committed snapshots back
into finalization.

### Retry a blocked jump

Imagine a scout under a low ceiling. After `Simulate`, the scout can have
`HasPendingLaunch` set and a positive requested step. Resolve the step first. If
the scout moves sideways but stays on the floor, report the accepted pose and
Solid contact. The scout keeps its jump. Clear the obstruction and press again
on the next eligible frame. Once the host accepts the ascent into Gas,
`LateSimulate` spends one jump and raises `OnStartJump`.

Use `HasPendingLaunch` when checking whether the foot actually left support. A
probe may still reach a floor below the foot. A blocked actor standing on a
lift, on the other hand, can rise without jumping. Pass the **accepted** part of
lift or other host motion as `acceptedExternalDisplacement` when it contributes
to the final position. The motor includes it in world velocity and excludes it
from the launch check.

Set `TrekRequest.IsRequestingJump` once per press. Use `IsHoldingJump` on later
frames to [extend an accepted jump](Gravity.md#jump-height-and-held-input). For
an extra launch the actor must still be rising after a previous jump. The new
impulse must add upward travel beyond the ascent already in progress. A
horizontal climb detach must add outward travel instead. It grants no upward
hold. A breach needs an accepted exit from Liquid into Gas.
[Gravitas](Gravitas.md#one-fixed-frame) resolves all actors together.

## Configure Move speeds

For a quick start, keep the default modules and send `TrekSpeed.Fast`. To supply
one maximum, use `TrekSpeeds.FromMaximum(maximum)` or the planar
`TopDown(maximum)` and `SideView(maximum)` factories. Slow is about 20%,
Moderate 50% and Fast 100%. A single climb speed applies to every moving preset.
The module still needs permission and contact.

A guard, a truck and a penguin can all receive the same Moderate order. Here the
guard aims for 5 units per second, the truck 12 and the penguin 2. On entering
water the penguin can swim at 10 before drag. No order changes.

```csharp
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;

var guard = new TrekSpeeds(Fixed64.Two, (Fixed64)5, (Fixed64)9);
var truck = TrekSpeeds.FromMaximum((Fixed64)24);
var penguin = new TrekSpeeds(Fixed64.One, Fixed64.Two, (Fixed64)3);
var swimming = new TrekSpeeds((Fixed64)4, (Fixed64)10, (Fixed64)20);
var patrol = NavigationMotorSettings2D.TopDownWithSpeeds(guard);
var vehicle = LocomotionProfile.CreateDefault();
vehicle.Move.Speeds = truck;

var sideView = new LocomotionProfile2D(
    NavigationMotorSettings2D.SideViewWithSpeeds(penguin))
    .WithWater(swimming);
var spatial = new LocomotionProfileBuilder()
    .WithMove(new MoveLocomotion { Speeds = penguin })
    .WithWater(swimming).Build();

var order = TrekSpeed.Moderate;
var walk = new TrekRequest { Direction = Vector3d.Forward, Speed = order };
var swim = default(TrekRequest2D).WithSwim(Vector2d.Right).WithSpeed(order);
```

Use `WithFly(speeds)` or `WithClimb(speeds)` the same way. For more control,
pass a module such as
`WaterLocomotion2D.WithSpeeds(swimming, (Fixed64)32, waterDragFactor: Fixed64.Zero)`.
Spatial hosts can assign `Speeds` on a module between traversals. For a planar
actor, replace the [profile between frames](#setup-and-locomotion-profiles).
Tuning Move leaves the other presets alone.

- Choose nonnegative speeds with Slow ≤ Moderate ≤ Fast. Equal speeds are valid.
  `TrekSpeeds.Default` is 0.1, 0.25 and 0.5. `default(TrekSpeeds)` is all zero.
  To preserve custom proportions, `guard.ScaleTo((Fixed64)18)` gives 4, 10
  and 18.
- For an escort moving at 3.5, send
  `TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(7, 2))`. The guard targets
  3.5 and the penguin reaches at most 3 on land. A host supplying its own travel
  can call `guard.Resolve(escort)` for the base speed.
- To slow just one actor, set `motor.SpeedMultiplier = Fixed64.Half;` before
  preparation. Restore `Fixed64.One` to remove the effect. Combine equipment and
  status effects in the host. A guard requesting 90 first caps at 9 and targets
  4.5 with that slow. Haste can exceed Fast. Keep the effective speed within the
  Fixed64 range, including any speed limit used while braking. Overflow can
  reject preparation.
- An effect follows the actor through profile changes. It scales voluntary
  steering, including slide control. Gravity, jump impulse, passive sliding,
  carrier motion, turning and authored mantle travel keep their own rules. A
  zero factor can leave momentum. Commit the actual motion.

For swimming and flight the axes share one budget. Input above unit length is
normalized. At speed 10, a flyer steering 0.6 forward and 0.8 up targets 6
forward and 8 up. An ascent limit of 6 clips only the upward part. Set
`MaxHorizontalSpeed` to zero for vertical-only flight and keep a positive flight
preset. Spatial backward and sideways limits can reduce a ground speed but can
never make Slow faster.

## Share tuning across actors

Keep one template per setup. Call `CreateForActor()` once for each motor or
Navigator you construct. This setup fragment assumes side-view `settings` with a
positive jump speed.

```csharp
var planar =
    new LocomotionProfile2D(settings)
        .WithMove().WithJump();
var walker = planar.CreateForActor();
var scout = planar.CreateForActor();
walker.Jump!.IsEnabled = false;

var spatial =
    LocomotionProfile.CreateDefault();
var patrol = spatial.CreateForActor();
var guard = spatial.CreateForActor();
guard.Move.Speeds = TrekSpeeds.FromMaximum((Fixed64)6);
```

Each copy starts with the template's installed kinds, built-in tuning and
enabled flags. Motion, timers and world bindings stay with the original actor.
Bind the climb resolver per actor. Use a host factory to construct derived
spatial modules with additional settings.

Installing a profile keeps the module instances you supplied. Assigning a
profile to another variable or changing just one slot retains references to the
other modules. A second handler rejects an already installed module before
changing its own state. For a spatial Navigator, return a fresh actor profile
from `CreateLocomotionProfile()` or retain one per actor. Reinitializing a
pooled spatial motor clears transient state even on retained modules.

In either dimension, `motor.Handler` exposes `Has<T>()`,
`TryGet<T>(out var module)`, `Require<T>()` and `GetLocomotions()`. A disabled
module remains installed. Check `IsEnabled` to tell whether it can run.
Disabling a module clears its transient state. Make changes between frames. Use
`ClearAllTransientState()` to reset enabled modules without enumerating them
yourself. It skips disabled slots. The public `GetLocomotions()` iterator is
useful for inspection and allocates when enumerated.

## Setup and locomotion profiles

For `Navigator2D` and `GravitasNavigator2D`, see
[planar locomotion configuration](Navigator.md#configure-planar-locomotion).

A direct motor binds to one usable `TrailblazerWorldContext` and starts from one
host-supplied traversal condition:

```csharp
var motor = new NavMotor(context, initialCondition);
```

The default locomotion profile installs:

- `Move`, `Fall`, and `Platform` as required core modules;
- `Jump`, `Slide`, `Water`, `Fly`, and `Climb` as the built-in optional modules.

Each motor owns its own module instances. Two Navigators can therefore use
different movement speeds, gravity overrides, jump heights, water behavior, or
installed module sets without global controller state.

Use `SetLocomotionProfile(...)` to replace the complete composition, or
`ConfigureLocomotions(...)` to start from the current handler settings. A
traversal keeps the same modules from `Simulate` through the return of
`LateSimulate`. While it is open, profile changes and direct edits through
`Handler.Install`, `Replace`, `Remove` or `ApplyProfile` throw
`InvalidOperationException` before any swap or configuration callback. Removing
a required or absent module still returns `false`.

Read `Handler.JumpCount` after commit, even if Jump has been removed. Check
`Handler.IsHoldingJump` and `Handler.IsCoolingDown` separately. An actor can
still extend its last jump while cooling down. Swapping profiles during a jump
preserves the actor's accepted velocity. Replacing enabled Jump with enabled
Jump also carries the launch direction, hold window and elapsed cooldown into
the new tuning. Disabling or removing Jump clears its hold and cooldown.
Reinstalling it cannot refund a launch.

A positive cooldown begins when the actor spends the last launch or starts
descending with a spent launch and no active cooldown. This works even with Fall
reporting disabled. Landing replenishes the allowance. A running cooldown still
has to finish before another launch.

For example, if a jump should disable future jumps, record that intent in
`OnStartJump` and call `motor.Handler.Remove<JumpLocomotion>()` after
finalization or after `Navigator.LateSimulate()` returns. A callback cannot
simulate, finalize or abort its own traversal.

A failed [movement observer](#events) leaves the frame closed. A failure
**before acceptance** can leave a spatial traversal open. On a standalone motor,
`AbortTraversalFrame()` discards proposed jump, hold release, cooldown and
flight changes and restores the previous swim mode. Other preparation changes
remain. For a Navigator, restore a valid checkpoint or reset and initialize the
controller again. If physics failed, follow the
[Gravitas recovery procedure](Gravitas.md#one-fixed-frame).

Public modules are available through `Handler`, for example:

```csharp
motor.Handler.Move.Speeds = TrekSpeeds.FromMaximum((Fixed64)6);
motor.Handler.Jump!.BaseJumpHeight = new Fixed64(2);
motor.Handler.Water!.BuoyancyFactor = Fixed64.One;
```

Optional modules can be absent under a custom profile. Check nullable module
properties before tuning them.

## Movement by traversal state

### Solid

Disabling Move suppresses ordinary ground and air steering. Gravity, swimming,
and flight still use their own rules.

Grounded movement applies acceleration, friction, slope projection, and a small
downward ground-stick bias.

#### Check a spatial slope

Use `motor.IsGrounded` to decide whether the actor has walkable footing.
On Solid, two other checks describe an angle in degrees. Both use its
magnitude, so walking downhill cannot turn a steep ramp into a walkable one.

- `IsTooSteep(angle)` is true above the cutoff returned by
  `MoveLocomotion.GetMaximumWalkableAngle(move.SlopeLimit)`. With the default
  45° limit, 45° is steep and 45° minus `Fixed64.Epsilon` is walkable.
- `IsOnSlope(angle)` is true only for a walkable incline **over 1°**.
  That lower bound keeps tiny tilts out of the speed curve. A walker on
  level ground can be grounded while both angle checks return false.

When `ModifySpeedOnSlope` is enabled, the speed curve uses the signed angle
after directional limits and actor effects set the target speed. Raise the
limit above 45° by at least one epsilon and the default curve scales a 45°
climb to 80% and a descent to 120% of that target before friction and
acceleration. [Side-view support](Navigator.md#slide-down-a-steep-ramp)
uses an inclusive minimum up dot instead of degrees.

Horizontal movement along the support normal's horizontal component is downhill;
movement against it is uphill. The motor projects ground velocity onto the
support plane once, without flipping its vertical component afterward. Contour
movement still uses the surface's inclination for slope limits. Idle slope
handling retains the downhill bias used by gravity and sliding.

`GroundCondition.SurfaceNormal` is the exact host-provided world-space support
normal. It is independent of `PlatformSnapshot.Transform`: the normal describes
collision geometry, while the transform describes carrier movement. Use
`Vector3d.Up` for flat ground and `Vector3d.Zero` only when no normal was
sampled. See [moving platforms](#moving-platforms-attachment-and-momentum) for
how attachment differs from departure-velocity transfer.

#### Slide on steep ground

Give the motor an upward-facing Solid normal. A flat surface stays walkable even
at a zero slope limit. When `IsTooSteep` classifies an incline as too steep to
walk, an enabled
[Slide module](xref:Trailblazer.Navigation.Motor.SlideLocomotion) targets motion
down the ramp. It replaces ordinary ground friction and the downward bias. The
ground acceleration limit still applies to changes from the velocity the host
accepted.

As in [side-view Slide](Navigator.md#slide-down-a-steep-ramp), `SlidingSpeed`
sets the neutral speed **along the ramp**. With Fast, a speed multiplier of one
and the defaults on a frictionless surface, neutral input targets 30 units/s,
full uphill input brakes to 15 and full downhill input targets 45. Set
`SpeedControl` to 1 to allow a full stop. Stationary requests and disabled Move
leave the passive slide intact.

In 3D, the motor also reads horizontal input across the ramp and scales it by
`SlidingSpeed` and `SidewaysControl`. Both components are divided by one plus
surface friction. Unit friction halves them. Sync or finalize with fresh support
so leaving the ramp ends Slide immediately. Committing a walkable landing ends
Fall in time for the next ground jump. The host resolves collisions and supplies
the accepted displacement.

### Gas

Gas is the physical airborne medium. Jumping and falling are separate locomotion
states within Gas. Flight and climbing have their own force rules.

For ordinary free fall, the motor inherits [world forces](Gravity.md). Set
`motor.Handler.Forces.TerminalVelocity` to a speed in units/s to pin a limit,
zero to stop descent or `null` to remove the limit. Negative values throw. Call
`ClearTerminalVelocityOverride()` to follow the world again.

Gravity and held-jump compensation apply before the limit, even with Fall
disabled. Controlled descent uses its own target and braking rate. As in
[side-view](Navigator.md#limit-side-view-fall-speed), a fully accepted step
keeps the integrated fall speed. Clipped travel reduces that speed. Include any
host push in `acceptedExternalDisplacement` when finalizing traversal.

### Controlled flight

Set `TrekRequest.IsRequestingFlight` and enable `FlyLocomotion.CanFly` to steer
in flight. A spatial Navigator also checks `TraversalCapability.Fly`. Climbing,
liquid contact and an unknown medium prevent entry. Local X/Z controls
horizontal travel and local Y selects ascent or descent. The motor shares the
selected flight speed across the axes. It checks the rounded local X/Z target
against `MaxHorizontalSpeed` before applying the actor's speed multiplier.
`MaxFlyAcceleration` limits the change toward the resulting velocity across all
three axes.

Spatial and [side-view flight](Navigator.md#fly-in-either-planar-mode) share
vertical steering and gravity compensation. The defaults target 1.5 units/s in
each direction with acceleration 20 units/s² and full gravity compensation. Use
neutral input to brake to a hover.

Suppose a falling actor switches on a jetpack. Before `Simulate`, set
`IsRequestingFlight` for this step. Once the motor admits flight,
`HasPendingFlight` is true. The actor can steer immediately while `IsFalling`
still describes the last accepted frame.

- Report Gas to `LateSimulate` for an airborne result. Even zero travel can be a
  hover. Flight ends the fall or jump hold and keeps spent jumps. On the next
  frame, keep requesting flight to stay in control.
- Report Solid if the actor stays on the floor, or Liquid if it enters water. A
  previous floor correction cannot launch a hovering actor.
- To discard a standalone step, call `AbortTraversalFrame()`. The previous fall,
  jump hold or flight can continue. To withdraw permission after preparing the
  step, abort and retry with `CanFly` off. Once you commit an exit, gravity acts
  on the accepted velocity.

Change modules between frames. Replacing Move or retuning an enabled, permitted
Fly in flight keeps the accepted velocity. Disabling or removing Fly ends flight
immediately. A proposed [grip](#climbing-and-mantling) takes over steering but
ends flight only at commit. See the
[standalone flight tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/FlightCommit.Tests.cs).

### Fall-preserving controlled descent

Side-view actors use the same vertical speed rule with their own accepted
support and fall continuation. See
[side-view input and tuning](Navigator.md#prepare-and-commit-side-view-motion).

`FallLocomotion` can optionally provide controlled descent without entering
flight. The host configures `CanControlDescent`, a positive
`ControlledDescentTerminalSpeed`, a positive `ControlledDescentDeceleration`,
and an optional lateral `ControlledDescentControlMultiplier`. It then requests
descent for the frame through `TrekRequest.IsRequestingControlledDescent`, or
through the matching Navigator input methods. The deterministic defaults are a
terminal-speed magnitude of `3/2` units per second, a deceleration of `20` units
per second squared, and a lateral-control multiplier of `3/8`; control itself
remains opt-in by default.

Controlled descent activates only for an already falling scout in Gas when the
fall module is enabled and configured. Flight, climbing, and active swimming
prevent activation. While active, the scout remains in the ordinary falling
lifecycle: its fall start/end/height and normal landing notifications are
preserved. A fall faster than the configured terminal speed approaches that
speed by no more than the configured deceleration times the fixed timestep. At
or below that speed, gravity still applies but cannot push descent beyond the
controlled terminal speed. Controlled descent never creates positive vertical
velocity.

Releasing the request resumes ordinary gravity; requesting it again during the
same fall can redeploy it. Landing, disabling fall, becoming ineligible, or an
invalid terminal-speed/deceleration configuration clears the active controlled
descent state. This is not flight: it does not grant ascent and must not be used
to reinterpret Gas traversal or navigation Fly capability.

### Liquid

Start with [water entry and buoyancy](Gravity.md#liquid-and-buoyancy). On entry
the spatial motor keeps all three components of `Handler.Move.FrameVelocity`.
Attached carrier travel and separate airborne drift end at the water.
[Planar Water](Navigator.md#swim-in-either-planar-mode) starts from accepted
world velocity because the result reports one combined displacement. Both brake
toward the swim target even without active input. Water owns the swim presets
and drag in both dimensions. Spatial Water also limits sideways motion.

If a standalone motor enters water before preparation, call `SyncTraversalState`
with the Liquid condition. This ends a fall immediately. Repeated wet samples
leave the breath timer alone until commit. Supply the current root in each
request so the motor can check for a breach.

Retuning an enabled Water module keeps elapsed exposure, diving and permitted
swim control. A new spatial Move keeps the actor's velocity while wet. Disabling
or removing Water clears its exposure and control. In 3D, Move still carries
velocity, air braking handles horizontal motion and gravity resumes. Change
Water enablement between traversals.

### Climbing and mantling

A grab can steer the current step while the actor is still flying. After
`Simulate`, read `HasPendingClimb` for that proposal. If you abort, the previous
flight, jump hold or grip survives. After `LateSimulate`, read `IsClimbing` and
`Handler.Climb.IsMantling` to drive animation. The start and stop events run
with the committed state. If an observer throws, the step is already closed when
the exception reaches you.

For a spatial ladder, bind an `IClimbAffordanceResolver` to
`motor.Handler.Climb!.ClimbResolver`. Keep `IsRequestingClimb` true, including
at rest. The resolver decides whether the actor can reach the first rung. After
that, supply a fresh snapshot with `CanContinueClimb` each step.

- **Moving ladder.** Keep the same kind, ID and `Lifetime` while moving or
  rotating the anchor. Change the lifetime when another ladder takes its ID. A
  ledge with the same ID also breaks the grip. Send a fresh grab next step.
- **Anonymous surface.** Leave the ID null throughout. Keep the kind and
  lifetime stable, corresponding nonzero axes pointing into the same half space,
  and the anchor within `ClimbStartTolerance` plus one frame of climb travel.
  The reach check accounts for accepted hasted movement.
- **Let go or jump.** Release climb input to let go. To jump away, keep it
  pressed and request a permitted jump from an existing grip before mantling. A
  blocked detach keeps a valid grip. Lost contact while holding reports
  `OnClimbSlip` before `OnStopClimb`.

Both spatial and [side-view](Navigator.md#climb-a-side-view-ladder) climbs
accelerate from accepted forward motion. Entry, reversal and a fully blocked
step start from rest. See
[the blocked ledge walkthrough](#retry-a-blocked-ledge) for the extra evidence
needed to climb over a lip.

## Moving platforms: attachment and momentum

Platform motion has two separate jobs: carrying an attached scout and deciding
what velocity it inherits when it leaves.

### Carrying an attached scout

The motor preserves an attachment point and rotation relative to the platform.
It uses the platform's transform snapshots to return `platformDisplacement` and
`platformRotationDelta`, so following the platform does not require accelerating
toward its speed. On a rotating platform, the attachment point can move even
when the platform's center stays still.

`PlatformLocomotion.PlatformVelocity` is the sampled world-space velocity of
that attachment point: its displacement between platform snapshots divided by
`DeltaTime`. It is not necessarily the velocity of the platform's center, and it
is not an acceleration or physical impulse.

The host applies the returned platform displacement once, alongside
`locomotionDisplacement`. Do not also add `PlatformVelocity * DeltaTime` as
another platform displacement; that would count the same carry twice. Navigator
already combines the two displacement outputs during its commit.

A rider needs an enabled Platform module and a kinematic snapshot with a stable
ID. Supply the new transform in the contact at finalization. The next step uses
the change at the rider's feet. A new ID establishes a new attachment. Flight
and climbing suppress carry.

If the deck moves before your first spatial step, supply the rider's original
foot position and rotation in the request. The motor measures carry from that
attachment until you commit. For example, abort a proposed ¼-unit carry and let
the deck move another ¼ unit. The retry carries the rider ½ unit. If the deck
returned to its starting pose instead, the carry and transfer speed are zero.

### Leaving the platform

Imagine a ferry moving right by ¼ unit per step at 16 Hz. Your rider jumps.
Should they keep moving with the ferry? Choose a policy on the **grounded**
contact before takeoff. This fragment assumes the host has sampled the ferry.

```csharp
var deck = new GroundCondition
{
    SurfaceNormal = Vector3d.Up,
    Platform = new PlatformSnapshot(
        7, ferryTransform),
    MotionTransferState =
        MotionTransfer.PermaTransfer
};
```

1. On the launch step, apply the returned platform translation and rotation once
   alongside the jump. The rider moves ¼ unit right. If a ceiling keeps them on
   deck, report Solid and the accepted carry. The rider keeps the jump and
   acquires no airborne drift.
2. On a successful launch, report Gas. The contact can disappear immediately.
   With full travel, `Handler.Platform.FramePlatformVelocity.X` is now 4.
3. On the next step, supply ordinary intent. With neutral input the motor
   includes ¼ unit right in `locomotionDisplacement`. The separate
   `platformDisplacement` is zero. The ferry can stop or turn without changing
   the airborne rider's course.

| Mode            | After leaving support                                                                                     |
| --------------- | --------------------------------------------------------------------------------------------------------- |
| `None`          | No inherited speed. The last attached step still carries the rider.                                       |
| `InitTransfer`  | Move inherits the initial speed. Ordinary air steering can slow the rider.                                |
| `PermaTransfer` | Horizontal speed stays separate from Move. Air steering adds to it.                                       |
| `PermaLocked`   | An active anchor can keep carrying a rider who walks off the edge. An ongoing jump suppresses that carry. |

Both transfer modes apply on a jump or a walk off the edge. Accepted vertical
lift contributes to initial speed once. Gravity takes over from there.
[Side-view transfer](Navigator.md#jump-from-a-moving-carrier) starts only on an
accepted jump and inherits horizontal speed only.

For `PermaTransfer`, clipping the launch on one horizontal axis prevents
inheritance on that axis. A wall encountered later scales both steering and
drift by the accepted fraction. For example, steer left at 2 while drifting
right at 4. If a wall allows half of the net travel, the next step starts with
steering at −1 and drift at 2. Read `Navigator.Velocity` for the actual world
speed.

Landing, entering water, flight, climbing or another accepted jump ends the
drift. Aborting a frame preserves drift. Rejecting an extra jump still lets the
actor drift as far as the host allows. Keep the same Platform module when
retuning to retain drift. Disabling or replacing it clears drift, as does
overriding standalone motor speed with `SetVelocity`.

## Host-authored traversal state

`TrekCondition` is the bridge between host physics and deterministic locomotion.
Keep these facts current when they apply:

- exact `TraversalMedium`;
- ground contact, surface normal, friction, and level;
- ceiling level;
- water surface/contact state;
- moving-platform identity and transform;
- climb affordance state supplied through the resolver.

Use `SyncTraversalState(...)` on a standalone motor to report changes before the
next traversal. Navigator helpers such as `SetGroundContact(...)` and
`SetTrekCondition(...)` can route through the same seam when `updateMotorState`
is true.

When calling `SetGroundContact(...)`, pass the support normal separately from
the platform snapshot. Never rotate a platform snapshot to make its `Up` axis
look like a slope normal; doing so corrupts attachment and carry calculations.

### Retry a blocked ledge

A scout has grabbed a ledge. A crate can slide across the landing. Decide
whether the scout should wait, retry a short step or release the grip.

1. **Wait.** While the landing is blocked, hold the grip and offer no exit. In
   side-view omit `MantleTargetPosition`. In 3D withhold `AllowMantle`.
2. **Start.** Once clear, press up with positive climb speed from the committed
   grip. A side-view scout must be at the segment top. Supply the exact exit
   **body center** in side-view or **root position** in 3D.
3. **Retry.** Keep requesting climb. Renew the same kind, ID, lifetime,
   continuation permission and exit on every step. If a wall clips movement,
   commit the actual position. A short step along the proposed segment can keep
   the grip. Withdrawing or changing a pinned exit releases it.
4. **Finish.** Accept the exact target with walkable support. An early shelf
   cannot carry the scout while the grip holds. At the target without support,
   the scout waits for another sample.

#### Let a moving obstacle veto the next step

The resolver alone can check clearance. For an additional body check, enable
validation on the actor's Climb module. This side-view fragment assumes `probe`
implements both
[`IClimbAffordanceResolver2D`](xref:Trailblazer.Navigation.Motor.IClimbAffordanceResolver2D)
and
[`IActiveMantleValidator2D`](xref:Trailblazer.Navigation.Motor.IActiveMantleValidator2D).
Install it between frames on a standalone motor with climb permission.

```csharp
var climb = new ClimbLocomotion2D(
    (Fixed64)4, (Fixed64)64,
    validateActiveMantleWithHost: true);
climb.ClimbResolver = probe;
motor.SetLocomotionProfile(
    motor.Handler.Profile.WithClimb(climb));
```

In 3D set `climb.ValidateActiveMantleWithHost = true` and implement
[`IActiveMantleValidator`](xref:Trailblazer.Navigation.Motor.IActiveMantleValidator)
on the spatial resolver. Top-down actors have no ledge exit.

The motor checks the grip before asking the same resolver to approve the first,
intermediate and final steps. Read the last committed contact and **the proposed
exit passed to the validator**. The renewed segment or anchor can move. The
spatial `CreateActiveMantleState()` describes the previously committed grip,
which may have no exit yet.

Reuse the current probe's clearance result for this actor. Return `true` with
`MantleValidationSnapshot.Continue` to allow the attempt. If the crate returns
halfway up, set the output to `MantleValidationSnapshot.Cancel` instead. A
denial, a missing validator or a `false` return triggers `OnClimbSlip` then
`OnStopClimb` at commit. The scout must grab again.

Keep callbacks read-only. A thrown check leaves the committed grip intact with
no proposal to commit. Fix the probe and prepare again on the next fixed frame.
After loading or replacing a module, bind its resolver before the next climb
request.

See the [two-actor Gravitas examples](Gravitas.md#resolve-a-blocked-ledge).

## Events

Play a takeoff sound when the actor actually jumps. A ceiling can block the same
button press on another actor. Subscribe on each initialized motor, including
one obtained through `navigator.Motor`.

```csharp
// Inside a host with an initialized motor
int launches = 0;
void CountLaunch(Fixed64 _) => launches++;

motor.Events.OnStartJump += CountLaunch;
// Run the fixed steps you want to observe.
motor.Events.OnStartJump -= CountLaunch;
```

[NavMotorEvents2D](xref:Trailblazer.Navigation.Motor.NavMotorEvents2D) and
[NavMotorEvents](xref:Trailblazer.Navigation.Motor.NavMotorEvents) use the same
order. They pass the native grip snapshot for each dimension. Sharing a tuning
template never shares observers.

### What you can read in a callback

The actor has committed motion, contact, module state and platform attachment. A
Navigator has also published guidance progress, occupancy and the
[committed cell](Navigator.md#watch-committed-movement). Cell observers run
first. A grip release followed by a successful detach jump calls `OnStopClimb`
before `OnStartJump`. Switching directly from powered flight to swimming calls
`OnStopFlight` before `OnStartSwim`.

Subscribe and unsubscribe between operations. Read state in callbacks and queue
future input in the host. Wait until delivery returns to change the actor.
Reentering the frame, resetting the actor or replacing modules from a movement
observer is rejected.

### Which notifications fire

For a single commit, read this list in order and skip changes that didn't
happen.

1. **Release control.** `OnStopFlight`, then `OnStopSwim`. A passive swimmer can
   still be wet.
2. **Update the grip.** `OnClimbSlip`, `OnStartMantle`, then `OnStopClimb`. A
   mantle starts on its first committed attempt, even if blocked. An immediate
   exit can release the grip in the same step.
3. **End airtime.** `OnStopWaterBreach` reports a spent jump ending in liquid,
   even after an ordinary takeoff. `OnStopJump` reports a dry exit. Solid
   contact from Gas without a spent jump can instead trigger `OnLandedFall`. A
   positive completed drop adds `OnStopFall`.
4. **Take control.** `OnStartFlight`, `OnStartSwim`, then `OnStartClimb`. Hover
   counts as powered flight. Passive immersion alone cannot start swimming.
   Climbing supplies the accepted grip sample.
5. **Begin airtime.** `OnStartWaterBreach` reports a confirmed breach.
   `OnStartJump` supplies a ground-probe delay in seconds for ordinary and
   detach jumps. `OnStartFall` reports the first committed falling step.
6. **Check warnings.** `OnMaxFallHeightReached` and `OnDrowning` can repeat
   every qualifying step. Drowning supplies accumulated exposure in seconds.

Side-view and spatial actors can jump, fall, breach and climb. Top-down actors
can fly, swim and accumulate exposure. The planar jump delay uses the spatial
default of 1/20 second. It applies to subsequent probes. For the current spatial
probe, check the [pending launch](#retry-a-blocked-jump).

**Landing and drop height answer different questions.** Touching a steep slope
can leave a fall in progress. Use the `OnStopFall` argument for the completed
drop. Measure from the first accepted falling elevation, raised by any higher
accepted position, to the accepted landing. This uses the planar center or
spatial root, so changing posture can affect the distance. The reported height
saturates at `Fixed64.MaxValue`. A continuing fall warns every step strictly
beyond `MaxFallHeight`, never at equality. Both default to 30 world units.
Retuning an enabled Fall module keeps the origin of a drop in progress. Use
`profile.WithFall(new FallLocomotion2D(limit))` to select a side-view threshold
before configuring controlled descent.

### Recovery and lifetime

A throwing cell observer still lets the motor deliver its notifications. A
throwing motor subscriber stops the remaining delivery and propagates its
exception, including when the cell observer also failed. The accepted step stays
closed. Continue with the next step. Retrying cannot replay the signals or undo
movement.

Replacing a profile, losing a capability or disabling a module reports lost
flight, swim or grip control after the change commits. Aborts, explicit contact
refreshes, resets and record population are silent. Read
[current state](#read-the-last-accepted-contact) after those operations.
Subscriptions stay on the live motor across loading. Subscribe again on a new
actor or a reinitialized spatial motor.

## Serialization

Standalone `NavMotor2D` has its own
[Chronicler record](Serialization.md#standalone-planar-motor-records). Restore
it into an initialized motor, then refresh support at the loaded body pose.

Motors used through Navigator participate in the controller's Chronicler record.
Populate the initialized Navigator after restoring its world and navigation
dependencies.

See [Serialization](Serialization.md) for the complete load order.

## Common mistakes

### Forgetting finalization

An opened traversal belongs to its exact frame. Always finalize after applying
movement and refreshing contact state. Use `AbortTraversalFrame()` only to
discard a standalone motor frame.

### Treating the motor as a physics engine

The motor computes deterministic locomotion output. It does not resolve
collisions, discover surfaces, or own an engine rigid body.

### Treating Gas, jumping, and falling as synonyms

Gas is a traversal medium. Jump, fall, flight, and climb are locomotion states
that may occur while the body is in Gas.

### Assuming every optional module exists

Custom locomotion profiles can omit Jump, Water, Fly, Climb, or Slide behavior.
Check the profile and nullable handler properties before using them.

## Related guides

- [Navigator](Navigator.md)
- [Gravity](Gravity.md)
- [NavSteering](NavSteering.md)
- [NavTurning](NavTurning.md)
- [Serialization](Serialization.md)
