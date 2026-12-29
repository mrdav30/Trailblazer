# Navigation Maps And Effective Cells

Unified graph routing is authored through `NavigationMap`, not through a runtime
terrain predicate or a separate medium-specific routing system. One map binds
one stable map ID to one normalized GridForge configuration.

## Map Contents

An immutable map contains:

- `MapId`;
- `NormalizedGridConfiguration GridBinding`;
- optional ordinal registration name `GridName`;
- optional `DefaultCell`;
- canonically ordered explicit `Cells`;
- directed physical `Connections`;
- directed semantic `Transitions`;
- bounded procedural `TransitionRules`.

`NavigationMapBuilder.Build()` validates duplicates, topology-local indices,
cell payloads, transition identities, and rule payloads before creating the
immutable bake. Context-wide and per-map transition-rule limits are enforced at
publication.

## Choose a grid layout

Start with `new GridConfiguration(min, max)` for a dense grid with
8 × 8 × 8 scan cells. For a sparse world, choose how to group nearby
occupants independently of how you store voxels. For example, a host
with short floors could use this layout.

```csharp
var layout = new GridLayout(new GridDimensions(8, 3, 8),
    GridStorageKind.Sparse, sparseBlockSize: 16);
var configuration = new GridConfiguration(min, max, layout);
```

Here `min` and `max` are the host's opposite corners. Use
`GridForge.Configuration` and `GridForge.Grids.Storage`. Counts are in
local addresses (X/Y/Z or Q/layer/R). Pass the configured voxel addresses
when registering the sparse grid. A scan cell can span several floors.
Top-down steering still selects neighbors on the actor's layer.

Changing the layout preserves voxel geometry and map identity.
`NavigationGraphMapDiagnostic.StorageKind` describes the authored binding.
The live grid decides which voxels exist. A sparse hole can interrupt a
route even when the map was authored against a dense grid.

## Binding named registrations

Call `NavigationMapBuilder.BindGridName("deck")` before `Build()` to bind the
map to that ordinal GridForge registration name and its expected normalized
geometry. `MapId` remains the navigation identity. A map can be published while
its registration is absent. It becomes available when a matching live generation
materializes. A second map can bind another named registration at exactly the
same geometry. For a geometry with multiple map bindings, supply a distinct
registration name on each map.

Omitting `BindGridName` retains unique-geometry binding. A second registration
at that geometry makes the binding dormant until the ambiguity clears. Exact
world, slot and generation identities distinguish replacements even when the
registration name is reused.

Check the bounds of any extra grid, even one with no navigation map.
The two vectors in `GridConfiguration` are opposite corners. For an X range
from 100 to 108, pass 100 and 108. Passing 100 and 8 extends the grid back
to X 8. A higher-priority registration can hide part of a road there even
when the winning grid has a sparse hole.

Automatic spatial routing uses the visible physical cells. A higher-priority
bridge can connect the walkable banks of a lower sparse grid. Missing cells,
unmapped winners and incompatible traversal profiles can interrupt the route. On
a registration change affecting overlaps, advance the context through graph
maintenance and reacquire the guide after structural publication. Disjoint
worlds retain dormant seam geometry for sparse addresses. When envelopes can
overlap, seam discovery validates the complete incident contact run before
publishing its pairs, charging both passes to the seam candidate budget.
Unsupported overlap geometry supplies no contacts from that filtered run.

For a native surface edge or an automatic seam, the body follows the published
foot anchors through the portal. Trailblazer checks the approach, crossing and
departure against effective physical coverage wherever the body can meet an
overlap. Authored connections use their entry and exit anchors and each witness
portal for the same body proof. Both endpoints and every interior witness must
belong to a visible registration. An action transition likewise requires visible
endpoints.

For a straight shortcut through an authored connection, put both anchors
on the line of travel. Trailblazer checks their exact positions on the
original segment. When you chain connections, the next entry can coincide
with the previous exit or lie farther along the line, including on a
vertical route. An entry behind that exit rules out the straight shortcut.

A lateral portal can join rectangular cells of unequal height or width. When the
capsule fits inside both cells through their shared opening, the two visible
cell generations and their exact wall and ceiling clearances certify the
crossing. A buried registration preserves that clearance. If a captured cell
changed, the traversal reports stale and the host can reacquire a guide.

A straight solid-navigation ray checks its swept footprint one portal at a time,
including each witness of an authored connection. The final check covers the
remaining distance inside the destination cell. Where adjacent rectangular cells
have different heights, a body that fits the opening can cross using each
prism's clearance and its stamped visibility. A buried registration preserves
that opening. Each leg charges its grid and cell probes to the query or
guide-sample budget. Nearest-endpoint recovery can enter or leave through one
explicitly permitted outer edge. Its in-world portal crossings still require
physical clearance. Hosts own collision checks for the exterior portion of that
recovery movement.

A spatial endpoint's map ID restricts where that endpoint may resolve. Its
connector and the agent's body still need clearance through the winning physical
cells, even when a strict request starts and ends in the same cell. A top-down
controller explicitly bound to a map and layer uses that registration for
clearance and occupancy. For example, a spatial route can cross a mapped bridge
while a controller pinned to the bank still sees its gap.

On a motion commit, a stationary 3D navigator also refreshes its occupancy
against the visible cell. If an overlay changes ownership, the navigator
releases the ticket for its previous cell. Other registrations for the same
occupant remain valid. Profile replacement checks the proposed footprint at the
current foot position, including any masked flank.

## Top-Down Layer Binding

`NavigationMapBuilder.SetPlanarLayer(NavigationMode2D.TopDown, layerIndex, embeddingY)`
selects one topology-local layer for a top-down bake. Use `SideView` for a
host-resolved side-view controller domain. The modes cannot share route coverage
or cross-mode actions. The embedding must be within that layer's closed world-Y
range. Explicit cells must belong to the selected layer.
`NavigationMap.PlanarBinding` preserves the mode, layer, and embedding in the
bake's identity. It is null for spatial maps.

Prepare and publish a top-down bake through the ordinary map operation. Its
default and cell overlays apply only on the selected layer, even when its
embedding touches an adjacent layer. A live map ID keeps its planar binding
through replacement. Remove the map before publishing the ID in a different
domain or with a different layer or embedding.

Hosts can check [circle placement](Pathing.md#strict-top-down-placement) and
[clearance between neighboring cells](Pathing.md#top-down-leg-clearance) on
these maps, or find an [immediate route](Pathing.md#immediate-top-down-routes)
between cells on compatible published maps at the same embedding.

## Side-View Support

Select `NavigationMode2D.SideView` and use
`AddPlanarSupport(index, left, right)` to author a finite support surface for a
cell. Supply the endpoints in world X/Z with increasing X. Each selected-layer
cell owns at most one segment. Both endpoints must lie within its closed
footprint. A support edit changes the bake's identity and uses the ordinary map
replacement operation.

The effective cell still controls whether a support can anchor Solid travel. It
must be physically present and unblocked, permit Solid, and admit the capsule's
radius and total height. The profile must hold its required capabilities. A
semantic overlay can change or suppress that permission without changing the
segment. Headroom cells provide open space through their effective area and
capability rules. They can use a different medium and do not need a support
segment.

Use `ResolveSideViewAnchor` to obtain the capsule center above the canonical
support midpoint. The center can belong to a different cell from its support
owner. `ValidateSideViewLeg` checks two anchors and the entire upright capsule
sweep using the current publication and a finite work budget. It checks authored
support surfaces in the selected coverage cells as well as the cells themselves.
Exact tangency is allowed. A rounded center or an intermediate pose that
penetrates a surface fails the proof.

Collinear supports with an exact shared endpoint and a common fixed-point normal
use a straight leg. At a valley, the finite capsule-center tracks from the two
anchors toward the seam must intersect at an exact fixed-point waypoint. Each
stage must keep contact with its own support and clear the full capsule sweep. A
join whose intersection rounds off either track fails the leg check.

Different-height horizontal supports may join at a shared X boundary in one
rectangular row. A step up lifts before crossing at the higher center height. A
drop crosses before descending. Each phase must clear the capsule and stay
within the pinned support owners' trace closure. The profile supplies separate
limits for rising and dropping. Ordinary leg checks reject gaps, crests, and
height discontinuities involving a sloped support. Valid endpoint anchors and an
allowed height difference are only part of the proof.

For a horizontal step, the lower center must be at least one capsule radius from
the seam in X. This reserves clearance beside the step during the lift or
descent.

Use [side-view guides](Pathing.md#immediate-side-view-guides) to search these
ordinary legs with A* or Flow.

## Complete Cell Payloads

`NavigationCell` stores:

- one or more supported `TraversalMedia`;
- required capabilities;
- a stable area ID;
- nonnegative enter cost;
- horizontal radius and vertical clearance;
- optional transition-generation hints.

Cell media describes state of matter at that address. Terrain is not a separate
runtime truth inside Trailblazer. A host can use terrain, scene metadata, fluid
simulation, or any other source to decide which complete cell to publish.

## Default And Explicit Entries

The optional map default applies to every physically present, in-bounds
GridForge cell that has no higher-precedence semantic cell. It does not create a
GridForge cell and does not fill an absent sparse address.

Explicit entries override the default. This makes both dense and sparse
authoring cheap:

- a Gas-default map can list only walls or special areas;
- a Liquid-default map can list islands or hazards;
- a map with no default is fail-closed except at explicit entries.

## Runtime Precedence

The effective cell order is:

1. overlay cell;
2. explicit baked entry;
3. map default;
4. no navigation cell.

Each layer replaces the entire cell. For example, an overlay that changes Gas to
Liquid must also provide the intended area, cost, clearance, capabilities, and
flags.

`NavigationCellOverlayOperation.Suppress(index)` hides every lower layer.
`RevertToBake(index)` removes the overlay decision and reveals the explicit
bake, then the default, then no cell.

## Physical And Semantic Independence

GridForge owns whether an address exists, is blocked, and which exact prism and
contacts it has. Trailblazer owns the semantic payload admitted at that address.

Consequences:

- a default never materializes absent physical storage;
- a default-backed map remains fail-closed while its bounded physical baseline
  is captured across fixed frames;
- an authored semantic cell at an absent sparse address is dormant;
- a GridForge add/remove or blockage event can activate or deactivate graph
  state without rewriting the map;
- map and physical dependencies both participate in guide staleness.

## Medium-State Connectivity

Structural connectivity uses positive-face contact:

- rectangular prisms: six faces;
- pointy/flat hex prisms: six planar faces plus top and bottom.

The same physical cell may have Solid, Gas, and Liquid search states. Native
movement retains medium. Volume shortcuts improve route quality but never create
connectivity on their own. Semantic transitions are the only edges that can
change medium.

## Publication

A map is prepared with `PreparedNavigationMap` and admitted with
`NavigationMapCommitOperation`. Replacement requires a higher bake version for
the same map ID. Choose:

- `OverlayReplacementPolicy.PreserveAndRevalidate` to preserve the exact
  overlay/dynamic-address set and validate the complete recomposed candidate;
- `OverlayReplacementPolicy.Clear` to discard them atomically.

Preservation never silently prunes an invalid overlay. If the preserved set is
incompatible with the replacement bake, the whole map replacement rejects
transactionally.

Runtime cell/connection/transition changes use one
`NavigationOverlayCommitOperation`. See [Map publication](MapPublication.md).

An applied commit receipt confirms the authored map was accepted. For a map with
a default cell, physical baseline materialization can continue afterward under
the context's maintenance budget. Do not query that map until its diagnostic
`IsMaterialized` value is `true`.

## Related guides

- [Map authoring](MapAuthoring.md)
- [Map publication](MapPublication.md)
- [Pathing](Pathing.md)
- [Volume traversal](VolumeTraversal.md)
- [Transitions](Transitions.md)
