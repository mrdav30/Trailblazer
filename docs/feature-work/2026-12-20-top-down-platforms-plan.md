# Top-Down Platforms

**Planned.** A guard standing on a rotating deck should ride with it
while watching a fixed target. Start after
[turning Phase 5B](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5b--compose-independent-motors-and-turns)
establishes how to combine movement and orientation. P1–P3 can proceed
independently of standalone steering and optional controller installation.

**Deliver independent attachment, carry and optional inherited yaw.**
A deck can move an actor even when Move or voluntary turning is paused.
A host that supplies no attachment must retain today’s top-down behavior.

## P1 — Establish attachment without grounding

Today [planar platform installation](../../src/Trailblazer/Navigation/Motor/Locomotion/Profiles/LocomotionProfile2D.cs)
is side-view only. Top-down [motion validation](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Frame.cs)
and [Gravitas](../../src/Trailblazer.Gravitas/GravitasNavigator2D.cs) use
`NavigationSupportStatus.NotApplicable`. Preserve that status, zero
vertical gravity and native X/Z movement.

- Extend the existing Platform capability where the contracts match.
  Make top-down attachment explicit and opt-in. The host identifies
  the carrier. Overlap alone cannot determine which deck an actor rides.
  Do not add a support cast, a terrain dependency or a second physics step.
- Start from [NavigationCarrier2D](../../src/Trailblazer/Navigation/Motor/Surface/NavigationCarrier2D.cs).
  Bind a stable ID and live lifetime to the last accepted carrier pose
  and local anchor. Capture one coherent current sample per frame.
  Define first attachment, missing sample, disabled Platform, detachment,
  switch and ID reuse. Never bridge two registrations with a displacement.
- First prove a stationary rider on a translating deck, then one offset
  from the pivot of a rotating deck. Publish the same deck snapshot
  before any rider prepares. Start with a kinematic deck that honors
  that pose for the step. Reuse the [planar anchor calculation](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.SideView.cs).
  Use the same local anchor at the old and new poses. An unchanged
  rotated deck must yield exactly zero displacement. Check both signs,
  a full revolution in steps, a pivot rider, the ±π seam and overflow.

## P2 — Compose motion and commit the accepted result

1. Separate anchor displacement, inherited yaw, voluntary aim and
   departure velocity. Prove translation with yaw inheritance off and
   on. Define whether a world-space lock compensates for yaw or follows
   the deck before fixing defaults. Test a quarter turn with a stationary
   world target, paused and omitted turning, a queued successor and an
   authored action. A lossy adapter must never credit a deck-induced
   offset as completion of the voluntary goal. Preserve upright side-view
   colliders and spatial quaternion order.
2. Resolve one combined proposal. A deck moves +2, a rider walks −1 and
   a wall rejects the entire +1. Net zero cannot identify how much carry
   succeeded. Compare [planar attribution](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Move.cs)
   with [accepted external motion](../../src/Trailblazer.Gravitas/GravitasNavigator3D.cs).
   Require explicit evidence or establish a deterministic bounded rule
   before using clipped carry for velocity, collision response or departure.
3. Re-anchor from the accepted rider and deck poses. If the resolver
   can clip the deck itself, require its final pose at commit or reject
   that configuration up front. Never carry rejected deck travel into the
   next step. Reject, clip, rotate and deflect independently. An abort
   preserves the last committed attachment. Exercise manual overrides,
   water, flight and actions that take control of the body. Specify when
   attachment releases and what can reacquire it.
4. Decide whether hosts can opt into momentum on departure. Compare a
   clean detach, clipped motion and a vanished registration. Transfer at
   most the eligible accepted velocity once. Preserve side-view horizontal
   jump transfer. Never turn passive carry into voluntary acceleration.

## P3 — Verify the shared world and replay

- Prove direct motor, composed host, Navigator and Gravitas behavior
  against the same poses. Use two riders on one deck in a single
  all-prepare, one-resolve, all-commit frame. Verify independent anchors,
  accepted occupancy across cells, callback order and retry after abort.
- Restore bodies before actors. Validate stable identity and carrier
  pose before rebinding the old anchor to a fresh lifetime, following
  [TransitState2D](../../src/Trailblazer/Navigation/Motor/Trek/TransitState2D.cs).
  Cover a changed pose, replaced carrier, missing carrier and invalid
  data. Never persist a live registration or apply the saved delta twice.
- Compare [side-view motor](../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DPlatform.Tests.cs),
  [planar adapter](../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Tests.cs)
  and [spatial adapter](../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.Contact.Tests.cs)
  behavior before sharing any calculation. Explain physical differences
  in the guides.

## Guided rider journey

Run this case through the default Navigator in P3. Repeat it with
[standalone steering](2026-12-20-standalone-navsteering2d-plan.md) once both features are available.

A guided rider waits for a scheduled route while a rotating platform
moves it across a cell boundary. Aim at a fixed point. Revalidate from
the new origin, clip the first step, restore mid-ride and depart. Prove
one carrier sample, one resolution and one committed cell update. Require
route evidence for every advancement even when carry reaches a waypoint.

## Verification and handoff

Capture a committed baseline. Compare warmed direct and integrated frames
for one and 64 actors with no attachment, a stationary deck, translation,
rotation, clipping and departure. Measure attachment and recovery separately
from steady travel. Match exact fixed-point traces and retain zero
allocations on existing warm paths.

Run the [repository checks](../../AGENTS.md#testing-workflow) for both
profiles and targets. Verify transactional JSON and standard MemoryPack
restore, core and adapter coverage, complexity and DocFX. Publish runnable
examples in [NavMotor](../site/guides/NavMotor.md),
[Navigator](../site/guides/Navigator.md) and [Gravitas](../site/guides/Gravitas.md).
Update XML, serialization and [migration](../MIGRATION.md#unreleased)
with call, schema and rebuild changes. Record results, physical differences
and ownership decisions here.
