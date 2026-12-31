# Gravitas integration

`Trailblazer.Gravitas` connects Trailblazer's Navigators to host-owned Gravitas
kinematic bodies. Trailblazer requests movement, Gravitas resolves collisions,
and the adapter commits the accepted pose. The core packages remain independent.

Choose the [adapter package](../index.md#package-family) that matches your LSF
profile. Both `Trailblazer.Gravitas` and `Trailblazer.Gravitas.Lean` expose
`GravitasNavigator2D` and `GravitasNavigator3D` in `Trailblazer.Navigation`. The
Lean profile omits MemoryPack and uses the same physics behavior.

## Who owns what?

| Owner       | Responsibility                                                                                                                   |
| ----------- | -------------------------------------------------------------------------------------------------------------------------------- |
| Host        | One `GridWorld`, deterministic commands, transforms, bodies, colliders, actor order, terrain/map authoring, and gameplay actions |
| Trailblazer | Guidance, steering, turning, requested locomotion/gravity/platform motion, and accepted-motion navigation state                  |
| Gravitas    | Physical collision resolution and the accepted body pose                                                                         |
| Adapter     | Target-pose preparation, support sampling, and one accepted-motion commit                                                        |

Attach both contexts to the same host-owned world with `takeOwnership: false`.
Use the same fixed frame rate and advance them together. Register the grids
before colliders; publish maps and policies before submitting guided requests.
Map clearance describes navigability—it does not create a physical collider.

Choose a [layout](NavigationMaps.md#choose-a-grid-layout) for each grid
in the shared world. Attaching Gravitas reserves partition storage on
resident scan cells, including in a borrowed world. Include this in
your setup budget. Trailblazer alone needs no physics partitions.

Sharing a scan cell alone establishes neither contact nor walkable support.
Commit the pose Gravitas accepts, even when it crosses a scan boundary or
stops short of the requested voxel.

Each context owns its own Chronicler clock. Both expose long frame counts and
wide elapsed timestamps while retaining Fixed64 integration steps. The adapter
does not advance either clock, synchronize their rates, or repair a missed step.
If the host changes the rate, change both at the same fixed-step boundary.
Resetting one context does not reset the other; coordinate both resets and
controller/body reconstruction explicitly. Numeric frame counts need not match
if world preparation advanced one context earlier, but every gameplay step must
use the same duration and the barrier below.

## Configure the body and Navigator

The host implements Gravitas `IMatterAgent`, supplying its context and
`FixedTransform`. Create an active, kinematic 3D `SolidBody` with
`ContinuousCollisionMode.Continuous`, zero Gravitas `GravityScale`, and
`UseManualGrounding()`. With a motor installed, Trailblazer owns gravity and
platform motion. Do not also apply Gravitas ground snap, a second gravity
calculation, or a second platform velocity transfer.

Create `GravitasNavigator3D` with that body and the same-world Trailblazer
context. Supply a support layer mask, a probe radius greater than zero and
at most 4,096 units, a positive distance and a non-negative offset above the
foot. Keep the collider active and registered through submission and commit.
Then call `Setup(...)` with a matching
`NavigationAgentProfile` and body pose, followed by `Initialize(...)` with the
host's initial traversal condition. Configure motor behavior before movement.
The adapter validates an active kinematic body, but does not author its shape,
collision layers, CCD mode, or matching navigation clearance for you.

The verified moving actors use centered spheres and upright capsules. These are
separate from the cylindrical navigation clearance description; configure both
deliberately. Other Gravitas shapes retain their own collision/CCD limits and
are not automatically certified character-controller shapes by this adapter.

## Choose who supplies travel

Both adapters support
[all seven installations](Navigator.md#choose-controller-modules). Mix them in
the same batch. For example, let Trailblazer walk a guard while your host drives
a truck. This setup fragment assumes a registered top-down body, a matching
profile and a host brake flag (`bool braking`). Pass `default` for unused motor
settings.

```csharp
using var truck = new GravitasNavigator2D(navigation, body, mapId, actorId,
    profile, settings: default, modules: NavigatorModules.Steering);
truck.SelectHostDisplacement = travel => braking ? Vector2d.Zero : travel;
```

Start a trek and call `truck.Simulate(speed * navigation.DeltaTime)` where you
would normally prepare the guard. The callback holds the truck while braking and
otherwise requests the full step. A blocked truck still commits its resolved
pose. For a spatial vehicle, pass `modules:` to `Activate` and use the same
distance budget. In both dimensions the callback receives suggested world
displacement and returns the travel you want Gravitas to resolve.

With steering and a motor,
[choose a rate](Navigator.md#choose-speed-on-a-guided-leg) on the adapter before
the batch. A vehicle waiting to turn still submits motion and commits the pose
Gravitas accepts.

The adapters sample physical support with or without a motor. For a motorless
body leaving a slope, a nearby floor below the body can remain in probe range.
Motion away from the surface breaks support. Tangential travel can stay
grounded. The steep fallback used for sliding requires an installed Slide
module.

See the mixed
[planar](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Modules.Tests.cs)
and
[spatial](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.Modules.Tests.cs)
batches.

## One fixed frame

```mermaid
flowchart TD
    Commands["Host applies ordered commands"] --> Simulate["navigation.Simulate() and physics.Simulate()"]
    Simulate --> Prepare["Prepare all actors in order"]
    Prepare --> Resolve["physics.LateSimulate() resolves all targets"]
    Resolve --> Commit["Every adapter runs LateSimulate() in the same order"]
    Commit --> Complete["navigation.LateSimulate()"]
```

Advance each context once and prepare every kinematic target before the single
physics resolution. Call `Simulate` on each adapter in stable order. For a
[held action](Navigator.md#submit-a-held-action), only a successful submission
joins the batch. Call `LateSimulate()` on each prepared actor in the same order.
During commit, each adapter reads the accepted pose, samples support, and
finalizes navigation. Read committed cells and publish presentation snapshots
after `navigation.LateSimulate()`.

Do not resolve physics separately for each agent. Do not multiply the requested
displacement by delta time again. Do not first commit the requested pose and
then overwrite it with a collision correction. The accepted position, rotation,
velocity, and committed navigation cell must describe the same movement.

For a spatial [turn request](NavTurning.md#navigator-integration), the adapter
submits the proposed rotation to the body. Commit publishes the exact rotation
Gravitas accepted. A change in quaternion sign alone leaves facing unchanged and
does not signal a collision. A clipped or rejected turn retries from that pose,
even if the body reached its requested position. A queued successor waits for
arrival. Choose the [turning mode](NavTurning.md#choose-how-to-turn) on
`Turning.Settings` before preparing the batch. Even an immediate turn waits for
the resolved pose. Use the committed forward vector for `NavTurning.IsAligned`.

A rotated parent can change a few low bits when the adapter submits a world
rotation in local space. If Gravitas accepts that exact representation, the turn
can finish and its successor can start next step. A deck that rotates the rider
away from the goal or a resolver that deflects the turn still delays the
successor. The published rotation always matches the body.

Both adapters automatically report
[collision movement](NavTurning.md#collision-driven-turning) when resolution
changes travel in the facing plane or deflects a rotation. A walker landing
during a strafe keeps its facing. A side-view rider pushed against a wall by the
platform alone has no independent horizontal travel to face. For top-down turns
the adapter checks the submitted yaw in the body's representation, so angle
wrapping and conversion rounding alone cannot trigger a response. Avoid
reporting the same impact again after commit.

A failed pose submission releases the proposal for retry. If you abandon a
submitted step, `AbortFrameMotion()` clears the adapter and controller requests.
Restore the corresponding host transform and physics state yourself.

Both adapters require exactly one collision pass for the body's dimension
between submission and commit, on the same physics step. An extra pass during a
support or water callback invalidates that sample. If a spatial commit is early,
the submission remains pending. Resolve the batch once and retry in the same
frame. A planar commit consumes its request before reading the result, even if
that read fails. Restore the host checkpoint after a failed planar commit or a
discarded physics frame.

### Keep contact lookups read-only

Suppose two riders share a ferry. Move the ferry before the shared solve.
During commit, return its stable ID from the carrier lookup. Let the motor
apply carry once. A rider with only turning installed can still report the
same deck, but the host supplies that rider's travel.

Change frame rates only between complete steps. Switching both clocks
from 32 to 16 Hz during commit would halve the reported velocity, so
the adapters reject the change even though the two rates agree.

Keep both worlds fixed while looking up water or a carrier. Reusing the
same collider object for a new ferry, moving the deck or replacing its
material can invalidate a contact even when the host returns the same ID.
The adapters check the resolved body and sampled owner without repeating
the probe. These checks cannot detect every world edit, such as inserting
a different floor nearby. Queue edits for the next step.

If a spatial lookup fails before publication, restore the resolved state
and retry `LateSimulate()` on that rider in the same frame. Leave the
other riders alone. After a failed planar `RefreshSupport()`, correct the
lookup and refresh again. A failed planar **commit** still consumes the
request. Follow the rollback rule above.

On load, restore the bodies before the controllers. Supply the new world's
identity callbacks and query scratch. Refresh side-view contact before the
deck moves again. The [side-view replay](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Continuation.Tests.cs)
changes the ferry's registration lifetime and checks the next two steps.
The [spatial replay](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.PlatformReplay.Tests.cs)
checks carry, turning and takeoff across a shared solve.

See the shared step in the
[side-view ladder](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Traversal.Tests.cs)
and
[spatial mantle](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.LadderAcceptance.Tests.cs)
tests. In the mantle example, one actor stops short and another reaches the
target over a gap. Neither finishes. Restore both bodies and controllers, clear
the obstruction and provide support before the next shared solve. Both actors
can now finish without replaying the start events.

### Jump under a low ceiling

Prepare two spatial actors together, one under a ceiling and one in the open.
Resolve once, then commit both. Only the actor that gained height from the jump
spends it. The blocked actor can retry when the ceiling clears. Even a short
rise can leave the floor while the support probe still reaches it. The adapter
checks foot separation and motion away from that surface.

When a collision clips one axis, the adapter credits queued external travel on
that axis up to the accepted movement in the same direction. A wall that clips
sideways motion leaves the vertical contribution unchanged. Queue known host
movement before preparation. A final pose alone cannot identify an unreported
push.

A cell or [motor observer](NavMotor.md#events) can throw after the actor has
accepted its physics result. Finish committing the other actors in order before
handling the exception. Do not resolve again or retry that actor. Its next step
can proceed without a reset.

### Fly clear of a nearby floor

A ceiling can clip a takeoff to 1/32 unit while a 1/4-unit probe still reaches
the floor. During a [flight step](NavMotor.md#controlled-flight), the adapter
reports `NoSupport` if the accepted foot clears the surface and the actor moves
away along its normal after subtracting external motion. A lift supplied
entirely by the host leaves the same floor in reach and does not count as
takeoff. See the
[paired takeoff and replay test](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.AirborneTraversal.Tests.cs).

### Resolve a blocked ledge

The host [clears the mantle target](NavMotor.md#retry-a-blocked-ledge) before
preparing movement. Gravitas then supplies the actual travel and support. A wall
can stop one actor short while its feet still have support. A second actor can
reach its target over a gap. Both keep their grips. Renew clearance and resolve
another frame after removing the wall or adding support. The
[two-actor example](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.LadderAcceptance.Tests.cs)
also resumes the blocked actor from a save.

In the
[side-view example](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs),
two actors start climbing together. A new obstacle overlaps one landing halfway
through the maneuver. Each resolver checks the exit envelope once against the
obstacle layer. Its validator reuses that result. The blocked actor loses the
grip while the other finishes. Both still take part in the same prepare, resolve
and commit sequence.

### Read a floor beneath water

When both queries succeed, a wet actor can still have a floor witness. Read
`navigator.Motor!.CurrentState.GroundState` in 3D or
`navigator2D.Motor!.CurrentState.Support` in 2D. The active water surface and
the floor are separate observations. Check the adapter's `SupportStatus` to
distinguish an unavailable probe from a completed miss. See
[contact history](NavMotor.md#read-the-last-accepted-contact).

### Resolve a swimmer under a ceiling

Pass a read-only `waterSurface` lookup to `GravitasNavigator3D`. Return the
water height while wet and `null` when dry. The adapter samples the accepted
root after the shared physics step. Liquid takes precedence over the floor for
locomotion. `SupportStatus` still describes the physical probe.

In this host fragment the pool covers both actors. The host considers a swimmer
clear once the root rises 1/16 unit above the waterline.

```csharp
var exitHeight = surface +
    Fixed64.FromFraction(1, 16);
Fixed64? Pool(Vector3d root) =>
    root.Y < exitHeight ? surface : null;

var swimmer = new GravitasNavigator3D(
    context, body, layers,
    radius, offset, distance,
    waterSurface: Pool);
```

Both swimmers request a rise of 3/32 unit. A ceiling limits one to 1/32, so only
the other spends a jump. The blocked swimmer can retry when the ceiling clears.
If the lookup throws, correct the lookup and retry that commit in the same frame
without resolving physics again. Supply the lookup again when creating a restore
shell. See the
[shared pool and replay tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.Water.Tests.cs).

## Native planar bodies

Attach a `GravitasNavigator2D` to an active kinematic `SolidBody2D` in a
`PhysicsRuntimeMode.TwoD` context. Give the physics transform no parent and unit
X/Z scale. Publish a planar map matching the profile's mode and bind a centered
`LSCircleCollider2D` for top-down or a centered upright `LSCapsuleCollider2D`
for side-view. The capsule's full height is its axis length plus twice its
radius. Configure continuous collision detection for kinematic motion that must
clip at blockers.

Planar `Vector2d.X` and `Vector2d.Y` map to world X and Z. Positive planar
rotation turns from Right toward Forward. The adapter preserves the physics
transform's world Y, while navigation uses the map's embedding Y for occupancy.

Set [`navigator.Turning!.Settings`](NavTurning.md#turn-with-planar-motion) on
the controller. It combines motor travel and turning in one submission. Gravitas
represents the submitted angle as a quaternion. Reading it back can change the
low bits. The adapter checks the exact represented angle on a final step,
including when two angles encode the same orientation. On a tiny intermediate
step (at most 0.0001°), the adapter measures conversion error and corrects the
input once. This keeps a slow approach from repeatedly asking for the same
representable angle. It never adds an extra physics step. The committed pose
still uses `Body.Rotation`. A deflection retries from that angle.

For a separate [planar turret](NavTurning.md#aim-a-top-down-turret), commit its
own resolved angle. Let `GravitasNavigator2D` commit the chassis once. An
upright side-view body keeps zero rotation even when a sprite flips.

### Move a top-down circle

Use the shared frame order above. The following excerpt assumes both contexts
and the top-down navigator are initialized and share a fixed frame rate.

```csharp
navigation.Simulate();
physics.Simulate();
navigator.Simulate(Vector2d.Right);
physics.LateSimulate();
navigator.LateSimulate();
navigation.LateSimulate();
```

For multiple actors, prepare and commit each batch in the host's stable order.
The planar adapter checks for one collision-distribution pass on the prepared
physics frame. Commit after `physics.LateSimulate()` returns successfully. At 16
Hz with a move speed of 128 world units per second, the rightward command
requests an eight-unit step. In the wall fixture, Gravitas accepts three units
before contact. The navigator publishes that pose and a velocity of 48 units per
second. Call `Simulate()` without input to follow a published guide.
[Wall and corner tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.AcceptedMotion.Tests.cs)
and
[portal and group tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Guidance.Tests.cs)
exercise these host loops.

### Follow side-view support and actions

To configure native locomotion at setup, pass a `LocomotionProfile2D` as the
first argument to `GravitasNavigator2D`, followed by the context, body, map ID,
actor ID, and body profile. Both constructors use the same frame order and
support setup. See
[planar locomotion configuration](Navigator.md#configure-planar-locomotion).

To replace locomotion at runtime, call `navigator.SetLocomotionProfile(...)`
after the all-prepare, one-resolve, all-commit sequence and the navigation
context's late step. The next batch uses the new tuning. The registered body,
its collider, and current support carry forward.

For [swimming](Navigator.md#swim-in-either-planar-mode), pass a deterministic
`waterContact` lookup to either `GravitasNavigator2D` constructor. The adapter
calls it once with the accepted pose on commit or `RefreshSupport()`. Sample
your pool after collision resolution. A wall can stop a body before the water or
a ceiling can keep a swimmer submerged. Return `Dry` outside the pool, `null` if
the lookup is unavailable, or the matching top-down or side-view contact. Keep
the callback read-only. The
[pool tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs)
resolve two swimmers in one physics step.

For [planar flight](Navigator.md#fly-in-either-planar-mode), the host supplies
the grant in `TrekRequest2D.WithFlight` for manual input or
`WithFlightPermission` for
[guided flight](Navigator.md#guide-a-swimmer-or-flyer). Keep the same shared
resolve. The motor uses the accepted pose to remove blocked velocity. A
side-view capsule can hit a ceiling and hover on the next step without carrying
upward speed through the obstacle. See the
[shared-world flight tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs).

Side-view needs a positive `supportProbeDistance`. The probe starts at the
accepted lower cap center and sweeps toward negative planar Y. Gravitas applies
its physical collision filters and the supplied layer mask, which defaults to
all layers. The result carries the actual surface point, normal, and material
friction. Side-view bodies remain upright during movement. Call
`RefreshSupport()` between frames after construction, restore, or successful
posture replacement. For example, a capsule of radius 1/2 and axis length 1
standing on a floor at planar height 1/2 has center height 3/2. With a
horizontal input at 16 Hz and speed 16 units per second, the accepted pose
advances one unit along the floor, and the new support witness lies below the
new center. An optional carrier lookup supplies a positive host-stable ID and
registration lifetime. Publish carrier poses before rider preparation so
Trailblazer can apply the difference from the previously committed support pose
exactly once. For
[side-view jump transfer](Navigator.md#jump-from-a-moving-carrier), set
`WithPlatform()` on the rider's profile. The motor adds inherited travel to
later targets. Let Gravitas resolve those targets without another impulse.

With [side-view Slide](Navigator.md#slide-down-a-steep-ramp) enabled, a walkable
floor wins even when a steep ramp is closer. One probe prefers normals at or
above `MinimumSupportNormalDot`. If none qualify, it returns the nearest
upward-facing surface. Walls and overhangs never qualify. With Slide disabled,
only walkable surfaces count. Choose a short probe distance if sliding should
begin close to contact. The default material's dynamic friction of 1 halves the
requested speed. See the
[ramp tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Slide.Tests.cs)
for both directions and a clipped landing.

Between frames, `TryReplaceNavigationProfile(...)` checks navigation clearance
and native collider fit in the same transaction. Side-view replacement preserves
the nominal foot. For a ladder, read the exact instruction, use `Simulate` to
submit bounded climbing poses through the same physics step, then call
`CompletePendingTransition` after the accepted pose meets its destination. The
host owns the climb commands.

For [manual side-view climbing](Navigator.md#climb-a-side-view-ladder), bind a
probe to `navigator.Motor!.Handler.Climb!.ClimbResolver` and pass climb input to
`Simulate`. Use the usual shared resolve and commit. An admitted grab retires
any pending action. Leave obstacle clipping and final support to Gravitas, even
when the host has cleared the ledge exit.
[Support and posture tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs)
and
[ladder tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Traversal.Tests.cs)
show these sequences.

If physics throws, recover the body and navigation from a coordinated
checkpoint. Restore the body before populating the navigator. A successful
population retires pending navigation motion. After a navigation reset, the host
still owns clearing any staged body transform and restoring the published maps
and policies.
[Reset and restore tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Lifecycle.Tests.cs)
cover the fixed-frame boundary.

## Contacts and moving platforms

Imagine a ramp beside a floor, with a trigger just above them. After resolution
the 3D adapter probes downward from the accepted foot plus the configured
offset. The trigger cannot support a walker. Both the physical collision
rules and the support mask must allow the floor. Use a separate generic
sweep for sensing objects the actor ignores.

The sphere probe considers upward-facing surfaces on bodyless, static and
kinematic colliders. Walkable ground wins over a nearer steep ramp, even
inside one compound or mesh. The cutoff is
`MoveLocomotion.GetMaximumWalkableAngle(move.SlopeLimit)`, one epsilon
below the live limit with flat ground always allowed. Motorless walkers
use the default Move limit. Within a tier, nearest wins, then live
registration order, part order and triangle order.

If only the steep ramp remains, the same probe reports `Found`. Contact
alone grants no movement. A side-view walker needs Slide enabled to accept
steep ground below its profile threshold. Both adapters read friction from
the selected surface and track the registered owner for carrier motion.
The probe never snaps the actor to the ground. Leaving a surface clears
current contact. Read the previous motor state for the launch surface.

Support preserves the actual world-space normal independently from the carrier
transform. An optional `carrierIdResolver` returns a stable positive host ID for
a moving platform; zero means inert support, and negative values reject. Do not
use context-local collider IDs as persistent platform identity. Publish platform
motion through the same fixed frame order and let Trailblazer apply carry once.

To keep horizontal speed after leaving the deck, set the following policy before
the first support sample on a `GravitasNavigator3D` with a carrier ID resolver.

```csharp
navigator.PlatformTransfer =
    MotionTransfer.PermaTransfer;
```

The default is `MotionTransfer.None`. The adapter samples the platform at
commit. Its changed pose drives the next prepared target, including a jump. Let
Gravitas resolve that whole target once. A ceiling can clip horizontal travel as
well as ascent. If the rider stays on deck, no jump is spent. Once airborne, the
[motor](NavMotor.md#leaving-the-platform) supplies the drift. Do not queue a
second carrier delta. Restore the host policy on a new adapter before sampling
fresh support.

Requested/accepted pose divergence is the adapter's obstruction signal. Generic
collider callbacks are not treated as obstructions because they cannot
distinguish a supporting floor from a blocking wall.

### Heightmaps and physical support

`GravitasNavigator3D` commits the pose accepted by Gravitas and samples ground
contact from Gravitas colliders. Its inherited
`ConfigureHeightmapGrounding(...)` only stores settings. Put support colliders
on layers included in the adapter's support mask. Heightmap-driven actors can
use registered heightmaps in the same Trailblazer context.
[Navigator heightmap grounding](HeightMaps.md#navigator-grounding).

The [shared-ground example](HeightMaps.md#alongside-mesh-physics) shows both
actors in one fixed frame and compares bilinear samples with a mesh built from
the same heights.

### Opt into bounded support sampling

Both adapters use synchronous support sampling by default. Spatial probes
use the native 3D index in `ThreeD`, `Both` and `Mixed`. A bounded probe
in a combined world reports `UnsupportedRuntimeMode`. To bound the work of
each support probe in a pure 2D or pure 3D world, call
`ConfigureSupportQueryBudget(budget, scratch)` between motion operations. The
host supplies a `Gravitas.Queries.PhysicsQueryBudget` and a
`Gravitas.Queries.PhysicsQueryScratch`. Reuse the scratch across sequential
commits on the simulation thread. `ClearSupportQueryBudget()` restores
synchronous sampling and releases the adapter's scratch reference.

Support sampling runs after Gravitas resolves motion. Explicit planar
`RefreshSupport()` uses the same policy. Top-down actors issue no support probe.
Side-view Slide uses the same discovery, candidate and geometry work as a
walkable-only probe of the same scene. An incomplete query returns `Unavailable`
and clears old slope evidence, even if it already found a steep surface. A
bounded query can report `WorldNotReady` after topology changes. Advance the
normal host physics step to reconcile the query view.
`LastSupportQueryExecutionStatus` and `LastSupportQueryWork` describe bounded
attempts and are null before an attempt and after a policy change, reset, or
successful load. The host supplies the policy and scratch on a new navigator
before resuming a bounded replay.

Read `SupportStatus` after either kind of probe. A usable contact reports
`Found`, a completed miss or departure reports `NoSupport`, and incomplete
work or an unrepresentable point reports `Unavailable`. Top-down reports
`NotApplicable`. A miss or unavailable sample clears old contact and
carrier evidence. The resolved body pose can still commit and a later
frame can reacquire support. The adapter issues no
automatic retry or synchronous fallback. The allowance limits counted work for
the entire support sample. The rest of the shared physics and navigation step
has its own costs.

Each attempt starts from zero work. Repeating an insufficient allowance in the
same scene can keep support unavailable on every frame. Physical collision
resolution can still hold the actor against the floor while its support sample
is unavailable and ground-dependent actions cannot proceed. Track consecutive
unavailable frames per actor alongside complete-step latency when choosing
allowances. Actor count determines the number of probes, while local collider
memberships and geometry determine the work each probe needs.

## Collision and traversal limits

The contract is **stop at a blocker, accept an explicitly requested tangent, and
resolve host-authored step/action movement**. It is not an automatic wall-slide
or general-purpose step-up solver. CCD limits and unsupported shape pairs remain
Gravitas limits; conservative clipping does not mean a route is unreachable or a
gameplay action succeeded.

When a group reaches a wall, prepare all bodies, resolve once and commit
everyone, including anyone held at the wall. A walker can still have a
valid guide after a blocked step. To move along the wall, request that
direction explicitly. If the host deflects an actor around the corner,
steering checks the next step from the new pose. See the guided wall and
corner tests for [top-down](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Guidance.Tests.cs)
and [spatial](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.Modules.Tests.cs)
controllers.

Ladders, jumps, and other semantic actions remain host owned. Approach the exact
surfaced action, perform bounded physical movement, and complete its exact
instruction only after the accepted pose satisfies the action. For a guided 3D
ladder, finish the shared prepare, resolve and commit sequence before calling
`CompletePendingTransition`. A wall can clip the step, or the foot can reach a
Solid exit without walkable support. Both return `InvalidEnd`. Keep the same
instruction and [retry the landing](Transitions.md#guide-completion).

## Change posture and restore state

For 3D posture changes, call `TryReplaceNavigationProfile(...)` at a safe frame
boundary. The adapter supports coordinated replacement only for unit-world-scale
`LSCapsuleCollider` bodies with positive radius and height at least twice the
radius. It preserves the foot anchor, checks navigation and physical fit, and
publishes the capsule plus profile before physical separation callbacks observe
them. A rejected growth leaves both live shapes unchanged. Do not resize the
collider independently and then try to repair navigation.

Both adapters also accept a per-call physics budget and scratch for profile
replacement. Given a configured adapter `navigator` and a matching
`replacementProfile`, the following partial snippet requests bounded clearance.

```csharp
using Gravitas.Queries;
using Trailblazer.Navigation;

var budget = new PhysicsQueryBudget(8192, 8192, 8192);
var scratch = new PhysicsQueryScratch(0, 0);
NavigationProfileReplacementStatus outcome = navigator.TryReplaceNavigationProfile(
    replacementProfile, budget, scratch,
    out PhysicsQueryExecutionStatus? clearanceStatus, out PhysicsQueryWork work);
```

The same navigation preflight runs before physical clearance. A completed
blocked query returns `PhysicalFitRejected`. An incomplete query returns
`PhysicalFitUnavailable` and leaves physical and navigation state intact.
`clearanceStatus` is null and work is zero when the operation ends before the
native query, including an unchanged profile or a navigation rejection. The
scratch is reusable by subsequent sequential calls and is released before
notifications. Support-query configuration is independent of this per-call
clearance budget.

When a replacement ends a contact, the exit listener sees the new body and
profile together. If crouching ends a contact and the listener wants the actor
to stand again, record that intent in the host. Submit it after the crouch call
returns, between frames.

Both adapters reject a second replacement on the same Navigator during the
callback with `UnsafeLifecycle`. The bounded overload reports null clearance
status and zero work for that request. The original query has already released
its scratch, so the listener can use it for a separate physics query.

The native allowance covers detached geometry preparation and the clearance
scan, including registered blockers outside grid coverage. Navigation preflight,
the surrounding transaction, publication, and notifications have their own
allocation and execution costs. If a notification throws after acceptance, the
profile and body remain committed, and the clearance outputs still describe the
completed query. Use the normal checkpoint recovery rules after an unexpected
simulation failure.

Restore the host world/settings, maps/policies, platform transforms, and
physical body/collider first. Publish each restored bodyless platform pose to
its collider before applying the first resumed platform command. For a host
transform edit, `collider.Simulate()` publishes the geometry and partition
immediately. CCD runs before the usual bodyless partition refresh during
`LateSimulate()` and uses the committed pose.

Set up a Navigator shell with the recorded profile and module selection, then
populate it through Chronicler. Use the body and controller from the same
checkpoint and check that their accepted poses agree before stepping. Successful
population clears adapter-local prepared motion and cached support. The next
complete frame samples support and rebuilds transient guidance. Rejected
population preserves a valid prepared frame. JSON and standard-family MemoryPack
follow the same ownership boundary. See [Serialization](Serialization.md) for
the full load contract.

For teardown, reset each Navigator, deactivate its host-owned body and any
bodyless colliders, dispose both contexts, and dispose the shared world last.
`Reset()` releases Navigator registrations and guidance; it does not dispose
physics objects. Setup and initialize again before reusing the adapter.

Rendering, interpolation, debug drawing, and animation remain presentation-only.
They may observe accepted state but must never feed interpolated poses back into
the lockstep simulation.
