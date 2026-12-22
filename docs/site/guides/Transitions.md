# Traversal Transitions

Transitions are explicit semantic actions selected by the same medium-state
graph used for ordinary movement. They model actions such as climbing a ladder,
jumping a gap, taking off, landing, entering/leaving water, riding a lift, or
teleporting.

Nothing is inferred solely from touching two media. The environment must author
either an exact definition or a bounded rule.

## Explicit Definitions

`TraversalTransitionDefinition` is one directed, source-map-owned action. It
contains:

- stable map-local ID and `TraversalTransitionType`;
- source local index and exact source medium;
- durable destination map/index and exact destination medium;
- optional source/destination point overrides;
- required capabilities;
- nonnegative `ActionCost`;
- authored `TraversalTransitionLocomotionHints`.

Definitions can retain medium or change it. A same-medium Jump or Climb is still
a semantic action and is excluded when a query disables transitions.

A valid definition may be dormant because an endpoint map, physical address, or
required medium is not currently active. Publication does not silently delete
it. When the endpoint later becomes compatible, ordinary graph composition can
activate it; an incompatible replacement rejects transactionally.

## Planar actions

Use explicit definitions on top-down and side-view maps. Keep both endpoints on
compatible selected layers in the same mode and leave point overrides unset. The
route proves each endpoint in its own medium. Top-down actions use cell centers.
Side-view Solid uses the supported capsule center, while Gas and Liquid use the
cell center. The host owns motion between those anchors.

For example, connect Solid to Gas with `Takeoff` and author a separate `Landing`
for the return. Use `SwimEntry` and `SwimExit` for water, `Jump` for a gap,
`Climb` for a ladder, or `Custom` for a host-defined drop. Two media can share
one address and still require an explicit handoff.
[Planar guide leases](Pathing.md#planar-guides-across-media) report the source
and destination positions in world X/Z and hold the source medium until the host
completes the exact instruction.

## Procedural Rules

On spatial maps, `TraversalTransitionRule` describes one reusable bounded
action:

- `TraversalTransitionRuleScope.SameCell`; or
- `TraversalTransitionRuleScope.PositiveFaceContact`.

Rules include exact media, type, capability requirement, action cost, locomotion
hints, and a globally unique rule ID. They are stored once in the graph snapshot
and evaluated procedurally in canonical order. Trailblazer does not retain one
generated transition per matching cell.

Publication enforces the public `MaxTransitionRulesPerMap` and
`MaxTransitionRules` operation limits. Rule payload validation remains builder
owned; map/global retained-count admission remains publication owned.

Use a rule only when the action truly applies uniformly. Use explicit
definitions for object-specific anchors, unique costs, scripted devices, or
actions that exist only while one runtime object exists.

## Cost And Action Positions

For an accepted transition, total route cost includes:

1. certified movement from the source medium anchor to the source action point;
2. authored `ActionCost`;
3. certified movement from the destination action point to its medium anchor;
4. destination cell and area enter costs once.

There is no straight-line cost between the two action points. A distant `Custom`
teleporter therefore costs its certified approach/exit legs plus its authored
action cost, not the world-space endpoint gap.

SameCell rules use the two resolved medium anchors. Positive-face rules use
GridForge's directed profile-resolved contact positions. Explicit overrides must
lie inside their declared endpoint prisms.

## Identity And Ordering

Definitions and rules use tagged identities. A public instruction reports:

- `NavigationTransitionIdentityKind.Definition` or `Rule`;
- owner map ID for a definition;
- stable ID;
- exact resolved source/destination addresses and media.

The kind matters because a definition and rule may share the same text ID.
Definitions reject duplicates within their source owner. Rule IDs are globally
unique. Forward A* and reverse Flow recover the same canonical action identity
and ordinal.

## Ladder: Dynamic Explicit Actions

A bidirectional ladder is two directed definitions. Dropping it into the world
publishes both in one overlay transaction. This C# fragment assumes the stable
map ID and endpoint indices are available:

```csharp
var down = new TraversalTransitionDefinition(
    "ladder-down",
    TraversalTransitionType.Climb,
    cliffIndex,
    TraversalMedium.Solid,
    new NavigationCellAddress(mapId, waterIndex),
    TraversalMedium.Liquid,
    TraversalCapability.Climb,
    locomotionHints: TraversalTransitionLocomotionHints.RequestClimb);

var up = new TraversalTransitionDefinition(
    "ladder-up",
    TraversalTransitionType.Climb,
    waterIndex,
    TraversalMedium.Liquid,
    new NavigationCellAddress(mapId, cliffIndex),
    TraversalMedium.Solid,
    TraversalCapability.Climb,
    locomotionHints: TraversalTransitionLocomotionHints.RequestClimb);

var delta = new NavigationMapOverlayDelta(
    mapId,
    transitions: new[]
    {
        TraversalTransitionOverlayOperation.Upsert(down),
        TraversalTransitionOverlayOperation.Upsert(up)
    });
```

Moving the ladder upserts the same IDs with new endpoints. Removing it uses
`Suppress(id)` or `RevertToBake(id)`. A held instruction from the old
publication becomes `Stale`; it never retargets to the moved ladder.

## Duck: One Rule, Many Water Surfaces

One rule can allow a swimming/flying duck to take off at any qualifying
Liquid-to-Gas face. This C# fragment assumes the map binding and cells are
available:

```csharp
var takeoff = new TraversalTransitionRule(
    "duck-takeoff",
    TraversalTransitionType.Takeoff,
    TraversalMedium.Liquid,
    TraversalMedium.Gas,
    TraversalTransitionRuleScope.PositiveFaceContact,
    TraversalCapability.Swim | TraversalCapability.Fly,
    actionCost: Fixed64.Zero,
    locomotionHints: TraversalTransitionLocomotionHints.None);

NavigationMap map = new NavigationMapBuilder(mapId, binding)
    .SetDefaultCell(gasCell)
    .AddCell(firstWater, liquidCell)
    .AddCell(secondWater, liquidCell)
    .AddTransitionRule(takeoff)
    .Build();
```

The same rule serves both contacts for A* and Flow. An otherwise identical agent
without Fly capability gets `NoPath`. To replace a rule, publish a higher map
bake with `PreserveAndRevalidate`; rules do not have a separate overlay API or
staleness clock.

## Guide Completion

Imagine a takeoff under a low ceiling. Your actor starts the action, but physics
stops it just inside the destination cell. Should the guide advance? Keep the
instruction until the actor reaches the exact exit.

1. **Poll at the source.** Read the instruction from the A* step or Flow sample.
   A* `TryAdvanceStep()` returns `Pending` at the barrier. Sampling Flow again
   at the source returns `Success` with the same instruction. Copies of a lease
   share one cursor.
2. **Move the actor.** With [Navigator](Navigator.md#pending-transition), keep
   the surfaced `PendingTransition`. Resolve motion and contact each frame, then
   commit. The clipped foot leaves the action held even if the actor already
   reports Gas.
3. **Retry the landing.** Clear the ceiling and commit the destination foot in
   Gas. If flight permission has lapsed, `CompletePendingTransition` returns
   `InvalidEnd`. Restore permission and retry the same instruction while the
   landing is still valid. The host runs takeoff once.
4. **Resume the guide.** Only `Success` advances the cursor and changes the
   route medium. A duplicate or another acquisition's stamp returns `Stale`. See
   the
   [takeoff tests](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Navigation/NavigationTransitionSimulationTests.cs)
   for both algorithms.

With a [direct lease](PathGuides.md#transition-barrier), you own the landing
checks. Pass the exact instruction to the producing lease's
`CompletePendingTransition` after accepting the outcome.

With [either Navigator](Navigator.md#submit-a-held-action), use
`Simulate(instruction, target)` for each host target. On success, resolve and
call `LateSimulate()`. Complete at the exact spatial foot or planar center with
fresh evidence. Supply flight permission at a Gas departure or arrival and water
contact for Liquid. A rejected landing keeps the guide in the source medium.
Report actual physical contact separately.

## Locomotion Hints

Hints are authored data, never inferred globally from transition type:

- `RequestClimb` requests climb while the action is pending;
- `PreserveClimbAfterCompletion` preserves climb intent after success.

The built-in shoreline importer authors both hints only for a Liquid SwimExit
whose Solid destination is a climb surface that also supports Liquid. Ordinary
shore entry/exit remains unhinted.

## Related guides

- [Map authoring](MapAuthoring.md)
- [Map publication](MapPublication.md)
- [Path guides](PathGuides.md)
- [Navigator](Navigator.md)
