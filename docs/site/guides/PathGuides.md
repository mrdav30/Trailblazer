# Path Guides

Choose a lease for your movement mode and search algorithm.

- Spatial A* returns `NavigationGuideLease` for ordered movement and action
  steps.
- Spatial Flow returns `NavigationFlowFieldLease` for sampling toward a
  destination.
- [Top-down A* and Flow](Pathing.md#retained-top-down-guides) return
  `NavigationTopDownGuideLease` for routes over canonical cell centers.
- [Side-view A* and Flow](Pathing.md#immediate-side-view-guides) return
  `NavigationSideViewGuideLease` for capsule waypoints, including bends and
  authored actions.

The leased payload is immutable. Cursor, current medium, and pending-action
state belong to one lease acquisition and are never shared between consumers.
Navigator-owned current-foot connector proofs are also lease-local, never
payload dependencies shared with another consumer.

## Acquisition

This C# fragment assumes algorithm-matching A* and Flow queries:

```csharp
NavigationGuideStatus aStarStatus = context.Guides.RequestGuide(
    aStarQuery,
    out NavigationGuideLease? aStar);

NavigationGuideStatus flowStatus = context.Guides.RequestFlowField(
    flowQuery,
    out NavigationFlowFieldLease? flow);
```

The query algorithm must match the method. On success the nullable result has a
value and must be disposed. On failure no lease is returned.

Both methods are synchronous: a cache miss completes its bounded search before
the call returns. `NavigationWorkBudget` limits total deterministic work; it is
not a time allowance and does not spread that work across frames. A large cold
Flow field can therefore exceed a fixed frame even though its query budget is
finite and the request succeeds.

Two agents heading to the same destination can share a Flow field. Each agent
still needs a valid start and its own lease. A current, compatible field that
covers the second start can save a reverse search. Moving one agent's cursor
never advances the other. Contributors can
[trace this request through the source and tests](https://github.com/mrdav30/Trailblazer/blob/main/CONTRIBUTING.md#trace-a-flow-request).

Measure cold acquisition and expected request bursts separately from warm lease
reuse on your target host. Prepare expensive routes at an explicit loading or
simulation boundary when needed; cache reuse is not guaranteed after relevant
world changes. To spread acquisition across fixed frames, use
`context.Guides.Schedule(...)` and poll the owned request after each context
step; see
[scheduled acquisition](Pathing.md#spreading-acquisition-across-fixed-frames)
for budgets, cancellation and result ownership. Do not use wall-clock cutoffs or
background task completion order to decide when a lockstep peer applies
navigation results.

## A* Steps

Navigator hosts can opt into
[scheduled acquisition](NavSteering.md#scheduled-acquisition-and-moving-origins)
without manually owning a request ticket. A moved Navigator rejoins the exact
ordinary index-zero anchor through a bounded current-foot connector, not a later
waypoint. It reproves on every connector heading under the scheduler allowance,
without changing this public guide-consumption API or advancing any action.
`TotalCost` is the immutable route payload cost and excludes that connector.

`NavigationGuideLease` exposes:

- dependency-validated `Status`;
- `CurrentStepIndex`;
- immutable `StepCount` and `TotalCost`;
- `TryGetCurrentStep(out NavigationGuideStep)`;
- `TryAdvanceStep()`;
- `CompletePendingTransition(...)`.

`NavigationGuideStep` reports exact address, position, and medium. Ordinary
steps have `HasTransition == false`. Move to the reported position and then
advance, except at `CurrentStepIndex == StepCount - 1`: that final ordinary step
is the arrival target and remains current, so the consumer finishes instead of
calling `TryAdvanceStep()` in a loop.

On a sloping hex face the middle of the opening can fall between two
fixed-point positions. An unsimplified A* guide can give you two ordinary
steps just one raw unit apart on an axis, one in each cell. Keep both
when following the exact route. An authored corridor keeps its crossing
even when a narrower actor follows it.

An action step has `HasTransition == true`. Its position is the source action
position. `TryAdvanceStep()` cannot cross it; call
`CompletePendingTransition(step.Transition)` only after the host performs that
action. If completion returns transient `CapacityExceeded`, retry completion on
a later frame without performing the action again.

The following complete helper demonstrates the cursor boundary. `moveToward`
returns `true` only when the host has reached the step's exact position. Here,
`executeAction` returns only after accepting the destination pose and medium.
For a multi-frame action, retain the instruction until the landing succeeds. The
caller keeps `actionExecuted` between fixed frames.

```csharp
using System;
using Trailblazer.Pathing;

public static class GuideConsumer
{
    public static NavigationGuideStatus ConsumeCurrentAStarStep(
        NavigationGuideLease guide,
        ref bool actionExecuted,
        Func<NavigationGuideStep, bool> moveToward,
        Action<NavigationTransitionInstruction> executeAction,
        Action arrive)
    {
        NavigationGuideStatus status =
            guide.TryGetCurrentStep(out NavigationGuideStep step);
        if (status != NavigationGuideStatus.Success)
            return status;

        if (!actionExecuted && !moveToward(step))
            return NavigationGuideStatus.Success;

        if (step.HasTransition)
        {
            if (!actionExecuted)
            {
                executeAction(step.Transition);
                actionExecuted = true;
            }

            status = guide.CompletePendingTransition(step.Transition);
            if (status == NavigationGuideStatus.Success)
                actionExecuted = false;
            return status;
        }

        if (guide.CurrentStepIndex == guide.StepCount - 1)
        {
            arrive();
            return NavigationGuideStatus.Success;
        }

        return guide.TryAdvanceStep();
    }
}
```

Treat `Stale` as a reacquisition boundary. Treat `CapacityExceeded` as a retry
boundary. `actionExecuted` belongs to this exact lease acquisition: keep it
`true` only while retrying `CapacityExceeded`, and reset it when disposing a
stale or otherwise terminal acquisition. Never carry it into a replacement
lease. Other non-success statuses follow the host's failure policy.

## Flow Samples

`NavigationFlowFieldLease.TrySample(...)` takes the agent's actual foot position
plus a finite `GuideSampleWorkBudget`. This C# fragment assumes an active Flow
lease:

```csharp
NavigationGuideStatus status = field.TrySample(
    actualFoot,
    sampleBudget,
    out NavigationFlowSample sample);
```

An ordinary sample reports heading, target, and exact medium. A transition
sample reports zero heading, the source action target, and the exact
instruction. Completion uses
`field.CompletePendingTransition(sample.Transition)`.

Each Flow lease has its own cell and medium cursor. Pass the accepted foot
to `TrySample` once per step. A push can put the actor in a covered neighbor
with one foot across a different opening. The same recovery attempt can
locate that cell and prove a return to its anchor. When `IsRejoining` is
true, steer toward `Target`. The extra clearance check spends the remaining
sample budget. A failed check leaves the cursor in place. Recovery cannot
skip an authored crossing or an action.

At the near side of a sloping hex opening, a Flow heading can point
sideways for just one raw unit. Limit travel to the sample's `Target`
and sample again from the accepted foot. Applying that heading for a
full stride can carry a walker into the wall at the end of the opening.

## Transition Barrier

Both lease types follow the same contract:

1. approach the instruction's exact source position in its source medium;
2. hold the lease at that action;
3. execute host-owned animation/physics/gameplay;
4. accept the destination position and medium in the host;
5. complete the exact instruction and continue the same lease.

Direct leases have no body to inspect. You decide when the action succeeded.
With a controller, follow the
[Navigator landing checks](Navigator.md#pending-transition).

The completion stamp is private. Stable public action identity is still exposed
through kind, owner/ID, type, addresses, media, positions, and locomotion hints.

## Status And Retry

`NavigationGuideStatus` distinguishes semantic failure, transient bounded work,
and stale proof. In particular:

- `Pending` from A* `TryAdvanceStep()` means an action is held. A copy sees the
  same barrier. Flow returns `Success` with the same instruction when sampled
  again at its source;
- `NoPath` is a completed graph proof;
- `BudgetExceeded` means the supplied work limit was insufficient;
- `CapacityExceeded` may be transient, such as graph-lease pressure;
- `Stale` can mean invalidation, disposal or an instruction that does not match
  the current action. A duplicate completion also returns `Stale`.

A controller should retain a held action through transient capacity pressure but
release/reacquire on stale publication. A direct consumer decides its own retry
policy.

## Lifetime

Leases hold payload-cache ownership. Always use `using` or call `Dispose()`.
Disposal is generation checked, so a copied stale struct cannot release a later
acquisition. Release leases before disposing the context. Permanent
teardown retires the cache and makes any outstanding guide stale.
You still own that lease until you dispose it.

Two spatial orders can finish separate searches and still share identical
map evidence or Flow field data in memory. Each search still checks its
own route, and each result counts at full size toward storage limits.
Two walkers approaching the same cell can have different arrival radii.
Sample and complete actions through each walker's own lease, even
when their arrows agree.

Do not cache `NavigationGuideStep`, `NavigationFlowSample`, or a transition
instruction as a replacement for the lease. Their completion authority is only
valid while the producing lease/acquisition remains current.

## Dependency Invalidation

Payloads record only the map pages, structural components, rules, area policy,
and raw-world evidence they actually used, including blocked alternatives.
Unrelated publication can preserve a payload; a relevant cell, ladder, seam, or
rule change stales it.

A spatial order with a positive arrival radius also depends on the
published graph version. Even a distant map edit can make its guide
stale because the search considered a region of possible endpoints.
An exact order can stay current through that same edit.

Status and sampling revalidate dependencies before exposing guidance and again
around resumable work where publication could race.

## Internal Direct-Path Simplification

Trailblazer uses one internal navigation-ray work path for endpoint proof, A*
route simplification, Flow rejoin, and controller direct heading. It is not a
public guide type: its correctness depends on graph/store leases, exact policy,
medium, bounded workspaces/meters, dependency ownership, endpoint allowances,
and consumer-specific chain constraints. Public callers should use a query or
guide so those invariants remain hidden.

### Going around a wall

Suppose a walker needs to pass through a gate and then turn back toward
the destination. A straight shot hits the wall. Trying every point just
short of the goal could use the whole shortcut allowance on the wrong
side of that wall.

On a rectangular Solid route with native steps, spatial A* can instead
try the bend where the route starts making progress toward the goal
without doubling back. If the shortcut works, the guide keeps the next
crossing and the foothold beyond it. That gives a walker room to clear
the post before taking a longer straight leg. Every shortcut still needs
clearance for the whole body, the correct end cell and a cost no higher
than the steps it replaces. The guide reports the original search cost.

Pass `maxSimplificationRays: 0` when creating the [work budget](Pathing.md#work-budget)
to keep the selected steps. A small positive value can shorten part of the guide.
Any remaining steps stay usable when the shortcut allowance runs out.
A guide can have more steps than you have rays.

This bend search stays within one map and skips maps with authored
connections and routes with actions. Flow follows a field. Top-down
steering checks a possible next leg from the accepted pose, and side-view
guides preserve the ordered lift, crossing and descent.

### Crossing a corner on an open floor

When following native edges on a level rectangular map, a walker can
move diagonally through the point where four open cells meet. All
four must be visible and passable for that walker, even for a
point-sized footprint. Blocking either side still forces a detour.
The walker must fit along the entire step. An [authored connection](NavigationMaps.md)
follows its declared corridor and checks each leg in order.

The straight line still crosses two directed faces. When both crossings
happen at once, the usual trace order selects the side cell. Its entry
cost counts even though the walker spends no distance there. Direct
steering requires a cost-neutral route. A* keeps the original route if
the shortcut would cost more.

If the walker passes **beside** that point, the center crosses one
face before the other. Even when the two crossing times round to the
same value, the center pays for the cell it actually enters.
A cell touched only by the walker’s shoulder must allow passage,
but adds no entry cost.
The walker can graze a blocked corner as long as the body stays outside.

## Related guides

- [Pathing](Pathing.md)
- [Transitions](Transitions.md)
- [NavSteering](NavSteering.md)
- [Navigator](Navigator.md)
