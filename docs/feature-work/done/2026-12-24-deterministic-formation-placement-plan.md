# Deterministic Formation Placement

**Completed on 2027-01-02. Follow-up to [movement groups and local steering](2026-12-22-movement-groups-and-local-steering-plan.md#g6--verify-crowds-recovery-and-cost).**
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

[Arrival range](../../site/guides/Pathing.md#endpoints) permits several acceptable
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

**Measured on 2027-01-01. Reviewed before F2.** See the
[replay inputs, results and limits](2027-01-01-formation-placement-controls.md).

| Host intent | F1 result | Recommendation |
| --- | --- | --- |
| Gather within reach | All ten could meet a radius of three by stopping in the doorway. | Use a radius when that doorway is an acceptable finish and sharing is allowed. |
| Follow a player | Reissuing every frame kept all ten Scheduled walkers waiting. Updating every 16 steps after at least one unit of change got all ten through and back with overlap allowed. | Let the host choose cadence, when to resume and when to attack. Keep pursuit independent of placement. |
| Staff seven stations | With seven scripted assignments, five or seven reached their stations depending on approach order. Three workers had no order in either case. | Offer distinct assignments only on request. Account separately for three workers without places and assigned workers still trying to reach theirs. |

### What to carry into F2

- **Separate choosing a place from switching the route.** With
  [64 walkers](2027-01-01-formation-placement-controls.md#shared-travel-and-distinct-finishes)
  and known places, Flow started the last walker on frame 44 using a
  shared approach and on 1,047 with individual routes from the start.
  Both ended in 64 distinct positions. A* also preserved its shared
  start time. Keep the place visible to the host early. Test a later
  route switch while the shared approach still helps.
- **Preserve access to empty places.** In the
  [seven-station queue](2027-01-01-formation-placement-controls.md#change-one-thing-at-a-time),
  changing only the within-column order left two of seven assigned
  workers blocked. With two rows even distinct goals could jam before
  the gate. Compare approach order and occupied passages. Leave queueing,
  yielding and physical response under host control.
- **Check accepted positions.** A movement-group offset can change,
  disappear or turn a walker back. A shared physics step can clip a
  move against a parked body and still allow moving peers to overlap.
  Keep direct and controller paths, registered arrivals, explicit
  retirement and the three [contact controls](2027-01-01-formation-placement-controls.md#contact-and-capacity).
- **Keep other causes visible.** Separate admission time
  ([#088](../benchmark-signal-hardening-backlog.md#trb-benchmark-088)),
  [reader pressure](../benchmark-signal-hardening-backlog.md#trb-benchmark-089),
  ticket waits, vetoes, first displacement and final spacing.
  A walker waiting on a route has not proved that a station is occupied.

F1 review chose to test opt-in placement for exclusive work while
keeping existing trek defaults.

## F2 — Prove assignment with public calls

**Measured on 2027-01-01. Reviewed before F3.** A host can choose a
place before departure and wait until there is room to approach it.
No new runtime API was needed to prove the handoff. See the
[public examples and replay controls](2027-01-01-formation-placement-controls.md#assignment-and-route-handoff).

| Order | What worked | What to preserve |
| --- | --- | --- |
| Pursue a player | Updating a shared region after meaningful movement kept ten pursuers moving when overlap was allowed. | Let the host choose contact rules, cadence and when to engage. No station allocation. |
| Staff a mine | [Seven places for ten workers](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/TopDownStationOrderTests.cs) needed seven route checks. [Two different profiles](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/SpatialStationAssignmentTests.cs) needed one exchange to place both. | Keep a stable candidate order and bound the checks. A worker without proof may still have a place. |
| March in ranks | On open ground all 64 reached their translated places under a position veto. Choosing each actor’s nearest free place got only 12 there in top-down. | Prefer the authored rank and file. Change travel order when space narrows and restore the intended shape beyond it. |

### One order for a squad

Separate the **travel objective** from **who belongs where**. In the
[64-walker gate](2027-01-01-formation-placement-controls.md#shared-travel-and-distinct-finishes),
sharing the approach and splitting beyond the opening got everyone moving
by frame 44 and into 64 distinct places by 184 with spatial Flow.
Individual goals from departure took 1,047 and 1,185. This run allowed
overlap. The [open-ground controls](2027-01-01-formation-placement-controls.md#pursuit-shared-travel-and-ranks)
show why directing every member toward the center can jam a solid squad.

Today a movement group coordinates local behavior. Each member requests
guidance. [Spatial Flow](../../site/guides/Pathing.md) can share a field
across covered origins. [Top-down Flow](../../site/guides/Pathing.md#planar-scheduling-rules)
can continue the search for compatible exact goals and still extracts
a route per origin. A* from different starts generally needs separate
paths. Keep each actor's clearance, accepted progress and pending
action independent.

[One search for a squad](2027-01-01-formation-placement-controls.md#one-search-for-a-squad)
worked under specific conditions. A covering origin first brought
spatial Flow down to one build across 64 initial requests. In a
separate top-down host, one centerline and 60 distinct leg checks
took a 4 × 4 squad through a two-wide gate and back into rank.
Closing one file invalidated eight paths while the centerline stayed
clear. The host knew when and where to narrow the formation.

Keep assignment independent of travel. Before adding automatic
formation travel, prove how a squad discovers usable width, narrows
to files, yields to a blocked member and reforms when there is room.
Compare against individual orders and shared Flow in both dimensions.
Count first movement and waiting as well as intact ranks and arrival.
Leave automatic regrouping out of pursuit and ordinary group orders.

### Decision for F3

We chose an opt-in standalone assignment batch over authored places.
Keep the first operation small. Share stable ownership and bounded
reassignment across top-down and spatial. Let each native path check
the resolved cell or foot, layer, traversal, clearance and policy.
Check footprints against other assignments, allowing tangency. The
examples start with mutually separated stations. Side-view stays out
of scope.

- Distinguish a provisional choice, a proven route, a place held for
  this order and physical arrival. Give the host an explicit result
  when work runs out. Avoid synchronous proof for the entire crowd
  ([large-order evidence](2027-01-01-formation-placement-controls.md#check-route-costs-before-assigning-a-crowd)).
- Keep the travel policy replaceable. The host can use exact orders,
  a shared approach or files. Recheck from accepted poses before the
  final leg. Preserve squad identity separately when exact orders
  leave the movement group. Don't apply another formation offset.
- In F4, test a failed handoff in both acquisition modes. A Scheduled
  replacement can retire an old route before the new result arrives.
  Decide how to preserve intent and claims without promising atomic
  route replacement.

## F3 — Make distinct placement optional and discoverable

**Implemented on 2027-01-01.** Use [one ordered batch](../../site/guides/NavSteering.md#choose-distinct-stations)
for exclusive posts. Keep the ordinary rally or pursuit order for a
horde. The [seven-station example](../../site/guides/Navigator.md#assign-seven-stations-to-ten-workers)
leaves three workers waiting. Both Navigators and standalone steering
accept the selected destinations directly. No controller flag or
additional trek overload is needed.

- Capture each `FormationMember` from its map, accepted center or foot,
  matching profile, policy and medium. `FormationPlacement.ForTopDown`
  and `ForSpatial` reject mixed batches before any route check. Each
  copies the crew and its ordered places. Prefer the authored order.
  F2's nearest-first march lost ranks. A worker can move one previous
  owner to a free alternative if both routes and footprints fit.
  A missed assignment does not prove that every arrangement would fail.
- Top-down checks centers on the published plane. Spatial checks exact
  foot anchors. Two different points in one cell can resolve to the
  same guide endpoint. Reject even a one-raw-unit mismatch. Allow bodies
  to touch and check vertical separation before comparing spatial radii.
  Keep side-view, medium changes and action routes outside this pass.
- `Advance` limits synchronous route checks. Resume on `Pending`.
  Read the station indices only on `Success`. A changed world, failed
  proof budget or unavailable reader exposes no partial assignment.
  Drop the batch if a captured actor changes. The host owns the order
  and rechecks final travel from accepted poses.
- The [placement controls](2027-01-01-formation-placement-controls.md#placement-batch-checks)
  cover a split aisle and a 1,000-member order. Skipping exhausted
  exchanges cut the aisle from 180 checks to 60. Even one successful
  check per worker is expensive at scale. Bound the whole order too.

## F4 — Keep assignments valid through change

**Implemented on 2027-01-01.** Share [one bounded table](../../site/guides/NavSteering.md#hold-stations-across-orders)
between competing orders. Claims follow the host order through travel,
leaving a group and arrival. They never grant clearance or block a route.
The host releases on departure, replacement, cancellation or teardown.

- [Vacancies and competition](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/FormationReservationTests.cs).
  Check the current footprint before searching a held place and again
  at handoff. A change during a pending pass invalidates it. Two finished
  passes can compete safely. The first claim in host command order wins.
  Three waiters, reversed registration, cancellation, stale release and
  republishing the same space under a different map ID and dimension
  all preserve ownership. A world reset ends the table's lifetime.
- [Route handoff](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/FormationHandoffTests.cs).
  A refused submission keeps the old order. A closed gate can refuse a
  top-down Immediate trek synchronously. Spatial in both modes and
  Scheduled top-down can lose the old route before learning of the cut.
  Reissue from the accepted pose. Keep or release claims explicitly.
- [Checkpoint](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/FormationCheckpointTests.cs).
  Stage saved orders in a fresh world before admitting waiters. Conflicting
  claims reject the staged restore. JSON and standard MemoryPack keep
  assignment, departure and handoff order. The approaching worker took
  one extra frame to reacquire at a center. F4 kept the record schemas.
  The [quarter-step reversal fix](../issue-tracker.md#trb-issue-203---a-restored-top-down-walker-backs-up-on-a-straight-leg)
  later changed the [walking checkpoint versions](../../MIGRATION.md#recreate-walking-checkpoints).
  F5 used fresh saves.

On Windows x64 .NET 10 Release, four launches per variant compared
64 top-down workers on an open 8 × 8 starting block with 64 distinct
places ten units east. Against `6f514c57`, batch setup went from
11,064 to 11,080 B for the table reference and change counter.
A reusable 64-place table and handle array used 4,712 B together.
Claiming and releasing all places added no warm allocation over the
searches (70,144 B A*, 68,096 B Flow). These short runs establish
storage costs. F5 tested larger tables and late vacancies.

## F5 — Verify cost, parity and adoption

Use [distinct stations](../../site/guides/NavSteering.md#choose-distinct-stations)
for a crew that needs them. A common goal still suits pursuit and
a radius still suits rally orders. The [seven-post host](../../site/guides/Navigator.md#assign-seven-stations-to-ten-workers)
limits work before dispatch. The host controls the approach, handoff,
waiting queue and physical response.

- [The gate](2027-01-01-formation-placement-controls.md#a-march-with-a-narrow-gate)
  took 154 frames to converge on one point. A* checks over two frames,
  shared Flow travel and individual final legs filled 64 distinct posts
  by frame 166. One search cannot establish clearance for a whole rank.
- Equal footprints let the batch skip proven overlaps after the first
  conflict. Both modes needed ten checks instead of 190 on duplicate
  stations. With 64 held posts the next 64 workers spent 64 pair credits
  instead of 4,096. A failed route remains specific to the worker.
- [Seven reachable posts](2027-01-01-formation-placement-controls.md#doorway-dispatch-with-physical-bodies)
  still left workers blocked under physics. Releasing the next walker at
  an accepted doorway crossing filled every post in both dimensions.
- A pathing reset can stop admission before the visible graph changes.
  Reject stale batches at that boundary and leave existing holders alone.
- [Scale and replay](2027-01-01-formation-placement-controls.md#f5-verification)
  support keeping placement optional. Track [many distinct goals](../benchmark-signal-hardening-backlog.md#trb-benchmark-091)
  and [sparse reservation tables](../benchmark-signal-hardening-backlog.md#trb-benchmark-092)
  separately. [Automatic formation travel](#one-order-for-a-squad)
  still needs evidence for narrowing and reforming.

Windows and Linux x64 passed Release and ReleaseLean, including full
reported line, branch and executable-method coverage for both assemblies.
[Replay checks](2027-01-01-formation-placement-controls.md#replay-and-adoption)
covered standalone and integrated movement, fresh saves and claim handoff.
Independent review caught repeated held-post checks and a first-order
retry that could look like a refusal in the example. Both were corrected.
