# Destination Probes Before Path Requests

Let a host ask for a valid point near a desired location before it issues a
trek. A successful probe should return a world-space vector usable as a
destination, with its resolved navigation address and the coordinate
convention for that mode. It should be possible for the host to reject a
bad click or choose a nearby legal location without constructing a guide.

Use GridForge's existing position-to-voxel lookup for physical candidates.
A voxel at the requested vector establishes where the point is in the grid.
Trailblazer checks whether that location works as a destination for this
agent on the current navigation publication. That includes the selected map
or layer, effective cell and overlay semantics, body clearance or support,
medium, capability, and area policy.

`arrivalRadius` already selects a reachable endpoint while solving a route.
The preflight use case starts before a route request. Top-down callers can
already check one exact X/Z center with `ResolveTopDownEndpoint`. Side-view
callers can use `ResolveSideViewAnchor` for a known authored support address.
Spatial `NearestNavigable` works through endpoint admission during search.

[GridForge voxel lookup](https://github.com/mrdav30/GridForge/blob/v12.0.0/src/GridForge/Grids/VoxelGrid.cs) ·
[Current endpoint and placement contracts](../site/guides/Pathing.md#endpoints) ·
[Side-view anchor API](../../src/Trailblazer/Pathing/Search/SideView/TrailblazerPathingService.SideView.cs).

## First slice

1. Prove a bounded top-down lookup on published maps by extending the
   existing placement path. Check the requested point first, then nearby
   candidates in deterministic order. Return the checked center and map
   address. Respect the same footprint, blockage, medium, capabilities,
   area policy, and finite work limits as placement.
2. Cover an exact valid point and a point for which GridForge finds a voxel
   but Trailblazer rejects placement. Include an overlay or policy rejection
   with a valid neighbor, no candidate in range, insufficient body clearance,
   and equally ranked candidates. Distinguish a failed placement from stale
   publication or exhausted work. Verify the returned point through normal
   endpoint admission on the same publication.
3. Apply the same host task to spatial and side-view placement, using their
   native foot or capsule-center geometry and existing proof owners. Carry
   the placeable-on-this-publication contract across modes. A later path
   still proves connectivity from its actual start and can return `NoPath`.

## Decisions before fixing the public shape

Choose whether the caller needs one nearest valid point or a bounded ordered
set. Start with one unless a concrete selection workflow needs several.
Decide whether a caller also needs reachability from a specific origin.
That requires navigation evidence beyond placement. Use the existing ranged
route when the host needs a path to any viable point around the target.
