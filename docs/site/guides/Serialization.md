# Serialization

Trailblazer serializes explicit runtime records through Chronicler. The standard
`Trailblazer` package supports JSON and MemoryPack; `Trailblazer.Lean` omits the
MemoryPack transport. Both package families use a
populate-existing-instance-only load model.

## Load Model

The host must:

1. create or attach the correct `TrailblazerWorldContext`;
2. restore GridForge registrations, including their [layouts](NavigationMaps.md#choose-a-grid-layout)
   and configured sparse voxel addresses;
3. publish every referenced `NavigationMap` and `NavigationAreaPolicy`;
4. replay persisted overlay transactions in deterministic order;
5. restore any host-owned physical body with geometry matching the recorded
   profile and position;
6. create/setup the Navigator shell with the exact recorded profile;
7. populate the existing shell through Chronicler;
8. resume fixed-step simulation so fresh guidance can be acquired.

Trailblazer does not construct arbitrary runtime/controller graphs from save
data and does not serialize context bindings.

## Standalone PathQuery

`PathQueryRecord` is the public standalone record for one complete immutable
query. This C# fragment assumes a validated query and uses JSON:

```csharp
using Chronicler.Serialization;
using Trailblazer.Pathing;

var record = new PathQueryRecord(query);
string json = JsonRecordSerializer.Serialize(record);
```

Chronicler v1.0.0 places transports and payload editing in
`Chronicler.Serialization`; recording contracts and helpers remain in
`Chronicler`. Use `MemoryPackRecordSerializer` for binary payloads in the
standard package. See the
[Chronicler migration guide](https://github.com/mrdav30/Chronicler/blob/v2.0.0/docs/MIGRATION.md#migrating-to-v100)
for namespace changes and typed payload-editor replacements.

It round-trips:

- exact start and end endpoints;
- optional inclusive arrival radius, where a missing or zero value requests
  exact arrival;
- exact agent profile/body shape;
- area-policy key/revision;
- exact start medium and target-media mask;
- A* or Flow algorithm and Flow options;
- every work-budget counter;
- transition permission.

A standalone query retains its exact recorded start position and start medium.
The record has a required schema and required query; a missing, malformed, or
unsupported record rejects rather than producing a default query.

## Match the controller installation

Construct or initialize the restore shell with the same
[`NavigatorModules`](Navigator.md#choose-controller-modules) as the saved actor.
An omitted `Modules` field means `All`. A different selection fails before the
controller replaces live state. Only installed peers contribute records. A
paused turn keeps its queue. A controller without turning saves no turn or
`FaceMovement` policy. Restore into the existing host and retain its propulsion
callback locally.

Finish or abort all prepared frames before saving, even for a vehicle with only
steering. A rejected save leaves the submission available to commit. When
composing standalone peers, capture each once alongside the host pose at that
same frame boundary.

Bind [`SelectGuidedSpeed`](Navigator.md#choose-speed-on-a-guided-leg) on the
restore shell if the host controls speed. Population keeps the shell's callback.
A guided trek saves its named or numeric order in either dimension. A temporary
hold, a selector result and a planar frame override expire at the frame
boundary. Restore target tracking and sprint policy in the host. Both motors
save the actor's `SpeedMultiplier`. Spatial modules restore their own presets.
Planar modules check them against the supplied profile. Water owns drag in both
cases.

A spatial partial load can omit a module payload while keeping that module
installed. A controller without steering writes no `PathSession`. The planar
record requires every installed motor and turn. Without a motor, it stores the
accepted center, rotation, velocity and logical facing on the controller. Sample
support and water again before relying on them.

## Navigator Path Session

Navigator stores a different durable session shape. It preserves destination,
arrival radius, map filters, endpoint policies, target media, area policy,
algorithm, budget, Flow options, and transition permission. On load it rebuilds:

- start position from the restored Navigator foot position;
- start medium from the restored `TrekCondition.Medium`;
- agent profile from the already configured shell.

This distinction is intentional. A resumed moving controller must start from its
restored physical state, while a standalone `PathQueryRecord` is an exact value
round trip.

Spatial Navigator requires schema 14. Loading recomputes `Speed` from
the saved `Velocity`, so a stale startup speed cannot affect the next
steering sample. Acceleration and the stuck threshold retain their saved
values. An omitted pose rotation means identity. A
stored zero pose rotation is invalid. The required frame request uses
`RequestSchema` 1, including its `RequestedSpeed`. A spatial motor record uses
`MotorSchema` 1. The nested path-session and standalone `PathQueryRecord`
schemas are version 2. These versions store the arrival radius with the query.
Population rejects outer version 13 and earlier, and version 1 path-session and
standalone query records. Navigator records include the explicit world-space
ground `SurfaceNormal`, controlled-descent state, periodic direct-LOS interval
and nullable phase, durable acquisition policy, and active/buffered turn
continuation.

Platform locomotion records the exact height-adjusted world attachment point
when it was sampled against the current carrier pose. A recorded point must
match the active carrier and the local attachment. A current record that omits
this optional point uses the local attachment until the next accepted sample
establishes the exact point.

Spatial motor records require the Platform child and its horizontal
`FramePlatformVelocity`. After a [transfer](NavMotor.md#leaving-the-platform),
this value resumes airborne drift without a live platform. Keep it separate from
Move when inspecting a save. The previous surface may remain in the Navigator's
contact history.

Spatial Move restores all three
[speed presets](NavMotor.md#configure-move-speeds) from the record. Standalone
and nested Move records require `SpeedSchema` 2 and all three values, including
zeros. A missing, negative or out-of-order preset rejects the load before the
module changes.

Spatial Move stores accepted velocity in `FrameVelocity` when enabled and
`DisabledMoveVelocity` when disabled. Gravity can continue changing velocity
while voluntary movement is disabled. A current disabled record without
`DisabledMoveVelocity` resumes from zero.

For a [spatial swimmer](Navigator.md#breach-the-surface-in-3d), save the
accepted root alongside the motor. The motor retains its Liquid condition,
surface height, working velocity and Water exposure. A blocked breach resumes
without the rejected impulse. Supply the restored root on the next request.
Rebind any
[Gravitas water lookup](Gravitas.md#resolve-a-swimmer-under-a-ceiling) when
constructing the adapter.

Save after finalization. A spatial jump proposal is local to one open traversal
and is never restored. An accepted launch resumes with its spent allowance and
hold timing. A blocked launch leaves the allowance available.

The spatial handler records `JumpCount` even when Jump is absent. A profile can
lower the maximum below the spent count. The actor must regain support before it
can use that smaller allowance again.

An installed `JumpLocomotion` requires schema 2. It saves the launch axis, wide
`JumpStartTime`, captured `JumpHoldDuration` and cooldown. Save and restore the
whole motor or Navigator so the count travels with these values. Restore the
original simulation clock first. A missing Jump child, an invalid duration, an
active jump with no launches spent or a hold that starts after the restore clock
rejects the load before replacing live modules. Send `IsHoldingJump` to continue
a held jump after restore. A new press can spend a second launch.

A spatial `Navigator` records `FaceMovement` and its `Turning` child. A
standalone [NavTurning](NavTurning.md) uses the same schema. Version 2 stores
the [turning mode and rate](NavTurning.md#choose-how-to-turn), separate active
and pending interpolation overrides, targets, pause state and the collision
signal. A reported displacement stays with that signal across pauses and vetoes.
The owning Navigator also records the last accepted external contribution for
post-commit reports. A missing child preserves the existing module. Unversioned
and version 1 turn records are rejected before changing the live controller.

Save between steps. Turn proposals never enter the record. Commit or abort a
standalone proposal before loading. Restore a Navigator-owned turn through the
Navigator. A successful load discards any prepared frame. A rejected load leaves
the live proposal available for its original frame.

Loading preserves active and buffered turns instead of resetting turning to
idle. The host must resume from the recorded authoritative rotation with the
same deterministic timestep. The turning controller's context, body-radius
threshold, and `CanTurnOnCollision` predicate remain shell-owned; the callback
is not serialized. Restoring a collision signal does not bypass that predicate.

Finish or abort traversal before saving or loading a spatial `NavMotor` or its
`LocomotionHandler` directly. Recording either while motion is pending throws
`InvalidOperationException` before changing live state. A full `Navigator`
restore validates the snapshot before discarding the pending request.

Load the whole owner. For example, copying just an installed Jump module could
give a second actor a held jump without spending its allowance. Direct
population of an installed slot throws. Each installed module must have a child
record, even when it uses default tuning. A partial spatial Navigator record can
omit the motor. If present, the motor must be initialized and include its
handler. Both contact samples must use defined media. `Unknown` is valid for an
unsampled motor contact.

For a Gravitas-backed Navigator, restore the authoritative body before the
Navigator. Successful population discards adapter-local prepared motion and its
cached contact; the next complete prepare/resolve/commit frame samples support
again. Rejected population preserves the prepared frame so it can still commit.
This is not a world rollback: hosts reconstruct world time, maps, policies,
platform transforms, and matching body/profile shells before resuming.

A spatial hover saves `FlyLocomotion.IsFlying` even at zero speed. Move carries
the accepted velocity. Save between frames and supply flight input again after
restore. The [proposed mode](NavMotor.md#controlled-flight) belongs only to the
open traversal.

A spatial [grip](NavMotor.md#climbing-and-mantling) saves its kind, optional ID,
lifetime, geometry and permissions. A mantle keeps its cleared root target.
After restoring the motor or Navigator, bind the new Climb module's resolver
before asking to hold again. Restore the host's grip generations too. The first
resumed step must confirm the same grip and any active exit. A missing lifetime
or an incomplete mantle rejects the load. Spatial Climb records require explicit
`IsMantling` and `ValidateActiveMantleWithHost` flags, even when false. The
resolver and its clearance result never enter a save.

Controlled descent restores only when its loaded fall and motor state can admit
it. Loading clears the active flag when the agent is not falling in Gas, when
flight, climb, or swim is active, or when controlled descent is disabled or has
non-positive terminal-speed/deceleration tuning. This normalization does not
erase the highest accepted elevation of an active fall. Read the completed drop
from `motor.Events.OnStopFall` when the actor lands.

Navigator does not serialize or restore:

- an A* or Flow payload lease;
- a guide cursor/sample source;
- a pending transition instruction;
- private completion stamps;
- dependency snapshots or cache slots;
- current-foot connector proofs, raw epochs, or proof-byte reservations;
- the context logical clock, clock lifetime, or a phased due marker;
- `LastCommittedCell` or committed-cell notifications.

Every restored spatial trek needs fresh route evidence, even in Immediate mode
without a phase. The next eligible heading checks the accepted foot against the
restored world. Loading spends no acquisition work and never advances the
context clock. A world reset also invalidates direct visibility.

## Transactional Load

Navigator loading stages and validates the top-level schema, exact profile,
position/frame condition, path session, steering, turning, motor, and locomotion
records before changing the existing live shell.

A successful runtime profile replacement becomes the Navigator's current
serialized profile. Population still requires a shell configured with that exact
profile; load does not call the runtime physical-replacement hook or resize a
host collider. Physical adapters such as `GravitasNavigator3D` must therefore
restore the matching body shape and accepted root before population. This keeps
the host body and navigation envelope consistent before the next fixed frame.

Malformed early or late nested data must preserve the previous shell, active
query, guide lease, pending instruction, acquisition ticket and mode, LOS
configuration, timing state, and active or buffered turn continuation. This
applies to JSON in both package families and to MemoryPack in the standard
package. Validation or admission failure leaves the session, tuning, guidance,
GridForge registration and committed cell intact.

Steering range factors use the same non-negative domain at runtime and on load.
Negative `GroupFactor` or `AvoidFactor` records reject with
`InvalidOperationException`; neither factor is applied before both validate.
Their wire names and canonical defaults (10 and 3) are unchanged, and zero is
valid. The full transactional guarantee above applies to Navigator population.

Restore grids first. A saved [actor ID](NavSteering.md#reserve-one-actor-id)
must be available in the destination context. To replay two versions of the same
actor side by side, use independent worlds. For a handoff in one world, retire
the old owner first. Planar shells must match the saved ID. A spatial controller
reserves the incoming ID before retiring its old one. A conflict preserves the
current route and reservation. Both controllers check destination capacity
before discarding the live frame. A full or blocked voxel without a ticket for
this actor rejects the load. Free a slot and retry. Spatial restores also reject
ambiguous physical geometry. A known sparse hole or a point outside the world
needs no ticket.

Restoring the same identity transfers only the controller's ticket. Other host
registrations survive. A spatial load that changes `GlobalId` retires all
registrations under the old identity, just like `Reset()`. If a removal callback
registers the actor again, teardown stops with the old ID still available.
Already removed tickets stay removed. Queue changes from callbacks until the
next command boundary. See
[occupancy and teardown](Navigator.md#heightmaps-and-occupancy). Successful
population rebuilds `LastCommittedCell` without replaying a cell notification.

Missing or retired schema shapes reject explicitly. Chronicler's missing-field
defaults are not used as a compatibility path for old navigation request/action
formats.

## Current Navigator Coverage

The recorded Navigator branch includes:

- transform, velocity, speed, acceleration, and stable identity;
- exact `NavigationAgentProfile`;
- current frame condition/request;
- durable path-session intent;
- steering settings/session state;
- automatic facing, turning settings, active and buffered targets with
  independent interpolation overrides, and the collision signal;
- motor and built-in locomotion state;
- heightmap-grounding settings;
- occupancy group identity.

### Restore the environment before actors

Save `context.Forces` as a separate Chronicler record alongside the clock, after
`LateSimulate()`. Populate both before loading actors. A limit queued just
before saving still takes effect at the next `Simulate()`. Restore each world
independently.

Each motor saves [its override choices](Gravity.md#override-one-motor). The
spatial record requires `Handler.Forces` and the planar record requires
`Forces`. If a scout inherits a limit of 3 and a diver pins 3, lowering the
world limit after restore affects only the scout. An explicitly uncapped actor
stays uncapped. Missing choices, negative magnitudes and contradictory uncapped
values fail validation before installation.

## Standalone planar turns

Save a standalone [NavTurning2D](NavTurning.md#aim-a-top-down-turret) between
steps alongside the host's accepted angle or horizontal facing. Restore into a
turn module of the same mode with the intended world clock. The version 2 planar
turn record stores the planar mode, turning mode, rate, enabled state, active
and buffered targets, their separate speed overrides and any deferred
[collision displacement](NavTurning.md#collision-driven-turning). Side-view
stores only horizontal movement. The Navigator keeps the last accepted travel so
a call to `NotifyCollision()` just after loading can report that step. If the
collision was already reported, let the saved turn retry it. The host supplies
the radius, clock and `CanTurnOnCollision` predicate again. Proposals stay
local. A rejected load leaves the live requests intact. Spatial and planar turn
records are distinct. Recreate version 1 snapshots. Side-view accepts only
immediate turning with a zero stored rate.

## Standalone planar motor records

Capture a direct `NavMotor2D` through Chronicler between fixed frames. Its
`Trailblazer.NavMotor2D` schema 18 record preserves the accepted pose and
velocity, logical facing, and motor continuation. Prepare the restore shell with
matching mode, capabilities, support threshold, and installed profile. The motor
checks controlled descent, all three Move presets, optional air speed cap, Jump
tuning, Platform transfer policy, and optional Slide, Fly, Water and Climb
tuning before applying any state. It rejects motor schemas 1 through 17.

If you also run a [standalone turn](#standalone-planar-turns), save it
separately at the same frame boundary. Restore both records with the matching
clock and host pose before resuming. The motor has no turn queue. Keep your
travel-facing policy with the host.

For side-view, match the Fall module's `MaxFallHeight` on the restore shell.
`TrackingFall` distinguishes a drop in progress from rest, even when a collision
blocked the last step. A tracked drop requires `FallStart`, the accepted
elevation used to measure the drop. A save halfway down a shaft resumes the same
warnings and landing height without a second fall start. In both dimensions,
[movement callbacks](NavMotor.md#events) belong to the live motor. Population
keeps its subscriptions and delivers no events.

`InstalledKinds` must match the shell, including the presence or absence of
[side-view Slide](Navigator.md#slide-down-a-steep-ramp). Its `Slide` child
records `SlidingSpeed`, `SpeedControl`, and enablement. After loading,
`IsSliding` stays false until the host supplies a fresh steep witness. The motor
retains accepted vertical speed if the rider resumes beyond the edge.

The optional [Climb](Navigator.md#climb-a-side-view-ladder) child preserves
tuning, enablement, the grip's kind, ID and lifetime, and any pinned exit
center. Match `ValidateActiveMantleWithHost` on the installed module. The motor
requires `Center` and `Velocity` even at rest. Bind the actor's resolver on the
restore shell. The first resumed climb step must confirm the same feature and
any active mantle target. A save grants no clearance. Horizontal detach jumps
resume their accepted drift without a hold.

The optional [Water](Navigator.md#swim-in-either-planar-mode) child retains
tuning, enablement, liquid, swim and dive flags, clipped velocity and elapsed
exposure. Water contact is a host sample and is never serialized. Call
`RefreshSupport` at the restored pose before the next swim step. Until then the
saved state cannot admit swimming or a breach. A missing sample suspends the
timer. Report a dry exit explicitly to clear it.

Both modes can include a [Fly](Navigator.md#fly-in-either-planar-mode) child. It
records tuning, enablement, `IsFlying` and the flight velocity retained after
clipping. An active hover has zero velocity. The motor rejects active flight
with conflicting ordinary movement, jump impulse, descent control or carrier
state. Restore the same Fly capability. Permission and direction belong to the
next input. Supply both again to continue flying.

The side-view `Platform` child records `TransferOnJump`, enablement, and
`FramePlatformVelocity`. Restore the same
[carrier policy](Navigator.md#jump-from-a-moving-carrier). Nonzero inherited
speed requires enabled transfer, one spent jump, and no attached carrier.
Airborne replay resumes that speed without a live platform. Grounded replay
still needs a fresh carrier sample.

The side-view `Fall` child stores controlled descent tuning, enablement, and the
last committed braking flag. The required motor `VerticalVelocity` preserves
downward speed independently of body travel. A new speed limit can be lower than
the captured speed until the next ordinary step. Resume held descent by sending
the input again.

Each installed module's child record restores enablement and continuation into
the existing instance. The motor retains the spent launch count even when Jump
is removed. Populate installed modules through the motor so validation covers
the entire accepted motion. A standalone module can be populated only while
detached and with matching tuning.

For [tuned jumps](Navigator.md#tune-side-view-jumps), restore the simulation
clock to the captured instant before loading. The motor records the launch axis,
horizontal impulse speed, elapsed cooldown, and active hold window with its wide
`JumpStartTime`. A start time later than the restore clock is invalid. Resume a
held button with `WithJumpHeld()` on the next frame. Sending another jump edge
can spend an extra launch.

Gradual movement resumes from the recorded `MoveVelocity`. Reconstructing it
from body velocity would include gravity and carrier motion and lose increments
smaller than one position step. A profile swap can leave the recorded speed
above a new limit until the next prepare.

Populate the existing motor and restore the host body at the recorded accepted
pose. Call `RefreshSupport` with a fresh physical sample before the first step
to reestablish side-view grounding and carrier contact. The host owns context
and collision bindings, and prepared requests are transient. This record works
without publishing a navigation map.

The
[planar motor serialization tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DSerialization.Tests.cs)
show how to populate a motor in both planar modes and refresh side-view support.

## Standalone steering records

Save [standalone steering](NavSteering.md#replace-a-route) between steps. For a
Navigator, record the controller once. Loading its steering child separately
would leave the rest of the actor on a different journey.

1. Restore the world, maps, policies and overlays before the actor.
2. Populate the matching session. A failed read leaves the live route intact.
3. Supply fresh physical evidence and continue the usual fixed frames. An active
   route reacquires under the saved policy. Scheduled actors can wait again.
   Keep resolving external movement during that wait.

**Planar** — `Trailblazer.NavSteering2D` schema 2 saves the accepted pose,
medium, layer binding, body profile, acquisition and visibility settings,
local steering tuning and an optional schema 5 trek. Restore the host's own
accepted velocity for the next `Simulate(distance, velocity)` call.
For a new session, the original map must be published at
construction. Match its binding, actor ID and profile. Restore the accepted
sector and any referenced route addresses too. A session that already exists can
continue across a retired sector once its route uses the new one. Use
`RefreshSupport` to supply fresh support or water contact. A grounded actor
between anchors can prove a connector from that support.

**Spatial** — `NavSteering` standalone schema 3 saves steering settings and
progress, with the actor ID and `PathQueryRecord` for an active trek. Restore
the host's own vessel, including its accepted pose, profile and medium. Use the
same actor when sampling the next heading. A fresh `new NavSteering(context)`
can receive the checkpoint.

Standalone and installed steering save the same group intent. Top-down
steering keeps a chosen formation cell. Spatial steering keeps its frozen
offset and whether the active direct leg aimed at that offset or the
shared goal. This matters if one walker moves while the other waits, or
one arrives before the save. Both modes check the route again. A saved
preference never grants clearance or reserves a place.

If a walker straddles an open cell face, restore the accepted pose
without snapping it to a cell center. The next [direct check](NavSteering.md#direct-travel)
can prove the leg from that pose. A blocked offset or one that would put
the walker outside the fixed-point range sends it to the shared goal.

### Resume a walk between anchors

Save after committing the step. For example, a walker partway from 6 to 7
can continue toward 7 after loading. Both controllers and standalone
steering remember whether the walker passed the source. They check the
first segment of the new guide before skipping that source. A new order
at the same position can still require a return to 6.

This works for planar A* and Flow and level spatial A*. Spatial Flow
samples from the current foot. For standalone spatial steering, restore
the host's exact foot before the first sample. A pending retry with a
known origin still checks for movement since that origin, even across a
second save. See [steering after an interruption](NavSteering.md#read-the-result-of-a-step).

A graph guide is transient. A walker that kept following its guide at
a doorway before the save may choose a direct leg on load because it
now needs a new route. Scheduled work may take time to reacquire.

For lockstep replay, start peers with equivalent world and scheduler
history. Loading an actor leaves the receiving world's cache in place.
A familiar order can hit that cache while a fresh world must build a
guide. This can change the frame when movement resumes. For a cold
restart, create fresh contexts on every peer, replay the same map and
policy publications, then load and resume actors in the same order.

To resume with the full group,
[prewarm each member](NavSteering.md#keep-the-group-current) before the
first sample. Otherwise membership rebuilds as actors resume.
Tickets, leases, cursors, connector proofs and pending actions are transient.
Save any host-side action effects separately and only complete a newly delivered
instruction.

## Formation orders

Save the worker ID, command sequence, order phase, assigned station or
queue position with the host order at a completed frame. Keep the exact
station definition or its stable key. Navigator and world records omit
placement batches and [reservation handles](NavSteering.md#hold-stations-across-orders).

Restore the actors and published maps in a fresh context. Rebuild a shared
table in command order. Check each holder against **its saved station**
from its restored pose with current permissions. Claim that place before
serving waiters. Running assignment again over the whole crew could swap
two workers. If a saved place conflicts or cannot be proved, reject the
staged load or resolve the order explicitly before replacing the live world.
Active treks reacquire guidance and may resume on a different frame.

## Planar Navigator Records

`Navigator2D` uses the record kind `Trailblazer.Navigator2D` and schema 8 for
every profile. With Turning installed, it requires `FaceMovement` and one
[`Turning` child](#standalone-planar-turns) at version 2. The matching body
profile supplies the radius. With Motor installed, the `Motor` record uses the
same schema 18 [planar motor payload](#standalone-planar-motor-records) as
standalone `NavMotor2D`. See
[installation checks](#match-the-controller-installation). The optional `Trek`
uses schema 5 and records the destination, its `DestinationMedium` and the
optional arrival radius. The controller saves its guided speed separately. The
reader rejects older shell and trek schemas before changing the live controller.

The outer `Medium` restores `CurrentMedium` even if the shell started in another
medium. The profile must allow the saved medium. Guided Gas and Liquid legs also
require Fly and Swim capabilities respectively. A trek with different current
and destination media must allow transitions and still be in progress. During a
held action the record keeps the source medium until `CompletePendingTransition`
succeeds. For automatic resumption, checkpoint before starting a host action or
after completing it. If you save mid-action, restore the host's action state
separately and return the actor to a valid anchor before reacquisition. The old
action token cannot be replayed.

Create a shell with the matching identity, dimensional binding, body profile,
and effective motor settings when installed. The settings constructor and a
`LocomotionProfile2D` with identical effective settings can restore the same
record. A profile configured with `WithoutJump()` has an effective jump speed of
zero. After runtime replacement, use the profile installed at capture. Accepted
ascent and spent launches can exceed that profile's jump speed or launch limit,
since those settings govern future launches. Replay controlled descent request
intent as input after loading with matching tuning.

Publish the world and restore the host body's accepted pose before populating
the controller. For a saved posture, initialize the body and shell with that
posture's envelope.

With steering installed, the outer record saves the same
[local steering settings](NavSteering.md#choose-the-influences) as a
standalone planar session. Both restore `BehaviorWeights`, `GroupFactor`
and `AvoidFactor` even without a trek. The defaults are zero weights and
range factors 10 and 3. A negative factor rejects the record before replacing
live tuning or releasing a pending request.

The outer record preserves group and acquisition settings and durable
destination intent. A ranged trek reacquires a reachable approach to its
original requested destination after load. The selected regional approach is
transient. Turning resumes from the accepted orientation and saved requests.
After a successful population, refresh side-view support before the first
frame's commands. A fresh carrier sample at the recorded prior pose with the
recorded stable ID rebinds the saved local anchor to its new runtime
registration. For Solid side-view guidance saved between anchors, the refreshed
support witness can identify the current authored support. The new guide
can [resume the walk](#resume-a-walk-between-anchors) inside its first
segment. Otherwise it must prove a return to the first anchor.

Gas and Liquid routes reacquire from the cell containing the restored center in
either planar mode. For swimming, call `RefreshSupport` with fresh water contact
at that pose. For guided flight, supply
`TrekRequest2D.WithFlightPermission(true)` on each eligible motor frame, or
`canFly: true` to `Simulate` when the host supplies propulsion. The guide
supplies the direction.

Successful population silently rebuilds occupancy and the committed-cell sample.
It retires prepared targets, route leases, scheduled requests, and action
tokens. A frame already prepared on the same shell and clock lifetime remains
consumed. The next eligible frame acquires a fresh guide. Capture keeps durable
trek intent when its addresses and policy belong to the current publication,
including while a transient acquisition is pending. A rejected population
preserves the live shell. JSON supports both package families. MemoryPack is
available in the standard package.

## Maps And Overlays

`NavigationMap` bakes and runtime overlay events are host/world assets, not
embedded inside Navigator records. Persist them in the host's deterministic
world snapshot/event log:

- stable map ID, bake version and the map's optional ordinal grid binding name;
- GridForge configuration, storage state, registration name and signed priority;
- map replacement policy;
- area-policy revisions;
- overlay operation sequence/effective frame and content.

Replay the world and maps before restoring a guided controller. Otherwise a
durable query may report `NoMap`, an invalid policy or stale dependencies. When
equal-priority registrations overlap, GridForge selects the lowest live slot.
Reproduce the registration and removal order when that tie affects the saved
route. Assign distinct priorities when the same layer should win under different
streaming orders. Acquire fresh guidance against the restored grid generations.
[Binding named registrations](NavigationMaps.md#binding-named-registrations)

## Restore the frame owner

Populate a standalone motor directly. For a composed actor, load the Navigator
record into the initialized controller so the motor, guide intent and occupancy
are validated together. Directly loading that motor or its installed spatial
modules throws `InvalidOperationException`. A planar frame request and its
contact sample are transient. Refresh physical evidence at the restored pose
before resuming motion.

## Restore contact history

A spatial motor saves the current and previous `TrekCondition`. Restore them
together. An ordinary contact refresh preserves that history. Use
`SyncTraversalState(condition, isInitializing: true)` only when seeding a new
standalone lifetime. It clears the prior observation.

Planar support and water belong to the live host. After loading a motor or
Navigator, `PreviousState` is null. Rebuild the carrier binding and sample
support and water at the loaded pose. Call `RefreshSupport` before the next
step. A saved breath timer can resume even though the pool needs sampling again.
On the next commit the refreshed sample becomes `PreviousState`, just as it
would during uninterrupted movement.

See [reading contact history](NavMotor.md#read-the-last-accepted-contact).

## Pending Actions

Pending transition instructions are deliberately transient and lease-specific.
Saving during a held action records durable query/controller state but not the
action token. On load:

- pending is cleared;
- no completion is replayed;
- no guide is reacquired during population;
- the next fixed-step request resolves against current published world state.

For example, a spatial takeoff clipped in Gas reloads at the saved pose in Gas.
The route starts from that physical state. A planar action retains the source
medium until completion. Neither controller saves landing proof. For a clean
checkpoint, save before starting or after completing the action. If you save
midway, store one-time gameplay effects separately and use only a newly surfaced
instruction after load.

## Canonical Defaults

`RecordValues.Look(...)` defaults are canonical field defaults, not whatever
value happens to be in the target shell. Omitted values load as those defaults.
Reference records use `RecordDeep`; non-nullable structs use `RecordDeepStruct`;
optional structs use `RecordNullableDeep`.

This behavior is one reason schema validation is mandatory at the navigation
boundary.

## What Is Not Serialized

- `TrailblazerWorldContext` and `GridWorld` ownership;
- navigation map/overlay/policy publication;
- immutable graph snapshots and caches;
- active guide leases, cursors, pending actions, or completion stamps;
- `LastStepOutcome`, which starts at `None` after a successful restore;
- last committed cell metadata and host callbacks;
- movement-group coordinator state (group intent is recorded and can be
  prewarmed);
- heightmap sample data/layer registration;
- engine objects, physics state, animation state, or host callbacks.

Scheduled guide requests, their FIFO position, continuations, validation turns,
adoption samples, connector ownership and unclaimed results are runtime-only.
Navigator records its durable acquisition mode and guided intent, but never this
transient ownership. Successful population clears prior session retry flavor and
proof/turn ownership; failed staged population preserves the live session
unchanged. Record host query intent if using the guide service directly; restore
maps/policies first, then resubmit that intent in deterministic order. Do not
serialize `NavigationGuideRequest` or assume a reset preserves pending work. See
[scheduled acquisition](Pathing.md#spreading-acquisition-across-fixed-frames).

## Related guides

- [Overview](Overview.md)
- [Map publication](MapPublication.md)
- [Pathing](Pathing.md)
- [Navigator](Navigator.md)
