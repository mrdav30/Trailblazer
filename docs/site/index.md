---
title: Trailblazer
description: API reference and behavioral guides for deterministic navigation and character control.
---

<div class="trb-hero">
  <p class="trb-kicker">LOCKSTEP NAVIGATION FOR .NET</p>
  <h1>Give every agent the same way forward.</h1>
  <p>Trailblazer combines immutable GridForge-backed maps, deterministic A* and
  flow fields, explicit traversal actions, controller services, and
  fixed-point heightmaps inside world-owned contexts.</p>
  <div class="trb-actions">
    <a href="guides/GettingStarted.md">Get started</a>
    <a href="xref:Trailblazer">Browse the API</a>
  </div>
</div>

## Build and publish navigation truth

<div class="trb-card-grid">
  <div class="trb-card">
    <h3><a href="xref:Trailblazer.TrailblazerWorldContext">Own the world</a></h3>
    <p>Keep long-lived fixed-step timing, GridForge binding, pathing state, guide services, and
    heightmaps isolated inside one explicit context.</p>
  </div>
  <div class="trb-card">
    <h3><a href="xref:Trailblazer.Pathing.NavigationMapBuilder">Author immutable maps</a></h3>
    <p>Give physical cells complete navigation meaning, connections, and
    semantic transitions in canonical order.</p>
  </div>
  <div class="trb-card">
    <h3><a href="xref:Trailblazer.Pathing.TrailblazerPathingService">Publish deterministic changes</a></h3>
    <p>Admit maps, policies, removals, and overlays for fixed-step application
    without search-time callbacks.</p>
  </div>
</div>

## Query, guide, and move

<div class="trb-card-grid">
  <div class="trb-card">
    <h3><a href="xref:Trailblazer.Pathing.PathQuery">Describe one exact request</a></h3>
    <p>Choose endpoints, body geometry, traversal media, area policy, algorithm,
    finite work budget, and action permission explicitly.</p>
  </div>
  <div class="trb-card">
    <h3><a href="xref:Trailblazer.Pathing.TrailblazerGuideService">Acquire A* or Flow guidance</a></h3>
    <p>Acquire synchronously or through a deterministic frame-spread queue.
    Follow spatial guides or top-down circle routes with fixed-point cell
    centers and lease-issued actions.</p>
  </div>
  <div class="trb-card">
    <h3><a href="xref:Trailblazer.Navigation.Navigator">Compose a controller</a></h3>
    <p>Choose <a href="xref:Trailblazer.Navigation.NavigatorModules">steering, motor and turning</a>
    for each actor. Let the host power a vehicle or run the full character
    controller. Keep cell occupancy tied to accepted motion in spatial,
    top-down and side-view worlds. See <a href="xref:Trailblazer.Navigation.Navigator2D">Navigator2D</a>
    for circles and upright capsules.</p>
  </div>
</div>

For host-driven locomotion, use [navigation motors](guides/NavMotor.md) directly
in top-down, side-view, or spatial simulations. Add
[collision-driven turning](guides/NavTurning.md#collision-driven-turning) to
face the direction a body actually moved after a collision. On a route,
[turn before moving](guides/NavTurning.md#turn-before-moving) at each corner.

For a squad, [travel together and assign separate posts](guides/Navigator.md#assign-seven-stations-to-ten-workers)
with <xref:Trailblazer.Navigation.FormationPlacement>. Competing squads
can share <xref:Trailblazer.Navigation.FormationReservations> to hold those posts.

## Package family

All packages target .NET Standard 2.1 and .NET 10. Choose one profile for all
your LSF dependencies. Standard supports JSON and MemoryPack snapshots. Lean
uses JSON only.

<div class="trb-package-table">

| Package                                                                               | Includes                           |
| ------------------------------------------------------------------------------------- | ---------------------------------- |
| [Trailblazer](https://www.nuget.org/packages/Trailblazer)                             | Standard core                      |
| [Trailblazer.Lean](https://www.nuget.org/packages/Trailblazer.Lean)                   | Lean core                          |
| [Trailblazer.Gravitas](https://www.nuget.org/packages/Trailblazer.Gravitas)           | Standard core and Gravitas adapter |
| [Trailblazer.Gravitas.Lean](https://www.nuget.org/packages/Trailblazer.Gravitas.Lean) | Lean core and Gravitas adapter     |

</div>

For collision resolution, follow the
[Gravitas integration guide](guides/Gravitas.md) to connect
<xref:Trailblazer.Navigation.GravitasNavigator2D> or
<xref:Trailblazer.Navigation.GravitasNavigator3D> to your simulation.

## Join the community

Ask questions, share what you’re building, and talk with other LSF developers.

<div class="trb-actions mb-4">
  <a href="https://discord.gg/mhwK2QFNBA"><i class="bi bi-discord me-2" aria-hidden="true"></i>Join us on Discord</a>
</div>

<a id="part-of-the-lsf-stack"></a>

## Part of the LSF ecosystem

Trailblazer provides navigation and character control in the Lockstep Simulation
Framework.

- Deterministic fixed-point math, transforms, and geometry.
  [FixedMathSharp](https://github.com/mrdav30/FixedMathSharp)
- Low-allocation collections, pools, and retained storage.
  [SwiftCollections](https://github.com/mrdav30/SwiftCollections)
- World topology, physical cell identity, and geometry proofs.
  [GridForge](https://github.com/mrdav30/GridForge)
- Explicit state transfer, record schemas, and wide simulation timing.
  [Chronicler](https://github.com/mrdav30/Chronicler)
- Deterministic physics for the optional 2D and 3D Navigator adapters.
  [Gravitas](https://github.com/mrdav30/Gravitas)

## Resources

- [Behavioral guides](guides/index.md)
- [Migration guide](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md)
- [Source, issues, and releases](https://github.com/mrdav30/Trailblazer)
- [Core and adapter test coverage](https://mrdav30.github.io/Trailblazer/coverage/)
