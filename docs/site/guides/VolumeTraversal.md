# Volume Traversal

In Trailblazer, Volume means free-form deterministic travel through Gas or
Liquid matter. It is a medium-state property, not a terrain category, special
request type, or separate search system.

## Core Model

A Gas or Liquid search state exists when all of these agree:

- the GridForge address physically exists and is not blocked;
- the effective `NavigationCell.Media` contains the exact medium;
- the agent's `AllowedMedia` contains it;
- required capabilities are satisfied;
- the area policy admits the cell;
- the body profile fits the required coverage.

Spatial queries use `PathQuery` for all three media. The spatial geometry and
examples below describe those queries.

## Planar volumes

For [planar A* and Flow guides](Pathing.md#planar-guides-across-media), name the
start and destination media explicitly. Top-down movement sweeps a circle.
Side-view flight and swimming sweep the upright capsule between cell centers,
including vertical neighbors. Every required cell must admit the leg's medium. A
change of medium requires an [authored action](Transitions.md#planar-actions).
The map describes where an actor can travel. The host supplies flight permission
or water contact to [Navigator2D](Navigator.md).

## Free-Form Geometry

Gas/Liquid movement uses a profile-resolved body anchor centered vertically in
the cell prism. It does not reuse Solid foot-anchor step/drop semantics.

Guide targets and sampling positions are world-space feet. A tall body's foot
can lie below its logical prism. When a guide proves an exact cell or edge, it
locates that prism along the body centerline and checks the whole cylinder along
the foot segment. Arrival distance is still measured from the foot.

GridForge owns:

- rectangular and pointy/flat hex direction sets;
- cell prisms and face contacts;
- directed portal traversal;
- all prisms positively overlapped by the swept upright body;
- exact validation through the selected prism union.

Rectangular grids can evaluate all 26 directions. Hex prisms can evaluate their
complete 20-direction set. Non-face candidates require closure and swept-union
proof, so shortcuts improve route quality without creating connectivity or
cutting corners.

Movement cost is the conservative ceiling of exact world-space centered-anchor
distance plus destination enter costs. There are no unit-grid straight/diagonal
constants and no floating-point distance path.

## State Of Matter, Not Terrain

Trailblazer does not ask whether an address is cave, ocean, sky, room, or biome.
The host may use those facts while authoring, but it publishes a complete cell:

The following C# fragment assumes a stable area ID:

```csharp
NavigationCell liquid = new(
    TraversalMedia.Liquid,
    TraversalCapability.Swim,
    waterArea,
    enterCost: Fixed64.Zero,
    radiusClearance: Fixed64.One,
    heightClearance: Fixed64.One);
```

Terrain remains optional. A flight simulation can publish Gas without terrain; a
submarine map can publish Liquid; a mixed cell can support more than one medium
when that is physically meaningful.

## Map Defaults

Map defaults make large uniform volumes cheap. A Gas-default map needs entries
only for exceptions. A flooded replacement can use a Liquid default without
rewriting every physical address.

This C# fragment assumes a normalized binding and complete Gas/Liquid cells:

```csharp
NavigationMap gasMap = new NavigationMapBuilder(mapId, binding)
    .SetDefaultCell(gasCell)
    .Build();

NavigationMap liquidMap = new NavigationMapBuilder(mapId, binding)
    .SetDefaultCell(liquidCell)
    .Build();
```

To flood the already published map, prepare `liquidMap` with a higher bake
version and admit it with `OverlayReplacementPolicy.PreserveAndRevalidate`. The
map ID and binding stay the same; affected Gas proofs become stale and new
Liquid queries can resolve. The policy preserves the exact
overlay/dynamic-address set; if that set is incompatible with the Liquid bake,
the whole replacement rejects rather than pruning entries. Use `Clear` when
flooding should discard every old overlay.

Important details:

- explicit baked cells still override the new default;
- a default does not create absent GridForge cells;
- a default replacement is immutable map publication, not a query toggle;
- drain/flood overlays remain appropriate when only addressed cells change.

## Queries

A free-flight query is ordinary `PathQuery` intent. This C# fragment assumes
published map/policy truth, endpoints, profile, and budget:

```csharp
var query = new PathQuery(
    new NavigationEndpoint(startFoot, mapId),
    new NavigationEndpoint(endFoot, mapId),
    flyingProfile,
    policy.Key,
    new TraversalIntent(TraversalMedium.Gas, TraversalMedia.Gas),
    PathAlgorithm.AStar,
    budget,
    allowTransitions: false);
```

Use Liquid as the exact start medium for swimming. To permit a Liquid-to-Gas
takeoff, include Gas in `TargetMedia`, give the agent the required capabilities,
set `AllowTransitions` to true, and author a transition definition or rule.

## Large Bodies And Cross-Grid Travel

When a body fits one directed portal, Trailblazer uses GridForge's fast path. A
larger body falls back to bounded swept-union coverage. Missing output capacity,
arithmetic overflow, stale grid identity, blocked required coverage, and a real
geometric rejection remain distinct failure paths.

A missing cell in a current sparse grid can rule out a candidate segment while
the search continues along other routes. Swept paths require physical coverage
even when a map supplies default semantics. If the missing cell has no semantic
slot, the proof tracks its grid's generation and change sequence. Publishing a
physical edit to that grid can invalidate guides that depended on the gap.

Spatial volume proofs exclude the exact grid generations bound to published
planar maps before choosing between coincident prisms. Those generations can
neither supply missing spatial coverage nor displace a spatial prism. A retained
guide tracks the published maps excluded from its candidate set. A raw grid
without a matching spatial publication can still make the proof stale if the
trace needs its evidence.

Automatic seams can connect compatible map/grid faces. Heterogeneous or
misaligned geometry fails closed when GridForge cannot issue an exact directed
proof. Semantic actions do not substitute for missing physical movement unless
the host explicitly authors that action.

## Generated Grid Example

Start with the [generated column test](https://github.com/mrdav30/Trailblazer/blob/develop/tests/Trailblazer.Tests/Pathing/Graph/GeneratedGridNavigationTests.cs).
The host registers sparse GridForge cells and authors a Gas or Liquid map.
It follows A* and Flow up and down the column, then drives a flyer and a
swimmer up it with Navigator. Both need clearance above the body as it rises.

The three-sector test adds automatic seams and reacquires both guides
after a sector reload. Its flyer is 1.5 units wide. Even a short step can
touch several columns, so the host gives Navigator the same larger work
allowance it uses for Flow sampling. If a route loads but the actor holds
still, [check the movement status](NavSteering.md#check-the-next-step)
before raising the search budget.

## Dynamic Fluids

For an addressed flood or drain, publish complete cell overlay operations:

- Set Liquid/Gas/Solid payloads for the changed addresses;
- Suppress when no semantic navigation cell should exist;
- Revert when the bake/default should become visible again.

Materialize any fluid simulation result before publication and preserve stable
operation order. Search never calls the fluid simulation as a predicate.

## Relationship To Transitions

Volume movement keeps the current medium. A transition is a semantic action that
may change it. Examples:

- Liquid to Gas Takeoff;
- Gas to Liquid Landing;
- Solid to Liquid SwimEntry;
- Liquid to Solid SwimExit;
- same-medium Gas teleport.

Media contact alone never generates these actions. See
[Transitions](Transitions.md).

## Related guides

- [Navigation maps](NavigationMaps.md)
- [Map authoring](MapAuthoring.md)
- [Pathing](Pathing.md)
- [Path guides](PathGuides.md)
