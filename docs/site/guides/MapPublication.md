# Runtime Map Publication

`TrailblazerWorldContext.Pathing` is the public admission surface for unified
graph state. Maps, overlays, removals, area policies, and GridForge events are
composed into immutable snapshots at deterministic fixed-step boundaries.

```mermaid
flowchart TD
    Host["Host prepares a publication operation"] --> Admit{"Pathing.Admit()"}
    Admit -->|"Accepted"| Pending["Pending receipt"]
    Admit -->|"Rejected"| Old["Previous graph stays active"]
    Pending -->|"Eligible fixed frames"| Validate["Compose and validate the candidate"]
    Validate -->|"Valid"| Publish["Publish the new graph and complete the receipt"]
    Validate -->|"Rejected"| Old
```

Default-cell maps can need additional materialization work before queries use
their cells. Check the map diagnostics even after the receipt is applied.

## Operation Types

| Operation                             | Purpose                                                 |
| ------------------------------------- | ------------------------------------------------------- |
| `NavigationMapCommitOperation`        | Install or replace one prepared immutable map           |
| `NavigationMapRemoveOperation`        | Remove one stable map ID                                |
| `NavigationOverlayCommitOperation`    | Apply one atomic multi-map semantic overlay transaction |
| `NavigationAreaPolicyCommitOperation` | Publish one exact policy revision                       |

Every operation has a unique host-supplied sequence and earliest eligible
`EffectiveFrame`. Map, removal, and overlay operations call the sequence
`OperationSequence`; area-policy operations call it `PublicationSequence`. All
four operation kinds expose a receipt that starts pending and becomes terminal.
Its `PublishedFrame` records the actual publication frame, or `-1` before
publication. Effective and published frames are `long`, on the owning context's
`FrameCount` timeline. Author nonnegative, nonregressing effective frames; work
submitted after its boundary begins still rejects as late. A frame beyond the
old 32-bit range has the same ordering and budget rules.

## Map Commit

This C# fragment assumes a prepared map and deterministic host sequence:

```csharp
var prepared = new PreparedNavigationMap(map, bakeVersion: 4);
var commit = new NavigationMapCommitOperation(
    prepared,
    OverlayReplacementPolicy.PreserveAndRevalidate,
    operationSequence: 100,
    effectiveFrame: context.FrameCount + 1);

bool admitted = context.Pathing.Admit(commit);
```

`Admit(...) == true` means the descriptor entered bounded operation storage. It
does not mean publication has completed. Observe `commit.Receipt.Status` after
advancing the context. A rejected or invalid candidate never partially changes
the live snapshot.

A map with a default cell may need additional fixed frames after its commit is
applied while Trailblazer captures the matching GridForge cells under the
configured maintenance budget. The map remains fail-closed during that bounded
work, so queries can temporarily return `NoMap`. Continue calling
`context.Simulate()` and retry only after the map reports `IsMaterialized` in
`context.Pathing.GetNavigationGraphDiagnostics()`. Explicitly authored cells do
not require a full-grid default baseline.

For a replacement of the same map ID:

- the GridForge binding must remain compatible;
- the planar mode, layer, and embedding must remain identical when applicable;
- the bake version must advance;
- `PreserveAndRevalidate` keeps overlay decisions and reserved addresses.
  If any are incompatible, the entire replacement fails and the live map
  stays in place;
- `Clear` atomically removes overlay state.

An override can acquire a reservation when its explicit baked cell disappears.
Suppressing a cell supplied by the map default also reserves its address.
Suppose you later revert that suppression. The cell is visible
again, but its slot is still reserved. A replacement that removes that address
from the grid or gives it an explicit baked cell will be rejected. Choose
`Clear` if you intend to discard the overlay and its reservations together.
Cells discovered only through the old default have no such reservation.

## Overlay Transaction

One `NavigationOverlayTransaction` contains canonically ordered
`NavigationMapOverlayDelta` values. Each map delta can contain:

- cell Set/Suppress/Revert operations;
- physical connection Upsert/Suppress/Revert operations;
- explicit transition Upsert/Suppress/Revert operations.

The following C# fragment publishes one addressed cell change and a
bidirectional ladder atomically:

```csharp
var delta = new NavigationMapOverlayDelta(
    mapId,
    cells: new[]
    {
        NavigationCellOverlayOperation.Set(index, floodedCell)
    },
    transitions: new[]
    {
        TraversalTransitionOverlayOperation.Upsert(ladderDown),
        TraversalTransitionOverlayOperation.Upsert(ladderUp)
    });

var operation = new NavigationOverlayCommitOperation(
    new PreparedNavigationOverlay(
        new NavigationOverlayTransaction(new[] { delta })),
    operationSequence,
    context.FrameCount + 1);

context.Pathing.Admit(operation);
```

All deltas publish or reject together. This is the correct boundary for a ladder
whose two directions must appear atomically, or a flood that changes several
addresses as one simulation event.

Top-down planar maps accept cell deltas on the selected layer. An off-layer
entry rejects the entire transaction. Planar actions use source-owned
`TraversalTransitionDefinition` records and the same upsert, suppress, and
revert operations as other authored transitions. Both action anchors use their
maps' selected layers, shared embedding, and the same traversal medium. Spatial
connections, spatial transitions, generated transition rules, and point
overrides require spatial maps.

## Effective Cell Semantics

Cell precedence is overlay, explicit bake, map default, then no cell. Set
carries one complete payload. Suppress hides every lower layer. Revert removes
the overlay decision and reveals the bake/default.

A cell overlay changes only the addressed cells. Suppressing one square on a
default-filled floor leaves the rest of the floor in place. A route through
that square may still become stale. To change the default itself, replace
the map.

Closing a doorway can take several frames even when the overlay changes
one cell. The graph must check whether the rooms still connect through
another door. A change to the cost of entering the same cell can leave
connectivity untouched. Wait for the receipt to report `Applied` before
relying on the new route, and check the status of any guide you still hold.

## Host Materialization

Terrain, fluids, doors, damage, construction, and other gameplay systems remain
host owned. Before admission, the host translates their deterministic result to
map or overlay data. This gives every change an address, operation sequence,
effective frame, receipt, and dependency footprint.

Do not install a search-time predicate for matter or terrain. A delegate can
change invisibly and would force global invalidation. Materialized cell data
lets the graph invalidate only affected pages/components when possible.

## GridForge Changes

The context observes committed changes from its bound `GridWorld` and queues
them into the same graph-maintenance authority. `context.Simulate()` advances
that work together with eligible semantic publication. Hosts do not call a
separate pathing flush.

Physical add/remove/blockage and grid lifecycle changes are composed before
semantic overlay refresh for the same publication boundary.

An absent sparse cell remains absent even under a map default. If it later
appears, the effective semantic cell becomes active through the normal physical
event path.

## Cache And Lease Effects

Published graph snapshots are immutable. A guide or cached result records the
exact pages, components, policy revision, transition-rule generation, and world
sequence it used. Relevant changes make that proof stale; unrelated pages can
remain reusable.

For example, a walker approaching a gate within three cells can keep its
spatial A* or Flow guide when a bridge on a distant map closes. This works
when the destination names a map, the walker stays on Solid ground with
transitions disabled, and the scan can account for every candidate. Even a
cell rejected for low clearance matters. Raising that ceiling could make
it a better destination.

An unrestricted destination, missing navigation slots, overlapping grids
or a temporary component closure during discovery keep the stricter graph
version check. A raw GridWorld change still invalidates regional guides.
Check the lease status after publication.

Dispose stale leases promptly. A caller holding one still occupies
capacity, even if another walker needs a replacement. Request a fresh
guide for a direct query. Compatible [Scheduled Flow requests](Pathing.md#stale-requests-and-reset)
can share a rebuild. A Navigator can retry its existing order from
the accepted pose, including a [grounded side-view step](NavSteering.md#follow-a-supported-or-airborne-route).

Spatial volume queries exclude materialized planar grid generations before
selecting prism coverage. They retain dependencies for excluded grids that the
trace encounters. Removing an intersecting planar map can therefore invalidate
the proof even when the raw GridWorld remains unchanged.

Held transition instructions are pull-validated. If their definition moves or is
removed, completion returns `Stale` and does not advance the cursor. The
controller can then release/reacquire guidance through its ordinary lifecycle.

## Operation Limits

`NavigationOperationLimits` bounds queued operations, descriptor bytes, retained
map/overlay state, and resumable maintenance. Admission failure is explicit.
Publication work is metered and may span fixed steps without exposing a
partially composed graph.

Transition-rule publication is bounded independently by
`MaxTransitionRulesPerMap` and `MaxTransitionRules`. The builder validates rule
payloads and local duplicates; these public operation limits govern the per-map
and context-wide candidate-retained or published rule counts during fold and
publication.

## Lifecycle Checklist

1. Add or restore GridForge grids.
2. Attach/create the `TrailblazerWorldContext`.
3. Publish every referenced map and area policy.
4. Replay persisted overlay transactions in deterministic order.
5. Pump fixed-step publication until receipts are terminal and default-backed
   maps are materialized.
6. Restore or start guided Navigators.
7. Dispose the context only after leases and host controllers are released.

## Related guides

- [Navigation maps](NavigationMaps.md)
- [Map authoring](MapAuthoring.md)
- [Pathing](Pathing.md)
- [Transitions](Transitions.md)
