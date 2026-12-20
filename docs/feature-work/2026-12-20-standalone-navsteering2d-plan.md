# Standalone NavSteering2D and Spatial Steering Parity

**Planned.** A host should be able to drive its own vehicle from a guide.
Start after [turning Phase 5B](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5b--compose-independent-motors-and-turns).
Prove the direct workflow in S1–S3 before
[Phase 5C](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5c--choose-controller-modules)
offers steering without an installed motor.

**Deliver a public `NavSteering2D`** for top-down and side-view. A direct
caller supplies actor state and movement, while `Navigator2D.Steering`
exposes the same implementation for integrated actors. Keep direct
[guide leases](../site/guides/Pathing.md) available to hosts that want
their own steering algorithm.

## S1 — Prove a route from public calls

Start with a top-down vehicle and a two-leg route. Use the existing tests
as host examples. Request a trek, read the first heading while stationary,
limit travel, reject the first step, then accept the retry and arrive.
Compare exact proposals, statuses and accepted progress against
[Navigator2D](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs).
Repeat with a side-view bend and a spatial actor. The direct host must
need no Navigator subclass, motor, turning instance or internal method.

Check the spatial contract before copying it. [NavSteering](../site/guides/NavSteering.md)
has a public heading operation, but
[query start](../../src/Trailblazer/Navigation/Steering/NavSteering.Requests.cs)
and [action completion](../../src/Trailblazer/Navigation/Steering/NavSteering.Simulation.cs)
are internal. Provide a validated standalone path for those operations
in both dimensions. Keep the same context, actor identity, profile,
medium and policy checks as the controller. Determine which host data
is needed for group participation and occupancy before requiring it
for a single actor.

## S2 — Extract one steering session per actor

1. Move route admission, acquisition, local visibility, rechecks,
   waiting, progress, arrival and stop into the session. Keep a single
   owner of each ticket, lease, connector proof and pending instruction.
   Forward existing Navigator entry points. Guard direct mutations of an
   installed session during a frame. Keep occupancy with the controller
   or direct host.
2. Sample one leg from the accepted origin. Return the desired heading
   and route constraints even when permitted travel is zero. Let the host
   or motor calculate a reachable step under speed, acceleration and
   physical limits. Check the proposed segment against that leg once
   under its existing budget. Never grant a second sample or a free proof
   to recover a heading.
3. Feed back the accepted pose, map, medium and relevant physical
   evidence. Distinguish waiting, blocked, partial, deflected, arrived,
   action required and invalidated. Preserve valid acquisition work
   while rejecting unproved progress. Prove clipped and off-route motion,
   abort and retry. Subscribe to committed notifications only once.
4. Migrate both integrated callers to the proven operations. Delete
   superseded state and algorithms. Share matching policy and lifecycle
   code. Keep native coordinates, capability checks and sweep geometry.

| Case | Behavior to preserve |
| --- | --- |
| [Top-down](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.Visibility.cs) | Resolve the source from the accepted center. Retain phased lookahead, connector checks, map-scoped groups and regional arrival. A formation offset cannot expand the arrival region. |
| [Side-view](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.SideViewGuidance.cs) | Validate the source and support, finite track, bends, rounded steps and carrier motion. Keep vertical control and accepted landing evidence outside steering. |
| [Gas and Liquid](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.Media.cs) | Check graph capability separately from current flight permission and water contact. Losing eligibility cannot consume an unexecuted leg. |
| [Actions](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.Actions.cs) | Deliver one exact instruction. The host executes the action. Complete only on matching accepted landing and medium evidence. Exercise mismatch, stale, retry and duplicate completion. |
| Spatial | Preserve direct routes, group behavior, recheck timing, collision feedback and existing profile and transition guards. |

## S3 — Verify scheduling, ownership and recovery

- Exercise A* and Flow with immediate and scheduled acquisition. Compare
  [planar connectors](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Connectors.cs)
  and [spatial connectors](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteeringConnectorTests.cs).
  Preserve native lease types, FIFO fairness, validation turns, byte
  ceilings and each algorithm’s adoption rules. Move the origin repeatedly
  while waiting. Keep support, carry, gravity and occupancy live with zero
  guided intent. Test budget boundaries and two actors sharing a payload
  with independent cursors.
- Cancel, replace a profile or trek, switch acquisition mode, invalidate
  the map, reset and dispose. Release resources exactly once, including
  completed unclaimed results. A failed replacement or load must leave the
  active journey usable.
- Persist durable trek and acquisition policy once. Restore eligible
  group IDs and rebuild live membership. Reacquire guidance from accepted
  state after world restore. Keep tickets, leases, cursors, proofs, live
  bindings and pending actions transient. Compare subsequent behavior
  with a host that reacquires from the same checkpoint.
- Exit when a direct host without a motor and the existing default
  Navigator complete equivalent journeys without duplicate sampling.
  Phase 5C then proves the same vehicle with a motorless Navigator.

## Verification and handoff

Capture a committed baseline and compare direct and integrated frames for
one and 64 actors. Measure time and allocations during acquisition, waiting,
steady travel, blocked steps and recovery. Match exact fixed-point traces
and retain zero allocations on existing warm paths.

Run the [repository checks](../../AGENTS.md#testing-workflow) for both
profiles and targets. Verify transactional JSON and standard MemoryPack
restore, core and adapter coverage, complexity and DocFX. Publish runnable
examples in [NavSteering](../site/guides/NavSteering.md) and
[Navigator](../site/guides/Navigator.md). Update XML, serialization and
[migration](../MIGRATION.md#unreleased) with call, schema and rebuild changes.

Record results, remaining differences and ownership changes here. Once
both features land, repeat the [guided rider journey](2026-12-20-top-down-platforms-plan.md#guided-rider-journey)
with the standalone steering session. S3 can close independently of platform work.
