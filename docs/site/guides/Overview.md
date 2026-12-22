# Technical Overview

Trailblazer turns GridForge world geometry plus host-authored navigation
semantics into deterministic A* and flow-field guidance. Rendering, physics,
animation, terrain classification, and action execution remain host owned.

## Choose an entry point

- **I need a route.** Use [path queries](Pathing.md) and acquire a
  [guide](PathGuides.md) directly. Your host decides how to follow it.
- **I already move my own vehicle.** Use [standalone steering](NavSteering.md)
  to follow a route and report where the vehicle actually moved.
- **I only need to aim.** Run [standalone turning](NavTurning.md) with the
  actor's accepted orientation and the world clock.
- **I already have movement input.** Run a [standalone motor](NavMotor.md) with
  your own collision resolver. No map or guide is required. Choose the accepted
  orientation yourself or
  [compose a turn](NavTurning.md#turn-with-planar-motion).
- **I want an agent to follow a route.** Use [Navigator](Navigator.md) for
  spatial motion or `Navigator2D` for top-down and side-view motion. Both let
  you [choose controller modules](Navigator.md#choose-controller-modules). Keep
  guidance and occupancy when your vehicle supplies its own power. The
  [Gravitas adapter](Gravitas.md) can resolve motion in either dimension.

## One world, one context

Each `TrailblazerWorldContext` owns one active `GridWorld` binding, a
deterministic clock and the following services.

- `Pathing` admits maps, removals, overlays, and area policies and maintains the
  immutable navigation graph;
- `Guides` acquires A* and Flow leases synchronously or through a bounded,
  deterministic frame-spread queue;
- `Heightmaps` stores deterministic optional ground-height layers;
- [`Forces`](Gravity.md) publishes gravity and the ordinary fall speed limit for
  spatial and side-view actors at the start of each fixed frame.
- Navigators bind directly to the context while their registration coordination
  remains internal.

There is no ambient pathing manager. Hosts create or attach a context, publish
world navigation truth into that context, simulate it once per fixed frame, and
dispose it when every lease and controller is released.

## Fixed frames and long-lived time

`FrameCount` is a nonnegative `long`. `ElapsedTime` is a
`Chronicler.Timing.ChronicleTimestamp`: whole seconds plus an exact binary
fraction, measured from this context's origin. Publication, steering and motor
transactions use that same timeline. `DeltaTime` and `InvDeltaTime` remain
`Fixed64` values for ordinary motion integration.

Subtract timestamps to get a `ChronicleDuration`; do not first convert both
absolute times to Fixed64. Only convert a duration through
`FixedMathSharp.Chronicler.FixedChronicleTime` when a bounded calculation needs
it. Its checked and `Try` conversions make out-of-range intervals explicit.

This C# fragment assumes an active context:

```csharp
Chronicler.Timing.ChronicleTimestamp started = context.ElapsedTime;
context.Simulate();
Chronicler.Timing.ChronicleDuration elapsed = context.ElapsedTime - started;
long completeSteps = context.GetFrameCountForDuration(Fixed64.One);
```

`GetFrameCountForDuration` counts complete steps using the **currently
represented step size**. It rejects negative durations; it is not a conversion
to a historical frame index. Changing the rate affects future steps without
recomputing elapsed history. The actual accumulated step, not
`FrameCount / FrameRate`, defines time.

The clock never wraps or saturates. At frame or timestamp exhaustion,
`Simulate()` throws before publication, scheduled work or hooks advance.
`Reset()` restarts this context at zero, preserves its configured rate, and
invalidates outstanding clock-lifetime state. Reset/reinitialize live
controllers as part of the host's reset transaction; do not commit old prepared
motion in the new lifetime, even if the numeric frame is the same. Reset is not
rollback.

## What gets published

One immutable `NavigationMap` binds a stable map ID to one normalized GridForge
configuration. Its bake may contain a complete default cell, explicit cells,
physical connections, explicit transition definitions, and bounded procedural
transition rules.

For a physically present address, the effective cell is selected in this order:

1. overlay cell;
2. explicit baked cell;
3. map default;
4. no navigation cell.

The winner is one complete `NavigationCell`; media, capabilities, area, cost,
clearance, and flags do not merge field by field. GridForge independently owns
physical presence, blockage, prisms, and contacts.

## How cells become search states

Search keys are:

```text
(NavigationCellAddress, TraversalMedium)
```

One physical cell may admit Solid, Gas, Liquid, or more than one of them.
Ordinary movement retains medium. An authored semantic action may retain it
(such as a Jump) or change it (such as Liquid-to-Gas Takeoff).

Solid movement uses foot/surface anchors, portal proof, and step/drop limits.
Gas and Liquid movement uses centered body anchors and exact GridForge swept
coverage. Rectangular and hex-prism topology both use GridForge-issued direction
sets and geometry rather than local neighbor formulas.

## One query and cost model

`PathQuery` describes spatial A*/Flow requests. It contains start/end endpoints,
agent profile, area-policy key, exact start medium, target-media mask,
algorithm, finite work budget, transition permission, and optional Flow
settings.

Both algorithms evaluate the same canonical edges and fixed-point costs. A
transition contributes certified source approach, authored `ActionCost`,
certified destination exit, and destination enter costs. The semantic gap
between its two action positions has no movement-distance charge.

## Guidance never performs gameplay

A* returns `NavigationGuideLease` with `NavigationGuideStep` values. Flow
returns `NavigationFlowFieldLease` with `NavigationFlowSample` values. Each
value reports its exact medium. A transition value also carries a lease-specific
`NavigationTransitionInstruction`.

Top-down requests use durable cell addresses and a circle radius. Immediate and
scheduled A* and Flow can return a retained `NavigationTopDownGuideLease` with
an acquisition-local cursor over the selected centers. Opted-in actions carry a
lease-specific `NavigationTransitionInstruction2D`.

`Navigator2D` also coordinates host-resolved manual and guided side-view capsule
motion. Its native profile owns geometry and traversal permissions, motor
settings own speed, and the host supplies support witnesses and accepted motion.
Actors inherit the world's forces unless the host overrides them. Side-view
gravity and support act in the native X/Z plane. Both modes share frame
validation and accepted-cell occupancy publication.
[Guided swimmers and flyers](Navigator.md#guide-a-swimmer-or-flyer) change
medium through authored actions. The host supplies water contact or flight
permission separately from the map's route permissions.

The host approaches the source position, performs the action, and calls
`CompletePendingTransition(...)` with that exact instruction. Transient capacity
pressure preserves the held action; affected publication makes it stale. No
guide performs gameplay or physics implicitly.

## Changes publish at fixed-step boundaries

Hosts admit four operation families through `context.Pathing`:

- `NavigationMapCommitOperation`;
- `NavigationMapRemoveOperation`;
- `NavigationOverlayCommitOperation`;
- `NavigationAreaPolicyCommitOperation`.

Admission only enters bounded storage. `context.Simulate()` advances graph
maintenance and publishes eligible work atomically at a fixed-step boundary.
Receipts expose the terminal result and actual publication frame.

After maintenance, the context advances scheduled guide acquisition within
shared frame allowances, then invokes host simulation hooks. Queue submission
does not run a search. See
[Pathing](Pathing.md#spreading-acquisition-across-fixed-frames) for request
ownership, cancellation, capacity and the distinction between deterministic work
slices and elapsed-time guarantees.

Overlay transactions change addressed cells, connections, and explicit
transitions. Map replacement changes immutable bake/default/rule truth.
GridForge committed changes enter the same graph maintenance authority.

## How Navigator fits in

`Navigator` owns one exact `NavigationAgentProfile`, current host-reported
`TrekCondition`, one guided session, and at most one surfaced pending action.
After `context.Simulate()`, update physical contacts and prepare movement. Call
`Simulate()` on each controller. To use host propulsion, pass a distance budget.
For a [held action](Navigator.md#submit-a-held-action), pass the exact
instruction and proposed pose instead.

With steering and a motor installed, both controllers let the host
[choose a rate from the current leg](Navigator.md#choose-speed-on-a-guided-leg)
before the motor computes travel.

Resolve movement before calling `LateSimulate()` on each successfully prepared
controller. Read `LastCommittedCell` from the accepted pose. Finish the shared
frame with `context.LateSimulate()` after all commits.

Both Navigators publish the cell entered after motion. A version-only graph
refresh updates metadata without repeating an entry event. To react to a jump,
landing or change of control, subscribe to [`Motor.Events`](NavMotor.md#events).
These callbacks run after cell observers, even when the movement stays in one
cell. Standalone motors provide the same movement notifications without
requiring a map.

For Gravitas-backed physical movement, the optional `Trailblazer.Gravitas`
package supplies `GravitasNavigator2D` and `GravitasNavigator3D`. Both contexts
share a host-owned world. All Navigators prepare before one physics resolution,
then all commit accepted motion. Neither core acquires a dependency on the
other. See the [Gravitas integration guide](Gravitas.md) for the complete host
contract.

## Save durable intent, rebuild transient guidance

Trailblazer uses explicit Chronicler records and populate-existing-instance
loads. Hosts restore GridForge grids, maps, area policies, and overlays before
populating guided Navigators. Navigator records keep durable intent but not
graph payloads, guide cursors, dependencies, pending instructions, or committed
cell metadata. Fresh guidance is acquired only on a later simulation frame.

## Continue Reading

- [Getting started](GettingStarted.md)
- [Navigation maps](NavigationMaps.md)
- [Map authoring](MapAuthoring.md)
- [Map publication](MapPublication.md)
- [Pathing](Pathing.md)
- [Volume traversal](VolumeTraversal.md)
- [Transitions](Transitions.md)
- [Path guides](PathGuides.md)
- [Navigator](Navigator.md)
- [Serialization](Serialization.md)
- [Troubleshooting](Troubleshooting.md)
- [Migration guide](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md)
