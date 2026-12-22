# Movement Groups and Local Steering Parity

**Planned for top-down and spatial agents.** Send an RTS squad through a
gate toward a common destination. Give the units distinct legal formation
positions on open ground. Let them respond to nearby traffic without
steering through the gateposts, skipping an action or losing their route.
Run the same encounter with spatial walkers.

Side-view platformers stay out of scope. A ledge, ladder or jump has
different constraints from free movement on a plane. Keep side-view
guidance working without group registration, neighbor scans or new tuning.
Revisit only for a concrete platformer behavior with its own traversal rules.

## G1 — Separate formation targets from local steering

Capture a one-actor control, then run the encounter with two and 64 actors
before changing contracts. Run direct steering and Navigator with A* and
Flow, then repeat the bottleneck with scheduled acquisition. Record which
controls each mode supports today.

| Existing owner | Starting behavior |
| --- | --- |
| [Shared coordinator](../../src/Trailblazer/Navigation/MovementGroups/MovementGroupCoordinatorState.cs) | Membership, active slots, history, formation center and offsets. |
| [Top-down steering](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Groups.cs) | Embeds positions at the layer height, previews replacement and resolves offsets to admissible cells. Groups are scoped by destination map. |
| [Spatial steering](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs) | Maintains group targets and combines separation, alignment, cohesion and nearest-agent avoidance using registered neighbors. |

Use four controls. Test a lone actor, ungrouped traffic, a group with local
forces disabled and that same group with neighbors enabled. Record selected
slot, ordinary heading, adjusted heading, proposed movement, accepted pose,
route progress and arrival. Distinguish an inadmissible formation slot from
a valid cell unreachable from this actor. Reproduce each before deciding
whether to keep the old route, retry the common goal or reject replacement.
Preserve the [existing replacement checks](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Integration.cs).

## G2 — Audit and simplify actor and neighbor contracts

Give top-down and spatial hosts the same integration choices. Start from
the [actor and discovery split](done/2026-12-22-controller-composition-and-actor-identity-plan.md#c3--separate-actor-input-from-neighbor-discovery).
For each inherited or redeclared member, name the caller, the value it
needs and who owns that value. Check core, Gravitas, public examples and
available downstream hosts. Record any consumers that could not be checked.

| Contract | Decision to test |
| --- | --- |
| [`INavigate`](../../src/Trailblazer/Navigation/Navigator/Spatial/INavigate.cs) | At `ea729a78`, only `Navigator` implements it in this repository. Try implementing `ISteer` and `ISteeringNeighbor` directly. Check who needs both roles plus last position, rotation and forward through one type. |
| [`ISteer`](../../src/Trailblazer/Navigation/Steering/Spatial/ISteer.cs) | Preserve independent route following. Compare supplied speed with deriving it once from accepted velocity. Check fixed-point results, stuck detection and the cost of repeated magnitude calculations. |
| [`ISteeringNeighbor`](../../src/Trailblazer/Navigation/Steering/Spatial/ISteeringNeighbor.cs) | Preserve the GridForge typed scan constraint `IVoxelOccupant`. Verify a host body can supply radius and accepted velocity without implementing route steering. |
| [`Navigator2D`](../../src/Trailblazer/Navigation/Navigator/Planar/Navigator2D.cs) | Compare its direct interfaces and planar snapshots with the spatial design. Keep GridForge's embedded position at the scan boundary. Require a concrete caller for any `INavigate2D`, `ISteer2D` or planar neighbor contract. |

Prefer direct implementation when no caller needs the aggregate. Check
that identity, position and velocity agree through every view. Compare
existing actor state, narrow interfaces and snapshots for host bookkeeping,
copying, boxing, allocation and complete frame time against G1. Remove
redundant contracts, document breaking replacements in
[migration](../MIGRATION.md#unreleased) and compile the affected public
examples outside the friend assembly. Add a new contract with its first
production caller.

### Review standalone local steering

Start with [`NavSteering.ComputeCombinedSteering`](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Groups.cs).
Can a host driving its own motor avoid another actor with no path request,
guide lease, formation or Navigator? Then let the same actors join a group
and exercise separation, alignment and cohesion. Trace which steps need
group membership and which need only nearby bodies.

Compare keeping a public operation on steering with extracting an
independent module. Identify who owns tuning, scan scratch, membership
evidence and reset or restore. Choose the smallest design that lets direct
and guided callers share the calculation without a second scan or a
second actor binding. Record the decision here before G3. Prove it in G4.

## G3 — Discover eligible neighbors once

Keep direct route following usable without registration. Let a host
register its own discoverable body. An installed controller uses its
existing occupancy. Never create a second actor or ticket for the scan.

- Read the last committed identity, position, radius and velocity. Use
  GridForge for lookup and Trailblazer for eligibility. Keep planar steering
  in native coordinates. Filter unrelated worlds, layers, modes and retired
  lifetimes before ranking. Test equal group numbers across maps, including
  connected sectors. State when neighbors on opposite sides of a seam can
  interact. Avoidance can include agents outside the movement group.
- Verify a batch observes a consistent set of poses through preparation.
  Exercise a cell crossing, failed occupancy handoff, stale registration,
  disposal, reuse and a blocked actor. A missed ticket cannot grant passage.
- Trace actual scan work and storage. Check zero radii, disabled influences,
  empty cells, dense cells and coincident actors. Specify capacity and
  exhaustion behavior. Avoid a scan when no influence can contribute.
  Measure before adding a second index or cache.

## G4 — Share decisions and retain native geometry

1. Start with the [spatial steering tests](../../tests/Trailblazer.Tests/Navigation/Steering/NavSteering.Tests.cs).
   Drive the G2 encounter through public calls in both modes, then supply
   the same accepted states and intended headings through route following.
   Compare the local adjustment before route clearance. Verify one scan
   per active evaluation and no change to lease or slot ownership. Exercise
   a host that omits local steering entirely. Give top-down callers
   independent group and avoidance controls. Preserve the spatial defaults.
   Start planar avoidance as opt-in to protect existing replay trajectories.
2. Share neighbor eligibility, influence ranges, weighting and cancellation
   rules where equivalent. Keep native vector math and body clearance.
   Inspect spatial vertical separation and horizontal dodge behavior before
   reusing it for ground, flying or swimming agents.
3. Test separation, alignment, cohesion and avoidance separately, then
   together. Cover opposing forces, stationary starts, zero weights,
   very small speeds and exact overlap. A local force may shape a heading
   without owning throttle or erasing valid progress indefinitely.
4. Reverse insertion order for equidistant traffic and compare accepted
   traces. Establish stable tie selection and accumulation order. Preserve
   intentional slot ordering and document any change to spatial ties.
   Check that the first eligible candidate cannot hide a closer one.

## G5 — Verify the adjusted route in both directions

This is an investigation for spatial steering. A changed heading alone does
not establish a clearance defect. Trace the selected leg through
[spatial adjustment](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Simulation.cs),
[planar step validation](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Steps.cs),
the motor's travel limit and the final accepted motion.

- Put a neighbor on one side of a narrow passage and a blocked cell on
  the other. Keep the original leg clear. Make the adjusted centerline
  clear while the actor's radius overlaps the obstacle. Repeat in open
  ground and with no neighbor. Include a low ceiling for spatial bodies.
- Identify exactly which segment each entry point certifies. A heading
  alone has no travel distance. Where movement is certified, check the
  actual bounded voluntary segment after steering and before submission.
  Reuse the owning sweep, profile, medium, publication and work budget.
  Keep collision resolution, passive carry and host deviations explicit.
- Try the original leg only if it remains proven and eligible. Otherwise
  hold or return the existing retry or budget status. Never treat exhausted
  work as clear, restart the allowance or advance a cursor on an unproved
  deviation. Compare one-below and sufficient budgets.
- Exercise a scheduled moving-origin connector, stale publication,
  approach to a transition, arrival radius and accepted off-route push.
  No formation offset may replace a requested goal region. Preserve
  action ownership and require route evidence for advancement.

If spatial already provides the required guarantee, retain the counterexample
as a passing control. Otherwise correct the responsible owner and expose
the same bounded operation to direct hosts. Document where a host that
requests only a direction must supply its own clearance check.

## G6 — Verify crowds, recovery and cost

- Send a compact squad and a dispersed squad through the gate. Check
  slot changes, rejected and successful replacement, an unreachable offset,
  arrival, group switching, cancellation and rejoining. Keep live leases
  and peer offsets intact on refusal. Test a 64-agent sparse group after
  churn and a dense crowd with unrelated traffic.
- Restore mid-approach and while blocked. Rebuild transient membership
  and neighbor evidence in stable order. Compare with uninterrupted
  accepted poses, slot ownership and completion order. Test one shared
  Gravitas resolve, then repeat with host resolution and standalone calls.
- Measure setup, acquisition, first scan, replacement and steady movement
  separately. Compare G1, each phase and the final build for one and 64
  actors. Count candidates, cells, sweeps and budget failures alongside
  complete frame time and bytes. Include disabled steering and side-view
  controls. Revisit [sparse slots](done/benchmark-signal-evidence.md#trb-benchmark-009---large-sparse-movement-groups-warrant-scan-attribution)
  and [membership allocations](done/benchmark-signal-evidence.md#trb-benchmark-008---movement-group-updates-allocate-membership-records).
  Preserve existing warm allocation guarantees.
- Run [repository validation](../../AGENTS.md#testing-workflow) on Windows
  and Linux with pinned sources, both targets and profiles, raw coverage
  for both assemblies, JSON and standard MemoryPack replay, complexity and
  DocFX. Show the standalone encounter, integrated squad and clearance rules in
  [NavSteering](../site/guides/NavSteering.md#movement-groups) and
  [Navigator](../site/guides/Navigator.md). Update XML, adapter and
  serialization guidance and [migration](../MIGRATION.md#unreleased).
  Record the final interface decisions, local steering owner, spatial
  clearance finding and any changed replay order here.
