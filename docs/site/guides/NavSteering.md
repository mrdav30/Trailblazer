# NavSteering

If your vehicle already has a controller, let Trailblazer choose the next leg
and keep control of movement yourself. Use `NavSteering2D` for a top-down circle
or side-view capsule and `NavSteering` for a spatial actor. Each actor needs its
own session. Neither requires a motor, a turning module or an occupancy ticket.
Register bodies with GridForge yourself if other actors need to discover them. A
host can also
[pair steering with a standalone motor](NavMotor.md#follow-a-guide-with-independent-modules).

For built-in occupancy with host propulsion,
[install steering without a motor](Navigator.md#choose-controller-modules). Use
`SelectHostDisplacement` during preparation. The controller already sampled the
guide, so read the current proposal there and avoid a second heading call.

For a complete controller, start a trek through [Navigator](Navigator.md) or
`Navigator2D`. They drive their installed steering sessions and publish
occupancy. To choose your own steering algorithm, acquire a
[guide lease](Pathing.md) instead.

## Reserve one actor ID

Each context reserves a nonempty ID per actor across all maps and modes.
Installed modules borrow the controller's reservation. Direct motor and turning
calls need none.

- Planar controllers and standalone steering reserve at construction and release
  on disposal. Spatial controllers reserve at `Setup` and release on `Reset`,
  even if steering is omitted.
- Supply a stable ID or pass null to generate one in setup order. Calling
  `context.Reset()` restarts the counter and skips live IDs. Exhausting the
  counter throws before it wraps. A different context has its own sequence.
- Standalone spatial steering takes its ID from `ISteer` when the trek starts
  and releases it when the trek ends. Call `StopMove()` before switching actors.
  Rebinding an active trek first checks the new world. A conflict leaves the
  original route intact.

## Find a nearby actor

For example, a cart waiting at a gate can look for nearby traffic before
its host decides whether to yield. It needs neither a route nor a ticket to
look. The other actor needs a live GridForge registration to be seen.

These calls use existing steering sessions and a range in world units.

```csharp
// Top-down, from the last accepted center.
ISteeringNeighbor2D? cart = planar.FindNearestNeighbor(Fixed64.Two);

// Spatial, from a host's accepted position.
ISteeringNeighbor? walker = spatial.FindNearestNeighbor(
    actor.Position, Fixed64.Two, actor.GlobalId);
```

Use the same calls on a controller's installed `Steering` module. Query
before anyone commits the next move. The result is a live body, so read its
position and velocity now. A null result cannot prove a path is clear.
Neither query changes the heading, reserves a cell or moves the actor.
To let the cart steer around traffic, [enable local steering](#movement-groups).

| Who can see whom? | What to register for a standalone actor |
| --- | --- |
| Top-down actors on the same accepted map and layer. Even connected sectors stay separate until both actors are on the same map. | Implement `ISteeringNeighbor2D`. Supply the actual `TopDownCell` address, world XZ center at the layer's embedding Y and planar velocity. |
| Spatial actors in the same world, including across resident grid boundaries. Walls and navigation overlays do not hide a nearby body. | Implement `ISteeringNeighbor`. Supply world position and velocity. |
| Side-view actors do not participate. | No neighbor registration is needed. |

Both Navigators already manage their own occupancy, even with steering
omitted. For a custom body, use the actor's ID and positive radius, register
with GridForge and maintain the ticket as the actor moves. Retire it before
reusing the ID. Keep getters side-effect free and registrations and accepted
poses stable through the entire preparation batch. A failed handoff or a
replaced controller ticket can leave a body invisible until it registers
again. The [controller's accepted motion](Navigator.md) still stands.

A resident scan can find the same body through several registrations.
Steering uses the distance measured by GridForge and checks a Navigator's
own ticket. An extra host registration cannot replace that ticket.

The range is exclusive. Use local ranges whose squares fit in `Fixed64`.
A negative range throws. Zero skips the scan. Both modes skip the caller and
centers whose squared distance is at most `Fixed64.Epsilon`. Equal squared
distances favor the lowest `GlobalId` in `Guid.CompareTo` order. Membership
in a movement group is independent of visibility.

## Drive a top-down vehicle

This console example publishes a small map with a blocked shortcut. The vehicle
aims while stopped, gets blocked once, then takes the corner. `Simulate` returns
an **absolute center** limited to the distance you allow this frame. Read
`PreparedHeading` before commit for the full vector toward the waypoint. Using
that vector as a movement target would bypass the limit.

```csharp
using System;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

using var context = TrailblazerWorldContext.CreateOwned();
context.SetFrameRate(16);
var grid = new GridConfiguration(new Vector3d(-1, 0, -1), new Vector3d(5, 1, 2));
if (!context.World.TryAddGrid(grid, out _))
    throw new InvalidOperationException();

var map = new NavigationMapBuilder("plane", grid)
    .SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One);
var open = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None,
    default, Fixed64.Zero, Fixed64.One, Fixed64.Two);
for (int x = 1; x <= 5; x++)
{
    if (x != 3)
        map.AddCell(new VoxelIndex(x, 1, 1), open);
    map.AddCell(new VoxelIndex(x, 1, 2), open);
}
var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("ground", 1),
    new[] { new NavigationAreaRule(true, Fixed64.Zero) });
if (!context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(policy, 1, 1)) ||
    !context.Pathing.Admit(new NavigationMapCommitOperation(
        new PreparedNavigationMap(map.Build(), 1), OverlayReplacementPolicy.Clear, 2, 1)))
    throw new InvalidOperationException();
context.Simulate();
context.LateSimulate();

var profile = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
    default, default, default, default, TraversalMedia.Solid, TraversalCapability.None);
using var steering = new NavSteering2D(context, "plane",
    Guid.Parse("ae79ca52-99e1-467c-90cb-aa55b4ede410"), At(Vector2d.Right), profile);
var goal = new NavigationCellAddress("plane", new VoxelIndex(3, 1, 2));
var budget = new NavigationWorkBudget(8192, 128, 128, 512, 512, 128, 128, 128, 1024, 4096, 0);
var status = steering.ApplyGuidedTrekRequest(goal, policy.Key, PathAlgorithm.AStar, budget);
if (status != NavigationGuideStatus.Success)
    throw new InvalidOperationException(status.ToString());

for (int frame = 0; frame < 11 && !steering.HasArrived; frame++)
{
    context.Simulate();
    var target = steering.Simulate(frame < 2 ? Fixed64.Zero : Fixed64.Quarter);
    Console.WriteLine($"Aim {steering.PreparedHeading}, request {target}");
    var accepted = frame == 2 ? steering.Pose.Center : target;
    steering.LateSimulate(At(accepted));
    if (frame == 2 && steering.LastStepOutcome != NavigationStepOutcome.Blocked)
        throw new InvalidOperationException("Expected the first moving step to be blocked.");
    context.LateSimulate();
}
if (!steering.HasArrived || steering.Pose.Center != Vector2d.Right * Fixed64.Two + Vector2d.Forward)
    throw new InvalidOperationException("Expected arrival at (2, 1).");

static NavigationMotionResult2D At(Vector2d center) =>
    new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
```

The first commit accepts the occupied start anchor. The next frame gives a
nonzero heading even at zero speed. The third commits the old center, so the
same proposal is available on retry. In a game, replace that choice with your
actual collision result. Commit once per prepared step, including at rest. If
resolution is cancelled, call `AbortStep()` and prepare again after the next
`Simulate()`. `CancelGuidance()` ends the trek.

## Replace a route

Suppose a vehicle is already moving when a player clicks a new destination. On
`NavSteering2D` or `Navigator2D`, submit the new trek between steps. Check the
**return value** for the new order and `GuidanceStatus` for the journey the
actor still owns.

- `Success` hands over immediately. `Pending` on scheduled submission means the
  queue accepted the new order. A later search failure belongs to it.
- If admission fails, the old journey keeps its cursor, group and outstanding
  work. Allow room for another ticket or lease during this handoff. A
  refused retreat can leave a one-way jump on the old route ready to run.
  If the old order must stop, call `CancelGuidance()` before submitting
  the retreat. Discard any old action instruction.
- Without a previous journey, a transient shortage can retry. A terminal refusal
  leaves the reason visible and no route to resume.

Spatial steering validates the query and vessel before replacing the trek.
Acquisition happens during heading updates. An accepted order can still fail to
find a path. To change a physical profile through a controller, use
`TryReplaceNavigationProfile`. A standalone host owns the physical change.
Create a new planar session for a new body profile, or submit a spatial query
matching the changed vessel.

To resume after loading,
[save the steering session](Serialization.md#standalone-steering-records) or its
owning Navigator. Continue to resolve and commit gravity, platform travel and
pushes while a scheduled guide is pending. A changed acquisition mode cannot
skip a connector check for an already adopted route.

## Read the result of a step

Separate **where the body moved** from **what the route permits next**. Read
`LastStepOutcome` on the planar session or either Navigator after commit. The
example above accepts the first two holds and blocks the third request. Aborting
a proposal preserves the previous outcome.

| Outcome     | Accepted position                                               |
| ----------- | --------------------------------------------------------------- |
| `None`      | No commit since initialization, reset or restore                |
| `Accepted`  | Exactly the requested point, including a deliberate hold        |
| `Blocked`   | Still at the origin after requesting movement                   |
| `Clipped`   | Strictly between the origin and target on the requested segment |
| `Deflected` | Outside that segment, including overshoot or motion in reverse  |

Check `PendingTransition` for work the host must perform and `HasArrived` for
planar arrival. A planar `GuidanceStatus` of `Pending` can mean waiting for a
guide, support or permission, or holding a leg at zero speed. A `Stale` guide
cannot advance even when the body accepted the target.

Suppose a walker is halfway between two cells when a door closes farther
along the route. Keep the order active. If the replacement guide starts
along the same corridor, the walker can keep going from inside its first
ordinary Solid segment on the same map. This works in Immediate and
Scheduled mode.

- Top-down and grounded side-view walkers can do this with A* and Flow,
  even with lookahead disabled. A clipped step counts.
- Spatial A* requires a level segment at the accepted foot height. Steering
  checks this before choosing a heading, even with zero waypoint tolerance.
  Spatial Flow samples the new field at the accepted foot.

The same check applies after [loading a walk](Serialization.md#resume-a-walk-between-anchors).
Restore the accepted pose and refresh side-view support. The opportunity
to continue belongs to that walker. Reissuing the order starts a new trek.

If the new route turns behind the walker, returning to the first anchor
can be the right move. A push off the segment or movement while waiting
can also require a checked return.

Imagine a cart leaving a corner when another cart nudges it sideways.
If top-down lookahead proposed that move, the old waypoint stays current.
When the push brought the cart closer to the next center on the same map,
steering first tests a straight step toward it and the rest of that leg.
A blocked route lets steering try the old waypoint with the remaining
work budget. Only an accepted position can advance the cursor. Changing
the recheck settings clears the pending retry.

A side-view stage has a finite track and a volume step needs its proved
sweep. If either rejects a
deflection with `InvalidStart`, request a new route from a valid position. The
[corner test](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Steering.cs)
compares a deflection, a clip, an abort and a retry.

## Follow a supported or airborne route

For [side-view travel](Navigator.md#side-view-navigator2d), call
`ApplySideViewGuidedTrekRequest` with a source and destination. Report walkable
support at the accepted pose. The host handles gravity and vertical motion. For
swimming, report water at the accepted pose on commit or use `RefreshSupport`
there. Wet contact lasts through the next fixed step. Supply `canFly` for
flight.

If a map edit interrupts a grounded step, keep the order active and
report the accepted support point on that frame. The session releases
the stale guide and checks the new route from that support. A bend or an
action can require a [return to a checked anchor](Navigator.md#side-view-navigator2d)
before continuing. A new Solid order between anchors can fail with
`InvalidStart`.

If a platform will move a side-view rider, pass `carried: true` to `Simulate`.
Supply the platform travel yourself. A live static floor route loses its source
when carried. A queued request can still return through a validated connector.
Even at zero speed, aiming back at the anchor requires a validation turn.

A standalone session compares the accepted center with its own proposal or the
instructed landing on an action step. An integrated controller uses the complete
motor request, including carry. To measure your own combined request, use
`MotionAcceptance.Classify(start, requested, accepted)`.

When `PendingTransition` appears, save that exact instruction. Call `Simulate`
before moving the body and `LateSimulate` with its actual pose on each
successful preparation. Call `CompletePendingTransition` only after landing.
`InvalidEnd` allows another attempt with the same instruction. A stale
instruction cannot advance a replacement route. See the
[side-view bend and landing tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Steering.cs).

## Drive a spatial actor

Create `new NavSteering(context)` and call
`steering.ApplyGuidedTrekRequest(query, vessel, medium)`. Your `ISteer` supplies
a stable nonempty ID, root position, navigation profile and motion. The profile
provides the body shape. Reuse a class instance to avoid boxing a struct on
every step. The start **foot** and medium must match the query. Supply the
latest accepted state to `Simulate` each fixed frame. The host limits and
resolves movement. If an external effect changes the medium outside an action,
start a new trek from that state.

If a wall stops the vehicle, the next sample should see zero velocity
even if the motor asked for full speed. Steering takes speed from accepted
velocity. A new `Navigator` starts with the velocity passed to `Setup` and
zero acceleration and stuck threshold, including after reuse.

To match the controller, update your host's writable state once at commit.
This fragment assumes `acceptedRoot` includes any push or platform travel.

```csharp
var velocity = (acceptedRoot - vessel.Position) * context.InvDeltaTime;
vessel.Acceleration = (velocity - vessel.Velocity) * context.InvDeltaTime;
vessel.StuckThresholdSpeed = steering.GetStuckThresholdSpeed(vessel.Acceleration);
vessel.Velocity = velocity;
vessel.Position = acceptedRoot;
```

### Check the next step

A heading tells you where to aim. It cannot tell you whether a shoulder will
clip a gatepost until you know how far the actor can move. After sampling an
ordinary heading, choose one way to prepare this frame's travel.

- **Host propulsion.** Call `steering.SuggestDisplacement(speed * context.DeltaTime)`
  for a world displacement from the sampled foot. At four frames per second,
  three units per second allows 0.75 units. If the corner is only 0.5 units
  ahead, the straight step ends at the corner.
- **Standalone motor.** Pass the same foot and heading to
  [SpatialMovement.Simulate](NavMotor.md#follow-a-guide-with-independent-modules).
  It checks the step after acceleration, speed limits and approach braking.
- **Navigator.** Call its usual `Simulate`. Guided motion gets the same checks
  before the host resolves it, including with the motor omitted.

If you take just the heading, use the static four-argument
`NavSteering.SuggestDisplacement` or call the motor directly with
`approachTarget: steering.ApproachTarget`, check the route yourself.
These lower-level calls can limit travel to the waypoint without a map.

Both top-down and spatial guidance test the moving body against published
navigation data. A blocked dodge can fall back to the original leg once.
The motor keeps the speed you selected and recalculates the straight step
from the accepted velocity. An exhausted allowance stops the check immediately.
A scheduled connector keeps its own validation turn and skips local shaping.

Spatial movement uses one `context.Settings.GuideSampleBudget` for the step,
including any continuation check and straight retry. This is separate from
acquiring and sampling the guide. Large bodies can span several voxel columns
even on a short step.
The [generated sector example](VolumeTraversal.md#generated-grid-example)
gives the controller the same larger allowance as the standalone Flow host.

Two walkers can share a route through a doorway. If one gets pushed
sideways, its next step might clip the frame even while the other walks
straight through. Each walker keeps its own progress and checks the
step from its last accepted foot.

On open rectangular ground, walkers on a single map can reuse a current
check that no other grid hides the floor cell. The check costs the same
number of probes. Each walker still checks its own body and the cells
under its shoulders. If the start map is known, steering tries it first.
A seam or a turn near a wall can require
a full trace with the remaining allowance. If a walker repeatedly reports
`BudgetExceeded`, check [grid bounds and priority](NavigationMaps.md#binding-named-registrations)
before raising `MaxCurrentNodeLookupProbes`.

A top-down dodge must also leave a clear line from the proposed center to
the selected waypoint. For example, a cart can clear a gatepost and still
end up on the wrong side of its corner. Allow up to three evaluated edges
for the bend, its continuation and a straight retry. All three share the
order's motion budget. Straight steps need just their own sweep.

For a spatial walker, the next check depends on the route.

- **A\*.** After checking a dodge, steering looks back toward the sampled
  waypoint for up to one body diameter. This catches a turn into a nearby
  gatepost even when the walker moves slowly. On a long simplified leg,
  the walker can still reach a post several steps later. If the straight
  step is blocked, watch `ApproachTarget`. It can move to a temporary
  [point on the route](#rejoining-a-walking-route) beside the walker.
  A physical veto alone doesn't trigger a return.
- **Flow.** The field checks that the proposed foot stays in the selected
  passage. A displaced walker can return to an anchor before moving on.
- **Direct travel.** While the accepted foot is within one body radius
  of the point that proved visibility, a Solid walker checks the turn
  back toward the goal for up to one diameter. This protects the first
  steps around a post. Each successful visibility recheck renews that
  point, including when you request a recheck every frame. A Scheduled
  walker starts at the foot that passed adoption, even if it moved while
  waiting. Farther along, every step still needs clearance. If the
  straight step fails geometrically, steering retires that leg. The next eligible sample
  requests guidance from the accepted foot without waiting for the periodic
  visibility slot. Scheduled actors still wait their turn. A collision veto
  alone leaves the route intact.

The dodge, turn check and any straight retry share the same spatial
sample budget. Read `NavSteering.LastMovementStatus` for a refusal. `BudgetExceeded`
means the proof ran out of work. `LocalRecoveryRequired` means the route
could not support the step. A stale sample needs a fresh heading. A successful
retry updates `TargetDirection` before automatic turning.

The host still resolves collisions and checks any replacement displacement.
Gravity, jumps, platform carry, slides and host-approved grips or mantles
remain physical decisions. A push can leave the actor outside navigable space.
Supply the actual result on the next sample and decide how to recover if the
body cannot rejoin. For example, Flow can point back from outside the map
while a checked step still needs navigable ground under the whole body.
The host chooses whether to reposition that actor. Use
`MotionAcceptance.Classify` on the three root positions to distinguish a
clipped step from a deflection.

When `Simulate` hands you an instruction, execute the action and update the
vessel. Call
`steering.CompletePendingTransition(instruction, vessel, medium, canOccupyExit)`
with the accepted medium and current support or flight/swim permission. Call
`StopMove()` before teardown. The
[spatial vehicle tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs)
show the full `ISteer` implementation, rejected motion and action retries.

The remaining sections describe spatial steering.

## Core State

Useful public observations include:

- `CurrentQuery`;
- `Destination`;
- `ShouldMove`;
- `HasLineOfSightPath`;
- `HasNavigationGuidance`;
- `AcquisitionMode`, `IsAwaitingGuidance`, and `LastAcquisitionStatus`;
- `IsAtDestination`;
- `IsStuck`;
- `PathRecheckCooldownFrames` and `PathRecheckPhase`;
- movement-group ID and tuning values;
- `Events`.

An active session owns at most one acquisition ticket, A* lease, or Flow lease.
Direct travel can remain guide-free while the exact same-medium route is
certified.

## Scheduled Acquisition And Moving Origins

Immediate acquisition remains the default. This host fragment assumes an
initialized Navigator and a published query matching its current foot,
profile and medium. Configure the mode once and issue the order once.

```csharp
navigator.Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
navigator.ApplyGuidedTrekRequest(query);

// Repeat this part once per fixed frame.
context.Simulate();
navigator.Simulate();
// Resolve motion after preparing every actor.
navigator.LateSimulate();
context.LateSimulate(); // Once, after every actor has committed.
```

Measure the first, middle and last walker to **commit a step**. Check how
much frame time remains when they move together. Tune
`NavigationSchedulingSettings` for the expected burst. A larger queue
alone leaves the work allowed per frame unchanged.

For example, 64 grounded side-view actors restarted a two-cell A* route
at 32 Hz. With room for all tickets, 64 operations and one endpoint
candidate per frame, half first moved by frame 65. Allowing eight
candidates brought that to frame 9. The [current defaults](Pathing.md#sizing-a-crowd)
allow 96 operations and 32 candidates.
Check the slowest actors and the cost of a full frame on your own maps.

If spatial walkers share a destination but face different travel costs,
compare [building a Flow field from a high-cost start](Pathing.md#starting-a-crowd-with-spatial-flow)
with letting the first walker that needs a guide set its extent.

For a planar controller, call
`navigator2D.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled)`
on the controller. A standalone steering session accepts the same
configuration directly in either dimension.

If the crowd fills the queue, [leave each order in place](Pathing.md#when-a-walker-has-to-wait).
Repeatedly replacing a spatial order gives up its place. A refused planar
replacement leaves the previous journey active. On a first planar order,
a temporary `CapacityExceeded` can leave the destination active for retry.

Both steering modules expose `IsAwaitingGuidance`. On a controller,
read it through `Steering`. Check `LastAcquisitionStatus` in 3D or
`GuidanceStatus` in 2D. If the current trek reports `CapacityExceeded`
while waiting, check for a full queue, held graph snapshots or guides
to release. If acquisition stopped with that status, check the descriptor,
endpoint, search, [direct ray](#direct-travel) and payload limits.
Returning another walker's lease cannot enlarge a fixed workspace.
A refused replacement reports its own status directly.

Top-down and side-view A* and Flow guides share the A* reader pool.
In Immediate mode the first search can still tell you the goal is
unreachable while the pool is full. If the route fits but has to wait
for a reader or enough free bytes, leave the order in place. Steering
checks the accepted start and available space each step. It searches
again when space opens, the start cell changes or the world changes.
If the search exhausts a fixed buffer or the route alone exceeds
`MaxAStarSinglePayloadBytes`, the order stops with `CapacityExceeded`
and `IsAwaitingGuidance` is false. For a large wave, use Scheduled to
spread the initial searches across frames.

Keep simulating and committing while `IsAwaitingGuidance` is true. Only new guided
heading is zero. Gravity, platform displacement, host collision/contact
correction, velocity, occupancy and committed-cell reporting continue. Waiting
neither arrives nor escalates stuck recovery. `CanMove = false` delays adoption;
it does not stop the context scheduler. Queue acceptance and ticket completion
are not usable guidance.

Direct adoption proves the current foot, Flow adoption samples it once, and
moved A* adoption proves a connector to the original lease's ordinary index-zero
anchor. That anchor is not necessarily the submitted query position. Every
subsequent connector heading needs a fresh addressed body/policy ray and a fair
operation turn from the same scheduler. Missing credit yields zero without
advancing or arriving. Old dependencies alone cannot prove a segment after
gravity, platforms, or steering move the host. The ray certifies guidance, not
the eventual combined local steering or physics trajectory; collision remains
host owned.

A `NavSteering` subclass can request a fresh route by setting
`_shouldRequestPathThisFrame` during ordinary guided travel. Steering
releases the previous lease before requesting its replacement in either
mode. Let steering handle map edits automatically to preserve progress
on a clear first segment.

If an overridden hook changes the foot, graph, world or lease after Flow's first
adoption sample, that heading waits without sampling again. The owned guide is
retained, and ordinary dependency validation and sampling resume on the next
context frame. An unrelated publication alone does not discard a valid route. A*
likewise checks the retained connector at the base direction-read boundary. If a
hook changes its proved foot or invalidates its dependencies, the heading waits
without another proof in that frame. A still-current shared route remains owned;
connector recovery resumes on a later charged turn.

Connector proof belongs only to its lease and is released when index zero
advances. It uses query work limits and the active A* byte ceiling, including
copied dependency arrays and metadata. Replacement drops the old proof before
reserving new storage; connector frames allocate proof storage. Relevant
publication/raw mutation gives zero heading before reproof/recovery. `TotalCost`
stays the original route cost, not the route plus connector cost. Actions remain
separate exact-completion steps.

Mode changes preserve adopted guidance and its connector proof/permit
obligation; they affect future acquisition. In-flight mode changes cancel and
defer restart until a later context frame. Stop, arrival, input, supersession,
accepted profile replacement, successful load, rebind, reset and teardown
release transient ownership. Rejected profile changes and failed staged loads
preserve it. Unsupported/full-query budget failures stop and notify rather than
retrying the same impossible work forever. A terminal invalid path raises
`OnInvalidPath` and then `OnStopMove`, leaving `IsAtDestination` false.
Retryable waiting keeps the trek pending. An unplanned actual-medium mismatch
needs explicit new host intent; exact authored action completion remains the
medium-change authority.

The scheduler rotates eligible owners, including recurring connectors, so stable
host order does not starve later owners or new adoptions. Tiny operation
allowances intentionally add waiting frames. Counts do not bound the elapsed
time of an atomic ray or allocation. See
[Pathing](Pathing.md#spreading-acquisition-across-fixed-frames) for fairness,
capacity and public request ownership.

## Per-Frame Heading

This C# fragment assumes a configured steering instance and `ISteer` host:

```csharp
Vector3d heading = steering.Simulate(
    vessel,
    out NavigationTransitionInstruction? pending);
```

The method:

1. validates the active query/guidance and host position;
2. tries a cost-neutral direct route only when the target admits the same
   medium;
3. acquires or validates the configured A*/Flow guide;
4. approaches the selected movement/action target;
5. applies group/avoidance shaping to ordinary movement;
6. returns zero while a semantic action is pending.

The lease owns the cursor. Both direct and installed sessions hold the
instruction in `NavSteering.PendingTransition`. The Navigator exposes the same
instruction and checks physical landing evidence.

Let the Navigator sample its own heading. During a prepared frame, a second
installed read or a change to trek, acquisition policy, visibility or group
membership throws. A nested call inside the heading calculation returns zero
without spending another proof. Queue new commands until the frame is committed
or aborted. `StopMove()` and `Arrive()` can still end the trek. Cancelling from
a traversal callback suppresses the old heading and action. If `OnStopMove`
starts a new guided trek while switching to manual input, that new trek keeps
its own rate and action flags.

## Direct Travel

Direct heading uses Trailblazer's internal graph navigation ray with the query's
exact start medium, profile, policy, and work budget. It is skipped when
reaching the target requires a medium change or the request has a positive
arrival radius. Those requests use a graph guide to preserve the required action
or select a reachable approach.

A walker can start a direct leg with one shoulder still in the previous
cell. For example, if you save halfway through an open doorway, the first
check after loading uses the accepted foot and checks the whole body
against both sides. A closed door, a missing floor or a new obstacle
can still block the leg. An existing overlap does not let a same-cell
target push through a different face.

The same rule applies when starting, restoring or continuing a direct
leg in Immediate or Scheduled mode. A walker already following an A*
or Flow guide has another option. It keeps that guide while straddling
a face and can take a shortcut on a later visibility check once its
footprint fits in one cell. This helps a crowd follow its waypoints
through a narrow gate.

A straight leg can pass near or through an [open four-cell corner](PathGuides.md#crossing-a-corner-on-an-open-floor).
The whole body must fit. A narrow walker can sometimes pass a blocked
side cell where a wider walker needs a detour.

Allow enough work for neighboring cells and for both legs if you request
a [formation offset](#check-what-the-route-guarantees). A long direct check
can cost more than following a shared guide. Choose a recheck interval
that suits how often the world changes.

A direct check can stop as soon as it proves the route is blocked. A clear
result must cover the entire leg. For example, if physics holds a walker
in place, its next check can reuse a clear result for the exact same start
and goal while the world, graph and query rules still match. Moving the
foot changes the leg. Reuse costs the same work budget, and each formation
offset still needs its own check. An active guide must remain independently
current.

In Immediate mode, a blocked or non-neutral initial direct route falls back to
ordinary guide acquisition in the same call. During a periodic check, a blocked
direct route does not discard an independently valid guide. If the agent was
already travelling directly, it leaves direct mode and retries acquisition on
the next heading call instead.

A long diagonal can touch more candidate cells than the direct check can
store. In Immediate and Scheduled modes, a walker with pathfinding enabled
can still take shorter steps along an A* or Flow guide. The same rule applies
if the walker moves while waiting and the new direct leg no longer fits.
A failed periodic shortcut leaves a current guide in place. Every proposed
step still needs clearance.

If all graph snapshots are busy, a Scheduled walker can retry after one
is released. If the data is stale, steering releases guidance, yields zero
heading and prepares a fresh request.

`CanPathfind = false` disables graph-guide acquisition; it does not disable
direct line-of-sight checks. Direct-only steering still applies the query's
profile, policy, medium, budget, and current published graph. It reports
`Unsupported` for a positive arrival radius. A new direct-only order checks its
own route immediately. It can finish on the accepted foot even when there is no
graph guide.

If the required direct check exceeds fixed storage, a direct-only trek
stops with `LastAcquisitionStatus` set to `CapacityExceeded`. Waiting
cannot enlarge that buffer. Enable pathfinding and issue a new order, or
size `RayWorkspaceCoveredAddressCapacity` and
`RayWorkspaceTraceIntervalCapacity` for the longest direct leg you need.

Allow enough trace work for the initial check. With `MaxTraceIntervals` set to
zero, Scheduled direct-first acquisition can end with `BudgetExceeded`.
Immediate graph-enabled steering can still try a graph guide if the optional
direct test runs out of work.

### When a clear route is physically blocked

A ray can see an open gate while another actor blocks the doorway. Keep
reporting the speed the body actually achieved. With `CanPathfind = false`, both
Immediate and Scheduled steering check for a stuck actor once the direct route
is usable. A successful request sets `LastAcquisitionStatus` to `Success`.
Waiting for a scheduled result does not count against the actor.

For example, at 32 Hz with automatic stopping enabled and a positive
`ISteer.StuckThresholdSpeed`, eight consecutive samples below the threshold
still give the actor a chance to move. Each of the next four slow samples
returns zero heading and requests a fresh ray from the accepted foot. These
retries do not wait for a periodic recheck slot. If the next usable sample is
still slow, steering raises `OnIsStuck`, then `OnStopMove`, without reporting
arrival. Send a new trek to restart a stopped actor.

Reaching the threshold during recovery resets the count. For a fixed
minimum, supply your own positive speed. Supply zero if the host decides
when to stop.

The [Navigator policy](#drive-a-spatial-actor) uses the last committed
change in velocity. A walker weaving through a crowd can turn sharply
enough to fall below that threshold while still gaining ground. Before
the first retry, `GetStuckThresholdSpeed` gives the walker a fresh window
if every step, including the latest commit, brought its foot closer to
the target for that step. At a bend the previous step counts against the
waypoint it was actually following. Rocking back and forth or undoing the
gains on the last step fails this check. Two successive stationary steps
still bring the automatic threshold back to zero.

## Periodic Line-Of-Sight Rechecks

Look at **which frames are slow** when a crowd of spatial walkers takes
the same order. Orders with an `ArrivalRadius` skip periodic direct checks.

- **The first frame.** Try [Scheduled acquisition](Pathing.md#spreading-acquisition-across-fixed-frames)
  to spread guide building. A recheck phase cannot move the initial check.
- **Every 16 frames during travel.** Walkers that set off together can all
  look for shortcuts at once. Give them stable slots before issuing the order.
  With 64 walkers numbered 0 through 63 and 16 slots, four are due per frame
  during uninterrupted travel. Each still checks every 16 frames.

Compare frame p99, the slowest frame and the last arrival on the same orders.
Scheduled walkers may already start far enough apart. Changing when a walker
spots a shortcut or a clear formation position can change its route and when
the crowd arrives. Use the same configuration on every peer.

`ConfigurePathRechecks(int intervalFrames, int? phase = null)` replaces the
complete periodic-recheck configuration atomically. `PathRecheckCooldownFrames`
and `PathRecheckPhase` are read-only observations. The default interval is 16
frames.

A null `phase` disables fixed-frame alignment and retains the established
completed-heading countdown: context-only frames and heading calls that return
before completion do not consume it. A nonpositive unphased interval
rechecks on each completed heading. An initial or recovery check already
counts for that heading, even if it detects stale data.

A non-null `phase` enables alignment to the bound context's fixed-frame clock.
The interval must then be positive and the phase must satisfy
`0 <= phase < intervalFrames`; phase zero is valid. After a periodic check, the
next slot is always strictly 1 through `intervalFrames` context frames later. If
steering cannot update at a due slot, it refreshes once at the next eligible
update and realigns. There is no background work or catch-up loop, and repeated
heading calls in one context frame do not repeat periodic work.

This host fragment assumes an initialized Navigator with a configured, non-null
steering controller and a stable, nonnegative host ordinal:

```csharp
const int pathRecheckIntervalFrames = 16;
int pathRecheckPhase = stableHostOrdinal % pathRecheckIntervalFrames;

navigator.Steering!.ConfigurePathRechecks(
    pathRecheckIntervalFrames,
    pathRecheckPhase);
```

Derive the ordinal from stable host identity or canonical simulation order. Do
not use runtime hashes, randomness, object construction order, or assign a new
phase every frame. Keep the normal fixed-step order described in the
[Navigator guide](Navigator.md#fixed-step-lifecycle).

Initial admission and required recovery keep their existing boundary and do not
wait for a configured phase. Replacing the configuration retains work that is
already due; applying identical values is a no-op. Stopping or starting a
session discards phased timing debt while retaining the configuration. At 32 Hz,
the default interval is one half-second between periodic opportunities; it is
the existing cadence, not a reduction from every-frame checks.

Phasing affects only periodic discovery that a direct route has opened or
closed. It does not defer guide freshness, held-action validation,
collision/occupancy work, or guide-acquisition scheduling. Stable phases can
spread ordinary periodic checks, but simultaneous request admission, resume,
publication, or profile changes can still create bursts. Balanced check counts
are not a universal frame-time ceiling.

## A* Guidance

For A*, steering reads `NavigationGuideStep` values. It heads toward an ordinary
step's position and can advance within `WaypointTolerance`. For a transition
step, it first approaches the exact source action position; only at that
position does it surface the instruction and hold zero guidance.

This preserves explicit in-cell point overrides. A transition is not published
early merely because its source cell has been reached.

### Rejoining a walking route

Imagine a push carries a walker past a corner into a side passage. A wall
now separates it from the old waypoint. Keep supplying the accepted pose
each frame. After a blocked straight step, spatial A* can steer sideways
onto the route and continue without walking back to the corner.

On a straight final leg along X or Z, a correction within one body
diameter can use the existing route and check each stride. For a blocked
correction or a bend, steering checks a return from the accepted foot and
the way ahead. It can use the next ordinary segment if the walker is
already past the bend. A waypoint remains an option when the shorter
return is blocked.

If a walker stops just short of a corner, heading straight to the waypoint
can clip the wall. On a level leg along X or Z, steering can aim partway
toward the corner to soften the turn. If the walker is up against the
wall, only a sideways step may be clear. Both options stay within one
body diameter of the start on each axis. Steering checks the approach
and the way to the waypoint before proposing either turn. Recovery cannot
skip an action or a change of medium.

Treat `ApproachTarget` as a steering aid. If physics clips the step,
report where the walker actually stopped. Only a confirmed return can
advance past the bend. Other actors keep their own progress on the guide.

The search shares one query allowance across candidates. Scheduled
walkers wait for a validation turn with `IsAwaitingGuidance` set.
A miss from valid ground or an exhausted search budget defers fresh
acquisition to a later sample. If the body is off the floor, the host
still decides how to restore support. A shortcut to the destination
releases the old guide as before.

## Flow Guidance

For Flow, steering samples with a finite `GuideSampleWorkBudget`. Ordinary
samples provide selected-edge headings and exact medium. A transition sample
approaches the source action position using the same-medium ray/rejoin
authority, then holds the exact instruction.

A Solid step can fit the floor and still leave the passage Flow selected.
Before submitting it, steering checks that Flow can read the proposed foot
without advancing the cursor. A push or loss of direct visibility can leave
the actor straddling a different opening, even several cells away. On the
next accepted sample, Flow can locate the covered cell and prove a short
return to its anchor in one recovery attempt. Follow the rejoin target
until Flow selects the next heading. Only an accepted sample can advance
the route or claim an action. Recovery cannot skip a selected
transition. A held action with a zero heading still needs completion.

## Completion And Cancellation

[Navigator](Navigator.md#pending-transition) checks the accepted landing and
current permissions first. A live action that fails this check returns
`InvalidEnd` and keeps the source route medium. Steering delegates completion to
the producing lease. Only the exact current instruction can advance it.

`StopMove()` and `Arrive()` release active guidance and notify the bound
Navigator so a surfaced pending action is cancelled too. A stale steering object
cannot cancel a later Navigator session because owner binding is identity
checked and removed during reset.

While a pending action is current:

- `CapacityExceeded` from transient graph-lease pressure keeps it held for
  retry;
- a stale publication prevents completion and cancels the hold on the next
  Navigator simulation;
- mismatch or duplicate completion does not move the cursor.

## Repath And Publication

Steering does not mutate the caller's original intent arbitrarily. An ordinary
repath updates the session start position while retaining the query's existing
`StartMedium`. Only successful completion of the exact pending instruction
changes the session start medium to its destination medium. The host must keep
its physical `TrekCondition` synchronized with that completed action.

Map, overlay, policy, seam, or GridForge changes can stale the active proof.
Relevant changes reacquire; unrelated changes can reuse the cached payload.

## Movement Groups

The cart can dodge the nearest [registered neighbor](#find-a-nearby-actor)
without joining a group. Top-down steering starts with all four weights at
zero. To enable avoidance alone on an existing standalone `NavSteering2D`
session, set its weights once and pass the cart's last **accepted velocity**
in world units per second when sampling the route.

```csharp
// Setup
planar.BehaviorWeights = new GroupBehaviorWeights { Avoidance = Fixed64.One };

// During the fixed step, with a quarter unit of travel available
Vector2d target = planar.Simulate(Fixed64.Quarter, acceptedVelocity);
```

Resolve that center and call `LateSimulate` with the accepted result as
[usual](#drive-a-top-down-vehicle). The distance-only overload skips local
forces. `PlanarMovement.Simulate` and `Navigator2D` supply velocity themselves,
including when the controller uses host propulsion. Set the same weights
on `navigator.Steering` when steering is installed.

Automatic planar adjustment applies to ordinary top-down Solid legs. A
stopped cart starts along the original leg, including after a blocked move.
Connectors, actions, swimming, flight and side-view steps keep their own
guidance. `PreparedHeading` includes any adjustment and retains the leg's
distance limit. `SelectGuidedSpeed` still receives the original leg vector.

### Choose the influences

Assign `GroupBehaviorWeights.Default` to use the spatial mix in either mode.
Assign `default` to disable all four influences while keeping formation targets.

| Weight | Spatial default | Effect |
| --- | --- | --- |
| `Separation` | 2 | Steer away from nearby group members. |
| `Alignment` | ½ | Follow their average direction of travel. |
| `Cohesion` | ⅕ | Steer toward their average position. |
| `Avoidance` | 1 | Dodge the nearest eligible body, including one outside the group. |

`GroupFactor` and `AvoidFactor` set the two search ranges in body radii.
Their defaults are 10 and 3. Zero disables that range independently. A
negative assignment throws `ArgumentOutOfRangeException` and preserves the
previous value. Spatial steering measures the full 3D distance and approach
but dodges horizontally. Top-down steering uses the actor's plane.

### Passing a close neighbor

Guided spatial and top-down movement uses accepted speed to tell when
the actor is moving. It measures the approach to the nearest neighbor
against the **route heading**. That keeps the last dodge from steering
the next one. A neighbor directly ahead has the strongest effect. A
neighbor behind you has at most a quarter of that influence at the same
distance, falling to zero directly behind you.

Overlap gives no more leverage than touching. Increase `Avoidance` for a
stronger bend. The step still has to make progress and pass clearance
checks. A different nearest neighbor can change the heading on the next
frame. Use host collision resolution if bodies must stay apart.

### Apply a manual adjustment once

Manual input is unchanged even with steering installed. To shape your own
input, sample once before committing any actor, then combine the returned
adjustment with your intended direction and choose the throttle yourself.
These calls need no route.

- **Top-down** — `planar.ComputeCombinedSteering(velocity, velocity.Magnitude)`.
  Side-view returns zero.
- **Spatial** — `spatial.ComputeCombinedSteering(position, velocity, velocity.Magnitude, radius, id)`.
  Supply the accepted world position and body radius. Zero radius gives no
  force. A negative radius throws even at rest.

Use accepted world velocity in both cases. Nonpositive speed suppresses all
forces. These raw samples use the velocity direction, can grow in overlap
and still respond to a body directly behind. Applying one to a guided step
would scan twice and add a second, potentially different adjustment.

### Choose distinct stations

| Order | What to use |
| --- | --- |
| Chase a moving target | Keep a shared objective. Update it when the host decides the target has moved enough. |
| March through a narrow gate | Keep a common goal beyond the gate. Allow ranks to compress and send each walker to its own post once clear. |
| Gather in an area | Use an arrival radius. Several actors can finish at the same point. |
| Staff a mine or hold a line | [Assign distinct stations](Navigator.md#assign-seven-stations-to-ten-workers) before choosing how to travel. |

`FormationPlacement` works without a controller or group. Build each
`FormationMember` from a map ID, accepted center or foot, the matching
profile, policy and current medium. Keep one dimension per batch.
The batch rejects mixed or uninitialized members before searching.
It checks the route using the supplied profile. The host still needs
the right locomotion and physical support to execute it.

Choose the search for the job. Start with A* to check many **different**
posts. A separate Flow field for each can fill the cache quickly.
For the march, spatial walkers heading to **one** objective can share a
Flow field. Each still needs its own accepted start, lease and progress.
Top-down walkers follow individual routes even with a common goal.

Keep member and station arrays in stable order. For ranks, pair the
front file with its intended posts first. For a narrow aisle, fill the far end first.
The batch copies both inputs. Keep the same index mapping in host code.

- **Choice.** Each member tries free stations in order. If none fits,
  the batch tries moving one earlier member to a free alternative. Both
  routes and footprints must fit before either assignment changes.
  Bodies may touch. A null index means this pass found no place for
  that member. Longer exchanges or a different order might still work.
  With equal footprints, an overlapping post stays blocked across
  exchanges. A route miss for one worker leaves the post open to others.
- **Geometry.** Top-down checks cell centers on the published plane.
  Spatial checks exact foot anchors, using zero resolution distance
  to skip off-center points even when their cell is reachable. It
  compares horizontal radii only where body heights overlap. A spatial
  walker must fit each portal. A top-down circle can draw clearance
  from [neighboring cells](Pathing.md#strict-top-down-placement).
  Use the same medium for the whole route. Side-view and action routes
  are outside this operation.
- **Pacing.** `Advance` checks pairs synchronously even if the later
  trek is Scheduled. Each pair can require a full search. Limit both
  checks per step and total attempts for the order. If many places
  are unreachable, stop and revise the list. A spatial check briefly
  needs a guide reader and can spend an extra ray checking the anchor.
  Its cache key differs from a later strict trek. Top-down checks use
  search workspace without retaining a guide.
- **Results.** Resume only on `Pending`. Read `Assignments` only on
  `Success`. A stale map, unavailable reader or exhausted query
  budget stops the batch. Restart from current poses and permissions
  after resolving the cause. If members move or change profile during
  the pass, discard their old batch.

Use the station index with standalone steering or either Navigator.
The final trek checks the approach from the current pose. For a single
batch with no competing orders, that may be all you need.

### Hold stations across orders

If two squads use the same mine, give them **one** `FormationReservations`
table in that world. Separate tables make independent decisions. Size it
for peak simultaneous claims, including replacements held before retiring
the old orders. Each check can scan the entire table. A claim covers
the worker's physical footprint at the station, even across map IDs or dimensions. It leaves
routes through that space open. Physics and actual vacancy remain host
decisions.

1. Pass the table as the last argument to `ForTopDown` or `ForSpatial`.
   Held places count against the pair limit but skip the route search.
   If a claim changes during a pending pass, restart on `Stale`.
2. On success, [claim each assigned place](Navigator.md#reserve-a-workers-place)
   in command order. A completed batch stays readable as claims change.
   `TryReserve` checks the current space and capacity again. If another
   squad got there first, keep the worker waiting and plan again from its
   accepted pose. Discard cancelled orders and their completed batches.
3. Keep the handle through group changes and arrival. Release it with
   `Dispose()` when the order ends or the worker leaves. Copies refer to
   one claim. Releasing an old copy cannot evict a new owner. Resetting
   or closing the world ends every claim. A pathing-only reset stops
   new claims from the old batch as soon as the reset is requested.
   Existing holders keep their places.
4. When the host confirms a vacancy, pass the remaining waiters in stable
   priority order and just that station. Skip cancelled orders. The first
   reachable worker wins, regardless of actor registration order.

`IsHeld` tells you whether your handle still holds the space. It cannot tell whether a route remains
legal. After a map edit, displacement or permission change, recheck travel
from the accepted pose. For the same body and post, keep the handle and
check the route without filtering out your own claim. Reassign if the
footprint or station changes. [Save the order and rebuild its claim](Serialization.md#formation-orders)
after loading.

### Keep the group current

For separation, alignment and cohesion, give actors active treks with the
same group ID, destination position and destination map ID. An omitted
spatial map matches only another omitted map. Register the bodies that other
actors should see. A body occupying multiple voxels contributes once. A
member with its own weights disabled can still influence its peers.

Prewarm **everyone** before the first group sample and after loading,
pausing or rejoining. Call `PrewarmMovementGroup()` on either Navigator
with steering installed or on standalone `NavSteering2D`. Standalone spatial
steering takes `PrewarmMovementGroup(vessel)`. Both actors need membership
from this frame or the previous one. Ordinary movement refreshes membership.
If you skip it, prewarm each frame. `ComputeCombinedSteering` never refreshes
an expired slot.

Within one context, prewarm and sample serially in a stable actor order.
Finish preparing everyone before committing any movement. Do not launch
another sample from a body getter.

One resident scan covers the largest active range. Zero weights skip discovery.
The scan reuses temporary storage that can grow for denser crowds. It
doesn't truncate the list to a fixed number of neighbors. GridForge can
refuse registration in a full voxel. Always check a host registration's
result and resolve physical contact independently.

### Check what the route guarantees

Moving a squad far from the world origin should leave its spacing intact.
For example, two walkers two units apart can aim one unit to either side
of their shared goal. The coordinator averages eligible positions before
rounding each coordinate to the nearest fixed-point value, with ties to
even. If a slot falls outside the coordinate range, that actor aims at
the shared goal instead of a point clamped to the edge of the world.

A compact group can still try its offsets when the shared goal lies
exactly at the edge of its current spread. This lets two walkers that
converged in a gate separate again. When the goal lies strictly inside
that spread or the group is too dispersed, the coordinator suggests
the common goal. A top-down actor keeps its chosen cell until it needs
a fallback or receives a new order.

To check spacing, add `MovementGroupPadding` to the average member radius. Each
member's squared distance from the center must be at most twice the member count
times that padded radius squared. For example, two walkers of radius 1 with the
default padding of ½ can each stand up to 3 units from the center. The
comparison includes the exact edge even when the squared distances exceed the
range of `Fixed64`.

When two walkers approach a narrow gate, a clear line to the shared goal
can still put a walker’s shoulder through a post if it aims off to one side.
Spatial steering checks the shared goal first. If that direct route is clear
and cost-neutral, it spends the remaining ray budget checking the walker’s
formation position from the same foot. A blocked, costly or unaffordable
offset keeps the shared goal. Stale evidence invalidates both checks.

Within one body radius of the current endpoint, spatial steering
prefers to finish the leg. This works in both directions. A walker
approaching its slot won't turn back just because the group now
suggests the shared goal. A walker about to reach the shared goal
won't turn back for a newly available slot either. The next check
still has to prove the goal and any preferred offset. The radius
doesn't count as arrival.

Farther out, a walker already moving directly compares the two routes
from its accepted foot. If the proposed change points sideways or back,
the walker skips a new slot that's farther away than the shared goal.
On the way to a slot, it gives the shared goal more weight. It keeps
the slot only if turning back would more than double the distance left.
For example, with one unit left to the slot, a goal two units behind
wins. At three units behind, the walker tries to finish at the slot.
Trying the slot still requires a clear route to the goal first and
enough budget left to check the slot.

Read `ApproachTarget` for the current leg. `CurrentQuery` keeps the requested
destination. During direct travel its start follows the last successful
visibility check. A new offset waits for the next check. Leaving a group
while heading to an offset requires a fresh leg. Several walkers can end up
at the same goal, so hosts still resolve collisions and spacing. A direct
check covers the chosen leg before any local forces or physical deflections.

Groups preserve each actor's arrival region, medium changes and actions.
In both modes, actors with an arrival radius can influence peers through
local forces. They keep their own region and stay out of the formation
center. Spatial groups use accepted **feet** for formation, even when two
actors have different root heights. Neighbor scans still use body positions.

On load, [restore the chosen target](Serialization.md#standalone-steering-records)
and prewarm before sampling. The first step needs fresh route evidence.
An actor can lose its preferred spot if the map has changed.

In both modes, if the adjusted heading would cancel the selected direction,
point sideways or send the actor backwards, guidance keeps the original
direction. Both [bounded movement paths](#check-the-next-step) also try
the straight step if a bend would leave the actor just as far away or
farther. A top-down cart goes straight when it can reach the waypoint
this frame. A safe step does not reserve a distinct arrival position.
Resolve collisions and commit the movement the host actually accepted.
See [sending a squad through a gate](Navigator.md#send-a-squad-through-a-gate)
for the difference between approaching together and finding room to stop.

## Common Mistakes

- Starting a guided query whose profile differs from the Navigator profile.
- Supplying a start medium that differs from the host's current frame medium.
- Treating zero heading as arrival without checking for a pending transition.
- Calling completion with a reconstructed instruction instead of the exact
  surfaced value.
- Keeping a stale lease/action after an affected publication.
- Forgetting that `StopMove()` is cancellation, while `Arrive()` also emits
  arrival semantics.

## Related guides

- [Pathing](Pathing.md)
- [Path guides](PathGuides.md)
- [Transitions](Transitions.md)
- [Navigator](Navigator.md)
- [Serialization](Serialization.md)
