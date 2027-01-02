# Formation placement controls

[F1](2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough)
on Trailblazer `ab238102`, Windows x64, .NET 10.0.16. Use the
[#081 source pins](benchmark-signal-evidence.md#crowd-baselines).
We used disposable hosts against the pinned assemblies. Frames count
simulation steps, not processor time. The [crowd commands](../../benchmarking.md#whole-crowd-replays)
cover the original gate, edit, pursuit and wall cases. The variations
below describe how to reproduce the additional controls.

## What counts as success?

- Count a start at the first nonzero accepted displacement. Use the
  steering arrival signal for completion. Check the accepted foot or
  center against the requested range. Count distinct poses and pairs
  strictly closer than the sum of their radii separately.
- Keep arrivals in place unless explicitly retiring them. Spatial hosts
  verify registration with the GridForge ticket. Direct top-down
  steering uses accepted centers and velocities. An active pair
  includes two walkers still short of arrival at the start
  of a step, even when waiting. Five overlapping samples contribute
  five pair-frames. Final pair counts use one sample including arrivals.
- Prepare everyone before committing in ascending ID order. The strict
  host rejects a whole proposal if the new center overlaps an earlier
  accepted center or a later actor’s starting center for this frame.
  Tangency is allowed. This checks end positions only. It neither sweeps
  nor pushes. Keep the [G6 swept checks](2026-12-22-movement-groups-and-local-steering-plan.md#g6--verify-crowds-recovery-and-cost)
  as a separate control.
- Compare steering and motor with Navigator in space. Compare direct
  steering with a steering-only Navigator2D in top-down. For the rooms,
  use 32 Hz, speed four, radius ⅜, GUIDs 1 through 10 in the first field,
  no turning or transitions. Use the [G6 spatial tuning](2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
  and the [#081 gate](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationCrowdScene.cs)
  profile and query budget. Top-down uses a unit Solid layer, Jump
  capability, a maximum step of ⅛ and the last accepted velocity. Use
  `NavigationWorkBudget(65536,128,128,1024,512,128,128,128,8192,16384,0)`
  for top-down rooms and lines. Use default world limits unless specified.

## Ten workers and a doorway

Walk on X = 0…9, Z = 0…11. The only door is (10, 5). The room contains
(11, 5) and X = 12…14 at Z = 4…6. Remove X = 14 to leave seven stations.
These are authored work positions. The door is traversable and within
three units of the marker (13, 5), but the host doesn't count it as a
station. Fill X = 8 then 7 at Z = 5, 4, 6, 3, 7 in that order.
Run for 256 frames. Check exact, radius one and radius three without
a group. Repeat exact and radius three with group 7. In space also
repeat radius one with group 7. Retain the first arrival.

For Scheduled Flow, both rooms gave the same results. Orders are ungrouped unless marked.
Pairs count the final unrestricted crowd. The last column applies the
strict host to the same orders.

| Order | Spatial arrivals / distinct / pairs | Top-down arrivals / distinct / pairs | Arrivals with veto, either mode |
| --- | ---: | ---: | ---: |
| Exact | 10 / 1 / 45 | 10 / 1 / 45 | 1 |
| Radius one | 10 / 2 / 45 | 10 / 1 / 45 | 1 |
| Radius three | 10 / 3 / 45 | 10 / 1 / 45 | 1 |
| Exact with group 7 | 10 / 4 / 36 | 10 / 6 / 10 | 1 |

A grouped exact approach can end at a proved offset. For the ungrouped
exact order all ten reached the marker when overlap was allowed.
All ten radius-three arrivals were in the doorway. With vetoes nine
walkers still attempted every one of the last 32 steps (288 refusals).
The arrived worker stopped requesting motion. In space this same doorway pattern
held across A* and Flow, Immediate and Scheduled. Removing the center
made exact orders report `InvalidEnd`. Both radii still admitted all
ten without contact, and every regional arrival was in range. Spatial
registration checks passed. A sealed top-down gate instead gave ten `NoPath`
results. Neither obstacle is evidence of seven occupied stations.

### Change one thing at a time

Queue the ten along Z = 5 at X = 9…0. With radius three and the strict
host, the leader parked at (10, 5) and the second top-down walker
stopped at X = 9¼. No station was occupied. Retiring each spatial
arrival instead of parking it let all ten finish at the door by frame
230. Repeating retirement with the two-row start still admitted only
one. A jam can precede the destination.

As a control, give each worker a fixed, exact, ungrouped station,
farthest column first. Within each column issue Z = 6, 4, 5, then use
(11, 5) last. Leave the last three workers without orders in the seven
case. This is a scripted input with known assignments.

| Strict host, places filled by frame 256 | Ten | Seven |
| --- | ---: | ---: |
| Top-down Scheduled Flow, two rows | 1 | 1 |
| Top-down Scheduled Flow, queue | 10 by 94 | 7 by 67 |
| Same queue, change Z order to 6, 5, 4 | 8 | 5 |
| Spatial Immediate Flow, queue | 10 by 141 | 7 by 98 |
| Spatial Scheduled Flow, queue | 2 | 2 |
| Spatial A*, either acquisition mode, queue | 2 | 2 |

The successful top-down queues had six and five rejected steps and no
accepted overlaps. The three workers with no orders waited at X = 2, 1, 0.
They never attempted a route. Swapping the order left two workers blocked during
all 32 tail frames. In the spatial ten-place Scheduled Flow queue, the
third walker near (9.00, 5.61) tried to move south as the fourth near
(8.56, 4.95) tried to move east. Either move violated spacing.
Their assigned destinations were still free.

## Repeated regional admission

Repeat the ten-place two-row order with radius three, Scheduled, no
group or contact. Compare a single-layer rectangular grid with the
#081 volume from (−1, −1, −1) to (22, 3, 12). Keep the same Solid
floor. First author only the walkable cells. Then give the remaining
addresses at X = 0…21, Z = 0…11 in those layers explicit Gas-only
slots. The request permits only Solid travel. Use the filled map only
to isolate the cost of missing slots.

| Grid and slots | Candidate checks A* / Flow | Last start A* / Flow | Last arrival A* / Flow |
| --- | ---: | ---: | ---: |
| Volume, floor only | 2,470 / 3,211 | 80 / 103 | 118 / 150 |
| Volume, explicit exclusions | 265 / 299 | 15 / 13 | 62 / 69 |
| Single layer, floor only | 500 / 650 | 18 / 23 | 58 / 74 |
| Single layer, explicit exclusions | 59 / 62 | 9 / 7 | 54 / 63 |

Every row took ten A* builds and 324 expansions or four Flow builds
and 36 expansions. Restricting the agent profile to Solid alone also
repeated the floor-only results. [Endpoint resolution](../../../src/Trailblazer/Pathing/Search/Admission/NavigationEndpointResolutionWork.cs)
marks an absent slot because an insertion could add another legal goal.
On this baseline that also prevented saving the scan. See the
[#088 replay](benchmark-signal-evidence.md#partially-mapped-goal-regions)
for the same room with sharing and the original invalidation rules.

## Pursuit and stop distance

Use the same ten starts and group 7 with an open floor beyond the
gate. Pursue a marker on Z = 5 with radius one. Move X from 9 to 16
in eighths on steps 1…57, hold through 160, then return to X = 4 by
256. Run 400 steps. On a replacement submit from each current foot.
Count replacements while awaiting guidance separately. That count
cannot tell how much work survived in shared caches.

| Scheduled, unrestricted | First / last start | Replaced while waiting / total | Beyond gate at 160 | Back across by 400 |
| --- | ---: | ---: | ---: | ---: |
| A* or Flow every frame, including holds | none | 3,990 / 3,990 | 0 | 0 |
| A* each ⅛ of movement | 60 / 77 | 1,510 / 1,520 | 10 | 10 |
| Flow each ⅛ of movement | 69 / 80 | 1,510 / 1,520 | 10 | 10 |
| A* every 16 frames if displaced ≥ 1 | 4 / 19 | 3 / 100 | 10 | 10 |
| Flow every 16 frames if displaced ≥ 1 | 12 / 20 | 37 / 100 | 10 | 10 |

Count crossing at X ≥ 10½, return at X ≤ 9½. Under the last policy the
first reverse order came on frame 177. All ten stepped west 3–14 frames
after it. By frame 192, zero A* walkers and six Flow walkers had made
no net westward progress since 160. Immediate got all ten across and
back with that policy too. With the strict host only six Scheduled A*
walkers and one Flow walker crossed by 160. One of each returned.
In the unrestricted Scheduled runs that tracked each eighth or checked
every 16 steps, all 45 pairs overlapped at the end. The every-frame
runs had zero overlapping pairs because nobody moved.

In the [#081 pursuit](benchmark-signal-evidence.md#how-many-walkers-move-at-once)
all 64 cold Flow walkers waited through three replacements. First
movement was on 51 versus 17 for the stationary order. Choose a cadence
and minimum displacement for the host's target speed. The example above
can leave the last submitted marker behind the player. Check the live
range separately before attacking.

For a walker at (6, 5), alternate the marker between X = 6⅞ and 7⅛
every eight frames for 128 frames. With a stop distance of one, resuming
beyond one caused one replacement and seven moving steps. Resuming
beyond 1¼ caused none. Both algorithms and acquisition modes agreed.
The host owns whether to resume and when an interaction is legal.

## Shared travel and distinct finishes

Repeat [M6](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#recovery-and-spacing)
with 64 ungrouped walkers, zero local weights and fixed Scheduled pacing
(65 tickets, 128 readers per pool, 16 candidate, 64 operation and 256
edge credits). For actor i, set j = 63 − i. The shared order ends at
(16, 5). The individual order ends at (12 + j mod 8, 1 + floor(j / 8)).
On the split trip, replace once before the next frame after accepted
X reaches 11. Submit the same algorithm from the current foot. All 64
places are known in advance. Travel distances differ.

| Algorithm and orders | Builds | Last start | Last arrival | Active pair-frames | Final pairs |
| --- | ---: | ---: | ---: | ---: | ---: |
| Flow shared | 8 | 44 | 196 | 16,571 | 2,016 |
| Flow individual | 64 | 1,047 | 1,185 | 2,390 | 0 |
| Flow split | 8 | 44 | 184 | 13,161 | 0 |
| A* shared | 56 | 35 | 179 | 19,755 | 2,016 |
| A* individual | 64 | 59 | 202 | 13,914 | 0 |
| A* split | 56 | 35 | 174 | 15,504 | 0 |

Flow switched on frames 49…156 and A* on 45…139. Each added 128 waiting
actor-frames over sharing alone. A public-only client reproduced the
split. M6's original individual Flow last start was 1,143. Use 1,047
for this revision. Individual orders reduced overlap in travel most.

Now enforce the strict host for 1,536 frames. Shared, individual and
split Flow finished **1, 2 and 1** respectively. Only one walker reached
the switch for split Flow. In all three A* trials no walker reached
the switch or a station. Every unfinished actor still wanted to move with
no acquisition pending. Measure doorway access independently of which
place each worker owns.

### Existing offsets

- [R2’s reversed Immediate Flow gate](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r2--decide-when-a-shortcut-earns-the-switch)
  with Z = 5, 64 rays, default weights and recheck countdown finished
  on 154 at one point, with 55,133 active pair-frames and 2,016 final
  pairs. R2's earlier 215 → 162 comparison gave up five offset finishes.
  Preserve the current control when checking any future tradeoff.
- Repeat [#192](issue-evidence.md#trb-issue-192---spatial-avoidance-repeatedly-turns-away-and-snaps-back)
  with [R6's limits](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#compare-the-whole-journey-with-r1)
  and current defaults. R6 allowed 64 tickets,
  1,024 candidate credits and 64 operations. Count a direct approach
  away from the shared end on the last sample before arrival separately
  from the accepted final pose. All 6,144 walkers arrived in each
  96-crowd matrix. Offset approaches / accepted off-center arrivals
  were 56 / 52 and 32 / 28 respectively. The worst last arrival went
  from 215 to 209, while final overlapping pairs across all crowds rose
  from 190,924 to 192,224.
- [M6's top-down group 7](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-changed-for-planar-walkers)
  issued 1, 2, then 10 Scheduled Flow orders from X = 12…0 to 18.
  Under M6 limits first through last movement started on absolute
  steps 2…8 and the last arrival was on 50. Defaults gave 2…5 and 41. Both had
  six final positions and ten pairs. Under M6 limits, four walkers from X = 3, 2, 1, 0
  reversed after reaching 17, 16½, 17, 13½. Giving the same final X
  values (18, 17, 17, 16, 16, 15, 18, 18, 18, 13, 13, 12, 12) as
  ungrouped exact orders up front finished on 33 under M6 limits with
  no reversals. This also removes group forces.

## Live map controls

The [#081](benchmark-signal-evidence.md#publication-and-recovery) gate,
pursuit and edit cases repeated twice with matching traces. For the
[D5 edits](2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#what-the-host-sees)
use the forward group, radius three and default weights. Prime before
the edit, keep all bodies and count the 16 already in range. Each
entry gives A* / Flow.

| Spatial order | Last start | Last arrival | Positions | Pairs |
| --- | ---: | ---: | ---: | ---: |
| No edit or distant edit | 9 / 7 | 86 / 89 | 35 / 38 | 621 / 619 |
| Suppress center | 34 / 16 | 130 / 99 | 35 / 35 | 621 / 620 |
| Close gate, leave bypass | 51 / 16 | 234 / 204 | 38 / 48 | 715 / 709 |

On the 64-walker top-down line at 16 Hz (radius ¼, step ½, group 7,
X = i mod 8 toward 18), exact travel gave four positions and 931 pairs.
Radius three gave one position at 15 and 2,016 pairs with the center
open, missing or removed on step four. The live edit finished on 55 / 42.
Repeated origins intentionally reproduce D5. Use distributed starts
for the scale tests.

## Contact and capacity

Use one Gravitas resolve between all prepares and all commits, CCD
kinematic bodies, a physical barrier and spatial floor. In both modes a
parked peer stopped a walker from X = 4 toward X = 6 near X = 5¼.
When both exchanged goals, both occupied X = 5 on frame eight spatially
and nine top-down. They finished by 17. Active kinematic peers can
coincide. A stationary blocker and a moving peer exercise different
contact paths.

In both room sizes, ungrouped Immediate Flow with radius three gave
one arrival at the gate in each dimension, with 37 spatial and 36
top-down overlapping pairs at frame 256. Ignoring the peer layer in
the ten-place case let all ten finish with 45 pairs. Physical support,
exclusive occupancy and completing an order are three separate checks.

### Long wall

| Walkers | Cached A* active pair-frames | Cold Flow active pair-frames | Flow last arrival | Flow pairs at 2,560, free / Gravitas | Free final pairs, either algorithm |
| --- | ---: | ---: | ---: | ---: | ---: |
| 80 | 54,029 | 186,274 | 2,935 | 63 / 57 | 3,160 |
| 88 | 56,073 | 235,686 | 2,954 | 66 / 69 | 3,828 |
| 100 | 52,301 | 172,981 | 3,024 | 37 / 45 | 4,950 |

Repeat #192's cached A* wall in its original sequential controller
order. Use the [#081 wall](benchmark-signal-evidence.md#long-trips-and-ticket-pressure)
for cold Scheduled Flow, varying count only. Compare each algorithm
with its own baseline because setup differs. Count active pairs before
each step through completion without contact. All three Flow crowds
cleared the wall by 2,560 in both treatments. Only 0 / 0 / 1 had arrived
with Gravitas, compared with 0 / 0 / 2 without. At 3,200, the 100-body
physical run still had one arrival and 3,142 pairs. All 99 remaining
actors submitted clipped moves in every one of the last 32 frames.
Support held throughout. No finish time is inferred for unfinished runs.

### First 64 steps

Use the #081 wide gate, exact destination (41, 3), ungrouped actors
and zero local weights. Restore default world limits. For N walkers
let k be the smallest integer with k² ≥ N. Use unit spacing from
(32, 3), decreasing X by column and increasing Z by row, k columns.
For a fixed arena use the same indices multiplied by 32/k, rounding
each offset down. At 1,000 the layouts coincide. Values are walkers
with committed movement by 64, without contact.

| N | Unit spacing Immediate A* / Flow | Unit spacing Scheduled A* / Flow | Fixed arena Scheduled A* / Flow |
| --- | ---: | ---: | ---: |
| 1 | 1 / 1 | 1 / 1 | 1 / 1 |
| 10 | 10 / 10 | 10 / 10 | 10 / 7 |
| 100 | 100 / 100 | 77 / 90 | 36 / 31 |
| 1,000 | 165 / 288 | 92 / 52 | 92 / 52 |

For the original wide order (1 + i mod 32, 37 − floor(i / 32)),
1,000 walkers with defaults gave 128 Immediate starts and 872 actors
reporting capacity pressure for either algorithm. With #081’s enlarged
pools all 1,000 moved. In both configurations Scheduled started three
A* walkers and zero Flow walkers, with 935 reporting capacity pressure.
The same start counts held with end-position vetoes and with Gravitas.
No one arrived during this window. Registration checks succeeded.
The unrestricted default Immediate run ended this window with 265 / 128
overlapping pairs, the strict host with zero and Gravitas with 301 / 192.
Keep [#068](../benchmark-signal-hardening-backlog.md#trb-benchmark-068---cold-flow-crowd-starts)
as the owner for delivery order.

Top-down, start 1,000 workers at (24 − i mod 25, floor(i / 25)) on a
25 × 40 floor with a short lane to (28, 19). Raise lookup, node and edge
limits to 1,048,576, 2,048 and 16,384. Keep stepping after transient
capacity pressure. With the first 1, 10, 100 and 1,000 starts in this
order, Scheduled A* moved 1, 8, 8 and 8 workers by step 64. Flow moved
1, 10, 92 and 66. At 1,000 the strict host preserved those counts and
removed the 9 / 138 overlapping pairs. In a shorter Immediate probe
with overlap allowed, both algorithms moved 128 of 1,000 by step two.
The other 872 still reported capacity pressure. These windows measure
starts. They do not establish starvation.

The full 1,000-worker Immediate replay was stopped after more than
four minutes of process CPU across the combined run, before the first
64-step Flow case completed. All four Scheduled cases had completed.
That total includes the Scheduled cases. [Immediate planar
acquisition](../../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarRouteWork.cs)
advances the route without a retention check, then tries to reserve
the result. [Scheduled steering](../../../src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.Planar.cs)
can check for room after endpoint admission. [The #089 follow-up](benchmark-signal-evidence.md#immediate-planar-retries)
measured the retries and completed the full 64 steps after the fix.

## Verification boundary

In F1, Release and ReleaseLean agreed on 144 matched spatial room comparisons
between standalone and controller, 129 top-down pairs, the pursuit and
spatial scale checks, the 96-crowd gate matrices, cached A* walls, M6
and the Gravitas pair and room controls. The top-down comparisons covered
185,605 actor steps per integration path per profile. The extra public
client, cold Flow walls, Gravitas scale and 46 additional top-down
scale comparisons ran in Release only. Standalone and controller agreed
in all 46, including the two-step Immediate cases. See [F5](#f5-verification) for the later 64-step Immediate top-down
run at 1,000, cross-OS replays and timing comparisons.

## Assignment and route handoff

[F2](2026-12-24-deterministic-formation-placement-plan.md#f2--prove-assignment-with-public-calls)
used `b1532171` with its five CI pins on Windows x64, .NET 10.0.16.
The two public examples ran in Release and ReleaseLean. A separate
Release client ran them outside the friend assembly. The larger
comparisons below used disposable Release hosts. Count simulation steps
from submission. Synchronous route checks happen before step one.

### Small orders

- [Top-down](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/TopDownStationOrderTests.cs).
  Ten workers in single file, seven places beyond the entrance. Check
  each assigned route once. Send the front worker farthest. Keep the
  others behind a vetoed leader, then switch each from the common
  approach to its exact place after its accepted center reaches X = 10.
  Seven arrive, three wait without an order. Adjacent half-radius
  workers can touch. Deduplicate resolved cells before assigning them.
- [Spatial](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/SpatialStationAssignmentTests.cs).
  A can use either place. B can stand at both, but can't reach the far
  one through a restricted area or narrow opening. First fit leaves B
  out. In four checks (A near, B far, B near, A far), move A to the far
  station and give B the near one. Both finish at the assigned feet.
  Each check releases its lease. Neither a legal endpoint nor an earlier
  route check guarantees that the final order will succeed.

The [original host policy](https://github.com/mrdav30/Trailblazer/blob/29f16434c01dd6088d142d5dee77640d1f57e540/tests/Trailblazer.Tests/Navigation/MovementGroups/StationOrder.cs)
used stable orders and mutually clear places. The examples now exercise
[the shared batch](../../../src/Trailblazer/Navigation/Formation/FormationPlacement.cs). It tries one exchange
before moving anyone. A longer chain could still work. Treat exhausted
proof work as undecided. Both examples check Immediate and Scheduled
A* and Flow. Group 7 applies during the approach. Individual final orders
leave the group to prevent a second offset. Keep squad identity separately.
[Group eligibility](../../site/guides/NavSteering.md#movement-groups)
also depends on the destination.

In a separate refusal check, replace the final goal with X = 18 beyond
the aisle or the Gas cell at X = 7. Both algorithms agreed. Top-down
Immediate rejected the order and continued from X = 10 to 13 over 12
steps in group 7. Scheduled accepted the replacement as pending, then
reported `InvalidEnd` and stayed at 10. Spatial dropped the group in both
modes and stayed at X = 1¼ with `InvalidEnd`. A host that needs the
previous order must retain that intent explicitly. Test replacement
separately from releasing a claim in F4.

### Pursuit, shared travel and ranks

Repeat the ten-walker pursuit in Scheduled mode. Use group 7, radius
one, a player moving from X = 9 to 16, reversing at step 160 and
returning to 4. On the planar grid update the marker in whole cells.
Replacing even unchanged orders every step (3,990 replacements) kept all
ten waiting. Checking every 16 steps and requiring one unit of change
(100 replacements) got all ten across and back by step 400 with overlap
allowed, leaving 45 overlapping pairs. Under the same strict position
veto as F1, one made it through and back in top-down and spatial Flow.
In spatial A* six went through and none of those six got back. Giving
each pursuer a permanent place would address a different problem.

Repeat the [spatial gate](#shared-travel-and-distinct-finishes), varying
only the accepted X at which each walker switches to its assigned goal.
With overlap allowed all 64 reached distinct places. Switching in the
opening at X = 10 took Flow 402 frames and 123,728 active overlapping
pair-frames. One cell beyond it took 184 and 13,161. At X = 12 it
took 190 and 14,173. A* finished on 180, 174 and 181 respectively.
Distance to the marker alone says little about room to spread out.

On open ground, set j = 63 − i for actor i. Start at (1 + j mod 8,
2 + floor(j / 8)), translate by 11 along X and leave Z unchanged.
Compare individual final orders,
one shared point (16, 5) or a point per file (19, original Z), then
switch at X = 11. Use Scheduled acquisition and no group. On the
22 × 12 top-down floor first check all 64 individual routes in each
case. Use the default scheduler, 32 Hz, radius ⅜, ⅛ unit steps and
the route budget below. Reject any proposed endpoint
closer than ¾ to another center in actor order. Keep arrivals present.
This veto tests congestion without a physics solver. Count arrivals by
step 384, with Flow first and A* second.

| Approach | Spatial arrivals | Top-down arrivals | Top-down last start | Top-down last arrival |
| --- | ---: | ---: | ---: | ---: |
| Preserve rank from the start | 64 / 64 | 64 / 64 | 149 / 146 | 236 / 233 |
| One shared point | 53 / 53 | 1 / 1 | 31 / 171 | Incomplete |
| One point per file | 64 / 64 | 64 / 64 | 30 / 187 | 118 / 275 |

For individual top-down orders compare preserving rank with giving
each actor the free place nearest itself or nearest (16, 5). Score
squared distance, then ascending X and Z. Each nearest pass examined
2,080 free places. All three policies proved 64 routes. The straight
start-to-place segments had 0, 680 and 1,040 interior crossings respectively
(exclude touching and collinear pairs). These are assignment comparisons,
not measured path intersections. Under the veto, 64, 12 and one arrived
with either algorithm. Adding a wall at X = 10 open only at Z = 5 left
just one arrival even with file targets. Passing through a bottleneck
needs its own travel order.

### One search for a squad

Repeat the spatial gate with group 7 prewarmed, local weights zero,
overlap allowed and individual final orders at X ≥ 11. Read the
acquisition counters after the trip. In F1's reversed order there
were eight Flow build starts. First and last motion were on 18 and
44, last arrival on 184. Instead assign starts in ascending grid
order (X fastest), moving (1, 9) to the front and keeping the same
destination for each starting position. There was **one build start**
and 55 shared follower checkouts. First and last motion were on 24
and 37, last arrival on 171. Both ended in 64 places. With just the
common goal, ascending order alone took two build starts. The group
still issued 64 initial requests. Direct travel can skip the field
and a build can continue earlier work. Ordering for coverage can
delay the first walker.

For a tighter test send a 4 × 4 squad east across a wall two cells
deep at X = 10 and 11. Open Z = 5 and 6. Start at X = 5, 4, 3, 2,
each rank ordered Z = 5, 6, 4, 7. Assign the same shape 14 units east.
Keep the ⅛ unit steps and ⅜ radius.

**One top-down search.** On the static floor, call `FindTopDownRoute`
once from (2, 5) to (19, 5). Project each member's portion of that
straight route into its file. Use `ValidateTopDownLeg` once per distinct
directed edge for these identical profiles. Reject an invalid plan before
anyone moves. The host advances one edge over eight steps, holding both
ends until accepted. Start a leg in actor order when its destination
is free. Count overlapping pairs after each step. Both algorithms
gave the same results.

| Opening | March order | Individual legs | Distinct checks | Outcome |
| --- | --- | ---: | ---: | --- |
| Two wide | Keep four files | 224 | 68 | Eight invalid routes |
| Two wide | Merge at X = 7 into the nearer open file, spread at 13 | 240 | 60 | 16 in place by 208 |
| Only Z = 5 | Same two files | 240 | 60 | Eight invalid routes |
| Only Z = 5 | Single file, spread at 13 | 256 | 56 | 16 in place by 460 |

For single file, let each member enter X = 7 once the preceding one
reaches 8. Both successful marches started everyone by step 25 with
zero overlapping pairs. The centerline stayed open throughout. This
host knew the opening and controlled movement itself. It used no
Navigator, physics, actions or live edits. It did not prove a general
way to discover corridors or handle a displaced soldier.

**Using steering instead.** Repeat with the two-wide opening and
Scheduled calls in both modes. Apply the strict position veto and
prewarm the common group. For two files,
use separate ungrouped orders toward (19, 5) or (19, 6), whichever is
nearer. Replace from each accepted X ≥ 12 with the assigned exact
destination. Count exact finishes by step 384, Flow first and A* second.

| Travel order | Top-down | Spatial |
| --- | ---: | ---: |
| Individual from departure | 16 / 16 | 9 / 2 |
| One group to (17, 5) | 3 / 3 | 2 / 16 |
| Two files released together | 16 / 16 | 9 / 16 |
| Two files with a two-unit head start | 16 / 16 | 16 / 16 |

Use zero local weights in this comparison. The last case issues each
order once the preceding member in its file advances two units. Last
starts were 165 / 165 top-down and 228 / 138 spatial. Waiting to start
is a real cost. With `GroupBehaviorWeights.Default` the one-group
case reached 1 / 1 and 2 / 4. Standalone and Navigator traces matched
across 44 pairs per dimension including later splits and different
release rules. Register standalone neighbors with GridForge for this
comparison. Omitting planar registration changed all six traces with
nonzero weights. These controls compare orders and pacing. They do
not measure the CPU cost of the host's planning or guarantee passage.

### Check route costs before assigning a crowd

On an open top-down floor with C columns of actors and H rows, use
(2C + 2) × H unit cells. For actor i set j = CH − 1 − i, start at
(j mod C, floor(j / C)) and translate the destination by C + 2 along
X. For the common approach use (2C + 1, floor(H / 2)) or retain the
original Z per file. Switch after accepted X reaches C + 1. Count
Scheduled Navigator starts in the first 64 steps with overlap allowed.

| C × H | Individual Flow / A* | Shared Flow / A* | By file Flow / A* |
| --- | ---: | ---: | ---: |
| 16 × 8 | 23 / 22 | 115 / 16 | 128 / 17 |
| 25 × 40 | 7 / 5 | 64 / 2 | 60 / 4 |

Individual orders checked the exact route before submission. The other
two used provisional places without preflight. These controls include
different cache histories and cover starts only. Scanning all free
stations for the nearest took 500,500 comparisons at 1,000. Even
checking just one route per member synchronously is expensive.

To isolate [#090](../benchmark-signal-hardening-backlog.md#trb-benchmark-090),
repeat only the individual preflight on the 52 × 40 floor. Use layer 1,
Solid, unit cost, no restrictions, Jump capability, radius ⅜, one
reused 4,096-address buffer and `NavigationWorkBudget(1048576, 128, 4096,
32768, 512, 128, 128, 128, 8192, 16384, 0)`. Call `FindTopDownRoute`
serially in actor order on a fresh world per algorithm. Count successful
cache replays and fresh edge sweeps. In isolated builds vary only
[the original page count](../../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarEdgeCache.cs).

| 64-slot pages | A* sweeps | Flow sweeps | A* hits | Flow hits |
| ---: | ---: | ---: | ---: | ---: |
| 16 | 2,487,392 | 2,444,480 | 1,201,058 | 1,054,770 |
| 32 | 8,018 | 11,756 | 3,680,432 | 3,487,494 |
| 64 | 8,018 | 8,018 | 3,680,432 | 3,491,232 |

All routes succeeded with matching hashes over costs, lengths and cell
coordinates. The 8 × 8 actor control used 502 sweeps in every case.
At 32 pages each lane needs 1,088 additional bytes of array contents.
See [the follow-up comparison](benchmark-signal-evidence.md#wider-planar-orders)
for larger floors, storage limits and collisions beyond capacity.

## Placement batch checks

Use the same open floors and budget as [the preflight](#check-route-costs-before-assigning-a-crowd).
Pass the starts and translated stations in matching order to
`FormationPlacement.ForTopDown`. Advance one pair at a time. Each member
got its own index in one check. The first prototype acquired and disposed
a guide per check. The next version stopped after search and snapshot
validation before publishing or copying a route. These results precede
the [shared member](#one-member-type-for-both-modes) revision.

On Windows x64, .NET 10 Release with the pinned siblings, run two fresh
processes per version in alternating order (F3, prototype, prototype,
F3). In each process run 64 then 1,000, A* before Flow, each in a fresh
world. Create three batches per world. Measure setup separately and
compare current-thread allocations during the last two passes.

| Members | Batch setup, both versions | A* checks, guide → proof | Flow checks, guide → proof |
| ---: | ---: | ---: | ---: |
| 64 | 12,216 B | 141,824 → 70,144 B | 139,776 → 68,096 B |
| 1,000 | 184,440 B | 3,168,000 → 1,096,000 B | 3,136,000 → 1,064,000 B |

First passes on the larger floor used 1,108,024 B for A* and
1,076,024 B for Flow. Warm median time for the 1,000 checks was
837 → 836 ms and 781 → 787 ms respectively. The ranges overlapped.
The saving is in allocation. Spread checks over frames and cap the
total work before submission. These timings exclude travel.

**Split aisle.** On one row of 22 cells remove X = 16. Use starts
9 through 0 and stations 11–15 then 17–21. Five members got places.
Each waiter used five checks on the far side. Previously each also
challenged all five owners and repeated their failed searches. Once
an owner has no route to any free place, later members can skip that
challenge because free places only disappear. Both algorithms went
from 180 checks to 60 with the same 2,280 B setup at that stage. Warm allocations
fell from 197,280 to 65,760 B for A* and 191,520 to 63,840 B for Flow.

The [regressions](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/TopDownStationOrderTests.cs)
shorten the row and separately test a smaller challenger. If a route
exists but bodies overlap, retry with the next challenger. Even with
the shortcut, 500 reachable and 500 disconnected stations in the same
pattern would require 501,000 checks by count alone. This is an
extrapolation. [F5](#scale-and-cutoffs) tested cutoffs and overlapping alternatives.

### One member type for both modes

Compare the two F3 inputs with the shared
[`FormationMember`](../../../src/Trailblazer/Navigation/Formation/FormationMember.cs)
on the same `af701405` base. The original batch copied the native crew
and station spans into a captured probe and stored a 40 B footprint per
member. The shared snapshot keeps body dimensions once. Keep the exact
spatial station feet and store resolved top-down centers only for crew
slots. An alternative stored a resolved position for every top-down
candidate. It cost another 24 B per extra station on long lists.

Use the open floor and profile above, creating a separate world for
each dimension and algorithm. For spatial use the same ground cells
without the planar layer, feet at prism bottoms, height 1, root offset
½ and zero step and drop. On the 8 × 8 order translate stations ten
cells. On 25 × 40 give each worker its own start to stress overlap
checks separately from distance. Keep the station list, rebuild the
crew array and batch each pass, and call `Advance(1)` through success.
Require one check and the matching station index per member.

| Crew | Top-down setup | Spatial setup |
| ---: | ---: | ---: |
| 64 | 18,896 → 17,744 B | 22,480 → 17,720 B |
| 1,000 | 288,464 → 272,336 B | 344,464 → 272,312 B |

Setup includes the caller's array this time. Its elements went from
104 B top-down and 120 B spatial to 104 B in both. Warm search
allocations matched for both algorithms at both sizes. The 64 spatial
checks hit cache and allocated 0 B. At 1,000 the spatial checks still
allocated 981,120 B for A* and 1,013,440 B for Flow.

For each size use three fresh process pairs with alternating launch
order, Windows x64 .NET 10.0.16 default JIT, six logical processors
reported to .NET, concurrent GC off. Run top-down then spatial A*,
then top-down and spatial Flow. Sum thread cycles for construction
and checks, excluding the fixture and assertions. Compare medians
over the last 100 of 390 passes at 64, last 20 of 62 at 1,000, then
take the median of the three launches. Every index matched.

| Mode | 64 members, M cycles | 1,000 members at their stations, M cycles |
| --- | ---: | ---: |
| Top-down A* | 16.61 → 16.22 | 41.68 → 33.15 |
| Top-down Flow | 16.89 → 16.82 | 41.85 → 33.57 |
| Spatial A* | 3.71 → 3.46 | 64.34 → 55.62 |
| Spatial Flow | 2.70 → 2.61 | 94.01 → 85.33 |

The smaller controls varied between launches. The large case checks
499,500 pairs of footprints. Test separation along X and Z before
comparing exact squared distances with FixedMathSharp. A station
still requires a route check. These are placement costs only.

**Startup control.** The first 1,000-member spatial A* pass after
top-down cost 422 → 434 M cycles. The preceding top-down pass series
also changed, so repeat with spatial A* first. Across four alternating
pairs the first pass fell from 825 to 673 M cycles. During warmup the
median of passes 2–21 rose from 162 to 171 M, yet the first 21 together
fell from 4,981 to 4,624 M and all 40 from 6,556 to 6,111 M. Startup
depends on the sequence. See [mixed first orders](#scale-and-cutoffs). No NativeAOT timing inference.

Repeat the original 1,000 translated top-down orders and the ten-worker
split aisle as correctness controls. The unified batch still needed
1,000 and 60 checks respectively, with 168,312 B and 1,992 B of batch
setup excluding the host array. Run the examples in a separate host
with the public assemblies. Both acquisition modes and algorithms passed
on .NET 10 against the Release and ReleaseLean builds of both target
frameworks.

## F5 verification

Use `40fe84e1` with F5, the sibling pins there, Windows x64 .NET 10.0.16
Release, six logical processors visible to .NET, default JIT and concurrent
GC off in the timing hosts. Measure elapsed time and current-thread
allocation. Timing screens preceded the last change to skip repeated
checks of reserved posts. The timed trips began with empty tables.
The final build reproduced the pair counts and gate outcomes.
[Matched orders](#matched-orders) use the final build throughout.

For the tracked assertions, set `UseLocalLsfStack=true` with matching
siblings and repeat in ReleaseLean.

```sh
dotnet test tests/Trailblazer.Tests -c Release --filter "FullyQualifiedName~Formation|FullyQualifiedName~Station"
```

The timing and replay sweeps used disposable hosts. To repeat the scale
and table probes, run a Release console against the same assemblies.
For each case below use `ForTopDown` or `ForSpatial`, advance with the
stated slice size, then call `TryReserve` for each non-null assignment.
Dispose those handles before repeating on the same world. Use a fresh
world per algorithm and dimension. Measure the first order separately.

### A march with a narrow gate

Repeat [existing offsets](#existing-offsets) with 64 reversed walkers,
Immediate spatial Flow, Z = 5, 64 rays, default weights and countdown.
Use group 7. For member i use j = 63 − i and offer a station at
X = 12 + j % 8, Z = 1 + floor(j / 8), at goal height. Claim in member
order in a 64-place table. For shared travel, replace the order at the
first accepted X ≥ 11 with an ungrouped exact Flow trek from the current
foot. Release at the end. Cap the trip at 2,048 frames.

| Order | First / last start | Last arrival | Distinct finishes | Moving steps / holds | Overlap samples in transit / final pairs |
| --- | ---: | ---: | ---: | ---: | ---: |
| Group only | 1 / 1 | 154 | 1 | 8,673 / 61 | 55,133 / 2,016 |
| Individual from departure, Flow checks | 1 / 1 | 174 | 64 | 8,773 / 4 | 20,060 / 0 |
| Shared then split, known posts or 64 checks up front | 1 / 1 | 165 | 64 | 8,304 / 51 | 25,415 / 0 |
| Split after A* checks in two slices of 56 then 8 | 2 / 2 | 166 | 64 | 8,304 / 115 | 25,415 / 0 |
| Split after four Flow checks per frame | 16 / 16 | 180 | 64 | 8,304 / 1,011 | 25,415 / 0 |

All 64 reached legal finishes. Nobody went without a post in a placement
run. Count overlapping pairs of unfinished walkers before each step.
There was no collision solver here. The single-pass split finished
50 frames before R2's historical 215 (50 of the 53 frames gained at
162). Today's matched cost is 11 frames over 154.

Discard the first trip and take medians of three Navigator trips per
variant, four for the separate pacing sweep. Include placement, orders
and accepted movement in the frame. A* storage is outside Flow counters.

| Check and travel | Checks ms | Frame median / worst ms | Peak Flow entries | Flow builds during travel |
| --- | ---: | ---: | ---: | ---: |
| Group only | — | 0.87 / 14.52 | 1 | 8 |
| Known posts, split | — | 0.83 / 16.40 | 1 | 8 |
| Flow, individual | 73.28 | 0.49 / 147.45 | 128 | 64 |
| Flow, split | 69.86 | 0.82 / 83.87 | 65 | 8 |
| A*, split | 19.20 | 0.83 / 34.25 | 1 | 8 |
| A*, split, 56 then 8 | 19.41 | 0.83 / 16.99 | 1 | 8 |
| Flow, split, four per step | 71.64 | 0.84 / 19.77 | 65 | 8 |

Flow checks allocated 959,896 B against 78,840 B for A*. Shared
approaches peaked at 56 live Flow readers. Their Flow cache held
19,256 B with A* proofs and 972,272 B with Flow proofs. The group
recorded 109 travel hits and the split 99. Placement did not guarantee
one field for the squad. Leave room for dispatch on the last slice.

### Doorway dispatch with physical bodies

Repeat the [contact controls](#contact-and-capacity) in the seven-
and ten-place rooms with Immediate orders. Check one pair per call up
to 128 before departure, A* first. Offer X = 14, 13, 12 in that order,
Z = 4, 6, 5 in each column, then (11, 5). Omit X = 14 for seven.
Use exact ungrouped treks. Keep all ten bodies in the simulation.
Seven or ten checks assigned every post. The three unassigned workers
stayed put. Compare the following starts using the same assignments.

| Mode and travel | Posts | All sent together, arrived by 256 | Clipped proposals | Last arrival with doorway pacing |
| --- | ---: | ---: | ---: | ---: |
| Top-down A* or Flow | 7 | 5 | 426 | 199 |
| Top-down A* or Flow | 10 | 10 | 0 | 314 |
| Spatial A* | 7 | 5 | 429 | 188 |
| Spatial Flow | 7 | 3 | 839 | 210 |
| Spatial A* | 10 | 6 | 807 | 282 |
| Spatial Flow | 10 | 7 | 614 | 323 |

Giving all ten a common ungrouped radius-three Flow order produced
one arrival per room and mode with peers enabled. Ignoring peers let
every assigned walker reach its exact post. Kinematic contact callbacks
were zero even when collision resolution clipped a step. Count accepted
poses, strict overlaps and continuous collision iterations separately.

Keep peer collisions enabled. Release one more walker after the previous
accepted X reaches 10, the center of this doorway. All posts filled with
zero clips, continuous collision iterations or sampled overlaps by frame
323 of 540. Releasing at X = 8 left workers blocked. X = 9 filled all
posts but allowed a spatial A* overlap. Waiting until each worker arrived
also worked, taking up to 601 frames. The threshold belongs to this
host and layout. No automatic queue or collision change follows.

### Scale and cutoffs

Repeat [the open floor](#one-member-type-for-both-modes) using Jump,
radius ⅜, Solid. Wait 40 frames after publication. Use a square of
4, 8 or 16 columns, row-major in reverse, with matching stations
translated east by the column count plus two. For 1,000 workers use
25 columns and 40 rows. Allocate a table of crew size before timing.
Measure from Simulate through LateSimulate, including batch setup on
the first step and all claims and releases on success. Exclude travel.
For this screen allow 4 ms for placement in a 31.25 ms host frame.
Use deterministic pair limits in simulation, never elapsed time.

| Posts, all in one step | Top-down A* / Flow ms | Spatial A* / Flow ms |
| ---: | ---: | ---: |
| 16 | 0.37 / 0.61 | 1.08 / 1.03 |
| 64 | 4.72 / 7.79 | 4.53 / 2.02 |
| 256 | 70.92 / 76.39 | 24.85 / 520.78 |

Medians of the final two passes in a warmed sweep. At 64 the first
placement allowance misses came from doing the entire search batch
at once. Four checks per frame brought the worst frame below 0.6 ms
for each warmed case. At 256 spatial posts, repeat passes allocated
792,064 B for A* and 6,605,248 B for Flow. Investigate field turnover
and search independently in [#091](../benchmark-signal-hardening-backlog.md#trb-benchmark-091).

First orders can miss the whole frame much earlier. In fresh processes
checking four of 64 pairs per step with A* first, the slowest frame was
67 ms top-down alone and 80 ms spatial alone. Running top-down then
spatial gave 69 and 56 ms, reversing gave 81 and 50 ms. Single startup
samples mix compilation with search. On `40fe84e1` the corresponding
figures were 66, 79, 67 / 57 and 78 / 43 ms. Warm controls varied
between processes. No general throughput improvement inferred.

For 1,000 translated workers, stop after 16 slices of four. Both modes
and algorithms returned Pending with no readable assignments. Spatial
A* took 7.14 ms in total (0.67 ms worst), Flow 273 ms (21.27 ms worst).
Restart top-down separately with 250 slices. All got posts. A* took
947 ms total (3.75 typical, 7.01 worst) and Flow 858 ms (3.39 typical,
6.19 worst). With **no translation**, eight checks per slice completed
all 1,000 in both dimensions, worst frames below 3 ms. These are different
workloads. The distant spatial case stopped at the host cutoff.

### Claims and vacancies

A 64-worker batch remained 11,080 B top-down and 11,056 B spatial.
Top-down warm checks used 70,144 B for A* or 68,096 B for Flow, spatial
resident hits 0 B. Reuse the table and handle array. Claiming and
releasing all 64 allocated 0 B after warmup. For an isolated replacement,
finish a local batch without a table, then hold its first 0, 1, 32 or
63 assignments. Claim and release the last worker 2,000 times, including
the last vacant slot at capacity 64. Tables of 64 and 4,096 cost 3,152
and 196,688 B. A warm cycle took about 0.1 and 3 µs respectively.
Skipping the empty suffix helped large tables in a short prototype
but added 8 B per table. Recheck scattered vacancies and shrink cost
before indexing [sparse tables](../benchmark-signal-hardening-backlog.md#trb-benchmark-092).

The [split aisle](#placement-batch-checks) stayed at 60 checks and five
assignments in both modes and algorithms. For ten reachable but
overlapping choices, start all members at (1, 1) on three rows and
offer (3, 1) through (7, 1) twice each, adjacent duplicates. One check
per slice gave five assignments in 10 checks instead of 190 across all
four cases. Exchanges preserve occupied positions. Equal physical
dimensions keep the conflict permanent even if the occupant changes.

On a top-down row of ten unique adjacent posts, radii ⅜, ½ and
alternating ½ plus one raw unit with ⅜ let all ten work. At ½ plus
one raw unit throughout, five got alternating posts. The same reduction
from 190 to 10 cut warm A* checks from 208,240 to 10,960 B and Flow
from 202,160 to 10,640 B. Mixed bodies still get a chance to fit.

Keep native route limits. On that same three-row floor the spatial
unit face admits radius ½. Adding one raw unit gave no assignments.
An independent strict A* request to the first station returned NoPath,
and the zero-distance nearest check returned InvalidEnd. The
[spatial edge test](../../../src/Trailblazer/Pathing/Graph/Traversal/TraversalEvaluator.cs)
checks the individual portal. Top-down can combine neighboring cells
for clearance. Compare the same footprints wherever both can travel.

Repeat the translated floor with all posts reserved in the same
table by an earlier batch. At ten posts (four columns) the next ten
members spent 100 pair credits before F5 and 10 after it. At 64 posts
the count dropped from 4,096 to 64. Both modes and algorithms returned
zero assignments. These checks already skipped route search. Closing
a conflict also avoids repeating the reservation scan. A vacancy after
a slice requires a new batch.

### Matched orders

Compare the same Windows Release host against `40fe84e1` and final F5
in four alternating pairs of fresh launches, reversing the order twice.
For each ten-worker case call `Advance(10)` each frame until complete.
Take the median of passes 6–12 for duplicates and 6–32 for held posts,
then the median across launches. Include reservation handoff and release
on the final frame.

| Posts | Top-down A* / Flow µs per order | Spatial A* / Flow µs per order |
| --- | ---: | ---: |
| Five duplicated | 2,688 → 143 / 3,637 → 190 | 2,065 → 114 / 2,954 → 158 |
| Ten held | 23.8 → 3.5 / 22.9 → 3.5 | 9.2 → 2.2 / 9.1 → 2.2 |

For the open 64-worker control use four checks per frame and compare
the last 50 of 185 top-down orders and last 150 of 455 spatial orders.
Median thread cycles in millions went from 16.58 to 16.61 and 17.74
to 17.44 top-down (A* then Flow), 6.53 to 6.46 and 3.72 to 3.78
spatial. Paired differences varied in direction. Allocation stayed flat.

Spatial Flow still changed speed during warmup. Run it alone for
1,300 orders in six pairs plus two same-build pairs. Across all eight
launches per build, median cycles over the last 300 were 2.79 → 2.83 M.
Extend to 3,100 orders in four more alternating pairs and compare the
last 2,100. The median difference narrowed to 2.721 → 2.734 M cycles
(758 → 762 µs), with two pairs faster and two slower. This cannot
establish a steady regression or zero cost. Keep this resident case
beside the displaced fields in [#091](../benchmark-signal-hardening-backlog.md#trb-benchmark-091).

### Replay and adoption

Run the [seven-post guide](../../site/guides/Navigator.md#assign-seven-stations-to-ten-workers)
outside the library. Use the [aisle](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/StationAisle.cs)
under the name mine. Give idle workers X = 9…0 and posts 17…11.
Accept quarter steps. In both Windows profiles Immediate and Scheduled
each took four slices to dispatch, filled all seven posts and kept
the other three workers at their starting positions.

In a separate public host, publish an L-shaped aisle from (0, 0) to (12, 0)
then (12, 6). Start at X = 5, 2 and 0. Offer (12, 6) and (3, 0).
Use two single-check slices, hold both posts and leave one waiter.
Park the second actor, then walk the first to X = 6¼. Run live and
from fresh checkpoints separately. On load initialize the shells in
reverse, restore the actors and reprove the host order before admitting
the waiter. Check the first accepted step reaches 6½. Vacate X = 3 by
walking to 4, release the old handle, transfer the place to the waiter
and dispose the old copy again. All three must finish at their own goals.

Compare frame numbers, raw accepted coordinates, arrivals, assignments
and held flags for each mode, algorithm and acquisition policy. Live
runs matched across Windows and Linux x64 .NET 10 in both profiles.
Restores agreed across platforms with JSON in both profiles and
MemoryPack in Release. A restored Scheduled actor can take longer
to reacquire than an uninterrupted one. The first
positive step after load was on frame 2 top-down and 3 spatial, versus
1 in Immediate. Both algorithms agreed within each case.

Repeat the six spatial gate variants on both platforms with standalone
modules and Navigator. Position traces and outcomes matched within
each variant. Windows also repeated the 129 top-down pairs, 144 spatial
room pairs, room variations, pursuit, stop distance and adapter contact
controls in both profiles. The 48 additional top-down pairs covered
624,875 actor steps per path and profile. In the [64-step control](#first-64-steps)
at 1,000, 128 Immediate actors started with either algorithm. Scheduled
started 66 with Flow and eight with A*. These test acquisition capacity
without placement. No new claim about long-term starvation or physical
enforcement follows from a start count.
