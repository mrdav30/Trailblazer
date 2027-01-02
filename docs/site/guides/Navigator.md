# Navigator

`Navigator` is the simulation-facing coordinator for steering, turning, motor,
locomotion, traversal state, occupancy, and guided semantic actions. It remains
abstract so hosts can supply their own traversal-state checks and integrations.

For an existing vehicle controller, try [standalone steering](NavSteering.md).
Inside `Navigator2D`, read `Steering.PreparedHeading` after preparing a guided
frame to aim at the waypoint even while stationary. Send trek, action and frame
commands to the controller. It owns the installed session. Compare
[the two vehicles at a blocked corner](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Steering.cs).

Both controllers publish
[`LastStepOutcome`](NavSteering.md#read-the-result-of-a-step) before committed
cell notifications. A clip can leave the guide usable. A displaced body can also
commit its actual pose while a route becomes stale. Check arrival and action
state separately.

## Choose controller modules

Leave `modules` out for a complete character. For a vehicle with its own engine,
install `Steering` and keep the controller's occupancy and action handling. For
a player who aims independently, start with `Motor`.

| Install                  | Who drives the body                                          |
| ------------------------ | ------------------------------------------------------------ |
| `Motor`                  | Supply manual input and host aim.                            |
| `Turning`                | Aim at a target while the host moves the body.               |
| `Steering`               | Follow a guide with host propulsion and aim.                 |
| `Motor` and `Turning`    | Move and aim independently without acquiring a guide.        |
| `Steering` and `Motor`   | Follow a route while the host controls orientation.          |
| `Steering` and `Turning` | Aim along a route while the host controls speed and braking. |
| `All` (default)          | The controller coordinates all three peers.                  |

Combine flags with `|` in all three modes, including
[Gravitas bodies](Gravitas.md#choose-who-supplies-travel). Zero and unknown bits
are invalid. Pass `modules:` to the `Navigator2D` base constructor, or to
spatial `Activate` or `Initialize`. Recreate a planar actor or reinitialize a
spatial actor between frames to change the set. Rebind callbacks on the new
installation. `TryReplaceNavigationProfile` changes body geometry and
permissions without changing the set. It can retire a guide and reacquire from
the new pose.

Read the installed peers through `Steering`, `Motor` and `Turning`. Each
controller owns its own instances. To give two guards the same turning speed,
copy `Turning.Settings` between them. Their active and waiting targets stay
independent.

Check `Modules` or read the nullable `Steering`, `Motor` and `Turning`
properties. An omitted peer returns null in either dimension. Guided commands
need Steering. Locomotion commands need a Motor. Explicit turn requests need
Turning. To pause a turn and keep both requests, leave it installed and set
`CanTurn = false`.

### Drive a vehicle without a motor

This C# helper prepares one top-down vehicle after `context.Simulate()`.
Construct it with `modules: NavigatorModules.Steering` and start a trek as
[usual](#top-down-navigator2d). The host decides whether to brake.

```csharp
static void PrepareVehicle(Navigator2D vehicle, Fixed64 speed,
    TrailblazerWorldContext context, bool braking)
{
    vehicle.SelectHostDisplacement = braking ? static _ => Vector2d.Zero : null;
    vehicle.Simulate(speed * context.DeltaTime);
}
```

The callback receives a **displacement** limited to the next certified leg. Null
accepts that suggestion. Without a route the suggestion is zero. The host owns
clearance for any deviation. A shortened target can be accepted while
`vehicle.Steering!.LastStepOutcome` still reports a clipped leg. Check
`HasArrived` separately. For authored actions use `Simulate` with the exact held
instruction and host target. That submission bypasses ordinary propulsion.

For a side-view vehicle, report the actual support and water at the accepted
pose. Use `RefreshSupport()` before starting from rest or resuming after load.
Supply `canFly: true` for eligible Gas travel. If a carrier moves the vehicle,
include that travel in the callback and pass `carried: true`. With Turning
omitted, call `LateSimulate(acceptedFacing)` with a horizontal sign to update
logical facing. A grip takes priority. Top-down hosts return rotation in the
accepted pose.

The spatial version uses the same units. For example, at 32 Hz a speed of six
world units per second gives a budget of 3/16 per frame. The next foot target
may be nearer. Steering [checks guided travel](NavSteering.md#check-the-next-step)
before calling `SelectHostDisplacement`. Check any displacement you substitute
and resolve physical contact. Passing no distance gives a motorless actor a zero suggestion
in either dimension.

This fragment assumes a configured spatial actor and an admitted route.

```csharp
navigator.Activate(context, condition, position, profile,
    modules: NavigatorModules.Steering | NavigatorModules.Turning);
navigator.ApplyGuidedTrekRequest(query);
navigator.SelectHostDisplacement = travel => braking ? Vector3d.Zero : travel;

// Once per fixed frame, after context.Simulate()
navigator.Simulate(speed * context.DeltaTime);
// After your resolver has accepted or corrected the proposal
navigator.LateSimulate();
```

Use a zero displacement to hold position. Supply current contact and medium. A
motorless spatial actor aims horizontally on Solid and can pitch in Gas or
Liquid. After committing an action landing, call
`CompletePendingTransition(instruction, canOccupyExit: true)` only when the host
admits the exit. The accepted foot and medium must match. A Solid exit also
needs an upward support normal.

Resolve the batch, then commit each actor with `HasPreparedFrame` exactly once.
If resolution fails, abort the outstanding proposal and restore host state. The
controller derives velocity and publishes occupancy from the accepted pose.
Planar preparation spends the fixed step even after abort. Spatial hosts retain
the option to prepare again after consumption and to commit external motion
without a simulation proposal. A second commit of the same proposal is invalid.

## Choose speed on a guided leg

Pass `speed: TrekSpeed.Moderate` or a numeric order when you start the trek. For
example, these are alternative calls with host-supplied endpoints and policy.

```csharp
var escort = TrekSpeed.FromUnitsPerSecond(Fixed64.FromFraction(7, 2));
spatial.ApplyGuidedTrekRequest(query, speed: escort);
topDown.ApplyGuidedTrekRequest(goal, policy, algorithm, budget, speed: escort);
sideView.ApplySideViewGuidedTrekRequest(start, goal, policy, algorithm, budget, speed: escort);
```

An accepted trek keeps its order across steps and scheduled acquisition. Call
`SetGuidedTrekSpeed(escort)` between steps on an active guided actor to change
it. On either plane, `WithSpeed` overrides one frame, including an explicit Fast
or Stationary. Omit it to resume the trek's order. A refused replacement
preserves the previous order. Omit all speed commands on motorless controllers
and supply a distance instead.

To [turn before moving](NavTurning.md#turn-before-moving) at a corner, set
`SelectGuidedSpeed` on either Navigator with steering and a motor. The
controller samples once, asks for a speed and prepares the motor. Turning is
optional. You can also use the callback to slow a vehicle approaching a hazard.
Each actor uses [its own Move presets](NavMotor.md#configure-move-speeds) on the
ground.

- **Input.** The first argument is the remaining planar leg vector or the
  spatial steering heading. Its length can vary. The second is the requested
  speed after any frame override. Planar input defaults to Fast. Pass a speed
  when starting a spatial trek because its default is Stationary.
- **Timing.** Expect at most one call per preparation on a nonzero guided leg.
  Waiting for a route, holding an action at its source and accepting a source
  anchor can all produce no heading. The planar sweep can still reject the
  proposed step. A call does not guarantee progress.
- **Result.** Return a valid `TrekSpeed` for this step. Stationary leaves the
  heading available for turning. Keep the function deterministic and free of
  side effects. Never advance steering or change the route inside it. Set the
  callback to null between frames to resume the trek’s requested speed.

A speed choice cannot freeze the body. Account for
[braking](NavMotor.md#drive-a-planar-motor-directly), gravity and carrier
motion. Commit the accepted pose even on a hold. A push can change occupancy. A
guide can retire a waypoint already within reach, and an authored action still
needs explicit completion. For exact ordinary A* corners in 3D, set
`navigator.Steering!.WaypointTolerance = Fixed64.Zero`.

[Without a motor](#drive-a-vehicle-without-a-motor), return zero from
`SelectHostDisplacement` to hold. Use the suggested travel to decide whether to
move. Planar hosts can also inspect `Steering!.PreparedHeading` while
stationary.

### Submit a held action

Keep the guide's exact `PendingTransition` until completion. In place of the
ordinary step, call `Simulate(instruction, target)` with the next planar pose or
spatial **root** position. A spatial instruction describes **feet**, so add the
actor's root offset to its destination. A side-view pose must stay upright. Pass
`canOccupySource: true` for a motorless spatial departure only when the host
permits that medium. A planar Gas departure needs current flight permission.

Only `Success` opens a frame. Resolve it once and call `LateSimulate()`, or
abort if submission failed. A fully blocked departure still needs source
permission on retry. An accepted partial crossing can continue away from the
source. Reuse the same instruction and call `CompletePendingTransition` after
accepting the exact landing and its support or medium. An ordinary step must
never consume a held action.

## Report a collision

After committing the resolved pose, call
[`NotifyCollision()`](NavTurning.md#collision-driven-turning) on either
Navigator. Spatial hosts using `CommitResolvedMotion` can pass
`notifyCollision: true` there instead. The spatial calculation excludes the
accepted external contribution. Planar hosts with a motor get automatic carrier
subtraction. A motorless planar host using `carried: true` owns the split. Pass
`NotifyCollision(acceptedDisplacementWithoutCarry)` for that step.

A custom planar resolver can override `DetectMotionClipping` to return `true` if
every relevant change to the submitted pose means physical clipping. Keep the
default when scripts or gameplay rules can also change the result.

## Face a target while moving

Choose the [turning mode](NavTurning.md#choose-how-to-turn) through
`navigator.Turning!.Settings`. For example, assign
`TurnSettings.AngularSpeed(Fixed64.HalfPi)` to limit turns to 90° per second.

A spatial `Navigator` normally faces travel when its turn and buffer are idle.
To keep watching a target as you move, set `navigator.FaceMovement = false` and
pass `facingDirection` to `ApplyInputTrekRequest` each frame. For guided travel,
keep the route and call `navigator.Turning!.RetargetTurnDirection` before
`Simulate()`. Use `navigator.Forward` and the direction to the target. Turning
can continue even when you disable automatic facing.

In immediate mode or at a positive rate, a nonzero frame aim replaces the
current goal and any successor on commit. At zero rate it holds both requests.
To play a sequence, leave that input empty and use
[buffered turns](NavTurning.md#buffered-and-active-state). Turning pauses when
`CanTurn` is false. `Reset()` restores automatic movement facing.

## Resolve a spatial turn

Read `Rotation`, `Forward` and `Turning` together after `LateSimulate()`. During
`Simulate()` the controller prepares one proposal. A host can accept the
position while blocking rotation or do the reverse. A blocked final turn retries
before the next queued turn starts.

The base controller accepts the proposed rotation in full. In a custom adapter,
submit `GetPendingFrameRotation()` after `base.Simulate()`. This already
includes the carrier rotation, composed as voluntary rotation multiplied by
platform delta. In your commit override, call `ValidatePendingFrameMotion()`
before changing host state, then
`CommitResolvedMotion(position, externalTravel, rotation, notifyCollision)` with
the accepted values. Use the two-argument overload only if the entire proposed
rotation was accepted.

Some hosts convert world rotation through a parent transform. If that conversion
rounds a final turn, remember the exact orientation submitted to physics. Pass
`acceptedTurnProposal: true` only if the resolver returned that orientation
(either quaternion sign) and no carrier rotation altered the voluntary proposal.
Always pass the actual body rotation as `acceptedRotation`. Closeness alone
cannot prove acceptance.

Commit once. If submission fails, call `AbortFrameMotion()` before retrying.
This discards the proposal and queued motion. Active and buffered turn requests
survive. The host owns any external rollback. A movement observer that throws
has already seen the accepted pose. Do not commit it again.

## Follow an actor from a ferry to shore

What happens when the route says “climb out” but the actor is still swimming?
The guide identifies the exit. Your host moves the body and reports what
actually happened. Keep the instruction until the actor can finish the action.

- In the
  [spatial example](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/NavigationTransitionSimulationTests.Journey.cs),
  the deck carries a rider a quarter unit into water. The guide requests a
  climb. Reaching the bank without a usable ground normal leaves the exit
  pending. With support and a grip, the same instruction succeeds once.
- In the
  [planar examples](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Journey.cs),
  a side-view swimmer waits for a ledge to clear, while a top-down flyer needs
  permission at the handoff. Both use the same fixed-step loop with A* or Flow.

Keep committing motion while
[scheduled acquisition](NavSteering.md#scheduled-acquisition-and-moving-origins)
runs. After loading a [mid-action checkpoint](Serialization.md#pending-actions),
wait for a fresh instruction before trying to complete it.

## Send a squad through a gate

Ten actors can move through the same gap even if only one fits at
the flag. A group ID coordinates local steering. Each actor still needs
guidance. Choose the order by what counts as success.

- **Touch a switch.** Use an exact, ungrouped order for the actor that must
  stand there. If it stays, later actors can keep pushing against it.
- **Rally near the flag.** Give each actor a positive `arrivalRadius`. A
  reachable approach can work even when the flag itself is blocked. A
  narrow entrance can still keep part of the squad outside the circle.
- **Guard separate posts.** [Assign each guard a station](#assign-seven-stations-to-ten-workers).
  A group ID alone reserves no space.

This excerpt assumes initialized top-down controllers with steering and
motor, a published destination and policy, and an array in stable actor
order. Check each result before treating an order as accepted.

```csharp
foreach (var actor in squad)
{
    actor.Steering!.BehaviorWeights = GroupBehaviorWeights.Default;
    var status = actor.ApplyGuidedTrekRequest(flag, policy, PathAlgorithm.FlowField,
        budget, groupId: 7, arrivalRadius: (Fixed64)2);
    if (status is not (NavigationGuideStatus.Success or NavigationGuideStatus.Pending))
        ReportRefusal(actor, status); // Host callback
}
foreach (var actor in squad)
    actor.PrewarmMovementGroup();
```

For spatial walkers, set the radius on each actor's `PathQuery`, then call
`actor.ApplyGuidedTrekRequest(query, groupId: 7)`. Spatial steering already
uses the [default weights](NavSteering.md#choose-the-influences). Omit the
radius in either mode to let a compact group try formation offsets.
See [how spatial walkers choose between a slot and the shared goal](NavSteering.md#check-what-the-route-guarantees)
when the group changes near the finish.

Prepare the whole squad before resolving collisions. Commit each accepted
pose, including stationary ones. If the leader blocks the gate, the host
can move it on, retarget the followers or stop them. Check
[step outcomes](NavSteering.md#read-the-result-of-a-step) before deciding
to replace a route.

### Assign seven stations to ten workers

If anywhere near the mine will do, use the rally order above. If seven
workers need seven different stations, use `FormationPlacement` once
for the order. The other three can wait without piling up at the door.

In this top-down excerpt, `crew` is an array of ten idle, steering-enabled
Navigators in queue order. The host supplies seven published
`NavigationCellAddress` values in `stations`, farthest into the mine
first. Capture the members once, before anyone moves. Use A* to check
individual posts. Travel can use a different algorithm.

```csharp
var members = Array.ConvertAll(crew, w => new FormationMember(
    "mine", w.Pose.Center, w.NavigationProfile, policy, w.CurrentMedium));
var placement = FormationPlacement.ForTopDown(
    context, members, stations, PathAlgorithm.AStar, budget);
```

Call this host function once per fixed step until it returns true.
Keep the same batch between calls. Each call checks up to two pairs.
This host allows eight steps for the order. On timeout it discards
the unfinished batch and reconsiders the list. The reporting and
waiting functions below are host callbacks.

```csharp
int slicesLeft = 8;

bool TryDispatch()
{
    var status = placement.Advance(maxRouteChecks: 2);
    if (status == NavigationGuideStatus.Pending)
    {
        if (--slicesLeft > 0)
            return false;

        ReportPlacementTimeout();
        return true;
    }
    if (status != NavigationGuideStatus.Success)
    {
        ReportPlacementFailure(status);
        return true;
    }

    var assigned = placement.Assignments;
    for (int i = 0; i < crew.Length; i++)
    {
        if (assigned[i] is not int station)
        {
            WaitForWork(crew[i]);
            continue;
        }
        var result = crew[i].ApplyGuidedTrekRequest(
            stations[station], policy, PathAlgorithm.FlowField, budget);
        // A first Immediate order can wait for capacity and retry on its own.
        if (result is not (NavigationGuideStatus.Success or NavigationGuideStatus.Pending)
            && !crew[i].Steering!.IsAwaitingGuidance)
            ReportRefusal(crew[i], result);
    }
    return true;
}
```

While a worker awaits guidance, keep stepping it and watch its status.
Cancel the order if the host stops waiting. For a replacement, a previous
order may still be waiting. Use the [handoff example](#reserve-a-workers-place) below.

**When bodies block one another**, save the assignments and pace entry.
For example, send the next worker only when the previous worker's
accepted center crosses the doorway. Give the queue a deadline and
recheck the approach if the leader stops. A free post can still be
behind a blocked door.

For a long march, copy the indices into the squad order instead.
Keep a shared objective through the gate. Once each worker clears it,
issue that worker's exact trek from the accepted pose, without a group
ID or arrival radius. A new Scheduled order can still fail after
replacing the shared route. Keep the intended station until the host
decides what to do. Confirm actual arrival from accepted movement.

For spatial workers, capture the accepted foot. The profile supplies
the body dimensions. Here the crew walks on Solid ground, the default
medium. Pass the current medium explicitly for swimmers or flyers.
Use strict `NavigationEndpoint` values for the station feet.

```csharp
var members = Array.ConvertAll(crew, w => new FormationMember(
    "mine", w.FootPosition, w.NavigationProfile, policy));
var placement = FormationPlacement.ForSpatial(
    context, members, stations, PathAlgorithm.AStar, budget);
```

Use the same `Advance` loop and pass each assigned endpoint as the end
of that worker's usual `PathQuery`. See [how placement chooses a station](NavSteering.md#choose-distinct-stations)
for limits and retries.

### Reserve a worker's place

For competing orders, create one table for the mine. Seven workers can
hold posts while one proposes a replacement.

```csharp
var posts = new FormationReservations(context, capacity: 8);
```

Pass `posts` as the last argument to the placement factory. Keep a
`FormationReservation` with each worker's order.

This top-down excerpt replaces the dispatch step above. Call it once per
member after placement succeeds. The host supplies `held`, a handle array
indexed by worker. Set `replacing` when the worker already has a trek,
including one waiting for guidance. Use a **separate** proposed handle so
a refusal keeps the previous one intact.

```csharp
bool TrySend(int i, bool replacing)
{
    if (placement.Assignments[i] is not int station ||
        !posts.TryReserve(placement, i, out var proposed))
        return false;

    NavigationGuideStatus result;
    try
    {
        result = crew[i].ApplyGuidedTrekRequest(
            stations[station], policy, PathAlgorithm.FlowField, budget);
    }
    catch
    {
        proposed.Dispose();
        throw;
    }

    if (result is not (NavigationGuideStatus.Success or NavigationGuideStatus.Pending))
    {
        // A first order can retry a temporary shortage on its own.
        if (!replacing)
            crew[i].CancelGuidance();
        proposed.Dispose();
        return false;
    }

    held[i].Dispose();
    held[i] = proposed;
    return true;
}
```

A true result means the worker accepted the order. A Scheduled search
can still fail. Spatial workers also search after submission in Immediate
mode. Check `IsActive` before dispatching a spatial Navigator. Build the
query from the current foot and release the proposal if validation throws.
After acceptance, a later failure cannot restore the old guide. Decide
whether to keep the station and retry, cancel guidance and release
the place, or issue a different order.

A worker may still be standing on a released post. Confirm it is clear
before serving the next waiter. See [reservation lifetime](NavSteering.md#hold-stations-across-orders)
and [route replacement](NavSteering.md#replace-a-route).

## Top-down Navigator2D

`Navigator2D` follows an A* or Flow route for a circle on published top-down
layers at the same embedding. Derive a host shell and implement
`SubmitMotionTarget` and `ReadAcceptedMotion`. Construct it with the matching
host collider center, radius, speed, traversal medium, and a nonempty
world-unique actor ID. The center is native world X/Z and the host owns its
physical world Y. The map's selected layer determines navigation occupancy. The
same [Move profile](#tune-planar-movement) works in both planar modes.

Call `ApplyGuidedTrekRequest` with the destination cell, area policy, algorithm,
and finite work budget. The route starts in the accepted center's cell. The
controller can approach the first canonical center from a clear off-axis
position. Each nonzero guided target requires a swept-circle proof from the last
accepted center. The budget applies separately to acquisition and each movement
proof. An explicit analog move replaces guidance and delegates motion clearance
to the host.

For top-down Solid travel, `navigator.ConfigurePathRechecks(1, phase: 0)`
allows a look ahead at each route center. If physics pushes the actor off
that first step, commit the actual pose. Steering can [resume the same
leg](NavSteering.md#read-the-result-of-a-step) without a new order.

When redirecting a moving actor,
[check the submission result](NavSteering.md#replace-a-route) before changing
the destination marker. A refused order leaves the old route active. Save and
[restore the controller](Serialization.md#planar-navigator-records) as a unit,
including its steering session.

For [planar turning](NavTurning.md#turn-with-planar-motion), configure
`navigator.Turning!.Settings`. Supply `Facing` to look away from the route while
continuing to follow it. Omit `Facing` to let voluntary travel start an idle
turn. Set `FaceMovement = false` to keep a heading while strafing. The
controller commits the accepted facing and motor pose together. Use a separate
[NavTurning2D](NavTurning.md#aim-a-top-down-turret) for an independent turret.

Immediate acquisition is the default. Set `ConfigureAcquisitionMode` to
`Scheduled` to use the context queue. A pending controller submits a held target
and still commits the accepted host pose each frame. If the accepted center
moves while queued, the controller checks the connector to the exact first guide
center on the queue's fair validation turn. It repeats that check while the
connector is active, including after a mode change.

Pass a movement group ID to select a formation cell when a compatible group
approaches the same destination. Each adjusted goal must pass clearance and
route acquisition. Groups use the same formation policy as spatial navigation
and keep separate membership by planar destination map. Each order previews its
own slot before joining. A refusal leaves other actors’ offsets intact. An
admitted formation route can retry the common goal if its slot is unreachable. A
failed immediate replacement keeps the previous order.

On Solid legs, `ConfigurePathRechecks` can look one ordinary leg ahead from an
accepted center on a fixed frame phase. The controller keeps the selected edge
and checks the actual sweep. A clipped result on that sweep can leave the source
waypoint behind. The next waypoint still requires its own accepted arrival. In
Gas and Liquid, the controller follows the current step.

A positive arrival range keeps the requested target as the center of the goal
region. Use distinct reachable endpoints when a group must reserve separate
interaction positions.

For each fixed frame, call `context.Simulate()`, prepare all controllers,
resolve host motion once, commit all controllers, then call
`context.LateSimulate()`. Return a `NavigationMotionResult2D` with the accepted
pose and `NotApplicable` support for the matching `NavigationMotionRequest2D`.
Prepare leaves pose, velocity, and occupancy intact. Commit derives velocity
from the accepted displacement and the prepared timestep. It consumes the
request before publishing cell changes. A short or blocked result holds the
current waypoint. An exact request requires the final center. A ranged request
may finish on the proved final segment after the accepted center enters the
original goal region.

Opt in to [authored actions](#guide-a-swimmer-or-flyer) with `allowTransitions`.
Once the controller accepts the action's source center, `PendingTransition`
exposes the exact lease stamp. Use `Simulate` with that stamp for each
host-controlled action frame. Complete with `CompletePendingTransition` after
the accepted result reaches the exact destination center. The accepted landing
selects the action's destination map, including at coincident layers. A wrong
landing leaves the action held. A stale, cancelled, or completed stamp cannot
submit another action frame or complete it again.

If a publication invalidates the guide between prepare and commit, the valid
host pose still commits and the guide is released. A temporarily unavailable
cell publication preserves the last semantic cell sample and releases any
occupancy ticket the accepted center has exited. A physical cell can keep its
occupancy ticket even when it has no authored navigation semantics. Queue
authoritative changes from host callbacks and cell notifications for the next
ordered command boundary. Dispose the controller to release guidance and
occupancy.

## Guide a swimmer or flyer

For spatial water contact and jumps, see
[Breach the surface in 3D](#breach-the-surface-in-3d).

Top-down and side-view controllers use the same
[planar route proofs](Pathing.md#planar-guides-across-media) as direct guide
callers. The navigation profile must allow every medium on the route, including
detours. Give the body `TraversalCapability.Swim` for Liquid or
`TraversalCapability.Fly` for Gas. Install the corresponding
[Water](#swim-in-either-planar-mode) or [Fly](#fly-in-either-planar-mode) module
on the actor.

This fragment requests a side-view route from a supported Solid anchor into a
pool. It assumes the host has published a swim entry and refreshed support.

```csharp
var end = TraversalMedium.Liquid;
var status = navigator
    .ApplySideViewGuidedTrekRequest(
        shore, pool, policy.Key,
        PathAlgorithm.AStar, budget,
        allowTransitions: true,
        destinationMedium: end);
```

For top-down use `ApplyGuidedTrekRequest` without a source argument. Both
requests default to `CurrentMedium` at the destination. A medium change always
requires a map action, even when both states occupy the same cell.

1. **Approach.** Follow the normal prepare, resolve and commit sequence. Liquid
   and Gas target cell centers. Each step sweeps the actual circle or upright
   capsule. The guide limits overshoot toward the waypoint. While approaching, a
   horizontal leg still feels gravity or buoyancy, and turns can retain sideways
   momentum. At the exact center the motor holds for acceptance. A clip along
   the request keeps the waypoint. An off-segment correction commits the
   physical pose and retires the route.
2. **Act.** At `PendingTransition`, use its exact stamp with `Simulate` for each
   host-controlled frame. Pass `canFly: true` to start an action from Gas. The
   host owns the trajectory and any grip, breach or landing checks. If gravity
   or buoyancy moves the actor off a Gas or Liquid source before the action
   starts, resume normal frames with fresh admission. The guide returns to the
   source. Retry the same stamp there. Once started, the host controls the rest
   of the trajectory.
3. **Handoff.** Call `CompletePendingTransition` after the accepted pose reaches
   the exact destination and its cell resolves. Side-view Solid needs walkable
   support, Liquid needs fresh wet contact, and Gas needs `canFly: true`. Retry
   a rejected landing with the same stamp. Only successful completion changes
   `CurrentMedium` and publishes the new medium on the occupied cell.
4. **Continue.** For swimming, return water contact with each accepted pose. For
   flight, pass `default(TrekRequest2D).WithFlightPermission(canFly)` to
   `Simulate` every frame. The guide supplies direction. Missing admission or a
   removed module pauses cursor progress. Passive water or gravity can still
   move the body. Refresh evidence after restoring a
   [checkpoint](Serialization.md) and let the controller reacquire the route.

An admitted manual swim, breach, climb or flight replaces guidance. Enabled
Water controls wet motion first, then climb and flight take priority over
ordinary jump and fall. Passive water alone suspends a Solid leg. The actor
keeps its destination and any adopted guide, releases queued work and can resume
when dry with valid support. Enabled manual Move still cancels guidance, even
when water prevents walking.
[Profile replacement](#replace-planar-locomotion-between-fixed-frames) takes
effect between frames. Removing a slot retires its active state without
completing an action.

See the
[round-trip tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Media.cs)
for scheduled entry, partial movement and the return to Solid.

## Side-view Navigator2D

For host-resolved side-view movement, bind a `SideView` map with a
`NavigationAgentProfile2D` and a planar locomotion profile or motor settings.
The body is an upright capsule in world X/Z. Radius is positive and axis length
is the non-negative distance between cap centers. The host keeps the physical
collider consistent with this geometry and resolves collisions, steps, and
support. Gravity acts along negative `Vector2d.Forward`. The constructor's
explicit traversal medium defaults to Solid and must be allowed by the profile.
Physical support loss does not change this navigation intent.

### Configure planar locomotion

[`LocomotionHandler2D`](xref:Trailblazer.Navigation.Motor.LocomotionHandler2D)
owns each actor's locomotion profile and committed motor state. `Navigator2D`
stages each frame's target and reconciles accepted motion through the same
[planar motor](NavMotor.md#drive-a-planar-motor-directly) that hosts can drive
directly. Choose `NavigationMotorSettings2D.TopDown(moveSpeed)` or
`NavigationMotorSettings2D.SideView(moveSpeed, jumpSpeed)` to match the body.
Zero gravity still allows side-view support, jumping and platforms. Pass the
settings to the constructor, or pass a
[`LocomotionProfile2D`](xref:Trailblazer.Navigation.Motor.LocomotionProfile2D)
as the first argument. To
[share tuning across actors](NavMotor.md#share-tuning-across-actors), pass
`template.CreateForActor()` for each actor. This constructor initializer excerpt
assumes your host supplies the context, map, identity, pose, body profile, and
motor settings.

```csharp
: base(new LocomotionProfile2D(settings).WithoutJump(),
    context, mapId, actorId, initialPose, bodyProfile)
```

Omit `.WithoutJump()` to use the configured jump speed. Disabling native jump
input keeps movement, gravity, support, and carrier motion active. The body
profile still controls navigation capabilities, including admission for authored
traversal actions. The handler exposes the installed tuning through
`navigator.Motor!.Handler.Profile`.

All planar modules implement `ILocomotion`. Both modes can add
[Water](#swim-in-either-planar-mode) and [Fly](#fly-in-either-planar-mode).
Top-down starts with Move. Side-view installs the same `LocomotionKind.Core` set
as spatial motors (Move, Platform, and Fall). A positive jump speed also
installs Jump. Add [Slide](#slide-down-a-steep-ramp) for steep ramps and
[Climb](#climb-a-side-view-ladder) for ladders and ledges. Check
`Move.IsGradual` and `Jump?.UsesImpulse` for the selected behaviors. Use
`WithMove(null)` for immediate movement or `WithJump(null)` for settings-only
launches.

Between frames, set `navigator.Motor!.Handler.Move.IsEnabled = false` to pause
ordinary manual and guided travel. Fly, Water and Climb still accept their own
commands. Valid guidance remains active until a manual override. Free motion
still applies gravity, carrier displacement or neutral sliding. Disabling Jump
clears its hold and cooldown. Accepted vertical motion continues and spent
launches still count. Disabled input leaves guidance intact.

### Tune planar movement

Existing settings give immediate response. Call `WithMove()` to use the spatial
Move defaults of 32 units/s² on the ground and 20 units/s² in the air. To choose
different rates, install a
[`MoveLocomotion2D`](xref:Trailblazer.Navigation.Motor.MoveLocomotion2D) on a
direct motor or a Navigator. This example assumes an existing planar Navigator
between frames.

```csharp
var move = new MoveLocomotion2D(
    maxGroundAcceleration: (Fixed64)32,
    maxAirAcceleration: (Fixed64)12,
    maxGroundBraking: (Fixed64)16,
    maxAirSpeed: (Fixed64)3);
var profile = navigator.Motor!.Handler.Profile;
navigator.SetLocomotionProfile(
    profile.WithMove(move));
```

At 16 Hz, holding right from rest adds up to 2 units/s each ground step until
you reach the requested fraction of the selected Move speed. Releasing the input
removes up to 1 unit/s per step. Braking also applies to slower or opposing
commands and can reverse direction in one step. Omitted braking rates match the
corresponding acceleration. The velocity-change budget for a positive rate is at
least one fixed-point increment per step.

- **Top-down** uses ground rates for the whole vector. Turning still follows
  facing or movement intent.
- **Side-view** uses ground rates along a walkable tangent and air rates while
  unsupported. The optional air cap limits horizontal speed before controlled
  descent scales it. The host resolves surface friction and collision.
- **Guidance** accelerates along the proved leg with ground rates, including
  unsupported step bends. Waypoints bound travel. Waiting and arrival stop
  voluntary movement. Gravity and carry still apply. Authored actions keep their
  host targets.

`Velocity` reports accepted motion. `Motor.Handler.MoveVelocity` carries the
gradual response into the next frame. A wall removes blocked speed, and carrier
motion and gravity contribute no extra speed. Replacing gradual tuning keeps
that state and applies new limits on the next step. Use `WithMove(null)` to
clear it and restore immediate response.

### Swim in either planar mode

Install [Water](xref:Trailblazer.Navigation.Motor.WaterLocomotion2D) with
`WithWater()` and give the body `TraversalCapability.Swim` for active control.
The host reports liquid contact at the **accepted** center through
`ReadAcceptedMotion`. A Liquid route alone gives no physical evidence.

This example assumes a side-view Navigator with the Swim capability. Its host
reports `NavigationWaterContact2D.SideView(surfaceLevel)` while the body touches
the pool. Use the pool's elevation in planar coordinates. For a physics-backed
example, see [Gravitas](Gravitas.md#native-planar-bodies).

```csharp
// Between fixed frames
var profile = navigator.Motor!.Handler.Profile;
var water = new WaterLocomotion2D(
    maxSwimSpeed: (Fixed64)4,
    maxSwimAcceleration: (Fixed64)16,
    waterDragFactor: Fixed64.Quarter);
navigator.SetLocomotionProfile(
    profile.WithWater(water));
navigator.RefreshSupport();

// After context.Simulate()
var input = default(TrekRequest2D)
    .WithSwim(Vector2d.Forward);
navigator.Simulate(input);
```

Resolve and commit as usual. At 16 Hz, this command accelerates from rest by 1
unit/s per step toward 3 units/s. Drag reduces the target speed. The motor
retains only the motion the host accepts, so a blocked axis loses its speed. A
fast entry slows toward the swim target over successive steps in both modes.

- **Side-view** accepts −1 to 1 per axis and normalizes combined input above
  unit length. Forward swims up. Buoyancy of one balances gravity. Lower values
  sink and higher values lift. Below the surface, the actor dives. At or above
  it, breath recovers. `Motor.CurrentState.WaterContact` exposes the last
  sample, including `DepthAt(center)`.
- **Top-down** uses world X/Z. Input beyond unit length is normalized. Forward
  crosses the pool. Report `NavigationWaterContact2D.TopDown()` for surface
  motion or pass `submerged: true` to count underwater exposure.

A wet sample can drive the next step. Refresh after a skipped frame or load. A
refresh never advances breath time. On commit, `Water.UnderwaterTimer` counts
submerged seconds and recovers at `BreathRegenerateIncrement` per second on the
surface. Check `IsDrowning` for the host's damage policy. Report
`NavigationWaterContact2D.Dry` on exit to clear exposure. A missing sample
(`null`) ends water control and preserves elapsed exposure.

With fresh contact, enabled Water takes priority over climbing, flight, ordinary
movement and carrier motion. A manual swim leaves the route without completing a
held action. In the absence of a manual or guided swim command, passive braking,
buoyancy and breath timing remain active. `IsInLiquid` includes passive motion.
`IsSwimming` requires an admitted command. Retuning keeps compatible motion and
exposure. Disabling or removing Water clears both.

To breach in side-view, press Jump at the surface with Jump installed, the Jump
capability and `CanBreachWater` enabled. The launch uses jump speed times
`BreachJumpMultiplier`. Only a confirmed dry exit above the unassisted swim step
spends a launch. If the body still touches water, it keeps the accepted pose and
discards any extra launch speed. A successful breach follows the usual
[jump and fall rules](#tune-side-view-jumps).

### Climb a side-view ladder

For a spatial actor, see [grabbing a ledge in 3D](#grab-a-ledge-in-3d). Both
hosts check clearance before proposing a mantle and report support at the
accepted position.

Give the body `TraversalCapability.Climb` and install
[Climb](xref:Trailblazer.Navigation.Motor.ClimbLocomotion2D). This example
assumes a side-view Navigator and a host
[resolver](xref:Trailblazer.Navigation.Motor.IClimbAffordanceResolver2D) called
`ladder`. Bind each new module between frames, including copies from
`CreateForActor()`.

```csharp
var climb = ClimbLocomotion2D.Default;
climb.ClimbResolver = ladder;
var profile = navigator.Motor!.Handler.Profile;
navigator.SetLocomotionProfile(
    profile.WithClimb(climb));

// After context.Simulate()
var input = default(TrekRequest2D)
    .WithClimb(Fixed64.One);
navigator.Simulate(input);
```

Resolve and commit as usual. Read `climb.IsClimbing` after commit. It stays true
during a mantle. Each step the resolver returns a fresh
[snapshot](xref:Trailblazer.Navigation.Motor.ClimbAffordanceSnapshot2D) with the
bottom and top **body centers** in world coordinates. The top must be higher.
Choose deterministically among nearby features.

- **Grab and travel.** Start within `ClimbStartTolerance` of the finite segment,
  including its ends. Input ranges from −1 to 1. Positive moves toward the top,
  negative toward the bottom when descent is allowed. Zero holds. The motor
  accelerates from accepted travel and stops at the endpoint.
- **Stay attached.** Return the same kind, ID and lifetime with
  `CanContinueClimb`. Change the lifetime when reusing an ID or replacing the
  geometry. A blocked step keeps the grip. A correction outside the requested
  segment releases it. Omit `WithClimb` to let go.
- **Jump off.** Send a jump press with climb input from an existing grip. The
  feature must allow it and the usual Jump module, capability, block and
  cooldown checks apply. Settings-only jumps go up. Tuned jumps turn away from
  the facing side by `PerpendicularJumpAmount`. A fully horizontal jump has no
  hold. Only accepted launch travel spends a jump.
- **Mantle.** Press up from a committed grip at the top of a ledge. Return
  `MantleTargetPosition` only after checking clearance. Keep sending climb input
  and confirming that same exit each step. Missing or changed clearance cancels
  the mantle. A partial step or early floor contact cannot finish it. The host
  must accept the exact exit center with walkable support. To let a moving
  obstacle veto the next step, use the
  [host clearance check](NavMotor.md#retry-a-blocked-ledge).

Fresh Water control takes priority, then an admitted climb, then flight. A grab
replaces guidance and bypasses carrier motion. It cancels any held action
without completing it. To follow an authored ladder in either planar mode, use
the [action workflow](Gravitas.md#native-planar-bodies) instead. Disabling or
removing Climb, or replacing the body, releases the grip.

### Fly in either planar mode

Install [`FlyLocomotion2D`](xref:Trailblazer.Navigation.Motor.FlyLocomotion2D)
with `WithFly()` and include `TraversalCapability.Fly` in the body profile. Each
frame, supply a flight direction and the host's current permission. This example
assumes a configured Navigator and a host sample called `canFly` of type
`bool?`.

```csharp
// Between fixed frames
var fly = new FlyLocomotion2D(
    maxFlySpeed: (Fixed64)6,
    maxFlyAcceleration: (Fixed64)32,
    maxAscendSpeed: (Fixed64)4,
    maxDescendSpeed: (Fixed64)3);
var profile = navigator.Motor!.Handler.Profile;
navigator.SetLocomotionProfile(
    profile.WithFly(fly));

// After context.Simulate()
var input = default(TrekRequest2D)
    .WithFlight(Vector2d.Forward, canFly);
navigator.Simulate(input);
```

Continue with the usual host resolve and `LateSimulate()`. Outside water control
or an admitted climb, a true grant admits an enabled Fly with the required
capability. A false or unavailable (`null`) grant leaves the ordinary inputs and
guidance in effect. Omit `WithFlight` to release flight. A zero direction
actively brakes toward hover.

- **Top-down** uses world X/Z. Input beyond unit length is normalized. Forward
  flies across the plane. The same turning settings apply.
- **Side-view** accepts −1 to 1 per axis with a shared speed limit. Forward
  ascends. Move and Facing stay horizontal. Both flight axes share one
  acceleration budget. As in 3D, the motor applies the uncanceled fraction of
  gravity after steering. Full compensation is the default. With less, an idle
  flyer can sink and descent can exceed its steering target.

Admitted manual flight cancels manual jump and hold input, carrier motion,
sliding and controlled descent for the step. It replaces the current guide and
retires a held action without completing it. It never changes the route medium
or proves a guided Gas leg. To resume guidance, request a route from the new
pose.

Read `Motor.Handler.Fly.IsFlying` and `FrameVelocity` on the installed module
after commit. A blocked axis loses its flight speed. An accepted walkable
landing ends side-view flight. Otherwise, releasing flight resumes ordinary
vertical motion from the accepted speed. Removing Fly or revoking the body
capability also ends flight. Ascent alone cannot grant a first jump in midair.

### Replace planar locomotion between fixed frames

Call `navigator.SetLocomotionProfile(replacement)` after the context's
`LateSimulate()` returns and before its next `Simulate()`. The replacement takes
effect synchronously, and the next frame prepares with the new settings. Calls
during an open frame or while motion is prepared throw
`InvalidOperationException`. A profile with tuning incompatible with the current
planar mode throws `ArgumentException`.

The accepted pose, velocity, facing, support, carrier, and current route or
authored action carry forward. Actor force overrides survive the swap. Lowering
jump speed or disabling jump input leaves accepted ascent in progress, and
changing the launch limit counts the launches already spent in that airtime. A
grip, liquid entry or walkable landing replenishes the allowance. A compatible
Climb replacement keeps the grip. Bind its resolver before the next step. For
body geometry and clearance changes, use
[planar body profile replacement](#replacing-a-planar-profile).

### Tune side-view jumps

Use `WithJump()` on a profile with positive jump speed to get the spatial
defaults for extra height, cooldown, and surface influence. For a vertical jump
like the one below, use zero surface influence. Both `NavMotor2D` and
`Navigator2D` accept this profile and input.

```csharp
// Between frames on a side-view Navigator
var forces = navigator.Motor!.Handler.Forces;
forces.GravityForce = (Fixed64)8;
var settings = NavigationMotorSettings2D
    .SideView(moveSpeed: (Fixed64)2,
        jumpSpeed: (Fixed64)4);
var jump = new JumpLocomotion2D(
    extraJumpHeight: Fixed64.One,
    cooldownTime: Fixed64.Half,
    perpendicularJumpAmount: Fixed64.Zero);
var profile = new LocomotionProfile2D(
    settings).WithJump(jump);
navigator.SetLocomotionProfile(profile);

// Pick one input per fixed frame
var press = new TrekRequest2D(
    null, jumpRequested: true);
var hold = default(TrekRequest2D)
    .WithJumpHeld();
var release = default(TrekRequest2D);
```

Send `press` once, then `hold` on each subsequent frame while the button stays
down. A tap goes straight from `press` to `release`. At 32 Hz with full host
acceptance, a tap peaks at 17/16 units. The hold window lasts 1/4 second (extra
height divided by launch speed), including the eighth step after launch. Holding
through that step raises the peak to 33/16 units.

- **Ground and extra launches.** A tuned impulse adds to upward speed remaining
  after gravity. Settings-only jumps set vertical speed before gravity. Only
  accepted ascent beyond what the actor already had spends a launch in either
  mode. For example, at 16 Hz with gravity 16 and jump speed 4, the first
  settings-only step rises 3/16. If a second press requests another 3/16 but the
  host accepts just the 2/16 left after gravity, the actor keeps the second
  jump. If a new profile sets a lower jump speed than the current ascent, the
  actor continues the original arc. Read `Motor.Handler.JumpCount` after commit.
  Replacing the Jump module does not refill that allowance.
  [Detaching from a grip](#climb-a-side-view-ladder) skips that gravity step and
  can launch horizontally.
- **Direction.** A surface influence of one launches along the walkable normal.
  Intermediate values interpolate the angle from upright. Holding offsets
  gravity along that axis. Extra launches reuse it. Horizontal impulse persists
  separately from Move until clipping or landing.
- **Input.** Only a new press requests another launch. Releasing ends the
  current hold. Blocking new launches, spending the last launch, and entering
  cooldown all leave a continued hold available. A ceiling can end ascent.
- **Cooldown.** The final launch starts the timer. Entering unsupported descent
  after a jump starts an idle timer, even under flight control. Landing refills
  the allowance while an active timer continues. On the step that reaches the
  duration, a new launch is eligible.

Read `Motor.Handler.IsHoldingJump` and `Motor.Handler.IsCoolingDown` after
commit. Replacing tuned profiles keeps the original hold window and applies the
new cooldown limit on the next step. `WithJump(null)` restores settings-only
jumps. `WithoutJump()` disables launches. Both clear hold, horizontal impulse,
and cooldown while preserving accepted vertical motion and spent launches.

### Limit side-view fall speed

Side-view motors inherit [gravity and the ordinary fall speed limit](Gravity.md)
from the world. For a parachutist, set a safe maximum speed on the actor and
tune the slower, controlled descent on Fall. This fragment assumes an existing
side-view Navigator between frames.

```csharp
var actor = navigator.Motor!.Handler;
actor.Forces.TerminalVelocity = (Fixed64)3;
var profile = actor.Profile
    .WithControlledDescent(
        Fixed64.One, (Fixed64)32);
navigator.SetLocomotionProfile(profile);
```

At 16 Hz with gravity 16, the actor falls from rest at 1, 2, then 3 units/s and
stays at 3. Requesting controlled descent brakes it to 1 in one step. Releasing
the request returns it to 2, then 3. To remove the ordinary limit, set
`TerminalVelocity` to `null`. To follow the world again, call
`ClearTerminalVelocityOverride()` on `actor.Forces`.

Side-view installs [Fall](xref:Trailblazer.Navigation.Motor.FallLocomotion2D)
automatically. Top-down omits it. `WithFall(null)` resets descent control.
Disabling Fall stops braking and fall reporting. Gravity and the ordinary limit
still apply in both cases.

Read `navigator.Motor!.Handler.Fall!.IsFalling` and `IsControlledDescending`
after commit. A walkable landing clears both. `Velocity` reports accepted body
motion. A clipped step reduces downward motor speed, while a fully accepted step
retains it even if the distance rounded to zero.

### Prepare and commit side-view motion

Use `TrekRequest2D` to supply horizontal analog movement, a jump input edge,
optional horizontal facing, and host jump permission. Null movement follows the
guide if present. Otherwise it requests a stop. Side-view logical facing is Left
or Right while physical rotation stays zero. Prepare keeps the last accepted
pose, velocity, facing, and support intact until commit. A walkable support
normal projects ordinary speed onto the surface tangent. The first jump requires
walkable support. Set `maxJumpCount` above one in `NavigationMotorSettings2D` to
allow additional jumps during accepted ascent. Each jump requires the Jump
capability, positive jump speed, and host permission. Airborne motion integrates
gravity with the fixed step. Accepted ceiling clipping limits subsequent ascent.
A fresh walkable landing resets fall speed and replenishes the jump allowance.

For parachute-style braking, configure a side-view locomotion profile with
`WithControlledDescent(terminalSpeed, deceleration)`. Both values are positive
magnitudes in world units per second and world units per second squared,
respectively. The two-argument overload keeps full horizontal control. Pass a
third value from zero to one to limit steering. Request descent on each frame
that needs braking.

```csharp
// Between fixed frames
var profile = navigator.Motor!.Handler.Profile;
var chute = profile.WithControlledDescent(
    terminalSpeed: Fixed64.One,
    deceleration: (Fixed64)4,
    controlMultiplier:
        Fixed64.FromFraction(3, 8));
navigator.SetLocomotionProfile(chute);

// Each frame while deployed
var input = new TrekRequest2D(
    Vector2d.Right, jumpRequested: false)
    .WithControlledDescent();
navigator.Simulate(input);
```

The request takes effect once the actor has downward motor velocity from an
accepted frame and still lacks walkable grounding. Faster falls slow toward the
terminal speed by at most the configured deceleration per second. At that speed,
the controller holds the downward limit. Slower falls accelerate under gravity
up to that limit.

During controlled descent, both `NavMotor2D` and `Navigator2D` scale manual
speed before computing frame travel. With immediate movement at 8 units/s, the
example requests 3 units per second to the right, or 3/16 of a unit per frame at
16 Hz. The host resolves collisions and landing. Committed velocity reflects the
displacement it accepts.

An explicit `Move` cancels guidance even at zero control. Facing follows the
original nonzero input unless you override it. Omit `Move` to follow a guide.
Certified stages and authored actions keep their exact targets. Release the
request or install a profile with `WithoutControlledDescent()` to resume
ordinary gravity and steering.

`ReadAcceptedMotion` receives a nullable request and returns the accepted pose
with a support status. Found carries a physical witness, unit normal,
non-negative friction, and optional carrier binding. The controller applies its
slope and upward-departure policy to decide `IsGrounded`. NoSupport is a
complete miss. Unavailable discards the previous sample while still committing
motion. Only Found has a support snapshot. Side-view results cannot use
NotApplicable or nonzero physical rotation. Invalid results reject before pose
or occupancy publication and consume the prepared request.

Call `RefreshSupport()` between frames to seed support after constructing the
host shell. It invokes `ReadAcceptedMotion(null)` and requires the exact current
accepted pose. It submits no target and publishes no movement or occupancy.
Construction invokes no host hooks.

A carrier binding identifies a positive host-stable ID, its positive
registration lifetime, the sampled carrier pose, and the witness in
carrier-local coordinates. Override `TryReadCarrierPose` to resolve that exact
registration. Carry is the difference between transforms of the same local
anchor. Equal poses produce exact zero carry, including on rotated platforms.
Failed lookup supplies no carry. Every accepted commit replaces the previous
support sample, so fresh reattachment starts from its newly sampled carrier
pose. Observable velocity includes accepted carry.

### Slide down a steep ramp

Call `WithSlide()` to enable downhill travel on steep side-view surfaces. The
defaults come from spatial Slide (30 units/s, 1/2 speed control). To choose a
slower ride, install a
[`SlideLocomotion2D`](xref:Trailblazer.Navigation.Motor.SlideLocomotion2D)
between frames. This example assumes an existing side-view Navigator.

```csharp
var slide = new SlideLocomotion2D(
    (Fixed64)5, Fixed64.Half);
var profile = navigator.Motor!.Handler.Profile;
navigator.SetLocomotionProfile(
    profile.WithSlide(slide));
navigator.RefreshSupport();
```

Report a steep witness only if the complete probe finds no walkable support
within range. A rider can slide while stationary or descending when the normal
points upward, has a horizontal component, and falls below
`MinimumSupportNormalDot`. Walls and overhangs are ineligible. `Slide.IsSliding`
describes the latest accepted sample for free motion. The rider stays upright
and ungrounded, keeps spent jumps, and receives no carrier displacement.

With the example tuning on a frictionless slope, neutral input requests 5
units/s along the downhill tangent. Full uphill input brakes to 2.5 units/s.
Full downhill input requests 7.5 units/s. Analog input scales the change. Use
speed control 1 to allow a full stop or 0 to ignore steering. Disabled Move
leaves neutral sliding active. Divide these speeds by one plus the witness
friction. Unit friction halves them.

Slide takes priority over ordinary Move, gravity and controlled descent.
Certified guide stages and authored actions keep their own targets. Losing the
witness ends Slide. The next free step applies gravity to the accepted downward
speed, with no inherited horizontal drift. A walkable landing restores normal
ground control. Disable Slide or use `WithoutSlide()` to keep ordinary airborne
motion over steep surfaces. `WithSlide(null)` installs the defaults.

### Jump from a moving carrier

By default, a side-view rider gets one final step of carry on the launch frame.
To keep the anchor's horizontal speed in the air, enable
[`PlatformLocomotion2D`](xref:Trailblazer.Navigation.Motor.PlatformLocomotion2D)
on the rider's profile. This example assumes an existing side-view Navigator
between frames.

```csharp
var profile = navigator.Motor!.Handler.Profile;
navigator.SetLocomotionProfile(
    profile.WithPlatform());
```

On a native jump, the motor applies carry once. If the host accepts the launch
and the requested X coordinate, `Platform.FramePlatformVelocity` holds the
anchor's horizontal speed in world units per second. For example, an anchor
moving 1/8 unit right in a 16 Hz frame contributes 2 units/s starting on the
next airborne step. Rotation counts through the local anchor. Vertical carry
ends on the launch frame. Walking off, a blocked launch, or a horizontal
correction on launch grants no speed.

Air input and directed jumps add their own travel. Move's speed cap and braking
apply to voluntary motion. If a wall admits half the requested horizontal travel
while airborne after the jump, the motor keeps half of each contribution. A wall
that blocks all requested travel removes the inherited speed. Steering that
exactly cancels the drift preserves it. Landing, another accepted jump, admitted
flight, climbing, liquid entry, disabling or replacing Platform, and a world
reset also clear it. Retuning other modules keeps the installed Platform and its
speed.

Use `WithPlatform(null)` to return to carry only. Setting
`Platform.IsEnabled = false` skips the carrier lookup during preparation and
stops carry. The host can still report a carrier in the support sample. For
spatial transfer modes, see
[Leaving the platform](NavMotor.md#leaving-the-platform).

### Following a side-view guide

For a Solid route, call `ApplySideViewGuidedTrekRequest` with the source and
destination support addresses, area policy, search algorithm, and work budget.
The accepted capsule center must initially equal the canonical source anchor and
have walkable host support. The support address is independent of the physical
cell occupied by the center. Use `RefreshSupport()` to seed the host sample
between frames.

Immediate acquisition is the default. In Scheduled mode, waiting frames still
run the free motor. If the accepted center moves while waiting, the controller
can adopt the result while grounded and return to the exact first anchor. The
moved origin must be on the finite authored support of that anchor. Each return
target waits for a scheduler validation turn and requires a fresh capsule sweep
to the anchor, plus a sweep to the actual target if rounding takes it off that
line. Both sweeps share the movement work budget. The scheduled return completes
when the host accepts the exact first anchor with live walkable support. An
explicit analog input or an admitted manual jump cancels the guide. Formation
requires top-down guidance. Lookahead requires a top-down Solid leg.

Guided motion follows the retained capsule sweep one stage at a time, at the
configured move speed. A step-up lifts before crossing. A drop crosses before
descending. The host resolves each target and reports the accepted pose and
support. A clipped result on the prepared segment can continue that stage. Each
bend requires exact acceptance of its center. A positive request radius can
complete the proved final leg at an accepted pose inside the arrival region with
live walkable support. Exact requests require acceptance of the final center. A
grounded valley bend and each support anchor also require fresh walkable
support. An off-segment result or missing landing support releases guidance
while committing the accepted pose. A moving carrier likewise releases the
static route and applies its sampled carry through the free motor.

Exact subsegments inherit the retained sweep. Fixed-point slope substeps outside
that line are rounded from the canonical stage within the move-speed cap. They
stay on its open side within two raw units along the minor axis and require a
new capsule sweep under the movement work budget. Each end of that sweep must
contact a footprint owned by one of the route's two support cells. A rounded
step that fails the proof releases guidance and reports the proof status.

A graph publication or raw world change invalidates the guide before any cursor
advance. At a support anchor the same order can start again there. If the
walker was partway through a grounded step, at a grounded valley bend or
returning to an anchor, keep reporting the actual contact point. Steering
uses it to find a support on the new map. If the accepted center is inside
the new route's first ordinary support segment on the same map, the walker
can continue along that segment. The next anchor still needs acceptance.
If the new route starts with a bend, a map crossing or an action, steering
checks the return to the source anchor first. A moving rider still needs
the scheduled return check described above.

A deflection or lost support on the interrupted frame rules out this
return. An airborne bend supplies no ground contact. New Solid orders
still start at an exact anchor. After population or posture replacement,
a fresh support witness can also identify an anchor for a bounded return.

### Replacing a planar profile

Call `Navigator2D.TryReplaceNavigationProfile` between frames, after committing
any prepared target. Side-view replacement preserves the nominal foot using the
radius plus the half-axis rounded down to a raw unit. Top-down replacement
preserves the center. If the center belongs to authored space, including a
closed cell seam, the candidate envelope must fit the published coverage and
applicable support limits. A tangent support from another map must belong to the
traced lattice. The host also checks the complete physical shape before
accepting the change.

Override `TryCommitPhysicalProfileReplacement` to commit the host shape and
center, then invoke the supplied publisher once before notifying host listeners.
On a successful replacement, the controller keeps its destination and retires
the old proofs. Call `RefreshSupport()` at the new side-view pose before the
next prepared frame. A notification failure surfaces after the accepted change.
A recovering side-view trek waits to reacquire if support is temporarily lost
while a scheduled result is pending.

For [changes of medium](#guide-a-swimmer-or-flyer), use the destination medium's
admission rules. Pass `allowTransitions: true` for Solid-to-Solid actions as
well. The controller holds at the accepted source anchor and exposes
`PendingTransition`. For each action frame, pass that instruction and the host's
upright target to `Simulate`, then resolve and commit through the usual barrier.
The host owns the trajectory. Call `CompletePendingTransition` after the exact
destination center is accepted with fresh walkable support. A displaced or
unsupported landing returns `InvalidEnd` and the host can continue the held
action. A cancelled, stale, or consumed token cannot submit another action.

## Setup

A Navigator binds to one `TrailblazerWorldContext` and requires one exact
`NavigationAgentProfile`. This C# fragment assumes a concrete Navigator shell,
context, position, and profile:

```csharp
navigator.Setup(context, startRootPosition, profile);
navigator.Initialize(new TrekCondition
{
    Medium = TraversalMedium.Solid
});
```

The profile's `KinematicBodyShape` is authoritative. `FootPosition` is derived
from root position and `RootToFootOffsetY`; guided endpoints use foot space. The
profile remains an immutable value. Replace the complete profile through the
Navigator rather than mutating body size, turning radius, or traversal
capabilities independently.

Use `Reset()` before rebinding an actor. It releases the current route, pending
action, movement group and occupancy. Calling `Initialize` again on the same
actor retires the previous steering session and clears its request. Read
`Steering` again to configure the new session.

## Runtime Profile Replacement

Use `TryReplaceNavigationProfile(...)` for an atomic posture or capability
change such as standing to crouching, compact-ball presentation, or losing
flight. Call it between fixed frames: after committed motion and before the next
`Simulate()`. This fragment assumes `crouchingProfile` is a complete valid
profile and the host has not opened the next frame:

```csharp
NavigationProfileReplacementStatus status =
    navigator.TryReplaceNavigationProfile(crouchingProfile);

switch (status)
{
    case NavigationProfileReplacementStatus.Applied:
    case NavigationProfileReplacementStatus.Unchanged:
        break;
    default:
        // Keep the previous posture and retry only after the reported
        // lifecycle, navigation, guidance, or physical condition changes.
        break;
}
```

An accepted change preserves the exact foot point, stable Navigator identity,
current physical medium, controller instances, unrelated locomotion state, and
durable destination. Trailblazer updates the root offset, previous root, turning
radius, occupancy, movement-group radius, affected capability state, and active
query profile as one operation. Existing A* or Flow guidance is released and
reacquired from the accepted foot and current medium on demand.

Expected rejection is a status, not an exception, and leaves the live profile,
position, occupancy, and guidance unchanged. In particular:

- `UnsafeLifecycle` means the Navigator is inactive, has pending motion, or is
  still processing a frame or a profile replacement;
- `ActionInProgress` preserves the pending semantic action for the host to
  complete or cancel through the ordinary lifecycle;
- `NavigationClearanceRejected` means the current graph cell or GridForge
  occupancy cannot accept the replacement envelope;
- `GuidanceIncompatible` means the durable destination intent cannot be
  represented with the replacement profile;
- `PhysicalFitRejected` means the host-owned collision shape cannot be changed
  at the foot-preserving candidate root.
- `PhysicalFitUnavailable` means the host could not complete physical clearance.
  The bounded Gravitas overload reports its query status and charged work.

Both `Navigator` and `Navigator2D` commit the new posture before
`CommittedCellChanged`, capability-loss and physical exit callbacks run. To keep
that posture stable for all listeners, a second replacement on the same
controller returns `UnsafeLifecycle` during these callbacks. Record any
follow-up in the host and submit it between frames after the original call
returns. Trailblazer does not queue it. Wait until then to start a frame, reset
the controller or save its state.

If a listener throws, the accepted profile and body stay committed. Do not retry
that change. Trailblazer still attempts the climb-stop notification if a
committed-cell callback fails. A physical adapter must likewise distinguish an
accepted physical transaction from a later notification failure;
`GravitasNavigator3D` publishes the Navigator profile, root, occupancy,
guidance, and capability state after Gravitas commits the physical state but
before Gravitas invokes separation callbacks. It then rethrows any returned
post-commit notification failure with its original stack.

The engine-agnostic base Navigator has no collision body, so a derived physical
adapter must implement the protected synchronous replacement hook. It must
either commit the complete host shape and candidate root or reject without
mutation. `GravitasNavigator3D` supports this transaction for an existing
capsule body with exact unit world scale; it rejects unsupported collider
families, scaled owners, unrepresentable scale, and positive overlap while
allowing exact support contact. A presentation change does not add rolling
physics, animation, or another navigation mode.

## Guided Travel

This C# fragment assumes a query whose start/profile/medium match the current
host-restored Navigator state:

```csharp
navigator.ApplyGuidedTrekRequest(
    query,
    speed: TrekSpeed.Moderate);
```

The query must:

- use the same exact `NavigationAgentProfile`;
- start at the current derived foot position;
- use the host-restored current `TrekCondition.Medium`;
- reference published maps and an exact area-policy revision.

Navigator does not infer or prioritize another start medium. Construct the query
for the physical state the host has actually committed.

`arrivalRadius` on a guided request defines where navigation may end. A positive
value lets the route end at a clearance-valid approach to a target, including a
blocked target such as a mine. The controller can finish in range once accepted
motion reaches the proved terminal approach. Null and zero require exact arrival
at the resolved destination. Spatial arrival regions require graph pathfinding
and stop if the host changes traversal medium outside a pending action. The host
owns any mining range, line-of-sight, or spot reservation rules beyond the
navigation request. `NavSteering.WaypointTolerance` applies to ordinary
intermediate 3D steps. Authored actions retain exact source and landing checks.

## Inspect a controller-owned motor

Read `navigator.Motor!.Handler` after spatial initialization or
`navigator2D.Motor!.Handler` for a planar actor. Use the controller to advance
motion, refresh contacts and restore a checkpoint. For planar retuning call
`navigator2D.SetLocomotionProfile(...)` between frames. Calling the
corresponding standalone motor operations directly throws
`InvalidOperationException`. Edit spatial module settings between frames.
Individual tuning fields are mutable and the motor can still read them while
committing the prepared step.

Read [accepted contact](NavMotor.md#read-the-last-accepted-contact) through
`Motor.CurrentState`. A planar actor can reach a pool while `CurrentMedium`
still names the source of a held action. Check `PendingTransition` and complete
that exact instruction after arrival. On a spatial ladder, the actor can reach
walkable support while the grip still holds. The guide accepts the supported
exit before the climb hint releases the grip.

To slow a guided planar actor for one frame without taking manual control, pass
a speed with no Move command.

```csharp
var slower = default(TrekRequest2D)
    .WithSpeed(TrekSpeed.Moderate);
navigator2D.Simulate(slower);
```

Resolve and commit normally. On the next frame, omit the override to resume the
trek's speed. Use Stationary to pause voluntary movement while keeping the
route. An explicit zero Move is a manual command and can cancel guidance. See
[motor speeds](NavMotor.md#drive-a-planar-motor-directly).

## Fixed-Step Lifecycle

The normal order is:

1. update host contacts/current traversal state;
2. call `Simulate()` to prepare travel through the motor or host callback;
3. resolve the requested motion;
4. call `LateSimulate()`;
5. publish the resulting state for the next lockstep frame.

With steering installed, `Simulate()` asks `NavSteering` for ordinary heading or
one transition instruction. `LateSimulate()` applies accumulated
locomotion/platform displacements and rotation deltas; it does not execute
semantic actions. Both calls belong to the authoritative fixed-step lifecycle,
not the render loop. Configure optional stable fixed-frame alignment for
periodic direct-LOS checks through the steering controller; see
[periodic line-of-sight rechecks](NavSteering.md#periodic-line-of-sight-rechecks).

Custom integrations can queue locomotion with `AddLocomotionDisplacement(...)`
and additional world-space offsets with `AddPositionDelta(...)`. Both accept
displacement in world units, with any timestep conversion already performed.

### Watch committed movement

Use `CommittedCellChanged` to track where an actor stands. Use
[`Motor.Events`](NavMotor.md#events) to react to movement, even if the actor
stays in one cell. For example, a jump can start before the actor crosses a cell
boundary. When both fire, the cell callback runs first. Both see the accepted
pose and contact. If either throws, handle the failure and advance to the next
step. Retrying cannot replay the events. Queue resets and restores until the
callback returns. A rejected reset or restore leaves the current ticket intact.

After the frame request and motor state are fully finalized, `LateSimulate()`
resolves the root position against the current published navigation graph.
`LastCommittedCell` then exposes the cell address, area, physical medium, graph
version, optional active policy key, and simulation frame.
`CommittedCellChanged` fires only when the stable cell entry
(address/area/medium) changes or becomes absent; graph-version, frame, or policy
refreshes update the property without repeating the entry callback. Setup,
querying, guide sampling, and `Simulate()` never publish this notification.

The spatial controller samples the winning physical registration on every motion
commit, including a stationary frame. Contact changes from motor callbacks apply
to the next frame. The cell reports the medium accepted this frame. A grounded
root exactly at the feet samples the body side of a shared floor. The winning
registration supplies the map binding. See
[named map bindings](NavigationMaps.md#binding-named-registrations).

A cell entry tells you where the actor is. If you also need to know whether
GridForge has a slot for it,
[check the occupancy ticket](#heightmaps-and-occupancy).

A planar landing can produce two `CommittedCellChanged` events. The motion
commit reports entry into the destination cell with the original medium. If
`CompletePendingTransition` then changes the medium, it reports the new medium
at the same address without reacquiring occupancy.

An unavailable graph generation preserves the previous value for retry. A
definitive position with no physical/effective navigation cell clears it once.
This notification reports committed navigation metadata only; hosts own any
gameplay effects.

## Committed motion and locomotion state

The base `LateSimulate()` implementation derives `Velocity` from the committed
position change divided by the context's fixed `DeltaTime`. `Speed` is that
velocity's magnitude, and `Acceleration` is the change from the previous
velocity divided by the same timestep. These describe the resulting controller
motion, not the requested steering heading or desired speed.

`Motor.Handler.Move.FrameVelocity` serves a different purpose: it is the motor's
working locomotion velocity. Finalization starts it from the accepted
displacement, then can adjust it for platform velocity transfer or a ceiling
hit. It is therefore not an interchangeable alias for `Navigator.Velocity`.

For a spatial actor, queue a lift or push with `AddPositionDelta`. Use
`AddLocomotionDisplacement` for the motor contribution. If a custom adapter
resolves both together, call `CommitResolvedMotion` from its commit override
with the accepted root position, external displacement and
[rotation](#resolve-a-spatial-turn). This lets a rider keep a
[blocked jump](NavMotor.md#retry-a-blocked-jump) even when the platform moves
up.

Measuring velocity this way is compatible with lockstep when every peer uses the
same authoritative positions, fixed timestep, and deterministic collision
results. It does not make a nondeterministic physics engine deterministic. Hosts
must report accepted simulation motion rather than an interpolated render
transform or a desired position that collisions prevented.

See [motion quantities and units](NavMotor.md#motion-quantities-and-units)
before adapting motor outputs to another physics model, and
[simulation versus visual smoothing](NavTurning.md#simulation-turning-versus-visual-smoothing)
when presenting fixed-step motion in an engine.

## Pending Transition

Guided movement approaches each selected waypoint, including the exact source of
an action. Navigator bounds the motor's controlled displacement when the frame
would cross that waypoint, avoiding overshoot and oscillation. Ground movement
follows the sampled support tangent; flight, swimming, and climbing approach in
three dimensions. Gravity, jumping, and platform carry stay independent. This is
a movement request, not a snap: the host must still resolve collisions, and a
blocked body does not acquire the action just because the requested pose reached
its source. Arrival tolerance does not skip this boundary.

`Navigator.PendingTransition` reads the instruction held by `NavSteering`. While
the action is pending, the movement direction stays at zero and the frame
request carries the authored locomotion hints. The producing lease waits at the
source action without sampling another ordinary leg.

Resolve the host action over as many frames as it takes. If ordinary
`Simulate()` just surfaced the instruction, finish that frame. On subsequent
steps [submit the held action](#submit-a-held-action) instead of the ordinary
step. This spatial example assumes a motor, one actor, and a host resolver that
updates its accepted contact and medium. In a shared physics world,
[resolve the whole batch](Gravitas.md#one-fixed-frame) before acceptance.

```csharp
if (nav.PendingTransition is { } action)
{
    var target = action.DestinationPosition
        + Vector3d.Up * nav.NavigationProfile.Shape.RootToFootOffsetY;
    var status = nav.Simulate(action, target);
    if (status == NavigationGuideStatus.Success)
    {
        ResolveActionFrame(nav, action);
        nav.LateSimulate();
        if (nav.FootPosition == action.DestinationPosition)
            HandleCompletion(nav.CompletePendingTransition(action));
    }
    else
        HandleFailedDeparture(status);
}
```

For a [motorless vehicle](#drive-a-vehicle-without-a-motor), call
`CompletePendingTransition(action, canOccupyExit: true)` after confirming the
landing. With a motor installed, use these checks.

| Exit   | What the actor needs                                        |
| ------ | ----------------------------------------------------------- |
| Solid  | Walkable support with the committed normal.                 |
| Gas    | Fly capability and an enabled Fly module with `CanFly`.     |
| Liquid | Swim capability and an enabled Water module with `CanSwim`. |

On success the guide advances once and adopts the destination medium. Completion
leaves the accepted pose and occupancy alone. See the
[clipped takeoff walkthrough](Transitions.md#guide-completion).

## Failure Semantics

- `InvalidEnd` keeps the same action pending. Finish any open frame, commit the
  correct landing or restore permission, then retry. Avoid replaying one-time
  effects.
- A mismatched, copied-from-another-lease, duplicate, or stale instruction does
  not advance the cursor.
- A relevant publication makes completion return `Stale`. The old action stays
  visible until the next public simulation/cancellation lifecycle releases it.
- Transient `CapacityExceeded` while validating a held action preserves it and
  zero guidance for retry.
- `StopMove()`, `Arrive()`, a new manual/guided request, load, reset, or
  disposal cancels the surfaced action and releases its guide.

Start a guided request in the actor's physical medium. While an action is held,
the physical medium may change before the route medium does. Ordinary repaths
retain the route medium until successful completion.

## Locomotion Hints

`TraversalTransitionLocomotionHints` are authored on definitions/rules and are
copied into the instruction.

- `RequestClimb` sets climb intent while pending.
- `PreserveClimbAfterCompletion` keeps climb intent after successful completion.

Hints do not perform the action. They only bridge the semantic instruction into
the built-in locomotion request flags.

## Manual Input

`ApplyInputTrekRequest(...)` cancels guided state and applies one ordinary frame
request. Manual movement can work without a navigation map. Guided map truth and
semantic actions are relevant only to `ApplyGuidedTrekRequest(...)`.

For a spatial double jump, set `MaxJumpCount` to 2. Send one request per fixed
frame. Once the host accepts the first jump, holding extends it without spending
the second launch. This fragment assumes an active Navigator with Jump installed
and permitted. Run the usual simulation and commit between calls.

```csharp
navigator.Motor!.Handler.Jump!
    .MaxJumpCount = 2;

// First frame
navigator.ApplyInputTrekRequest(
    isRequestingJump: true);

// Next frame, still holding
navigator.ApplyInputTrekRequest(
    isHoldingJump: true);

// Release
navigator.ApplyInputTrekRequest();
```

Press again during ascent to request the second launch. Check
`navigator.Motor!.Handler.JumpCount` after commit. A blocked launch leaves the
count unchanged. Replacing one enabled Jump module with another keeps the count
and an active [hold window](Gravity.md#jump-height-and-held-input). New height
settings apply on the next launch.

For a guided route, pass the initial flags to `ApplyGuidedTrekRequest`. Use
`ToggleGuidedJump(true)` on a new press and `ToggleGuidedJumpHold(true)` on each
held frame. Both inputs clear after the frame. A new manual request cancels the
route.

Both input methods accept `isRequestingControlledDescent`. For an already
falling agent whose required `FallLocomotion` is configured, this requests
fall-preserving controlled descent for the current intent without enabling
flight or ascent. Guided callers can update the active intent with
`ToggleGuidedControlledDescent(bool)`. The host still owns the request timing
and any damage or presentation response; see
[NavMotor](NavMotor.md#fall-preserving-controlled-descent) for the exact
fixed-frame admission and velocity rules.

## Traversal State

Hosts report state through methods such as:

- `SetGroundContact(...)`;
- `SetAirborne(...)`;
- `SetWaterContact(...)`;
- `SetTrekCondition(...)`;
- `ReplaceTrekCondition(...)`.

The concrete Navigator's `CheckTrekCondition()` remains the host integration
point. Keep physical state publication deterministic and consistent with any
completed instruction.

`SetGroundContact(...)` requires the sampled world-space support normal in
addition to the surface level. Use `Vector3d.Up` for flat ground and
`Vector3d.Zero` only when no normal was sampled. A `PlatformSnapshot` carries
moving-platform identity and transform independently; its `Transform.Up` is not
used as collision geometry.

When the accepted foot is attached to the current platform pose, an unchanged
platform adds zero displacement to that foot. Trailblazer keeps the exact
accepted point so a fixed-point transform round trip cannot introduce motion.

### Recognize a flight change in 3D

Send `isRequestingFlight: true` with `ApplyInputTrekRequest` each frame you want
to fly. The profile must allow Fly and the motor must admit the
[flight request](NavMotor.md#controlled-flight). After `Simulate()`,
`Motor.HasPendingFlight` tells you whether the current step uses flight
steering. Default facing already follows that decision.

In `CheckTrekCondition()`, report the resolved contact. Use `SetAirborne()` for
a clear takeoff or `SetGroundContact(...)` if the actor stayed on the floor.
Leave `updateMotorState` off during the step. Read `Motor.IsFlying` after
`LateSimulate()` to see the outcome.
[Gravitas](Gravitas.md#fly-clear-of-a-nearby-floor) can distinguish takeoff from
an external lift while the probe still reaches the floor.

### Grab a ledge in 3D

Grant `TraversalCapability.Climb` and bind the actor's
`Motor.Handler.Climb!.ClimbResolver`. For manual control, call
`ApplyInputTrekRequest(isRequestingClimb: true)` each step you want to hold.
Manual input ends guidance. For a pending guided action, use the transition's
`RequestClimb` hint instead.

After `Simulate()`, facing follows `Motor.HasPendingClimb`. Report contact at
the position the body actually reached and call `LateSimulate()`. Read
`Motor.IsClimbing` afterward.

The host
[checks clearance and renews the exit](NavMotor.md#retry-a-blocked-ledge). The
motor waits for support at that exact root position. A grip alone doesn't
complete a guided Climb instruction.

### Breach the surface in 3D

Let the host decide when the actor has cleared the pool. A liquid route alone
cannot establish contact. In this fragment, the actor starts with its root at
the waterline. The profile allows Jump and Swim and the motor has both Jump and
Water enabled.

```csharp
// Before preparing the first frame
navigator.SetWaterContact(
    surfaceLevel, updateMotorState: true);

// Once per press, before Simulate()
navigator.ApplyInputTrekRequest(
    isRequestingJump: true);
```

In `CheckTrekCondition()`, sample the accepted root. Call
`SetWaterContact(surfaceLevel)` while wet, `SetAirborne()` after a clear exit or
`SetGroundContact(...)` on a bank. Leave the motor update to commit.
[Gravitas](Gravitas.md#resolve-a-swimmer-under-a-ceiling) can do this with your
pool lookup.

A low ceiling might allow part of the rise while the actor still touches water.
`Navigator.Velocity` shows that travel. The motor keeps only the
[unassisted stroke](Gravity.md#liquid-and-buoyancy) for the next attempt. Use
`Motor.Events.OnStartWaterBreach` for takeoff effects. It fires once when the
motor accepts the exit. Re-entering water replenishes the jump allowance and a
running cooldown still has to finish.

## Heightmaps And Occupancy

Imagine a platform carries your actor from A into a full voxel B. Both
`Navigator` and `Navigator2D` keep the accepted pose, release their ticket in A
and warn that registration in B failed. If B has a published navigation cell,
you still get its entry event. Free a slot and commit the next fixed frame as
usual. Even at rest the actor acquires a ticket in B without a second entry
event. If a warning handler throws, the move still stands. Handle the exception
and advance to the next frame.

Use `LastCommittedCell` for navigation and check the physical voxel directly
when your gameplay rule needs a registration. In this fragment the host has
already resolved the destination voxel in the actor's world.

```csharp
bool registered = GridOccupantManager
    .TryGetOccupancyTicket(
        context.World, navigator,
        destination.WorldIndex,
        out var ticket);
```

- **Choosing a voxel.** Spatial movement samples the accepted root. Optional
  heightmap projection can change its Y and its ticket without changing graph
  connectivity. Planar movement uses the accepted map and layer, even where
  planes touch. A suppressed navigation cell can still have a physical ticket.
- **Missing evidence.** A known exit into empty space or a sparse hole releases
  the ticket. When planar publication is unavailable or spatial geometry is
  ambiguous, keep the previous cell sample for retry. Release the old ticket if
  the actor has left its physical bounds. Never infer entry from a ticket.
- **Sharing a voxel.** On entry the controller adopts an existing registration
  for that actor. If the host later removes and replaces it at the same address,
  the replacement belongs to the host. Moving away releases only the original
  ticket. Removing it without replacement lets the next commit reacquire it.
- **Teardown.** Planar reset and disposal release the controller's ticket.
  Spatial `Reset()` and a
  [load that changes identity](Serialization.md#transactional-load) retire all
  registrations for that actor in the world. Queue host writes until teardown
  finishes. Re-registering in a removal callback stops teardown with
  `InvalidOperationException`. Clear the replacement under the old ID before
  retrying.

Movement-group formation padding is the single world-unit
`TrailblazerWorldContextSettings.MovementGroupPadding` value. It is independent
of rectangular or hex grid metrics.

## Serialization

Navigator serialization uses populate-existing-instance semantics. It records
durable query destination/profile/policy/algorithm/budget/target-media intent,
but not a guide payload, cursor, or pending instruction. Load stages and
validates the complete record before mutating the shell, rebuilds the query
start from the restored foot position/current medium, clears transient action
state, silently rebuilds `LastCommittedCell` from the already restored world,
and reacquires guidance only on a later simulation frame. `LastCommittedCell`
and its callback are runtime-only and have no wire field.

Restore GridForge grids, maps, area policies, and overlays before loading or
resuming a guided Navigator. See [Serialization](Serialization.md).

## Related guides

- [NavSteering](NavSteering.md)
- [Pathing](Pathing.md)
- [Path guides](PathGuides.md)
- [Transitions](Transitions.md)
