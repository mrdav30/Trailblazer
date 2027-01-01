# Deterministic Formation Placement

**In progress. Follow-up to [movement groups and local steering](done/2026-12-22-movement-groups-and-local-steering-plan.md#g6--verify-crowds-recovery-and-cost).**
Ten workers get one order to gather near a mine. If any reachable position
in range will do, start with `arrivalRadius`. If the mine has seven work
stations, the host needs to know which seven workers have a place and what
the other three should do. A horde pursuing a moving player may never need
a reserved destination at all.

## Choose the smallest useful contract

| Host intent | Start with | Evidence of success |
| --- | --- | --- |
| Operate one switch | An exact trek | The actor reaches the resolved endpoint. |
| Rally near a marker | A positive arrival radius | Accepted motion reaches a proved approach within range. |
| Pursue a moving target | A shared objective and host-directed updates | The crowd keeps advancing and responds when the target moves. |
| Hold a line or occupy separate stations | Optional placement for one order | Each assigned actor has a distinct legal place. The host sees who is waiting. |

[Arrival range](../site/guides/Pathing.md#endpoints) permits several acceptable
endpoints, including around a blocked center. Two searches can still select
the same endpoint. A movement-group slot identifies a member. An offset
expresses a preference. Physical occupancy records where the body actually
is. Only the last row calls for a guarantee about future use of a place.

Keep current calls and defaults. Joining a group, enabling avoidance or
installing Gravitas must never implicitly allocate places, widen a goal,
change contact rules or redirect manual input. Keep side-view platform
actions out of the first implementation.

## What to learn from games

- **Days Gone.** [Bend Studio described its sawmill demo](https://gamesbeat.com/how-days-gone-creators-built-the-horde-of-zombie-like-creatures-in-e3-demo/)
  in terms of local density and how routes through the environment shape
  pursuit. Test a player running through a choke point and reversing course.
  A few stragglers can coexist with effective pursuit. Measure the longest
  stalls alongside the progress of the crowd. The interview does not
  establish which search, reservation or collision algorithm shipped.
- **OpenRA.** [Its move activity](https://github.com/OpenRA/OpenRA/blob/release-20250330/OpenRA.Mods.Common/Activities/Move/Move.cs#L230-L266)
  checks proximity, whether the unit can stay and whether a blockage is
  temporary before giving up on further movement. Test a parked ally and
  a passing ally separately. Trailblazer must still honor the requested
  arrival condition when the host chooses to stop early.
- **Supreme Commander 2.** [Elijah Emerson describes sharing flow fields](https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter23_Crowd_Pathfinding_and_Steering_Using_Flow_Field_Tiles.pdf)
  across units heading to one objective. Measure how much route sharing
  survives when individual destinations are introduced near the goal.
- **Factorio.** [The developers described a collision experiment](https://www.factorio.com/blog/post/fff-316)
  when groups broke into individual attackers. They kept separation while
  removing collisions between biters. Compare host-selected contact rules
  on identical orders. Record overlap as well as throughput.

## F1 — Establish when a radius is enough

**Measured on 2027-01-01. Awaiting design review before F2.** See the
[replay inputs, results and limits](done/2027-01-01-formation-placement-controls.md).

| Host intent | F1 result | Recommendation |
| --- | --- | --- |
| Gather within reach | All ten could meet a radius of three by stopping in the doorway. | Use a radius when that doorway is an acceptable finish and sharing is allowed. |
| Follow a player | Reissuing every frame kept all ten Scheduled walkers waiting. Updating every 16 steps after at least one unit of change got all ten through and back with overlap allowed. | Let the host choose cadence, when to resume and when to attack. Keep pursuit independent of placement. |
| Staff seven stations | With seven scripted assignments, five or seven reached their stations depending on approach order. Three workers had no order in either case. | Offer distinct assignments only on request. Account separately for three workers without places and assigned workers still trying to reach theirs. |

### What to carry into F2

- **Separate choosing a place from switching the route.** With
  [64 walkers](done/2027-01-01-formation-placement-controls.md#shared-travel-and-distinct-finishes)
  and known places, Flow started the last walker on frame 44 using a
  shared approach and on 1,047 with individual routes from the start.
  Both ended in 64 distinct positions. A* also preserved its shared
  start time. Keep the place visible to the host early. Test a later
  route switch while the shared approach still helps.
- **Preserve access to empty places.** In the
  [seven-station queue](done/2027-01-01-formation-placement-controls.md#change-one-thing-at-a-time),
  changing only the within-column order left two of seven assigned
  workers blocked. With two rows even distinct goals could jam before
  the gate. Compare approach order and occupied passages. Leave queueing,
  yielding and physical response under host control.
- **Check accepted positions.** A movement-group offset can change,
  disappear or turn a walker back. A shared physics step can clip a
  move against a parked body and still allow moving peers to overlap.
  Keep direct and controller paths, registered arrivals, explicit
  retirement and the three [contact controls](done/2027-01-01-formation-placement-controls.md#contact-and-capacity).
- **Keep other causes visible.** Separate admission time
  ([#088](benchmark-signal-hardening-backlog.md#trb-benchmark-088)),
  [reader pressure](benchmark-signal-hardening-backlog.md#trb-benchmark-089),
  ticket waits, vetoes, first displacement and final spacing.
  A walker waiting on a route has not proved that a station is occupied.

F1 used existing APIs. Decide whether to prototype opt-in placement
for exclusive work while keeping the current defaults.

## F2 — Prove assignment with public calls

Use the existing test project to model a host issuing one order. Give it
an ordered set of authored positions first. Compare that with a bounded
nearest-available search around the marker. Reuse the [destination probe
work](2026-12-07-navigation-destination-probes-plan.md) for placement checks
where available. A valid location still needs a route from this actor.

- Keep the original objective, assigned endpoint and accepted pose separate.
  Resolve top-down centers on the selected layer and spatial feet on the
  selected surface. Check map, medium, clearance, profile, area policy and
  overlapping footprints, including mixed radii and exact tangency.
- Before issuing distinct treks, verify how per-actor endpoints affect
  membership. Local forces currently identify peers by group and shared
  destination. Compare keeping a common approach until the final leg with
  assigning places up front. Preserve peer intent without silently grouping
  unrelated orders or letting an offset move an assigned endpoint again.
- Start with stable actor order and deterministic candidate ties. Include
  a case where actor A can reach either station and B can reach only one.
  Compare a bounded reassignment with greedy selection. Distinguish a
  poor assignment from genuine lack of space. Measure successful assignments,
  crossings, route checks and work before choosing the algorithm.

Review the smallest working host example before adding API. If the host can
already express the policy cleanly, publish the example. Otherwise identify
exactly which shared decision or lifecycle the library must own.

## F3 — Make distinct placement optional and discoverable

Prototype one standalone operation for a batch and one way to use it with
either Navigator. Keep normal trek calls unchanged. Show the common rally
and the seven-station order side by side. A reader should be able to issue
either without reaching through steering or configuring a motor.

- Start with the shared assignment rules from F2 and native geometry in
  each dimension. Let the host specify the permitted area or supply ordered
  places. Compare nearest available with preserving current offsets. Add
  public options only for materially different outcomes.
- Return stable per-actor results. With seven usable places, offer seven
  assignments and identify the three unassigned actors. Never send those
  three toward the occupied center. Let the host wait, cancel, issue a new
  order or explicitly enlarge the area. Never report full capacity for an
  incomplete search, pending proof, stale publication or exhausted budget.
- Decide whether a convenience call earns its place by implementing both
  direct and controller examples. Reject duplicate overloads, per-agent
  flags and mandatory reservation state for callers who never opt in.

## F4 — Keep assignments valid through change

Test the proposed lifetime before committing the contract. Hold a place
through arrival while the order owns it. Release on explicit departure,
successful replacement or teardown. Define whether leaving a movement
group ends the order. A reservation must not act as a physical obstacle.

- With three waiting workers, free one station. Admit one eligible waiter
  in a documented order, once the place is physically usable. Repeat with
  reversed registration, cancellation, a stale release and two competing
  squads. Scope claims to the correct world and physical space.
- Refuse a replacement without losing the prior order, lease or claims.
  Recheck a changed map, lost permission, displaced actor or invalidated
  route. Never reuse a proof for another body or silently advance an action.
- Checkpoint while approaching, waiting and occupying a place. Decide
  which intent and ownership must persist. Rebuild transient evidence in
  stable order. Match uninterrupted assignment, release and arrival traces.
  Validate before mutation and document any record change.

## F5 — Verify cost, parity and adoption

Repeat F1 with placement disabled and enabled. On the
[reversed 64-walker Immediate Flow gate](done/2027-01-01-formation-placement-controls.md#existing-offsets)
use Z = 5, 64 rays, default weights and the default recheck countdown.
Compare assignments, workers without a place, distinct legal finishes,
accepted spacing, field sharing and last arrival against frame 154.
Report how much of R2's historical 215 → 162 gain survives as well.

Bound candidate generation,
route proofs, reassignment and retries explicitly. Avoid an all-pairs path
search or a complete reassignment on every frame. Measure setup, first
assignment, replacement, release, warm allocations, retained bytes and
worst complete frame alongside typical frame time. Count distinct Flow
payloads, accepted steps, idle actors and physical contacts. Record the
first scale that misses the host's frame budget and the responsible work.

Verify identical replay across Windows and Linux, Release and ReleaseLean,
including JSON and standard MemoryPack. Run [repository gates](../../AGENTS.md#testing-workflow),
independent review and the guide build. Publish a short decision table in
[NavSteering](../site/guides/NavSteering.md#movement-groups) and a working
example in [Navigator](../site/guides/Navigator.md). Document capacity,
release and retry semantics in XML. Update migration guidance for any
changed contract. Keep the ordinary exact, ranged and pursuit examples
free of placement setup.
