# Formation placement controls before assignment

[F1](../2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough)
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
the result. [Scheduled steering](../../../src/Trailblazer/Pathing/Search/Planar/NavigationGuideScheduler.Planar.cs)
can check for room after endpoint admission. [The #089 follow-up](benchmark-signal-evidence.md#immediate-planar-retries)
measured the retries and completed the full 64 steps after the fix.

## Verification boundary

Release and ReleaseLean agreed on 144 matched spatial room comparisons
between standalone and controller, 129 top-down pairs, the pursuit and
spatial scale checks, the 96-crowd gate matrices, cached A* walls, M6
and the Gravitas pair and room controls. The top-down comparisons covered
185,605 actor steps per integration path per profile. The extra public
client, cold Flow walls, Gravitas scale and 46 additional top-down
scale comparisons ran in Release only. Standalone and controller agreed
in all 46, including the two-step Immediate cases. The full 64-step
Immediate top-down run at 1,000, cross-OS replay and elapsed-time
comparisons remain unverified.
