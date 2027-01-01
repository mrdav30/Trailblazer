# Deterministic Formation Placement

**Proposed follow-up to [movement groups and local steering](done/2026-12-22-movement-groups-and-local-steering-plan.md#g6--verify-crowds-recovery-and-cost).**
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

Start from the [G6 crowd controls](done/2026-12-22-movement-groups-and-local-steering-plan.md#g6--verify-crowds-recovery-and-cost).
Run the same orders through standalone modules and both Navigators. Keep
the same starting poses, stable actor IDs, fixed step and obstacle layout.

Start with the [D5 controls](done/2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#what-the-host-sees).
Keep placement disabled for this replay. At 32 Hz, 16 of 64 spatial
walkers started in range. After a distant edit, the other 48 started by
frame nine for A* and seven for Flow. Grouped Flow gave 38 distinct
final poses but 619 overlapping pairs with default weights and no
physics. On the planar line, 64 grouped top-down walkers had four
destinations with an exact order. Radius three let all 64 stop at X = 15
even when the center at X = 18 was open.

Replay the [#081 controls](done/benchmark-signal-evidence.md#crowd-baselines)
before changing placement. The `edits` command retains the D5 opening and
bypass. Compare `gate` with `pursuit` for 64 walkers. Replacing a cold
Flow order on frames 17, 33 and 49 delayed the first displacement from
17 to 51. Separate time waiting for the latest order from time on an
approach. Check both first motion and the final pair count when changing
the cadence or requiring a minimum target displacement.

Separate first movement from arrival and the time spent finding a place.
Count already satisfied orders, bodies still registered after arrival,
distinct accepted positions and pairs strictly closer than the sum of
their radii. Repeat the no-edit, distant edit, blocked center and closed
gate cases. Keep omitted collision handling separate from physical
support and the host's decision to retire or retain arrived actors.

1. Give ten actors one stationary goal. Retain the first arrival. Compare
   exact travel, positive radii of one and three cell widths and existing
   formation offsets. Hold the body radius at ⅜ of a cell for the first
   run. Repeat with room for ten and then seven. Record distinct accepted
   poses, valid arrivals, blocked frames and continued attempts after
   settling. Check whether the first row stops in the gateway and blocks
   access to empty space behind it.
2. Move the goal past a narrow gate, then reverse it. The host decides
   when a new order supersedes the old one and who may attack. Compare
   target updates every frame with a bounded cadence and movement threshold.
   Move the player just inside and outside the stopping distance. Compare
   a single threshold with a wider resume distance chosen by the host.
   Count order replacements, obsolete work, frames to first movement,
   units through the gate, time to turn back and the fraction making no
   progress over a fixed window.
3. Compare A* and Flow, Immediate and Scheduled, at 1, 10, 100 and 1,000
   actors. Keep density constant by growing the starting area, then
   increase density in a fixed arena. Separate guidance alone, a host that
   prevents overlap and one shared Gravitas resolve. Report refused
   registrations, capacity limits and unfinished work. Avoid placing the
   whole crowd in one voxel.
4. Replay [R2's reversed Immediate Flow gate](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r2--decide-when-a-shortcut-earns-the-switch)
   with 64 walkers, the opening at Z = 5, 64 rays, default weights and
   the default recheck countdown. Reversing the start assignments on
   this layout exposed a tradeoff. From `3e0c0ddc` to `d4c4ecbd`, last
   arrival improved from frame 215 to 162 while offset finishes fell
   from 11 to six (12 to seven distinct endpoints). Keep the latter run
   as the placement-disabled control. With placement enabled, check
   distinct legal assignments, accepted spacing, unassigned actors,
   field sharing and last arrival. Measure how much of the 53-frame
   gain survives. Offset counts alone cannot prove exclusive use.
5. Repeat the [close passes from #192](done/issue-evidence.md#trb-issue-192---spatial-avoidance-repeatedly-turns-away-and-snaps-back).
   Across 96 gates the last approach targeted an offset 61 times before
   the change and 33 times after. Counting the accepted positions at
   arrival gives 57 and 29. Record both separately. The reversed Immediate
   Flow control above ended on 154 with no off-center arrivals.
   [R6 under the original limits](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#compare-the-whole-journey-with-r1)
   found 56 offset approaches and 52 off-center arrivals. Repeat with
   current defaults before comparing placement. Compare 80, 88 and 100
   walkers at the wall. Separate overlap en route from spacing at arrival, then
   repeat with contact resolution. A reserved destination cannot prevent
   overlap on the way there.
6. Compare [M6’s shared and distinct goals](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#recovery-and-spacing).
   One Flow field per place delayed the last start from 44 to 1,143.
   Try a shared approach with a short individual finish. On the
   13-walker top-down group 7 replay, count occupied positions and
   turnbacks after passing a slot. Both builds used six positions.
   The walkers from X = 3 and 1 turned back from 17 toward 13 and 12.
   Preserve early movement and check whether assigning places sooner
   prevents those reversals.

Keep pursuit and ordinary rallies on the simplest successful path. If
the problem is blocked recovery, scheduling or collision cost, route the
evidence to that owner. Proceed to F2 for a demonstrated need for exclusive
positions. Carry the seven-station example through every subsequent phase.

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

Repeat F1 with placement disabled and enabled. Bound candidate generation,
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
