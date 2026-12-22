# Controller Composition and Actor Identity Parity

**Planned. Start with C1.** A host builds a vehicle from steering, a motor
and turning. It should be able to switch to a Navigator, or take those pieces
back under direct control, without rewriting acceleration, route checks or
acceptance rules. Compare equivalent actors in separate runs. Transferring
live leases between controllers is outside this work.

Use the [turning review](done/2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-8--verify-replay-cost-and-migration)
and [standalone steering](done/2026-12-20-standalone-navsteering2d-plan.md)
as the starting point. The differences below are questions to test before
changing public contracts.

## C1 — Drive the same route from public calls

1. Start in the existing [navigation tests](../../tests/Trailblazer.Tests/Navigation).
   Run a top-down vehicle and a spatial walker toward a short final leg
   with gradual acceleration. Aim independently, hold for a corner,
   clip one step and retry. Repeat on a side-view supported ledge.
2. Compare a direct host with the corresponding Navigator. Use only public
   operations in the example and compile it outside the friend assembly.
   Supply the same clock, contacts, rate, route, turn tuning and accepted
   motion. Record proposed travel, accepted pose and velocity, turn queue,
   waypoint progress, arrival frame and the following step.
3. Identify the first decision the direct host cannot reproduce. Check
   [spatial approach limiting](../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Traversal.cs)
   and the [planar distance calculation](../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Move.cs)
   reached via [MotorTravel](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.Motor.cs).
   Check for double sampling, applying the timestep twice and losing the
   distance limit when aiming in place.

Record the smallest failing call sequence or demonstrate the existing
public solution. Keep working examples in the current suite and guides.
Capture the starting commit, setup and warmed frame costs here before C2.

## C2 — Give each actor one identity

Trace the [context allocator](../../src/Trailblazer/Navigation/Navigator/NavigatorGlobalIdAllocatorState.cs),
[planar binding](../../src/Trailblazer/Navigation/PlanarActorBinding.cs)
and [spatial request validation](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Requests.cs).
Planar identity currently doubles as a reset-hook key. A spatial standalone
trek checks its actor ID, while the host guarantees uniqueness.

- Reserve a nonempty supplied or deterministically generated ID in the
  owning context. Check generated IDs against live explicit reservations.
  Define stable allocation order, exhaustion and reuse across world reset.
  Keep hook ordering deterministic without using hook names as the registry.
- One controller owns one reservation, including when steering is omitted.
  Installed peers borrow it. A standalone steering session owns its binding.
  Specify when a spatial session binds and when it can change actors.
  Motor-only and turning-only direct calls need no registration.
- Separate reservation from GridForge occupancy and movement-group slots.
  A host may register its own body. Do not double-register it or release a
  foreign ticket. Respect the [existing restore rules](../site/guides/Serialization.md#match-the-controller-installation)
  for a matching planar shell and spatial identity changes.
- Try duplicate IDs across modes, maps, explicit and generated IDs and
  independent contexts. Test rejected initialization, failed and successful
  load, cancellation, reset, pooling, disposal and late callbacks from a
  previous lifetime. A failure must preserve the original actor and route.

## C3 — Separate actor input from neighbor discovery

In `1bd7fe17`, `ISteer` already served ordinary steering and avoidance
without inheriting `IVoxelOccupant`. Inventory [today's interface](../../src/Trailblazer/Navigation/Steering/Spatial/ISteer.cs)
by consumer. The current route uses profile, pose and motion evidence for
admission and progress. The [neighbor scan](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs)
reads identity, position, radius and velocity. A planar Navigator already
implements `IVoxelOccupant`. Standalone planar steering accepts snapshots.

1. Prove a route with no occupancy ticket and no dummy neighbor or grid
   properties. Preserve stuck detection, profile validation and scheduled
   adoption. Compare a small actor snapshot with a narrow interface for
   copying, boxing, host work and allocation before choosing the shape.
2. Make discovery opt-in for direct hosts. Let an existing registered body
   supply the neighbor view. Keep grid embedding at the registration or scan
   boundary. Distinguish a navigation group from GridForge's scan group.
3. Check consumers of `INavigate` and existing GridForge scans before
   narrowing the interface. Preserve the Navigator's occupancy role.
   Prove a discoverable actor, an unregistered actor and a registered
   non-steering occupant in one world. Check layer and mode isolation,
   self-exclusion and the last committed velocity. Retain only contracts
   with a real consumer. Introduce a planar neighbor interface with its
   [first local steering caller](2026-12-22-movement-groups-and-local-steering-plan.md)
   if the planar route needs no such interface.

## C4 — Put each reusable decision on its owner

Use the C1 evidence to make the missing operations public. Prefer a small
input such as an approach point or a bounded leg over passing the whole
steering session to a motor. Keep existing frame and ownership checks.

| Owner | Responsibility to prove |
| --- | --- |
| Steering | Sample once, expose the route constraint, verify progress and own the lease and action stamp. |
| Motor | Compute feasible travel, acceleration, braking and physical response from intent, limits and accepted motion. |
| Turning | Propose orientation and advance its own queue from the accepted result. |
| Navigator or direct host | Order the calls, choose a guided rate and distribute acceptance or abort. |
| Host or physics adapter | Submit proposals, resolve once for the world and report actual motion and support. |
| Navigator or registered host | Publish committed occupancy and notifications once. |

Re-run C1 without copying internal calculations. Check both directions of
replacement, a motor without a map, guidance with host propulsion and a
turn without either. Leave controller-only bookkeeping with the controller.

## C5 — Align the simulation lifecycle

Use the manager's phase names for scheduled work. Map existing calls in
[Navigator](../../src/Trailblazer/Navigation/Navigator/Spatial/Navigator.cs),
[Navigator2D](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs),
both adapters and directly scheduled peers. The following is the intended
ordering for a shared physics world, expressed as host pseudocode.

```text
Execute ordered commands and capture inputs
navigation.Simulate() and physics.Simulate()
each actor.Simulate() in stable order
physics.LateSimulate() once for the world
each scheduled actor.LateSimulate() accepts its result in the same order
navigation.LateSimulate()
```

- Give both controllers an ordinary `Simulate` call. Select motor or host
  propulsion from the installation. Preserve the planar travel limit,
  facing, flight permission and carrier evidence. Resolve the difference
  between the spatial callback's direction and the planar callback's
  suggested displacement. Make units and responsibility for clearance
  explicit. Test a non-unit speed at two frame rates.
- Use `LateSimulate` for scheduled acceptance after resolution. The actor
  reads the resolved body or receives the accepted result from its host.
  Keep a clear result-bearing operation for direct resolvers and an explicit
  abort for failed submission. No actor may resolve a shared world alone or
  consume the same result twice. Never require both a late call and a
  second explicit commit for one result.
- Compare [planar action preparation](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.Actions.cs)
  with spatial host motion. Provide the same way to supply an exact held
  instruction and proposed pose where applicable. Check eligibility before
  submission, complete only after an accepted landing and allow retry.
  Preserve status reporting and upright side-view actions.
- For standalone modules called every frame, apply the same phase naming.
  Keep queries, commands and one-off decisions explicit. Test a manager
  that schedules a Navigator and another that schedules its peers directly.
  Never schedule an installed peer a second time.
- Keep one ordinary path per phase. Consolidate superseded wrappers and
  document call replacements. Align optional peer discovery across all
  seven installations. Prefer nullable properties with `Modules` for
  discovery. Check omitted versus paused peers and invalid operations.
  Keep presentation and engine callbacks outside the simulation library.

## C6 — Prove the complete host lifecycle

Run setup, initialization, command input, repeated fixed frames, deactivation
and reuse. Compare all three modes through direct hosts, Navigators and the
[Gravitas barrier](../site/guides/Gravitas.md#one-fixed-frame). Cover
immediate and scheduled routes, stale frames, failed submission, blocked
actions, controller replacement and a saved mid-turn with a pending route.
Check no duplicate lease, identity, occupancy, callback or frame advancement.

Compare one and 64 actors against C1 and the preceding phase. Separate
binding, teardown and retained bytes from warm idle, travel and blocked
steps. Match traces, preserve warm allocation gates and investigate losses.
Run [repository validation](../../AGENTS.md#testing-workflow) using pinned
sources on Windows and Linux, both profiles and targets, full raw coverage,
JSON and standard MemoryPack continuation, complexity review and DocFX.
Update the contributor call table, public XML, [Navigator](../site/guides/Navigator.md),
[NavSteering](../site/guides/NavSteering.md), motor, turning, adapter and
serialization guides and [migration](../MIGRATION.md#unreleased) as calls
change. Close with runnable direct and integrated examples and explain any
remaining difference.
