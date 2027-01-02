# Pathing

Trailblazer uses one immutable `PathQuery` for both spatial A* and flow-field
search. The query is complete caller intent: no algorithm branch infers a
medium, geometry, policy, or unbounded work limit later.

## Query Contract

This C# fragment assumes the endpoints, profile, policy key, and finite budget
have already been created:

```csharp
var query = new PathQuery(
    new NavigationEndpoint(startFoot, mapId),
    new NavigationEndpoint(destinationFoot, mapId),
    profile,
    areaPolicyKey,
    new TraversalIntent(
        TraversalMedium.Liquid,
        TraversalMedia.Liquid | TraversalMedia.Gas),
    PathAlgorithm.AStar,
    budget,
    allowTransitions: true);
```

The fields are:

| Field                   | Meaning                                                                 |
| ----------------------- | ----------------------------------------------------------------------- |
| `Start`, `End`          | World-space foot endpoints, optional map filters, and resolution policy |
| `Agent`                 | Body shape, step/drop limits, allowed media, and capabilities           |
| `ArrivalRadius`         | Optional inclusive range for a reachable approach to `End`              |
| `AreaPolicy`            | Exact published policy ID and revision                                  |
| `Traversal.StartMedium` | Exact current Solid, Gas, or Liquid state                               |
| `Traversal.TargetMedia` | Nonempty requested target-medium mask                                   |
| `Algorithm`             | A* or Flow                                                              |
| `Budget`                | Finite deterministic work limits                                        |
| `AllowTransitions`      | Whether semantic actions may be considered                              |
| `FlowField`             | Flow-only integration options                                           |

`TargetMedia` must be a subset of `Agent.AllowedMedia`. `Unknown` is a runtime
sentinel and is invalid query intent.

## Endpoints

Pass `arrivalRadius` to `PathQuery` or to a planar route, guide, or trek request
to approach an interaction target. Null and zero keep the usual exact arrival at
the resolved endpoint. A positive radius lets A* and Flow choose a reachable,
clearance-valid endpoint within that inclusive distance. The target center may
be blocked. The request's destination map bounds endpoint selection when
specified. Travel can use other compatible published maps. Hosts sampling
spatial Flow guidance can check `NavigationFlowSample.IsGoalReached` for the
accepted foot, including when it differs from the selected terminal anchor.
Candidate discovery and route proof use the request's finite work budget.
Negative radii are invalid.

Spatial requests measure range from the requested foot position. Planar requests
use world X/Z distance from the destination cell center. For a side-view Solid
goal with authored support, the origin is the canonical capsule anchor above
that support. A planar candidate must admit the requested destination medium.

Choose how a `NavigationEndpoint` resolves.

- `EndpointResolutionPolicy.Strict` looks up the cell at the requested point.
- `EndpointResolutionPolicy.NearestNavigable` limits the distance to a
  navigable anchor.
- An optional stable map ID filters eligible maps.

A spatial guide can finish at the cell's foot anchor. For
[distinct stations](NavSteering.md#choose-distinct-stations), placement
checks that the anchor coincides with the requested foot.

For positive spatial arrival radii, the radius supplies the destination search
bounds and the destination map filter still applies. The start continues to use
its own resolution policy. If the approach must end on one map, supply its
ID on the destination. A [regional guide](MapPublication.md#cache-and-lease-effects)
can then survive an unrelated map edit when all its dependencies still hold.

Endpoint resolution evaluates physical presence, effective cell data, exact
medium, body clearance, capabilities, area policy, and bounded ray evidence.
Resolution does not make an impassable endpoint legal.

When transitions are enabled, the winning target address may admit every
qualifying medium in `TargetMedia`. When disabled, only the start medium is
eligible; if the target mask excludes it, the valid query returns `NoPath`.

### Strict top-down placement

Use `context.Pathing.ResolveTopDownEndpoint` to check a circle at an exact world
X/Z center before placing a top-down actor or choosing a destination. Pass the
published map ID, radius, area policy, traversal medium and capabilities, and a
`NavigationWorkBudget`. The map fixes the selected layer and world Y embedding.
Compatible published layers at the same embedding can supply neighboring
footprint coverage.

The center must belong to a cell in the named map. Every required cell under the
circle must be physically present and unblocked, admit the medium and
capabilities, and satisfy the area policy and radius clearance. Exact tangency
is allowed. Success returns the first admissible durable address in canonical
order for the current publication. `InvalidStart` means placement failed.
`Stale` means the policy or captured generations need to be refreshed. Placement
uses the existing lookup, endpoint candidate, and covered-voxel limits. Every
materialized top-down layer at the same embedding counts toward the layer
workspace and generation-validation work. The result is a snapshot address for
the exact requested center.

### Top-down leg clearance

Use `context.Pathing.ValidateTopDownLeg` to check the whole swept circle between
the centers of two ordinary neighboring cells. Pass the durable cell addresses
and the same radius, area policy, medium, and capabilities used for placement.
Both addresses must use their maps' selected layers at the same world Y
embedding. Rectangular legs follow a cardinal neighbor. Hex legs follow an
immediate hex neighbor. A leg can cross a map boundary where the neighbor
footprints match the source lattice exactly.

Every required cell under the sweep must pass the current physical and semantic
checks. Exact tangency is allowed. `Success` certifies the leg against the
current publication. `NoPath` reports unsupported adjacency or blocked coverage.
`InvalidStart` and `InvalidEnd` identify invalid addresses. An evaluated leg
uses one edge allowance plus lookup and covered-voxel work.

### Immediate top-down routes

Use `context.Pathing.FindTopDownRoute` with two durable addresses on compatible
published top-down layers at a shared embedding, a circle radius, an area
policy, a traversal medium and capabilities, an algorithm, and a work budget.
Supply a span of `NavigationCellAddress` values to receive the route. `Success`
writes the ordered addresses, including both endpoints, and returns their count
and the exact fixed-point cost. A failed query leaves the span untouched and
returns zero count and cost. `CapacityExceeded` can indicate insufficient output
space or unavailable query resources.

Both A* and Flow test stationary clearance at the endpoint centers and swept
clearance between neighbors. A map boundary requires matching neighbor
footprints on the same planar lattice. Each leg charges the outward-rounded
in-plane length plus the destination cell and area entry costs. The result is an
immediate snapshot of the current graph. Run a fresh query to account for
subsequent publication changes.

### Planar guides across media

For A* or Flow, use the `NavigationAgentProfile2D` overloads with explicit
`startMedium` and `endMedium` on `RequestTopDownGuide`, `RequestSideViewGuide`
or their scheduled counterparts. The profile must match the mode and permit both
media. `AllowedMedia` also bounds intermediate legs. A Solid-to-Solid route can
cross a pool if the profile permits Liquid and the map supplies both entry and
exit actions. The single-medium top-down overloads stay in the specified medium.
Side-view overloads without explicit media stay on Solid.

This fragment assumes a published side-view map, a profile permitting Solid and
Gas, and a [takeoff definition](Transitions.md#planar-actions).

```csharp
var status = context.Guides.RequestSideViewGuide(
    start, end, profile, policy.Key, TraversalMedium.Solid, TraversalMedium.Gas,
    PathAlgorithm.AStar, budget, out var acquired, allowTransitions: true);
if (status == NavigationGuideStatus.Success)
{
    using var guide = acquired;
    // Read and follow the guide here, keeping the lease alive through completion.
}
```

Ordinary steps keep their medium. Set `allowTransitions: true` to admit authored
actions. At the source, `TryAdvanceStep` returns `Pending`. Read the instruction
with `TryGetPendingTransition`, execute the action in the host, then pass the
exact token to `CompletePendingTransition` after accepting the destination pose.
Only successful completion changes `CurrentMedium`, even if both steps share an
address. A token from another lease or an already completed action returns
`Stale`. Each lease owns its cursor. A direct guide proves a route against the
map. [Navigator2D](Navigator.md) also checks the actor's capabilities and fresh
physical evidence.

### Retained top-down guides

Use `context.Guides.RequestTopDownGuide` with the same route inputs to lease the
selected center sequence. `TryGetCurrentStep` gives the current address and its
fixed-point world X/Z center. The cursor starts at the first center.
`TryAdvanceStep` moves it by one and stays at the destination once reached. The
host owns movement and decides when to advance. Each request owns an independent
cursor, and copies of a lease share that cursor and disposal.

Both algorithms' center sequences share the A* route-guide lease,
single-payload, and active-payload byte limits. A Flow request retains the route
selected for its start address. Dispose successful leases to release capacity. A
graph publication or raw GridWorld change makes the route stale. Read and
advance operations validate the snapshot before exposing a center or moving the
cursor.

Both endpoints of a [planar action](#planar-guides-across-media) must fit the
circle in their own media. The action charges its authored cost and the
destination entry costs.

### Immediate side-view guides

Call `context.Guides.RequestSideViewGuide` with two addresses, a SideView
profile, an area policy, a finite work budget, and either A* or Flow. Solid
endpoints resolve to the canonical upright capsule centers above
[support midpoints](NavigationMaps.md#side-view-support). Compatible maps at the
same embedding can supply support and headroom. Flow evaluates each
predecessor's forward leg so step-up and drop limits apply in the requested
direction.

For Gas or Liquid, specify the [endpoint media](#planar-guides-across-media).
The capsule center follows cell centers and can move vertically without support.
Every cell needed by the swept capsule must admit that medium and the profile's
radius, capabilities and area policy. Obstacles and intersecting support
segments still block travel.

Each successful `NavigationSideViewGuideLease` starts at the first capsule
center. Use `TryGetCurrentStep` to read it and `TryAdvanceStep` after accepting
that waypoint. Follow each waypoint in order. A step-up retains the lift before
the crossing. A drop retains the crossing before the descent. The bend's address
identifies the lower support owner and the capsule can be airborne at that
point. A valley retains a grounded bend owned by the left support in either
travel direction. Your host owns the actual motion. Advancing at the final
waypoint leaves the cursor there.

The cost sums the proved stage lengths rounded up to the fixed-point unit,
authored action costs, and the forward destination's cell and area entry costs.
Headroom adds no entry cost. The route describes one publication and raw world
snapshot. A change to either makes the lease stale. Dispose each successful
lease to return its shared route capacity.

Use [scheduled acquisition](#scheduled-side-view-routes) to spread search and
publication across fixed frames. Use
[Navigator2D](Navigator.md#following-a-side-view-guide) to coordinate accepted
motion through supported stages.

## Agent Profile

`NavigationAgentProfile` is immutable and includes:

- `KinematicBodyShape` radius, body height, and root-to-foot offset;
- maximum surface step up and drop down;
- allowed media;
- traversal capabilities such as Jump, Climb, Swim, Fly, and Teleport.

Grid metrics never substitute for agent geometry. A map cell or transition can
require capabilities, but possession of a capability does not invent an action;
the map must still author the corresponding edge or rule.

## Work Budget

`NavigationWorkBudget` bounds lookup probes, endpoint candidates, expanded
nodes, evaluated edges, connection legs, transition candidates and pairs, trace
intervals, covered-volume intervals, and simplification rays. Zero disables a
category.

Exhausting required query work returns `BudgetExceeded`. Running out of
fixed storage returns `CapacityExceeded`. Spatial A* can stop its optional
[shortcut search](PathGuides.md#going-around-a-wall) and keep the rest
of the selected route. Pass `maxSimplificationRays: 0` to the constructor
to skip that search. Steering still checks the proposed movement.

### Sizing concurrent acquisitions

The default **two search slots** let one A* search overlap one Flow search.
Spatial, top-down and side-view requests share these slots. For example,
a scheduled top-down A* search can stay in progress while a spatial caller
requests a Flow field. A second immediate A* request can return
`CapacityExceeded` until the first search releases its slot.

Use one slot when your host finishes each acquisition before starting the next.
Count a scheduled acquisition as in flight while it holds its working slot
across frames. Completed guide leases use the separate payload and lease limits.
A slot can handle a new acquisition while earlier guides stay checked out.

For example, 1,000 agents following one Flow field can use one search slot
if the host acquires guides serially. Allow a reader per live lease plus
room for pending reservations in that pool. Raising the payload byte ceiling
permits more data to be retained as needed.

Each slot reserves search workspaces and ray buffers when the context
attaches. Keep `NavigationQueryLimits.MaxConcurrentNavigationQueries` within
`MaxConcurrentSnapshotLeases` (eight by default). More than two search
slots can accommodate wider internal batches. Public requests still enter
one at a time per algorithm.

When replacing a world, budget for both contexts if their lifetimes overlap.
Dispose leases and controllers before the old context, then release references
to them. A host that keeps a disposed context reachable also keeps much of its
search storage alive.

## A* Versus Flow

Choose A* when one agent needs an ordered route. This C# fragment assumes a
valid A* query:

```csharp
NavigationGuideStatus status = context.Guides.RequestGuide(
    query,
    out NavigationGuideLease? guide);
```

Choose Flow when many agents share one destination and should sample selected
edges from their own current positions. This fragment assumes a valid Flow
query:

```csharp
NavigationGuideStatus status = context.Guides.RequestFlowField(
    query,
    out NavigationFlowFieldLease? field);
```

The query's `Algorithm` must match the request method. Both algorithms use the
same medium-state graph, edge evaluator, costs, dependencies, and transition
completion semantics.

## Spreading acquisition across fixed frames

`RequestGuide` and `RequestFlowField` are synchronous: they finish the complete
request before returning. Finite query budgets prevent endless work, but do not
make a large cold search cheap enough for a fixed frame. Use them during loading
or other host-owned work where that latency is acceptable.

For frame-spread acquisition, submit the same `PathQuery` with
`context.Guides.Schedule(query, out request)`. Acceptance returns `Pending` and
a disposable `NavigationGuideRequest`; a capacity or invalid-profile rejection
returns no request. `Simulate()` advances acquisition within shared frame
allowances after graph maintenance and before simulation hooks. The host
advances the context once per fixed frame.

This integration fragment assumes an existing context and valid A* `query`. Keep
the request alive between fixed frames:

```csharp
NavigationGuideStatus admission = context.Guides.Schedule(
    query, out NavigationGuideRequest? request);
if (admission != NavigationGuideStatus.Pending)
    Console.WriteLine($"Request not queued: {admission}");
```

After the host calls `context.Simulate()`, poll each request it owns. This
helper returns `true` when the host can stop polling and drop its request
reference.

```csharp
static bool TryFinishAStarRequest(NavigationGuideRequest request)
{
    if (request.Status == NavigationGuideStatus.Pending)
        return false;

    if (request.TryTakeGuide(out NavigationGuideLease? result))
    {
        using NavigationGuideLease guide = result!.Value;
        Console.WriteLine($"Route: {guide.StepCount} steps, cost {guide.TotalCost}");
        // A real host may transfer this lease to its guidance owner instead.
    }
    else
    {
        Console.WriteLine($"No transferable route: {request.Status}");
    }
    request.Dispose();
    return true;
}
```

For Flow, use a Flow query and `request.TryTakeFlowField(out field)`. Taking a
result revalidates it and transfers its lease exactly once. A wrong-family,
pending, failed or repeated take returns `false`; inspect `Status` for the
acquisition outcome. Successful transfer preserves `Success`. Dispose the
transferred lease normally. Disposing a pending request cancels it; disposing
any other request releases its unclaimed result without changing its completed
outcome. `Status` is a stored outcome, not a continuously running validation:
the take operation can change a previously successful result to `Stale`.

### Scheduled top-down routes

Use `context.Guides.ScheduleTopDownGuide` with the same center addresses,
profile inputs, policy, and total work budget as an immediate top-down request.
`Pending` returns a `NavigationTopDownGuideRequest`. Poll its status after each
context frame and use `TryTakeTopDownGuide` to transfer a successful lease once.
Dispose requests that no longer have a consumer.

### Scheduled side-view routes

For side-view routes, use `context.Guides.ScheduleSideViewGuide` with the same
addresses, media, capsule profile, policy, and total budget as the immediate
request. Poll the `NavigationSideViewGuideRequest` and transfer its result with
`TryTakeSideViewGuide`. Its retained waypoints and host motion contract match
the immediate guide.

### Planar scheduling rules

Planar acquisition uses the same FIFO and frame allowances as spatial A* and
Flow. It counts endpoint proofs, search, reconstruction, and payload copying
against those allowances. An atomic circle or capsule proof can overrun the
frame's lookup allowance within the query's total work budget. For side-view
publication, counting and emitting each route node takes one node and one lookup
step per pass. Emission writes a support's optional bend and anchor together.

Contiguous planar A* requests with identical route intent share a build. Both
modes require matching start, destination and allowed media. Side-view sharing
also requires an identical capsule profile.

Suppose two walkers use Flow to reach the same doorway. The nearer
walker asks first. Once its route is ready, it can start moving. The
farther walker can continue the search from the doorway outwards,
picking up where the first search stopped. Each gets a route from its
own start, with its own cursor and any jumps in travel order.

This works for compatible top-down or side-view orders with an exact
destination. Give each walker enough budget to find its route alone,
including both anchors of a side-view jump. Each start is checked before
sharing. A different start gets checked again when its turn to build
arrives. A graph publication or raw world change invalidates an active
result before transfer.

With a positive arrival radius, both algorithms can reuse the destination
check while offering a live route to compatible walkers on the same map.
Each walker still proves its own start and pays the full query budget for
the destination. Once Flow knows that a waiting walker starts elsewhere,
it can skip repeated offers of the wrong route. When that walker gets its
turn to build, it checks the region again and starts a fresh search.
If the map changes while walkers wait, the next builder proves the
destination on the new graph. Walkers can share that check again,
but each must still qualify from its own start on that graph.
With too little room for readers, the scheduler uses ordinary admission.

Top-down and side-view guides use active A* lease capacity for both
algorithms. They can share a live result within a cohort. Once the last
lease is released, there is no idle planar route for the next trip.
Collect results promptly. With every slot occupied by readers and the
shared result, the scheduler can spend more frames checking starts.
It can also restart a search if another query uses the workspace.

On a single planar layer, repeated A* and Flow searches can reuse
clearance and distance between neighboring cell centers in the same
search workspace. A cache hit charges the same lookup and coverage
work as the original sweep. Each order still computes its own entry
cost. A new publication, world edit or profile change can discard this
work. Supported side-view steps still check their ground.
Use Scheduled acquisition to spread large bursts across frames.

### Sharing a spatial destination

Suppose two walkers approach a plaza from opposite sides. Give each the
same named destination and arrival radius. The scheduler can scan the plaza
once and let each walker find its own cheapest reachable finish. They can
stop on different edges. Neither walker reserves a place.

When you test a rally, keep the first arrivals in the scene. Check
the distance between their bodies as well as how many reached the
region. Two walkers can finish at different points and still overlap.
A [movement group](NavSteering.md#movement-groups) can influence their
approach. The host decides how much space to leave between them.

The scheduler shares destination scans for A* and Flow orders on a single
visible Solid grid with transitions off. It keeps up to two scans for orders
already in the queue. Different starts are fine. Match the algorithm,
destination, body, traversal, policy and field settings. Every order needs
enough budget to scan the region on its own, even on a cache hit.

You can map just the walkable floor of a taller grid. Walkers can
share the scan even when the arrival radius reaches cells with no map
slot. A new slot could add a closer goal, so guides from a scan that
found a missing slot go stale on the next graph publication, even for
a distant edit. See [regional guide validity](MapPublication.md#cache-and-lease-effects).

Publication or a change in the underlying world discards the scans.
A scan can be too large to share. The first walker also needs enough
lookup credits left in one frame to save it. Other walkers can copy
the goals over several frames. Cancelling a different order mid-scan
leaves the completed scan available to the rest of the queue. Collect
results promptly. Several can become ready together.

### Ordering, capacity and latency

A* and Flow share one FIFO queue and one active search. When the scheduler
selects the oldest runnable request, it records which submissions already
exist. Consecutive compatible requests form a cohort. The first unrelated
pending request ends it. Later submissions cannot extend it.

**Collect each guide as soon as it's ready.** In a long queue the scheduler
can start the oldest build after finding one compatible follower. It resumes
the scan where it left off and offers the result to the remaining members.
The first walker can leave while others still wait for admission. A small
frame budget, a long search or a full lease pool can still delay delivery.

Submit and cancel in deterministic host order. Each admission observes its
acquired graph. A request submitted from a simulation hook first advances
on a later fixed frame. Large requests can delay unrelated work. There are
no worker threads. A direct ticket reports its own outcome. Only
[Scheduled steering](#when-a-walker-has-to-wait) manages retries for the host.

A* sharing requires the exact admitted request. Flow sharing requires the
complete destination payload key, including resolved destination, profile,
media, policy, budget and options; each origin is admitted independently. A
covered follower can finish before an earlier uncovered member of the same
cohort. Same-pass successes are published in submission order; uncovered members
build oldest-first before the next unrelated cohort. A follower coverage
miss does not start a search during fan-out, and no member enlarges the
original build's extent or total budget.

Spatial Flow must cover each walker's origin cost plus its
`ExtraIntegrationCost`. Suppose the field has settled all nodes through
cost 4 and the cheapest remaining node costs 5. A walker at cost 4
with a margin of ½ can reuse the field without expanding another node.
A walker that needs coverage through 5 requires the entire group at
cost 5, even if its own start already appears in the field.

The first walker can start moving as soon as its field is ready.
For both exact destinations and arrival radii, the scheduler can
continue the reverse search to reach a farther walker. It publishes a
new field and leaves earlier leases intact. Each walker still needs
enough query budget to reach its cost from scratch.

For example, two walkers can approach opposite sides of a doorway.
While the second waits, the scheduler can remember its start and
check it against each new field. If it needs a longer field, the
scheduler checks its start again and uses the full set of legal goals.
Each walker can finish on the side closest to its own approach.

A graph or world change ends reuse of that search. Another query using
the workspace or tight storage can also force a restart. Switching off
the reusable cache still allows a live cohort to continue a search.
[Planar Flow](#planar-scheduling-rules) returns an individual route
and starts a fresh search for a different origin with an arrival radius.

Every successful member has an independent lease, cursor, medium and pending
action. Ordinary A*/Flow cache hits and pinned followers certify their
independently admitted endpoints against the immutable payload's exact
dependency versions. Certification uses the query's lookup budget (and the
shared frame allowance when scheduled). Certified hits retain no additional
proof and preserve the warmed zero-allocation path. Extra endpoint dependencies
require a lease-local proof, checked on publication, transfer and use;
invalidating that proof does not invalidate an otherwise-current source payload.
The scheduler's temporary payload pin consumes ordinary active lease/byte
capacity, including for detached or nonreusable payloads; endpoint proof storage
is reserved before capture and charged under the same active-byte ceiling. A
source-slot transfer preserves its member's proof or replaces and releases the
old proof charge. Capturing a different replacement can temporarily require
capacity for both old and new proofs, returning `CapacityExceeded` when that
bounded storage cannot fit. If an extra lease slot cannot fit, the oldest
eligible member takes the original source slot and pinned fan-out ends.
Remaining members use ordinary bounded acquisition/capacity outcomes. Cancelling
one member does not cancel an already-started build while a frozen member is
still interested; cancelling the last interested member releases it.

For large waves, check both the Flow lease count and active byte limit.
The scheduler checks room for a worst-case field and proof per outstanding
reader, including the possible remaining members of the frozen queue.
It skips these optimizations under pressure. The check reserves no slots.
Saved admissions use a separate scratch allowance equal to
`MaxRetainedDescriptorBytes`. They never take space from new orders.

Queueing a request does not guarantee a lease. An Immediate call
can find the workspace busy or take the last free lease before a
scheduled result is ready. Budget for results waiting to be collected,
leases still in use and temporary pins. If space is tight, collect and
release finished work before submitting more. Handle `CapacityExceeded`
per request, even after successful queueing.

### When a walker has to wait

Give a Scheduled Navigator or standalone steering session its order once.
Keep stepping actors in your usual order. There are two places to wait.

- **No ticket yet.** Each waiting session keeps one place for its current
  order. The scheduler offers free tickets in turn at the start of a frame.
  An unclaimed offer expires. The next walker can go first next time.
  A direct ticket request can use spare room. It can still be refused.
- **No room for a guide.** A walker denied a temporary payload reservation
  keeps its ticket and releases the search workspace. Spatial Flow has its
  own reader pool. Both planar algorithms use the spatial A* pool. An
  admitted direct check or a search that fits can pass a blocked walker.
  The scheduler checks for room again within the operation allowance.
  A new Flow field can make a previously expensive order cheaper.

A waiting ticket still counts toward the request and descriptor limits.
For a single spatial goal, the scheduler can keep the admitted endpoints
and remaining work budget within the existing proof allowance. It checks
the graph and raw world before reuse. Planar starts and goal regions get
checked again. Adoption still checks the walker's current position.

Release unused guides and collect completed tickets promptly. If you
hold the only lease, or refill it before every Scheduled opportunity,
the walker can stay blocked. A queue full of retained tickets also
prevents another search from entering. Increasing the operation limit
cannot free a lease.

### Starting a crowd with spatial Flow

Give each walker its own order in stable actor order. A
[movement group](NavSteering.md#movement-groups) can shape the trip.
Walkers can share a field with or without a group. A Scheduled Navigator
can use a clear direct route to an eligible exact destination without
building a field. Its visibility check still needs queue capacity.

This host method assumes initialized spatial Navigators with steering
and motors. Set each walker's
`Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled)`
once. For a rally or a new target, build one Flow query per walker
from its current `FootPosition`, profile and traversal settings. Pass an
empty span on ordinary frames so the current orders can progress.

```csharp
static void Step(TrailblazerWorldContext world, Navigator[] walkers,
    ReadOnlySpan<PathQuery> orders, int groupId = -1)
{
    if (!orders.IsEmpty && orders.Length != walkers.Length)
        throw new ArgumentException("Supply one order per walker.", nameof(orders));

    for (int i = 0; i < orders.Length; i++)
        walkers[i].ApplyGuidedTrekRequest(orders[i], TrekSpeed.Fast, groupId: groupId);

    world.Simulate();
    foreach (var walker in walkers) walker.Simulate();
    // This host accepts all proposed motion.
    foreach (var walker in walkers) walker.LateSimulate();
    world.LateSimulate();
}
```

With [Gravitas](Gravitas.md), resolve the shared world once between
preparing and committing motion. Navigators own their requests and
leases. Call `Reset()` on each spatial Navigator before disposing its
context.

If you [own the tickets](#spreading-acquisition-across-fixed-frames),
poll each one and use ready fields while others wait. On retarget,
dispose superseded tickets and any transferred leases you no longer use.

#### When orders keep arriving

If a second wave stalls, check who still holds a guide. Eight walkers
can share one field and still occupy eight leases. Increasing queue
length lets more requests wait. It cannot free a place on that field.

For a host that [owns the tickets](#spreading-acquisition-across-fixed-frames),
keep one current order per actor and poll every accepted ticket each
frame. If the queue fills, remember the next actor to try. Restarting
at the first actor every frame can keep the last actor out indefinitely.

For example, if you budget eight Flow leases for this group, count each
outstanding Flow request and each transferred lease once. At eight, wait for a release
before submitting another. Transfer moves a request into the live count.
It doesn't free a place. Leave room for other callers, pins and proof
bytes when sharing the world. This pacing rule can't reserve capacity.

A refused submission has no ticket. An accepted request can also finish
with `CapacityExceeded`. Dispose it before deciding whether to retry.
Check that the request fits the world's limits even when idle. Waiting
for a new guide while holding the only lease can prevent your own progress.

For a chasing Navigator, let the current order run between target updates.
Choose a fixed simulation cadence for changes that can wait. Handle an
urgent [stop or retreat](NavSteering.md#replace-a-route) immediately.

#### When to build a covering field first

Decide how quickly you need the crowd to start moving. Count how many
walkers have taken a guided step after a few frames. Time the first
walker and the middle of the crowd separately. A single early departure
can hide a long wait for everyone else.

When the first walker who needs a field is close to the goal, the field
may stop short of the rest of the crowd. Each uncovered start can require
a larger field. Even a cache hit can wait behind these builds. A larger
first field can take longer to build and still get more walkers moving
sooner. Compare [frame budgets](#shared-frame-allowances) on your
map before choosing an order.

When you know a start with a high **route cost** to the goal, try building
from there first. Walls and terrain can make a nearby start expensive.
If you own the leases, record `OriginIntegrationCost` before disposing
each one and compare the costs when planning the next trip.
Match the crowd's destination, arrival radius, profile, traversal and
transition rules, policy, budget and Flow options. You have two ways
to keep actor order intact.

- During loading, call `context.Guides.RequestFlowField` and dispose the
  returned lease after use. The entire build runs in that call.
- During play, call `context.Guides.Schedule` with that Flow query before
  the Navigators queue their requests. Budget an extra ticket and lease.
  Poll and dispose the ticket when it finishes. If you take the field,
  dispose the lease too. The public request asks for a field even when
  a Navigator could go straight to the goal.

Walkers in the same frozen cohort can share the live field even with
zero cache entries. A later cohort needs the field to remain current
and cached. Each walker still proves its own endpoints.

If one build serves the crowd but the last walker still waits, check
the [allowance for endpoint checks](#shared-frame-allowances).
Compare first movement, last arrival and peak frame cost with ordinary
scheduling. An extra build can delay the first walker, especially if
most could travel directly. When many start together, local steering
can get busier.

`ExtraIntegrationCost` asks for more coverage beyond **each** origin.
Adding one unit to every query also raises what each follower needs by
one unit. A complete field can help on a small map, but filling a large
map can exhaust the query budget. Planar Flow follows a selected route
and has [different sharing rules](#planar-scheduling-rules).

### Reusing a route on the next trip

Dispose each lease when its walker finishes. A worker can repeat the
same depot run hundreds of frames later and still find the route in
the spatial cache. Each checkout gets its own progress and checks that
the route and endpoints are still valid.

Count the **distinct orders between trips**. A* needs the same query
and resolved endpoints. The return journey is a separate order.
A Flow field can serve several starts within its coverage, but moving
the destination even within one cell can require a new field.
A busy chase can displace a depot route in a few frames.

`NavigationQueryLimits.Default` allows 128 reusable entries per spatial
algorithm, up to 16 MiB for A* and 32 MiB for Flow. When a new result
needs room, the cache evicts the least recently used entries first.
Eviction alone leaves an outstanding lease usable. A
[world change](#stale-requests-and-reset) can invalidate it.

A thousand live readers can share one field. A thousand different
A* starts can need a thousand entries. With room for only the last 128,
repeating the starts in the same order can evict each route before its
next use. Check the entry and byte limits before raising reader capacity.

Set `maxAStarCacheEntries` or `maxFlowCacheEntries` to zero when
constructing the limits to disable retention for that algorithm.
Eligible Scheduled requests can still share a build in the same cohort.

### Sizing a crowd

Start with `TrailblazerWorldContext.CreateOwned()` for a group of 64.
Size each limit for the job it does.

| Resource | Default | What uses it |
| --- | --- | --- |
| Scheduled requests | 65 tickets, 128 KiB of descriptors | Orders waiting, building or ready to collect. A replacement may need a ticket before the old one is released. Long map and policy IDs cost more bytes. |
| Search workspaces | 2 concurrent queries | One A* and one Flow search can overlap. Completed guides release their workspaces. |
| Active guides | 128 places and 80 MiB per pool | A walker reading a route, a reservation or a pin holding a shared result. Spatial Flow has one pool. Spatial A* and both planar algorithms share the other. |
| Graph snapshots | 8 concurrent checkouts | Queries and readers sampling at the same instant. Each walker keeps its own progress. Spatial Flow reuses temporary recovery buffers after each sample. |

The extra places are available to any caller. Nothing reserves the last
ticket for a replacement. The byte limits bound active data and do not
allocate that much memory at startup. The [reusable cache](#reusing-a-route-on-the-next-trip)
has its own limits.

For a larger crowd, try increasing **readers first**. For example, 1,000
walkers following a few fields can keep 1,000 leases long after their
tickets have been collected. A shorter queue can get the next walkers
moving sooner because fewer starts need checking in the first wave.
Leave room for a shared field while its readers collect their results.
For large or transition-heavy searches, Flow checks that the whole wave
could fit before reusing a search. If it cannot, more searches may run
even when the finished guides look small.

For example, 1,000 walkers approached one opening in a wall on
a 44 × 40 floor at 32 Hz, with local forces off. The walker nearest the
opening went first. With the defaults, one walker moved on frame 16,
257 had moved by frame 512 and the last started on 1,372. With the
settings below, the first still moved on 16 and everyone had moved by
300. The queue stayed at 65.

**If only one walker gets going**, time the second walker too. Here it
waited until frame 170. The first field covered just one start and Flow
needed another 35,479 edge checks to reach the distant walker next in
line. With the same orders, changing only the scheduling argument below
to `new NavigationSchedulingSettings(edgeStepLimit: 1_024)` moved the
first two on frames 6 and 56. By frame 64, 103 had moved instead of one.
This spends more time on search in the early frames. Measure the
[shared frame cost](#shared-frame-allowances) with your other requests.

If you have little time to spare per frame and can choose the order,
try a small opening wave. For Scheduled Navigators, **the first
`Simulate()` calls queue the requests**. Changing only the order of
`ApplyGuidedTrekRequest` calls has no effect here.

After the nearest walker, simulate someone near the far edge of the
opening group, then their closer neighbors. Include a distant walker
in that first batch so Flow can continue the search for the rest.
Here that got 64 moving by frame 64 at the original allowances.
Filling every ticket with nearby starts forced a fresh search for
the next wave. Keep the original order when it carries gameplay priority.

<details>
<summary>Example showing how to size a world for 1,000 readers</summary>

This host helper sizes readers separately from the searches in flight.
It keeps the standard workspace sizes and batch limits.
The example uses short IDs and a separate allowance for 65 tickets.
Validate both active pools against your routes, especially if each
walker has a different destination.

```csharp
static TrailblazerWorldContextSettings SizeForCrowd(
    int readersPerPool, long activeBytesPerPool, NavigationSchedulingSettings scheduling,
    int? concurrentQueries = null)
{
    var d = TrailblazerWorldContextSettings.Default;
    var q = d.QueryLimits;
    var limits = new NavigationQueryLimits(
        q.MaxBatchItems, q.MaxBatchDescriptorBytes, concurrentQueries ?? q.MaxConcurrentNavigationQueries,
        q.AStarWorkspaceMapCapacity, q.AStarWorkspaceEndpointPageCapacity,
        q.AStarWorkspaceComponentCapacity, q.AStarWorkspaceNodeCapacity,
        q.MaxAStarCacheEntries, q.MaxAStarReusablePayloadBytes, q.MaxAStarSinglePayloadBytes,
        activeBytesPerPool, readersPerPool,
        q.FlowWorkspaceMapCapacity, q.FlowWorkspaceEndpointPageCapacity,
        q.FlowWorkspaceComponentCapacity, q.FlowWorkspaceNodeCapacity,
        q.RayWorkspaceCoveredAddressCapacity, q.RayWorkspaceTraceIntervalCapacity,
        q.AStarWorkspaceGuidePointCapacity, q.MaxFlowCacheEntries,
        q.MaxFlowReusablePayloadBytes, q.MaxFlowSinglePayloadBytes,
        activeBytesPerPool, readersPerPool);

    return new TrailblazerWorldContextSettings(
        d.OperationLimits, d.MaintenanceBudget, d.GuideSampleBudget, d.MovementGroupPadding,
        d.MaxIngressEntries, d.MaxIngressBytes, d.MaxActiveSnapshots, d.MaxActiveSnapshotBytes,
        d.MaxRetiredSnapshots, d.MaxRetiredSnapshotBytes, d.MaxPersistentGraphPages,
        d.MaxDynamicCellSlotsPerMap, d.MaxDynamicCellSlots, d.NavigationAreaCount,
        d.MaxAreaPolicies, d.MaxAreaRulesPerPolicy, d.MaxAreaRules, d.MaxConcurrentSnapshotLeases,
        limits, scheduling);
}

var settings = SizeForCrowd(
    readersPerPool: 1_008,
    activeBytesPerPool: 96L * 1024 * 1024,
    scheduling: NavigationSchedulingSettings.Default);
using var world = TrailblazerWorldContext.CreateOwned(settings: settings);
```

</details>

### Shared frame allowances

`NavigationSchedulingSettings` separates shared per-frame counted-work
allowances from `PathQuery.Budget`, which remains the total-query limit.
Configure it through the `scheduling` argument of
`TrailblazerWorldContextSettings`. Retained request count and logical descriptor
bytes include queued, active and capacity-blocked tickets, plus completed results awaiting
collection. Take or dispose completed requests promptly. Unclaimed results
can exhaust capacity even when no search is running.

Lookup, endpoint-candidate, node, edge and connection credits are shared across
all phases, requests and algorithms in a frame; they are never refilled by a
phase change or cache hit. Node credits include reused Flow-record clearing,
reconstruction, replay and payload copying, not just search expansions. Several
requests can complete in one frame when the remaining allowances permit.

Spatial Flow skips two passes over the field when the order disallows
transitions. It can also check whether the rows are already in cost order
as it copies them. With a tight lookup budget it goes straight to sorting
so an unsuccessful check cannot exhaust the request. A single order can
therefore finish earlier. Poll for completion each frame.

Spatial A* can finish a guide in the same frame that it spends its last
simplification ray. It skips the action scan when the selected route
has no transitions. When a straight ray hits a wall, finding a useful
bend can take several frames. Each probe of the selected route costs
one node credit and resumes where it left off. A candidate still costs
a ray to verify. If the remaining points are already in place, A*
can start collecting dependencies immediately. Moving points after a
shortcut and copying them into the published guide still cost node
credits. Poll after each fixed step, even with a small ray allowance.

If a crowd starts together and spends more time avoiding neighbors,
try lowering `edgeStepLimit` in `NavigationSchedulingSettings`. For
example, compare 128 with the default 256 on the same orders. This
spreads search work across frames and can delay other requests in the
shared queue. It does not cap the number of walkers that start together.
Measure the last arrival and the busiest frames as well as total CPU
time. A lower limit can improve one and worsen another.

Try the same orders twice in a stable world. If even the second burst
waits, check `EndpointCandidateStepLimit`. The default allows 32
candidates per frame. A cached guide still needs endpoint checks.
At two checks per exact order, 64 orders need at least four frames
just for endpoints. For a [shared region](#sharing-a-spatial-destination),
the scheduler counts new candidates and uses lookup credits to copy
spatial results. A spatial scan can pause before its next candidate or
finish checking empty hex addresses after its last one. Neither pause
alone exhausts a query budget.

`OperationStepLimit` (default 96) separately caps admission offers, capacity
probes, FIFO inspection and activation, cohort formation, follower admission
and checkout, search and publication
operations, including cache-hit completion. Scanning retains its place across
frames. Completed, unclaimed tickets cannot force an endless prefix rescan. A
pending operation with no counted or phase progress yields until the next frame.

If many guides are already cached and walkers still start in bursts,
try lowering `operationStepLimit` from 96 to 48 with the same orders.
If shared spatial goals account for most of the work, try reducing
`lookupStepLimit` separately. It also affects searches and can prevent
a scan from being saved if you set it too low. Check when
the first and last walkers move, and put an unrelated order behind
the crowd to see how long it waits. The scheduler can spend a whole
frame grouping compatible requests. Matching the limit to the crowd
size can delay the first guide even when a smaller limit starts work
sooner.

For example, one A* search can spend the entire edge allowance in one
operation. A second attempt finds no edges left and yields. Raising the
operation limit won't help that queue. Try increasing `EdgeStepLimit` alone
and measure both the last actor's wait and the cost of the busiest frames.
Once node work fills the frame, more edges may buy no time. For crowds
heading to one destination, also compare Flow when the origins can share
a field. If spikes repeat after spatial walkers have their guides,
look at [periodic visibility checks](NavSteering.md#periodic-line-of-sight-rechecks)
before adjusting search budgets.

An active scheduled request holds the existing algorithm gate and graph lease.
Synchronous acquisition of that algorithm can therefore return
`CapacityExceeded`. Graph snapshot retention limits still apply. The scheduler
does not bypass these ceilings to make progress.

### Navigator adoption and validation

Navigator steering defaults to `NavigationAcquisitionMode.Immediate`. Use
`navigator2D.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled)`
in 2D or `navigator.Steering!.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled)`
in 3D.
Both A* and Flow then queue mandatory initial/recovery acquisition, including
the initial direct-heading check; public `Guides.Schedule` still returns graph
leases. `IsAwaitingGuidance` reports waiting intent and `LastAcquisitionStatus`
reports the latest attempted acquisition/adoption outcome. Waiting supplies zero
new guided heading, but hosts must continue motor/contact and `LateSimulate`
processing. Changing policy cancels pending acquisition and defers restart until
a later context frame; it preserves already usable guidance. The mode is durable
save data, while tickets, samples, validation turns and queue position are not.

Adoption uses current-foot validation: direct results are reproved and Flow
results are sampled once for that heading call. Moved-foot A* results require a
bounded, addressed connector to the lease's exact ordinary index-zero anchor
(which may differ from the submitted start position). Every connector heading
reproves the actual foot-to-anchor segment, using the ordinary query budget for
Solid, Gas or Liquid and one fair validation turn. No turn means zero new
heading and no cursor, arrival or stuck progress; repeated same-frame calls do
not repeat this work. Transient capacity, stale and local-recovery outcomes
wait/retry without synchronous fallback. An unplanned actual-medium change stops
scheduled intent and requires an explicit new request; authored transition
completion remains the authority for planned medium changes.

The connector owns a separate bounded dependency stamp and raw-world epoch; it
never changes a shared route payload or skips a semantic action. Relevant local
proof invalidation yields zero heading before bounded reproof/recovery.
Unrelated semantic pages remain reusable. Proof arrays are replaced on each
successful connector heading, so these headings are not allocation-free. Old
proof storage is dropped before reserving replacement storage; failure supplies
no heading. `MaxAStarActivePayloadBytes` includes every lease-local proof and
metadata in addition to active route payload and endpoint-proof bytes. Proof
size is bounded by the immediate ray's page/component capacities and the
active-byte ceiling. `TotalCost` remains the immutable route cost, excluding the
connector's traversal cost; positive-cost passable connectors are allowed, not a
new optimal-route claim. The connector lasts until index zero advances or the
guide/session is released. Changing acquisition mode preserves this proof
obligation. Neither proof nor turn ownership is serialized. See
[NavSteering](NavSteering.md#scheduled-acquisition-and-moving-origins).

The same `OperationStepLimit` covers scheduler work and granted validation
turns. A bounded ownership-interest ring rotates in registration order; it
stores no jobs or query continuations. With both queue work and validation
interests, at most half the operation limit rounded up is granted to validation;
at limit one, queue and validation alternate. With no queue work, validation may
use the full limit. Unused turns (for example a paused host) expire that frame
without refund, so diagnostics count granted turns, not necessarily executed
rays/samples. New interests wait until a subsequent context frame. The ring
capacity is derived from retained-request plus active A*/Flow payload-lease
capacities, allowing later adopters and recurring owned-guide validators to
coexist without a second queue. Normal periodic LOS checks remain governed by
their existing cadence/phase policy. Grants and acquisition attempts use the
context's long frame count and clock lifetime. A grant from an earlier frame or
before a context reset cannot be consumed, even when a reset reaches the same
numeric frame again. See the recovery benchmark harness for explicit
acquisition-mode and work-limit controls; counted limits alone are not timing
claims.

### Stale requests and reset

The scheduler records the raw GridWorld change sequence when it selects
the first cohort member. A change before transfer makes the request
`Stale`, even for an unrelated edit or a follower discovered after the
edit. The scheduler still validates published dependencies. The host
decides whether to resubmit a direct ticket. Steering can request a
fresh route for a still-active order. Context or pathing reset cancels pending
requests and releases unclaimed results. Request handles and continuations are
runtime-only, not save data.

After a gate closes, the next Immediate or batch Flow request can
return `Stale` as it removes the old field. Submit a new order if the
walker still needs that destination. A fresh Scheduled request can
continue as a cache miss within its original budget when the admitted
graph and GridForge change sequence are current and the old field's
raw world evidence still matches. This applies only during checkout.
It never retries a stale proof or failed publication.

An old field removed from the cache still counts against active limits
while a walker holds it. Dispose stale leases promptly. With one lease
slot, the replacement may return `CapacityExceeded` until you do.

### What a slice does not guarantee

Slice counts are deterministic work allowances, not a millisecond deadline. Some
operations remain atomic: traversal evaluations, endpoint/simplification rays,
allocation, dependency checks and payload publication. Reused Flow search
records are cleared incrementally against the node slice; explicit
reset/teardown can still drain retained work synchronously. The finite
query/capacity limits still apply, but they can cost more than an ordinary
search slice. Measure full frames, including activation and result transfer,
with representative endpoints, body shapes and maps. A smaller slice reduces
ordinary per-frame work while increasing request latency in simulated frames.

An atomic traversal or ray may exceed its remaining frame lookup credit. Its
actual query-meter lookup usage saturates that credit at zero before another
evaluation can begin; total query budgets remain authoritative. The operation
ceiling bounds repetition, not the duration of any individual operation.

Prepare large shared fields during loading or submit them well ahead of use.
Conservative slices can make a very large cold field take seconds or minutes of
simulated time to become ready, especially behind earlier FIFO work. Measure
both the containing-frame cost and request readiness in your host. Smaller
slices leave more time for ongoing simulation but make results take longer;
counted work limits are not elapsed-time guarantees.

## Traversal Families Inside The Graph

- Solid native movement uses topology contacts plus surface step/drop rules.
- Solid explicit connections can carry certified witnesses or guide points.
- Gas/Liquid native face movement uses volume-centered body anchors.
- Gas/Liquid shortcuts use GridForge's complete topology direction sets and
  swept-prism-union validation.
- Explicit definitions and procedural rules create semantic action edges.

The public query does not select one of these families. The exact start medium,
target mask, agent, policy, and map publication determine which edges are legal.

For example, give a flyer three Gas cells in an L on a dense grid.
If its body would cross the unauthored fourth cell on the diagonal,
A* and Flow can still take the two legs of the L. The same rule applies
to swimmers in Liquid.

Trailblazer tracks gaps like this one per map. An overlay that gives
any voxel on that map its first navigation slot can invalidate a guide
that relied on a gap, even if the physical grid stays the same.

## Status And Staleness

Guide acquisition can report:

- `Success`;
- `Unsupported` for an algorithm/method mismatch;
- `NoMap`, `InvalidProfile`, `InvalidStart`, or `InvalidEnd`;
- `NoPath`;
- `BudgetExceeded`, `CostOverflow`, or `CapacityExceeded`;
- `Stale` when publication invalidates the proof being consumed.

Scheduled requests additionally use `Pending` while queued or advancing and
`Cancelled` when disposed or reset before completion.

Leases revalidate their exact dependencies. Dispose every successful lease.
After a relevant map, overlay, policy, seam, or GridForge publication, reacquire
instead of continuing a stale result.

## Determinism Notes

- Costs use `Fixed64`.
- Candidate and tie order is canonical.
- A transition-enabled A* query currently uses a zero heuristic.
- Volume movement costs use exact centered-anchor distance with conservative
  ceiling; rectangular and hex shortcuts do not use hand-written topology math.
- Cached payloads are immutable; cursor and pending-action state belong to one
  lease acquisition.

## Related guides

- [Navigation maps](NavigationMaps.md)
- [Volume traversal](VolumeTraversal.md)
- [Transitions](Transitions.md)
- [Path guides](PathGuides.md)
- [Map publication](MapPublication.md)
