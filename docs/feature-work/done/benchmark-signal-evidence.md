# Trailblazer Benchmark Evidence

Workloads, controls, and results for the [benchmark backlog](../benchmark-signal-hardening-backlog.md).

## Wider planar orders

Reopened [#090](../benchmark-signal-hardening-backlog.md#trb-benchmark-090)
after [F2](2027-01-01-formation-placement-controls.md#check-route-costs-before-assigning-a-crowd).
Compare `29f16434` and the fix on Windows x64, .NET 10.0.16, default JIT,
Release, four logical processors reported to the runtime. Use the same
[develop pins](../../../.github/workflows/build-and-test.yml) for both
builds. The public clients checked module IDs and the sibling DLL hashes
matched. These are serial route batches, before walker movement.
Do not use their elapsed times as frame budgets.

### Why the sweeps repeated

On the 52 × 40 floor the old table mapped slots 0, 1,024 and 2,048 to
one page. A four-way simulation with the same storage and round-robin
replacement increased A* misses to 3,549,164. Simply doubling the
table to 32 pages cut A* sweeps to 8,018, but Flow still made 11,756.
A fixed 17-page packed table solved this floor. On the 82 × 64 floor
the same table took 1.19 s for Flow versus 0.15 s with adaptive sizing
in screening.

Keep the [per-lane table](../../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarEdgeCache.cs)
lazy. Pack two four-direction rectangular masks per byte. Hex keeps
one byte for six directions. The first eligible map sets the page
count from its address count, with room for at least 1,024 slots.
Subsequent growth at least doubles capacity up to 128 pages. Each
page holds 64 bytes and one full slot-page tag. Rebinding clears old
proofs and keeps the storage. Hits still charge one lookup and two
covered intervals. The forward destination supplies the toll.

### Repeat the comparison

Use F2's budget, footprint and route buffer with a fresh map per case
and algorithm. Number rows from zero. For the 18 × 8 and F2 floors, visit
the left 8 × 8 and 25 × 40 rectangles in reverse row-major order,
X fastest. Move 10 and 27 cells east respectively. For the other
floors use row-major index j starting at zero and move east.
Hash every route length, cost and cell in order. Times include the hash.

Count hits and fresh sweeps in a separate build. For the larger,
sparse and local baselines, replay the same source slots and directions
through the original 16-page mapping. Check that mapping against the
measured F2 counts.

- **Larger.** On 82 × 64, use 96 starts in 40 columns, j = 2,559 − 23i,
  distance 24. Longer trips in the initial screen exhausted the same
  work budget. Keep both sides inside it.
- **Sparse.** On 50 × 40 omit cells where Z mod 4 = 2 unless X mod 8 = 1.
  Use 192 starts in 24 columns, j = 959 − 5i, distance 26. Move starts
  in those incomplete rows back one row.
- **Local.** On 258 × 64, wait for structural maintenance after publication.
  Use 192 starts at (192 + i mod 32, 13i mod 64), distance 16.

Run the 64-order control first, then one batch each of the mixed and
warm controls below, F2, larger, sparse, strip and local, Flow first in each.
These are median milliseconds from two pairs of fresh processes in
opposite launch orders. All 16 route hashes matched.

| Floor | A* sweeps | Flow sweeps | A* ms | Flow ms | Bytes per lane Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| 18 × 8 | 502 → 502 | 502 → 502 | 43 → 43 | 75 → 76 | −544 |
| F2, 1,000 orders | 2,487,392 → 8,018 | 2,444,480 → 8,018 | 8,673 → 884 | 8,495 → 851 | +72 |
| Larger | 365,488 → 15,292 | 380,367 → 19,390 | 1,260 → 138 | 1,306 → 149 | +1,704 |
| Sparse | 138,617 → 4,965 | 123,901 → 4,913 | 559 → 128 | 505 → 118 | −200 |
| Local | 376,044 → 14,451 | 334,683 → 13,982 | 1,296 → 135 | 1,146 → 120 | +7,616 |

The byte difference is for first use of one lane. The 1,004-cell
[original crowd](#first-planar-searches) saves 544 B per used lane.
At the cap the table holds 8,704 B of array contents, up 7,616 B
over the original. A larger publication can grow a previously used
lane. The old arrays then become collectible.

### Pressure beyond capacity

On a 384 × 64 floor alternate 64 trips of eight cells east from
(20, 32) and (276, 32). A straight remainder at the cap lost every
hit. Folding the overflow page number before taking the remainder
cut A* sweeps from 36,864 to 1,152 and Flow from 28,928 to 904.
The same counts held at separations of 128, 192 and 224 columns.
Other strides can still collide. For example, slots 0 and 32,768
share an index at the rectangular cap. Checking the full tag turns
that collision into a miss.
Reopen for a representative workload where eviction dominates again,
or repeated map growth exceeds the host's memory budget.

### Small orders and movement

Isolate these controls on four pairs of fresh launches. Run 12
batches per process. Take the median of the last three, then the
median across launches.

- **Mixed.** Alternate radii ⅜ and ¼ over the first 16 small orders
  to force rebinding. A* went from 17.31 to 16.99 ms and Flow from
  15.65 to 15.79 ms. The ranges overlapped.
- **Warm.** Repeat the 64 small orders four times per batch. The last
  three batches varied with tiering. Median cycles across the last
  11 batches pooled per build differed by less than 2% in both modes.
- **Strip.** Use 162 × 4, the first 64 of 320 origins in reverse
  order, 82 cells east. A* went from 21.65 to 21.40 ms and Flow
  from 21.83 to 21.75 ms.

Replay the [original distinct orders](#first-planar-searches) with
10, 128 and 1,000 actors in Immediate and Scheduled, A* and Flow.
Compare standalone steering and Navigator through step 64. All 12
traces agreed between hosts and builds. At 1,000 Scheduled orders,
eight A* and 66 Flow walkers moved by step 64 in both builds.
The second Immediate step at 1,000 still allocated 0 B.


### Check first use separately

For Scheduled, time submission and 64 steps for 10, 128 then 1,000
walkers, Flow then A* at each size. In the first two pairs the last
A* batch spiked to 196 ms on the candidate. In six more pairs the
baseline hit 192 ms. Median time across the six additional launches
per build was 99 → 97 ms for that batch, 254 → 252 ms for the last
Flow batch and 1,036 → 1,037 ms for all six batches together. The
startup spike did not consistently follow either build.

Run just one algorithm and size per process, four pairs each.
At 1,000 Scheduled walkers A* took 516 → 517 ms and Flow 609 → 611 ms.
At 128 Immediate walkers submission took 374 → 373 ms for A* and
372 → 372 ms for Flow. The ranges overlapped. To check warm costs
repeat the mixed sequence four times per launch with fresh worlds.
Over the last three repeats of the original two pairs, median time
at 1,000 Scheduled walkers was 76.67 → 73.95 ms for A* and
96.89 → 95.33 ms for Flow.

## First planar searches

For [#090](../benchmark-signal-hardening-backlog.md#trb-benchmark-090),
repeat [#089’s setup](#immediate-planar-retries) on `ff47353f` and the
change. Use Windows x64, .NET 10.0.16 Release, default JIT and the same
pinned siblings. For walker i starting at zero, use (24 − i mod 25,
floor(i / 25)) or repeat (24, 0). Submit exact orders to (28, 19).
Use the repeated origin only to isolate search work. Putting hundreds
of Navigators in one voxel exceeds its occupancy limit and produces
warnings during movement.

### What repeated

In disposable builds, time admission, ordinary center sweeps, A*
reconstruction and the Flow successor walk inside
`NavigationPlanarRouteWork.Find`. Count calls to the body trace and
their charges. With 1,000 distinct orders the sweeps took about 86%
of search time for both algorithms. Admission took about 0.08% each.
Extraction took 0.02% / 0.08%. Every sweep in this scene succeeded with
one layer and two covered addresses.

| Origins | Orders | A* sweeps before → after | Flow sweeps before → after |
| --- | ---: | ---: | ---: |
| Either | 1 | 1,159 → 1,159 | 1,563 → 1,563 |
| Distinct | 10 | 19,171 → 2,580 | 22,542 → 2,906 |
| Distinct | 128 | 337,857 → 3,365 | 355,529 → 3,868 |
| Distinct | 1,000 | 2,516,130 → 3,877 | 1,955,650 → 3,876 |
| Repeated | 10 | 11,590 → 1,159 | 15,630 → 1,563 |
| Repeated | 128 | 148,352 → 1,159 | 200,064 → 1,563 |
| Repeated | 1,000 | 1,159,000 → 1,159 | 1,563,000 → 1,563 |

Distinct 1,000-order searches still expanded 647,000 / 504,500 nodes.
They now skip over 99.8% of physical sweeps.

The original cache kept one bit per verified forward direction at each
source slot. Sixteen tagged pages of 64 slots covered this floor.
[Wider orders](#wider-planar-orders) changed the layout.
A hit charges the original work, uses the exact
measured length and reads the forward destination’s toll. If a length
differs by even one raw unit, leave that edge uncached. Short budgets
take the ordinary path so the first failure and partial work still match.

### Submission and pacing

Run each origin pattern in a fresh process. Use 1, 10, 128 and 1,000
Navigators in order, A* then Flow with a new world each time. Measure
submission separately from the two following steps. These are median
milliseconds across four pairs alternating launch order, including
first use and tiering. A single order has no consistent win.

| Origins | Orders | A* before → after | Flow before → after |
| --- | ---: | ---: | ---: |
| Distinct | 1 | 82.8 → 83.5 | 46.8 → 46.6 |
| Distinct | 10 | 344.6 → 102.6 | 159.2 → 100.6 |
| Distinct | 128 | 1,272 → 302 | 1,262 → 155 |
| Distinct | 1,000 | 8,724 → 614 | 6,739 → 571 |
| Repeated | 1 | 82.4 → 82.9 | 46.8 → 45.9 |
| Repeated | 10 | 288.3 → 59.7 | 134.7 → 63.4 |
| Repeated | 128 | 666 → 207 | 719 → 110 |
| Repeated | 1,000 | 3,965 → 283 | 5,328 → 601 |

The clearance-only screen took 868 / 753 ms at 1,000 distinct starts.
Keeping lengths added 80 B and avoided rebuilding both cell prisms
on a hit. The total increase was 1,328 B per used search workspace
on x64, independent of crowd size. Both builds occasionally charged
another 12,336 B to the first A* order, as in the
[earlier startup check](#trb-benchmark-060---occupancy-storage-on-cached-wall-trips).
The second distinct 1,000-walker Immediate step allocated 0 B in both.

### Scheduled controls

Count submission plus 64 complete steps on distinct starts. In the same
mixed launch order, total median A* time at 10 / 128 walkers fell from
324 / 178 ms to 96 / 148 ms, while Flow rose from 37 / 125 ms to
101 / 208 ms. At 1,000 walkers A* took 303 → 307 ms (+4.7% cycles)
and Flow took 203 → 137 ms. A separate `JitInfo` probe recorded a burst
of 921 compiled methods during 10-walker A* on the baseline and during
128-walker Flow on the candidate. Keep launch order fixed when checking
startup. Advancing through the earlier cases faster can move compilation
into later work.

Run only Flow in fresh processes instead. Across four pairs, 10 walkers
took 188 → 186 ms and 128 took 422 → 329 ms. For steady state, repeat
the mixed sequence six times, creating new worlds. Take the median of
the last three runs per process, then the median of four paired launches.
Times include submission and all 64 steps in milliseconds.

| Walkers | A* before → after | Flow before → after |
| ---: | ---: | ---: |
| 1 | 4.65 → 4.71 | 6.02 → 5.79 |
| 10 | 59.02 → 14.49 | 13.51 → 13.29 |
| 128 | 67.25 → 20.53 | 47.10 → 35.69 |
| 1,000 | 122.91 → 75.74 | 110.60 → 89.77 |

At 1,000, peak steps took 2.94 → 2.88 ms for A* and 3.14 → 2.84 ms
for Flow. The lone A* run used 1.9% more cycles in the mixed sequence.
Isolate one walker over 40 new worlds and take the last ten in each
of four pairs. Median cycles shifted +0.5% / −0.3% with overlapping
ranges. Neither algorithm had a clear single-order advantage.

Alternating radii ⅜ and ¼ among 32 Immediate orders forces
a miss on every profile switch. With the same repetition method over
submission and two steps, cycles changed by less than 1% in either
algorithm. The 10- and 32-order mixed-radius traces matched.

Compare standalone steering with Navigator2D for each combination of
size, origin pattern and algorithm over two Immediate and 64 Scheduled
steps. All 32 traces matched within each build and their hashes matched
across builds, including targets, accepted positions, headings, costs,
status and arrival. At 1,000 distinct starts, 128 moved by the second
Immediate step and 872 still lacked readers. Scheduled A* / Flow began
on step 6 / 8 with 8 / 66 moving by step 64. Neither trip had finished.

The cache can serve different goals when their routes reuse the same
directed edges. It holds no route, frontier or graph lease.
Keep [#082](../benchmark-signal-hardening-backlog.md#trb-benchmark-082)
experimental. A new comparison needs repeated compatible Flow fields
across cohorts and a gain beyond these cheaper individual searches.

## Partially mapped goal regions

For [#088](../benchmark-signal-hardening-backlog.md#trb-benchmark-088),
repeat the [ten-worker room](2027-01-01-formation-placement-controls.md#repeated-regional-admission)
before and after the change on `0f493911` with the [#081 stack](#crowd-baselines).
Use Scheduled spatial Navigators, radius three, no movement group and no
physical response. Compare the same starts and map within each row.

| Grid | Algorithm | Candidate checks | Last start | Last arrival |
| --- | --- | ---: | ---: | ---: |
| Volume, floor only | A* | 2,470 → 265 | 80 → 15 | 118 → 60 |
| Volume, floor only | Flow | 3,211 → 271 | 103 → 12 | 150 → 62 |
| Single layer, floor only | A* | 500 → 59 | 18 → 9 | 58 → 54 |
| Single layer, floor only | Flow | 650 → 62 | 23 → 6 | 74 → 56 |

The first walker still moved on frame 10 in the volume and frame four
on the single layer. Every A* trip took ten builds and 324 expansions.
Flow took four builds and 36 expansions. Authoring Gas-only exclusions
already allowed sharing. Those four controls kept their original results.
All eight cases matched across Release and ReleaseLean. For the
[#081 controls](../../benchmarking.md#whole-crowd-replays), compare
one baseline Release run, two candidate Release runs and one Lean run.
All 38 trip replays, 12 sparse transfer cases and four identical-order
cases matched, including individual starts and arrivals where reported.
Use these runs for outcomes only. Other tests ran concurrently.

A missing slot can become a goal on a later publication without touching
a recorded page. The [scheduler](../../../src/Trailblazer/Pathing/Search/Admission/NavigationRegionWindow.cs)
can still reuse a completed scan within the original queue, graph version
and GridWorld change sequence. Each reader pays for the whole logical
scan and inherits the missing-slot flag. Its guide still expires on any
graph publication. The [regressions](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.RegionSharing.cs)
cover independent builds, ordered copies across frames, short budgets,
world changes, insertion, suppression and both hex orientations.

### What ten walkers cost

In a disposable Release host, alternate six pairs of fresh processes.
For each of 26 rounds use a new world per case, then repeat with new
walkers on the same world. Time submission through the last arrival,
including all commits and late steps. Use `Stopwatch` and Windows
thread cycles. Take the median of rounds 17–26 per launch, then the
median time or paired cycle change across launches.

Run each row below with A* then Flow. Follow each dense room with its
Gas-filled control. For sparse storage allocate X = 0…21, Z = 0…11 at
local Y indices 0…2 in the original volume. For alternating orders
change the destination of odd zero-based walkers to (13, 4) on the
same floor. Keep the original submission order.

| First trip in each world | A* ms | A* cycles | Flow ms | Flow cycles |
| --- | ---: | ---: | ---: | ---: |
| Volume | 6.00 → 5.63 | −6.0% | 4.65 → 3.27 | −29.6% |
| Single layer | 5.20 → 5.24 | +1.3% | 3.38 → 3.08 | −9.1% |
| Sparse volume | 6.39 → 5.90 | −7.3% | 4.86 → 3.35 | −30.7% |
| Alternating destinations | 6.81 → 6.23 | −8.2% | 5.91 → 4.88 | −17.3% |

Single-layer A* ranged from −3.1% to +2.1%. The filled controls varied
by up to 2.5% either way. The first volume A* trip in each process,
including first use, took 185 ms on both builds to the nearest millisecond.
The sparse replay matched the dense volume frame for frame. Earlier
starts can change how walkers dodge. All ten arrived, but without physics
all 45 pairs still overlapped in the single-destination room. Keep the
[placement controls](2027-01-01-formation-placement-controls.md#contact-and-capacity).

### First use and steady work

Measure current-thread allocation separately. Pre-size the host sets
for crossings and arrival positions to ten before submission. Without
that control one extra distinct position could grow a set by 664 B.
Run six rounds of four trips per world, taking the last three rounds.
The first A* volume trip allocated 316,072 → 316,872 B during the
frames, consistent with five additional [160 B readers](#world-memory)
in use together. Flow stayed at 321,968 B. Alternating two partially
mapped destinations can now use the existing second [scan buffer](2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#spatial-replay).
Each buffer measured 3,024 B on both builds. First-trip allocation rose
3,664 B for alternating A* and 3,024 B for alternating Flow. Across
all six cases, subsequent trips matched at 4,320 B for A* and 7,120 B
for Flow, including submission.

For direct requests, schedule the ten orders before stepping, collect
and release every ready guide each frame and hash the ten raw costs
in submission order. A warm batch allocated 3,600 B on both builds.
In the initial six pairs, run 301 batches per case in the same order
as the trips. After the floor-only volume, the fully mapped control
took 171% more cycles for A* and 108% more for Flow. The two builds
had just done very different amounts of work. Four pairs with a common
warmup reduced the differences but still ran partial maps first.

Repeat six pairs starting with ten rounds of the fully mapped volume,
then the fully mapped layer, then the two floor-only maps. Use a fresh
world per algorithm per round. Record batch one and batches 242–301.
All 9,516 recorded hashes matched. Compare timings for the last 60.
In the tenth volume control, cycles differed by +1.8% / +1.4% (A* / Flow),
with both signs across launches. The layer differed by +1.9% / +1.8%.
The floor-only volume saved 83% / 84% and the layer saved 70% each.
Match prior work when timing controls. The short mixed sequence
remains sensitive to warmup.

### Pacing the crowd

The median of first-trip peak frame times rose from 237 to 307 µs
for A* and 131 to 134 µs for Flow in the volume. On the second trip
the peaks went from 81 to 174 µs and 62 to 102 µs. More orders can
finish admission in the same frame.

To trade some of the earlier starts for smaller peaks, repeat with
`operationStepLimit` set to 4, 8 or 16 instead of 96. In three launches
use rounds 25–36 of 36, pre-sizing the host sets as above. At eight
operations the first A* peak fell from 304 to 277 µs, with the last
start on frame 23 instead of 15. Flow fell from 130 to 121 µs and
started the last walker on 26 instead of 12. Keep the limit a host
choice. Measure peaks on the host’s own workload.

## Immediate planar retries

For [#089](../benchmark-signal-hardening-backlog.md#trb-benchmark-089),
replay the [F1 top-down floor](2027-01-01-formation-placement-controls.md#first-64-steps)
on Windows x64, .NET 10.0.16 Release with default JIT settings. Compare `05a4c216` and the change with
the same five pinned siblings. Submit the first N positions in order to
(28, 19) before stepping. Keep the default 128 A* readers, no group,
no veto and a maximum travel distance of ⅛. Run standalone steering
and a steering-only Navigator2D separately. Include all actors in the
prepare and commit loops even when their first acquisition reports
`CapacityExceeded`.

Count accepted expansion charges in `NavigationWorkMeter` and calls to
`NavigationPlanarRouteWork.Find` in disposable builds. Separate submission
from the following steps. The table shows one unchanged step after
submission. A* and Flow are independent runs.

| Orders | Searches before → after | A* expansions before → after | Flow expansions before → after |
| ---: | ---: | ---: | ---: |
| 127 | 0 → 0 | 0 → 0 | 0 → 0 |
| 128 | 0 → 0 | 0 → 0 | 0 → 0 |
| 129 | 1 → 0 | 427 → 0 | 321 → 0 |
| 1,000 | 872 → 0 | 559,904 → 0 | 412,972 → 0 |

In a second 129-order run, add a disjoint grid from (80, 0, 80) to
(83, 1, 83) immediately after context simulation on step three. For
either algorithm, steps 1–5 started 0, 0, 1, 128 and 0 searches.
The waiting actor checked the new world before the next publication.
Returning stale readers let it move by step four. One other walker
then had to wait. Standalone and controller traces matched.

The first 1,000 searches still expanded 647,000 / 504,500 nodes.
Immediate returns search failures before testing publication space.
Only a completed search refused for temporary reader or byte pressure
can skip the next search. Scheduled can check minimum space earlier
because it owns the pending order. A direct caller copying a route into
a span needs no reader.

In uninstrumented Release builds, measure the whole controller frame
from context simulation through all commits and the late step. Use
`Stopwatch` for elapsed time and the current thread allocation counter
for bytes. Exclude order submission and logging. Alternate launch order
over four pairs, taking steps 3–12 of each launch. Run 127, 128 and 129
walkers in sequence, A* then Flow. Medians follow. Compare each case
with its own baseline since JIT warmup differs across the sequence.

| Walkers | A* ms | Flow ms | A* B | Flow B |
| ---: | ---: | ---: | ---: | ---: |
| 127 | 1.211 → 1.203 | 1.261 → 1.284 | 0 → 0 | 0 → 0 |
| 128 | 1.215 → 1.238 | 0.750 → 0.750 | 0 → 0 | 0 → 0 |
| 129 | 6.498 → 0.731 | 5.027 → 0.734 | 1,096 → 0 | 1,064 → 0 |

The 127 and 128 controls overlapped. At 129 a single waiting actor
accounted for most frame time. Setup adds 8 B per planar steering
session on x64. The first temporary payload refusal adds 80 B for the start
address, publication and world versions and required byte count.
There is no retained graph, search workspace or lease.

### The first 1,000 orders

Run the 1,000-controller case in a fresh process, A* then Flow. Limit
the baseline to two steps, as in F1. Run the candidate for 64. Each
column comes from a single paired run.

| Measurement | A* before → after | Flow before → after |
| --- | ---: | ---: |
| Submit the orders | 9.098 → 9.111 s | 6.863 → 6.883 s |
| First step | 7,621 → 28.5 ms | 5,532 → 6.5 ms |
| Second step | 7,574 → 10.6 ms | 5,538 → 6.0 ms |
| Second step allocated | 955,800 → 88 B | 927,808 → 0 B |
| Median candidate step 3–64 | 5.66 ms, 0 B | 6.04 ms, 0 B |

The 872 refusals added 69,760 B at submission. In both builds 128
actors moved by step two. At step 64 the same actors were traveling
and 872 still lacked a reader. None of the waiting actors repeated a
search in 64 steps. The trip continued beyond the measurement window.

Standalone and controller traces agreed on all 64,000 actor steps per
algorithm and mode, including proposals, accepted positions, headings,
costs, status and arrival. At 127–129 the four-step traces also matched
the baseline. Scheduled A* and Flow each charged 70 and 66 expansions on the first
two steps at every size, with zero step-two controller allocations.
At 1,000, 8 A* and 66 Flow actors moved by step 64. Keep the first
searches visible when comparing a burst of Immediate orders with paced
Scheduled work. Limits and the choice of acquisition mode are unchanged.

## Warm goal regions

For [#077](../benchmark-signal-hardening-backlog.md#trb-benchmark-077)
and [#078](../benchmark-signal-hardening-backlog.md#trb-benchmark-078),
compare 64 Scheduled walkers on `0afb840e` with its pinned siblings,
Windows x64, .NET 10 Release. These are simulation frames and work
counts. Other benchmarks were running, so no CPU timings are reported.

Use the disposable [M6 publication replay](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#shared-rebuild-after-publication)
with `dotnet Trailblazer.Benchmarks.dll mixed`. Keep both doors open
initially. Place a second full 12 × 12 floor at (100, 0, 100). Name
the gate map on both endpoints. Run A* and Flow separately, with
an exact goal or an inclusive radius of ¼, one or three cells.
Use the same starts and order at 32 Hz, speed four, zero local
weights and no physics. Prime all 64 queries through Immediate, check
lease status after any edit and release before submitting the wave.
Count from submission through each actor's first committed movement.

With no edit, **neither algorithm started a search**. Each row shows
the total candidate count per algorithm. Frame pairs give A* then Flow.

| Radius | Candidates | Last start | Last arrival | Distinct final positions |
| --- | ---: | ---: | ---: | ---: |
| Exact | 56 | 8 / 6 | 108 / 108 | 1 |
| ¼ | 640 | 22 / 22 | 109 / 109 | 4 |
| 1 | 640 | 22 / 22 | 103 / 103 | 4 |
| 3 | 2,304 | 74 / 74 | 104 / 104 | 24 |

Exact orders can take a [direct leg](../../../src/Trailblazer/Pathing/Search/Guide/TrailblazerGuideService.cs#L88).
Ranged orders use graph guidance and [collect candidate goals](../../../src/Trailblazer/Pathing/Search/Admission/NavigationEndpointResolutionWork.cs#L358).
The [scheduler](../../../src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.cs#L344)
keeps them outside spatial Flow's admission-proof reuse and continuation.
At 32 candidates per frame, 2,304 checks alone require 72 frames.

Change only `EndpointCandidateStepLimit` from 32 to 128 and 512.
For radius three the last start moved from 74 to 20 to 8 for A*
and 74 to 20 to 7 for Flow. Total candidates and each run's aggregate
moving-position hash stayed the same as its control. Larger allowances
concentrate the work into fewer frames. Measure peak frame cost and
competing orders before recommending any change to defaults.

### Distant publication

Suppress (6, 5) on the second map before releasing the primed results.
All exact leases stayed valid. All 64 ranged leases became stale for
each radius and algorithm. [Regional resolution](../../../src/Trailblazer/Pathing/Search/Admission/NavigationEndpointResolutionWork.cs#L105)
requests a world stamp even when the destination names a map.

| Radius | New builds A* / Flow | Last start A* / Flow | Last arrival A* / Flow |
| --- | ---: | ---: | ---: |
| Exact | 0 / 0 | 8 / 6 | 108 / 108 |
| ¼ | 64 / 2 | 58 / 40 | 132 / 142 |
| 1 | 64 / 2 | 50 / 40 | 121 / 136 |
| 3 | 64 / 2 | 76 / 93 | 106 / 173 |

As a positive control, close the actual gate instead. Exact orders
needed 32 A* builds or one Flow build. Ranged orders needed 64 or one.
All walkers arrived. The unchanged and distant-edit runs repeated
byte for byte at default limits. Distinct positions say nothing about
exclusive ownership or physical separation.

## Goal-region experiments

On `da3cde1c` and its CI pins, rerun [mixed](#warm-goal-regions) on
Windows x64, .NET 10.0.16 Release, `UseLocalLsfStack=true`. These
are disposable probes in the benchmark assembly. The [implementation
plan](2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md)
separates guide validity from discovery.

Use 128 cache entries and 128 lease slots per algorithm. The 12 × 12
gate floor has openings at (6, 5) and (6, 11) in the wall at x = 6.
Aim at (10, 5) with Solid walkers of radius ¼ and height one, transitions
off. For actor i from 0 to 63 take `j = (5 * i) % 32` and z = 2 + ⌊j/4⌋.
Index by `j % 4` into [1, 2, 3, 4] for the first half and [7, 8, 9, 11]
for the second. Close (6, 5) locally or on the distant map.

### Which edits matter

Ranged spatial queries preserve the raw GridWorld stamp. Independently,
[A*](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
and [Flow](../../../src/Trailblazer/Pathing/Search/Flow/Integration/NavigationFlowFieldWork.cs)
require the exact graph version for any nonempty regional goal set.
The unrelated overlay changed that version.
Keeping the raw check and using recorded dependencies for fully covered
named Solid regions alone removed all distant rebuilds. At radius three
the last start still took 74 frames and discovery still cost 2,304 checks.

Hold one Immediate lease from (2, 5) at radius three through each edit.
For this single-reader control the distant suppression is at (7, 5).
Check status, release and reissue, retrying a stale Flow cache hit.
Cross both algorithms with named and unrestricted destinations. Of 40
cases only the two named, fully covered distant edits retained the lease.
All reissued costs matched the original implementation.

- Suppressing (7, 5), lowering its clearance or closing (6, 5) changed
  cost 5 → 16. Restoring (7, 5), inserting the missing cell or raising
  clearance changed 16 → 5. Rejected reads matter even off the old route.
- Registering a raw grid, publishing a competing map or editing the
  distant map with a hole in the candidate set still invalidated the
  result. A missing slot kept the conservative graph check.

### Sharing destination work

Count calls to `ConsiderCandidate` by endpoint. Warm radius three used
64 starts and 64 × 35 destination visits. The trial reused the ordered
legal destinations and their dependencies for the same graph and wave,
leaving **64 + 35 = 99** visits. The combined trial includes the named
region change above. Frame pairs show A* / Flow.

| Radius three | Last committed start, original → trial | Last arrival, original → trial | New builds, original → trial |
| --- | ---: | ---: | ---: |
| Unchanged | 74 / 74 → 9 / 7 | 104 / 104 → 85 / 84 | 0 / 0 → 0 / 0 |
| Distant overlay | 76 / 93 → 9 / 7 | 106 / 173 → 85 / 84 | 64 / 2 → 0 / 0 |
| Gate closed | 102 / 83 → 51 / 16 | 200 / 186 → 183 / 172 | 64 / 1 → 64 / 1 |

All 64 leases still went stale per algorithm at gate closure. Sixteen
actors started in range, so the last start measures the other 48.
All 24 combinations of radius, algorithm and edit yielded 1,536 arrivals
per build. The baseline repeated byte for byte, as did the results across
four combined variants. Moving-position hashes, step counts and distinct
finishes matched across builds, including 24 positions at radius three.
Frame timing changed. Warm radii ¼ and one went from 640 visits to 73
and last starts from 22 / 22 to 8 / 6. Exact stayed at 56 and 8 / 6.

A straight approach cannot choose the winner. From (8, 11) with radius
four, the nearer candidate (10, 9) has a clear ray but graph cost four.
The route to (8, 8) costs three. Both algorithms reproduced this with
the center open and suppressed. Even granting prior knowledge of the
selected terminal, only 20 of 48 movers had a clear direct approach at
radius three. Substituting those exact orders moved the last start to
52 and reduced distinct finishes to 18. This omits discovery cost.

### Delivery and frame cost

Schedule the same 64 warm orders directly and take and release results
as soon as ready. With 32 candidate credits per frame the first result
still took two frames. The last moved from 72 / 72 to 7 / 4. At one
credit, first stayed at 36 and last fell from 2,304 to 99 for both.
Compare three waves per algorithm and allowance across nine cases
(6,912 orders per build). Include reversed order, alternating radii,
leader cancellation after frame one, suppressed center, unrestricted
goal, exact orders, tight lookups and alternating candidate budgets
of 35 and 36. Per-ticket statuses and costs matched. The latter split
still gave 32 failures and 32 successes.

Alternating radius three and one defeated replacement on every miss
(1,472 checks in 46 frames). Keeping the first entry took 387 in 13.
A lazy second selected by radius took 108 in seven. This tests two
alternating radii only. Each entry used 4,360 B of scratch.
First mixed wave allocation rose 6,160 / 4,360 B. Warm waves remained
at 23,040 B each. In the warm Navigator trip at radius three, sample
after each `LateSimulate`. End-of-frame peak active leases rose 37 → 53
for A* and 38 → 59 for Flow. Peak leased bytes rose 51,320 → 65,400
for A* and stayed at 10,232 for Flow.

For the direct radius-three wave, alternate four pairs of tiered processes
on CPU 2 with concurrent GC off, 400 warm waves then 200 measured.
Compare medians of process medians in thread cycles. Include submission
in the wave. Measure each frame from `Simulate` through transfers and
`LateSimulate` and take the busiest frame per wave.

| Algorithm | Whole wave, millions of cycles | Busiest frame, thousands of cycles |
| --- | ---: | ---: |
| A* | 4.78 → 1.75 | 100 → 307 |
| Flow | 4.86 → 1.48 | 128 → 520 |

A separate pacing sweep (700 warm, 200 measured) at 96, 32 and 16
operations per frame put the trial's busiest frame at 238, 95 and 93
thousand cycles for A* and 511, 142 and 98 for Flow. At 32 the Navigator
last starts were 21 / 15 and last arrivals 87 / 86. At 16 they were
35 / 27 and 90 / 88. The cycle measurements exclude movement and physics.

**Exact-order cost remains open.** After the two regional workloads,
exact waves used 17% / 13% more cycles. In fresh processes with 2,200
exact warmups and 200 measured waves, the first four pairs showed
4% / 2% more. Five further pairs showed +0.1% / −1.5% with swings in
both directions. Vary order and warmup independently before attributing
the difference to the scheduler.

### Planar fan-out

At 16 Hz schedule 64 planar tickets on a flat Solid line x = 0…18,
layer one, with authored side-view support. Start at `i % 8` and aim at
18. Take and release on readiness. Compare exact with radius three.
The first answer arrived on frame one throughout this comparison.

| Mode | Exact checks / last transfer | Ranged checks / last transfer | Trial checks / last transfer |
| --- | ---: | ---: | ---: |
| Top-down A* | 128 / 15 | 832 / 26 | — |
| Side-view A* | 128 / 19 | 1,024 / 32 | — |
| Top-down Flow | 240 / 10 | 3,744 / 117 | 1,560 / 49 |
| Side-view Flow | 240 / 10 | 4,608 / 144 | 1,920 / 60 |

[Planar Flow](../../../src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.Planar.cs)
repeated admission against routes starting elsewhere. Eight origins
gave 64 + 56 + … + 8 = 288 admissions at 13 or 16 checks each.
One origin needed 64. Reversing or grouping the eight starts did not
help. Skipping known mismatches after first admission took 120 admissions
and preserved terminals, summed cost 736 and edge counts 224 / 340.
The trial kept regional frontier continuation disabled. Verify changed
graphs, capacity and promotion separately before relying on that skip.

## Crowd baselines

[TRB-Benchmark-081](../benchmark-signal-hardening-backlog.md#trb-benchmark-081)
uses the [existing benchmark host](../../benchmarking.md#whole-crowd-replays).
Start with Trailblazer `d1f67b1a` plus this capture change, Windows x64,
Core i7-9700K, SDK 10.0.405, .NET 10.0.16, default tiering and GC,
`DOTNET_PROCESSOR_COUNT=4` and `UseLocalLsfStack=true`. The pinned sources
were Chronicler `9cf9296f`, FixedMathSharp `d35a8113`, SwiftCollections
`825ac4dd`, GridForge `8ee6425f` and Gravitas `0a792ccd`. Timings below
use Release. Repeat the same build before comparing another revision.

### The historical 2 ms allowance

Run the [balanced guided frames](../../benchmarking.md#complete-guided-host-frames)
command with three launches, ten warmups and 30 actual blocks. Use
`AnalyzeGuidedFrames.ps1` on the console log. Each block follows 32
preparation frames with 64 timed frames at 32 Hz. The historical host
steps the context and then prepares and commits each actor in turn.
It excludes the late world step, initial acquisition and map publication.

| Case | Median block ms | Frame median / p95 / p99 ms | Peak ms | Frames over 2 ms | Final frame checksum |
| --- | ---: | ---: | ---: | ---: | ---: |
| A*/100 | 74.12 | 1.15 / 1.34 / 1.55 | 2.34 | 4 | `-1044458417119728861` |
| Flow/100 | 38.94 | 0.61 / 0.77 / 0.90 | 1.35 | 0 | `-4467981761698902653` |
| Flow/500 | 241.70 | 3.74 / 4.42 / 4.80 | 5.77 | 5,760 | `-7942774534287137149` |

Each case had 5,760 measured frames, 0 B of frame allocation and no GC
overlap. All frame checksums matched a separate sizing run during other
validation work. That run measured Flow/500 at 4.03 / 4.93 ms median / p95.
Keep the quiet run as the reference. The historical 4.39 / 5.01 ms came
from a different runtime and launch protocol. This comparison establishes
a baseline only. Every Flow/500 frame still missed 2 ms.

### From submission to arrival

The [38 trip cases](2027-01-01-crowd-baselines.csv) matched across
Release and ReleaseLean, including every actor’s start and arrival,
movement counts per frame, acquisition counters and replay hashes.
The hash folds committed XYZ, first start, first arrival and waiting
status in actor order each frame. Read it as signed 64-bit text. These
32 Hz spatial runs use a motor and steering, with no physics response.
Arrival can leave bodies overlapping.

Repeat [crowd-capture](../../benchmarking.md#whole-crowd-replays) with
the following repetition counts. Discard the indicated initial runs
from timing only. The CSV takes the median within each launch, then the
median across launches, separately for each column. Peak means the
median of trip maxima. The last three columns describe the first frame
matching that peak in launch and repetition order. Moving at p99 is
sampled on each trip’s p99 frame. Use the raw arrays for individual spikes.

| Selection | Launches × repetitions | Discard per launch |
| --- | ---: | ---: |
| edits | 3 × 17 | 12 |
| gate | 3 × 7 | 2 |
| pursuit | 1 × 7 | 2 |
| wall | 1 × 5 | 2 |
| wide | 1 × 4 | 1 |

Cold starts with empty caches. Repeat uses fresh actors in that world.
Primed trips follow Immediate requests and, except for the exact control,
an overlay. Setup is shared across cold and repeat rows. Publication
measures the final edit separately. Trip time excludes setup, priming,
actor activation and the first order. Peak leased plus reserved bytes
and cached bytes are separate end-of-frame samples. They can include
the same payload. First guide means the first observed guided walker.
Start percentiles omit walkers already in range. A turnback means a
negative dot product between successive nonzero steps.

#### First use

In all three fresh `gate` launches, A*/64 peaked on frame two before
any walker moved (94.48–104.91 ms, 5,856 B). Median world setup,
activation and submission took 245.94, 33.68 and 7.76 ms respectively.
The first trip took 1,360.61 ms and allocated 125,728 B at the median.
After two warmups the same empty-cache trip took 204.39 ms and
110,560 B. Its median peak was frame 21 at 5.04 ms with 40 walkers
moving. Separate first execution from cache state before attributing
a spike to search or steering. These samples include runtime startup
effects and do not isolate compilation.

#### How many walkers move at once?

Use [M6’s gate](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#where-the-frame-goes)
in reverse origin order. These are cold trips. The weighted timer includes
counting accepted group contributions. Zero weights change the trajectories
as well as the work, so subtracting the two timings cannot isolate a method.

| Walkers | First / last start | Last arrival | Group contributions | Frame p99 ms, default / zero weights |
| --- | ---: | ---: | ---: | ---: |
| A*/64 | 3 / 34 | 184 | 322,698 | 3.60 / 2.31 |
| Flow/64 | 17 / 32 | 192 | 341,577 | 2.12 / 1.29 |
| A*/128 | 4 / 126 | 281 | 1,483,977 | 5.18 / 2.75 |
| Flow/128 | 34 / 56 | 299 | 1,185,140 | 4.30 / 2.47 |

For [formation placement](2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough),
compare the same 64 walkers chasing a target shifted by +1, +2 and +1
along Z on frames 17, 33 and 49. Cold Flow first moved on 51, repeat
on 3. The cold trip ended on 227 with ten distinct positions and 1,489
overlapping pairs. The repeat ended on 215 with one position. Test
retarget cadence separately from spacing.

#### Long trips and ticket pressure

- The [100-walker wall](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#starting-and-moving-together)
  used 10,000 nodes, one workspace and 101 readers. Flow started 31
  builds with continuation, expanding 9,895 nodes in total. First / second /
  median / last movement was 919 / 935 / 1,023 / 1,086. The last arrival
  was 3,024. Repeat used one checkout and 99 followers, with starts
  3 / 3 / 9 / 15 and last arrival 1,976. Peak cache was 761,216 B in both.
- The [1,000-walker gate](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-held-up-the-second-walker)
  keeps 65 tickets with 1,008 readers, 1 MiB of descriptor space,
  zero weights and retirement on arrival. Far first gave starts
  164 / 164 / 231 / 298. Moving actor 991 to the front for submission
  and the first prepare gave 16 / 170 / 233 / 300. Both orders exposed
  935 walkers to capacity pressure and all arrived by frame 762. Both
  repeats started the last walker on 138 and finished on 595.

#### Publication and recovery

Reproducing [D5’s 64-walker edits](2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#whole-frame-cost)
gives the following reference for radius three. Sixteen walkers already
meet the order. A distant edit preserves every route. Closing the gate
requires the bypass. Reopening starts from a primed, closed gate.

| Edit | Last start A* / Flow | Last arrival A* / Flow | Build starts A* / Flow | Trip ms A* / Flow |
| --- | ---: | ---: | ---: | ---: |
| Distant | 9 / 7 | 86 / 89 | 0 / 0 | 24.49 / 26.94 |
| Close | 51 / 16 | 234 / 204 | 64 / 1 | 65.38 / 63.12 |
| Reopen | 34 / 16 | 116 / 99 | 64 / 2 | 29.37 / 30.71 |

Keeping one stale reader through these gate changes preserved movement
hashes. On closure, Flow’s peak leased plus reserved bytes rose from
360,896 to 370,600. All leases and reservations drained after reset
and disposal. Use the new elapsed times for future comparisons. D5’s
7.4% additional A* trip cycles at closure and 25% saving on the distant
edit compared different revisions.

### Sparse transfer order

Follow [D5’s blocked region](2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#sparse-maps-and-publication)
with 64 starts ordered by increasing X then Z or the reverse. Use 240
lookups and 32 candidate credits, one workspace and 128 readers.
Run `crowd-capture sparse 2`. Compare the same host and sibling pins
with the core from `eb5ad78f` (before [#084](#trb-benchmark-084---repeated-offers-of-short-regional-fields)).
Each pair below is forward / reverse. Both hex orientations agreed on timing.

| Grid | Component slots | First transfer | Last before | Last now | Builds now | Candidates now |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Rectangle | 1 | 50 / 47 | 101 / 201 | 101 / 103 | 1 / 3 | 1,664 / 1,716 |
| Rectangle | 2 | 50 / 47 | 55 / 152 | 55 / 58 | 1 / 3 | 89 / 91 |
| Hex | 1 | 78 / 76 | 113 / 190 | 113 / 114 | 1 / 2 | 1,152 / 1,170 |
| Hex | 2 | 78 / 76 | 88 / 165 | 88 / 89 | 1 / 2 | 81 / 82 |

D5 recorded 56 / 153 and 90 / 167. The original driver did not pin every
setting or ring order. Use the matched rows above. With one slot the
origin fills the component list. The conservative capacity check then
falls back to a fresh scan even if the goal uses that same component.
Two slots permit replay. Every terminal and raw cost matched uncached
Immediate. Hashes were `1306969225332920195` (rectangle),
`-2421074028530582859` (pointy) and `-3245453314405163089` (flat).

### Orders and world capacity

Repeat [#070’s identical orders](#trb-benchmark-070---identical-warm-spatial-flow-orders)
with `crowd-capture identical 4`. Each cold wave starts one build.
Each warm wave checks out one payload with 63 or 999 followers and
pays cost 11 per route. Take the median wave per repetition, then the
median of the four results. Times include submission through disposal.

| Readers | Warmup / timed waves | First / last transfer | Warm A* / Flow ms | Bytes per wave | Transfer hash |
| --- | ---: | ---: | ---: | ---: | ---: |
| 64 | 20 / 80 | 2 / 17 | 1.39 / 0.47 | 23,040 | `-1051677340049120456` |
| 1,000 | 2 / 5 | 1 / 250 | 9.06 / 6.81 | 360,000 | `2719255493115583110` |

Run [query-capacity-capture 2](../../benchmarking.md#query-slot-reservation)
and [world-memory-capture 3](../../benchmarking.md#world-memory-and-replacement)
with concurrent GC disabled. Mixed waves completed 1, 2, 4 and 8 queries
at their respective slot limits. At two slots, median live bytes in
both profiles were 18,448,304 with 128 readers per pool and 19,281,936
with 1,000. Two simultaneous worlds retained 36,896,608 and 38,563,872 B
respectively. A replacement returned to the one-world median.

## Closed Signals

### TRB-Benchmark-086 - Baseline publication storage

**Decision.** Each default discovery binds exactly one grid generation.
Use GridForge’s `AdvanceCoveredVoxelIndices` to fill the existing index
buffer. Filter planar layers in place before the single baseline capture.
Charge both sides of a closed face and absent sparse cells. Keep the same
generation check, stale discard and per-frame limits.

**Setup.** Repeat [world-memory-capture 3](../../benchmarking.md#world-memory-and-replacement)
with concurrent GC off on Windows x64, .NET 10.0.16. Compare Trailblazer
`baad2ba3` and its GridForge pin `cfb494fb` with both changes together.
At two search slots and 128 readers per pool, setup fell from 27,361,408
to 18,448,480 B. Release and ReleaseLean matched across all 60 new setup
samples. The 8,912,928 B saving includes the 65,536-element full-address
array and its owner’s reference. The remaining index array costs 1,048,600 B. Median retained bytes for two live worlds fell from
54,722,464 to 36,896,608. A 256-address staging buffer used 18,483,328 B
at setup and needed up to 256 snapshot entries per full scan.

**Publication.** In a temporary Release harness, rotate the three builds
over six launches each. Discard four warmups and measure seven fresh
worlds per scene per launch. With concurrent GC off, admit a default Gas
map at the origin, collect, wait for finalizers and collect again before
timing complete `Simulate` and `LateSimulate` pairs until materialized.
This isolates publication after setup. A live host can see different GC costs.
Compare per-frame probes, receipt frame and ordered physical indices.
All three matched, including total frame allocations. Values below are
median elapsed milliseconds summed over the listed frames.

| Grid | Probes | Frames | Original | 256 at a time | Indices |
| --- | ---: | ---: | ---: | ---: | ---: |
| Dense 8 × 8 | 64 | 2 | 0.37 | 0.37 | 0.37 |
| Dense 48 × 48 | 2,304 | 8 | 14.23 | 14.35 | 13.98 |
| Sparse 256 × 256, 256 present | 65,536 | 2 | 9.31 | 8.26 | 6.94 |
| Same, 257 probes per frame | 65,536 | 257 | 13.51 | 11.94 | 12.76 |
| Sparse 256 × 256, empty | 65,536 | 2 | 4.64 | 3.59 | 2.21 |
| Pointy hex | 1,134 | 5 | 7.33 | 7.51 | 7.38 |
| Flat hex | 1,134 | 5 | 7.33 | 7.49 | 7.20 |
| Top-down shared face | 4,608 | 2 | 2.88 | 2.86 | 2.73 |
| Side-view shared face | 4,608 | 2 | 2.81 | 2.80 | 2.73 |

Seed sparse addresses at `(x, 0, 13*x % 256)`. Hex bounds end at
`(79, 0, 79)` with unit radius and height. Both planar grids use
48 × 2 × 48 cells, layer 1 at Y = ½. Small dense and hex differences
varied across launches. Chunking edged ahead in the split trial, where
the work allowance itself already limited each call.

**Provider control.** Twelve repeated full scans per sample of the empty
grid with reused storage took 6.40 million thread cycles per scan before,
5.30 million for full addresses after and 2.11 million for indices.
All allocated 0 B after warmup. Medians cover six launches of ten samples.
Only a probe with no output space needs to retain a full pending hit.

**Revisit under live edits.** A pre-existing restart may repeat seed work
if the world changes between enumeration and physical capture. The rebuild
clears its identity while the cursor can still hold an old run. Force that
interleaving and measure seed passes before changing when discovery begins.
Stale output must still be discarded.

### TRB-Benchmark-087 - Default search capacity

**Decision.** Reserve two search slots on attachment. The
[coordinator](../../../src/Trailblazer/Pathing/Search/Admission/NavigationQueryAdmissionCoordinator.cs)
allows one active request or batch per algorithm. Public Immediate and
Scheduled requests each use one slot, including planar routes. Raising
the ceiling to eight had no effect on public concurrency. Keep the
eight-item batch envelope. With two free slots an internal batch admits
at most the first two items in deterministic order. Graph or payload
limits can further reduce that prefix. Larger configured capacities
still reserve workers up front.

**Memory.** Repeat [#085’s slot and world captures](#trb-benchmark-085---shared-search-ray-buffers)
on `4547fe2d`, then refresh FixedMathSharp to `d35a8113`,
SwiftCollections to `825ac4dd` and Gravitas to `0a792ccd`. Compare that
control with the new default on the same stack. GridForge stays at
`cfb494fb` for registration-aware scans. Keep eight snapshot checkouts
and 128 readers per pool. With background GC off, each owned world saves
29,305,440 B (56,666,848 → 27,361,408 B). Two live worlds save 58,610,880 B
(113,333,344 → 54,722,464 B retained after collection). Release and
ReleaseLean matched on all 60 setup samples and the allocation and
admission results of all 256 slot samples.

A separate trial capped workers in each gate at the smaller of the slot
count and `MaxBatchItems`. Setting the latter to one took setup to
25,180,968 B but rejected every multi-item batch before admission.
Keep the extra 2,180,440 B to preserve the batch envelope and avoid
building a second worker during acquisition.

**Creation and replacement.** Use [#085’s startup probe](#search-buffer-timings)
with default GC. Compare the original, refreshed and two-slot builds
in 24 fresh process triples per pattern, alternating order. Dispose the
previous world before the next creation (serial) or immediately after
it (overlap). Measure creation only. Report median elapsed milliseconds
by position and median paired total cycle changes versus eight slots
on the refreshed stack.

| Three worlds | First | Second | Third | Total cycles |
| --- | ---: | ---: | ---: | ---: |
| Serial, eight slots | 50.41 | 11.81 | 4.45 | baseline |
| Serial, two slots | 49.23 | 0.70 | 0.66 | −25.2% |
| Overlap, eight slots | 49.82 | 12.39 | 3.58 | baseline |
| Overlap, two slots | 49.02 | 0.72 | 0.72 | −22.4% |

Against the original pins the savings were 24.9% and 23.1%.
Record `GC.CollectionCount` and `GC.GetTotalPauseDuration` around creation.
In five additional pairs per pattern, observe runtime GC start and end
events separately from timings. Both widths collected twice during first
use. Eight slots triggered a generation 2 collection during the second
creation. Two slots triggered no collections during the second or third.
This does not isolate the cause of every pause.

Extend each pattern to 32 creations over eight more triples. Collections
returned. Take the second slowest of creations 2–32 as each run’s p95.
The median p95 fell from 22.88 to 14.37 ms serially and from 21.21 to
15.33 ms with overlap.
Sum cycles for all 32 creations before comparing each pair. The median
savings were 57.8% and 59.2% respectively on matching pins (57.5%
and 58.9% versus the original build).

**Batch control.** In a disposable copy of the
[slot capture](../../benchmarking.md#query-slot-reservation), request
two and eight slots explicitly. After the first mixed batch on each map,
warm 50 repeats and measure 500 more on that map. Run one warmup round
then two measured rounds in eight fresh process triples. All three builds
published the expected prefix at cost 15. First batches allocated 18,792
and 102,152 B respectively. All 8,000 warm samples per width per build
allocated 0 B inside the measured operation. With the refreshed pins,
two-slot warm medians ranged from 49–88 µs per batch before the change
and 49–89 µs after it. Eight-slot medians ranged from 140–197 µs before
and 139–194 µs after. These runs show no consistent timing change.

### TRB-Benchmark-085 - Shared search ray buffers

Compare `01f50a9b` with [#085](../benchmark-signal-hardening-backlog.md#trb-benchmark-085)
on the [#080 stack](#world-memory) with the pinned siblings. Repeat
both captures with process-local `DOTNET_gcConcurrent=0`. Release and
ReleaseLean matched on all 60 setup allocations and on bytes, admissions
and completions in all 256 slot rows. Live heap estimates varied by up
to 8,224 B between profiles.

| Slots | Owned before | Owned after | Saved per world |
| ---: | ---: | ---: | ---: |
| 1 | 25,181,064 | 22,477,168 | 2,703,896 B |
| 2 | 32,769,232 | 27,361,408 | 5,407,824 B |
| 4 | 47,945,568 | 37,129,888 | 10,815,680 B |
| 8 | 78,298,240 | 56,666,848 | 21,631,392 B |

The table uses 128 readers per pool. Savings were identical for 1, 100,
500 and 1,000. Two live default worlds retained 113,333,344 B, down
from 156,596,128. First A* and Flow allocations stayed at 5,712 and
13,272 B. Every mixed batch admitted and completed exactly its prefix
at cost 15. The eight-slot batch still allocated 102,152 B.

Repeat the filled-pool and 1,300-reader controls below. At eight slots
and 1,000 leases per pool the filled checkpoint fell to 57,713,080 B.
Overflow still refused both requests. The 1,300-reader setup fell
from 49,067,880 to 38,252,200 B with transfers on frames
1 / 15 / 29 / 30 / 30. No warm allocation appeared in either case.

#### Search buffer timings

Windows x64, SDK 10.0.405, runtime 10.0.16, default JIT,
Release, `DOTNET_PROCESSOR_COUNT=4`. Run a disposable consumer
as `dotnet Trailblazer.Benchmarks.dll N` with background GC off,
alternating launch order. Time synchronous guide requests including
cost checks and disposal. Record process cycles and elapsed time
separately. Use two default worlds with the [#080](#world-memory)
64-cell line. Request A* then Flow from 40 to 0 and check both costs
are 40. The second world has zero reusable entries in both pools.
After first use, warm 1,000 pairs on the first and 16 on the second.
Run A* and Flow in parallel ten times each on the second. Measure
100 × N cached pairs, N serial rebuild pairs, then two parallel loops
of N rebuilds, one per algorithm. Finish by creating and disposing
four empty worlds.

| Pairs of fresh processes | N | Cached | Rebuild | Overlap | Four empty worlds |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 16 | 180 | +0.5% | −2.7% | +16.7% | −65.1% |
| 10 | 450 | −1.4% | −0.3% | +0.1% | −66.3% |
| 6 | 900 | −0.1% | −0.5% | +1.6% | −60.4% |

Median paired cycle changes. Short overlapping trials ranged from −27%
to +50%. For the two longer sets combined, overlap took +0.2% cycles
and −1.8% elapsed time. No consistent sustained difference emerged.
Cached pairs allocated 0 B. Across 32 pairs, the first A* and Flow
requests changed by −0.1% and +0.4% in cycles. Exclude one incomplete
[baseline process](../issue-tracker.md#trb-issue-202---baseline-search-replay-exited-before-timing-completed)
at N = 900 from timings.

**Fresh processes.** In the 32 pairs with background GC off,
first creation used 1.1% more median paired cycles. Isolate setup in
40 more alternating pairs using the default GC and the same consumer
and dependency binaries, swapping only Trailblazer. Read the default
settings and warm the counters, then create and dispose three empty
owned contexts sequentially. Measure each creation with
`QueryProcessCycleTime`, `Stopwatch` and `JitInfo`.

| Creation | Median elapsed before | After | Paired cycles |
| --- | ---: | ---: | ---: |
| First | 41.44 ms | 40.80 ms | −1.5% |
| Second | 2.80 ms | 9.28 ms | +170.5% |
| Third | 18.69 ms | 4.26 ms | −74.0% |
| All three | 63.09 ms | 62.48 ms | −8.7% |

Only the first creation compiled methods (406 → 412, about 0.50 ms
more compilation time). Every pair showed a slower second creation
and a faster third. Four separate runs with collection counters
showed varying collection schedules. The cause of the shift is
unconfirmed. Revisit consecutive loads and overlapping replacement
under [#087](../benchmark-signal-hardening-backlog.md#trb-benchmark-087).

### World memory

For [#080](../benchmark-signal-hardening-backlog.md#trb-benchmark-080),
use `debba18f` with its pinned siblings, Windows x64, .NET 10.0.16,
default JIT, Release and ReleaseLean. Run the [slot capture](../../benchmarking.md#query-slot-reservation)
and [world capture](../../benchmarking.md#world-memory-and-replacement)
in separate processes. Keep eight snapshot slots. Counts below are bytes.
Use `DOTNET_gcConcurrent=0` on the capture processes for the table.
With normal background GC, attachment counters varied by up to 7,808 B
and owned setup by up to 5,952 B. Keep normal GC for timing.

| Concurrent searches | Attach, 128 readers | Owned, 100 | Owned, 128 | Owned, 500 | Owned, 1,000 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 25,171,488 | 25,154,296 | 25,181,064 | 25,536,696 | 26,014,696 |
| 2 | 32,759,656 | 32,742,464 | 32,769,232 | 33,124,864 | 33,602,864 |
| 4 | 47,935,992 | 47,918,800 | 47,945,568 | 48,301,200 | 48,779,200 |
| 8 | 78,288,664 | 78,271,472 | 78,298,240 | 78,653,872 | 79,131,872 |

Each column gives setup allocation at the stated limit **per pool**.
Use 16 attachments and the median of three owned worlds for each setting.
First A* and Flow requests allocated
5,712 and 13,272 B respectively. Every mixed batch completed its
admitted prefix at cost 15 per route. One extra slot costs 7,588,168 B
(7.24 MiB, previously 7.41 MiB). Serial acquisition saves 53,117,176 B
over eight slots but changes how many requests can be in flight.

At one slot and one reader per pool, setup took 25,024,096 B.
The first eight Flow readers also provision recovery storage up to the
snapshot limit. Avoid extrapolating the higher reader counts down to one.

**Replacement.** The default world retained 78,298,064 B through its
first empty frame. The highest live checkpoint during overlap was
156,596,128 B. Disposing the old context while keeping a reference
left 156,441,720 B. Dropping that reference left 78,298,064 B. Dropping
both returned to baseline and recreating one cost one world's storage.
With 1,000 readers per pool, two worlds retained 52,029,040 B at one
slot each or 158,263,392 B at eight. These are managed heap estimates
after collection. Transient peaks between checkpoints and process
working set are outside this measurement.

**Filled pools.** For extra controls, use a disposable
`Trailblazer.Benchmarks` consumer with concurrent GC off. Take the
median of three warmed launches per profile. Allocate host arrays before
the baseline, count synchronous current-thread allocations and force
collections between live checkpoints. Use the [1,300-reader scene](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#size-for-simultaneous-readers)
with the same 64-cell line. At each slot count, prime and release one
lease per algorithm from 40 to 0. Hold 100, 128, 500 or 1,000 copies
of **each** at once, sample Flow and check both costs are 40.
The next request in each pool returned `CapacityExceeded`. Release all,
repeat and verify no leases remain.

- At eight slots and 1,000 readers the live checkpoints were 79,131,696 B
  empty, 79,172,712 B published, 79,184,632 B primed and 79,344,472 B
  filled. The last figure persisted after release. First checkout beyond
  the prime allocated 160 B per extra A* reader and 0 B for Flow. The
  second pass allocated 0 B across both pools.
- A* charged 712 B and Flow 3,664 B of active payload regardless of
  reader count. The cache and lease counters describe the same two
  payloads here. Distinct routes can cost much more. Lowering both active
  ceilings from 80 to 4 MiB left setup unchanged. From 100 to 1,000,
  changing Flow alone added 956 B per reader at setup. Changing A* alone
  added zero.
- Repeat [#067](../benchmark-signal-hardening-backlog.md#trb-benchmark-067---spatial-flow-sampling-scratch)
  with four slots, eight A* and 1,300 Flow readers, 4 MiB per active pool,
  300 tickets, 83,400 descriptor bytes and 64 operation and endpoint
  credits each. Setup allocated 49,067,880 B (previously 49,206,832).
  Hold 1,000 Immediate readers over 20 primed fields, then submit 300.
  Live bytes rose from 49,183,232 to 49,291,232 while queued and returned
  to 49,183,232 with all 1,300 held. Flow charged 73,280 B. Transfer
  frames stayed at 1 / 15 / 29 / 30 / 30 (first, median, p95, p99, last).
  Submission allocated 108,000 B. Acquisition of the warm fields,
  collection frames and reacquisition allocated 0 B.

**Where to save memory.** Measure constructor allocations separately
after warmup. With map, page, component, covered address and interval
limits of 16 / 512 / 512 / 4,096 / 4,096, one `NavigationRayWorkspace`
allocated 2,790,448 B. Eight A* slots, eight Flow slots and a separate
immediate workspace account for 47,437,616 B. Cutting both ray limits
to 1,024 saved 34,480,128 B, but also reduced the work a ray can finish.
Cutting nodes to 1,024 and A* points to 2,047 saved 10,911,744 B.

- [#085](../benchmark-signal-hardening-backlog.md#trb-benchmark-085).
  In a disposable build, pair A* slot `i` with Flow slot `N - 1 - i`
  for equal workspace dimensions. Both gates admit prefixes with a
  combined limit of N. Share only trace scratch, intervals, body scratch,
  body cells and chain records. Keep dependency and search state private.
  Setup fell by 2,703,976 B per slot to **56,666,432 B** for a default
  world and 38,251,976 B for #067. Both profiles preserved mixed batch
  counts and costs, filled-pool limits, warm reuse and transfer frames.
  The mixed test holds simultaneous claims but advances on one thread.
  Prove exclusive ownership during worker overlap and teardown before
  adopting the layout.
- [#086](../benchmark-signal-hardening-backlog.md#trb-benchmark-086).
  At the #080 baseline, `NavigationGraphRuntime` allocated 65,536 entries each for
  `GridCoveredAddress` (136 B) and `VoxelIndex` (16 B). The baseline
  rebuild consumes only indices after layer selection. Lowering only
  `MaxBaselineAddresses` to 1,024 saved 9,805,824 B at setup but would
  leave less work per frame for large publications. [Compact output](#trb-benchmark-086---baseline-publication-storage) kept the original allowance.
- A diagnostic world with one batch item, search, reader per pool,
  snapshot lease, ticket (1,024 descriptor bytes), map per workspace,
  endpoint page, component, node, guide point and entry per ray buffer
  allocated 14,651,544 B. With one baseline address it used 4,690,224 B.
  Other settings stayed at defaults. These limits isolate storage costs
  and are too small for ordinary routes.

### TRB-Benchmark-079 - Registration-aware neighbor discovery

For [#079](../benchmark-signal-hardening-backlog.md#trb-benchmark-079)
repeat the [#071 gate](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-separation-costs)
with Trailblazer `7163efb1` and GridForge `f5d025eb` from its pinned
stack. Compare with both changes together. Use Windows x64, .NET 10
Release and a disposable `Trailblazer.Benchmarks` consumer. Run
`dotnet Trailblazer.Benchmarks.dll gate.txt 3` for spatial and
`dotnet Trailblazer.Benchmarks.dll` with `REP=3` for the top-down
equivalent. Retain the first trip separately for buffer growth.

- At 32 Hz use Scheduled A* and Flow, one group (7) and reversed
  starts in eight columns. In local indices, walker `j` starts at
  `(2 + j % 8, 1, 3 + j / 8)`. Leave a single opening at Z = 6
  in the X = 11 wall. Target (17, 1, 6). Use the standard spatial
  weights in **both** modes. The top-down default skips discovery.
- Use default spatial query and scheduling limits, zero gravity and
  `TrekSpeed.Fast`. For top-down use a steering-only
  Navigator2D, radius ⅜ and a step of ⅛ on layer 1 at height zero.
  Use eight lanes, N + 8 readers and tickets, 32 endpoint, 96 operation
  and 256 edge credits. Prepare all, accept the requested poses, then
  finish each frame. Count thread cycles from first simulation to last
  arrival and hash raw horizontal positions in actor order.

#### What the scan can prove

In separate instrumented runs across the four grouped trips per mode,
all 3,345,156 spatial and 1,820,085 top-down Navigator ticket checks
matched the scanned registration. The host can also register that same
body elsewhere. Keep the live lookup on a different hit so an earlier
encounter still counts in order, but a replacement cannot stand in for
a retired ticket. Top-down still checks map, prism, layer and address.

| Mode | Group lookups | Eligible peers | Reverse visits | Repeated in same direction |
| --- | ---: | ---: | ---: | ---: |
| Spatial | 3,675,927 | 3,333,392 | 1,600,416 | 0 |
| Top-down | 2,377,771 | 1,801,000 | 572,630 | 0 |

A reverse visit means the other actor already counted this peer that
frame. The opposite direction has its own radius, eligibility, nearest
choice and ordered force sum. No pair cache or shared frame pass.

#### Whole trips

Alternate baseline/candidate then candidate/baseline. On one logical
processor with tiering off, compare the median of the two warm trips
per launch, then the two paired changes. Cycles below are millions
for all actors together. Arrival is the last simulation frame.

| Group | Spatial before → after | Saved | Arrival | Top-down before → after | Saved | Arrival |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 64 A* | 763 → 678 | 11.1% | 184 | 1,562 → 1,512 | 3.2% | 310 |
| 64 Flow | 713 → 629 | 11.9% | 192 | 1,561 → 1,502 | 3.7% | 332 |
| 128 A* | 2,617 → 2,255 | 13.8% | 281 | 4,749 → 4,595 | 3.2% | 685 |
| 128 Flow | 2,220 → 1,926 | 13.3% | 299 | 4,730 → 4,548 | 3.9% | 702 |

For example, spatial 128 A* used 729 → 629 ms across 281 frames.
Median frame p99 across those trips was 5.55 → 4.69 ms.
With group ID −1, savings ranged from 0.1% to 2.8%. Treat small
differences as inconclusive. Every pair matched on pose hashes,
arrival and warm allocation. These runs still include route allocations.

In screening, checking the scanned registration but recomputing distance
saved 10–15% spatial and 2–3% top-down. Keeping ticket lookups but
reusing distance saved 1–3% spatial with mixed top-down results.
Use both. The [GridForge result](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/benchmark-signal-evidence.md#gf-benchmark-018--registration-aware-spatial-queries)
costs 16 B extra per buffered hit. Each mode's pooled buffer grew
through 64 then 128 slots, allocating 1,920 then 2,048 B extra once.
At 128 slots it retains 2 KiB extra per concurrent scan, shared
across sequential actors.

With normal tiering on four logical processors, repeat the grouped
cases in both orders with five trips per launch and compare the last
three. Spatial saved 7.9–9.3% and top-down 3.0–3.8%.

Two of 12 fresh top-down 64 A* candidate launches also charged 12,336 B
to the first trip. Repeat nine launches per build with the
[#060 type-cache diagnostic](#trb-benchmark-060---occupancy-storage-on-cached-wall-trips).
Once per build, the runtime table grew from 1,542 to 3,078 integers
during movement. The array and header account for exactly 12,336 B.
When the table stayed put, first trips allocated 229,232 → 231,152 B.
Keep runtime growth separate from the pooled buffer cost.

### TRB-Benchmark-084 - Repeated offers of short regional fields

Replay [D5's 1,000 readers](2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#a-thousand-independent-readers)
on `eb5ad78f` and its pinned siblings, Windows x64, .NET 10 Release.
Use the same temporary driver with 128 reusable entries, 32 endpoint
checks, 8,192 lookups and 96 operations per frame. Run both orders
with arrival radius three and again with an exact destination. Count
transfers to the host, before any movement.

| Forward, radius three | Candidate checks | Expanded nodes | Evaluated edges | First / median / last frame |
| --- | ---: | ---: | ---: | ---: |
| Original | 23,607 | 41,681 | 860,182 | 13 / 1,669 / 4,911 |
| Remember starts only | 1,086 | 41,681 | 860,182 | 13 / 1,669 / 4,911 |
| Continue search only | 23,607 | 1,415 | 29,198 | 13 / 821 / 1,426 |
| Both | 1,086 | 1,415 | 29,198 | 13 / 821 / 1,426 |

All four cases published 52 fields. Each short field still had to
qualify each waiting reader. The 22,572 misses explain the original
checks on top of 1,000 starts and 35 destination candidates. Now only
51 promotions need another start check. Reversing submission cut the
last frame from 572 to 199 with the same first transfer on 118, four
builds and 1,038 checks instead of 1,087. Exact Flow kept its transfer
order and frames (12 / 1,472 forward, 117 / 208 reversed).

Hold all leases together. Follow every field, release, suppress a cell
on the distant map and repeat. Both orders agreed with Immediate on
all costs and terminals, with 18 distinct regional finishes.
All 366,132 sample positions, targets and goal flags matched the baseline. Reissue
took 54 frames, zero builds and zero bytes in the scheduler frames.
At 32 MiB of active capacity instead of 512 MiB the original forward
and reverse transfer sequences returned. No proof or lease survived
drain.

Measure `Simulate` and `LateSimulate` on the calling thread, excluding
ticket submission, collection and sampling. Alternate the two builds
across four launch pairs. With default tiering and four logical CPUs,
take the median of the final four of ten waves in each process and
then the median across launches. Use fresh worlds for cold fields.
Pinning the JIT and the simulation to one CPU in short launches
distorted even the unchanged exact control. Six pairs with tiering off
also cut cold field cycles by 78% forward and 62% reversed.

| Cold regional field | Total cycles | Frame p99 | Frame allocations |
| --- | ---: | ---: | ---: |
| Forward | 1,002M → 185M | 110 → 98 µs | 9,519,720 → 9,076,680 B |
| Reverse | 112M → 42M | 84.5 → 101.5 µs | 729,008 → 446,384 B |

The first forward reissue after a distant edit took 3.97 → 4.11 ms
across 54 frames. Reverse reissue was mixed. Repeat with tiering off
and 20 more reissues per world after four settling waves. Across four
launches with two worlds per case, neither 64 nor 1,000 readers showed
a consistent increase. Keep the capacity checks.

The forward wave used at most
578,560 B of logical admission allowance at frame boundaries. The
pool charged 3,246,048 → 3,247,272 B for live fields. Each extension
counts a second array header (24 B) for the new rows. The earlier
rows remain shared.

Repeat the [64-walker gate](2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#what-the-host-sees)
with and without a group. All 32 runs kept first movement. Twelve
finished sooner and 20 tied. Closing the gate in reverse order moved
the last start from 76 to 18 and the last arrival with default forces
from 291 to 202. All paths with zero local weights matched after
removing waits. With steering, six trips changed final positions.
Forward gate closure needed just one field. The ungrouped zero-weight
control allocated 1,416 B more on first use. Across all four forward
gate-closure configurations the difference ranged from 1,368 to 4,560 B.

### TRB-Benchmark-076 - Shared A* checkout validation

Repeat [#070's line](#separate-capacity-checks-from-graph-validation)
against `56b0a3b6` and its pinned siblings on Windows x64, .NET 10
Release. Use A*, 4 MiB of active A* payload storage and the same
ticket and lease counts. Check cost 11 on every take. Compare the
whole wave from submission through the final late step and disposal.

Count separately from timing. Each warm reader, including the leader,
made one shared checkout and created one guide. [Checkout](../../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadCache.EndpointProofs.cs#L79)
walked the same stamp three times and [guide creation](../../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadCache.cs#L166)
twice. Each operation now walks it once when the immutable graph stays
identical. Both still read the live graph at every validation point.
Publication and take retain their own checks. At 1,000 readers, both
builds made 6,001 world checks and 6,000 endpoint-proof checks.

The timing trial used the same helper for A* and Flow. Use
[#070's warmup and paired medians](#whole-waves-and-controls) on CPU 2
with tiering off. All eight pairs improved at each size.

| Readers | Dependency walks | Transfer frames | Allocated B per wave | Time per wave | Cycles saved |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 64 | 449 → 257 | 2–17 | 23,040 | 361 → 349 µs | 5.1% |
| 1,000 | 7,001 → 4,001 | 1–250 | 360,000 | 5.75 → 5.31 ms | 5.1% |

In six comparisons isolating each change, checkout saved 2.7% and
3.7%. Guide creation saved 1.4% at 64 and was mixed at 1,000.
Six pairs of Immediate waves saved 2.7% and 2.2% with 0 B allocated
after warmup. On the longer Scheduled line (X = 240 to 0, cost 241),
five pairs saved 6.5% and 8.1%.

With tiering on and unrestricted affinity, the first 64-reader run
was still speeding up after 240 warmup waves. Increase warmup to
2,400 and 150 waves respectively, then measure 13 rounds. In eight
pairs, median savings were 0.9% and 0.8% with mixed individual results.
Across eight fresh launches per build and size, the first wave took
93.4 → 91.8 ms and 119.7 → 117.3 ms. A 12,336 B variation appeared
during setup or the first wave. Four pairs with tiering off matched
exactly at 27,920 and 364,880 B for the first wave.

Flow cycles rose about 1% in two comparisons. A third was mixed.
Keep Flow's existing identity check. On the final build, the Flow
cache and lease JIT listings matched the baseline. All 730 Trailblazer
listings from the first 64-reader A* wave matched the timing trial
(`DOTNET_JitDisasm=*`, `DOTNET_JitDisasmDiffable=1`, tiering off).
Concurrent sibling workloads prevented a quiet timing repeat on the
A*-only build. Treat the percentages as trial measurements.

Replay the [gate](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-changed-after-the-first-start)
through the guide service with 64 orders, eight endpoint candidates
and 64 operations per frame. Cross Immediate and Scheduled, A* and
Flow, cold and primed. Repeat start 56, alternate 31 and 56, or use
reversed starts with the goal changed to (15, 5) for order index 32
or every odd index. Prime only start 56 against (16, 5).
All 2,048 results, 633 frame work records and 32 allocation totals
matched. Tests cover compatible publication, stale checkout before
transfer and loss of a component, voxel or endpoint proof after checkout.

### TRB-Benchmark-070 - Identical warm spatial Flow orders

Against `9bc2d3cd`, [M5E](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-each-phase-saved)
used 1.52% more cycles at 64 readers and 1.56% more at 1,000.
Passing the descriptor by readonly reference gave no consistent gain.
Skipping the opening check on fresh followers changed Immediate
admission in 204 of 2,040 cases and shifted 33 turnover timings.
[M6](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#where-the-frame-goes)
found mixed results across launches. Phase clocks pointed to the world step.

#### Separate capacity checks from graph validation

Compare `dbb8f454` with #070 and its pinned siblings on Windows x64,
.NET 10 Release. Run `dotnet Trailblazer.Benchmarks.dll line` in the
disposable M6 host on logical CPU 2, tiering and concurrent GC off.
Schedule identical X = 10 to 0 orders on Solid X = 0…16, unit toll
at 2, radius zero, height one, 256 nodes, eight endpoint candidates
and 64 operations. Give tickets and leases four spare slots and
256 MiB of active Flow storage. Take and dispose as soon as ready.

In four alternating pairs per experiment, substituting the measured
69,056 B field and 49,264 B proof estimates saved no consistent time.
Bypassing the live guard on this uncontended line also gave no reliable
gain. Deferring payload sizing until a proof needed storage did not help.
These trials could not attribute the historical difference to the guard.

Shared checkout checked the same field against the expected graph,
the current graph under the lock and the current graph after release.
Reuse the first check only for that exact immutable graph and payload
within the call, as direct checkout already does. Always check the raw
world and the readers' own proofs. A new root requires fresh validation.
Separate counters on a warm 1,000-reader wave showed 5,001 → 3,001
field dependency walks. All 6,003 payload checks still tested the raw
world and all 1,000 live capacity checks ran.

#### Whole waves and controls

Alternate launch order over eight pairs. After 20 or two warmup waves,
take the median of nine rounds of 80 or five waves respectively per
process. Report median wave times and median paired cycle savings.
The interval includes submission, fixed steps, collection and disposal.

| Readers | Transfer frames | Allocated B per wave | Time per wave | Cycles saved |
| ---: | ---: | ---: | ---: | ---: |
| 64 | 2–17 | 23,040 | 331 → 320 µs | 3.6% |
| 1,000 | 1–250 | 360,000 | 5.09 → 4.90 ms | 3.8% |

Every pair improved at both sizes. Four separate pairs with phase
clocks put the 1,000-reader world step at 4.64 → 4.54 ms per wave.
Extending the line to X = 245 and starting at 240 saved 3.6% and 1.9%
of cycles. With tiering on and unrestricted affinity, warm up for 240
or 15 waves and take 13 rounds. Four pairs saved 5.7% at 64. At
1,000 the paired changes straddled zero.
Across eight fresh launches per build and size, the first wave took
57.1 → 55.9 ms and 82.3 → 82.1 ms. Setup bytes varied by 12,336 B
on both builds with tiering enabled. Measured wave allocations matched.

Compare the complete [competition replay](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#who-gets-the-last-lease)
outputs, including admission, transfers, disposal, work and storage.
All 15,303 data rows matched, including 2,040 frozen waves, 1,680
interleavings, 4,320 spare-capacity cases and 1,485 turnover cases.
The old 13-reader phase probe assumed a 64-operation default and
flagged frame five on the baseline. Set the limit explicitly and check
against that setting. Both builds finished on frame seven at 64 and
frame six at 96, the current default.

### TRB-Benchmark-075 - Reassigning large components after a split

Closing the only door gives one fragment a new representative.
Removing the representative of a connected floor changes every
surviving key. Each replacement used to copy its entire path through
the voxel tree, including ancestors just copied for nearby cells.

Reuse the traversal queue in member order. Charge each member even
when its key survives. On the second replacement in a map, start
copying only the nodes still shared with the source tree. Finish
the batch before inserting a new key, switching maps, ending the
component or yielding. A single replacement uses the ordinary write.
No mutable editor survives the slice. Fewer copied nodes can let a
candidate fit under a previously binding snapshot limit. Keep all
peers on the same build.

#### Allocation and frame cost

Compare `bba19456` with #075 using its pinned siblings on Windows
x64, .NET 10 Release. Repeat the [#074 publication replay](#replay-the-publication)
with the same command, timing boundaries and CPU settings. The table
shows medians of 12 warm edits per build with the old field released.
At 88 × 88 skip the initial field and run seven rounds of `close,split,root`
in reversed launch order. Frame counts matched throughout.

| Floor and edit | Frames | Total allocated B | Peak frame ms | Total cycles saved |
| --- | ---: | ---: | ---: | ---: |
| 12 × 12 split | 1 | 81,168 → 38,616 | 0.265 → 0.261 | 1.2% |
| 44 × 44 close one of two doors | 4 | 159,888 → 159,816 | 3.70 → 3.70 | 0.1% |
| 44 × 44 split | 4 | 1,164,368 → 242,144 | 4.26 → 3.75 | 9.9% |
| 44 × 44 remove representative | 4 | 2,271,320 → 326,752 | 4.59 → 3.79 | 16.6% |
| 88 × 88 split | 23 | 5,431,848 → 912,096 | 6.78 → 6.66 | 6.1% |
| 88 × 88 remove representative | 24 | 10,476,880 → 1,252,336 | 7.91 → 6.82 | 19.8% |

Separate counters around `AdvanceSealComponent` on the 44 × 44 floor
showed 1,004,544 → 82,392 B for the split and 2,111,632 → 167,136 B
for representative removal. The ordinary closure stayed at 288 B.
Rewinding the queue removed another 72 B from the work object.
Holding the old lease across the split gave the same bytes and
saved 4.6% of cycles.

With tiering on and unrestricted affinity, ten warm splits saved
6.6% of cycles. First-use peak time went from 25.90 to 26.73 ms in
two launches per build, then 24.88 to 24.67 ms across 12 fresh
launches each. Ordinary closure at 88 × 88 moved from −0.6% to
+1.5% cycles between runs. Neither control showed a consistent change.

#### Work limits and reader safety

- Hold the 44 × 44 field. Use the #074 sliced limits with five or
  64 dependency entries per frame and area limits of 1, 2, 1, 2.
  Wait for spatial coverage before the initial query. At five credits
  the split took 827 frames and 1,164,752 → 735,768 B. At 64 it took
  127 frames and 1,164,624 → 369,384 B. Shorter batches copy more paths.
- All 718 #074 frame records matched. Repeat the 16 edits at size 12
  with `MaintenanceWorkBudget(1, 4, 1, 3, 8, 2, 8, 8)` and the same
  reduced area limits. All 19,022 records matched across dense and
  sparse rectangles and both hex orientations, including work debits,
  member order, held snapshots and publication. The 80 Scheduled
  Flow controls also matched in results, delivery, work and storage.

### TRB-Benchmark-074 - Publishing one cell on a large Solid floor

A closed gate can leave a floor connected. Rebuilding the component
used to remove every address from the persistent index and insert
every survivor again. Each write copied a path through the index.
Keep the old address-to-key mapping while the cell supports that
medium. Replace it only if the rebuilt component has a different
representative. The component record, version and dependencies still
refresh. Old readers retain their own graph.

The rebuild stores one address per affected location. Queue entries
and hash buckets refer to that array by index. A mask tracks remaining
visits for Solid, Gas and Liquid separately. Native incoming edges
reuse their endpoints and rank in the structural view. Missing
directions still consume maintenance credits.

#### Replay the publication

The original #072 capture on `e9ad1c26` and `faedfbec` measured
4,961,512 → 4,954,440 B and 9.60 → 6.67 ms for the peak closure
frame. Reopening peaked at 7.52 ms with #072. Use the paired
measurements below for #074 since absolute times vary between runs.

Compare `faedfbec` with #074 using the sibling revisions in `a448720b`
on Windows x64, .NET 10 Release. Use the [Scheduled Flow gate](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#what-a-shared-flow-rebuild-costs)
in a disposable benchmark host. Set up a fresh world per case.
On a 44 × 44 rectangular Solid floor, leave gaps at Z = 21 and 43
in the wall at X = 22. Request a field from (1, 2) to (42, 21)
and dispose the lease. For reopen, suppress the first gate before
building that field. For split, omit the second gate from the bake.

Measure each frame from admission of a prepared one-cell overlay
through `Simulate` and `LateSimulate` until the receipt applies.
Exclude setup, console output and subsequent orders. Record
`Stopwatch` ticks, thread cycles and current-thread allocation in
the same interval. Alternate released and held leases, reversing
case order each round. Use logical CPU 6 with tiering and concurrent
GC disabled. Run baseline, candidate, candidate, baseline and discard
round zero of seven in each process. Report medians of 12 trips for
each case. Peak time is the median of each trip's slowest frame.
The disposable host used the following invocation, with arguments
for rounds, reader lifetimes, reader count, sizes and edits.

```text
dotnet Trailblazer.Benchmarks.dll 7 released,held 1 12,44 close,side,reopen,cost,split,root
```

| Edit with old lease released | Allocated B | Peak frame ms | Total cycles saved |
| --- | ---: | ---: | ---: |
| Close first gate | 4,954,440 → 159,888 | 7.76 → 3.73 | 52.9% |
| Reopen it | 4,974,976 → 160,120 | 8.51 → 3.79 | 52.8% |
| Suppress (3, 41) | 5,080,896 → 160,064 | 8.11 → 3.76 | 52.1% |
| Split the floor | 5,070,704 → 1,164,368 | 7.53 → 4.37 | 44.4% |
| Remove (0, 0), the representative | 5,177,344 → 2,271,320 | 7.55 → 5.08 | 37.9% |

These edits took four frames on both builds. Holding the old lease
through closure saved 51.3% of cycles with the same allocation as
release. The lease became stale. On a 12 × 12 floor with openings
at (6, 5) and (6, 11) the single-frame closure fell from 289,168 to
32,392 B and 489 to 260 µs. With tiering on and unrestricted affinity,
the 44 × 44 closure saved 50% of cycles over ten warm samples.
The first closure in two fresh processes per build also improved,
but those runs include startup and are too few for a timing claim.

#### What changed in the index

In separate instrumented builds, bracket the overlay fold,
`ApplySemanticOperation`, component build and store publication
with current-thread allocation counters. Subtract preparation and
sealing from the component advance. Do not time the hot loop with
those counters installed.

| 44 × 44 closure | Before, B | After, B |
| --- | ---: | ---: |
| Fold overlay | 1,160 | 1,160 |
| Apply semantic page | 3,408 | 3,408 |
| Prepare affected members | 1,961,112 | 1,184 |
| Walk and build member pages | 60,832 | 60,832 |
| Seal records and membership | 2,558,672 | 288 |
| Store publication | 0 | 0 |
| Remaining steps including scratch construction | 369,256 | 93,016 |

The retained graph budget counts scratch separately from GC allocation.
At the global overlay limit the active peak fell from 50,855,768 to
48,758,464 B with the same page ceiling. The small seam case admits
21,988 B and rejects one byte below. A previously refused publication
can now fit under a tight cap. Run the same build on every peer.

#### Controls and limits

- Set the entry cost at (3, 41) to one without changing media. The
  component builder did no work. Both builds used one frame and
  15,464 B. The mixed run rose from 25.55 to 27.85 µs with the old
  lease released. Alternating held and released cost-only cases gave
  +4.6% cycles, then −1.5% with launch order reversed (136 edits per
  build per run). Released-only trials gave 21.7 → 21.3 µs across
  136 fresh worlds. Alternating costs one and two on one map gave
  52,920 → 51,840 cycles over four launches of 1,000 changes after
  200 warmups each. No consistent timing change.
- Double the side length to 88, keeping the first opening at Z = 21
  and the second at the far edge. Skip the initial field. In six
  warm trials per build, closing the first gate took 24 frames on
  both, 22,429,408 → 578,328 B and 53% fewer cycles. A true split
  still allocated 5,431,848 B. Removing the representative used
  10,476,880 B. At 44 × 44, sealing alone accounted for 1,004,544
  and 2,111,632 B respectively. See [#075](../benchmark-signal-hardening-backlog.md#trb-benchmark-075---reassigning-large-components-after-a-split).
- Hold the original and preceding graph snapshots across 16 edits
  including repeated suppressions, reversions, costs, splits, merges,
  representative changes and a dynamic cell. Compare dense and sparse
  rectangles and both sparse hex orientations at 12 and 44. Repeat
  size 12 with 128 component nodes, 512 edge credits, two overlay
  slots, 256 baseline addresses and one envelope per frame. All 718
  frame records matched, including work charges, receipts, member
  order, revisions, page dependencies, closure state and old leases.
- Repeat the 80 Scheduled Flow cases from #072 with one and 32 orders,
  including cancellation and exact and one-below budgets. The same
  fields, statuses, delivery frames, search work and guide storage
  survived the publication change.

### TRB-Benchmark-066 - Moving Flow field sort arrays

**Where did the bytes go?** [C5](2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#what-the-memory-saved)
kept only two distinct field tables for the last 128 destinations, yet
each search built and sorted private arrays before sharing. A 237-node
array and its lookup cost 18,064 B. On 157 matches those arrays went
straight to garbage collection.

[Flow](../../../src/Trailblazer/Pathing/Search/Flow/Integration/NavigationFlowFieldWork.cs)
checks the most recent entry if the field has at most 256 nodes.
When the lengths agree it compares each emitted node. For an exact
match, both [sorts](../../../src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowPayloadSortWork.cs)
move indices in the worker's existing settled slots. Each slot is free
after its row is read. No extra buffer or map reference survives the job.
The first difference triggers a private build with at most 255 verified
rows to copy. Equal-cost rows can still share after sorting if they
settled in a different order. Each order owns its frontier, actions
and publication checks. Planar searches finish before these sorts.

**Repeat the measurement.** Build `675643d7` and the candidate with
their CI siblings, `UseLocalLsfStack=true`, Windows x64 .NET 10 Release.
Repeat [the moving gate](2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#repeat-the-same-orders)
with one worker, 128 entries and eight active leases. Request Flow
from (1, 2) to (16, 5 + i/64) for i = 1…160. Pump both phases only until
each Scheduled ticket completes. Measure current-thread allocation and
cycles from submission through one origin sample and disposal. Use a
fresh world per pass, warm once, alternate four passes per build and
reverse load order in a second process. Pin to logical CPU 2 with
tiering and concurrent GC off. Keep output and field inspection outside
timing.

| Mode | Matched order B | Median million cycles per 160 orders | Scheduled frames |
| --- | ---: | ---: | ---: |
| Immediate | 18,792 → 728 | 1,178.67 → 1,146.73 | — |
| Scheduled | 19,152 → 1,088 | 1,193.78 → 1,176.73 | 3,838 |

Only orders 1, 33 and 97 needed new tables. Both modes saved
2,836,048 B on the arrays. Immediate totaled 3,013,976 → 177,928 B.
Scheduled fell from 3,071,576–3,072,608 to 235,528 B. The first order
varied by 1,032 B. Every pass made 160 builds, expanded 37,920 nodes
and evaluated 807,680 edges.
The 32-cell [allocation test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.Storage.cs)
fell from 3,136 to 656 B. The same suite checks a last-row cost change,
immutable arrays across one-credit yields, cancellation and eviction.

**What happens on a miss?** On [the 4,096-cell line](2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#a-thousand-orders),
send 512 serial orders starting at X = 2 + 7i, for i = 0…511, Z = 1.
Move the destination two, 15 or 127 cells to the right. This settles
five, 31 or 255 nodes away from the boundary. The first version took
about 1% more cycles at 255 nodes. Checking each comparison locally
and posting the exact count once per sort slice brought Immediate from
2,783 to 2,746 million cycles and Scheduled from 2,827 to 2,822 million
against the original baseline.

The five-node control initially ran 1.2% slower Immediate and 2.5%
slower Scheduled in 16 passes. Rotate two copies of each binary through
four load orders with eight execution rounds each. The pooled changes
were +0.7% and −0.5%, with overlapping identical builds. Treat tiny
misses as inconclusive. Repeat with a host's actual short-order mix if
the result would affect its frame budget. The 31-node, varied-size and
ordinary gate controls showed no consistent increase.

**Check replay separately.** In both modes warm up A* and Flow on
the ten-step line at zero rays. Switch to Flow at 64 rays. Repeat the
moving gate, then send 64 orders per case from (1 + i % 8, 2 + i / 8)
using zero-based integer division. Use (16, 5) for ordinary orders,
(1 + (i + 4) % 8, 2 + (i / 8 + 3) % 8) for nearby destinations and
(16 − i % 6, 2 + (i / 6) % 9) for varied destinations. On branched
lines ending at X = 255, 256 and 257, request the far end from
(0, 1) then (1, 0).

After normalizing line endings, the baseline and both profiles matched
on Windows and Linux (WSL) across 143,870 field rows, sampled targets
and 5,783 frame budget records. Both Windows `netstandard2.1` builds
also matched when loaded on .NET 10. For the ten Flow smoke cases, run
`dotnet run --project tests/Trailblazer.Benchmarks -c Release -- navigation-flow-field --job Dry --inProcess`
and repeat with `ReleaseLean`.

### TRB-Benchmark-065 - Repeated Solid traversal checks across A* requests

**Which work repeated?** In [C4's serial wall](2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#replay-the-gate-and-wall),
719,308 of 726,924 non-goal expansions repeated a source from the
previous search. Just 21,696 of those repeats lay on its chosen path.
The gate repeated 1,288 of 1,484. Three wall waves under
`dotnet-trace collect --profile dotnet-sampled-thread-time` put 65%
of sampled time inside A* search in outgoing edge evaluation, including
35% in native evaluation. These times overlap.

**Use what the map already stores.** GridForge validates rectangular
spacing, and [map admission](../../../src/Trailblazer/Pathing/Map/NavigationMapBuilder.cs)
checks the extreme prisms. A native crossing connects two centers on
the same floor through the middle of a vertical face. Both half-steps
are exact. [Expansion](../../../src/Trailblazer/Pathing/Graph/Traversal/TraversalEvaluator.cs)
can read the clearance and axial distance from the existing portal
template, even on the first request. A* and reverse Flow still debit
each candidate and record its page before checking both cells, the
profile, policy and destination charges. No additional storage, locks
or invalidation rules.

Keep the address-specific calculation on hexes. Replay and overlapping
registrations need the actual portal points. For individual level
axis-aligned legs, checked subtraction gives the exact ceiling, including
when planar searches price a bend. All other legs keep the existing
wide distance calculation. Every request still performs its own cost
and heuristic additions, so [C4's failure cases](2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#what-defeated-the-shortcuts)
remain observable.

**Alternatives.** In exploratory Release runs the wall took 15.42
billion A* thread cycles. Skipping route construction alone took 14.53,
collapsing collinear portal costs alone took 13.48 and using the
template while still building both prisms took 11.00. A disposable
direct-mapped table of 65,536 source-slot/direction tags and costs
took 8.20. That optimistic control used 768 KiB of array contents and
assumed one immutable map, policy, profile and serial caller. It lost
to template reuse on wall Flow (451 vs 384 million cycles). Retire
the table. A production version would also need exact compatibility,
lifetime and concurrency handling.

**Reproduce.** Compare `e7d34911` with this change using the same CI
pins and `UseLocalLsfStack=true`. Windows x64 .NET 10 Release, one
logical CPU, tiering and concurrent GC off. Use the C4 wave settings,
128 entries and 64 rays. Warm both algorithms and modes on the
eleven-cell row. In a fresh world time request through first step or
sample and disposal, including Scheduled pumping. Exclude world setup.
Reverse the start order, then vary the gate destination per request
using `j = 37 × i mod 64` and XZ (12 + j % 8, 2 + floor(j / 8)).

**Million thread cycles per wave.** Baseline, candidate, candidate,
baseline in separate processes. Report medians of three waves per
launch for the gate and one per launch for the wall. Direct request
allocations matched. A forward Immediate A* wave allocated 84,160 B
at the gate and 994,152 B at the wall in both builds.

| Orders | A* before → after | Flow before → after |
| --- | ---: | ---: |
| 64 gate, Immediate | 122.5 → 97.6 | 28.3 → 17.5 |
| 64 gate, Scheduled | 123.2 → 98.5 | 29.1 → 18.5 |
| Reversed gate, Immediate | 122.4 → 96.8 | 89.2 → 53.7 |
| Reversed gate, Scheduled | 122.9 → 98.1 | 92.6 → 56.5 |
| Varied targets, Immediate | 143.2 → 109.2 | 614.8 → 376.7 |
| Varied targets, Scheduled | 145.8 → 109.3 | 631.6 → 383.5 |
| 100 wall, Immediate | 15,521 → 8,551 | 690 → 430 |
| Reversed wall, Immediate | 14,909 → 8,183 | 17,754 → 11,098 |

Reversing the wall raised Flow builds from one to 31 in **both**
versions. Choose a [high-cost start](../../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow)
first when the host knows one. This matters more here than faster
edge evaluation. Varied targets built 64 independent fields.

On unit hexes keep the gate at X = 10, truncate the map at X = 16,
use [the hex control bounds](../issue-tracker.md#trb-issue-193---unit-hex-portals-confine-walkers-to-one-axis),
point walkers and zero rays. A short run showed 1.7% more cycles for
pointy A*. Across eight balanced launches of eight waves per orientation
and algorithm, all four Immediate medians improved by 5–6%. These
searches still resolve actual faces.

**Complete trips.** Repeat the [64-walker gate](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#reproduce-current-trips)
at default weights with 128 entries. Use both modes at 0, 1 and 64
rays for A* and 64 for Flow. Include the reversed Scheduled Flow
orders on both gates with and without [priming](#trb-benchmark-061---scheduled-flow-recovery-waits-behind-the-first-crowd).
Warm one pass, measure two per process in the same balanced order.
Across 48 trips per build, submission through last arrival took 2.6%
fewer total thread cycles. All movement hashes, arrival frames, work
counters and waits matched. Frame allocations varied across individual
trips within each build but totaled 3,512,792 B per 24-trip block
in all four processes.

The first four samples per build showed higher median frame p99
for Scheduled A* and Immediate Flow at 64 rays. Repeat just the
ordinary gate in eight balanced launches, warming once and measuring
four trips per case per launch. With 16 trips per build and case,
those increases did not repeat. Individual trips still had outliers
in both builds. Use these medians for comparison only.

| 64 rays | Median trip cycles | Median frame p99 per trip |
| --- | ---: | ---: |
| Immediate A* | −3.0% | 4.94 → 4.64 ms |
| Scheduled A* | −4.2% | 3.22 → 2.94 ms |
| Immediate Flow | −2.4% | 7.44 → 6.89 ms |
| Scheduled Flow | −1.5% | 3.18 → 3.03 ms |

**Behavior controls.** Compare 1,724 orders with the same baseline
on Windows and Linux in Release and ReleaseLean. Use the C4 sparse
row, weighted ring, open floor, overflow, stair, lease and edit cases
(500 requests), the forward and reversed gate with both algorithms,
both modes and 0 / 64 rays (1,024), then Immediate wall A* and Flow
(200). Status, raw cost, guide steps or Flow targets in XZ, build and
hit counts, expansion and edge counters, Scheduled pumps and logical
cache charges matched. A separate [seven-cell hex control](../issue-tracker.md#trb-issue-193---unit-hex-portals-confine-walkers-to-one-axis)
reproduced an existing limitation in both builds.

### TRB-Benchmark-064 - Repeated volume traces within one Flow build

**Why it repeated.** [Reverse Flow expansion](../../../src/Trailblazer/Pathing/Graph/Traversal/NavigationIncomingTraversalEdgeEnumerator.cs)
checks a predecessor by walking its outgoing edges in order. Several
destinations can visit the same source and repeat the same prefix.
In each [generated sector trip](#trb-benchmark-063---generated-sector-replay-spends-minutes-crossing-two-seams),
20,286 search traces covered 7,493 distinct directed candidates.
Of the 12,793 repeats, 12,711 were blocked and 82 were passable.
The other 36 traces were endpoint checks.

**Decision.** Keep the first completed pass or rejection in a
[bounded table](../../../src/Trailblazer/Pathing/Graph/Traversal/NavigationVolumeEdgeCache.cs)
for this build. The source map, slot, medium and outgoing ordinal
identify the candidate on the pinned graph. The same build retains
the dependency pages, including missing cells. The world stamp still
guards each slice. A hit charges the original work. If either budget
is short, tracing again preserves the first failure and partial charges.
Eviction just means tracing again. No proof follows a lease or survives
workspace reset.

A disposable variant checked only the requested target while retaining
edge counts and ordinals. That cut traces to 1,434 per trip, but also
cut lookups from 21,597 to 1,583 and covered addresses from 2,781,675
to 198,996. It skipped evidence for earlier candidates and could change
failures, invalidation and the publication frame. Revisit direct selection
only with a way to preserve those contracts or an explicit change to them.

**Reproduce.** Compare `e8af187e` with this change on Windows x64,
.NET 10 Release, pinned sibling sources, `UseLocalLsfStack=true`,
tiered compilation and concurrent GC off. Use the #063 sector test
and stage counters in baseline, candidate, candidate, baseline order.
Separately log each search union by directed source, ordinal, target
and result. Compare with the meter before counting transitions.
Each build still reported 55 expanded nodes, 21,684 edges, 20,322
unions and the original lookup and address counts.

| Stage | Baseline seconds | Revised seconds | Physical traces (before / after) |
| --- | ---: | ---: | ---: |
| Eight Flow acquisitions | 21.94 / 21.67 | 8.50 / 8.51 | 162,576 / 60,232 |
| Reload and reacquisition | 3.35 / 3.39 | 1.73 / 1.72 | 23,912 / 11,119 |
| Entire replay including A*, sampling and Navigator | 31.91 / 31.70 | 16.84 / 16.93 | 220,111 / 104,974 |

Flow acquisition used 30.0 billion thread cycles, down from 76.0-76.5
billion. Each trip still sampled the route with 1,333 traces.

**Complete frames.** In a separate run without trace counters, replace
the eight immediate Flow requests with `Guides.Schedule`, use
`NavigationSchedulingSettings.Default` and time each `Simulate` through
`LateSimulate` until the request completes. Take the field and run
the same route assertions. All eight published on frame 120 in both
builds. Across 960 frames, total time fell from 21.59 to 8.56 seconds,
p95 from 55.82 to 25.23 ms and p99 from 72.82 to 51.46 ms. Allocation
counts matched frame by frame (1,253,376 B total). An individual
256-edge slice can still contain many first visits to expensive cells.

**Storage and controls.** Only the [hash index](../../../src/Trailblazer/Pathing/Search/Flow/Integration/NavigationFlowFieldWorkspace.cs)
needs spare buckets. Packing records by insertion order saved 1,441,408 B
of setup across eight default lanes, including the four-way tables
with 4,096 entries each. In an offline replay, one slot per bucket
missed 372-424 repeats at the same total size. Four slots caught all
repeats on this fixture. Other maps may evict more entries.

Repeat the [64-walker gate](#reproduce-the-crowd) with Flow, original
starts and order, default weights and 64 rays. All walkers arrived by
frame 177 Immediate and 218 Scheduled with identical replay signatures
and matching frame allocations. Four launches per build in ABBA then
BAAB order, one logical processor and three warm trips per launch
gave overlapping cycle ranges in both modes.

**Smaller fields.** Run [NavigationVolumeRoutingBenchmarks](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationVolumeRoutingBenchmarks.cs)
with the same launch order and processor settings. Call `Setup`,
warm one batch, take the median of three batches, then call `Cleanup`.
Use two queries per rectangular batch, 100 for DuckFlow and 5,000 for
the warm hit. These are medians across launches per operation. Every
preflight passed and the reported work, dependency counts, payload
sizes and signals matched.

| Case | Baseline µs | Revised µs | Thread cycles | Bytes in either build |
| --- | ---: | ---: | ---: | ---: |
| RectOpen3DFlow | 325,402 | 94,995 | -70.8% | 5,744 |
| RectObstructed3DFlow | 180,726 | 45,217 | -74.7% | 4,832 |
| DuckFlow | 89.60 | 90.09 | +0.55% | 1,256 |
| WarmFlowCacheHit | 411.25 | 414.31 | <0.01% change | 0 |

The two-cell DuckFlow control has no repeated unions to save. Twelve
fresh launches per build with five batches of 500 still showed +0.52%
cycles. To isolate process variation, load both builds in separate
assembly contexts, reverse load order across eight launches and alternate
execution for eight batches of 300 after four warmups. Median paired
differences were +0.27% with tiering off and -0.09% with it on. Two
copies of the baseline ranged from -0.56% to +0.91% with tiering off.
The small difference remains inconclusive. Recheck on a larger
transition-heavy field if it shows up in complete host frames.

### TRB-Benchmark-063 - Generated sector replay spends minutes crossing two seams

**Cause.** The [generated sector example](../../../tests/Trailblazer.Tests/Pathing/Graph/GeneratedGridNavigationTests.cs)
runs A* and Flow in both directions for Gas and Liquid, then repeats
with reversed registration. It also unloads and restores the middle
grid and drives a Navigator. The query allows no simplification rays.
A stationary body 1.5 units across can occupy 27 unit cells. GridForge
checked 26 neighbors per member even when the candidate pass had
already proved every cell in one rectangular grid.

On `6e869323` plus #062, Coverlet reported 116 s in Release and 130 s
in ReleaseLean. An isolated Release run took 133 s. The sampled Lean
run took 196 s. All 11 usable periodic stack samples in one interval
reached [volume tracing](../../../src/Trailblazer/Pathing/Graph/Traversal/NavigationVolumeAnchorEvaluator.cs),
eight from Flow acquisition and three from [selected edges](#trb-benchmark-055---isolate-and-reduce-selected-edge-replay-costs).

**Reproduce.** Use Windows x64, .NET 10 Release, `UseLocalLsfStack=true`
and the sibling pins at `2550d498`. Compare GridForge `291bedbe` with
the #063 changes. Run `dotnet test tests/Trailblazer.Tests -c Release --no-build --filter FullyQualifiedName~GeneratedSectorsCrossBothSeamsAndReacquireAfterReload -v normal`
after building each variant. In a disposable copy, record elapsed time
and thread cycles around each stage. Count calls to
`NavigationVolumeAnchorEvaluator.Trace` and distinct ordered foot pairs
within each stage. Count the whole reload including the replacement
queries separately from the eight ordinary trips.

The first baseline ran under load (205 s, 437 billion thread cycles).
For a closer comparison, run the candidate, baseline, then candidate
again. These are stage totals in seconds. The measured runs include
the same temporary counters. The row for publication includes setup.

| Stage | Original | Candidate runs | Body traces |
| --- | ---: | ---: | ---: |
| Generation, registration and publication | 0.58 | 0.45 / 0.41 | 0 |
| A* trips | 9.95 | 3.06 / 2.80 | 16,004 |
| Flow acquisition | 81.09 | 19.86 / 18.45 | 162,576 |
| Flow sampling | 5.99 | 1.67 / 1.54 | 10,664 |
| Reload and reacquisition | 12.22 | 3.03 / 2.82 | 23,912 |
| Navigator | 3.27 | 0.94 / 0.87 | 6,955 |
| Entire replay | 113.11 | 29.02 / 26.90 | 220,111 |

Thread cycles fell from 387 billion to 98.6 and 95.6 billion.
The baseline spent 109 s inside the body trace, including preparation
and the GridForge call. The candidates spent 25.8 and 24.0 s.
Without the counters, the full Coverlet runs reported 40 s in Release
and 37 s in ReleaseLean for the sector replay. Both profiles passed
the raw coverage gates in both repositories.

The 220,111 traces tested 30,047,466 addresses and returned 5,569,633
cells in every run. Each ordinary Flow acquisition made 20,322 traces
for 7,529 distinct foot pairs. Sampling made 1,333 for 1,331 pairs.
See [#064](../benchmark-signal-hardening-backlog.md#trb-benchmark-064---repeated-volume-traces-within-one-flow-build)
for the separate question of avoiding repeated evaluation.

**Decision.** Keep both GridForge changes. Reuse the full candidate set
only for a sweep contained in one rectangular grid. Retain sparse holes
and use the neighbor walk across registrations. A strict endpoint overlap
proves contact. Two misses on a moving body still need the continuous
test. A regression covers a missing cell touched only mid-sweep in both
directions. A comparison of 14,000 sweeps with `Random(63)` varied
feet, heights and radii around cell boundaries. Status, candidate work,
cell count and ordered address hashes matched.

**Isolate the geometry.** Run GridForge's `GridNavigationBodyTraceBenchmarks`
and repeat the sector shape on unit grids (0,0,0) to (8,8,8) and
(9,0,0) to (15,8,8). Place the foot 0.75 below center. Step east from
(4,4,4) or (8,4,4) and compare a diagonal from (4,4,4) to (5,5,5).
In a screening run the interior step took 1.55 million thread cycles
originally, 1.20 million with endpoint checks alone, 453 thousand with
candidate reuse alone and 198 thousand together.

For the final comparison use one logical processor, tiering and concurrent
GC off, four launches per build in ABBA then BAAB order and the median
of three warm batches by thread cycles per launch. Each trace workload
allocated 0 B after warmup.
The four- and eight-cell point closures used 35% and 53% fewer cycles.
A one-cell step used 87% fewer cycles inside a grid and 18% fewer across
a seam. A three-axis diagonal used 88% fewer.

### TRB-Benchmark-062 - Finalization overflow checks walk huge heaps

**Cause.** Spatial A* reserves enough lookup probes to finish sorting
and reading dependencies before it starts simplifying a path or accepts
new ray dependencies. The [estimator](../../../src/Trailblazer/Pathing/Search/Dependencies/NavigationDependencySortWork.cs)
walked every possible sift until the sum overflowed. On `d00883ae` plus
#189, stack samples caught that walk in three extreme cases. Each took
65–72 seconds under Coverlet and about a second without it.

**Decision.** Count how many sifts reach each depth during heap construction
and extraction. Sum both collections and their lookup costs in a `long`.
The meter accepts up to `int.MaxValue` probes. The next probe rejects the
reservation. Sorting still charges each comparison as it happens.

**Reproduce.** Compare `6e869323` with this change on Windows x64,
.NET 10 Release, pinned sibling sources. Run the [core coverage command](../../../CONTRIBUTING.md#coverage-validation)
with `-p:UseLocalLsfStack=true` in place of `false`. Add
`--filter FullyQualifiedName~NavigationSearchFinalizationRuleTests -v normal`
and repeat without the collector. With `int.MaxValue` components, pages
or both, the original tests took 74 to 102 seconds each under coverage
while other tests ran on the machine. All three now report under 1 ms
with or without coverage.

Time [TryGetFinalizationLookupReservation](../../../src/Trailblazer/Pathing/Search/NavigationSearchFinalizationRules.cs)
in isolation on one logical processor with tiering and concurrent GC off.
Use four launches per build in ABBA then BAAB order. In each launch,
take the elapsed time of the middle of five warmed batches ranked by
thread cycles. Report the median time per call across launches. For the
original overflow cases use one call each per launch due to their cost.

| Components / pages | Calls per batch | Original per call | By level per call | Reserved probes |
| --- | ---: | ---: | ---: | ---: |
| 1 / 2 | 4,000,000 | 8.60 ns | 6.54 ns | 4 |
| 1 / 3 | 4,000,000 | 10.32 ns | 6.59 ns | 7 |
| 8 / 32 | 200,000 | 142 ns | 15 ns | 318 |
| 64 / 256 | 10,000 | 1,727 ns | 23 ns | 4,522 |
| 0 / `int.MaxValue` | 1,000,000 | 1.27 s | 44 ns | Rejected |
| Both `int.MaxValue` | 500,000 | 1.27 s | 83 ns | Rejected |

Warm overflows fell from 464 B to 0 B. Ordinary checks stayed at 0 B.
The [boundary tests](../../../tests/Trailblazer.Tests/Pathing/Search/NavigationSearchFinalizationRuleTests.cs)
include an exact fit and one probe over. The new calculation matched
the old sift walk for sizes 0 through 4,096 in either or both collections.

**Gameplay scope.** Repeat the original [64-walker gate](#reproduce-the-crowd)
with default rechecks, Immediate and Scheduled A* and 0, 1 and 64 rays.
All 384 walkers arrived with matching movement and guidance hashes.
Of 1,414 estimates, 472 used two pages and 942 used three, all with one
component. The savings here are a few nanoseconds per call. The large
gains apply to validation and larger dependency sets.

### TRB-Benchmark-061 - Scheduled Flow recovery waits behind the first crowd

**Decision.** Keep FIFO, independent admission and the existing defaults.
For repeated spatial trips with a known expensive start, [request a field
from there first](../../site/guides/Pathing.md#starting-a-crowd-with-spatial-flow).
It can cover a whole crowd in one build, though the first walker may
wait longer and more walkers can then move together. Keep cold requests
in the [R2 comparison](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#before-r2).

The [#065 wall](#trb-benchmark-065---repeated-solid-traversal-checks-across-a-requests)
also shows this effect without scheduling. The same 100 Immediate
orders built one field in forward order and 31 in reverse. Check
coverage before attributing the difference to per-edge costs.

#### Where the frames went

Repeat [R1](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#reproduce-current-trips)
on `288cf706`, after #189. Use the [64-walker gate](#reproduce-the-crowd),
Scheduled Flow, 64 rays, default weights and countdown. Keep the 1,024
endpoint allowance and default 256 edges, 256 nodes and 64 operations.
Count later waits as `IsAwaitingGuidance` actor-frames after each
walker's first direct leg or guide. A new episode starts when that flag
rises again. Count first movement at the first nonzero accepted step.

| Cold layout | Builds / follower coverage misses | First / median / last first move | Later episodes / waiting frames | Last arrival |
| --- | ---: | ---: | ---: | ---: |
| Original | 2 / 1 | 25 / 27 / 53 | 68 / 250 | 218 |
| Opening at Z = 6 | 1 / 0 | 26 / 28 / 31 | 4 / 12 | 185 |
| Reversed starts | 8 / 120 | 19 / 42.5 / 171 | 41 / 2,906 | 344 |
| Both | 9 / 172 | 18 / 69 / 188 | 6 / 304 | 390 |

With both changes, walker 20 took a direct leg on frame 19. It lost
visibility on 35 and submitted ticket 65 on 36. The ticket stayed
outside the frozen cohort through 187, hit cache on 188 and moved
on 189. It had no old lease. Replay its exact query alone from raw
foot (23573359702, −2147483648, 33842949365) in fresh worlds. Prime
from (8,9) or (1,2) respectively. With the first field it needed a
second build and moved on frame 20. With the final field it hit cache
and moved on frame 3. A hit at checkout says nothing about coverage
when the actor first joined the queue.

Read [acquisition counters](../../../src/Trailblazer/Pathing/Search/NavigationAcquisitionDiagnostics.cs)
and scheduler credits after each frame, separately from timing. With
reversed starts, partial fields ended at costs 12 through 19. The
initial 56 graph requests needed 176 admissions including 120 misses.
The eight builds evaluated 35,793 edges. Through frame 171, 138 frames
spent every edge credit, 17 spent every operation and none spent every
endpoint credit. With both changes the fields reached 12 through 20.
Of the 188 frames, 151 exhausted edges and 20 exhausted operations.
Raising only operations to 256 let every walker start by frame 177.
Raising only nodes to 1,024 gave 172 and raising only edges to 1,024
gave 75. All three still required nine builds and 172 misses.

#### Change the first field

Keep every actor's order and query fixed except for the named change.
Use (1,9) for the original opening and (1,2) for the shifted one.
These known starts covered the other orders in 244 settled nodes.

- **Prime** with `RequestFlowField` before submission and dispose the
  lease. **Schedule** the same query instead via `context.Guides.Schedule`
  before submitting the crowd. Allow 65 retained tickets in this case.
  Poll every frame, take and dispose the field, and dispose the ticket.
- **Lead** with the chosen actor only in the first Navigator preparation
  pass. Keep submission, commit and all later passes in actor ID order.
  This control needs no extra ticket. A direct starter can bypass search.
- **Extra** sets `FlowFieldQueryOptions.ExtraIntegrationCost` on all
  orders. Adding 1 still took eight and nine builds. Each follower needs
  its own cost plus 1. Adding 16 exhausted the frontier at 253 nodes.
  [TRB-Issue-190](issue-evidence.md#trb-issue-190---flow-publication-between-integration-costs)
  fixed a separate publication defect when the cutoff fell between costs.

| Reversed starts, Z = 5 / Z = 6 | First → last first move | Later episodes | Later waiting frames | Last arrival |
| --- | --- | ---: | ---: | ---: |
| Cold | 19 → 171 / 18 → 188 | 41 / 6 | 2,906 / 304 | 344 / 390 |
| Prime | 4 → 9 / 4 → 9 | 54 / 3 | 162 / 9 | 170 / 165 |
| Schedule | 25 → 30 / 25 → 30 | 51 / 4 | 153 / 12 | 208 / 185 |
| Lead | 26 → 31 / 26 → 31 | 69 / 2 | 207 / 6 | 232 / 201 |
| Extra 16 | 27 → 32 / 27 → 32 | 69 / 3 | 207 / 9 | 233 / 190 |

All four alternatives used one build and had zero follower misses.
With the extra scheduled request, every later wait lasted three frames.
At Z = 5 the reversed crowd recovered faster even though it requested guidance
more often. With the original start order this choice moved last arrival
from 218 to 192 at Z = 5 and 185 to 178 at Z = 6.

#### What the crowd costs

Windows x64 .NET 10 Release, [pinned siblings](../../../.github/workflows/build-and-test.yml)
at `288cf706`, CPU 4, tiering and concurrent GC off. Use a fresh world
per trip. Reverse case order between launches and successive trials.
Take the median of six trips across two launches after one warmup per
case per launch. Include any prime, submission and complete fixed frames
through arrival. Exclude world and actor setup. Take nearest-rank p99
per trip on frames only. Compare Z = 5 / Z = 6 with reversed starts.

| Case | Million thread cycles | Trip ms | Frame p99 ms | Trip bytes |
| --- | ---: | ---: | ---: | ---: |
| Cold | 989 / 972 | 279 / 275 | 1.68 / 1.79 | 224,060 / 224,152 |
| Prime | 1,081 / 1,017 | 305 / 285 | 3.47 / 2.81 | 111,664 / 94,084 |
| Schedule | 1,073 / 1,019 | 305 / 287 | 3.30 / 2.90 | 112,176 / 94,644 |
| Schedule, 16 operations | 1,102 / 1,011 | 311 / 283 | 2.79 / 2.44 | 112,800 / 93,300 |
| Extra 16 | 1,125 / 1,042 | 321 / 296 | 3.15 / 3.21 | 118,928 / 94,376 |

The synchronous prime alone used about 3.8 ms and 26,504 B. In a
separate paired run, timing `context.Simulate()` inside each frame
put its cost at 126 / 132 million cycles cold and 42 / 33 with the
extra scheduled request. The rest of the trip grew from 858 / 847
to 1,031 / 987 million cycles. The actors moved together sooner.
This split includes different trajectories and cannot isolate one
steering operation. Lowering the operation allowance from 64 to 16
reduced p99 but delayed last arrival to 248 / 214. Without the extra
request, that limit delayed last arrival to 428 / 444.

Earlier runs under competing load reached 1,020 ms on a cold trip.
Use the quieter repeat above for comparison. [R5](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r5--verify-the-whole-journey-and-cost)
should repeat the split with matched motion. ReleaseLean matched
Release on all 24 replays across the four layouts with cold, prime,
schedule, lead and both extra costs, including pose and status checksums.

### TRB-Benchmark-060 - Occupancy storage on cached wall trips

**Decision.** Keep the destination registered before retiring the old
ticket. GridForge can hold those two addresses without creating a
dictionary for each walker. A world reuses one spare slot across
successive moves. A third concurrent address promotes the record to a
table until the last removal. Scan cells also use a single add after
a known miss. No changes to Trailblazer movement or guide caching.

#### Why fewer moves allocated more

On [S7's cached wall](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#reuse-and-recovery),
`eceafde2` → `f7201e7b` with GridForge `4173835e`, the second Scheduled
trip fell from 2,603 to 1,797 frames and 22,347 to 21,705 registrations.
Occupancy rose from 80,256 to 151,704 B and all frame work from 187,376
to 219,504 B. Scan-cell dictionaries grew 2 → 19 times (3,632 → 77,512 B).
The pre-S6 control grew four times (7,264 B). On trip three, growth
cost 0 → 39,592 B.

Count capacity changes at bucket insertion in `ScanCell.AddOccupant`.
On `254675a5` with GridForge `9f27b60`, the busiest of 56 scan cells
held 33 occupied addresses at its peak. Growth followed load thresholds
at seven and 27 addresses. The pool returned all nine 128-slot tables
on trip two, but only one went to a cell that needed that capacity.
Eleven tables grew from 8 to 32 slots and eight from 32 to 128. Total
capacity after each trip was 2,320, 3,352 and 3,880 slots. Raising a
global minimum would also charge sparse cells.

#### What to compare

Use Windows x64, .NET 10 Release, local siblings, one pinned thread,
tiering and concurrent GC off. In a disposable recovery host run
`recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100` with
64 rays and only `WarmCompatible`. Run three fresh worlds per launch
without clearing pools. Count current-thread bytes around
`base.CheckVoxelOccupancy` separately from total frame bytes. Compare
the same Trailblazer binary with and without the registry change on
`9f27b60` in both launch orders.

| Measured bytes | Second trip before | After | Third trip before | After |
| --- | ---: | ---: | ---: | ---: |
| Occupancy in frames | 151,704 | 88,576 | 116,192 | 53,064 |
| All frame work | 219,504 | 156,376 | 183,992 | 120,864 |
| Setup | 95,239,080 | 95,239,088 | 95,235,448 | 95,235,456 |

The second and third trips each avoided 100 ticket tables at 632 B
apiece and allocated one 72 B slot. All 100 walkers had cache hits
by frame 202 and arrived by 1,797. Frame checksums, scheduler work,
waiting counts and per-actor readiness matched. On the quiet rerun,
second-trip thread cycles changed by −1.0% and +0.4% in opposite
launch orders. The earlier comparison overlapped native compilation.
Treat this as an allocation improvement. The 77,512 B of scan-cell
growth on trip two remains.

#### Alternatives and limits

- A compact scan key saved 31,488 B in second-trip frames and 1,536 B
  in setup. It used about 3% more cycles on 8,192 consecutive lookups at
  32 occupants per voxel. Returning a full ticket table after every
  handoff saved 62,568 B but cost about 10% more cycles alternating
  between two addresses. Keep the existing key and avoid building the
  table for an ordinary move.
- With warm scan buckets, add a second address for each of 100 actors
  before adding any third address. The second wave used 63,200 → 7,200 B.
  With the third included, cumulative setup used 63,200 → 70,400 B.
  Registering all three addresses per actor in turn limited the extra
  cost to 72 B total. One spare reference adds 8 B per world registry.
  Overlapping moves can retain an empty slot per live actor when the
  spare is full. Reset releases the spare.
- For handoffs, move 100 actors along separate rows of a 128 × 128
  floor with 8-wide scan cells. Measure 128 steps per batch, two
  warmups then seven batches. Take the median thread cycles per step
  in each of four paired launches, then the median across launches.
  Cycles fell 10.8% traversing 126 columns, 8.3% alternating between
  two columns and 13.7% when all actors added before any removed.
  With an extra permanent address they fell 6.7%. All four workloads
  stayed at 0 B per warm batch.
- GridForge's `OccupantWaveBenchmarks` kept the same 2D and 3D
  scan order. Warm registration waves used 11–15% fewer cycles.
  For 8,192 exact lookups in full buckets, median cycles moved by
  −0.1% then +0.6%. The mixed full-bucket query looked 6–11% slower
  in short runs after other cases. Repeat `QueryFullOccupantBuckets`
  with 42 fresh setups per launch and eight paired launches. The
  median paired change was +1.4% after those cases and −0.3% alone,
  with both directions in each set. Recheck both histories if the
  mixed query shows a consistent slowdown.

#### Registration representation check

Repeat the same wall replay against GridForge `5ca34a3` and the
`TrackedOccupancy` refactor in both launch orders. Trips two and three
matched the allocation table above, including setup. All frame checksums,
readiness and arrival times matched. Second-trip cycles moved by +1.2%
and −0.1%.

Keep the registration as a readonly struct. A disposable immutable
class reduced a two-address snapshot from 240 to 144 B, but each
ordinary crossing allocated 72 B. That raised second-trip occupancy
to 1,644,064 B. The reusable slot lets consecutive moves share storage
without sharing a mutable registration with a callback.

Across eight paired launches, fetching both addresses with
`GetOccupiedIndices` used 5.3% fewer median cycles and the same 240 B
per snapshot. All four handoff cases still allocated 0 B warm. Serial
crossings initially measured 2.0% higher. In 12 further rounds rotating
the refactor with two identical baseline binaries, median cycle changes
against their mean were +0.1% serial, +0.3% alternating, +1.2% overlapping
and −0.2% with a permanent address. Both directions occurred within
each control. Treat the movement timings as inconclusive.

#### First-use allocation

In four fresh eight-frame launches per build, frame five used
18,304 B on the baseline. Three refactor launches used 42,928 B
and one used 18,304 B. Occupancy stayed at 432 B across the eight
frames in every launch. The extra 24,624 B could also appear during
setup. It did not recur on the second or third trip.

On Windows x64 with .NET 10.0.16, inspect the heap at setup and first
readiness and compare with a separate diagnostic run reading
`System.Runtime.CompilerServices.CastHelpers.s_table`. The runtime's
type-check cache grew from 3,078 integers (mask 511) to 6,150 (mask
1,023). The new array accounts for 24,624 B including its header.
Keep this cost in cold-start measurements. Recheck the attribution
if it repeats on warm trips or appears inside the occupancy counter.

### TRB-Benchmark-059 - Repeated work at open spatial corners

**Decision.** Keep the directed crossing, height, clearance and metering
rules. Skip reverse and parallel native rectangular faces after charging
the edge and portal. Start a shared-face target search at the source's
first entry tie. The diagonal can sort **before** either side cell.
At a stationary vertex, reuse only a four-cell proof from the incoming
crossing. Charge the other three cells in full or fall back to ordinary
checks for partial budgets or overlapping registrations. GridForge
still tests the directed opening and height for point footprints.
A zero radius makes the planar wall-distance tests redundant.

#### Why measure successful rays

- [#185](issue-evidence.md#trb-issue-185---spatial-movement-rejects-an-open-four-cell-corner)
  on `8ceae464` let a ray continue past its first corner. Crossing 45
  corners took 1.24 ms. An exact step cost 24.9 µs versus 17.2–17.6 µs
  one raw unit either side. Warm probes allocated 0 B. The [wall](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#open-corner-control)
  hit the lookup ceiling on 31 more frames even with identical motion.
- [#186](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#beside-a-vertex)
  delayed wall readiness by another 177 frames. Immediate gate frame
  one at 64 rays went from 35.49 to 45.26 ms for 56 completed queries.
  On the [short wall](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#cost-of-a-small-detour)
  four rays moved from 471–476 to 609–610 µs per cold lease with
  unchanged guides and readiness. Both builds took 371–380 µs at zero
  rays. Across S1 through pre-S6 the 1,000-order burst went from
  454–459 to 606–607 µs per lease.

#### Work within one ray

Use the [#185 coordinates](issue-evidence.md#trb-issue-185---spatial-movement-rejects-an-open-four-cell-corner)
and [axis control](issue-evidence.md#trb-issue-186---an-open-ray-past-a-rectangular-vertex-still-fails).
Compare `fc965c3f` (runtime `f7201e7b`) and GridForge `1c1f3a6`
with both local changes. Keep the remaining CI pins. Run Windows x64
.NET 10 Release on one logical processor with tiering and concurrent
GC off. Warm each case for a third of a batch. Use the median of five
batches in each launch, reversing build order on the second pair.
Check status, charges and guide cost outside timing.

| Warm call | Calls per batch | Before, µs | After, µs | Thread cycles |
| --- | ---: | ---: | ---: | ---: |
| 45 corners | 30 | 1,241–1,295 | 940 | −25% |
| Same start, end (98, 51) | 40 | 786–832 | 642–645 | −19.5% |
| Same start, axis to (98, 95) | 60 | 374–389 | 350–352 | −8% |
| (1, 1) to (2, 2) | 1,000 | 24.43–25.25 | 20.38–20.42 | −18% |
| Exact motion | 2,500 | 25.02–25.08 | 21.03–21.31 | −16% |
| Motion ±1 raw Z | 2,500 | 16.95–17.40 | 15.25–15.45 | −10% |

All warm calls allocated 0 B. The chain record stayed at 48 B. Use
`NavigationRayWork.Advance` with `DirectStart` and a budget of
`(10240000, 16, 10000, 320000, 0, 0, 0, 0, 160000, 320000, 1)` for
rays, and `CheckMotion` for steps. In separate instrumented runs on
the long diagonal, count calls to `ResolveSurfacePortal`
(540 → 270), intervals examined by `FindMapped` (12,375 → 581) and
neighbor visits inside `CheckShoulders` (983 → 713, same 224 distinct
cells). The last saving is 90 stationary sweeps of three shoulders.
The ray still used 136 intervals, 1,120 lookup credits and 540 edges.
Neither build needed a full body union here. Recording the exact end
of the portal in the opening byte gave no consistent extra saving.

Isolate GridForge with two rectangular prisms of width 2 centered at
(0, 0, 0) and (2, 0, 0). Cross between centers, then separately test
the segment from the first center to (1, 0, 1) with no openings.
Use height 1 and alternate build order over four pairs of launches.
After one warmup batch, take five batches of 100,000 calls per launch.
For radius zero, median thread cycles fell 44% for the portal and 58%
for the corner. At radius ¼ the portal still passed and the corner
still failed, with both cycle counts within 0.2%. All allocated 0 B.

With only Trailblazer changed, the long diagonal used 16% fewer cycles
and the exact step 8% fewer. Check each library independently as well
as together. Across all four build combinations, 19,200 ray outcomes
matched on status, cost, neutrality, addresses, edge and lookup charges
and interval counts. Motion statuses matched too. To repeat, use
`NavigationDirectRayTests.Scene` with wall kinds 0–5, then dense and
sparse holes at (3, 10). Use cell widths 1 and ½, radii 0, one raw
unit, ¼ and ½. From cell (2, 8) or (2, 11) move one to three cells
diagonally right toward the other row. Vary end Z by −2 through +2
raw units. Test both directions with a full budget and one through
four fewer lookups than consumed.

#### Do those savings survive a trip?

Repeat the [short wall](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#cost-of-a-small-detour)
on 1,000 cold distinct Scheduled requests with four rays. All four
launches produced the same six-point guides, costs and readiness
(last lease on frame 717). Time per lease fell from 603–610 to
576–582 µs. The zero-ray ranges overlapped at 379–388 and 379–383 µs.

Count directed tests and distinct unordered pairs of neighboring
cells within each ray. The 1,000 blocked rays still examined 19,044
native edges and reached 1–16 matching crossings each (4,161 total).
Portal tests fell from 8,992 over 5,007 pairs to 4,557 over 4,557.
The 3,000 successful rays went from 37,518 tests to 20,243. All
4,000 outcomes and matched crossing counts stayed identical.

Use the [whole trip controls](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#whole-trip-controls)
with default periodic checks. Discard a warmup. Take three gate trips
per launch and one 100-walker wall trip. Reverse the order for the
second pair. At 64 rays the gate's first Immediate frame fell from
46.0–46.3 to 42.0–42.2 ms. Whole-trip cycles fell about 3% Immediate
and 4% Scheduled, compared with about 2% in both modes at one ray.
Gate allocation medians matched. The Scheduled wall fell from
33.16–33.19 to 31.94–31.97 billion cycles. It still published the last
guide at 3,290 and finished at 4,749 with identical checksums, waits
and scheduler charges.

### TRB-Benchmark-058 - Crowded gate after earlier guide adoption

**Decision, 2026-12-27.** Keep the default countdown. For a crowd
that rechecks together, [assign stable slots](../../site/guides/NavSteering.md#periodic-line-of-sight-rechecks)
before the order. This spreads repeated work while keeping the
16-frame interval. It can change routes and does little for the
first frame or for a crowd that already starts in waves.

#### What changed during simplification

- [Earlier release](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#why-the-one-ray-gate-costs-more)
  moved the last Scheduled one-ray A* arrival from 217 to 185 against
  `29cb4493` at 5–7% more trip cycles. Matching the adoption frames
  restored the trajectory and put CPU within 0.3%. Earlier motion added
  13,640 neighbor visits and 354 return checks. Zero weights reversed
  the cost.
- In the [open corner control](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#open-corner-control),
  Scheduled A* at 64 rays moved the median arrival six frames earlier
  but the last arrival 16 later, with 4.6% more cycles and 7,132 B more.
  [#186](2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#beside-a-vertex)
  then cut that trip's cycles by 12.5%. Immediate one-ray frame p99
  rose from 3.82 to 6.33 ms as the direct count on frame 81 went from
  18 to 40. Staggering brought p99 to 2.74 ms. Both Flow modes spent
  fewer cycles overall but had slower tails.

#### Reproduce the crowd

Use the [gate replay](2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
with spatial Navigator, group 7, Fast and default weights on `ec882747`
(runtime `f7201e7b`). Set the final query budget argument to 1 or 64
for A* and 64 for Flow. Compare the default with
`navigator.Steering!.ConfigurePathRechecks(16, i % 16)` for actor
`i` in 0–63. Repeat with the opening moved from Z = 5 to 6, with
start `63 - i` assigned to actor `i`, and with both changes. Keep
actor IDs, submission, preparation and commit order fixed.

Use a fresh world per trip, Windows x64 .NET 10 Release, pinned sibling
sources, one logical processor, tiering and concurrent GC off. Alternate
process order, discard a warmup per case and take the median of three
trips in each of two launches, then the midpoint of those medians.
Include submission in thread cycles and allocated bytes. Take nearest-rank
p99 of complete frames from context simulation through the late step,
ending on the last arrival. Keep diagnostics and swept wall checks in
separate replays.

| Original opening and starts | Frame p99, ms | Last arrival | Trip cycles, millions | Trip bytes |
| --- | ---: | ---: | ---: | ---: |
| Immediate A*, 1 | 6.86 → 2.33 | 156 → 156 | 944 → 961 | 235,712 → 234,488 |
| Immediate A*, 64 | 4.71 → 2.97 | 147 → 155 | 1,086 → 1,116 | 158,048 → 154,888 |
| Immediate Flow | 7.88 → 2.77 | 172 → 176 | 1,032 → 1,041 | 111,312 → 112,920 |
| Scheduled A*, 1 | 2.57 → 2.31 | 184 → 186 | 943 → 974 | 268,832 → 266,248 |
| Scheduled A*, 64 | 3.47 → 3.94 | 175 → 170 | 1,132 → 1,163 | 193,272 → 194,504 |
| Scheduled Flow | 3.45 → 2.57 | 213 → 222 | 1,106 → 1,096 | 184,184 → 179,480 |

All 12 Immediate comparisons improved median p99 in both launches.
One phased Flow trip still had an 8.14 ms p99. One-ray A* went from
7.18 / 6.54 to 2.34 / 2.32 ms on the original layout. Its first
frame still took about 18 ms. At 64 rays the first frame still
took about 46 ms, against 0.17 ms with
Scheduled acquisition. Scheduled 64-ray A* had higher median p99 on
three layouts, with overlapping repeats on reversed starts. With both
changes p99 fell from 3.21 to 2.71 ms but arrival slipped from 188 to
202. The one-ray trip on that layout finished on 210 instead of 250
despite a higher p99. Check both measures.

With the opening shifted and starts reversed, Scheduled Flow still
had one walker moving at the 384-frame cutoff in every trial. Exclude
both partial timings. A 1,024-frame replay confirmed all 64 arrived
by 388 with the countdown and by 402 with slots.

#### What runs together

Count `TryGetDirectHeading`, actual `TraceDirect` calls for the goal
and preferred slot separately, candidates returned to `ScanNeighbors`
before filtering, and the second `CheckMotion` back toward the leg.
Each arrow compares default and 16 slots on the original layout.

| Immediate frame | Direct attempts | Goal traces | Slot traces | Candidates | Return checks | Frame, ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| A*, 1 ray, frame 81 | 57 → 4 | 53 → 4 | 40 → 0 | 3,276 → 3,180 | 11 → 6 | 6.54 → 2.03 |
| Flow, frame 17 | 64 → 4 | 61 → 4 | 26 → 1 | 2,571 → 2,764 | 0 → 0 | 7.88 → 2.13 |

[Staying on Flow](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#flow-at-the-gate-after-186)
while guided left eight attempts, six goal and three slot traces on
frame 17, with the same 2,571 candidates. It removed opportunities to
switch to a formation position. R2 owns that choice. In a separate
control, 32 slots moved the last arrival to 155 and p99 to 2.44 ms
but doubled the interval. With zero weights and default cadence,
frame 17 still took 7.13 ms even with zero candidates.

Repeating the six original unphased cases before the S6 bend search
(`4f66a67b`) reproduced the same motion, direct traces, candidate
counts and returns. The builder change did not create this burst.

Across the full one-ray Scheduled A* trip, neighbor work matters more.
With the countdown, walkers visited 378,490 candidates and made 1,208
return checks.
Inclusive instrumented times were about 146 ms for neighbor scans,
5 ms for returns and 26 ms for direct headings. Treat these as
attribution only. With slots, candidates rose to 392,982 and returns
to 1,348. With zero weights, neither contributed and the default trip
used 281 million cycles. Keep [registration identity](../benchmark-signal-hardening-backlog.md#trb-benchmark-079)
and [return clearance](#trb-benchmark-047---spatial-step-clearance)
even when timing a cheaper scan.

#### Geometry experiments

In disposable builds, filter native level faces by ray target before
computing traversal parameters, reuse the source state and prism across
edges of one expansion, then try both together. Keep edge charges and
overflow checks. In two launches of two measured trips per build,
reversing build order, the combined variant moved Immediate A* frame
81 from 6.60 to 6.42 ms and Flow frame 17 from 7.91 to 7.49 ms.
One-ray A* trip cycles went from 940 to 957 million. Neither change
showed a consistent trip win. Discard both. [#059](../benchmark-signal-hardening-backlog.md#trb-benchmark-059---repeated-work-at-open-spatial-corners)
owns repeated work within one ray, including the first-frame control.

### TRB-Benchmark-048 - Reuse top-down clearance work across a dodge

**Can the actor still get back to the waypoint?** A clear dodge can put
a walker on the wrong side of a [gatepost](../issue-tracker.md#trb-issue-178---a-top-down-dodge-strands-the-actor-beside-a-gatepost).
In [G6](2026-12-22-movement-groups-and-local-steering-plan.md#isolate-the-top-down-continuation),
checking the return added 4.75–5.7% to frame cycles with all local forces.
Reusing the layer binding and waypoint lookup alone made little difference.

**Measure the second sweep.** Repeat the [gate setup](2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
on Windows x64 .NET 10 Release at `31e17f17` with its pinned siblings.
Use 64 top-down Navigators, group 7, Immediate A*, all local forces,
32 Hz and unchanged acceptance. Disable tiering and concurrent GC.
After one warm block, time only GridForge's [body trace](../../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarWork.cs)
on the second leg over two more blocks. Group by address candidates and
required cells. Times include the stopwatch overhead.

| Return footprint | Candidates | Required cells | Calls per block | Median µs | Reused |
| --- | ---: | ---: | ---: | ---: | ---: |
| Interior | 1 | 1 | 5 | 2.7 | 0 |
| Across one face | 2 | 2 | 84 | 4.8 | 71 |
| Partial corner | 4 | 3 | 12 | 37.5 | 2 |
| Full corner | 4 | 4 | 27 | 12.1 | 24 |

**What suffices?** In 113 of 128 cases the return touched a subset of
the cleared cells. Knowing this after a second sweep saves nothing.
Instead, [check the swept bounds](../../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarWork.Controller.cs)
against a complete rectangle of at most two cells per axis in one layer.
Both extremes must lie strictly inside the corresponding outer cells.
That proves coverage of the whole segment and the original address charge.
The two partial corners above had all four cells cleared on the way out.
Tangency, incomplete rectangles, different candidate ranges, hexes,
multiple layers and tight allowances keep the ordinary trace.

Reuse ends with the bend. Both legs still resolve their endpoints and
bind their layers on the same snapshot and meter. Side-view support
and spatial shoulder checks have different geometry. Neither borrows
the planar evidence.

**Complete frames.** Compare the baseline and change in the same process
on CPU 6. Warm both twice, alternate order for ten pairs, then reverse
load order and repeat. Measure thread cycles and elapsed time over frames
3–16. Submit the replacement after frame 16. All 64 actors moved and
accepted the replacement. Proposals and accepted poses matched through
frame 17 with both weight settings.

| 896 actor steps | Baseline cycles | Final cycles | Median paired change | Faster pairs |
| --- | ---: | ---: | ---: | ---: |
| All forces | 104,907,240 | 102,094,740 | −2.68% | 17/20 |
| Default weights | 27,829,260 | 27,925,920 | +0.69% | 8/20 |

The all-forces block went from 29.24 to 28.50 ms, about 53 µs saved
per 64-actor frame. The two launch orders saved 4.57% and 1.15% in
cycles. Default weights skipped the return check and both blocks took
7.78 ms. During concurrent builds another 20 pairs used 2.05% fewer
cycles with all forces and 1.96% fewer with defaults. The default
difference is inconclusive. Both settings kept 40,448 B per block,
including occupancy crossings.

**Verification.** [Regression tests](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Clearance.cs)
cover a missing fourth corner, a blocked return with all centers in one
cell, tangency, exact and short budgets, seams, wide bodies and hexes.
A disposable comparison of 73,728 bends matched statuses and remaining
retry allowances for widths ¾, 1 and 2 at origins 0 and ±1,900,000,000.
All 98,304 actor-frame samples matched over 384 frames with Immediate
and Scheduled A* and Flow.

### TRB-Benchmark-055 - Isolate and reduce selected-edge replay costs

**Recover the crossing from the two selected cells.** After A* reaches
the goal, it follows the parents back to the start. Building the guide
used to walk each parent's outgoing edges again. The [#053 wall detour](#trb-benchmark-053---isolate-scheduled-a-node-work-in-a-cold-crowd)
spent 164 million thread cycles here. That was 91% of the seven measured
guide construction stages, about 1.1% of all A* `Advance` cycles.

**Where the work went.** Repeat [#054](#trb-benchmark-054---measure-unsuccessful-a-simplification-rays)
at `edb5efbb` with its pinned siblings, Windows x64 .NET 10 Release.
Run `recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100`.
In a disposable build time the 21,900 cold crossings with a stopwatch,
pausing at slice boundaries. Setting up the cursor and walking through
the selected ordinal took 23.8 ms. From `NavigationSurfaceEdgeRouteWork.Begin`
through the first advance took 15.0 ms, including validation and portal
resolution. Consuming points and finishing each crossing took 8.7 ms.
These are medians of two episodes after one warmup, including timer overhead.

**Which evidence survives?** The [search](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
already proved the selected Solid crossing and recorded the earlier pages
in this query on the same immutable graph. On a [native-only row](../../../src/Trailblazer/Pathing/Graph/NavigationWorldGraph.NativeEdges.cs)
the edge charge is `ParentEdgeOrdinal + 1`. Sparse rows omit neighbors, so use
the cell offset to find the template. Resolve the actual portal with
the [same geometry as search](../../../src/Trailblazer/Pathing/Graph/Traversal/TraversalEvaluator.cs).
Charge all three raw points even if the two anchors coincide.

Keep the cursor for partial work, tight capacity, overlapping registrations,
connections in either direction, active seams, volumes and transitions.
Mixed rows can spend work on lookahead. [Regression tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.cs)
check the exact edge budget and one below, sliced output and dependencies,
and both hex orientations. No new workspace storage. On x64 each search
record remains 56 B and the reusable traversal cursor remains 3,400 B.

**Alternatives.** On the open 64-cell `WorstGuidePoints` query, delaying
the repeated target lookup alone moved median cycles from 904k to 890k.
Direct lookup with full reevaluation took 653k. A separate comparison
using the resumable fallback measured 700k with reevaluation and 602k
with just portal resolution. Storing more evidence on every search node
would also affect the many nodes outside the path.

**Isolated replay.** In disposable builds use `QueryThreadCycleTime` from
the start of edge replay to `BeginSimplification`, stopping at each yield.
Run change / baseline / baseline / change. Take the last two of five
1,100-query batches on the short route and the last two of three cold
episodes per process. Leave the roughly 1,900 cycles per timer interval
in both builds. The wall used 664 intervals on each build.

| Route | Direct crossings | Median replay cycles before | After |
| --- | ---: | ---: | ---: |
| 64 open cells | 62 of 63 | 389,688 | 90,252 |
| 100 wall detours | 21,618 of 21,900 | 164,466,000 | 44,324,280 |

**Check the search too.** Those probes preceded a final change to how
the evaluator receives the template. Under competing CPU load even
baseline wall p99 varied from 7.6 to 8.2 ms. Repeat without competing
builds. Across eight uninstrumented launches in both orders, replay
helped short routes but the whole wall episode used 1.1% more cycles.
The shared resolver also runs during expansion. A property returns the
template by value, so the compiler needs a temporary for the `in` argument.

Run the cold wall with a [readonly field](../../../src/Trailblazer/Pathing/Graph/Traversal/NavigationGraphEdge.cs),
an inlining hint alone, baseline and the property, then reverse the order.
Median costs were 23.35, 23.75, 23.64 and 24.13 billion cycles respectively.
Keep the field. It lets the resolver read the template in place.

**Complete queries and frames.** On an i7-9700K, pin each Release process
to CPU 5. Run change / baseline / baseline / change, then reverse the
order. Use the same batch sizes and warmups as the replay probe. Call
[`NavigationRayBenchmarks.Execute`](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationRayBenchmarks.cs)
for both open routes, then [`RecoverUntilUsable`](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationRecoveryBenchmarks.cs)
for Scheduled `ColdInitial` AStar100 and Flow100 with the limits above.
Measure thread cycles without internal probes. Frame percentiles below
are medians of episode percentiles in milliseconds.

| Workload | Baseline cycles | Final cycles | Frame p95 before / after | Frame p99 before / after |
| --- | ---: | ---: | ---: | ---: |
| WorstGuidePoints | 945,052 | 745,118 | | |
| BoundedSimplification | 2,073,979 | 1,784,437 | | |
| AStar100 | 24.18 billion | 24.68 billion | 2.52 / 2.61 | 6.85 / 6.84 |
| Flow100 | 1.103 billion | 1.114 billion | 0.83 / 0.85 | 1.13 / 1.16 |

The short queries used 21% and 14% fewer cycles. Unpinned, they saved
32% and 12%. Warm allocation floors remained 8,080 and 1,080 B per
query. Some batches in both builds recorded up to 19 extra bytes per
call on average. Median A* and Flow episode allocations matched at
3,538,736 and 852,464 B respectively.

**Crowd cost remains inconclusive.** The wall took 3.8% more cycles in
the first pinned series and 0.2% fewer in reverse. Unpinned, the field
trial saved 1.3% and the complete comparison cost 2.9% more. Flow used
1.1% more pinned and 3.0% more unpinned, with overlapping ranges.
Repeat with search expansion timed separately and give Flow its own
process with longer warmup. Check whether the shared resolver consistently
costs more per expansion before tuning it further.

All 20 AStar100 recovery records matched baseline on checksums, scheduler
work, acquisition outcomes and readiness, including rebake, replacement
and restore. The last cold guide was ready on frame 3,773. The optimization
changes CPU work without changing scheduler allowances.

**Other callers.** [Planar A* and Flow](../../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarRouteWork.cs)
already write centers or side-view support points and resolve actions by
ordinal. Spatial Flow shares the native-row check for incoming edges.
Its [sample resolver](../../../src/Trailblazer/Pathing/Search/Flow/Sampling/NavigationSelectedEdgeResolver.cs)
retains geometry within one guide binding. A* needs the crossing once.

### TRB-Benchmark-054 - Measure unsuccessful A* simplification rays

**Keep testing nearer candidates.** A failed shortcut says little about a
different line through the same obstacle field. In the [four-cell test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.cs)
the ray from `(0, 0)` to `(2, 1)` fails. The second ray to `(2, 0)`
shortens the path at the same cost. The [direct slab check](../../../src/Trailblazer/Pathing/Search/Ray/NavigationRayWork.Direct.cs)
can reject one unrestricted segment. It cannot reject the remaining
candidates or replace the [A* check](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
that starts at a specific address and merges dependencies even on a blocked ray.

**What stopped the wall requests?** Repeat the [#053 cold capture](#trb-benchmark-053---isolate-scheduled-a-node-work-in-a-cold-crowd)
on Windows x64 .NET 10.0.16 Release with `c73f5bde` and its pinned siblings.
Run `recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100`.
Of 7,455 attempts, 7,355 were blocked and merged dependencies. Each
request's final attempt returned `AddressCandidateLimitExceeded` from
GridForge and `BudgetExceeded` from Trailblazer. All 100 spent their
320,000 covered addresses before reaching the 1,024-ray limit. GridForge
charges candidates in the bounding box, including geometric misses.
That explains the 32 million charges for 957,182 trace intervals.

**Diagnostic control.** In a disposable [recovery scenario](../../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
set only the last `NavigationWorkBudget` argument to zero. Both runs
expanded 727,024 nodes and all 100 actors became ready. With shortcuts
enabled, first / median / last readiness was 41 / 1,909 / 3,773 frames.
Without them it was 38 / 1,751.5 / 3,458. All guides kept the raw route
in this scene. On the [open 64-cell route](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationRayBenchmarks.cs),
`BoundedSimplification` used one ray to produce two points and allocated
1,080 B per warm query. `WorstGuidePoints` used zero rays, retained 127
points and allocated 8,080 B. Keep the existing host choice.

**Reuse one lookup within a trace.** [Interval mapping](../../../src/Trailblazer/Pathing/Search/Ray/NavigationRayWork.TraceMapping.cs)
now resolves the map ordinal again only when the physical registration
changes. Every interval still pays for a lookup and checks visibility,
generation, change sequence, physical state and policy. The ordinal stays
local to the trace. The existing direct-ray caches are unchanged.

Use a disposable `QueryThreadCycleTime` probe from just before
`_rayWork.Advance` through the return from `AdvanceCurrentSimplification`.
Split at `MapIntervals`, `EvaluateChain`, the ray return and either side
of the dependency merge. Run changed / baseline / baseline / changed,
each process with one warmup and two measured cold episodes. These are
medians in millions of thread cycles. The total includes status checks
and bookkeeping. An empty interval cost about 1,900 cycles, left in both builds.

| Stage | Baseline | Reuse |
| --- | ---: | ---: |
| Trace and charge candidates | 1,318 | 1,336 |
| Map intervals | 1,140 | 981 |
| Evaluate chains | 398 | 391 |
| Merge dependencies | 93 | 93 |
| Whole measured shortcut step | 2,984 | 2,837 |

Mapping fell 14% (1,117–1,164 to 940–994 million cycles), saving
about 5% across the measured step. Candidate order, transition barriers,
work charges and fallback rules are unchanged.

**Complete frames.** Both single-launch captures passed the recovery
analyzer. All 20 records matched on frame hashes, readiness, scheduler
work and acquisition counters across cold, warm, rebake, replacement
and restore. For timing, use the [#053 driver](#trb-benchmark-053---isolate-scheduled-a-node-work-in-a-cold-crowd)
without the stage probes. Count thread cycles around `RecoverUntilUsable`
and compute frame percentiles from the exported ticks. Each launch
warms once, measures one cold episode with shortcuts and one without.
The first series also ends with a second enabled episode. Alternate
four-launch blocks in both orders, eight processes per series.

| Median per cold episode | Episodes | Billion thread cycles | Frame p95 / p99 (ms) |
| --- | ---: | ---: | ---: |
| Baseline | 12 | 24.65 | 2.63 / 7.12 |
| Reuse | 12 | 24.58 | 2.64 / 6.70 |
| Baseline, zero rays | 8 | 21.12 | 2.43 / 2.75 |
| Reuse, zero rays | 8 | 21.19 | 2.46 / 2.97 |

All four medians were 3,538,736 B. With shortcuts enabled, p99 fell
in both series. The 100 frames with 57 or more scheduler operations
fell from a median 6.95 to 6.54 ms. No disabled run had such a frame.
The first series' p95 rose from 2.63 to 2.83 ms, then 2.52 to 2.53 ms
in the second. Even the disabled control varied. An earlier run under
heavy load gave p99 of 8.80 and 12.70 ms. The improvement is clearest in
mapping and the busy frames of this fixture. Total CPU and p95 remain
inconclusive.

**Shared callers.** Run each `NavigationRayBenchmarks` case in its own
Release process. Alternate baseline / change / change / baseline and
the reverse. After 1.4 seconds of warmup take three batches per launch.
Median thread cycles per call fell 4.3% on `SparseBlocked` (2,400 calls)
and 2.0% on `Medium` (500). The open shortcut (250) and mixed seam (6,500)
both moved by less than 1%. Warm allocations matched. Compare the last
two batches for bytes because the first included 96 B in every process.
`FlowRejoin` (24,000) used 1.2% more cycles. In 16 further launches the
median rose 1.4% but only four of eight pairs slowed down. The first
and second sets of four pairs disagreed on direction. Treat this as
inconclusive and repeat in a dedicated Flow workload if it recurs.

An earlier disposable driver ran Short and Medium in the same process.
Medium's setup reported 3,944 and 4,984 B on baseline and 8,056 B on
the change in three of eight launches under load. The cause is unproven.
All 24 separate launches of six cases passed, as did all 40 longer-warmup
launches. Medium's warm batches measured 0 B. Investigate further if
the failure recurs with an isolated benchmark case.

### TRB-Benchmark-053 - Isolate Scheduled A* node work in a cold crowd

**All 208,374 extra credits went into building the guides.** In the
[#051 wall detour](#trb-benchmark-051---scheduled-a-leaves-18-cold-requests-pending)
the scheduler charged 935,398 nodes. A* expanded 727,024 search states.
The other credits bounded work after the search reached each goal.

**Check the count from the map.** The 100 paths cross 21,900 edges.
From each start `(x, z)`, the shortest cardinal detour past the wall
uses `(98 - x) + (95 - z) + (95 - 50)` edges. Add one start per path
for 22,000 nodes. Each [surface crossing](../../../src/Trailblazer/Pathing/Graph/Surface/NavigationSurfaceEdgeRouteWork.cs)
emits two portal anchors and the destination foot. Both portal anchors
coincide on this flat map. The [guide builder](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs)
charges all three emissions and keeps two points per edge. Including
the starts leaves 43,900 points for publication.

**Where the time goes.** In a disposable build, count each
`nodeRemaining--` in `NavigationSurfaceAStarWork` and its
[finalization code](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs).
Use `QueryThreadCycleTime` around contiguous stages of `Advance`, stopping
at each yield. Split out creation of the first anchor after reversal and
the transition scan before ray testing. These are inclusive stage costs.
In particular, replay evaluates the selected edges as well as emitting
points. The CPU cost of a node credit varies by stage.

| Work after reaching the goal | Node credits | Million thread cycles |
| --- | ---: | ---: |
| Follow parent links | 22,000 | 6.2 |
| Swap pairs to reverse the paths | 10,974 | 0.5 |
| Write the starting anchors | 100 | 1.0 |
| Replay selected edges and emit surface points | 65,700 | 164.0 |
| Scan for transition barriers | 21,900 | 2.0 |
| Copy the raw suffix | 43,800 | 3.0 |
| Copy points into immutable payloads | 43,900 | 3.8 |

These are medians over six cold episodes after one warmup in a separate
process at 256 nodes and 1,024 edges per frame. No timer overhead was
subtracted. An empty interval cost about 1,900 cycles, significant for
short stages such as reversal (120 intervals). The probe matched the
unmodified frame hashes and counters at 256, 512 and 4,096 nodes.

All 100 guides fell back to their raw suffix. Every raw copy had identical
source and destination indices. The final payload copy has a different
purpose. It lets the immutable guide survive reuse of the search workspace.
Although transitions were disabled, simplification still inspected each
selected edge for a transition barrier.

**Decision.** Keep the charges. Together the seven stages used about
180 million cycles, 1.25% of the cycles inside A* `Advance`. Selected-edge
replay accounted for 91% of those 180 million cycles.
[#055](../benchmark-signal-hardening-backlog.md#trb-benchmark-055---isolate-and-reduce-selected-edge-replay-costs)
measured how much of that work could be reused. The raw copies and barrier
scans combined used just 0.034% of `Advance` cycles.

After the barrier scan, [simplification](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
used 2.59 billion cycles (18%), including
dependency work. Of 7,455 rays, 7,355 were blocked and 100 returned
`BudgetExceeded`. None shortened a path. [#054](#trb-benchmark-054---measure-unsuccessful-a-simplification-rays)
identified the limiting budget and measured the cost of each stage.

**Reproduction.** Use Windows x64 .NET 10.0.16 Release, `21b69b4d` and
its pinned siblings. The [recovery host](../../benchmarking.md#navigator-acquisition-and-recovery-episodes)
is the same binary preserved for [#184](issue-evidence.md#trb-issue-184---spatial-neighbor-scan-interrupted-a-recovery-capture).
Run `recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100`.
The single-launch analyzer accepted all 20 records. For the cold comparison,
vary only the third value. Keep 100 retained requests, one query workspace,
FIFO, total budgets, the 10,000-frame cap and the failure guard.

**Readiness and frame cost.** A separate disposable driver called
`Prepare`, `RecoverUntilUsable`, `ValidateAndExport` and `Cleanup` on the
unmodified host for `ColdInitial`. Each of four fresh processes discarded
one 256-node warmup and measured all six settings with fresh contexts.
Run in ascending order, descending order, then 512, 4,096, 320, 1,024,
256, 384 and the reverse. Readiness is first / median / last, using
the midpoint of actors 50 and 51 in sorted order. Node and edge columns
count frames at each limit and can overlap.

| Nodes/frame | Ready frames | Nodes full | Edges full | Frame p95 / p99 (ms) | p95 range (ms) | Episode bytes |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 256 | 41 / 1,909 / 3,773 | 3,570 | 51 | 2.61 / 7.17 | 2.48–4.65 | 3,538,736 |
| 320 | 39 / 1,783 / 3,519 | 540 | 2,776 | 2.59 / 7.18 | 2.45–3.04 | 3,538,736 |
| 384 | 38 / 1,758.5 / 3,479 | 500 | 2,776 | 2.85 / 7.27 | 2.54–6.96 | 3,538,736 |
| 512 | 36 / 1,657.5 / 3,279 | 300 | 2,776 | 2.60 / 7.15 | 2.58–4.78 | 3,538,104 |
| 1,024 | 34 / 1,556.5 / 3,079 | 76 | 2,800 | 2.95 / 7.29 | 2.66–3.43 | 3,538,324 |
| 4,096 | 33 / 1,518 / 3,003 | 0 | 2,800 | 2.74 / 7.81 | 2.60–2.85 | 3,538,104 |

Frame percentiles and summed frame allocations are medians across launches
for the context plus all controllers through commit. Timing varied with
other machine activity. Six frames overlapped GC and the worst observed
frame took 110 ms. All 24 episodes matched their setting's frame hashes,
readiness and scheduler totals. Every setting completed the same 100
queries with identical query counters and 2,939,928 scheduler edge credits.

At 320 nodes, edges filled most frames. More node credits still helped
finish guides, but going from 1,024 to 4,096 saved only 76 frames.
Tune both limits together against the host's frame budget.

### TRB-Benchmark-051 - Scheduled A* leaves 18 cold requests pending

**The queue was making progress.** The [original failure](navigationRecoveryPlan.md#final-recovery-measurements)
repeated on `76320e93` and after #181 with identical checksums for all
10,000 frames. Immediate A* and both Flow100 controls passed. On
`6ef07528`, adding the counters again preserved every default frame hash,
operation count and readiness frame. The 82nd walker was ready on frame 9,924.
At the cap one search was active and 17 had yet to start. No request
failed, and the host correctly exported the record and exited nonzero.
The default trace and all six scheduler counts matched across Windows
and Linux in Release and ReleaseLean.

Run the [recovery host](../../benchmarking.md#navigator-acquisition-and-recovery-episodes)
on Windows x64 .NET 10.0.16 Release with that commit's pinned siblings.
Use `recovery-smoke AStar100 Scheduled Default`, then substitute
`8192,1,256,E,64,64` for `Default`, replacing E with the edge allowance.
Keep the 100 retained requests, single query workspace, FIFO order,
per-query budgets and 10,000-frame cap. The table covers only
`ColdInitial`. Readiness means usable movement or arrival, counted from
frame one at 32 Hz.

| Edges/frame | Ready | First | 50th | Last ready | Frames full on edges | Frames full on nodes |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 256 | 82 | 125 | 6,053 | 9,924 | 9,349 | 504 |
| 300 | 95 | 108 | 5,224 | 9,921 | 9,096 | 713 |
| 320 | 100 | 102 | 4,928 | 9,846 | 8,892 | 751 |
| 512 | 100 | 69 | 3,256 | 6,499 | 5,576 | 721 |
| 1,024 | 100 | 41 | 1,890 | 3,773 | 51 | 3,570 |
| 2,048 | 100 | 41 | 1,890 | 3,773 | 0 | 3,570 |

**Why only two operations?** One continuation can spend a whole
allowance. When the next attempt advances neither phase nor counts, the
[scheduler](../../../src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.cs)
yields. A disposable trace of `LastFrameRemaining` after each frame
classified all 9,669 two-operation frames at defaults. Edges alone ran
out in 9,247, nodes alone in 403 and both in 19. Across all frames the
64-operation limit filled only 33 times. Lookups filled 58 times,
endpoint candidates 166 and connections never. These counts overlap.

The distinct starts required 100 A* builds. They spent 2,939,928 scheduler
edge credits, at least 11,485 frames of work at 256 per frame. Use
`schedulerWork.edges.Total` for this calculation. The 2,971,944 edges
in completed query meters include work inside indivisible simplification
rays. At the cap those meters also omit the unfinished search. At 1,024
and 2,048 the full frame hashes and readiness matched. Even then the
last actor waited nearly 118 simulated seconds. With default slices,
Flow100 used one build and 99 shared checkouts. Its first walker waited
until frame 1,084, but all were ready by 1,281. Compare both ends of the
queue when choosing an algorithm for a shared destination.

**Cost of a full frame.** A disposable driver ran the existing
`Prepare`, `RecoverUntilUsable`, `ValidateAndExport` and `Cleanup`
sequence for each cold episode with a fresh context. Three fresh
processes each discarded a 1,024-edge warmup, varied the order of the
four completing settings and ran 256 last so the failure still ended
the process. All three reproduced every checksum and readiness frame
for each setting. The six scheduler totals and saturation counts matched
the independent per-frame trace. The 300-edge probe measured counts only.

| Edges/frame | Frame p50 / p95 / p99 (ms) | Sum of frames (s) | Bytes across frames |
| ---: | ---: | ---: | ---: |
| 256 (capped) | 1.27 / 2.14 / 6.50 | 13.96 | 2,924,960 |
| 320 | 1.51 / 2.47 / 6.35 | 15.27 | 3,542,552 |
| 512 | 1.23 / 1.83 / 6.71 | 8.38 | 3,540,792 |
| 1,024 | 1.71 / 2.54 / 7.05 | 6.72 | 3,538,736 |
| 2,048 | 1.70 / 2.50 / 6.94 | 6.69 | 3,538,736 |

Medians across launches use the nested timer for the context and all
100 controllers through commit. Counters and validation run afterwards.
Episode lengths and work completed differ. Treat these as local sizing
observations. Other machine activity and GC overlapped some samples,
with a worst observed frame of 161 ms. The 512-edge case kept p95 lower
than 1,024 but made the last walker wait 2,726 more frames. Keep the
runtime defaults and choose limits against the host's frame budget.
The separate [interrupted capture](../issue-tracker.md#trb-issue-184---spatial-neighbor-scan-interrupted-a-recovery-capture)
contributed no timings.

### TRB-Benchmark-052 - Reuse guide clearance during movement

**What can walkers share?** On `c4cc1367`, [#047](#trb-benchmark-047---spatial-step-clearance)
had already ruled out reusing the previous stride in 6,730 proposals.
Only 35 fit an earlier continuation geometrically. [#049](#trb-benchmark-049---repeated-spatial-direct-checks)
covers identical direct goals. Here the repeated work was checking
whether a higher-priority registration hides the same floor cell.

Repeat the [gate replay](2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
in Release on Windows x64 .NET 10 with that commit's pinned siblings
and `UseLocalLsfStack=true`. Use spatial Navigator, group 7, default
weights and 256 frames. Count nonzero proposals reaching
[`CheckMotion`](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Motion.cs),
including retries. For a geometric fit, place both endpoints on the
directed leg in order using exact raw XZ cross and dot products.
The floor is flat. Count the extra return rays separately.

| Immediate order | Guided proposals fitting the leg | Direct proposals fitting the leg | Fresh floor visibility calls before → after |
| --- | ---: | ---: | ---: |
| A*, zero simplification rays | 3,200 / 6,836 | 756 / 2,092 | 10,592 → 89 |
| A*, 64 simplification rays | 2,690 / 7,892 | 355 / 1,361 | 9,107 → 111 |
| Flow | 1,500 / 5,443 | 1,702 / 3,846 | 8,663 → 89 |

- **A*.** Compare the previous and current guide points. With 64 rays
  allowed per query, [simplification](../../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
  accepted 228 of 1,200 attempts. Dependencies can include rejected
  candidates. No guided proposal matched the entire directed leg in
  either A* run. Only two fitting proposals in the simplified run
  charged covered voxel intervals beyond the short check.
- **Flow.** Compare the selected native edge's foot anchors. The step
  check reused node states in 5,085 of 5,534 edge visits. Only three
  fitting proposals charged covered intervals. Preserve the independent
  [passage check](../../../src/Trailblazer/Pathing/Search/Guide/TrailblazerGuideService.Motion.cs)
  on the proposed foot, even after a successful sweep.
- **Direct.** Compare the last successful foot-to-goal ray. Across
  the three runs only 7, 4 and 2 proposals respectively repeated
  the entire segment. Its start allowance differs from motion.
  None of these guide or goal records supplies the exact work charge
  for a shorter, rounded step. Extending lookahead has little support here.
- **Planar.** [Side-view Solid stages](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.SideViewGuidance.cs)
  already admit exact subsegments with their support checks. Rounded slopes
  and moved origins need fresh evidence. Top-down still needs the accepted
  center's layer and the [bend and retry budget](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Clearance.cs).
  Keep the second sweep in [#048](../benchmark-signal-hardening-backlog.md#trb-benchmark-048---reuse-top-down-clearance-work-across-a-dodge).

#### Shared payload control

Log payload identities at checkout and keep each lease's own cursor.
On the grid of 64 distinct starts, the first 56 Immediate A* leases
used 56 payloads. Repeat from (1, 2) with zero local weights. All 64
shared one payload per run. A* used 2,784 B for 37 points or 936 B for
four points with simplification. Flow used 18,728 B for 237 nodes.
Each run made 9,216 floor checks on 19 cells. All arrived on frame 145.

Repeat with two walkers sharing that start. Hold the second for five
frames, then accept +⅛ Z instead of its sixth proposal. A* cursors
were 2 and 1 on frame six. Flow sampled different source cells on
frame ten. Repeat replacing the map on frame 22 without cell (6, 2).
Both walkers acquired fresh guidance after publication. Last arrivals
with and without replacement were frame 153 for A* and 150 for Flow.

Compare against the baseline with fresh visibility on every call.
Include the two controls above, the default and zero-weight runs,
Scheduled defaults, Immediate A* with 64 simplification rays at both
weights and 16 frames of forced +⅛ X acceptance at zero weights.
Across 184,320 actor frames the 104,481 motion rays and 673,544 lookup
and covered-interval charges matched. Of 99,425 floor queries, 980
needed GridForge. Separately, all 393,216 standard gate replay rows
matched the baseline after normalizing line endings on Windows and
Linux in Release and ReleaseLean. No walker clipped a post. The existing
[zero-step status difference](issue-evidence.md#crowd-recovery-and-cost)
was unchanged.

**Recovery follow-up.** Enabling 64 simplification rays with default
weights left one walker at a gatepost through frame 1,024 on both
builds. [#183](../issue-tracker.md#trb-issue-183---a-walker-keeps-aiming-through-a-gatepost-after-a-simplification)
records the exact poses and holds. The zero-ray control arrived in full.

#### Cost of checking the floor

The [single-map Solid check](../../../src/Trailblazer/Pathing/Graph/Traversal/NavigationVolumeAnchorEvaluator.Motion.cs)
reuses a positive visibility charge only for the same cell and graph
when the source grid stamp matches the captured world sequence.
Recheck the world and graph after the sweep. A short allowance still
goes to GridForge for its partial charge. [Boundary tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationInteriorMotionTests.cs)
cover masks, obstacles, publication, budgets and differing world identities.
The charge fits in the existing 48-byte mapping slot. Workspace, actor
and payload storage are unchanged.

Keep tracing out of timing. Pin CPU 6, disable tiering and concurrent GC,
verify loaded hashes, warm twice, alternate builds and reverse load and
case order. Over 12 pairs, median thread cycles through last arrival
changed by −0.55% / +0.37% for Immediate / Scheduled A* and +0.20% /
−0.34% for Flow with default forces. Zero-weight Immediate A* and Flow
saved 1.1% and 2.3%. Treat small differences as inconclusive. Identical
builds varied by up to 2.9% and reproduced an occasional 88 B difference
in the first 16 frames or setup. Frames 3–16 allocated 40,448 B in
both builds. Default Flow in those frames shifted from +0.7% to −1.8%
when the control order changed.

Repeat the [direct checks](#repeat-the-direct-checks) over ten pairs.
At interval 16, trips saved 1.9% in eight lanes and 1.3% in 64. With
every proposal vetoed and interval 1, warm frames saved 5.1% and 5.5%
respectively and allocated 0 B. Retain the bounded floor check. Revisit
route-wide evidence only if repeated full sweeps become a material cost.

### TRB-Benchmark-049 - Repeated spatial direct checks

[Restoring a direct leg](issue-evidence.md#cost-of-rechecking-a-spatial-direct-leg)
let walkers cross open cell faces. The short trip used 15% fewer cycles
against `1a22dcf3`, but the long trip used 17–21% more when each actor
traced a route previously covered by a shared guide. Forcing a recheck
after every veto cost 35 → 94 µs per walker.

On `2c0823d1`, count successful goal rays by exact directed foot and goal
under the same publication, world sequence, profile, policy, endpoint
rule and budget. With 64 walkers at interval 16, frames 1, 17, 33, 49
and 65 produced 320 checks. Eight repeated lanes gave 40 unique legs.
Separate lanes gave 320. Holding the walkers in eight lanes for 25 frames
at interval 1 gave just eight unique legs in 1,600 checks.

The [immediate workspace](../../../src/Trailblazer/Pathing/Search/Ray/NavigationDirectRayMemo.cs)
keeps the last 64 successful, cost-neutral Solid goal traces for one set
of matching rules. A hit still takes a graph lease and spends the original
work before any formation trace. A different foot, a changed publication
or an evicted entry requires a fresh trace. A working guide uses a stricter
start rule. Neither a formation offset nor the proposed step inherits
clearance. [Regression tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationDirectRayReuseTests.cs)
exercise those lookup boundaries.

#### Repeat the direct checks

Compare `2c0823d1` and this change in Windows x64 .NET 10 Release with
`UseLocalLsfStack=true` and that commit's sibling pins. Use the
[original gate profile](issue-evidence.md#cost-of-rechecking-a-spatial-direct-leg)
with radius ⅜, speed 4, 32 Hz and zero gravity. Submit ungrouped
Immediate A* orders to spatial Navigators with steering and motor, local
weights zero. Start at X 11¾, Z 2 + (actor index modulo lane count).
Keep Z constant to X 20. Set `ConfigurePathRechecks` to 1, 16 or 64.
Accept every step through arrival on frame 67, or veto every proposal
for 25 frames at interval 1 and 67 frames otherwise. Compare eight
and 64 lanes on the same 68-row map after 96 publication frames.

Pin the timing thread to CPU 6, disable tiering and concurrent GC, and
verify the loaded assembly hashes. Exclude setup and order submission.
Warm twice, alternate builds for five pairs, then reverse build and
case order for five more. Compare median paired thread cycles for the
whole trip or veto block, including first admission. Negative saves work.

| 64 walkers on 68 rows | Every frame | Every 16 | Every 64 |
| --- | ---: | ---: | ---: |
| Moving, eight lanes | −81.3% | −48.6% | −29.5% |
| Moving, 64 lanes | −0.5% | −1.0% | −1.2% |
| Veto, eight lanes | −96.2% | −69.0% | −45.8% |
| Veto, 64 lanes | −92.7% | −57.2% | −26.8% |

On the original 12-row map with eight lanes and 16 publication frames,
the interval-16 trip saved 49.4% overall, 83.6% on first admission and
79.9% on subsequent recheck frames. The 11-frame trip to X 13 saved
32.8%. With a veto every frame, frames 2–25 saved 96.3%. A single
held walker saved 93.9% on frames 2–129. Solo moving trips varied
by launch (−1.1% and +2.0% to X 20). Wall times varied with load.
Treat small differences on moving misses as inconclusive. A separate
trial extending cell lookup reuse to axis-aligned traces gave mixed
results and was dropped.

Pose and proposal hashes, direct frame counts and arrivals matched.
The [64-walker gate](2026-12-22-movement-groups-and-local-steering-plan.md#g5-replay-and-cost)
also matched byte for byte over 393,216 actor frames. Replay 384 frames
with standalone steering and Navigator, A* and Flow, Immediate and
Scheduled, default and zero local weights. All 64 arrived in every case
with no gatepost clips.

Both builds allocated 120 B on frame one, then 40,448 B for occupancy
over a moving group trip or 0 B across warm veto frames. Single-map
slots now omit the constant map ordinal, saving 8 B × 1,024. The new
table costs 5,312 B plus an 8 B workspace reference, saving **2,872 B**
per world overall. Alternating profiles or more than 64 distinct legs
can evict useful work. Reopen if that pattern dominates a real crowd.

### TRB-Benchmark-047 - Spatial step clearance

In [G5](2026-12-22-movement-groups-and-local-steering-plan.md#g5-replay-and-cost)
checking actual travel added 0.17–0.22 ms per frame for 64 default walkers
against `d5a230a3`. Forcing identical accepted steps cost 25–28% more cycles
with defaults and 77% more with zero weights. Frame bytes stayed flat.

**What can carry over?** An accepted stride normally ends where the next
one starts. Its sweep proves no distance ahead. Even a heading straight
at a waypoint doesn't prove a sweep from the current foot. A dodge, push
or clipped stride can change the line. Flow also has to keep the proposed
foot in the selected passage. Keep those checks and the same budgets.

Single-map Solid steps now share the direct ray's lookup of the open
surface component and node. Each hit requires the same store, published
version and exact voxel. Test the current body, policy, visibility,
shoulders and publication even on a hit. Never use an earlier movement
or passage result to authorize travel. Multi-map worlds still use a fresh lookup.
On rectangular ground the map builder already validates the extreme
prisms. Read each shoulder's physical and semantic state without building
its unused anchors.

The 1,024 entries store the representative index and version. A direct
ray reconstructs the component from the only map and medium. No slot
holds a map reference or needs clearing on publication. The
[construction test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationDirectRayMappingTests.cs)
measured 64 → 56 bytes per entry and 65,600 → 57,408 bytes per workspace
on .NET 10 x64. Reset and disposal still clear the table.

#### Cost by step

Repeat the [gate](2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
with 64 Immediate Navigators. For counters use all modules and group 5.
In frames 3–16 count each checked proposal, including retries. Count
lookup probes plus covered intervals in the movement ray. Separate the
A* continuation and Flow's additional passage probes from guide sampling.
In a separate run force the accepted step to +⅛ X.

| Ordinary acceptance | Interior steps / probes | Portal steps / probes | A* continuation probes | Flow passage probes | Straight prefixes |
| --- | ---: | ---: | ---: | ---: | ---: |
| A* defaults | 871 / 3,520 | 26 / 845 | 1,251 | — | 232 |
| A* zero weights | 896 / 3,392 | 0 / 0 | 0 | — | 672 |
| Flow defaults | 884 / 3,433 | 28 / 1,003 | — | 6,189 | 585 |
| Flow zero weights | 896 / 3,392 | 0 / 0 | — | 6,172 | 784 |

Count a strict prefix only when there is no bend, the raw XZ cross
product is zero and the dot product lies strictly between zero and
the squared target distance. Every such step in the table already used
the short proof. This is an upper bound on possible reuse. Forcing the
accepted position put 14 zero-weight A* prefixes across portals and
14 more outside the short proof. Collinearity alone would be unsafe.

Compare both proposal endpoints with every successful movement ray
from the preceding frame within frames 3–16, even across actors. Require
exact collinearity, containment and forward travel. Of 6,730 proposals
(ordinary and forced) none fit a previous stride. Only 35 proposals
fit a previous continuation, all A* with ordinary acceptance and default
weights. Recheck ownership, accepted pose and leg before considering
those as candidates. Both builds matched on all 8,192 actor samples,
8,019 crowd rays and 46,733 individual charges.

#### Two grids and a parked peer

Repeat the [second-grid gate](issue-evidence.md#trb-issue-181---a-second-grid-at-the-gate)
at 32 Hz, speed 12, recheck interval 64 and avoidance weight 2. On the
overlap both algorithms exhaust 128 probes during the first dodge
(34 lookups and 94 covered intervals). With 8,192 probes that sweep
finishes for 166. A* checks the turn back toward the waypoint for 285,
then retries straight for 8. Flow spends 1 rejecting the passage, 8 on
the straight retry and 1 admitting it. The totals remain 459 and 176.
Reusing the continuation cannot prevent this first hold.

Without the peer, the second A* step costs 4 on a single map and 8 on
the overlap. The Flow crossing costs 30 and 91 respectively, plus 3
passage probes in either case. All 224 disjoint and 64 overlapping
replays matched the baseline, including arrival and holds. In the
instrumented subset, all 123 ray results and 279 charges matched.

#### Matched timing

Compare `d5d89e92` with the same pinned siblings in source mode on
Windows x64, .NET 10 Release. Pin to CPU 6, disable tiering and concurrent
GC, alternate builds and reverse launch order. Check loaded DLL hashes
and pose checksums. Report median paired thread cycles separately from
wall time. For the [G5 comparison](2026-12-22-movement-groups-and-local-steering-plan.md#g5-replay-and-cost)
use group 7, steering and motor, frames 3–16 and two warmups per launch.

| Immediate, 64 actors | Cycles, 16 pairs | Repeat, 12 pairs | Identical baseline copies, 12 pairs |
| --- | ---: | ---: | ---: |
| A* defaults | −0.71% | −2.32% | +0.29% |
| A* zero weights | −2.89% | −1.63% | +1.31% |
| A* fixed +⅛ X, defaults | −1.67% | −2.30% | +0.24% |
| A* fixed +⅛ X, zero weights | −4.10% | −1.66% | +1.19% |
| A* ungrouped | −4.96% | −4.68% | +3.15% |
| Flow defaults | −1.92% | −0.96% | +0.08% |
| Flow zero weights | −4.24% | −5.10% | +1.55% |

All these blocks allocated 40,448 B, including occupancy crossings.
Wall time and the smallest cycle differences varied with launch order.
For a direct-ray control remove the wall, send each walker to X 16
in its own row, disable local forces and groups, reject every proposal
and recheck every frame. The first comparisons gave +0.36% and +1.76%
with opposite signs across launches. In 36 more pairs the difference
was −0.63% with 0 B allocated. No repeatable change. Keep
[repeated direct checks](../benchmark-signal-hardening-backlog.md#trb-benchmark-049---repeated-spatial-direct-checks)
separate.

Time all frames through the last arrival in ten pairs across two
launches. Both launch orders favored the change in every row.

| 64 walkers | Last frame | Baseline ms | Candidate ms | Cycles |
| --- | ---: | ---: | ---: | ---: |
| Immediate A* defaults | 158 | 358.19 | 349.56 | −1.73% |
| Scheduled A* defaults | 185 | 353.16 | 349.15 | −1.20% |
| Immediate Flow defaults | 156 | 380.50 | 375.42 | −1.49% |
| Scheduled Flow defaults | 231 | 441.96 | 433.16 | −1.24% |
| Immediate A* zero weights | 153 | 82.25 | 81.19 | −1.75% |
| Immediate Flow zero weights | 153 | 95.64 | 94.31 | −1.99% |

One zero-weight Flow sample allocated 88 B more in the first 16 frames.
Repeat that trip 12 times with two baseline copies. All three recorded
91,592 B through frame 16 on every run. Full-trip bytes varied between
runs but matched within each trio. The extra 88 B did not recur.

For the second-grid control, veto motion before the first or second
proposal without a peer. Use 128 probes on disjoint grids and 8,192
on the overlap. After 24 warm frames measure 14 pairs of 1,024 frames.
Each block allocated 0 B. On one map the A* step to the face used 4.8%
fewer cycles and the Flow crossing used 1.5% fewer. Flow crossings with
a disjoint or overlapping second map used 1.6% and 2.1% fewer cycles.
Wall times varied. Several two-map interior comparisons changed sign
with launch order. Keep the fresh multi-map lookup.

The 16 full replays cover both hosts, algorithms, acquisition modes and
weight sets. All 393,216 actor-frames matched the baseline after normalizing
line endings on Windows and Linux in Release and ReleaseLean, including
the [zero-step reporting difference](issue-evidence.md#crowd-recovery-and-cost).
All 64 walkers arrived in each run. No swept disc clipped a gatepost.

### TRB-Benchmark-041 - Verify a second formation leg

[TRB-Issue-175](../issue-tracker.md#trb-issue-175) needs separate proof
for a formation offset. Against `355d04bd` with GridForge `6f920cd`,
that correction alone added 96–97% to a clear check and 28–29% to a
blocked one. An EventPipe sample of the check loop placed 74% of samples
in ray expansion and 28% in capsule intervals, including nested calls.

- Trailblazer records candidate node hashes in one word during seeding.
  An absent bit skips portal geometry after edge evaluation and the
  work charge. Collisions still require the exact target lookup.
- GridForge skips a capsule interval solve for a level crossing with
  proven overlap. A level opening inherits the edge's overlap only when
  it covers that entire edge. The height check still applies. Separated
  axis projections can prove clearance before exact segment distance.
  The combined results below require both changes.

**Reproduction.** Use the [G1 pair](2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay)
with Immediate Flow, group 7, zero weights and register-first handoffs.
Use Release, Windows x64 .NET 10.0.16, pinned sources, CPU 6, tiering
and concurrent GC off. Alternate six process pairs and compare median
thread cycles per actor per frame across launch medians. Wall time was
noisy. The baseline aimed at an unsafe offset in the gate case.

For forced checks set `ConfigurePathRechecks(1)`. Hold the walkers at
(7, 5) and (9, 5) for clear slots at (15, 5) and (17, 5). For the gate
use the original starts, accept 16 frames and hold both at (8, 5).
Warm 12 frames, then measure six blocks of 32, discarding the first.
For moving controls use the clear pair. Accept every proposal, measuring
frames 3–49 in six fresh scenes and discarding the first scene.

| Workload | Standalone | Navigator |
| --- | ---: | ---: |
| Held, ungrouped | 711,124 → 340,560 | 737,868 → 335,602 |
| Held, clear offsets | 724,103 → 632,343 | 727,132 → 649,873 |
| Held, blocked offsets | 691,937 → 428,240 | 695,033 → 440,966 |
| Moving, 8-frame interval | 65,244 → 58,799 | 67,703 → 62,753 |
| Moving, default 16-frame interval | 36,645 → 33,419 | 38,382 → 36,877 |

Every held pair improved and allocated 0 B after warmup. Moving medians
improved with some mixed pairs. Both builds allocated 1,264 B per fresh
two-actor segment. A dense 64 × 64 open floor still saved 10–12% on clear
checks in three additional pairs. Compare the same scene and interval
when checking for recurrence.

### TRB-Benchmark-040 - Isolate repeated diagonal steering limits

[TRB-Issue-173](issue-evidence.md#trb-issue-173---spatial-acceleration-can-lose-its-bound-at-extreme-magnitudes)
made diagonal reversals more expensive than `e2010003` at 64 actors
(+7.3% walking, +10.6% capped flight). The maintainer accepted that
cost for exact bounds. The comparison below starts from the corrected
motor on `65493552`.

#### Where the two limits apply

[Flight](../../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Velocity.cs)
caps the requested horizontal speed in local space. Acceleration then
limits the change from committed velocity in world space. With a target
of (3, 0, 4), a horizontal cap of 3 trims the target on every step.
An acceleration allowance of 1 still has to constrain the reversal.
Using the smaller of the two limits would change motion, especially
with vertical input or a deflected previous step.

[SpatialMotion](../../../src/Trailblazer/Navigation/Motion/SpatialMotion.cs)
checks the exact squared length before scaling, certifies a ceiling
for the divisor and checks the rounded step again. FixedMathSharp
asks the JIT to inline `GetMagnitudeSquaredWords` into the shared
comparison. On this host that removed the remaining helper call.
The eight wide products, carry checks and comparison order remain.

Median ns per call in a separate diagnostic copy of the same methods.
Alternate input signs, using the previous accepted step for the reverse
delta. Warm once and time five batches of 65,536 calls in four processes
per build. Time scaling with the length already supplied. The last column
measures the whole limiter independently.

| Input | Exact check | Verify length | Scale and check | Whole limit |
| --- | ---: | ---: | ---: | ---: |
| Horizontal target | 19.5 → 15.4 | 57.6 → 52.8 | 55.4 → 52.5 | 129 → 119 |
| Acceleration alone | 19.5 → 15.5 | 65.8 → 60.6 | 69.9 → 66.6 | 154 → 144 |
| Acceleration after horizontal cap | 19.5 → 15.7 | 72.1 → 65.0 | 75.9 → 73.2 | 167 → 155 |

#### Reproduce complete motor frames

Windows x64, i7-9700K, .NET 10.0.16 Release. Use the Trailblazer
source pins at `65493552` with FixedMathSharp `64b1aba` before and
after the hint. Build with `dotnet build Trailblazer.slnx -c Release -p:UseLocalLsfStack=true -p:DisableTransitiveProjectReferences=true -m:1`.
Swap only FixedMathSharp.dll in a disposable public host. Disable tiering
and concurrent GC. Follow the Issue 173 setup above with both world
hooks, zero gravity, identity rotation and Fast 8 in each direction.
Prepare all motors and accept all travel before the late world hook.

- Reverse (3/8, 0, 1/2) each frame. Add Y = 1/4 for three axes.
  At 32 Hz choose horizontal speed 8 or 3 and acceleration 1,024
  or 32 to leave each limit slack or make it bind. Walk at acceleration 32.
- For steady flight hold the heading. For tiny limits use 1 Hz and
  one raw unit for each binding limit. For axial controls use Forward
  on ground or Up with a renewed ladder.
- Run eight pairs in AB, BA, BA, AB order twice on alternating CPUs
  6 and 7. Reverse scenario order on odd pairs. Warm two batches,
  then time seven batches of 16,384 actor steps per process and case.

Median ns per actor per frame and median paired change in thread
cycles at 64 actors. Every warm allocation count was 0 B.

| Reversing unless marked steady | One actor | 64 actors | Cycles |
| --- | ---: | ---: | ---: |
| Walk | 1,131 → 1,105 | 473 → 455 | −3.6% |
| Flight, neither binds | 926 → 916 | 298 → 290 | −2.7% |
| Horizontal only | 1,058 → 1,048 | 421 → 405 | −3.8% |
| Acceleration only | 1,086 → 1,071 | 447 → 428 | −4.1% |
| Both | 1,236 → 1,208 | 582 → 560 | −3.7% |
| Three axes, both | 1,251 → 1,240 | 616 → 601 | −1.4% |
| Steady, neither | 875 → 874 | 269 → 263 | −2.4% |
| Steady, horizontal | 1,027 → 1,030 | 421 → 417 | −2.2% |
| One raw, horizontal | 1,093 → 1,090 | 442 → 431 | −3.7% |
| One raw, acceleration | 1,099 → 1,085 | 456 → 438 | −3.3% |
| One raw, both | 1,066 → 1,074 | 432 → 424 | −2.0% |

#### Check the tradeoffs

Axial walking, within-budget reversals (acceleration 1,024), steady
walking and ladders initially moved +0.1%, +1.3%, +1.4% and +2.1%.
Reverse the launch order and repeat 12 pairs at 64 actors with 32,768
steps per sample. Those controls moved −0.7%, 0.0%, −0.3% and −0.7%.
Diagonal walking and capped flight improved in all 12 pairs (median
−3.1% and −4.3%). Three-axis flight with both limits saved 4.9%.
These results apply to this runtime configuration. With default tiering
the isolated vector benchmarks generated identical Tier 1 instructions.

Discarded an incremental build that reused a prototype for the
baseline. Checked the replacement binaries and JIT output. Forcing the
comparison itself inline as well saved about 9% in a capped-flight
pilot on the old FixedMathSharp pin. It more than doubled the cost of
general 3D comparisons in a larger mixed-vector caller. Keep the inner
hint only. Trailblazer-specific component bounds saved less in the
pilot and added branches to the motor.

Sampled endpoints, proposals and committed velocities matched.
A separate seed-40 check compared 26,880 walk and flight frames. Use
seven rotations, horizontal caps of 0, one raw unit, 3, 5 and 8, and
accelerations of 32 raw units, 32 and 1,024. Abort and retry every
proposal. Cycle through rejecting, halving, deflecting and accepting
travel. Raw proposals, retries, positions and committed velocities
matched throughout. The [top-down controls](#trb-benchmark-038---isolate-top-down-guided-step-cost)
also retained identical traces and 0 B warm. Guided cycle changes at
64 actors ranged from −0.2% to +0.5% across straight and bent routes
through Navigator2D and standalone peers.

### TRB-Benchmark-039 - Measure unrotated approaches with strafing disabled

[TRB-Issue-172](issue-evidence.md#trb-issue-172---zero-sideways-speed-leaves-a-spatial-traversal-open)
introduced waypoint projection for actors with locked axes. Against the fix
on `83d29d17`, six alternating pairs at 64 actors took walking from 468 to
315 ns and swimming from 521 to 367 ns per actor, 0 B warm. That prototype
also moved code into a helper. Ordinary walking used 1.03% more cycles.

#### Separate the two changes

Repeat on `e99fd0aa` with its pinned sibling sources. Inside
[ConstrainApproachAxes](../../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Traversal.cs),
a walker constructed its horizontal forward vector even at identity and a
swimmer normalized its right vector. Both projected the distance to the
waypoint and the proposed movement. At identity the locked axes already
coincide with world axes. Ignore X on both operands for zero strafe.
Ignore Z on both for a walker approaching a target behind it with reverse
disabled. This leaves actual momentum untouched.

Rotate four builds through all four launch positions. Median ns per actor
for five warm samples per launch at 64 actors.

| Approach | Original | Extract horizontal projection only | Identity shortcut only | Both |
| --- | ---: | ---: | ---: | ---: |
| Walk | 490 | 486 | 317 | 321 |
| Swim | 446 | 448 | 311 | 306 |
| Guided Navigator | 2,747 | 2,774 | 2,516 | 2,516 |
| Guided direct | 2,133 | 2,141 | 1,910 | 1,912 |

The shortcut accounts for the saving. Keep the helper to separate
horizontal locks from mode selection. Rotated actors still use the original
projection order. Discarded an initial comparison where incremental builds
reused the same DLL. Verified distinct binaries before measuring again.

#### Confirm complete frames

Windows x64, i7-9700K, .NET 10 Release, tiering and concurrent GC off.
Build with `dotnet build Trailblazer.slnx -c Release -p:UseLocalLsfStack=true`.
Use a disposable public host. Swap only Trailblazer.dll. Run eight
pairs in AB, BA, BA, AB order twice, alternating logical CPUs 6 and 7.
Include both world hooks at 32 Hz with gravity off. Prepare all actors,
then accept the proposed travel and commit all.

- For standalone motors use Fast forward movement on flat ground at 9
  units/s or Moderate swimming at 10 with no drag, buoyancy 1 and
  surface level 100. Set acceleration to 1,024 or 2,048 respectively.
  Target two units ahead, or (1, 0, 1) / 32 for a near correction.
  Warm 128 frames, discard one batch, time seven batches of 16,384
  actor steps. For mixed headings repeat identity, 90° yaw, 45° yaw
  and the quaternion (½, ½, ½, ½).
- For guidance use an immediate straight Solid A\* leg along +Z through
  three unit cells, lanes four units apart. Use identity facing, Fast
  at 4 units/s, acceleration 1,024, braking power 64 and zero waypoint
  tolerance. Compare Steering and Motor in Navigator with direct
  `NavSteering` and `NavMotor` passing `ApproachTarget`. Verify active
  guidance with a target, no pending transition and positive motion.
  Warm one round trip and time frames 3–14 on seven outbound legs.
  Exclude acquisition and returns.

Median ns per actor per frame, original → final. Cycle changes are
medians of paired changes at 64 actors. Warm allocations were 0 B.

| Workload | One actor | 64 actors | Cycles |
| --- | ---: | ---: | ---: |
| Walk | 1,161 → 967 | 486 → 309 | −36.7% |
| Swim | 1,126 → 930 | 449 → 303 | −32.5% |
| Near walk | 1,211 → 1,011 | 544 → 368 | −32.5% |
| Near swim | 1,157 → 978 | 486 → 339 | −30.3% |
| Guided Navigator | 4,192 → 3,804 | 2,755 → 2,521 | −8.4% |
| Guided direct | 3,296 → 2,883 | 2,103 → 1,893 | −9.8% |

Every 64-actor zero-strafe guided pair improved. Mixed walking and
swimming saved 7.0% and 6.0% of cycles. Quarter turns changed −1.3%
and −0.1%. With ordinary sideways limits (3 walking, 18 swimming,
4 guided), walking and swimming changed −0.8% and −1.0%. Ordinary
guided Navigator and direct controls varied in both directions at
−0.4% and +0.6%. One walker without a target used 1.23% more cycles.
Putting that control first for ten runs with eleven timed batches gave
+0.44% against +0.57% for an identical baseline copy, with both signs
in each series. No repeatable slowdown established.

Guided proposals and accepted poses matched. A separate direct comparison
used .NET 10 `Random(39)`, seven orientations including a one-raw X
perturbation, walking and swimming, sideways limits of 0, one raw unit
and 4, and reverse limits of 0 and 4. For each combination run 128 frames
with varying input, drift and near targets. Alternate zero and high
acceleration. Abort and retry each proposal, then reject, halve or
accept it in rotation. All 10,752 raw proposals, accepted positions,
committed velocities and swimming flags matched.

### TRB-Benchmark-038 - Isolate top-down guided step cost

The [T1 comparison](2026-12-22-configurable-trek-speeds-plan.md#t1-measurements)
at `2ecf78f1` found 102.75 µs guided versus 1.53 µs manual per actor,
or 6.58 versus 0.10 ms at 64 actors. Both allocated 0 B. A bend cost
about as much as a straight leg. The gap survived configurable speeds.

#### Where the frame went

In [PrepareGuidedCenter](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Steps.cs),
a live clearance check dominated. Three instrumented straight segments at
64 actors gave these median inclusive times in µs per actor per frame.
Nested measurements overlap.

| Operation | µs |
| --- | ---: |
| Read the current step | 0.37 |
| `ValidatePlanarMotion` | 95.83 |
| GridForge planar trace inside validation | 91.80 |
| Collect addresses / close the coverage union inside the trace | 4.52 / 85.44 |
| Strict overlap tests across collection and closure | 85.83 |
| Guide status after speed selection, averaged over all steps | 0.25 |
| Resolve the accepted cell / commit guidance | 1.06 / 0.33 |

Each 1,792-step segment ran 22,720 strict overlap checks. Even a short
sweep inside one cell tested surrounding gaps. GridForge now uses the
existing sweep bounds to settle clear misses and simple rectangular hits
before evaluating the full capsule. See GridForge `GF-Benchmark-017`.
Reusing a guide edge instead could miss a deflection or change which
addresses count against the budget. Trailblazer still checks the live
sweep, route validity and accepted result.

#### Reproduce the comparison

Use the sibling commits from Trailblazer `01cde272` and the
[T1 host](2026-12-22-configurable-trek-speeds-plan.md#t1-measurements).
Build with `dotnet build Trailblazer.slnx -c Release -p:UseLocalLsfStack=true`.
Exchange only GridForge `6ac3d326` and that revision with the two planar
tracer edits. This isolates geometry from the later MemoryPack and CI
pin updates. Run uninstrumented on Windows x64, i7-9700K, .NET 10.0.16,
tiering and concurrent GC off. Use four process pairs in AB, BA, BA, AB
order, alternating logical CPUs 6 and 7.

- At 32 Hz use a five-cell Solid A\* route on unit rectangular cells,
  straight or two steps then a right angle and two more. Space lanes four
  units apart. Use a ¼-radius top-down actor, maximum speed 4 and Fast,
  selecting Moderate on frame 3 and Stationary on frame 4. For manual
  straight travel use rightward input, zero on frame 1 and half on frame 11.
- Compare `Navigator2D` with Steering and Motor against direct
  `PlanarMovement.Simulate` and both late calls. Direct manual input uses
  the motor alone. Include both world hooks, prepare all actors, accept
  each target exactly and commit all. Exclude setup, acquisition and returns.
- Warm a round trip. Time outbound frames 3–30 on four more trips per
  process. Compare proposed and accepted centers through frame 30 during
  warmup and check each timed segment's boundary poses. All matched.

Median ns per actor per frame, original → optimized. All warm runs allocated 0 B.

| Route | One actor | 64 actors |
| --- | ---: | ---: |
| Straight, Navigator | 90,538 → 8,840 | 95,486 → 8,189 |
| Straight, direct | 88,312 → 8,630 | 92,297 → 7,832 |
| Bend, Navigator | 88,163 → 9,177 | 91,046 → 7,966 |
| Bend, direct | 87,656 → 8,642 | 91,338 → 8,106 |
| Manual, Navigator | 2,272 → 2,258 | 1,427 → 1,441 |
| Manual, direct | 942 → 938 | 214 → 228 |

At 64 actors each straight Navigator pair saved 90.5–91.3% of thread
cycles. The short direct manual control used 7.3% more cycles despite
skipping the trace. Repeat manual controls alone over eight balanced
pairs with 12 segments per sample, one warm sample and six measured.
Direct medians were 262 → 252 ns (−1.8% cycles, pairs −12.5% to +9.9%),
Navigator 1,720 → 1,716 ns (−0.2%). No consistent manual effect.

#### Confirm on the updated source stack

Repeat with MemoryPack 1.22.0, Chronicler `9cf9296f`, FixedMathSharp
`fb5f1646`, SwiftCollections `ca432c1d`, Gravitas `0915f871` and GridForge
`36e9500` with and without the sweep edits. The straight Navigator step
took 95,959 → 8,746 ns at one actor. At 64 actors it took 97,478 → 8,961 ns
each (6.24 → 0.57 ms per frame). All four pairs saved 90.8–91.1% of
thread cycles. Straight direct steps took 96,576 → 8,275 ns each. Bends
took 97,002 → 8,553 ns with Navigator and 97,263 → 8,354 ns directly.
The longer manual controls at 64 actors varied both ways again, +0.3%
cycles with Navigator and −0.2% directly. Warm allocations remained 0 B.
The recorded traces matched the earlier stack.

### TRB-Benchmark-032 - Isolate a paused spatial turn on one actor

#### Recheck the original signal

In [Phase 5C](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-5c-frame-costs)
one paused spatial actor took 1,165 → 1,203 ns per frame against
`d7d425fa`. Four 8,192-step pairs changed thread cycles by +2.1%, +1.9%,
+3.8% and +1.2%. At 64 actors the median was −0.5%. Poses matched and
warm steps allocated 0 B. Reversing process order at 16,384 steps gave
+0.3%, +4.8%, +0.3% and +15.2%. Identical builds gave +0.6% and −2.6%.
The final comparison changed sign with order.

Build each revision with the sibling pins from `872606bd`.

```powershell
dotnet build src/Trailblazer/Trailblazer.csproj -c Release -f net10.0 -p:UseLocalLsfStack=true
```

- Windows x64, i7-9700K, .NET 10.0.16. Pin each process to one CPU.
  Disable tiering and concurrent GC. Rotate four assembly contexts over
  eight launches, checking loaded paths and sibling hashes. Reverse case
  order between launches and sample order between passes. Check 128 warm
  frames, discard one batch and take six samples per launch. Report median
  elapsed ns per actor and median paired changes in thread cycles from
  per-launch medians.
- At 32 Hz use one or 64 spatial Navigators with all modules, no grid,
  flat ground, root `(0, 1, 2i)`, radius ½, height 2, foot offset 1,
  identity rotation, acceleration 1,024 and speed 8. Set interpolation to
  32 and `CanTurn = false`. Alternate Right and Left via
  `ApplyInputTrekRequest(facingDirection: ...)` without translation before
  each actor's `Simulate()`. Commit all actors with `LateSimulate()`
  (formerly `CommitFrameMotion()`). Include both context steps. Check
  every pose, zero velocity and empty turn queues.
- For spatial idle enable turning and omit orders. For paused top-down
  use a published solid layer, zero gravity, radius ¼ and speed 4. Alternate
  Right and Left with Forward and Back aim. Accept the target and check
  travel of ⅛ each step with unchanged angle.

At 16,384 actor steps per sample, `fd434ad8` against `d7d425fa` changed
one paused actor by **+0.04%** (−3.1% to +3.2%, identical copies −3.3%
to +2.2%). At 64 actors and 32,768 steps the change was **−0.61%**.
The original complete-frame slowdown did not repeat.
For the [Phase 8 controls](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-8-frame-costs)
compare `5fb71d10` with `c641f45d` at 8,192 steps for one actor and
16,384 for 64 actors.
Spatial idle changed −0.18% and −0.15%, paused top-down +2.46% and
+0.16%. All four changed sign across launches.

#### Separate facing from manual input

Against `d7d425fa`, `872606bd` changed paused frames by +0.52% at one
actor and +3.15% at 64. The latter fell to +1.16% on a 16,384-step
repeat. Even idle frames at 64 rose +3.50% and +2.21%. This comparison
spans changes to frame validation and controller composition.
[The mapped idle control](#trb-benchmark-036---isolate-spatial-frame-cost-at-64-actors)
used explicit pose acceptance and did not show the same increase.

Time just the alternating input calls without advancing the world,
using 16,384 calls per sample at both sizes.
Against `d7d425fa` the setter cost +10.96% at one actor and +8.36%
at 64 in Phase 5C, then +34.11% and +13.01% at `872606bd`.
Use separate diagnostic builds of the latter for 64 actors and
32,768 actor steps per sample. Change one thing per build.

| Diagnostic change | Paused frame cycles |
| --- | ---: |
| Omit facing from the stored request | +0.20% |
| Call `PrepareIdle` directly | −0.54% |
| Omit input validation | −0.53% |
| Omit frame capture and post-prepare validation | −0.54% |
| Omit the controller's commit check | −2.21% |
| Omit `StopMove()` on manual input | −7.45% |

At one actor and 16,384 steps, direct idle preparation changed cycles
by +0.11%, omitting the frame stamp by +0.29% and omitting the stop
by −0.76%. Each changed sign. These estimates include code layout.
Keep all three operations.
A paused turn already skips direction resolution. Frame checks reject
stale motion. Even an apparently idle steering session can own group
membership or an arrival policy. Preserve the virtual stop and callbacks.

In a separate pass, read cycles around all 64 inputs, then all prepares
and all commits. At 16,384 steps per sample, skipping writes to an empty
`PathQuery?` saved 41 cycles per input. Skipping writes to an empty
`NavigationTransitionInstruction?` saved 27. Together they saved 69,
and complete frames used 3.60% fewer cycles. Both are large value types.
Check `HasValue` at the two writes and leave release order intact.

#### Verify manual input and cancellation

Compare `872606bd` with the two checks, loading each build twice.
The table reports the first pair of copies across eight launches.
Use 16,384 steps at one actor and 32,768 at 64. Enable turning to
track the alternating direction. For the last two controls use 16,384
steps at 64. Send an empty manual request every frame, or submit a
prebuilt Solid A\* query one unit right for each actor and cancel it
with manual facing before acquisition. Check that no query survives.

| Workload | Actors | Before (ns) | After (ns) | Paired cycles |
| --- | ---: | ---: | ---: | ---: |
| Input call only | 1 | 51.9 | 33.2 | −34.94% |
| Paused frame | 1 | 1,137.7 | 1,128.7 | −0.97% |
| Tracking frame | 1 | 1,526.7 | 1,503.0 | −1.15% |
| Input call only | 64 | 51.7 | 34.8 | −32.66% |
| Paused frame | 64 | 543.0 | 526.5 | −3.37% |
| Tracking frame | 64 | 885.5 | 866.1 | −2.46% |
| Empty manual request | 64 | 550.4 | 535.1 | −3.25% |
| Cancel a fresh query | 64 | 673.5 | 657.2 | −1.92% |

Single-actor paused frames varied from −5.9% to +0.5% against duplicate
variation of −5.3% to +4.4%. The input saving is clear. The complete
single-actor gain is uncertain. At 64 actors the eight primary comparisons
saved 2.9% to 5.2% on paused frames, versus identical-build changes of
−2.2% to +1.8%. Comparing the second copies gave −0.46% at one actor
and −3.50% at 64 (−4.9% to −2.5%). All warm samples allocated **0 B**
and poses matched. The held-action test checks that the stop callback
runs once and sees both values cleared.

A final 64-actor repeat gave −3.46% paused and −0.13% idle against
`872606bd`. Against `d7d425fa` the same build was −1.65% paused but
+2.18% idle (about 8 ns per actor). On `872606bd` the two diagnostic
frame-check omissions above saved 1.39% and 2.15% separately on idle
frames. These costs overlap and cannot establish the source of the
historical difference. Keep the lifetime checks. If idle time becomes
material, compare mapped and unmapped actors on the same revision with
both acceptance paths before changing validation.

### TRB-Benchmark-037 - Isolate motorless spatial frame cost

#### Separate preparation from acceptance

The [quiet push control](#reproduce-the-retry) for #033 found that
`ea729a78` used 8.13% more thread cycles than `4a383fb8` (+4.3% to
+10.7% across eight launches, about 70 cycles per actor). At `c4baf9ea`
the increase was 8.81%. The [idle controller with a motor](#trb-benchmark-036---isolate-spatial-frame-cost-at-64-actors)
did not reproduce it.

Repeat that control and a stationary variant with 64 turning-only
Navigators. Call `Simulate()` with no order, no distance and no host
selector. Accept the proposed rotation and either the current position
or the alternating push without reporting collisions. Measure complete
frames. In a separate pass read thread cycles around all 64 prepares and
all 64 commits.

Build `4a383fb8`, `ea729a78` and `a65e2101` with the latter's pinned
siblings using the following command.

```powershell
dotnet build src/Trailblazer/Trailblazer.csproj -c Release -f net10.0 -p:UseLocalLsfStack=true
```

Use the Windows x64 .NET 10.0.16 setup from #033 with 256 warm
frames, one discarded batch and six samples of
32,768 actor steps. Rotate the builds and a duplicate of `4a383fb8`
over eight launches. Check assembly paths, sibling hashes, accepted poses
and completed frames.

Against `4a383fb8`, pushed frames at `ea729a78` used 8.70% more cycles.
Preparation added 70 cycles per actor and acceptance varied by +0.45%.
Stationary frames added 71 preparation cycles. The same pattern persisted
at `a65e2101` (+9.18% pushed, +9.48% stationary).

#### Identify the avoidable work

On `a65e2101`, substituting zero for the suggestion saved 5.30% of
pushed frame cycles. Removing checked addition alone saved 0.55%.
Removing both saved 6.15%. These diagnostic builds only ran with zero
travel and no selector. The suggestion already returned zero, but the
caller still prepared the foot position and approach argument and passed
the vectors into steering.

Skip that call for a zero budget. Keep the frame stamp, selector, checked
addition and virtual `AddLocomotionDisplacement` call. A selector can
supply real travel even when the suggestion is zero. An override can
observe a zero displacement. Planar `SampleStep` still needs to sample
guidance at zero distance. Spatial guidance already ran before this check.

#### Verify the zero-budget change

Rotate `a65e2101`, an identical copy, the change and `4a383fb8`. Median
elapsed times are ns per actor for the complete step. The last three
columns give paired thread cycle changes against `a65e2101`.

| Accepted motion | Before | After | Complete | Prepare | Commit |
| --- | ---: | ---: | ---: | ---: | ---: |
| Intermittent push | 259.3 | 246.6 | −5.31% | −21.94% | −0.04% |
| Stationary | 249.3 | 234.4 | −6.25% | −20.80% | +0.27% |

Pushed frames saved 3.0% to 6.4% across launches. Identical builds
varied from −1.1% to +2.0%. Also bypassing checked addition for zero
travel gave mixed gains in a separate comparison. Keep one overflow
check for every result.

The new frames still cost 2.90% and 2.54% more cycles respectively
than `4a383fb8`. That version skipped virtual displacement dispatch
without a selector. In a separate diagnostic run, keeping only the
frame stamp took 147 preparation cycles per actor. Adding the virtual
zero call took 156. These estimates include code layout effects.

For the following controls, rotate the change and two copies of
`a65e2101` through all six orders. Check poses, velocity and turn state.
Every timed sample allocated 0 B on the measured thread.

- At 64 actors, use ordinary `LateSimulate()` with no external push.
  An explicit zero budget saved 6.27% in complete frames. With no budget
  argument, passing zero through a selector saved 3.34%. Returning ¼ unit
  right instead saved 2.99%. With half-strength manual input and a ½-unit
  budget the change was −0.31%. A unit budget and selector halving the
  suggestion gave −1.12%. Both moving controls varied across launches.
- For 64 steering-only actors on separate straight A* legs, use six
  8,192-step samples. Advancing 1/65,536 unit per frame changed cycles
  by −0.24% and holding at zero by −0.62%. Both changed sign.
- For one turning-only actor, use six 16,384-step samples. Changes of
  −0.71% pushed and −1.30% stationary fell within duplicate variation.

### TRB-Benchmark-033 - Isolate repeated spatial collision vetoes

#### Reproduce the retry

[Phase 6](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-6-frame-costs)
retains a reported push so a stationary actor can turn as soon as the host
permits it. Against `fd434ad8`, the original 64-actor veto rose from 273
to 284 ns per actor per frame, about 0.73 µs per batch. Paired thread
cycles rose 4.0%, 5.4%, 4.8% and 4.0%. Identical builds varied from
−0.7% to +0.8%. Quiet and allowed controls changed +0.8% and +0.1%.
One actor varied from −0.8% to +4.9%.

Build with `dotnet build Trailblazer.slnx -c Release -p:UseLocalLsfStack=true`
using the CI sibling pins at `c4baf9ea`. Windows x64, .NET 10.0.16,
i7-9700K, tiering and concurrent GC off. Verify the loaded assembly paths
and matching sibling hashes in separate assembly load contexts.

- Use 64 flat-ground spatial Navigators at 32 Hz, radius ½, height 2,
  root offset 1, identity rotation, `NavigatorModules.Turning` only,
  `FaceMovement = false` and immediate turns. Space the feet two units
  apart along Z. Start with a −¼ X push and alternate signs every fourth
  frame. Hold position in between.
- Step the context, simulate all actors and commit all accepted positions
  with zero carry and the proposed rotation. Report collisions only on
  pushes, then finish the context late step. Quiet keeps the pushes but
  skips reports. Allow has no predicate. Veto uses
  `CanTurnOnCollision = static () => false`. No physics solver.
- Check every pose and pending turn over 256 warm frames. Discard one
  batch, reverse sample order on alternate passes and check end states
  and current-thread allocations. Take eight samples of 65,536 actor
  steps per case. Alternate cores 6 and 7. Rotate four builds over eight
  launches or use all six orders of two builds and a duplicate. Report
  median elapsed ns per actor and median paired change in thread cycles
  from the per-launch medians.

#### What the retries cost

Over 256 frames the veto ran 4,096 times before Phase 6 and 16,320 times
from Phase 6 onward. In the repeat, veto cycles rose 3.27% at Phase 6
(+1.9% to +4.6%). Quiet frames also became more expensive later.

| Spatial frame | Before (`fd434ad8`) | Phase 6 (`fb4dc169`) | `c4baf9ea` |
| --- | ---: | ---: | ---: |
| Quiet | 248.9 | 250.0 | 272.3 |
| Allow | 489.5 | 488.4 | 525.7 |
| Veto | 293.2 | 305.0 | 327.1 |

Run Phase 6, `4a383fb8`, `ea729a78` and `c4baf9ea` together with six
32,768-step samples. From `4a383fb8` to `ea729a78`, quiet, allow and veto
cycles rose 8.13%, 6.90% and 8.15%. The quiet increase persisted at
`c4baf9ea` (+8.81%). Track the motorless frame separately in
[TRB-Benchmark-037](../benchmark-signal-hardening-backlog.md#trb-benchmark-037---isolate-motorless-spatial-frame-cost).

On `c4baf9ea`, use diagnostic builds only on known qualifying pushes.
Removing the entire distance check reduced veto cycles by 9.49%.
Computing the minimum but replacing the length comparison with a check
for a negative minimum saved 5.36%. Replacing the always-false call with
a predicate presence check changed cycles by −0.03%. Quiet controls
changed −0.47% to +0.01%. These estimates include code layout effects.
A host's own callback work can still dominate.

#### Check the shared threshold

One component reaching the minimum proves admission. When all components
are smaller, keep the exact squared comparison. This shortcut alone saved
4.55% on vetoes but added 1.55% one raw unit below the minimum and 1.02%
on a qualifying diagonal. Reusing only the minimum saved 3.43% on vetoes.
Together the changes saved 8.81% across eight launches of six 32,768-step
samples. They also saved 1.96% just below the minimum and 2.13% and 3.08%
on XZ diagonals with each component at ¾ and ½ of the minimum.

For the longer six-launch comparison against `c4baf9ea`, deny only the
first attempt on selected pushes. Check counts outside timing. Each
released veto queued the turn on the first permitted stationary frame and
applied it on the next. The persistent veto never reached rotation work.

| Host policy | Calls / denials in 256 frames | Before (ns) | After (ns) | Paired cycles |
| --- | ---: | ---: | ---: | ---: |
| Quiet | — | 275.6 | 274.7 | +0.49% |
| Allow without callback | — | 520.9 | 519.1 | −1.04% |
| Always permit | 4,096 / 0 | 521.8 | 517.6 | −1.22% |
| Deny once every 16 pushes | 4,352 / 256 | 527.3 | 529.3 | −1.14% |
| Deny once every 4 pushes | 5,120 / 1,024 | 536.8 | 520.3 | −1.19% |
| Deny once per push | 8,192 / 4,096 | 541.8 | 523.9 | −2.61% |
| Always veto | 16,320 / 16,320 | 333.0 | 298.7 | −8.42% |

Persistent veto cycles fell 6.0% to 9.8% across launches. Duplicate
baselines varied from −1.4% to +1.6%. Quiet duplicates changed +0.47%.
Before the change the three partial veto rates cost +0.28%, +0.60% and
+2.83% relative to the same callback permitting every push. Small changes
can fall within noise. With one actor and six 16,384-step samples, the
persistent veto saved 2.49% (982.6 to 955.4 ns).

With six 32,768-step samples at 64 actors, alternating 32 and 64 Hz every
frame forced a threshold refresh and still saved 3.57% on vetoes.
Repeat the fixed 32 Hz push on a published planar layer with radius ¼.
Top-down and side-view veto cycles changed −3.17% and −2.49%. Both
changed sign across launches. Planar quiet, allow, diagonal and small
push controls also varied. No general planar speed claim.

Warm steps allocated 0 B throughout. The accepted cost is 8 bytes per
turning module on this runtime. Creating 16,384 standalone instances
after warmup measured 280 to 288 bytes each in 3D and 176 to 184 in 2D.
Changing radius invalidates the stored minimum. Each turn checks the
current rate and displacement, and asks the host again when eligible.

### TRB-Benchmark-036 - Isolate spatial frame cost at 64 actors

#### Original C6 signal

The [controller comparison](2026-12-22-controller-composition-and-actor-identity-plan.md#cost-comparison)
measured 64 actors against `4a383fb8`. Poses and proposals matched with
zero warm allocation.

- At 8,192 actor steps per sample, direct spatial travel with the approach
  point took +1.9%, +2.0%, +1.8% and +3.4% thread cycles. At 16,384 steps
  median elapsed was 2,732 ns per actor on the baseline, 2,780 without the
  point and 2,778 with it. At 32,768 steps the baseline to bounded change
  was -1.0%, +1.4%, +1.0% and +2.8%. Identical baseline runs differed
  by -2.7%, +1.8%, -1.7% and +0.6%.
- Idle spatial Navigators took 778 to 809 ns per actor at 8,192 steps,
  793 to 799 at 16,384 and 785 to 810 at 32,768. The longer runs gave
  mixed cycle deltas (-1.6% to +1.2%, then +0.3% to +6.2%).

#### Repeat the spatial comparison

Build `4a383fb8` (C1), `ea729a78` (C6) and `434aea1b` (after the
[alignment change](#trb-benchmark-034---isolate-spatial-alignment-cost))
with `dotnet build Trailblazer.slnx -c Release -p:UseLocalLsfStack=true`.
Use Windows x64, .NET 10.0.16 on an i7-9700K, tiering and concurrent GC
off. Verify loaded assembly paths and sibling DLL hashes. Pin each launch
to core 6 or 7.

- Interleave the three builds and a C1 duplicate in separate assembly
  contexts. Rotate load positions over eight launches. Reverse sample
  order on each pass. Compare per-launch medians, then take the median
  paired change in thread cycles.
- Use the [straight A* lanes](#reproduce-the-alignment-comparison) with
  all three peers. Preserve the original direct host's three conversions
  from Right to a rotation per step. Supply the sampled approach target
  or omit it on the same build. C1 only supports omission. For idle,
  call `Navigator.Simulate()` without orders and explicitly commit the
  unchanged pose with zero velocity.
- Warm 64 frames at 32 Hz. Discard one batch and take eight samples of
  16,384 actor steps. Include both world steps, all prepares and all
  commits. In a separate pass read thread cycles around each batch of
  64 prepares and 64 accepts. Replay the motor alone facing Right with
  or without the steady waypoint one unit ahead of the starting foot.

#### Where the frame time went

Median elapsed ns per actor for complete steps. The last column compares
the two direct calls on each build in paired cycles.

| Build | Idle Navigator | Direct without target | Direct with target | Target cost |
| --- | ---: | ---: | ---: | ---: |
| C1 | 876 | 3,060 | — | — |
| C1 duplicate | 862 | 3,049 | — | — |
| C6 | 867 | 3,062 | 3,094 | +1.34% |
| After alignment | 869 | 2,920 | 2,961 | +1.50% |

Idle cycles changed −0.60% at C6 and −0.65% after alignment. Identical
C1 copies ranged from −3.3% to +1.1%. Separate idle preparation and
acceptance changed 0.00% and −0.39% after alignment. Neither showed a
repeatable slowdown. Preserve the reset guards.

Direct travel with the target changed +0.08% at C6 (−1.8% to +6.3%)
and −3.94% after alignment (−5.6% to −2.3%) versus C1. On the latter
build, adding the target cost cycles in all eight pairs. Motor preparation
added 88 cycles per actor (+4.48%). Acceptance varied from −2.6% to
+4.6%. The motor checks whether controlled motion crosses the waypoint
plane before applying independent gravity, jump and platform motion.
This leg never reached the plane. Keep the check for short final steps.

A separate trial passed the 152-byte `TrekRequest` by readonly reference
at the internal motor boundary. Over six launches of six 16,384-step
samples the motor alone changed +0.06% without the point and −0.08% with it.
Bounded direct frames ranged from −6.6% to +9.0% and guided Navigators
from −21.1% to +32.1%. Keep the current signature.

#### Direct visibility and stuck recovery

Repeat the [#170 moving control](issue-evidence.md#trb-issue-170---blocked-direct-only-spatial-steering)
separately. C6 has the same runtime sources as the pre-fix `026e7d25`.
Request Immediate Flow with pathfinding disabled on a clear four-cell
strip. This uses direct rays without building a Flow field. Use speed
1/1024 and either the same stuck threshold or zero. Warm 128 frames,
discard one batch and take six 65,536-step samples with all six load
orders of C6, a C6 duplicate and `434aea1b`.

Count `CheckStuckStatus` in an untimed override. C6 skipped it on all
1,152 frames. The fix ran it every frame at either threshold. Zero skips
a comparison but still reads speed and resets the counters. With the
positive threshold, changing builds moved cycles by −0.44% at the default
16-frame interval and +1.38% at 256. Both changed sign across launches.
With zero, the changes were +0.90% and +2.36%. The latter was positive
in all six pairs, about 56 cycles per actor. Switching from zero to a
positive threshold on the same build gave mixed results at both intervals.

Skipping unused acceleration and speed reads for graph progress on direct
legs measured −0.15% at the default cadence with a positive threshold.
The identical control changed −0.11%. With zero at 256 frames, the change was
−1.18% versus −0.54% for identical copies. These six launches used six
32,768-step samples each. Keep the existing path.

#### Spreading the same number of rays

Changing the interval from 16 to 256 cut the number of periodic checks
from 64 to four per actor in 1,024 frames. At the positive threshold,
median time fell from 2,905 to 789 ns per actor. This delays visibility
updates. To test the same refresh rate, assign [stable phases](../../site/guides/NavSteering.md#periodic-line-of-sight-rechecks)
with `ConfigurePathRechecks(16, ordinal % 16)` and ordinals 0 through 63.

Time each complete 64-actor frame on `434aea1b`. Outside timing, compare
`CurrentQuery.Value.Start.Position` with the accepted foot at the last
successful ray. Warm 128 frames and discard a 1,024-frame block. Take four more
blocks in each of four launches, reversing order on each core.

| Schedule | Checks per frame | Range of per-launch median frame times |
| --- | ---: | ---: |
| No phase, between checks | 0 | 35–36 µs |
| No phase, recheck due | 64 | 1,844–1,999 µs |
| Stable phases | 4 | 152–157 µs |

Both schedules performed 4,096 checks per block. Mean frame time increased
slightly in each launch (165–185 µs to 170–190 µs). Phasing spreads periodic
work. Initial admission and recovery can still coincide. All timed cases
allocated 0 B on the measuring thread. Accepted positions and proposals
matched within each workflow.

### TRB-Benchmark-034 - Isolate spatial alignment cost

[Phase 7](2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-7-frame-costs)
measured 3,439 ns per actor without a selector and 3,609 ns with a 5°
check against `fb4dc169`. That added about 11 µs for 64 walkers and
increased thread cycles by 4.6%, 5.0%, 7.3% and 3.6% across four pairs.
The pass-through went from 3,429 to 3,420 ns and default travel from
3,444 to 3,420 ns. Warm frames allocated 0 B.

Both the selector and the controller's own turn evaluated the angle
between identical directions. Tracing the callback confirmed that
accepted forward and requested heading were exactly `Vector3d.Right`.

#### Reproduce the alignment comparison

Build `df8a9cef` and the change with
`dotnet build Trailblazer.slnx -c Release -p:UseLocalLsfStack=true`
and the CI sibling pins at that revision. Use Windows x64, .NET 10.0.16,
an i7-9700K, cores 6 and 7, tiering and concurrent GC off. Verify each
loaded assembly against its build. Use thread cycles for paired comparisons
and report elapsed time separately. Wall time varied under host load.

- Give each walker its own solid A* lane with one step right then one
  forward. Start facing right with all three modules. Supply flat ground,
  zero gravity and Fast at 1/4096 unit/s. At 32 Hz each accepted step
  advances X by 32,768 raw units and stays on the first leg.
- Bind `SelectGuidedRate` once. Compare no selector, a static pass-through,
  an instance callback checking for nonzero `Forward` and an instance
  returning the requested rate only when
  `NavTurning.IsAligned(Forward, heading, (Fixed64)5)`. Repeat with a
  quarter-length heading or add 1/16 forward to the selector input.
  Separately start facing forward and reject each proposed move and turn.
- Warm 128 frames. Include both context steps, all prepares and all commits.
  Check poses and proposals outside timing. Reverse case order between
  samples. Compare medians per launch, then take the median paired change.
- In a disposable driver load the baseline twice and the candidate once in
  separate assembly contexts. Run all six load orders across the two cores.
  Take eight samples of 8,192 actor steps at 64 actors. Use six samples at
  one actor. An eight-sample solo trial left the straight segment after
  65,536 steps and failed the progress check. Discard that trial.

#### What the angle check costs

A control normalizing and comparing both vectors took 38 ns. Computing
their cross product and its length instead took 93 ns. Even `Atan2(0, 1)`
and degree conversion took 26 ns. These are separate controls. An exact
match after zero and tolerance validation can bypass all of this work.

The first shortcut reduced the median 64-actor selector premium from
4.5% to 0.8% in cycles. Separate processes showed a 9.1% full-frame gain,
but leaving the candidate second in load order gave mixed results
(−8.2% to +2.3%). Rotating all three builds gave a 6.4% gain.
However, comparing opposite directions in isolation then cost 1.8% more
on X and 2.5% more on Z. Normalizing the two value parameters with
`NormalizeInPlace(out _)` removed that repeatable cost. Merely assigning
the normalized results to separate locals did not.

#### Final results

Median elapsed ns per actor and paired thread cycle change for complete
frames at 64 actors. Each row compares the same workload across builds.

| Workload | Baseline | Revised | Cycles |
| --- | ---: | ---: | ---: |
| No selector | 3,935 | 3,845 | −3.9% |
| Pass-through | 3,970 | 3,829 | −4.3% |
| Read forward | 4,000 | 3,806 | −4.2% |
| 5° check | 4,141 | 3,838 | −7.5% |
| 5° at quarter length | 4,217 | 4,052 | −2.8% |
| 5° with offset | 4,521 | 4,393 | −2.9% |
| Reject motion and turn | 3,388 | 3,353 | −0.3% |

Within each build, adding the 5° check to ordinary travel cost +4.1%
then +1.0% in cycles. The pass-through measured +0.2% then +0.9%.
Across builds the 5° frame improved in all six launches (−12.0% to
−4.0%). Identical baseline copies varied by −4.0% to +5.5%. One actor
also improved in all six launches with the check (median −7.6%).
Ordinary solo travel ranged from −11.4% to +3.8%. Treat the smaller
control differences as inconclusive.

For isolated 5° calls, warm 65,536 calls and take eight samples of
65,536 per launch. Comparing Right with itself fell from 120 to 15 ns
(−87.2% cycles). Opposite directions used 2.2% fewer cycles on X and
2.1% fewer on Z. A mixed sequence saved 7.0%. Hold Right as the first
input and cycle the second through Right, quarter-length Right, Right
with Z offsets of 1/16 then one raw unit, Forward, Left, one raw unit
of X and (1, 1, 1). All timed cases allocated 0 B on the calling thread.

Warm trajectories and sample-end poses and proposals matched. A separate
comparison of `IsAligned` and `NeedsTurn` matched in all 11,025 cases
(35 × 35 directions and nine tolerances). Start with zero, Right, Left,
Up and Forward. Append (a, a, a), (a, 0, 0) and (1, a, 0) for each raw
value of a in 1, 2, 64, 256, 65,536, 2³⁰, 2³², 2⁵⁵, `long.MaxValue`
and `long.MinValue`. Keep repeats. Check the default, 0°, 5°, 90°, 180°,
181°, the original angle and one raw unit on each side, clamping the
lower bound at zero.

### TRB-Benchmark-029 - Isolate top-down occupancy crossings

**Resolved 2026-12-19.** Crossing a cell costs more than moving the
same distance inside it. Ticket handoff accounts for most of that
difference. The original Phase 13 slowdown varied with CPU, batch
size and listener state. Keep the shared occupancy path.

#### Reproduce the crossing comparison

Use WSL Linux x64, .NET 10.0.7 Release and `UseLocalLsfStack=true` with
concurrent GC off. Match sibling DLLs across builds (Chronicler `c3158ce9`,
FixedMathSharp `5bd231eb`, GridForge `9c7c8035`, SwiftCollections `bf4613b9`).
Repeat the [Phase 13 driver](2026-12-16-dimensional-locomotion-parity-plan.md#phase-13-timing)
with `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 131072 TopCross`
and CPU 3. Alternate `32cd4900` and `3cbf2bd3` for 12 process pairs per CPU.

The original probe subscribed to `CommittedCellChanged`. Its earlier
isolated +1.0% (16/24 pairs slower) repeated at +1.0% (12/24).
Median paired changes went from +0.9% to −0.9% on CPU 2 and +1.4%
to +2.2% on CPU 3. The original mixed run gave +0.4%. [Phase 14](2026-12-16-dimensional-locomotion-parity-plan.md#phase-14-timing)
also saw slower stationary frames against an earlier baseline.

Add `4104cf11` and run all six revision orders per CPU. Rotate and
reverse case order. Use one context at 16 Hz with one or 64 distinct
Navigators sharing two adjacent solid cells. Request zero motion,
prepare all actors, then commit host-accepted centers in actor order.
Time complete frames including simulation and late simulation. Warm
4,096 frames and time 32,768 for one actor. Warm 128 and time 1,024
for 64. Repeat every case with and without a cell-entry counter.

- Hold X at 0 or alternate 0 and 1 in top-down and side-view modes.
- Match top-down travel at ±8 units/s. Alternate −¼ and ¼ within
  one cell or ¼ and ¾ across the boundary.
- Repeat the full top-down crossing with one parked occupant per cell
  so neither cell empties. Exclude those two actors from timing.

Check initial publication and 32 frames per measured actor. Require
accepted pose, velocity, address, medium, frame, exact ticket owner,
old-cell absence and event counts. Tickets must persist on a hold and
change on every crossing. Check removal at disposal. All 30,030 actor
samples matched across revisions and instrumented builds. Warmed
batches allocated 0 B on the measuring thread.

#### What a crossing costs

Median paired changes in whole-frame time per actor versus `32cd4900`.
Each pair uses the same CPU, round, actor count and listener setting.
Off / on refers to the cell listener. Develop includes later changes.

| Mode and motion | Actors | Phase 13 off / on | Develop off / on |
| --- | ---: | ---: | ---: |
| Top-down hold | 1 | −0.61% / −1.61% | −1.49% / −1.04% |
| Top-down cross | 1 | +3.07% / −0.08% | −0.35% / −3.10% |
| Top-down hold | 64 | +1.30% / +0.47% | +0.10% / −0.03% |
| Top-down cross | 64 | −0.09% / +1.17% | −1.58% / +0.34% |
| Side-view hold | 1 | +0.89% / +1.20% | −1.32% / −2.80% |
| Side-view cross | 1 | −0.34% / +0.99% | −3.49% / −2.69% |
| Side-view hold | 64 | −0.39% / −0.07% | −0.11% / +1.49% |
| Side-view cross | 64 | +1.55% / +1.70% | +0.43% / +1.67% |

At `4104cf11`, subtract the matched same-cell movement from each
half-step crossing. The median extra time per actor with the listener
off / on was **635.5 / 670.1 ns** for one actor and **420.6 / 417.4 ns** for
64. Keeping both cells populated saved 184 / 192 ns on a solo full
crossing. The change for 64 was mixed (−17 / +5 ns saved). Only the
last actor empties the source cell. Parking also changes slot reuse,
so this comparison alone cannot price empty-cell cleanup.

Run the solo top-down crossing alone without a listener for 65,536
frames. Phase 13 rose 1.99% and develop rose 2.39%, reversing the
small decrease on develop in the mixed run. Repeat the 64-actor batch
with just subscribed side-view crossings, unsubscribed top-down travel
within and across cells at half speed and subscribed full top-down
crossings. The two subscribed cases rose 1.83% / 1.49% at Phase 13
and 0.93% / 1.55% on develop. Even same-cell travel rose 1.65% on
develop. A small crowd cost remains plausible in both modes.

#### Separate ticket transfer from notification

In disposable builds, time `TryHandoff` or `Handoff` inside
`Navigator2D.PublishCell`. Separately time the entry comparison and
optional counter. Record an empty timestamp pair alongside them.
Exclude cell resolution and the assignment of `LastCommittedCell`
from both timers. Keep revision order and warmup, then run 16,384
frames for one actor and 512 for 64. Include top-down holds and full
crossings with both listener settings, half steps and parked controls
without listeners and subscribed side-view crossings. Verify parked
ticket ownership throughout. The timers change generated code.

Median paired differences in ns per actor per frame follow. For handoff,
subtract travel within one cell from the half-step crossing, both with
listeners off. For notification, subtract the unsubscribed full crossing
from the subscribed one.

| Work isolated | Actors | Before | Phase 13 | Develop |
| --- | ---: | ---: | ---: | ---: |
| Ticket handoff | 1 | 508.1 | 527.0 | 510.1 |
| Ticket handoff | 64 | 376.0 | 391.5 | 382.7 |
| Entry counter | 1 | 14.3 | 14.6 | 14.3 |
| Entry counter | 64 | 16.0 | 16.2 | 16.5 |

The 64-actor subscribed full crossing still showed a small handoff
increase against `32cd4900` in 10/12 pairs at both Phase 13 (+15.9 ns)
and develop (+13.7 ns). Side-view handoff also rose (+11.0 and +8.4 ns).
The timed top-down comparison and delivery block rose just 1.0 and
0.9 ns. Both modes use the same tracker. Unsubscribed entry comparison
measured about 3 ns above the empty timer control.

#### Test the failure warning separately

In a disposable copy of `4104cf11`, move only the warning at the end of
`Handoff` into a private static method taking the occupant and destination
index. Use the same driver binary and verify the same traces. The JIT
reported 1,876 bytes of code for `Handoff` instead of 2,769 on Linux x64.

Alternate builds for six pairs per CPU with the original batch sizes.
Mix top-down crossings with and without a listener, an unsubscribed
top-down hold and a subscribed side-view crossing. Subscribed top-down
crossings improved 1.46% for 64 actors but slowed 1.26% for one. In
isolation at 131,072 solo frames the candidate slowed all 12 pairs
(+4.93%). At 2,048 frames for 64 actors it slowed 7/12 (+1.33%) with
opposite CPU directions. Keep the existing method. A smaller compiled
method gave no consistent improvement in successful crossings.

### TRB-Benchmark-027 - Isolate movement notification cost

**Resolved 2026-12-19.** Most of the extra time for 64 side-view jumpers
remained after removing the listeners. Once a host reads `Events`,
`NavMotor2D.PublishMotion` continues to collect signals on every commit.
Dispatch costs concentrate on the three frames where control changes.
Keep lazy creation. Tracking subscriptions across every writable callback
would add complexity for actors that once had listeners and now have none.

#### Repeat the movement comparison

Use the [Phase 11 workloads](2026-12-16-dimensional-locomotion-parity-plan.md#phase-11-timing)
on WSL Linux x64, .NET 10.0.7 Release with `UseLocalLsfStack=true`,
concurrent GC off and identical sibling DLLs (Chronicler `c3158ce9`,
FixedMathSharp `5bd231eb`, GridForge `9c7c8035`, SwiftCollections `bf4613b9`).
Run the temporary driver with
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 2048 SideJump XYZWalk`
and repeat on CPU 3. Share one clock across 64 standalone motors. Warm
128 frames. For one motor, warm 4,096 and time 65,536 frames instead.
Time the whole batch from simulation through late simulation. In a
separate run, time each complete 64-actor frame by position in the cycle.

Build all motors before touching `Events`. Leave it untouched (`OBS=U`),
install then remove counters before warmup (empty, `OBS=E`), or keep
them installed (`OBS=L`). Count jump and fall starts and stops plus
landed falls. Check 32 frames per actor against the baseline before timing.

Use immediate Move and `.WithJump()` for SideJump. Press jump only at
frame 0 of each 16-frame cycle. Falling starts at 4. At 8, clip the
requested height of −9/64 to zero and expect jump stop then fall stop,
with no landed-fall callback. Check the 1/20 jump delay and 35/64 fall
height. That gives 32,768 callbacks in 384 transition frames per subscribed
2,048-frame batch. Walking advances 1/4 per frame without callbacks.
Proposed and accepted motion matched across builds and listener modes.
All warmed runs allocated 0 B on the measuring thread.

#### What changed with listeners

Balance eight fresh-process groups per CPU, alternating case order.
Compare untouched motors before and after Phase 11 (`dffdc37f` to
`cc1403d7`). For one actor, jumping and walking cost 16.6 and 44.9 ns
more per frame.
With 64 actors, jumping rose 9.5 ns and walking fell 8.1 ns per actor.
Subscribing the 64 jumpers added 17.9 ns at Phase 11, consistent with
the original 16 / 25 ns on CPUs 2 / 3.

At `1f9fcbc2`, values below are median paired differences in ns per
actor per frame over 16 pairs. Each comparison is independent, so the
columns need not add up. The repeat uses the identical untouched build.

| Workload | Empty vs untouched | Counters vs empty | Counters vs untouched | Untouched repeat |
| --- | ---: | ---: | ---: | ---: |
| One jumper | +0.1 | −10.5 | −3.6 | −9.3 |
| One walker | −4.7 | +2.2 | +1.6 | +2.4 |
| 64 jumpers | +15.6 | +2.8 | +17.4 | −0.4 |
| Jump transition frames | +19.2 | +6.6 | +24.6 | −3.7 |
| Other 13 jump frames | +4.4 | +2.4 | +8.9 | −2.0 |
| 64 walkers | +2.0 | +1.5 | +6.9 | −1.8 |

Both empty and subscribed jumps were slower in all 16 batch pairs
against untouched motors. Single-actor and walk differences were less
stable. Repeat with 4,096 frames per batch in one process per order,
discarding an initial untouched batch and using fresh motors for all
six listener orders on each CPU. Empty and subscribed jumps added
14.5 and 16.5 ns over untouched. Walks added 5.8 and 9.0 ns despite
zero callback invocations.

#### Separate collection from dispatch

In a disposable build of `1f9fcbc2`, run 64 jumpers for 4,096 frames
after each 128-frame warmup. Discard an initial untouched batch. Use two
switches in the same binary. With an empty container, skip the prior
control and mantle reads and `CollectNotifications`, then restore them,
then restore standalone `Dispatch`. Keep jump and fall snapshots, commit
and reentrancy checks throughout. Include untouched and subscribed
controls, rotating and reversing the five cases over ten orders per CPU.
Values are median paired differences in ns per actor per frame.

| Work restored | Whole batch | Transition frames | Other frames |
| --- | ---: | ---: | ---: |
| Collect signals | +14.2 | +12.1 | +11.5 |
| Dispatch to empty container | +3.5 | +14.1 | +0.5 |
| Run counters | −0.3 | +0.2 | −0.6 |

Collection increased batch time in 20/20 pairs. Empty dispatch added
time on transitions in 20/20 pairs. The switches change generated code,
so use these deltas to locate work. The small counter-only difference
varied across experiments. A future shortcut should preserve live
callback changes, delivery order and exception handling in both dimensions.

### TRB-Benchmark-025 - Isolate default swim frame time

**Resolved 2026-12-19.** Keep the current rate and speed calculations.
World-right input exposed a cost in directional speed selection. Both
shortcuts slowed the isolated tuned swim. These runs excluded the
[quarter-turn optimization](#trb-benchmark-024---check-swim-cost-at-a-quarter-turn).

The [Phase 9 mixed run](2026-12-16-dimensional-locomotion-parity-plan.md#phase-9-timing)
added 55 and 29 ns/frame to default spatial swimming on CPUs 2 and 3.
Tuned swimming stayed within 1.2% and top-down split by CPU. In isolation
across 12 pairs per CPU, spatial time fell 1.6–1.9% and top-down fell
1.0–3.6%. Ranges overlapped. [Phase 10](2026-12-16-dimensional-locomotion-parity-plan.md#phase-10-timing)
split the default spatial result and added 29 and 20 ns to tuned swimming.
Motion matched at 0 B.

#### Reproduce the rate controls

Use WSL Linux x64, .NET 10.0.7 Release and `UseLocalLsfStack=true`.
Match the sibling DLLs across builds (Chronicler `c3158ce9`,
FixedMathSharp `5bd231eb`, GridForge `9c7c8035`, SwiftCollections `bf4613b9`).
Disable concurrent GC and tiered compilation. Time one motor from
`Simulate` through `LateSimulate` with one timer around the batch.
Alternate build order across six process pairs per CPU. Run
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll` with the
arguments below and repeat on CPU 3.

- Spatial `131072 Pool`, then a fresh process with `131072 Air Pool PoolTuned`.
  Reverse the two pool cases on alternate blocks. At 32 Hz and gravity 8,
  warm 4,096 frames. Request Fast to world right at identity and hold
  swimmers at surface height zero. For `PoolTuned`, set Move fast and
  sideways speeds to 8, drag to zero, both swim speeds to 2 and water
  acceleration to 8.
- Planar `32768 Swim`, then `32768 Fly Swim`. Warm 512 eight-frame
  cycles at 16 Hz and gravity 16. Use side-view flight and top-down
  swimming with speed 4 and acceleration 256. Set top-down turn rate to
  4, drag to zero and buoyancy to one. Reverse half input every four
  frames and reject the second step of each four. Keep default Fast.
- Compare `83fadd76`, `e61ab2c9`, `dffdc37f` and `37a30bf6`. For a direct
  check on Phase 9 and `37a30bf6`, build disposable copies with only
  two substitutions. Pass one as the control multiplier in
  `GetLiquidHorizontalSpeed` and use `water.MaxSwimSpeed` directly in
  `NavMotor2D.PrepareWater`. Only Fast is equivalent in these controls.

All six builds matched across 512 spatial and 32 planar preflight frames,
including proposed and accepted motion. Warm movement allocated 0 B.
Times are pooled medians. Changes are median paired differences in
percent across both CPUs. Positive means slower.

#### Phase comparisons

| Whole frame | Phase 9 vs baseline | Phase 10 vs 9 |
| --- | ---: | ---: |
| Spatial alone | −0.6% | +1.5% |
| Spatial after flight | +1.7% | −0.9% |
| Tuned spatial after flight | −1.5% | +0.2% |
| Top-down alone | −0.3% | +1.8% |
| Top-down after flight | −0.2% | +1.2% |

The Phase 9 spatial increase appeared in 10 of 12 flight-first pairs
and only 3 of 12 in isolation. It was +1.0% immediately after flight
and +2.0% when tuned swimming ran between flight and default swimming.
Phase 10 changed contact history while keeping the swim-rate calculation.
Its top-down increase appeared in
11 of 12 isolated pairs and 10 of 12 flight-first pairs.

At `37a30bf6` isolated and flight-first top-down frames were 4.4% and
4.6% faster than before Phase 9. Spatial frames took 0.5% and 1.2% more.

#### Remove only rate selection

With Fast input, the x64 JIT code for Phase 9 and `37a30bf6` skipped
the reduced-rate helpers. The spatial motor supplied one and the planar
motor used maximum speed directly. Compare the regular build with its
Fast-only copy, measuring complete frames.

| Regular vs fixed Fast | Phase 9 | `37a30bf6` |
| --- | ---: | ---: |
| Spatial alone | +1.9% | +3.7% |
| Spatial after flight | +0.6% | +3.0% |
| Tuned spatial after flight | −1.4% | −3.1% |
| Top-down alone | −0.8% | −5.5% |
| Top-down after flight | 0.0% | −5.1% |

Switching only the Trailblazer DLL under the same driver confirmed the
opposing results. Fixed Fast saved 2.5% on `Pool` and cost 6.2% on
`Swim` (262,144 frames, six and five pairs per CPU respectively).

For a narrower test, commit a default swim, warm 4,096 calls to
`MaxHoritzontalSpeedInDirection` at Fast and sum 1,048,576 raw results
per process. Five pairs per CPU at unit right returned exactly one
and took 61.6 ns/call with rate selection and 61.4 ns with fixed Fast.
The speed query did not reproduce the whole-frame difference. The
direction of the change depends on the workload, so a single cost
per Fast selection cannot explain these results.

#### Separate drag from directional speed

On `37a30bf6`, run `131072 Pool DryDrag Side DryEqual Circle PoolTuned`
and reverse the order in half the processes. Starting from 924 ns/frame,
removing drag alone changed time by +0.7% and raising sideways speed
from 1 to 3/2 by −8.6%. Together they gave −7.8%. Full tuning gave
−7.3%. Each changes the accepted speed.

Instead, lower **forward** speed from 3/2 to 1 for `Circle`. Lateral
speed remains 1. Every recorded step matched `Pool` and both settled
at 15/512 units per frame. Time fell to 876 ns (−4.7%, 12/12 faster).
The same control saved 4.0% on Phase 9. Equal limits let
[the spatial motor](../../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Velocity.cs)
skip normalization and magnitude for unit horizontal input.

#### Test the sideways shortcut separately

In disposable copies of `37a30bf6`, extend the early return in
`GetEllipticalHorizontalSpeed` in two ways. First allow any normalized
horizontal projection with local Z zero. Then try only X equal to ±1
and Z zero before the circular check. Swap only the Trailblazer DLL.
Run each case alone in six pairs per CPU, 196,608 frames per process.

| Spatial frame | Normalized lateral | Exact ±1 |
| --- | ---: | ---: |
| Default | −5.2% | −4.7% |
| Tuned | +3.9% | +1.9% |
| Half input | +1.1% | −0.9% |
| Three-axis rotation | −0.3% | −0.7% |

Use default Move for half input and the (½, ½, ½, ½) rotation.
Both candidates improved all 12 default pairs. Tuned slowed in 11/12
and 12/12 respectively. The speed query alone improved 62% and 77%
for unit right. Mixed frames gave less consistent results. Run
`131072 Air Pool PoolTuned DryDrag Side Circle` in four pairs per CPU,
reversing the order in half. Tuned changed +1.1% and −1.0%.
The exact check also slowed angled swimming 4.7% in a mixed control
at 65,536 frames with rotation (0, ½, 0, 1).

All 2,944 preflight frames matched per candidate, including walking,
partial input and changing headings. All timed frames allocated 0 B.

### TRB-Benchmark-024 - Check swim cost at a quarter turn

**Resolved 2026-12-19.** The driver sets orientation directly on
`TrekRequest`. It never calls `NavTurning`. At 90° the same world-right
input becomes local forward, so the motor applies the forward swim
limit and transforms the velocity back to world space. The
[spatial motor](../../../src/Trailblazer/Navigation/Motor/Spatial/NavMotor.Velocity.cs)
keeps the general inverse. A faster yaw path imposed a repeatable cost
on a three-axis rotation. The precision tests remain for future attempts.

#### Match the swimmer

Use one spatial motor on the liquid surface at 32 Hz with gravity 8.
Set Move fast and sideways speed to 8 and ground acceleration to 1,024.
Leave Water and drag at defaults (forward 3/2, sideways 1, acceleration 5,
drag 1/16). Request fast swimming to world right. Accept each step at
surface height, updating origin and foot position. Time complete frames
from `Simulate` through `LateSimulate` in one batch.

On WSL Linux x64, .NET 10.0.7 Release, use the same local sibling DLLs
and concurrent GC off. Warm 64 cycles of 64 frames, then time 8,192 cycles
with a disposable driver. Run
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 8192 steady turned yaw change sweep`
and repeat on CPU 3. Alternate revision order and reverse case order
across six process pairs per CPU. Report pooled medians in ns/frame and
the median of paired percentage changes.

- Use identity, 180° and 90° yaw for the first three cases. The last two
  fixed quaternions are (0, 1, 0, 0) and (0, 1, 0, 1).
- Alternate 90° and 180° each frame for `change`. For `sweep` cycle through
  64 precomputed (0, (i − 32)/32, 0, 1) rotations starting at i = 0.

#### Separate orientation from speed selection

With default Water the [Phase 5 comparison](2026-12-16-dimensional-locomotion-parity-plan.md#phase-5-verification)
at 90° rose from 1,581 to 1,609 ns on CPU 2 and 1,554 to 1,586 on CPU 3.
Ranges overlapped, 180° split by CPU and identity improved 25–27%.
Motion matched at 0 B. Repeating `f41e972a` against
`716b3b4e` gave 1,371 to 1,420 ns at 90° (+3.0%, 11/12 slower).
Identity improved 26%, 180° rose 1.0%, alternating rose 0.5% and the
sweep fell 0.1%. Both changing cases split evenly.

In four pairs per CPU at 1,024 cycles, holding local forward fixed gave
1,381 to 1,095 ns facing forward with forward input and 1,375 to 1,409 ns
facing right with right input. Holding local right fixed gave the same
pattern, 1,256 to 968 ns at identity and 1,238 to 1,283 ns at 90° with
world-backward input. Only identity skipped both transforms.

After one committed swim frame, warm 4,096 calls to
`MaxHoritzontalSpeedInDirection` at Fast, then sum 1,048,576 raw results
per process. Five processes per CPU returned exactly 1 on X and 3/2 on Z.
X rose from 52 to 61 ns/call and Z from 166 to 178. On `b93d0cd2` they
took 62 and 168 ns. Speed selection costs more along Z, but its historical
increase on both axes explains only part of the quarter-turn difference.

#### Candidate and precision checks

An experimental [TrekRequest](../../../src/Trailblazer/Navigation/Motor/Trek/TrekRequest.cs)
helper used the transpose for pure yaw with an exact unit determinant.
Always transposing changed the raw X step from 4,027,624,016 to 4,027,624,017
at 1 Hz with rotation (0, 1, 0, 64) and water acceleration 32. Falling
back to the full inverse in rounded yaw cases slowed an isolated swim
at (0, ½, 0, 1) by 6.5% across ten pairs.

To reproduce, use the helper in horizontal steering and flight. For pure
yaw let a = M11 and b = M31. Set d = a² + b². When d differs from one,
compute r = 1/d once. Set M11 and M33 to a × r, M13 to b × r, M31 to
−M13 and M22 to d × r in the transpose. This preserves the rounding of
`Fixed3x3.Invert`. All nine entries matched across 131,241 inputs.
Sweep (0, i/32768, 0, 1) for i from
−65,536 to 65,536. Also try all Y/W pairs except (0, 0) from these raw values
with Q = 2³² and min/max the signed 64-bit limits.
`min, min+1, -2Q, -Q, -1, 0, 1, Q/2-1, Q/2, Q, 2Q, 2Q+1, max`.
Pitch and roll retain the general inverse.
The [swim tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/WaterEntry.Tests.cs)
compare displacement and committed velocity against the full inverse.

An earlier motor helper improved 90° by 15.5% but slowed isolated
unrotated right and forward input by 4.7% and 2.1%. The candidate skipped
ellipse scaling for normalized horizontal input with local Z zero.
Scaling cannot change that component. Keep the division for forward
travel. Passing the matrix by value also slowed two tilted walking
controls 4–5%. The final helper took the matrix by readonly reference and used
`AggressiveInlining`.

#### Candidate results

Against `b93d0cd2`, switch only the Trailblazer DLL in each driver.
Add `angled` with rotation (0, ½, 0, 1) to the 8,192-cycle comparison.

| Heading | Before (ns/frame) | Candidate | Paired change |
| --- | ---: | ---: | ---: |
| Identity | 891 | 843 | −5.6% |
| 180° | 1,249 | 1,054 | −16.5% |
| 90° | 1,392 | 1,217 | −12.7% |
| Alternating | 1,448 | 1,261 | −12.9% |
| Sweep | 1,696 | 1,535 | −9.3% |
| Angled | 1,498 | 1,347 | −9.6% |

Each yaw workload improved in all 12 pairs. Isolating the angled swim
at default Move gave −3.6% (1,415 to 1,364 ns, 262,144 frames per run,
five pairs per CPU). With four pairs per CPU at 2,048 cycles, swimming
forward at identity improved 3.6%, alternating ±90° improved 14.1% and
world-backward input at 90° improved 11.9%.

In five pairs per CPU with default Move and 98,304 timed frames, quarter
turns improved 9.5% swimming, 11.6% walking and 15.1% flying. Enable
flight in Gas and walk with an upward support normal on Solid. In four
pairs per CPU, two tilted walking controls changed by −6.2% and +0.4%.
Use (½, ½, 0, 1) and (0, ½, ½, 1) on flat ground at 32 Hz, Fast, gravity
8, 4,096 warm frames and 65,536 timed frames.

The three-axis rotation (½, ½, ½, ½) also maps local forward to world
right, but uses the full inverse. Swimming rose 3.1% in four pairs per
CPU at 2,048 cycles and walking rose 0.7% in the mixed run. Isolated
runs at 262,144 frames per process confirmed a cost on both CPUs.

| Three-axis control | Before (ns/frame) | Candidate | Paired change | Slower pairs |
| --- | ---: | ---: | ---: | ---: |
| Swim | 1,290 | 1,361 | +4.7% | 12/12 |
| Walk | 1,403 | 1,435 | +2.8% | 11/12 |

Across four drivers, 2,560 preflight frames matched exactly, including
128 yaw samples (0, i/64, 0, 1) at 1 Hz. Compare raw requested steps and
committed velocities, accepted swim positions, liquid state and breach
counts. All timed movement allocated 0 B. These are single-actor motor
measurements. They exclude pathfinding and host collision resolution.

### TRB-Benchmark-021 - Isolate tuned side-view Jump time

**Resolved 2026-12-19.** A tuned jump with no horizontal input still paid
for gradual Move on every frame. The same work appeared on a short jump
when gradual Move was enabled. This cost predates shared world forces.

#### Reproduce the comparison

Run the [three jump profiles](#matching-the-arc) on WSL Linux x64 with
.NET 10.0.7 Release, `UseLocalLsfStack=true` and concurrent GC off. Use
the same sibling builds for every revision. Warm 128 cycles of 32 frames
at 16 Hz and gravity 16. Use a single timer around complete cycles,
including one simulation and late simulation per frame for the whole
group. Give each actor its own modules. Reverse case order and alternate
revisions on CPUs 2 and 3.

- Use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 4096 settings match tuned`
  for one actor. Use 256 cycles for 64 actors (524,288 actor-frames).
- In a separate pass, time launch, airborne motion, landing and grounded
  idle in four contiguous blocks per cycle. For tuned Jump these are
  indices 0, 1–14, 15 and 16–31. Include cooldown in the idle measurement.
- Compare uncapped fall with a limit of 53. Set it on Fall in `3233abff`
  and on the world from Phase 2 onward. This switches between checked
  gravity integration and saturating integration with a clamp. Neither
  hits the limit. Keep the peak at 26/16 and clip the requested −2/16
  landing to the floor at zero.

#### Historical results

The [Phase 2 comparison](2026-12-16-dimensional-locomotion-parity-plan.md#full-frame-comparison)
saw a single tuned actor slow by 0.4% and 4.0% across CPUs. Repeating
`3233abff` against `35deb45c` in eight pairs per CPU gave 962 to 955 ns
per actor per frame (−0.7% paired). Settings and matched impulse changed
by +0.1% and +0.2%. With 64 actors the increases spanned all three cases.
Settings rose 1.7%, matched impulse 2.9% and tuned 1.9% (289 to 296 ns,
15/16 pairs slower).

In four pairs per CPU the tuned crowd rose from 304 to 311 ns airborne
and 264 to 268 ns grounded. Switching only the cap within Phase 2 changed
airborne time by −0.4% paired and idle by +0.1%. Both revisions already
used checked arithmetic for uncapped gravity. The small historical
difference could not be isolated to that operation. With a single timer
around the entire Phase 2 cycle, capped and uncapped both took 295 ns.

#### Isolating gradual Move

On `9d88ee80`, four processes per CPU with 64 actors gave 297 ns tuned
and 295 ns capped. Keeping the same held jump and removing only
`WithMove()` brought the uncapped cost to 226 ns. Conversely, enabling
gradual Move on the matched impulse raised it from 207 to 276 ns.
The tuned difference appeared both airborne (319 vs 249 ns) and at
rest (262 vs 193 ns). Enabling gradual Move also raised the same tuned
cost by 31% on each historical revision. No voluntary displacement was
requested.

[Planar Move](../../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Move.cs)
now skips speed selection, vector bounds and acceleration when there is
no Move request and no voluntary velocity. A guide keeps its certified
step. A released input still brakes, and explicit stops retain their
Navigator semantics. An earlier check for zero input and velocity
slowed some moving controls by 1–2%. The final check tests for omitted
input first.

[Jump](../../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.Jump.cs)
also skips horizontal travel and clipping calculations when the impulse
has no X component, independently of voluntary motion and carry.
Against the Move change alone, five pairs per CPU saved another 1.6%
on 64 tuned jumps and 1.8% while moving. The
[braking and jump tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DJump.Tests.cs)
cover a released input through takeoff, the full held arc and clipping
of directed impulses.

#### Results against `9d88ee80`

Pooled medians in ns per actor per frame. Changes are medians of paired
percentages across six process pairs per CPU. Both tuned cases improved
in every pair for each actor count.

| Workload | One actor before → after | Paired | 64 actors before → after | Paired |
| --- | ---: | ---: | ---: | ---: |
| Settings | 833.0 → 840.3 | +0.1% | 189.0 → 189.9 | +0.6% |
| Matched impulse | 849.8 → 849.8 | +0.2% | 207.4 → 201.7 | −1.8% |
| Tuned hold | 959.0 → 881.8 | −7.9% | 294.5 → 226.7 | −22.8% |
| Tuned hold, cap 53 | 962.2 → 884.9 | −7.7% | 293.2 → 227.0 | −22.8% |

Four instrumented pairs per CPU showed savings both airborne and
grounded. Uncapped airborne and idle steps went from 1,011 / 898 to
924 / 851 ns for one actor and from 315 / 258 to 246 / 196 ns for 64.

For the moving controls use 64 actors, speed 4 and acceleration and
braking 16. Reverse X every 16 frames. For braking, omit input during
the last eight of each 16. Across four pairs per CPU, side-view and
top-down walking changed +0.2% and +0.3%, braking −3.1% and −4.0%,
and idle −21.5% and −23.5%. A held jump while moving saved 1.8%.

The settings-only crowd was slower in 11/12 mixed pairs. Running only
`settings` for 768 cycles per process and eight pairs per CPU split
evenly (−0.1% paired). The JIT listing for that run's workload showed
none of the three changed methods executing. Repeating just side-view
and top-down walking for 384 cycles and six pairs per CPU gave 0.0%
and −0.4% paired. Neither control showed a consistent slowdown.

All timed loops allocated **0 B** after warmup. All 49,472 before/after
trace rows matched, including both cap settings and two cycles of each
moving control. The host still receives the same requested and accepted
positions, velocities and grounding.

### TRB-Benchmark-030 - Isolate top-down swim time for 64 actors

**Resolved 2026-12-19.** [Phase 14](2026-12-16-dimensional-locomotion-parity-plan.md#phase-14-timing)
measured 331 to 353 ns per actor per frame in a mixed run. With swimming
alone, switching rose from 338 to 349 ns (15/16 pairs slower) and steady
swimming from 365 to 373 ns. The original switch cost about 0.7 µs more
per 64-actor frame. This occurred without a subscription or access to
`Events`. The actor stays wet through every switch.

#### Reproduce the surface loop

Use a temporary .NET 10 Release driver on WSL Linux x64 (runtime 10.0.7)
with `UseLocalLsfStack=true`. Compare `ee7485c5` (Phase 8), `4a6f5752`
(before tuning) and the change here. Sibling binaries matched byte for
byte. The [swim-and-coast test](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DWater.Tests.cs)
shows the 16-frame cycle. Create one context at 16 Hz and one or 64
standalone top-down motors, each with its own Water module. Use speed 4,
acceleration 256, drag 0 and buoyancy 1. Commit the requested pose with
`NotApplicable` support and `NavigationWaterContact2D.TopDown()` every step.

- In `Pool`, swim along X and reverse every eight frames. In `PoolFlip`,
  replace the last four requests of each eight with a default request.
  An explicit zero swim direction would keep swim control active.
- Warm 128 frames. Time the entire batch, including one `Simulate` and
  one `LateSimulate` per frame. Use
  `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 4096 Pool PoolFlip`.
  For one actor use 131072 frames. Alternate revision order and reverse
  case order across eight process pairs each on CPUs 2 and 3.

#### What changed the cost

Replaying Phase 8 against the untuned build reproduced the 64-actor
increase. Steady swimming rose from 366 to 380 ns and switching from
343 to 356 ns. One actor also slowed, from 1,040 to 1,073 ns steady and
1,056 to 1,076 ns switching. Four diagnostic pairs per CPU helped
separate the work.

- Omitting history publication in a disposable surface-only build gave
  mixed results across cases. Replacing the entire water sample update
  with just wet, swimming and velocity writes reduced switching by 5.3%
  paired. This also bypassed validation and exposure. Keep both checks.
- The JIT passed a large optional support witness to the
  [condition constructor](../../../src/Trailblazer/Navigation/Motor/Trek/TrekCondition2D.cs)
  even on top-down steps. Inlining and validating the stored witness
  directly removed that call in the measured loop. In a six-pair-per-CPU
  repeat this change alone reduced switching by 2.6% paired. Adding the
  [shared surface check](../../../src/Trailblazer/Navigation/Motor/Locomotion/Water/WaterControl.cs)
  brought the combined reduction to 3.7%. The timer change alone was
  inconclusive. It preserves the spatial rule that only diving or
  outstanding exposure needs the clock.
- In a separate 64-actor control, switching with untouched `Events`,
  an accessed empty container and start/stop counters took 349.5 / 366.2 /
  366.5 ns before and 344.2 / 351.0 / 358.5 ns after. Each actor with
  counters reported two starts and two stops per cycle. Side-view walk
  and jump controls went from 336 / 289 to 319 / 280 ns. No dispatch
  changes were needed.

#### Verification

Pooled median ns per actor per frame. Percentages are medians of paired
changes against `4a6f5752`. Compare within a run because host load varies.

| Actors | Workload | Before | After | Paired change | Faster pairs |
| ---: | --- | ---: | ---: | ---: | ---: |
| 1 | Steady | 1,040 | 1,010 | −2.5% | 12/16 |
| 1 | Switch | 1,030 | 988 | −4.3% | 12/16 |
| 64 | Steady | 374 | 361 | −2.9% | 16/16 |
| 64 | Switch | 349 | 341 | −1.6% | 12/16 |

All timed loops allocated **0 B** after warmup. Across both sizes the
32-frame traces matched all 8,320 rows for the two swim cases and both
side-view controls, including targets, poses, velocities, grounding and
swimming. A separate 64-actor comparison against Phase 8 still showed
354 to 357 ns steady (+0.6% paired) and 330 to 339 ns switching (+2.0%,
11/16 slower). Retain full contact history and exposure rules. A missing
sample preserves elapsed time and confirmed dry contact clears it.

### TRB-Benchmark-017 - Settings-only Jump cost

**Resolved 2026-12-17.** The [ownership change](2026-12-07-planar-locomotion-profiles-plan.md#3-move-jump-and-fall)
did not consistently slow settings-only Jump. Later revisions spent more time
preparing airborne steps in **both** profiles. A separate cost in
[NavMotor2D](../../../src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.SideView.cs)
predates ownership. Without vertical carry, the motor subtracted zero and
repeated the same checked multiplication it had just used for world velocity.
It now reuses that result. A rising or descending carrier still requires
subtracting its displacement **before** scaling and clamping.

#### Matching the arc

Run a standalone side-view motor at 16 Hz, gravity 16, zero horizontal motion,
with one press every 32 frames. Between `Simulate` and `LateSimulate`, prepare
motion and commit positive targets unsupported, otherwise commit a floor at
zero. Compare three profiles.

- Settings alone use speed 4. Gravity applies on launch.
- Keep immediate Move and use speed 3 with `WithJump(new JumpLocomotion2D(default, default, default))`.
  The grounded impulse skips gravity on launch. Both profiles reach speed 3
  and heights of 3, 5, 6, 6, 5, 3 and 0 sixteenths. Separate launch (index 0),
  airborne steps (1–5), landing (6) and grounded idle (7–31).
- The original tuned control uses gradual `WithMove()`, speed 4, Jump
  parameters (1, ½, 0) and hold on steps 1–4. It peaks at 26/16 and lands
  on step 15, so its full cycle spends much more time airborne.

Use Ubuntu 24.04 under WSL, i7-9700K, .NET 10.0.7 Release, `UseLocalLsfStack=true`
and the sibling pins from `692b369` for every revision. Run a disposable
console with concurrent GC off and `DOTNET_TieredCompilation=0`, pinned via
`taskset -c 2` or `taskset -c 3`. Alternate revision and profile order.
All pairs below give **CPU 2 / CPU 3**, median of process means in ns per
actor per frame. Each measured loop allocated 0 B after warmup. Raw requested
and accepted heights, velocity and grounding matched across revisions and
between the two equal arcs. Check peak and final grounded rest each run.

Warm 4,096 frames, measure 65,536 in each of six processes per revision per CPU.
Time full cycles in one batch, then time the phases separately. In another
run bracket preparation and host result construction plus commit with
`Stopwatch.GetTimestamp()`. Stage costs include instrumentation.

| Revision | Settings full cycle | Settings air | Settings idle | Air prepare, settings | Air prepare, matched impulse |
| --- | ---: | ---: | ---: | ---: | ---: |
| `1dd3084` before ownership | 899 / 898 | 920 / 922 | 884 / 881 | 150 / 151 | 166 / 169 |
| `6c796e3` ownership | 883 / 872 | 926 / 915 | 882 / 882 | 149 / 150 | 173 / 171 |
| `f566141` module integration | 885 / 886 | 941 / 934 | 878 / 878 | 166 / 174 | 197 / 190 |
| `692b369` baseline | 915 / 900 | 956 / 959 | 867 / 878 | 171 / 173 | 192 / 193 |

At baseline, matched impulse took 995 / 981 airborne and 922 / 905 idle.
World ticks alone cost about 700 ns in the instrumented single-actor case.
Checking input before support and reading only the needed settings during
preparation gave mixed results. We kept the existing preparation order.

#### Reusing vertical speed

Against `692b369`, six processes per CPU showed settings-only result
construction and commit falling from 125 / 125 to 116 / 115. Use eight
processes per revision per CPU for the longer comparisons below.
Over 262,144 complete single-actor frames the settings medians were mixed
(884 → 883 and 882 → 889). To amortize world ticks, prepare all 64 motors
then commit all 64 on one clock. Warm four cycles, then measure 128 cycles.
Repeat with the opposite starting order and 256 cycles (524,288 actor-frames).
Time the entire batch including peak checks and bracket the two motor loops.

| 64 motors | Baseline full frame | Revised full frame | Baseline commit | Revised commit |
| --- | ---: | ---: | ---: | ---: |
| Settings, 128 cycles | 207.2 / 209.7 | 203.6 / 198.1 | 95.6 / 97.0 | 88.7 / 87.0 |
| Settings, 256 cycles | 208.0 / 206.9 | 199.6 / 198.1 | 96.3 / 95.2 | 87.5 / 87.2 |
| Matched impulse, 256 cycles | 234.1 / 229.1 | 224.6 / 221.8 | 112.1 / 109.8 | 104.4 / 103.0 |
| Original tuned, 256 cycles | 326.4 / 319.9 | 313.1 / 313.4 | 113.4 / 110.8 | 103.4 / 103.3 |

The longer settings run saved about 4% per motor. Repeating 256 cycles
with only a batch timer and peak checks confined to warmup gave 212.0 → 204.3
and 209.7 → 203.9 (**3.6% and 2.8%**). With no jump requests, 64 idle
motors went from 206.1 → 198.3 and 207.1 → 199.7.

For a single motor the timed idle segment rose from 865 → 875 and 866 → 880.
Even with no presses, that segment rose while the complete 262,144-frame
idle batch fell from 895.2 → 882.5 and 895.0 → 877.3. Process ranges overlap.
Limit the performance claim to the synchronized crowd.

[Clipped launch tests](../../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotor2DPlatform.Tests.cs)
check world velocity and next-frame ascent with zero, rising and descending carry.

#### Earlier signal

The original 876 → 917 ns/frame used 4,096 warmup and 32,768 timed frames,
tiering off. Six alternating processes per CPU across the first three revisions
gave 878 → 956 → 904 on CPU 2 and 867 → 865 → 961 on CPU 3.
Against `f566141`, hardening measured 890 → 900 and 922 → 912.
Reversing order at 262,144 frames gave 949 → 969 and 917 → 936.
Alternating both orders across 16 processes per revision per CPU gave
930 → 919 and 920 → 915. The longer tuned control gave 1,029 → 1,019
and 990 → 997. Peak and rest checks passed with 0 B after warmup.

### TRB-Benchmark-020 - Profile the two forward scans in cold Flow

**Resolved 2026-12-17.** The [019 investigation](#trb-benchmark-019---cold-flow-preflight-rejects-the-evaluated-edge-count)
found two forward scans of 299,996 edges each in the 100K corridor. On a
native-only row, [Flow](../../../src/Trailblazer/Pathing/Graph/Surface/NavigationIncomingSurfaceEdgeEnumerator.cs)
now reverses the direction and counts earlier present neighbors to recover
the edge and its ordinal. This takes at most three slot checks on a rectangle
or five on a hex grid. [Native enumeration](../../../src/Trailblazer/Pathing/Graph/Surface/NavigationNativeSurfaceEdgeEnumerator.cs)
shares the slot check and skips prism construction. An incident connection
or active seam still requires the ordered merge, including lookahead.

Agent traversal must still visit authored neighbors, even absent ones,
to preserve dependency pages, costs and tie order. In an instrumented
baseline, identifying edges took about 8.9 ms on the 10K corridor and
9.9 ms on the filtered map. Traversal and evaluation took 33.1 and 37.4 ms.
On the filtered map it charged **37,940** probes against **34,916** for
identity. Doubling either count would change budgets.

| Cold integration | Baseline ms | Revised ms | Bytes per run, both | Edge evaluations, both |
| --- | ---: | ---: | ---: | ---: |
| 10,000 × 1 open | 105.85 | 85.35 | 769,616 | 79,990 |
| 64 × 64 filtered | 81.30 | 63.35 | 276,792 | 86,952 |

- Compared `2a60ca4` with the revision on Ubuntu 24.04 under WSL, .NET 10.0.7
  Release, local sources, CPU 2, tiering off. Repeated baseline, revised,
  revised, baseline three times without instrumentation. Each process ran
  setup, a cost check and three warmups before timing twelve integrations.
  The table reports medians of six process means. Ranges were 104.19–106.67
  vs 84.88–87.15 ms and 80.70–82.14 vs 62.86–66.89 ms.
- Use [ColdReverseIntegration](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationFlowFieldBenchmarks.cs)
  with a published map and reused workspace. For the branching control, use
  opposite corners and require Jump at `x % 4 == 1 && z % 2 == 1`. Keep the
  default agent, allow 136 edge evaluations per cell and replace the line-only
  chain check with a comparison of all 3,584 settled nodes outside timing.
  Both workloads matched on ordered addresses, integration costs, selected
  targets and ordinals.
- Replayed each integration with one lookup, node and connection credit per
  call and one edge credit except zero on every seventh call starting at
  call zero. The baseline and revised traces matched byte for byte over
  596,317 calls on the line and 261,515 on the filtered map. Compared status,
  meter totals, remaining credits, dependency pages and components, and the
  ordered payload fields above. [One-credit tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationNativeSurfaceEdgeTests.cs)
  also check native forward order on sparse rectangular and both hex layouts.
- Run `NavigationFlowFieldBenchmarks NavigationSurfaceAStarBenchmarks` with
  the [source setup](../../benchmarking.md#native-planar-frames). All eight
  cold cases completed at 100 through 100K nodes with identical counters
  for local sources and CI pins. The Flow corridor still charges `8N - 10`
  evaluations, including 799,990 at 100K.

### TRB-Benchmark-019 - Cold Flow preflight rejects the evaluated edge count

**Resolved 2026-12-17.** On `93f5e01` and the [015 candidate](#trb-benchmark-015---separate-guided-ladder-acquisition-and-action-allocations),
preflights for 100 and 1,000 cells rejected successful searches. On `7a2da3d`
all four sizes failed before timing. Endpoint, settled node, selected edge,
heap and origin cost checks agreed. Only the expected edge count changed.

| Corridor cells | Previous expectation | Evaluations before and after |
| ---: | ---: | ---: |
| 100 | 494 | 790 |
| 1,000 | 4,994 | 7,990 |
| 10,000 | 49,994 | 79,990 |
| 100,000 | 499,994 | 799,990 |

Medium-aware Flow (`4ae2e98`) added a second forward scan. The
[three-cell test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationFlowFieldTests.cs)
moved from 9 to 14 evaluations and rejects 13. The
[benchmark](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationFlowFieldBenchmarks.cs)
still counted only the first scan.

- On an open row of `N ≥ 2` cells, reverse integration discovers `2(N - 1)`
  directed candidates. One scan [identifies the forward surface edge](../../../src/Trailblazer/Pathing/Graph/Surface/NavigationIncomingSurfaceEdgeEnumerator.cs).
  The other [checks agent traversal](../../../src/Trailblazer/Pathing/Graph/Traversal/NavigationIncomingTraversalEdgeEnumerator.cs)
  and supplies cost and traversal order.
- In each scan the two ends contribute one probe each. An interior cell
  contributes one probe toward lower X and two toward higher X. That gives
  `3N - 4` per scan and `8N - 10` overall. Tracing 2, 3, 4, 5, 10, 100 and
  1,000 cells confirmed the order. At 100 cells the split was 198 + 296 + 296.

On Ubuntu 24.04 under WSL with .NET 10.0.7 Release and
[local sources](../../benchmarking.md#native-planar-frames), all eight
launches completed with `navigation-flow-field --filter "*ColdReverseIntegration*"`
(two launches per size, each with three warmups and five measured iterations).
To run just these four cases, use
`NavigationFlowFieldBenchmarks --launchCount 1 --warmupCount 1 --iterationCount 3`.
That selection produced identical counters on local heads and the CI pins
from `7a2da3d`. Windows Release and ReleaseLean passed setup and a repeat
integration at every size. The failed baseline gives no timing comparison.

### TRB-Benchmark-015 - Separate guided ladder acquisition and action allocations

**Resolved 2026-12-17.** The [native planar frame workload](../../../tests/Trailblazer.Benchmarks/Pathing/NavigationPlanarFrameBenchmarks.cs)
acquires one immediate A* guide for each direction. Each leg holds the
Climb instruction for one shared step, moves to the corner and exit in two
action steps, then completes once on the supported destination.

| Warm allocation | Baseline | Revised |
| --- | ---: | ---: |
| Ladder acquisition, per leg | 6,080 B | 2,024 B |
| Hold, each action step and completion | 0 B | 0 B |
| Ladder ascent and descent | 12,160 B | 4,048 B |
| Ordinary guided round trip | 11,792 B | 3,680 B |
| Unguided supported pair | 0 B | 0 B |

[Phase 8](2026-12-07-planar-locomotion-profiles-plan.md#climbing-measurements)
measured 12,560 B on `73ac5f0` and after manual Climb.
[Phase 9](2026-12-07-planar-locomotion-profiles-plan.md#navigation-measurements)
removed a duplicate route request and reached 12,288 B. Swapping only
SwiftCollections back to `9800d8d` reproduced 12,288 B. Each of four action
steps returned an empty bucket at 32 B, removed by
[TRB-Benchmark-016](#trb-benchmark-016---isolate-allocation-on-planar-cell-crossings).

**Where the bytes go.** Per acquisition, the exclusive query lane now
supplies the resolved query and work meter (472 + 152 B saved). The A* work
object fell from 3,704 to 272 B. Planar edges need no spatial cursor, and
the target anchor already belongs to the resolved query. Spatial A* and
Flow allocate cursor storage when each lane constructs its first spatial
search and clear its references on exit. Deferring allocation until
`Advance` put 3,416 B into the first A* candidate proof. The
[existing zero-byte guard](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.cs)
caught this in both profiles. Flow finishes reverse expansion before
reusing the outgoing cursor for transition replay.

- Temporary work totals 1,224 B per ladder leg. Route work costs 336 B,
  the side-view search 616 B and A* 272 B.
- The independently owned guide accounts for the remaining 800 B. The
  payload is 384 B, dependency stamp 64 B, two points 136 B, one instruction
  184 B and detached entry 32 B. Only the instruction array differs on
  the ordinary route. Logical retention charges were 776 and 592 B, respectively.
  The ladder kept one lease through both action frames. Completion returned
  the active lease count and detached bytes to zero.

**Reproduction.** Compare `93f5e01` with this change on Ubuntu 24.04 WSL,
i7-9700K, SDK 10.0.203, .NET 10.0.7 Release. Use local sources with
Chronicler `c3158ce`, FixedMathSharp `5bd231e`, SwiftCollections `bf4613b`,
GridForge `9c7c803` and Gravitas `60712f33`. Follow the
[prebuilt source instructions](../../benchmarking.md#native-planar-frames)
with `navigation-planar-frame --filter "*SideViewLadder*" "*SideViewSupport*" --launchCount 2 --warmupCount 3 --iterationCount 5`.
Both child launches per case matched the pair allocations. The ladder
and support medians were 6.80 → 6.49 ms and 874 → 826 µs across launches.

- Warm 64 pairs, then sample current-thread bytes around each request,
  held step, action step and completion for 128 verified pairs. Keep the
  profile and transition permission for the ordinary control. Use adjacent
  supports on a continuous flat floor without actions, moving four quarter
  steps per leg. Check poses, support, cells and the released guide.
- With tiering disabled, time the unchanged fixture directly for 240 pairs
  after 64 warmups per process. Verify loaded assemblies and swap only the
  core. Run three ABBA and three BAAB blocks on each of CPUs 2 and 3.
  Across 24 processes per revision the median of ladder process medians
  moved from 1,531 to 1,503 µs. The two run orders gave +0.4% and −2.4%.
  Support moved from 145.47 to 145.73 µs. No clear timing conclusion.
- In [query-capacity-capture](../../benchmarking.md#query-slot-reservation)
  with four samples, first spatial A* fell from 6,560 to 6,544 B and first
  Flow from 18,832 to 15,448 B across all slot counts. One-slot attachment
  fell from 26,704,312 to 26,704,184 B. The isolated workspace constructor
  now includes the query and meter formerly constructed during admission.
- Run `NavigationSurfaceAStarBenchmarks.ResolveEndpointsAndColdAStar` on
  the same prebuilt assemblies with tiering off. After setup and five
  untimed calls, time 200 searches at 100 nodes and 20 at 1,000 nodes.
  Three ABBA blocks on CPU 2 and three BAAB blocks on CPU 3 preserved
  exact costs. At 100 nodes each search fell from 15,600 to 12,168 B
  and the two process medians from 621 to 569 and 627 to 576 µs.
  At 1,000 nodes, 117,184 to 113,752 B and 6.42 to 5.84 and 6.39 to
  5.83 ms. The [cold Flow preflight](../benchmark-signal-hardening-backlog.md#trb-benchmark-019---cold-flow-preflight-rejects-the-evaluated-edge-count)
  rejected both revisions before timing.
- Run `dotnet test tests/Trailblazer.Tests -c Release --filter FullyQualifiedName~WarmClimbGuide`
  and repeat in ReleaseLean. The [two-point guide regression](../../../tests/Trailblazer.Tests/Pathing/Search/SideView/NavigationSideViewTests.Actions.cs)
  went from 6,080 to 2,024 B for A* and 12,760 to 1,992 B for Flow.
  Both must fit in 2 KiB, preserve a live reverse guide and hold and
  complete without allocating. A second completion must be stale.
- In four mixed contexts, alternate spatial and side-view requests in both
  orders for each algorithm. Keep three Climb guides live and complete
  them in order 3, 1, 2. All retained their own actions and rejected
  duplicate completion. The [Phase 8 comparison](2026-12-16-dimensional-locomotion-parity-plan.md#phase-8--complete-guided-actions)
  records how the held-step status was aligned.

### TRB-Benchmark-016 - Isolate allocation on planar cell crossings

**Resolved 2026-12-17 in coordinated sources.** The [Phase 9 controls](2026-12-07-planar-locomotion-profiles-plan.md#navigation-measurements)
on `3275c32` and the Phase 9 candidate allocated 262,144 B for 8,192
crossings in 32,768 frames. Alternating inside one cell allocated nothing.
On `f566141`, 32,768 crossings allocated 1,048,576 B in each mode and
medium. Keeping a stationary occupant in each cell eliminated the bytes
without changing the moving actor's handoffs.

Allocation ticks sampled 32 B `ConcurrentStack` nodes for
`SwiftSlotMap<OccupantEntry>`. GridForge `ScanCell` (`6ac3d32`) returned the
bucket when its last occupant left. SwiftCollections `SwiftObjectPool.Release`
(`4f07acb`) allocated a new node on every return. The pool now reuses a
`SwiftStack` and synchronizes the capacity check and push together. No
changes to GridForge or Navigator ticket ownership were needed.

**Repeat the control.** Use Ubuntu 24.04 on WSL, i7-9700K, .NET 10.0.7,
SDK 10.0.203, Release, `UseLocalLsfStack=true` and `DOTNET_TieredCompilation=0`.
Compare Trailblazer `c5a5c67`, GridForge `9c7c803`, Gravitas `60712f33`,
FixedMathSharp `5bd231e`, Chronicler `c3158ce` and SwiftCollections
`9800d8d` with only the pool change. Use three ABBA blocks on CPU 3 and
three BAAB blocks on CPU 2, twelve processes per build. Check the loaded
assemblies and the moving and stationary tickets before timing.

- Follow [the regression](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Media.cs)
  with manual Fly and Swim in both modes, without a guide or action. Travel
  four quarter-cell steps right and four left at 16 Hz. Warm 4,096 frames,
  then measure 131,072 complete frames including late simulation. Repeat
  with one stationary resident in each cell. Check the alternating sequence
  of 32,768 notifications and the final pose and occupancy.
- Run `dotnet test tests/Trailblazer.Tests -c Release --filter FullyQualifiedName~ManualVolumeCrossings`
  and repeat in ReleaseLean with local sources. The shorter Windows guard
  measured 2,048 B before and 0 B after for 64 crossings in every case.
  In SwiftCollections run `dotnet test tests/SwiftCollections.Tests -c Release --filter FullyQualifiedName~SwiftObjectPoolTests`
  to exercise reuse, capacity, callbacks and counts. The two-deep guard
  dropped from 16,384 B to 0 B over 512 returns.

**Full frames.** Every empty-cell run fell from 1,048,576 B to 0 B. Shared
cells stayed at 0 B. All 192 samples preserved accepted movement and event
order. Ranges overlapped in every case, so the frame measurements support
an allocation improvement only.

| Mode and input | Empty median ns/frame, before → after | Shared median ns/frame, before → after |
| --- | ---: | ---: |
| Top-down Fly | 2,671 → 2,686 | 2,675 → 2,608 |
| Top-down Swim | 2,719 → 2,712 | 2,769 → 2,693 |
| Side-view Fly | 2,704 → 2,594 | 2,603 → 2,568 |
| Side-view Swim | 2,725 → 2,739 | 2,711 → 2,667 |

**Direct pool control.** A monitor around the reusable stack removed allocations
but raised the one-worker, one-object median from 25 to 39 ns/pair and
from 24 to 38 ns in reverse order. A short spin lock avoided that cost.
Callbacks run outside the gate. Growth can still allocate and copy under
the gate. Cached storage remains at peak capacity after clearing.

Preload a shared pool to its inactive limit. Each worker repeatedly rents
one object, increments its visit count and returns it. Warm 32,768 pairs
per worker, synchronize, then split 1,048,576 pairs evenly. Verify the
original inventory, visits and counts. Use the same process orders on
CPUs 2–5 and 3–6. All cases fell from 32 to 0 B/pair. Median wall time
divided by completed pairs measures throughput, not fairness or tail latency.

| Workers | Preloaded objects | Before, ns/pair | After, ns/pair |
| ---: | ---: | ---: | ---: |
| 1 | 1 | 24.15 | 21.05 |
| 1 | 64 | 85.44 | 21.10 |
| 4 | 4 | 53.93 | 22.22 |
| 4 | 64 | 127.26 | 22.16 |

### TRB-Benchmark-014 - Side-view Slide repeats support work on a walkable miss

**Resolved 2026-12-17.** On `787041c`, a walkable miss with Slide off took
87 µs/frame. Enabling Slide found the steep hit in 160 µs and doubled
discovery/candidates/geometry from 23/17/139 to 46/34/278 at 0 B.
[Original setup](2026-12-07-planar-locomotion-profiles-plan.md#slide-measurements).
The [TRB-Issue-166 rerun](issue-evidence.md#trb-issue-166---spatial-slide-reverses-under-braking-and-survives-support-loss)
measured 88 and 159 µs with the same counts. A walkable hit took 87 µs.

Compare Trailblazer `576e43d` and Gravitas `8a90ecf7` before and after the
single-pass change. Use the Gravitas CI revisions of FixedMathSharp `d261756f`,
SwiftCollections `0f3a5349`, GridForge `8bea20e9` and Chronicler `0f0b7e44`.
Ubuntu x64 under WSL, .NET 10 Release, tiering off. Alternate ABBA on CPU 3
and BAAB on CPU 2, three blocks each. Each of 12 processes per build warms
128 frames and measures 512 full frames per case.

At 16 Hz, hold one capsule or 16 spaced 10 units apart at the original ramp
pose. Use a 1/4-unit probe, work limits of 4,096 each and scratch (128, 16)
per rider. Walkable uses threshold 1/2. Other cases use 3/4. Remove the ramps
for empty space. Advance both contexts, prepare all riders, resolve once,
commit all and finish the navigation step. Check accepted pose, zero velocity,
support, grounding, Slide and completion every frame.

| Scene | Median µs/frame, 1 rider | Median µs/frame, 16 riders | Work per rider |
| --- | ---: | ---: | --- |
| Steep, Slide on | 165.15 → 95.17 | 2,495.47 → 1,319.20 | 46/34/278 → 23/17/139 |
| Empty, Slide on | 8.11 → 7.65 | 85.79 → 76.50 | 46/12/0 → 23/6/0 |
| Walkable, Slide on | 90.35 → 91.28 | 1,323.78 → 1,326.15 | 23/17/139 unchanged |
| Steep, Slide off | 90.56 → 91.47 | 1,324.20 → 1,310.91 | 23/17/139 unchanged |

All cases allocated 0 B after warmup. Steep batch times ranged from
2.30–2.60 ms before and 1.25–1.49 ms after. The empty and control ranges
overlapped. Only the steep case showed a clear timing improvement.

The [adapter regression](../../../tests/Trailblazer.Gravitas.Tests/Planar/GravitasNavigator2D.Support.Slide.Tests.cs)
previously returned `WorkBudgetExceeded` at the exact one-pass limit. Run
`dotnet test tests/Trailblazer.Gravitas.Tests -c Release -p:UseLocalLsfStack=true -p:DisableTransitiveProjectReferences=true -m:1 --filter FullyQualifiedName~SideViewSlide`
and repeat in ReleaseLean. Check each limit one below, a farther walkable floor
beating a nearer ramp, and the wall miss. In Gravitas run `Physics2DSupportQueryTests`
for both compound orders, filtered fallback ties and failure at the final
view check.

### TRB-Benchmark-013 - Recovery readiness smoke stops at the invalid-end check

- **Reproduced 2026-12-07 on `3551d2fc2405`.** Build the benchmarks with
  `-c Release -p:UseLocalLsfStack=false` and pass `recovery-readiness-smoke`
  to the net10.0 DLL. On Windows, the clean baseline exited nonzero at the
  invalid-path/arrival assertion. At `Advance(3)`, the already-ready agent 0
  requested (200,0,200), outside the published map. An instrumented replay
  logged `InvalidEnd`, `OnInvalidPath` then `OnStopMove`, a clear arrival
  flag and `ShouldMove == false`. The episode still had 99 ready and zero
  failed original requests, and agent 0's original readiness stayed at
  frame 1.
- **Cause.** The request-level arrival-radius change (`683c547`) made
  `HandleInvalidPath` stop movement instead of calling `Arrive()`. The
  smoke still required the old arrival flag. The existing A*/Flow
  terminal-event tests require zero arrival callbacks after invalid
  endpoints.
  [Steering failure path](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Frame.cs)
  and [terminal-event tests](../../../tests/Trailblazer.Tests/Navigation/Navigator/Navigator.Tests.cs).
- **Correction.** Assert `InvalidEnd` and the exact callback sequence for
  both the already-ready agent and the still-pending agent. Verify that the
  latter's replacement trek obtains usable guidance before checking that
  its original failure remains latched. The readiness smoke finishes with
  99 ready, one failed, and zero censored per-agent readiness slots. The
  patch is confined to the standalone smoke and its documentation.
  [Readiness smoke](../../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs)
  and [event contract](../../site/guides/NavSteering.md#scheduled-acquisition-and-moving-origins).
- **Verified.** The readiness smoke passes in Windows package-mode
  `Release` and `ReleaseLean`. The focused steering and terminal-event
  suites passed 109 and 105 tests respectively. In Release, the Flow100
  recovery smoke completed two matching runs of each of its five episodes
  in Immediate and Scheduled mode. DocFX passed with warnings as errors.

### TRB-Benchmark-012 - Scheduled crowd bursts need first-motion measurements

The earlier scheduler study recorded 162 fixed frames for the first result
and 648 for the fourth cold A* request on 10K nodes. That was service
readiness alongside moving input-driven actors. This capture measures the
original trek of each stationary guided Navigator through its first committed
horizontal displacement.
[Historical capture protocol and results](navigationSchedulingPlan.md#repeated-scheduled-results---2026-09-09).

#### Reproduction

Use the [crowd first-motion protocol](../../benchmarking.md#scheduled-crowd-first-movement).
The capture ran on Trailblazer `7de234eb22fe` with the benchmark edits, normal
NuGet package mode, Windows x64, Intel Core i7-9700K, SDK 10.0.400, and
.NET 10.0.11. Both launches use the same frozen Release/net10.0 host and
fresh world state for every episode. Keep the two warmups outside the results.
The benchmark and Trailblazer DLL SHA-256 prefixes are `2da682416228` and
`25f53db7b2c8`. The released runtime dependencies include GridForge 12.0.0,
SwiftCollections 9.1.0, and FixedMathSharp 9.1.1.

The rectangular map is 48×36 unit cells with the cells at X=24, Z=0–30
omitted from the navigation bake. The start positions are (2 + i mod 20,
2 + i div 20) in X/Z. The shared destination is (43,15). Distinct
destinations are (29 + i mod 15, 3 + i div 15). A preflight ray confirms
direct routes are blocked. Every case uses Solid movement, quarter-unit
radius, unit-height bodies, a single query workspace per algorithm, and no
movement groups or collision solver. The staggered case submits ten agents
per frame on ten consecutive frames to the shared destination.

Queue retention is listed as (requests, descriptor bytes). Work limits are
lookup, endpoint candidates, nodes, edges, connections, and operations per
fixed frame, in that order.

| Scheduler settings | Retention | Work limits |
| --- | --- | --- |
| Default | 8, 65,536 | 8,192 / 1 / 256 / 256 / 64 / 64 |
| LargerQueue | 512, 262,144 | 8,192 / 1 / 256 / 256 / 64 / 64 |
| LargerSlices | 512, 262,144 | 65,536 / 128 / 4,096 / 8,192 / 64 / 256 |

The query total budget stays fixed across settings and is exported alongside
the scheduler limits. Each frame runs submission, context simulation,
Navigator simulation and commit for the full population, and late simulation.
First movement requires a graph guide, a nonzero heading, and a current
committed cell backed by an occupancy ticket. The recorded latency is
movement frame minus submission frame plus one. One means movement in the
submission frame. Percentiles below use nearest rank.

#### First committed movement

Values are **first / P50 / P95 / last** in fixed frames from each agent's own
submission. Both arms use cold caches. The queue-only comparison follows
the table.

| Actors and submissions | Algorithm | Default | LargerSlices |
| --- | --- | --- | --- |
| 1 | A* | 33 / 33 / 33 / 33 | 5 / 5 / 5 / 5 |
| 1 | Flow | 180 / 180 / 180 / 180 | 8 / 8 / 8 / 8 |
| 100, shared burst | A* | 33 / 1,454 / 2,748 / 2,880 | 5 / 134 / 252 / 265 |
| 100, shared burst | Flow | 180 / 277 / 367 / 377 | 8 / 8 / 10 / 10 |
| 100, distinct burst | A* | 22 / 1,256 / 2,359 / 2,467 | 3 / 86 / 163 / 170 |
| 100, distinct burst | Flow | 180 / 8,650 / 16,178 / 16,927 | 8 / 250 / 468 / 488 |
| 100, shared staggered | A* | 33 / 1,450 / 2,739 / 2,871 | 5 / 130 / 243 / 256 |
| 100, shared staggered | Flow | 180 / 273 / 358 / 368 | 3 / 4 / 8 / 8 |
| 500, shared burst | A* | 33 / 7,162 / 13,228 / 13,822 | 5 / 655 / 1,232 / 1,295 |
| 500, shared burst | Flow | 180 / 677 / 1,127 / 1,177 | 9 / 14 / 19 / 20 |

In the shared 100-agent burst, 92 agents per algorithm observed capacity
pressure under the default scheduler. Enlarging the queue removed those
statuses. A* retained the same first-motion distribution, and Flow moved
one frame later at every reported percentile. With the larger queue, agents
were admitted on the submission frame and spent their wait after admission.
The wider slices account for the material reduction relative to the
queue-only comparison. This experiment changes those allowances together.

Flow built one field in each shared-destination row and 100 fields for
100 distinct destinations. The shared goal still required a separate A*
build for each start in this fixture. The 100-agent stagger added only
nine frames between its first and last submission, so it left most of the
default tail intact. Once an agent adopted its guide, it moved on that
same frame in these unobstructed starts.

#### Frame cost and disposition

The ranges are the observed per-launch P95 complete-frame costs. They include
agents that had already started moving. Each settings row ends with its own
last measured first movement, so the values describe full host episodes.

| Burst | Algorithm | Default P95 | LargerSlices P95 |
| --- | --- | ---: | ---: |
| 100, shared | A* | 3.34–3.55 ms | 16.07–16.51 ms |
| 100, shared | Flow | 0.66–0.69 ms | 6.19–6.81 ms |
| 100, distinct | Flow | 0.95–1.02 ms | 8.19–8.65 ms |
| 500, shared | A* | 6.47–6.93 ms | 19.94–19.97 ms |
| 500, shared | Flow | 4.91–5.25 ms | 7.46–9.50 ms |

Both launches exited zero with 22 actual records and two warmups each.
Per-agent admission, adoption and first-motion frames, terminal outcomes,
and position replay hashes matched across both orders. All 6,808 measured
agents moved across 93,832 actual frames, with zero failed or censored
requests. All frames remain in the distributions. The 500-agent default
A* runs peaked at 305.97 and 400.22 ms. One larger-slice staggered A* run
peaked at 123.90 ms. Those excursions remain unattributed.

**Resolved 2026-12-07.** The capture establishes the readiness and frame-cost
tradeoff for this headless workload. Retain scheduler defaults. Reopen with
a representative host crowd and explicit first-movement and frame budgets
that the existing scheduler settings or shared destinations cannot meet.

### TRB-Benchmark-007 - Heightmap fallback allocation depends on executed codegen

- **Discovered:** 2026-11-25 during the
  [SwiftCollections adoption baseline](swiftCollectionsV9AdoptionPlan.md#phase-0-result--retain-scanning-2026-11-25).
- **Historical baseline:** Trailblazer `47cdd5692c55`, Windows x64,
  .NET 10.0.10 with normal tiering/PGO. The plan preserves provider revisions,
  host identities, and full-frame observations.
- **Evidence:** Run the frozen Release source-mode benchmark host with
  `heightmap-capture 1`, `2`, `3`, then `4 profile`, as documented in the plan.
  At 500 controllers the Missing64 row had 128,000 fallback calls per process.
  One plain process allocated 6,162,432 bytes: 6,144,000 from a 48-byte-per-fallback
  increment plus 18,432 also observed in Disabled/Preferred64 controls. The other
  two plain processes and attribution pass each recorded 18,432 bytes for that
  row.
- **Independent control:** A disposable net10.0 Release console referenced the
  frozen DLLs directly. Create one owned context; register two flat 2x2 surfaces
  with interval 1, compression `(0,1)` and Y selection `[-1,1)`, named `on` at
  `Vector3d.Zero` and `off` at `(1000,0,1000)`. A `NoInlining` counting loop calls
  `context.Heightmaps.TrySampleGround(position, preferred, out _)`. For each of
  three rounds per case, warm 20,000 calls, wait 200 ms for tiering, then measure
  100,000 calls with `GC.GetAllocatedBytesForCurrentThread`. Query `(10,0,10)`
  without a preference: false/zero hits and **4,800,000 bytes** in all three
  rounds. Query origin preferring `on`: 100,000 hits and **zero bytes** in all
  three rounds. Loaded Trailblazer and SwiftCollections DLL hashes matched the
  plan; no runtime source was modified for the probe.
- **Fixed 2026-12-07.** `TrailblazerHeightmapService.TrySampleGround`
  now iterates the concrete SwiftDictionary entries. The prior `Values` path
  exposed `ICollection<T>` and boxed its struct enumerator. Both enumerators
  visit the same live slots in order, and the existing distance, priority, and
  registration-order rules still decide the winner. The
  [regression](../../../tests/Trailblazer.Tests/Heightmaps/TrailblazerHeightmapService.Tests.cs)
  reproduced 48 B on a fallback hit and miss at `4c45f4ce2d67` and measures
  zero with the fix. The tie test also verifies selection after removing and
  re-registering the first layer.

#### Matched allocation and replay checks

Build the benchmark host using the [heightmap capture protocol](../../benchmarking.md#heightmap-baseline-frames)
and freeze the output. Replace only `Trailblazer.dll` in the candidate host.
The core SHA-256 prefixes were `421b43e31b29` (baseline) and
`a9a8150bbc0b` (candidate).
The runs used Windows x64, .NET 10.0.11, an Intel Core i7-9700K, and default
tiering/PGO. The sampling dependencies were Chronicler `59569c4d0b7c`,
FixedMathSharp `c2d7b88e1e6d`, SwiftCollections `6c5efc63cca4`, and
GridForge `7aa6a3ed47a5`.

- **Direct probe.** Use the regression's two flat 1x1 layers, Y bands, and
  queries. Measure three rounds per case using the same non-inlined counting
  loop and 20,000-call/200 ms warmup as the historical control. At 100,000
  calls per round, a preferred hit allocated zero in both hosts. A fallback
  hit (prefer `Upper` from `(0,0.5,0)`) and a fallback miss (no preference
  from `(10,0.5,10)`) each went from 4,800,000 B to zero in every round.
  Both hosts returned 100,000 hits in the two covered cases and zero hits
  in the uncovered case.
- **Full frames.** Run `heightmap-capture` launches 5 and 8 on the baseline
  and 6 and 7 on the candidate, in ascending order. All four exited zero
  with 88 complete sample blocks and 5,632 timed frames each. Frame hashes,
  grounding call counts, and fallback counts matched for every workload,
  population, and block. Empty/100 dropped from 1,303,168 B in baseline
  launch 5 to 74,368 B in both candidate launches, exactly 48 B per 25,600
  fallbacks. Baseline launch 8 also measured 74,368 B.
- **Containing-frame limits.** Missing64/500 measured 382,464 B in all four
  launches, the same as Disabled/500 and Preferred64/500. Its per-launch
  frame medians were 3.341–3.407 ms on the baseline and 3.328–3.419 ms on the
  candidate. Stacked64/500 had a single extra 3,648 B in candidate launch 6
  with zero fallbacks. These runs leave residual frame allocations and
  establish no repeatable frame-time improvement.

The focused sibling-source suites passed 60 Release and 57 ReleaseLean tests.
Released-package builds and full suites passed on Windows and Ubuntu in both
profiles. Each OS passed 3,869 core and 150 adapter tests in Release, and 3,755
core and 139 adapter tests in ReleaseLean. All four raw coverage gates passed
with full line, branch, and executable-method coverage for both assemblies.

Reopen if either warmed fallback regresses or matched frame captures show
new allocation proportional to fallback calls. Compare to disabled and
preferred-hit controls and record the runtime and tiering configuration.

### TRB-Benchmark-008 - Movement-group updates allocate membership records

- **Discovered 2026-11-25.** The
  [dense-member adoption pilot](swiftCollectionsV9AdoptionPlan.md#phase-2-result--retain-slotmap-2026-11-25)
  traced 56 B per owner update to `MovementGroupCoordinatorState.UpdateMembership`.
  The pilot retained SlotMap. The isolated dense prototype used the same
  membership update and also allocated 56 B.
- **Reproduced 2026-12-06.** On Trailblazer `c31fb705faee`, a warmed
  [coordinator regression](../../../tests/Trailblazer.Tests/Navigation/MovementGroups/MovementGroupCoordinator.Tests.cs)
  allocated 56 B while refreshing an existing member. The full-frame
  baseline reproduced 5,600 B at 100 controllers and 28,000 B at 500.
- **Fix.** The coordinator finds the existing record by owner ID and
  refreshes its group, destination, and frame. New owner entries allocate a
  record at insertion. The regression now measures 0 B and verifies that a
  stale entry becomes visible at the new destination after refresh.
  Existing owner replacement, removal, reset, formation, and planar tests
  passed in the focused local-stack suites (112 Release, 108 ReleaseLean).

#### Matched full-frame capture

Build the benchmark project in Release with `UseLocalLsfStack=true`,
`DisableTransitiveProjectReferences=true`, `-m:1`, and
`BuildInParallel=false`. Freeze the baseline output and replace only
`Trailblazer.dll` in the candidate host. Run `group-capture 5` and `8` on the
baseline and `6` and `7` on the candidate in that order (5, 6, 7, 8). Follow
the [movement-group capture protocol](../../benchmarking.md#movement-group-storage-frames).

The capture ran on Windows x64, .NET 10.0.11, with an Intel Core i7-9700K.
The local stack used Chronicler `59569c4d0b7c`, FixedMathSharp
`c2d7b88e1e6d`, SwiftCollections `6c5efc63cca4`, GridForge `7aa6a3ed47a5`,
and Gravitas `9e1b3e3ab322`. The common benchmark SHA-256 started with
`F142A86178C2`. The baseline and candidate Trailblazer SHA-256 values started
with `AB1F079F2695` and `AB07EAF4FCDF`, respectively.

All four launches exited zero with 42 records and 672 full frames each
(2,688 total). The position, velocity, destination, and committed-cell
replay hashes matched across both builds for every case. Each table result
held across all 96 timed frames per case and population in each build.

| Frame workload | 100 controllers, B/frame before → after | 500 controllers, B/frame before → after |
| --- | ---: | ---: |
| Ungrouped | 0 → 0 | 0 → 0 |
| Small8, Large, Sparse8x16, SparseLargex4 | 5,600 → 0 | 28,000 → 0 |
| Churn8 | 7,992 → 2,392 | 39,592 → 11,592 |
| ChurnLarge | 5,784 → 184 | 28,184 → 184 |

The timing recheck used `Sparse8x16` and `Ungrouped` captures in alternating
A/B/B/A and B/A/A/B sequences (launches 9–16). The mean of process medians
for 100-controller `Sparse8x16` rose 29.37% under ordinary tiering. In a
second A/B/B/A sequence with tiering disabled (17–20), it rose 3.12% while
its ungrouped control rose 8.09%. The 500-controller `Sparse8x16` medians
fell 3.16% and 0.30% in the respective rechecks. Frame timing varied with
launch and tiering. Closure rests on the allocation and replay results.

Published-package builds and tests passed on Windows and Linux. Each Release
lane passed 3,867 core and 150 adapter tests. Each ReleaseLean lane passed
3,753 core and 139 adapter tests. All four raw coverage gates passed at 100%
of reported lines, branches, and executable methods for both assemblies.

Use the Churn rows to track residual costs from removal, reissue, and
reacquisition. Reopen this item if a warmed existing-owner refresh or a steady
grouped frame allocates again in a matched capture.

### TRB-Benchmark-011 - Two-worker contention fixtures stop before publication

**Reproduced 2026-12-06.** The loop audit observed both failures at
`e76d047` and its candidate. At `9083cd6` on Windows x64, .NET 10.0.11
and published packages, BenchmarkDotNet also failed both two-worker cases.
A* failed in setup. Flow `SameKey:2` passed setup and failed on the first
subsequent workload. Both runs exited 1 and recorded zero completed cases.

```powershell
dotnet build tests/Trailblazer.Benchmarks -c Release -p:UseLocalLsfStack=false
$bench = 'tests/Trailblazer.Benchmarks/bin/Release/net10.0/Trailblazer.Benchmarks.dll'
dotnet $bench navigation-a-star-contention --filter '*WorkerCount: 2*' --job dry --inProcess
dotnet $bench navigation-flow-field-contention --filter '*SameKey:2*' --job dry --inProcess
```

**Cause.** A trace of each worker's search stage and remaining allowances
identified the node slice as the stopping point. Admission succeeded, and the
lookups and edges remaining in the query budget were positive at each failure.

| Baseline worker phase | End stage | Node slice remaining | Query lookups / edges remaining |
| --- | --- | ---: | ---: |
| A* setup, opening slice | Search, 31 of 32 nodes expanded | 0 of 31 | 4,089 / 196 |
| A* setup, finishing slice | `ExpandGuide`, selected edge ordinal 15 | 0 of 97 | 4,089 / 165 |
| Flow setup, finishing slice | Ready, all 32 payload records built | 31 of 128 | 3,654 / 10 |
| Flow first workload, opening slice | `ResetSearch`, 31 of the previous 32 nodes cleared | 0 of 31 | 4,089 / 256 |
| Flow first workload, finishing slice | `BuildPayload`, 31 of 32 records built | 0 of 128 | 4,087 / 10 |

The A* finishing phase expands the last node, reconstructs and reverses the
route, replays selected edges, and builds the payload. The traced successful
finish consumed 206 node work units. On reuse, Flow needed to clear its
workspace. Its old opening slice
therefore spent all 31 units on clearing records, leaving one reset unit,
integration, and finalization for the undersized finishing slice.

**Fix.** The finishing phase gives the selected worker a full slice under the
existing query and workspace limits. The A* opening phase still expands 31
nodes. Flow limits edges in the opening phase, so reused workspaces can clear
their records before workers begin integration together. The 6/30 edge limit
is below the 7/31 edges needed to reach the nearest origin. In the repaired
two-worker same-key case each reused Flow worker cleared 32 records, expanded
five nodes, and spent 30 edge work units before the finishing phase. The
fixture checks that prework evaluates edges and leaves all results pending.
Workers finish highest stable ordinal first, and the zero-prefix check still
requires the lower ordinal to finish before publication can advance.

**Verification.** Clean source directories avoided duplicate benchmark
projects during BenchmarkDotNet child generation. Published-package Release
and ReleaseLean each completed all four A* and seven Flow cases with two
out-of-process launches and four actual iterations per launch. The 22 timed
child exits and 88 actual samples in each profile were verified from the
execution log. Both aliases ran with
`--job dry --launchCount 2 --iterationCount 4 --keepFiles`. The Lean run set
`DisableMemoryPack=true` for the generated child build. The child manifests
contained the matching package families for GridForge 12.0.0, FixedMathSharp
9.1.1, and Gravitas 3.0.0. Both local-stack profiles also passed all 11
in-process cases. These short runs verify execution and publication. Use the
repaired protocol to establish a timing baseline because its Flow opening
slice does a different share of the work.

Reopen if a worker stops before publication or a higher ordinal becomes
publishable early. Capture the input, phase, search stage, remaining slice
and query budgets, and child exit.

### TRB-Benchmark-010 - Query concurrency sets the up-front cost of a navigation context

- **Discovered 2026-11-28.** The GridForge sector handoff used one serial
  navigator and two adjacent sparse sectors. Trailblazer `ac2564bc9b2c`
  constructs A* and Flow workspaces when attaching a context. Changing only
  `NavigationQueryLimits.MaxConcurrentNavigationQueries` from its default of
  eight to one reduced empty attachment allocation from **81,019,896 B to
  26,643,840 B** before any maps or actors were registered.
- **Reproduction.** In an optimized net10.0 local-stack host, warm one
  lifecycle. Construct a fresh `GridWorld`, then measure
  `GC.GetAllocatedBytesForCurrentThread()` around `TrailblazerWorldContext.Attach`
  alone. Copy the default settings for the one-slot run and preserve every
  other limit. With tiering disabled, the disposable fixture command
  `dotnet <host>/Cost.dll owners 0 2` reproduced each byte count four times
  in both Release and ReleaseLean.
- **Host impact.** The managed heap retained **77.63 / 155.29 MiB** with the
  default at the waypoint / with both worlds live, and **25.78 / 51.58 MiB**
  with one slot. In the one-slot Release run, a full sector slide took
  **4.23 ms median / 28.57 ms p95** across 33 warmed samples. That timing
  includes grid setup, map publication, actor binding, predecessor disposal
  and the first movement commit. Attribution to Trailblazer is established
  for the attachment allocation only.
  [Workload, sampling and both package families](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/done/grid-coordinate-ranges-and-sectors-plan.md#measuring-the-window)
#### Slot matrix, 2026-12-06

The [slot capture](../../benchmarking.md#query-slot-reservation) ran on
Trailblazer `87feca08bc8a`, Windows x64, .NET 10.0.11 (SDK 10.0.400),
on an Intel Core i7-9700K. Local dependencies were Chronicler `59569c4d0b7c`,
FixedMathSharp `c2d7b88e1e6d`, SwiftCollections `6c5efc63cca4`,
GridForge `7aa6a3ed47a5`, and Gravitas `696c84b8d2c9`. Each profile ran one
process with ordinary tiering and one with `DOTNET_TieredCompilation=0`.
All four processes exited zero with 16 samples for each of the 16
setting/phase pairs. The capture warmed three full rounds and alternated
slot order. It forced a full collection before each measured operation to
reduce collection pressure from fixture setup.

| Query slots | Attachment bytes observed | Attachment median, ms | Mixed batch completed | Mixed batch allocation | Mixed batch median, ms |
| ---: | ---: | ---: | --- | ---: | ---: |
| 1 | 26,704,224 | 1.03–1.45 | 1 A* | 6,448 B | 0.17–0.22 |
| 2 | 34,472,568 | 0.80–1.13 | 1 A*, 1 Flow | 25,192 B | 1.84–2.00 |
| 4 | 50,009,256–50,014,176 | 2.14–11.31 | 1 A*, 3 Flow | 63,896 B | 5.56–6.04 |
| 8 | 81,082,816–81,084,408 | 10.55–16.01 | 1 A*, 7 Flow | 141,912 B | 12.71–14.58 |

Timing ranges span the four process medians. The mixed batch reserves both
lanes before search and advances them on one thread. Each accepted result
costs 15 and the excess Flow requests return `CapacityExceeded`. The mixed
timings describe progressively larger batches completed on one thread.
Attachment bytes describe managed allocations on the calling thread. The
historical two-world heap figures above measured live retention separately.

First A* allocated **6,560 B** and first Flow allocated **18,832 B** in every
sample, including both profiles and all slot counts. Across slot and process
medians, A* took **0.16–0.26 ms** and Flow took **1.66–1.90 ms**. These are
first acquisitions on fresh, open 16×8 maps in a warmed process.

The published-package smoke runs also built and completed `Release` and
`ReleaseLean` with 64 rows each. Both reproduced the completed slot counts and
the first-use and mixed allocation totals.

**Disposition.** Use one slot for a host that serializes acquisitions. In
this capture it saves about **54.38 MB** (51.86 MiB) per attached context
relative to eight slots. Each additional slot costs about **7.41 MiB** in
up-front allocation. Both admission gates prepare their bounded workspace
arrays during attachment, keeping those allocations out of first acquisition.
The [pathing guide](../../site/guides/Pathing.md#sizing-concurrent-acquisitions)
explains how to size the ceiling independently of held leases.

Reopen when a representative host requires overlapping acquisitions and
exceeds its startup or two-world handoff memory budget. Record the required
overlap, attachment budget, first-use latency allowance, and heap footprint
with both worlds live before proposing a different reservation strategy.

### TRB-Benchmark-005 - Guided frames spend most time in long blocked segment tracing

- **Discovered:** 2026-09-10 during the representative guided-host performance pass.
- **Status:** Closed on 2026-09-20 by explicit user acceptance of a reasonable
  stopping point. This closes the optimization campaign, not a claim that every
  original performance target passed.
- **Accepted result:** The final paired comparison reduces Flow/500 measured
  block cost by **7.28%**, with a **4.39 ms median / 5.01 ms P95 / 5.53 ms maximum**
  complete headless navigation frame for all 500 agents. All measured frames fit
  the **31.25 ms** simulation-tick budget at 32 Hz on the tested Windows/.NET 8
  host. This is not a per-agent time, a whole-game timing, or a portable guarantee.
  All agents update each tick; periodic LOS checks use balanced 16-frame phases.
  See the [final comparison](#follow-up-exact-binary-power-division-and-bounded-structural-mapping-reuse)
  for exact workload, binaries, distributions, replay and coverage evidence.
- **Deferred target:** The **2 ms navigation allowance remains unmet**. Reaching
  it from the final median would require about **2.39 ms, or 54%**, more reduction.
  The user accepts the current result; further pursuit is evidence-gated, not
  an active task or a reason to repeat withdrawn experiments. No benchmark gate
  is relaxed and no historical miss is relabelled as a pass.
- **Retained limits:** Acquisition/recovery latency and total-work tradeoffs,
  explicit control-target exceptions, and unexplained setup failures remain
  recorded in this tracker, the [recovery plan](navigationRecoveryPlan.md),
  and their owning issue entries. This steady-state result does not measure
  cold acquisition, physics, rendering or networking. Coordinated release gates
  remain pending; closure does not establish release readiness.
- **Reopen when:** A representative integrated workload misses its agreed budget
  on target hardware; a repeatable regression appears under matched conditions;
  or profiling identifies a concrete opportunity whose measured benefit justifies
  the implementation and ownership cost. Preserve lockstep ordering, exact math,
  freshness, work accounting and the existing benchmark/control identities.

**Historical record:** The dated checkpoints below preserve their results and
then-current dispositions. This accepted closeout supersedes earlier directions
to keep the signal open; it does not rewrite their measurements or exceptions.

#### Original discovery and reproduction

- **Reproduction:** `navigation-guided-frame` follows real A*/Flow guides around
  a wall on a 100x100 grid. Each operation has 32 untimed preparation frames and
  64 measured frames at 32 Hz. Agents start together and retain the default
  16-frame line-of-sight recheck cadence. No physics solver is present.
- **Initial evidence:** Flow100 sizing retained three actual blocks. Frames
  0/16/32/48 take 1,140–1,192 ms; ordinary frames are roughly 4 ms. All nested
  frames allocate zero current-thread bytes, with zero collection-change masks.
  These are complete host-frame observations, not isolated acquisition timings.
- **Attribution:** A separate sampled-thread-time trace of the same Flow100
  fixture, restricted to the measured block, places about 90% inclusively in
  `GridTracer.TraceIntervalsInto`, 87% in `TryGetPlanarSegmentInterval`, and 60%
  in wide convex point containment. These are overlapping sampled shares, not
  additive measurements. The tracer enumerates the segment's bounding-box
  candidates and runs exact prism intersection on each before Trailblazer can
  reject the obstructed route.
- **Implemented slice:** GridForge `GF-Benchmark-004` uses the existing widened
  `Vector2d.OrientationSign` to reject convex footprints whose vertices all lie
  strictly on one side of the ray's supporting line. Zero/mixed signs and
  stationary segments retain the existing interval calculation. Candidate
  enumeration/counts, limits, output order, closed-set tangencies and exact
  fallback arithmetic are unchanged. Empty/default prisms still validate.
- **Evidence:** `artifacts/benchmark004/guided-sizing-2.log` (partial sizing,
  not a complete matrix), `guided-flow100.nettrace`, `guided-flow100-stacks.json`
  and the ignored `probe` harness. A*100 setup threw once in wide math before
  any measured result; a standalone run of the unchanged fixture later passed.
  Keep this separate correctness investigation out of timing comparisons.

#### Matched guided-frame result

The selected capture ran on 2026-09-10, serially on the same Windows/.NET
8.0.29 host as `TRB-Benchmark-004`, with normal runtime settings. Each version
has three cases, three launches per case, one warmup and three actual 64-frame
blocks per launch. A*/500 is deliberately excluded from this repeated capture:
its expensive sizing setup was stopped before completion. This is not a
complete four-case matrix or a cold-acquisition measurement.

```powershell
dotnet tests/Trailblazer.Benchmarks/bin/Release/net8.0/Trailblazer.Benchmarks.dll navigation-guided-frame --filter '*AgentCount: 100,*' '*FlowField*' --launchCount 3 --warmupCount 1 --iterationCount 3 --keepFiles --artifacts artifacts/benchmark004/guided-candidate
```

Use `guided-baseline` for the before capture. Build once per version with the
local-stack command above; do not run builds/tests/profilers during capture.
The baseline has Trailblazer `4a02250` plus the new benchmark-only fixture,
GridForge `7179cce` and SwiftCollections `4b5715b`. The candidate adds only the
GridForge runtime rejection. SHA256 comparison of all 47 frozen top-level
benchmark output files finds only `GridForge.dll` and `GridForge.pdb` changed.

**Provenance qualification from the follow-up:** those 47 files are frozen
parent outputs, not separately frozen before/after generated-child runtimes.
Both logs reuse the same generated-child directory. Its retained candidate
contains a different FixedMathSharp binary from the parent snapshots, so the
parent hashes alone do not establish exact historical child-binary attribution.
The timings remain recorded observations. The controlled comparison below
holds the actual child and all shared dependencies fixed; new captures also
archive the executed child immediately after each run.

Each version retains **27 actual blocks / 1,728 actual frames**, plus nine
warmup and nine diagnostic blocks. Independent analysis verifies every timed
block against full BenchmarkDotNet JSON, every exported array against the
summary, and exact 64-frame replay hashes across both versions, all launches
and all stages. All exported frames have zero measured current-thread bytes
and zero collection-change masks; the separate BDN diagnostic also reports
zero bytes per block. All nine child launches per version succeed.

The following are **complete nested host-frame times**, in milliseconds:

| Case | Frame median before / after | Observed P99 before / after | Maximum before / after | Frames >31.25 ms, before / after |
| --- | ---: | ---: | ---: | ---: |
| A*/100 | 2.382 / 2.638 | 1,217.647 / 137.981 | 1,250.667 / 146.656 | 36/576 / 36/576 |
| Flow/100 | 3.968 / 3.744 | 1,209.573 / 109.337 | 1,220.792 / 116.166 | 36/576 / 36/576 |
| Flow/500 | 20.736 / 20.721 | 4,047.782 / 478.972 | 4,117.407 / 501.471 | 36/576 / 36/576 |

Every >31.25 ms observation remains at frame 0/16/32/48. Median periodic-frame
cost falls from **1,205.348 / 1,187.399 / 3,995.667 ms** to
**136.355 / 108.475 / 462.501 ms**, respectively. Median whole 64-frame blocks
fall from **4,960.667 / 4,996.946 / 17,181.732 ms** to
**703.068 / 648.987 / 3,026.668 ms**: reductions of **85.8% / 87.0% / 82.4%**.
Whole blocks include validation/instrumentation outside the nested frame timer;
do not divide them by 64 and call the result a safe frame cost.

There is no universal improvement claim. Ordinary non-recheck A* frames rise
from a median **2.371 to 2.624 ms (+10.7%)**, with a higher median in all three
candidate launches. Ordinary Flow/100 falls **3.948 to 3.731 ms (-5.5%)**;
Flow/500 is essentially unchanged at **20.676 to 20.614 ms** with mixed launch
directions. Retain the A* change for attribution rather than hiding it behind
the large recheck win. All measured frames still exceed the selected 2 ms
navigation allowance, and all periodic frames exceed the full 31.25 ms frame.
These are correlated frames from nine actual blocks per case, not portable
P99 guarantees or proof of a stationary distribution.

#### Remaining work and verification

A separate candidate Flow/100 sampled-thread-time profile covers five measured
64-frame blocks, with preparation outside the selected stack root. Roughly
**55%** of measured-root sampled time is inclusively in direct-heading work,
**43%** in `GridTracer.TraceIntervalsInto`, **30%** in planar interval solving,
and **32%** in Flow guide sampling. The shares overlap and profiling perturbs
execution; they locate follow-up work, not an additional speedup measurement.

At this checkpoint, the next steps were to isolate remaining periodic ray work
from ordinary guide sampling and examine the ordinary A* change with a bounded
matched control. The follow-up below records those results. The current
rejection reduces false-positive narrow-phase cost, not the segment-AABB
candidate range's asymptotic size. Preserve candidate budgets, dependency and
failure order when evaluating further improvements. Do not disable/stagger
rechecks, shrink budgets, or weaken semantic checks to make this fixture pass.
Cold-acquisition scheduling does not by itself bound these synchronous rechecks.

Verification against the unreleased local stack:

- GridForge Release/Lean: **844/844 tests** each; exact coverage
  **8,861/8,861 lines**, **3,787/3,787 branches**, **1,115/1,115 fully covered methods**.
  The additional Debug solution run passes all **841 applicable tests**.
- Trailblazer Release: **2,467 core + 65 adapter** tests; Lean:
  **2,405 core + 65 adapter** tests. Both merged reports retain exact coverage:
  **30,842/30,842 lines**, **12,089/12,089 branches**, **3,011/3,011 fully covered methods**.
- All four solution builds cover both library targets with zero warnings/errors.
  These are local Windows checks, not Linux CI or released-package validation.
- Nineteen new GridForge cases assert literal geometry/budget/failure behavior.
  Baseline testing caught and corrected an asymmetric full-domain rounding
  expectation. The first candidate coverage run exposed an untested finite-
  segment miss on a crossing supporting line; that meaningful case restores
  full fallback coverage without deleting reachable code or relaxing a gate.
- Independent code/proof review found no remaining actionable findings. The
  guided-log parser's duplicate-record finding was reproduced, fixed and
  re-reviewed; its positive and malformed-record behavior checks pass.

Raw logs, full JSON, frozen before/after binaries and hashes, generated jobs,
parser summaries and profiles are under `artifacts/benchmark004`:
`guided-{baseline,candidate}`, `guided-{baseline,candidate}.log`,
`guided-{baseline,candidate}-summary.json`, `guided-{baseline,candidate}-bin`,
`guided-candidate-flow100.nettrace`, `guided-candidate-flow100-stacks.json`,
and `verification-final`. `TRB-Issue-119` retains the earlier A* setup exception
separately; the six later successful A* benchmark launches are not a fix.

#### Follow-up: ordinary-frame control and shared containment work

On 2026-09-11 (UTC), a bounded A*/100 control reused one frozen generated runner and
the same shared dependencies, swapping only GridForge DLL/PDB between the
pre-rejection and post-rejection versions. Execution order was after / before /
before / after. This uses the generated runner's no-acknowledgement console
host, **not** a parent-driven BenchmarkDotNet capture; keep it separate from
the historical timing table.

| Launch order | GridForge version | Ordinary-frame median | Periodic-frame median |
| --- | --- | ---: | ---: |
| 1 | After rejection | 2.697 ms | 143.338 ms |
| 2 | Before rejection | 2.625 ms | 1,273.634 ms |
| 3 | Before rejection | 3.177 ms | 1,277.752 ms |
| 4 | After rejection | 2.711 ms | 147.552 ms |

Each process retains one warmup, three actual and one diagnostic 64-frame
block. Independent analysis checks all 20 records / 1,280 exported frames,
including exact Int64 replay, zero current-thread allocations and zero
collection-change masks. Actual-only counts are 384 frames per version:
360 ordinary and 24 periodic. The two unchanged-before launches themselves
vary substantially. This control does not consistently reproduce the earlier
ordinary A* increase; it does not prove that no causal regression is possible
or identify a JIT mechanism. The periodic improvement remains large in every
launch. All four processes complete without the setup exception.

Source review finds that ordinary A* guide following does not normally enter
the changed segment helper. Occupancy updates do share its FixedMathSharp
point-containment implementation. Do not confuse that source distinction with
measured per-frame call counts or a proven cause of timing variability.

The follow-up removes unnecessary query-point transforms from
FixedMathSharp convex containment. All four callers supply a world point and
zero local offset. A single internal method widens that point once; polygon
rotation, edge order, wide predicates and boundary inclusion stay unchanged.
The unused internal offset argument and forwarding overload are removed, with
no public API change. Independent code/proof review finds no actionable issues.

Eight FixedMathSharp microbenchmark cases cover inside/outside queries,
four/six vertices and zero/30-degree rotation. Three fresh launches per case
show **26.3-37.0% lower standard BDN means**, with zero allocation/GC reports.
The default adaptive/outlier policy is retained and documented: all-raw actual
means also improve **26.2-36.9%**, and every corresponding launch-level raw
median decreases. These are isolated containment results, not frame savings.

#### Fresh guided-frame comparison

The same three-case, three-launch, one-warmup/three-actual protocol above was
repeated against the current local stack, before and after the FixedMathSharp
change. Before source heads are Trailblazer `f62f35a`, GridForge `b3e60f3`,
FixedMathSharp `839bbdc`, and SwiftCollections `4b5715b`. Only the two
FixedMathSharp containment implementation files change in production source.

Each version retains 27 actual blocks / 1,728 actual frames, plus nine warmup
and nine diagnostic blocks. Independent audit checks all 45 records / 2,880
exported frames per version, every array, all timed operations against full
BDN JSON, and exact Int64 replay across versions and stages. All nested
allocation and collection observations, and all BDN memory diagnostics, are
zero. All 18 benchmark children complete successfully.

Actual-only times in milliseconds:

| Case | Ordinary median before / after | Periodic median before / after | Whole 64-frame block median before / after |
| --- | ---: | ---: | ---: |
| A*/100 | 2.692 / 2.554 | 137.949 / 121.561 | 713.590 / 643.311 |
| Flow/100 | 3.690 / 3.402 | 108.988 / 97.084 | 657.504 / 593.096 |
| Flow/500 | 20.250 / 19.735 | 469.895 / 405.887 | 3,066.814 / 2,747.608 |

Whole-block medians decrease **9.8% / 9.8% / 10.4%**. Observed nested-frame
P99 changes **143.800 / 110.646 / 484.510 ms** to
**126.596 / 98.876 / 423.174 ms**, and maximum changes
**149.280 / 114.700 / 504.717 ms** to **135.342 / 104.784 / 442.627 ms**.
Every case still has **576/576 actual frames above 2 ms** and **36/576 above
31.25 ms**. All observations above 31.25 ms occur at periodic positions
0/16/32/48. Do not average away those peaks.

Ordinary-frame variability remains material. Relative to the same ordinal
baseline launch, candidate A*/100 launch 2 is 8.2% slower in ordinary median;
Flow/500 launch 2 is 12.7% slower. The latter's three actual blocks have ordinary
medians **23.766 / 23.611 / 23.692 ms**, versus roughly 18-19 ms in the other
candidate launches. It is not a single removable outlier. Periodic medians
improve in all ordinal comparisons, but these are correlated frames and
sequential process launches, not matched statistical pairs or stationary
throughput guarantees.

Both actual-child archives contain the same 63 paths. Six DLL/PDB files differ:
FixedMathSharp, GridForge and the benchmark assembly. This is a normal rebuilt
comparison, not a single-DLL swap. The generated guided runner is byte-identical.
Portable-PDB document checksums verify unchanged Trailblazer, GridForge,
benchmark and generated source; only the two intended FixedMathSharp documents
differ. The micro and guided captures use different build graphs, but all 200
authored FixedMathSharp source checksums match for each corresponding variant.

#### Residual cost and next boundary

A separate candidate Flow/100 sampled-thread-time profile covers five replay-
checked 64-frame blocks. Restricting stacks to `RunMeasured` excludes setup
and preparation; it still includes benchmark validation outside the nested
frame timer. Mutually exclusive stack groups account for approximately **61.4%
direct-heading work, 25.7% Flow sampling and 12.9% other measured-block work**.
These are sampled shares, not exact per-frame call counts or a speed comparison.

Within that root, `GridTracer.TraceIntervalsInto` accounts for about **49.0%**
inclusively and planar interval solving **36.7%**; Flow body-segment/anchor
validation accounts for about **13.4%**. These nested shares overlap. Long
blocked-ray tracing remains the first priority, with guide-sampling geometry
the next distinct cost. Repeatedly transformed polygon vertices and the
segment-AABB candidate scan remain candidates for measurement, not approved
shortcuts. Preserve full-domain geometry, candidate accounting, dependency
and failure order; do not stagger/disable rechecks or tighten budgets to pass.

The focused containment improvement is measured; `TRB-Benchmark-005` remains
active because guided-frame budget acceptance is still not met.

#### Containment slice verification

All eight solution builds against the unreleased local stack pass with zero
warnings/errors, covering both library targets. The full test runs and exact
coverage reports pass in both configurations:

| Repository | Configuration | Passing tests | Covered lines | Covered branches | Fully covered methods |
| --- | --- | ---: | ---: | ---: | ---: |
| FixedMathSharp | Release | 2,708 + 8 Chronicler | 47,858/47,858 | 8,828/8,828 | 3,452/3,452 |
| FixedMathSharp | ReleaseLean | 2,687 + 8 Chronicler | 47,951/47,951 | 8,828/8,828 | 3,448/3,448 |
| GridForge | Release | 844 | 8,861/8,861 | 3,787/3,787 | 1,115/1,115 |
| GridForge | ReleaseLean | 844 | 8,861/8,861 | 3,787/3,787 | 1,115/1,115 |
| Gravitas | Release | 3,950 | 56,093/56,093 | 15,906/15,906 | 5,341/5,341 |
| Gravitas | ReleaseLean | 3,895 | 56,091/56,091 | 15,906/15,906 | 5,340/5,340 |
| Trailblazer | Release | 2,467 + 65 adapter | 30,842/30,842 | 12,089/12,089 | 3,011/3,011 |
| Trailblazer | ReleaseLean | 2,405 + 65 adapter | 30,842/30,842 | 12,089/12,089 | 3,011/3,011 |

FixedMathSharp coverage includes its core and FluentAssertions assemblies;
the separate Chronicler tests run without contributing to that coverage gate.
Trailblazer reports merge core and Gravitas adapter coverage. These are local
Windows checks, not Linux CI or released-package validation.

Eight new literal containment cases pass on baseline and candidate and all
fail under a deliberate incorrect-scaling mutation. The restored implementation
passes all 38 focused relation tests. Independent source/proof, raw timing,
replay, binary-provenance and profile audits find no remaining actionable
issues. The guided-log parser's positive and malformed-record checks also pass.

Evidence is under `artifacts/benchmark005`: `ordinary-control-*.log`,
`ordinary-control-summary.json`, `control-{before,after}`, `control-hashes.json`,
the new `fms-containment-*` / `guided-*` captures, and `verification` build/test
logs and exact coverage reports. The controls' shared
generated runtime is intentionally not claimed to be bit-identical to the
historical parent snapshots.

#### Follow-up: per-edge rejection measured and withdrawn

On 2026-09-11, GridForge `GF-Benchmark-005` tested skipping exact intersection
against an individual footprint edge when both endpoints are strictly on the
same side of the ray's supporting line. Consecutive widened orientation signs
were reused, and mixed/zero signs retained the existing solver. The candidate
was correct in the reviewed cases but **was not retained**: its narrow gains
did not establish a useful, consistent improvement in complete guided frames.
The earlier whole-footprint rejection remains in place; there is no new runtime
change in this slice.

GridForge now has a `grid-planar-interval` benchmark for crossings, vertex
touches and one-raw strict misses on rectangles and both hex orientations.
Three-launch adaptive captures show hex touch means decreasing 3.7%/6.6%, but
crossing means changing +0.8%/-0.3%/+1.7% (flat hex/pointy hex/rectangle).
Unchanged flat-hex/rectangle strict-miss controls increase 3.7%/2.0%; they return
before the proposed guard. All-raw Actual means have the same directions.
These descriptive differences do not establish a universal regression,
statistical noise threshold or code-generation cause. GridForge's tracker
retains the complete micro comparison table and no-change decision; per-launch
distributions are in `artifacts/benchmark005/planar-edge-audit.json`.

The pointy-hex strict-miss **baseline is incomplete**: launch 2 reports a
`NullReferenceException` after 13 actual iterations, and launch 3 never runs.
`GF-Issue-006` retains the failing actual child/source/hash snapshot and two
successful direct frozen-runner replays. Those console-host replays are not
replacement parent-driven launches. The original capture has eight complete
cases, with 25 successful children and one failure; the candidate completes all
nine cases / 27 children. Exclude the partial baseline case from comparisons
and do not treat its unknown allocation diagnostic as zero. This is separate
from `TRB-Issue-119`; neither exception has an established cause or fix.

The guided comparison repeats the three-case protocol above on the same
Windows/.NET 8.0.29 host. Baseline source heads are Trailblazer `03b4975`,
GridForge `b3e60f3`, FixedMathSharp `e8a2ab5` and SwiftCollections `4b5715b`.
Only the GridForge planar-interval implementation changes in production source
for the experiment. Use `guided-ray-baseline` and `guided-ray-candidate` as
distinct artifact labels; all builds, micro runs and guided runs are serial.

Actual-only times, milliseconds; **candidate means the withdrawn experiment**:

| Case | Ordinary median before / candidate | Periodic median before / candidate | Whole 64-frame block median before / candidate |
| --- | ---: | ---: | ---: |
| A*/100 | 2.444 / 2.445 | 119.628 / 116.655 | 626.401 / 611.927 |
| Flow/100 | 3.256 / 3.288 | 95.537 / 94.493 | 578.179 / 575.558 |
| Flow/500 | 18.252 / 19.393 | 398.497 / 401.301 | 2,683.747 / 2,745.125 |

Whole-block medians change **-2.3% / -0.5% / +2.3%**. Observed full-frame
P99 changes **122.592 / 98.003 / 415.668 ms** to
**118.611 / 95.329 / 418.483 ms**. Maximum changes
**125.781 / 100.410 / 426.656 ms** to **119.799 / 101.762 / 429.244 ms**.
Each case still has **576/576 actual frames above 2 ms** and **36/576 above
31.25 ms**, all at periodic positions 0/16/32/48. Flow/500 ordinary medians
are higher in all three ordinal candidate launches (+2.0% to +7.4%). Whole-block
directions vary across launches for every case. These correlated observations
are not randomized matched pairs; no causal ordinary-frame regression is claimed.

Each version has 27 actual blocks / 1,728 actual frames, plus nine warmup and
nine diagnostic blocks. Independent audit verifies all 45 records / 2,880
exported frames per version, exact Int64 replay across versions/stages,
zero current-thread frame allocations and collection-change masks, and all
timed operations against full BDN JSON. All 18 guided children exit cleanly;
the six A* launches add watch evidence, not a resolution of `TRB-Issue-119`.

Actual guided child archives each contain 63 files. Only GridForge and the
benchmark DLL/PDB pairs differ; the generated guided runner is byte-identical.
Portable-PDB document checks show only
`GridCellGeometry.NavigationBodySegment.cs` changed among authored source
inputs. All 110 GridForge and 200 FixedMathSharp authored documents match the
corresponding micro capture for each variant. These are actual-child source and
binary checks, not historical parent-output attribution or proof of identical
native compilation.

Eight new literal GridForge cases retain reversed/closing-edge crossings,
vertex boundaries and exact raw rounding. All pass on unchanged and candidate
runtime; an intentionally wrong whole-prism-rejection mutation fails all eight.
A separate 33,324-query frozen-binary probe returns identical booleans/raw
intervals across both variants, including extreme-coordinate and one-raw cases.
The runtime candidate is removed; the behavior checks, benchmark fixture and
investigation evidence remain. Independent source/proof and evidence reviews
support that disposition.

Full local-stack Release and ReleaseLean validation passes after withdrawing
the guard:

| Repository | Passing tests, Release / Lean | Covered lines | Covered branches | Fully covered methods |
| --- | ---: | ---: | ---: | ---: |
| GridForge | 852 / 852 | 8,861/8,861 | 3,787/3,787 | 1,115/1,115 |
| Trailblazer, including adapter | 2,467 + 65 / 2,405 + 65 | 30,842/30,842 | 12,089/12,089 | 3,011/3,011 |

Both configurations build both library targets with zero warnings/errors.
These are local Windows checks, not Linux CI or released-package validation;
FixedMathSharp and Gravitas did not change and their suites were not rerun in
this slice. Trailblazer coverage merges its core and Gravitas adapter reports.
An additional final restored-source GridForge run passes the same Release/Lean
gates and all **849 Debug tests**, with zero build warnings/errors. The guided-
log parser's positive and malformed-record behavior checks also pass.

Evidence remains under `artifacts/benchmark005`: `planar-edge-*`,
`guided-ray-*`, `edge-source-{baseline,candidate}`, `planar-replay-*`,
`ray-guard-mutation.log`, `ray-focused-*.log`, `ray-verification`,
`ray-restored-gridforge` and `ray-parser-tests.log`.
The micro audit explicitly distinguishes a known incomplete baseline from
successful integrity checks; it does not silently accept failed measurements.

**Next hypothesis at that checkpoint:** Reduce repeated transformed-vertex work in
FixedMathSharp containment, independently of the rejected edge guard. The prior
measured-root profile remains relevant to the unchanged committed runtime; no
new speedup is promised. Preserve full-domain wide arithmetic, closing-edge
and early-exit behavior, and existing caller validation. Candidate enumeration,
sparse snapshots, geometry-failure order and synchronous LOS cadence remain
constraints, not performance knobs. `TRB-Benchmark-005` remains active.

#### Follow-up: reuse wide rotated endpoints inside containment

On 2026-09-13 UTC, keep the one-method FixedMathSharp change that carries each
rotated endpoint into the next polygon edge and widens point-minus-origin once.
Wide rotation is linear without scalar rounding, so subtracting the rotated
endpoints produces exactly the previous edge. Full-domain intermediates fit
`Signed192` and the determinant fits `Signed320`. Authored edge order, the closing
edge, earliest rejection and public validation remain unchanged. No cache, new
API, candidate pruning, budget change or deferred LOS recheck is introduced.

Fresh serial Release captures use the existing 100x100 wall-detour fixture,
32 Hz clock, synchronized 16-frame rechecks, three launches per case and three
actual 64-frame blocks per launch. The machine/runtime remain Windows 11,
i7-9700K, .NET 8.0.29 and BDN 0.15.8. Baseline source heads are Trailblazer
`5841b26`, GridForge `b19f373`, FixedMathSharp `e8a2ab5`, SwiftCollections
`4b5715b` and Gravitas `42af506`. The only runtime edit is containment in FMS.

| Case | Ordinary median, before -> after | Recheck median, before -> after | All-frame P99, before -> after | 64-frame block median, before -> after |
| --- | ---: | ---: | ---: | ---: |
| A*/100 | 2.492 -> 2.489 ms | 118.644 -> 107.127 ms | 119.746 -> 109.664 ms | 628.478 -> 580.658 ms (-7.6%) |
| Flow/100 | 3.337 -> 3.132 ms | 96.029 -> 86.388 ms | 98.386 -> 88.019 ms | 574.462 -> 526.588 ms (-8.3%) |
| Flow/500 | 18.277 -> 16.751 ms | 392.543 -> 353.334 ms | 410.771 -> 368.822 ms | 2,697.504 -> 2,432.333 ms (-9.8%) |

All nine corresponding launch-level block and recheck medians decrease.
Ordinary A* is effectively unchanged in aggregate and mixed by launch; do not
claim every kind of frame improved. All-frame maxima decrease from
125.908 / 100.961 / 431.662 ms to 112.192 / 91.839 / 383.899 ms. No sample is
trimmed. Each capture completes all nine children, 27 actual, nine warmup and
nine diagnostic blocks. Independent audit verifies all 45 records / 2,880
frame checksums across versions as exact Int64 values, with zero frame bytes
and collections. Timing summaries use the 1,728 actual frames per version.
The whole block includes benchmark instrumentation/validation; it is not a
per-frame budget. All 36 actual recheck frames per case still exceed 31.25 ms.

The executed-child archives each contain 63 files; only FixedMathSharp and
benchmark DLL/PDB pairs differ. Generated source/project/build files match.
Portable-PDB document checks confirm the sole authored-source difference is
`WideConvex2dRelations.cs`; all benchmark and downstream source inputs match.
This is a normal rebuilt comparison, not proof of identical native compilation.

**Incomplete microbenchmarks:** Both separately labeled unchanged FMS baselines
fail in `Outside(4 vertices, 30 degrees)`, launch 2: one native access violation,
one managed NRE in `GetWorldPoint`. Each executes only 23/24 planned children.
Neither capture, including its partial statistics, is used for performance
comparison. No candidate microcomparison or isolated-math speedup is claimed.
FMS tracks this as `FMS-Issue-018`; one frozen-child diagnostic replay with
first-chance native-fault capture passes without a dump. It changes hosting and
debugger timing and does not repair either baseline or establish a fix. The
separate `TRB-Issue-119` and `GF-Issue-006` were subsequently closed as unreproduced,
without a proven common cause or fix; their trackers retain the evidence.

**Remaining work:** A fresh five-block Flow/100 profile using the archived
candidate binaries attributes 58.5% of measured-root sampled time to direct
heading, 28.7% to guide sampling and 12.7% elsewhere. Within direct heading,
`GridTracer.TraceIntervalsInto` is 43.2% of the root inclusive and planar interval
calculation 27.0%; direct-heading containment is 9.8%. Guide-sampling body-anchor
validation is a separate 10.9%. These nested shares overlap and are approximate stack
samples, not exact call counts or independently additive savings. All five
profile blocks retain matching frame checksums and zero frame allocation.

Next, inspect repeated endpoint/edge work in the remaining planar-interval path
for a measured consolidation, preserving exact raw interval results and failure
order. Do not revive the rejected per-edge guard or add speculative public
geometry machinery. Keep Flow sampling as its own measured cost. This slice
improves the existing behavior; it does not close `TRB-Benchmark-005` or make
the stress fixture fit a fixed frame.

Evidence is retained under `artifacts/benchmark005`: `guided-vertex-*`,
`vertex-source-audit.json`, `vertex-profile-*`, `fms-vertex-baseline*`,
`fms-vertex-fault-probe` and the eight new FMS boundary cases. Deliberately
omitting the closing edge fails all six new closing-edge cases. Source/proof
and Ponytail reviews find no actionable issue in the containment change.

Full local-stack solution builds and tests pass in Release and ReleaseLean,
with zero build warnings/errors and exact reachable coverage:

| Repository | Tests, Release / Lean | Covered lines, Release / Lean | Covered branches | Fully covered methods, Release / Lean |
| --- | ---: | ---: | ---: | ---: |
| FixedMathSharp core + Chronicler | 2,716 + 8 / 2,695 + 8 | 47,856 / 47,949 | 8,828 | 3,452 / 3,448 |
| GridForge | 852 / 852 | 8,861 / 8,861 | 3,787 | 1,115 / 1,115 |
| Gravitas | 3,950 / 3,895 | 56,093 / 56,091 | 15,906 | 5,341 / 5,340 |
| Trailblazer core + adapter | 2,467 + 65 / 2,405 + 65 | 30,842 / 30,842 | 12,089 | 3,011 / 3,011 |

Every listed covered count equals its total. FMS coverage includes
FluentAssertions, not its separate Chronicler package; Trailblazer merges core
and adapter coverage. Both library targets build. These are local Windows
checks, not Linux CI or released-package validation.

The first FMS Lean run failed its unchanged product-comparison allocation guard
at 2,208 bytes. A focused test-only correction uses the repository's existing
warmed-allocation helper for one shared 64-iteration operation; exact zero bytes
and checksum assertions remain. An intentional allocation mutation fails at
5,632 bytes and is removed. `FMS-Issue-019` retains the original burst without
allocator attribution or a claim that flakiness is cured. The failed first
matrix remains in `vertex-verification`; all final green logs/reports are in
`vertex-verification-final`. No new test project, CI, runner framework or runtime
workaround is added.

#### Follow-up: profile the remaining planar-interval work

On 2026-09-13 UTC, a profiling-only pass refreshes the baseline after the
endpoint-reuse changes were committed. No runtime, test, benchmark, dependency,
budget or LOS-cadence change is made. Source heads are Trailblazer `864225a`,
GridForge `b19f373`, FixedMathSharp `eec40bf`, SwiftCollections `4b5715b` and
Gravitas `42af506`. The same Windows/i7-9700K/.NET 8.0.29 local-source Release
protocol runs serially, without competing builds, tests or profiles.

| Case | Ordinary median | Recheck median | All-frame P99 | All-frame maximum | 64-frame block median |
| --- | ---: | ---: | ---: | ---: | ---: |
| A*/100 | 2.420 ms | 105.639 ms | 107.088 ms | 115.947 ms | 571.505 ms |
| Flow/100 | 3.060 ms | 88.105 ms | 90.970 ms | 94.324 ms | 539.468 ms |
| Flow/500 | 16.857 ms | 354.757 ms | 366.528 ms | 396.471 ms | 2,441.737 ms |

This is a refreshed baseline, not another optimization or a before/after claim.
All nine children complete: 27 actual, nine warmup and nine diagnostic blocks.
The audit retains all 45 records / 2,880 frame checksums, with zero measured
frame allocation and collections; timings use the 1,728 actual frames. Every
case still has 36/36 actual recheck frames above 31.25 ms. No outlier is removed.
Whole-block timings include benchmark instrumentation/validation, not just the
fixed frames.

Separate profiles reuse all 63 files from that executed child, adding only the
existing probe entry point and its source copy. Portable-PDB checks match the
authored benchmark and five local runtime assemblies' source documents to the
current checkout. Profiles capture 20 A*/100, 20 Flow/100 and ten Flow/500
blocks, excluding setup/preparation from the `RunMeasured` attribution root.
All 50 blocks / 3,200 frame checksums match the baseline exactly as Int64 values,
with zero frame allocation and collections. These longer profiles confirm the
earlier Flow/100 signal across the other selected workloads:

| Sampled share of the measured root | A*/100 | Flow/100 | Flow/500 |
| --- | ---: | ---: | ---: |
| Direct-heading work, inclusive | 66.4% | 58.8% | 50.5% |
| Its `TraceIntervalsInto`, inclusive | 39.8% | 45.5% | 37.0% |
| Its planar interval calculation, inclusive | 25.1% | 27.4% | 23.5% |
| Containment, across all callers | 10.5% | 10.2% | 11.0% |
| Direct-heading segment intersection, inclusive | 7.3% | 7.1% | 5.9% |
| Flow guide-sampling body-anchor validation, inclusive | n/a | 12.9% | 12.9% |

Nested rows overlap; they are approximate sampled attribution, not additive
savings or exact invocation counts. Profiles cover about 13.1 / 12.2 / 28.9
seconds of measured-root sampled time. This root includes benchmark validation
and replay hashing outside the inner host-frame timer. Profiles are not timing
comparisons with the unprofiled baseline. Absence of a distinct A* sampling
stack is not a claim that A* sampling is free.

**Next experiment:** Specialize exact zero-rotation containment privately inside
FixedMathSharp's existing implementation. GridForge's endpoint and prism checks
use the no-rotation overload, which currently still constructs a rotation frame
and performs general wide vertex rotation. At zero rotation, the determinant
can use widened raw differences directly: the current determinant is the same
expression multiplied by the positive scale squared. Preserve vertex-count
validation, both windings, repeated/collinear and closing edges, and earliest
mixed-sign rejection. Never narrow `point - origin - offset` or reconstruct
world vertices through saturating scalar arithmetic. Keep nonzero rotation
unchanged and use the existing rotated benchmark cases as controls. This is a
source-supported hypothesis, not implemented or measured as a speedup here.

Streamed interval extrema can separately replace the small parameter array and
deduplication pass: duplicates do not affect min/max. It is lower priority
because it leaves the measured wide math intact. Reusing supporting-line signs
would add bookkeeping, and those signs cannot replace endpoint containment
predicates. Neither warrants bundling into the first experiment. The rejected
per-edge guard remains rejected; no new geometry API, cache, framework or CI
project is proposed.

Containment alone cannot explain enough of the measured cost to make the stress
fixture fit a fixed frame. Remeasure complete guided frames after the focused
experiment, then revisit remaining interval/tracer work and the separate Flow
body-validation cost. `TRB-Benchmark-005` stays active. No historical exception
is reproduced or resolved by these successful captures.

Evidence: `artifacts/benchmark005/guided-interval-baseline*`,
`interval-profile-*`, `interval-source-audit.json`, `collect-interval-profiles.ps1` and
`audit-interval-profiles.ps1`. The Release benchmark build passes with zero
warnings/errors. Full unit/coverage and Lean matrices are not rerun in this
profiling-only pass; the preceding committed-source validation remains the
historical record, not a new validation claim.
Independent raw-evidence/source review verifies the results and attribution;
the overview now makes the measured-root denominator explicit. The Ponytail
review finds no unnecessary scope in the proposed next experiment.

#### Follow-up: remove the measured geometry work

On 2026-09-13 UTC, the coordinated working trees implement the next reductions
against GridForge `b19f373`, FixedMathSharp `eec40bf` and Trailblazer `3bf1b87`.
The benchmark source is unchanged. Public APIs, query budgets, candidate
accounting, dependencies and the default synchronous 16-frame LOS cadence stay
unchanged.

- **GridForge (`GF-Benchmark-006`):** Preserve admission against the complete
  address range, but narrow rectangular candidate geometry to conservative
  per-column Z ranges. Use actual cell centers, closed boundaries and guarded
  rounding; retain Y candidates and fall back for horizontal/vertical rays,
  unrepresentable arithmetic and unsupported topology. Rectangular containment
  uses canonical closed bounds. Eligible rectangular interval queries use exact
  slab comparisons before rounding only the selected entry/exit parameters.
- **FixedMathSharp:** Zero-angle convex containment uses widened raw differences
  instead of general rotation. Raw segment endpoint-distance comparisons reuse
  the existing exact strict capsule predicate, removing the unused rational
  projection bridge. For a nondegenerate endpoint-authored 2D capsule, a
  closed-contained start and strictly contained end return `[0,1]` without a
  boundary solve. Defer unused dot products until needed; end-boundary,
  zero-axis and rotated/general fallback paths remain.
- **Trailblazer:** Flow sampling reuses the existing cache's exact immutable-root
  dependency proof within one call instead of walking the same stamp three or
  four times. Changed roots still require full comparison. Every live payload
  generation/invalidation lookup and world-sequence check stays at its existing
  boundary. The held guide lock fixes payload identity; no retained proof,
  new cache or public API is needed.
- **Compatibility correction during review:** An early column candidate skipped
  horizontal collinear contacts whose extrapolated parameter rounds onto a
  finite endpoint. Literal forward/reverse regressions now preserve `[1,1]` /
  `[0,0]` through the original horizontal path. The intermediate `column`
  capture predates this correction and is not the final source. No known
  regression is left open or hidden by a changed expectation.

The serial Windows/i7-9700K/.NET 8.0.29 Release protocol is unchanged. Each
capture has three fresh launches per selected case, one warmup and three actual
64-frame blocks per launch, plus diagnostic blocks. The final `flow-proof`
capture and refreshed `interval-baseline` compare as follows:

| Case | Ordinary median before / after | Recheck median before / after | All-frame P99 before / after | 64-frame block median before / after |
| --- | ---: | ---: | ---: | ---: |
| A*/100 | 2.420 / 2.070 ms | 105.639 / 28.325 ms | 107.088 / 28.912 ms | 571.505 / 238.710 ms |
| Flow/100 | 3.060 / 1.303 ms | 88.105 / 19.141 ms | 90.970 / 19.810 ms | 539.468 / 153.375 ms |
| Flow/500 | 16.857 / 7.442 ms | 354.757 / 90.386 ms | 366.528 / 94.696 ms | 2,441.737 / 801.356 ms |

Recheck reductions are **73.2% / 78.3% / 74.5%**; whole-block reductions are
**58.2% / 71.6% / 67.2%**. Blocks include validation/hashing outside the host
frame timer; dividing their durations by 64 does not establish frame latency.
Actual timing uses 1,728 frames per capture, with no outlier removal. These are
descriptive serial local measurements, not randomized paired trials or a
cross-platform guarantee. A*/500 remains outside this selected capture.

Intermediate captures isolate meaningful steps. In particular, `distance` to
`slab` changes exactly one authored GridForge runtime document: recheck medians
improve 27.5% / 38.8% / 35.6%, with improvement in all nine launch medians.
`slab` to `endpoints` combines the final raw-distance and capsule changes in
FixedMathSharp; do not attribute their gains separately. Ordinary A* is
effectively unchanged in that last step (+0.216%); ordinary timing does not
improve uniformly across every intermediate launch.

The subsequent `endpoints` to `flow-proof` step changes only the Flow guide
lease in authored runtime source. Ordinary Flow/100 and Flow/500 medians move
from **1.590 / 9.671 ms** to **1.303 / 7.442 ms**; their block medians move from
**177.332 / 967.227 ms** to **153.375 / 801.356 ms**. The unchanged A* control
also moves (ordinary **2.255 to 2.070 ms**, block **254.771 to 238.710 ms**).
Do not attribute that control movement, or every captured Flow difference,
uniquely to the proof-reuse patch.

The final independent audit verifies baseline, `endpoints` and `flow-proof`:
27 successful children, 135 properly staged records and **8,640 exact
signed-Int64 frame checksums**, with zero measured frame allocation/GC. Raw
summaries and full BDN measurements agree. All 189 retained child files and
18 PE/PDB identities verify; all 697 final authored source hashes match the
checkout. Baseline to final changes nine runtime documents (FMS five,
GridForge three, Trailblazer one). Benchmark and Swift sources are unchanged;
FMS/GridForge DLLs and PDBs are byte-identical between the last two captures.
Earlier geometry-stage audits remain in `guided-final-endpoints-review-audit.json`;
the final extension is `guided-flow-proof-review-audit.json`.

**Remaining acceptance:** Final rechecks above 31.25 ms are **0/36 A*/100,
0/36 Flow/100 and 36/36 Flow/500**; maxima are **29.805 / 20.400 / 97.517 ms**.
Ordinary frames all fit 31.25 ms; all 540 Flow/100 ordinary frames also fit
the smaller 2 ms navigation allowance. That allowance still has misses in
the other cases and all rechecks. Keep `TRB-Benchmark-005` active; neither a
budget increase nor
spreading/skipping LOS checks is used to manufacture acceptance. A separate
`endpoints` Flow/100 profile, before the Flow proof-reuse patch, puts planar
interval calculation at about 1.5% of sampled `RunMeasured` time versus 27.4%
before, and tracing at 8.9% versus
45.5%. The original geometry bottleneck is substantially reduced, not evidence
that all guided-frame costs are solved. Shares overlap and include benchmark
validation; they are not additive pure-frame savings.

Tests cover full-domain differences, one-raw boundaries, degenerate/reversed
segments, rounded tangencies, exact interval misses, sparse candidates and
unchanged capacity/failure precedence. Deliberate broken closing-edge,
narrowed-difference, rounded-slab and capsule-boundary mutations fail the new
behavior tests, then pass with the correct implementation restored. Independent
correctness and Ponytail reviews find no remaining actionable issues. No new
test project, CI framework, public geometry API or cache is added.
Three additional Flow cases cover publication after initial validation and
exact cache invalidation during a rejoin. Removing the acquired-graph check or
the final cache lookup makes sampling incorrectly succeed and the new tests
fail, as their mutation runs demonstrate. The first characterization run's
wrong Right heading assertion was corrected from the fixture's authored `(3,0,0)` to
`(0,0,0)` route; that retained failure is a test-authoring error, not a runtime
regression. Restored focused Release/Lean selections each pass 200 tests.

**Full local validation:** All four solutions build both library targets with
zero warnings/errors in Release and ReleaseLean against `UseLocalLsfStack=true`.
Every configured line, branch and fully covered method is covered exactly,
without new exclusions or relaxed gates. Counts below are both covered and
total; `+` identifies the separate integration-test project.

| Repository / configuration | Passed tests | Lines | Branches | Fully covered methods |
| --- | ---: | ---: | ---: | ---: |
| FixedMathSharp Release | 2,744 + 8 | 47,868 | 8,846 | 3,453 |
| FixedMathSharp ReleaseLean | 2,723 + 8 | 47,961 | 8,846 | 3,449 |
| GridForge Release | 887 | 8,957 | 3,857 | 1,118 |
| GridForge ReleaseLean | 887 | 8,957 | 3,857 | 1,118 |
| Gravitas Release | 3,950 | 56,093 | 15,906 | 5,341 |
| Gravitas ReleaseLean | 3,895 | 56,091 | 15,906 | 5,340 |
| Trailblazer Release | 2,470 + 65 | 30,847 | 12,091 | 3,011 |
| Trailblazer ReleaseLean | 2,408 + 65 | 30,847 | 12,091 | 3,011 |

The four-repository matrix passes after the geometry changes. Trailblazer's
complete matrix passes again after its proof-reuse change; upstream source is
unchanged between those matrices. These are local Windows source-stack checks,
not Linux CI, released-package validation or release authorization.

Evidence stays under `artifacts/benchmark005`: `guided-{zero-angle,column,
rectangle,distance,slab,endpoints,flow-proof}*`, independent audits,
`endpoints-profile-*`, focused/mutation logs, `reduction-verification` and
`flow-proof-verification`.
Use the existing guided-frame command above with a distinct artifact directory
and `UseLocalLsfStack=true`; timings and full verification run serially.
Historical benchmark exceptions and incomplete microcaptures remain separate
evidence, without a claimed common cause or fix.

#### Follow-up: skip membership lookup when no structural scope is closed

On 2026-09-13 UTC, the next Trailblazer-only reduction is measured against
committed `a0edce3`, with GridForge `847458b` and FixedMathSharp `c8d343c` unchanged.
`IsSurfaceAddressClosed` now checks the two immutable closure-set counts before
resolving address/medium membership. When both are empty, neither can contain
the resolved component. Close-all remains the first check; selective closures
still use the original exact lookup and both sets. This adds two conditions,
not a cache, retained state, public API or altered work budget.

Fresh `flow-proof-profile-*` captures motivated the change: in Flow/500,
`MapIntervals` accounts for 8.54% inclusive / 4.35% exclusive sampled root time,
and its passability call includes a redundant closure membership lookup in the
normal open graph. Sampled shares include benchmark validation and overlap;
they do not predict exact frame savings.

The same serial guided-frame protocol compares a fresh committed-code
`map-baseline` capture with `open-closure`. The baseline name reflects the
initial map-lookup investigation; no map-lookup cache is included in the patch.

| Case | Ordinary median before / after | Recheck median before / after | All-frame P99 before / after | 64-frame block median before / after |
| --- | ---: | ---: | ---: | ---: |
| A*/100 | 2.202 / 2.170 ms | 29.367 / 27.391 ms | 29.857 / 27.782 ms | 249.428 / 241.312 ms |
| Flow/100 | 1.316 / 1.310 ms | 19.874 / 18.109 ms | 21.204 / 19.196 ms | 161.278 / 152.989 ms |
| Flow/500 | 7.994 / 7.581 ms | 92.917 / 87.968 ms | 97.833 / 92.413 ms | 851.097 / 802.301 ms |

Recheck medians improve **6.7% / 8.9% / 5.3%**; block medians improve
**3.3% / 5.1% / 5.7%**. Ordinary A*/100 and Flow/100 medians move only slightly;
do not claim a uniform ordinary-frame improvement. These remain descriptive
serial Windows/i7-9700K/.NET 8.0.29 measurements, not randomized trials or
cross-platform guarantees. No outliers are removed, and A*/500 is not measured.

**Acceptance remains incomplete.** Rechecks exceeding 31.25 ms change from
**2 / 0 / 36** to **0 / 0 / 36**, out of 36 per case. Candidate maxima are
**28.643 / 20.572 / 93.705 ms**. All ordinary frames remain within 31.25 ms;
only Flow/100 also fits the 2 ms navigation allowance throughout its ordinary
frames. Keep `TRB-Benchmark-005` active. Geometry, dependency/world freshness,
failure ordering and the synchronous 16-frame LOS cadence are unchanged.

The independent audit verifies all 18 child executions and 90 staged records,
including exact equality of all 2,880 cross-capture Int64 frame-checksum pairs
and zero measured frame allocation/GC. Both 63-file child manifests rehash
correctly. Portable PDBs identify exactly one changed runtime source document,
`NavigationWorldGraph.cs`, matching the checkout; benchmark source and upstream
binaries are unchanged. Candidate recheck launch-median ranges are below the
baseline ranges in every case, while ordinary-frame ranges overlap.

The existing medium-closure behavior test now runs for primary-only and
additional-only ownership and verifies reopening without mutating a retained
closed snapshot. A deliberate dropped-additional-root mutation fails the new
row, then all 273 focused tests pass with the correct implementation restored.
Independent correctness/Ponytail review finds no actionable issue. No upstream
source, benchmark case, CI framework or coverage exclusion changes.

The complete Trailblazer solution builds both library targets in Release and
ReleaseLean against the local source stack with zero warnings/errors. Tests
pass **2,471 + 65** and **2,409 + 65**, respectively. Both configurations retain
exact **100% line/branch/fully covered method coverage**: **30,849 / 12,095 /
3,011** covered and total, including the adapter assembly. No upstream source
is changed or claimed newly validated by a separate upstream test matrix.

Evidence is retained under `artifacts/benchmark005/guided-{map-baseline,
open-closure}*`, `flow-proof-profile-*`, `closure-mutation-red.log`,
`closure-focused-green.log`, `guided-open-closure-review-audit.md` and
`open-closure-verification`.

#### Follow-up: inspect semantic cost without rebuilding node geometry

On 2026-09-13 UTC, the next pass starts from Trailblazer `378247d`, with
GridForge `847458b`, FixedMathSharp `c8d343c` and SwiftCollections `4b5715b`
unchanged. The retained change is a small cleanup, **not a demonstrated
guided-frame performance improvement**.

`NavigationRayWork.IsSemanticCostNeutral` needs only the destination cell's
enter cost and area rule. It now calls the existing effective-cell resolver
instead of reconstructing a complete node state and prism. Every caller has
already mapped and admitted that exact target against the same immutable graph.
Overlay, baked and default-cell precedence remain intact; live-world freshness,
closure admission, dependency recording, cost overflow and work meters are
unchanged. There is no cache, added state, public API or scheduling change.

The existing surcharge theory now also tests overlay cell/area costs in Solid,
Gas and Liquid, with exact traversal cost and non-neutrality assertions. A
deliberate baked-only lookup fails all six new successful overlay cases; the
effective-cell implementation passes. Overlay overflow is covered too.
Independent correctness/Ponytail review finds no actionable issue.

The same guided-frame protocol runs original / candidate / original control /
identical candidate confirmation, with three launches per case and no trimming.

| Case | Initial recheck median, original / candidate | Repeat recheck median, original / candidate |
| --- | ---: | ---: |
| A*/100 | 27.371 / 26.546 ms | 26.303 / 26.613 ms |
| Flow/100 | 18.401 / 17.778 ms | 17.716 / 17.690 ms |
| Flow/500 | 86.098 / 84.381 ms | 85.281 / 85.896 ms |

The initial apparent **3.0% / 3.4% / 2.0%** recheck gains do not survive the
control. Repeat ordinary medians move from **2.104 / 1.263 / 7.293 ms** to
**2.115 / 1.299 / 7.340 ms**; all three repeat block medians also rise slightly.
These serial observations do not establish a repeatable speedup or regression.
Do not add the initial percentages to earlier improvements. Flow/100 has
**1 / 18 / 30 / 1** ordinary frames above 2 ms across the four captures, so even
that ordinary-frame allowance is not uniformly met. All ordinary frames remain
below 31.25 ms; every capture still has **0 / 0 / 36** rechecks above that limit.
`TRB-Benchmark-005` remains open.

The existing isolated ray cases also give mixed, effectively flat results.
Original / candidate medians are **11.447 / 11.525 ms** for Long,
**0.887 / 0.867 ms** for Short and **0.3667 / 0.3668 ms** for SparseBlocked.
These use three launches, three warmups, nine actual iterations and 32
invocations per iteration, with candidate captured before original control.
Short and SparseBlocked receive BenchmarkDotNet's short-iteration warning;
SparseBlocked evaluates no edges and is an unchanged-path control. No isolated
speedup or extrapolation to guided frames is claimed.

Other investigated shortcuts are not retained: map-local lookup reuse and
early continuation/finish guards have no convincing full-frame benefit. The
world-sequence lock is unchanged: its writer protocol mutates state both before
and after incrementing the sequence, so an atomic getter alone is not equivalent.
No new runtime correctness issue, upstream change or benchmark/CI framework is
introduced.

Independent evidence review verifies all four guided captures, 8,640 exact
cross-capture Int64 checksum pairs, zero observed frame allocation/GC, and all
63-file child manifests. Original/control runtimes are byte-identical, as are
candidate/confirmation runtimes. Portable PDBs identify only
`NavigationRayWork.cs` as changed runtime source; benchmark source and upstream
runtime files are unchanged. This is local Windows/.NET 8.0.29 evidence, not
Linux, released-package or full-gameplay acceptance.

The complete Trailblazer solution builds both library targets in Release and
ReleaseLean against the local source stack with zero warnings/errors. Core and
adapter tests pass **2,478 + 65** and **2,416 + 65**, respectively. Both retain
exact **100% line/branch/fully covered method coverage**: **30,847 / 12,095 /
3,011** covered and total. No coverage exclusion changes; no separate upstream
test matrix is claimed for this Trailblazer-only change.

Evidence remains under `artifacts/benchmark005`: `guided-ray-{local-baseline,
map-local,unreached,finish,semantic,semantic-control,semantic-confirm}*`,
`semantic-ray-{candidate,control}*`, `ray-semantic-*-{red,green}.log`,
`guided-ray-semantic-review-audit.md` and `ray-semantic-verification`.

#### Follow-up: reuse a bound Flow guide's successful graph proof

On 2026-09-13 UTC, a fresh guided-frame profile against Trailblazer `81e0aab`
identifies repeated immutable dependency walks in Flow status and sampling.
Those walks account for about 14% / 16% of the sampled 100 / 500-agent operation
root. That root includes benchmark validation outside the inner host-frame
timer; these shares are attribution, not predicted frame-time savings.
GridForge `847458b`, FixedMathSharp `c8d343c`, SwiftCollections `4b5715b` and
Gravitas `42af506` remain unchanged.

`NavigationFlowFieldGuideLease` now remembers the graph version of its last
successful dependency validation. A bound lease fixes store and immutable
payload identity; a store only publishes strictly increasing versions. One
`long`, cleared on bind/detach, avoids retaining an old graph or repeating its
proof. Each boundary still checks the active payload generation, cache
invalidation and live world stamp. A new graph version revalidates dependencies;
graph acquisition, final publication/world checks, work meters, transition
ownership and the synchronous 16-frame LOS cadence are unchanged. This does not
cache an overall successful guide status or remove world synchronization.

The original / candidate / original control / candidate confirmation protocol
uses three launches per case, one warmup, three actual and one diagnostic
64-frame block per launch. The second comparison confirms the first:

| Case | Repeat ordinary median, original / candidate | Repeat LOS-recheck median, original / candidate | Repeat complete-block median, original / candidate |
| --- | ---: | ---: | ---: |
| A*/100 (unchanged control) | 2.080 / 2.151 ms | 26.657 / 26.703 ms | 232.967 / 237.221 ms |
| Flow/100 | 1.267 / 0.839 ms | 17.714 / 16.642 ms | 143.018 / 115.924 ms |
| Flow/500 | 7.206 / 4.893 ms | 84.547 / 79.139 ms | 764.165 / 603.932 ms |

The initial ordinary medians are 1.230 / 0.851 ms for Flow/100 and
7.588 / 4.853 ms for Flow/500. Across both comparisons, ordinary Flow medians
improve **31-36%**, LOS rechecks **6-10%**, and complete blocks **19-24%**.
Complete blocks include untimed-per-frame validation and must not be presented
as containing-frame timings. The unchanged A* ordinary median moves -3.3% then
+3.4%; no A* speedup is attributed to this Flow-only change.

No outliers are trimmed. Flow/100 ordinary frames above 2 ms number
**2 / 0 / 18 / 49** out of 540 per capture. Confirmation ordinary P99 is
**2.124 ms**, maximum **2.253 ms**; its median improvement does not establish
2 ms tail acceptance. Every capture still has **0 / 0 / 36** of each case's
36 LOS rechecks above 31.25 ms. All ordinary frames are below 31.25 ms, but
500-agent Flow ordinary medians remain above the 2 ms allowance.
`TRB-Benchmark-005` stays active. This is substantial headway without a major
refactor, not a solution to the remaining large synchronous-ray spikes.

Behavior tests warm a proof before compatible/incompatible publication,
same-root world mutation and cache reset/removal/disposal. A pooled guide
rebound to another store rejects an incompatible root whose numeric version
matches its old proof. Deliberately bypassing live checks fails the invalidation
tests; omitting both proof resets specifically fails the pooled-store test.
Existing publication-race, transition, budget and zero-allocation tests remain.
Independent correctness/Ponytail and evidence reviews find no actionable issue.

The complete Trailblazer solution builds both library targets with zero
warnings/errors. Release passes **2,482 core + 65 adapter tests**; ReleaseLean
passes **2,420 + 65**, no failures or skips. Both retain exact **100% coverage**:
**30,853/30,853 lines, 12,097/12,097 branches and 3,011/3,011 fully covered
methods**, with unchanged coverage settings. No new runtime correctness issue,
upstream edit, public API, benchmark project or CI framework is introduced.

Independent raw-log/BDN/export checks verify all **180 records / 11,520 frames**
(6,912 actual frames), exact cross-capture Int64 replay and zero observed frame
allocation/GC. All 252 archived file hashes validate. Original/control runtimes
are byte-identical, as are candidate/confirmation runtimes. Portable PDBs
identify only `NavigationFlowFieldGuideLease.cs` as changed source; benchmark
and upstream source are unchanged. This is local Windows/.NET 8.0.29 evidence,
not Linux CI, released-package or full-gameplay acceptance.

Ignored evidence is under `artifacts/benchmark005`: `guided-structure-baseline*`,
`structure-baseline-profile-*`, `guided-flow-version-{proof,control,confirm}*`,
`flow-version-*-mutation.log`, focused logs and `flow-version-verification`.
The existing capture/audit/verification scripts retain the protocol; no new
benchmark tooling is required for this slice.

#### Follow-up: admit traced cells without rebuilding their geometry

On 2026-09-13 UTC, the next profile against Trailblazer `866d9a7` places
roughly 10-11% of the measured Flow operation root in ray interval mapping.
Mapping discards the node state it requests, including reconstructed prism
geometry that the current GridForge trace has already proved representable.
The revised mapper reads the published effective cell and obstacle count,
reuses the exact component closure lookup and shares scalar admission with
`TraversalEvaluator`. Open component membership and exact captured physical
presence remain asserted invariants, not invented rejection branches.
Dependencies are still recorded before admission; identity/sequence checks,
failure precedence, negative proofs, work meters and live-world locks remain.
The mapper reads intervals by readonly reference, and ordinary edge validation
uses its existing evidence prism instead of constructing the same prism twice.

FixedMathSharp `c8d343c` supplies one additional measured change:
`CountLeadingZeroes` uses the exact integer `BitOperations.LeadingZeroCount`
under `NET8_0_OR_GREATER`. The `netstandard2.1` implementation is unchanged.
No public API, retained cache, package dependency or LOS cadence changes.
GridForge `847458b`, SwiftCollections `4b5715b` and Gravitas `42af506` are unchanged.

Serial original/final-candidate/original-control/final-confirmation captures
retain the same three-launch protocol: `baseline` / `span` is the initial pair
and `control` / `confirm` is the repeat pair (all with the `trace-state-` prefix).
The table uses the repeat pair; each
ordinary median has 540 actual frames, each LOS median 36, and each block median
nine complete operations. Blocks include validation outside the host-frame timer.

| Case | Repeat ordinary median, original / final | Repeat LOS median, original / final | Repeat complete-block median, original / final |
| --- | ---: | ---: | ---: |
| A*/100 | 2.208 / 2.129 ms | 27.499 / 25.091 ms | 242.997 / 229.679 ms |
| Flow/100 | 0.846 / 0.851 ms | 17.306 / 15.370 ms | 118.100 / 110.210 ms |
| Flow/500 | 5.223 / 5.051 ms | 81.639 / 73.603 ms | 636.793 / 596.292 ms |

Both comparisons improve LOS medians: **12.3% then 8.8%** for A*/100,
**13.0% then 11.2%** for Flow/100, and **9.8% then 9.8%** for Flow/500.
Repeat complete blocks improve **5.5% / 6.7% / 6.4%**. The initial Flow/100
ordinary improvement does not repeat and is not counted. Its ordinary P95
worsens in both pairs, from 1.529 / 1.448 ms to 2.017 / 1.833 ms; the final
confirmation has four ordinary frames above 2 ms, with a 2.308 ms maximum.
Flow/100 complete-block P95 also worsens in both pairs, from 161.205 / 152.483 ms
to 164.407 / 166.867 ms. Median improvements are not tail-acceptance claims.
No observations are trimmed, and the intermediate mapping/refined/native captures
are not pooled with final comparisons or claimed as independently additive wins.

All seven captures preserve exact Int64 replay and zero observed frame
allocation/GC across **315 records / 20,160 frames**, including 12,096 actual
frames. All **441** archived file hashes validate. Portable PDB authored hashes
match original/control and final/confirmation; only the two Trailblazer runtime
files and `Fixed64.Statics.cs` change. Benchmark and other upstream source inputs
are unchanged. Independent source/Ponytail and raw-evidence reviews accompany
the existing semantic, concurrency, deterministic replay and allocation gates.
Eleven new stationary-ray cases cover admitted and rejected profile boundaries,
published obstacles, and same-root closed-component `Stale` results. Deliberately
bypassing mapping admission makes all five scalar rejection cases fail.

Final local Release/ReleaseLean solution builds have zero warnings or errors.
Trailblazer passes **2,493 / 2,431** core tests plus **65** adapter tests in each
configuration, with no failures or skips. Both configured coverage reports
contain exactly **30,858/30,858 lines, 12,101/12,101 branches and 3,012/3,012 fully
covered methods**, without new exclusions. FixedMathSharp, GridForge and Gravitas
also pass their full Release/ReleaseLean suites and exact coverage gates.
Both `netstandard2.1` and `net8.0` library targets build. Direct checks of the four
FixedMathSharp assemblies execute 768 bit assertions; both portable helper IL
bodies match the archived original implementation byte-for-byte. These checks
run on the local .NET host, not on Mono or a game engine.

`TRB-Benchmark-005` remains active: every 500-agent LOS recheck still exceeds
31.25 ms, and its ordinary median still exceeds the 2 ms navigation allowance.
The final profile removes most discarded node/prism reconstruction from mapping,
but mapping, candidate collection, interval geometry and chain validation still
run per ray. The next structural investigation should reduce repeated trace
preparation/data movement while preserving complete-trace failure priority and
dependency evidence. A stop-at-first-wall shortcut or an unlocked world stamp
would change those contracts; neither is part of this improvement. Sampled
world-getter attribution alone is not proof of removable lock overhead.

Ignored evidence: `artifacts/benchmark005/guided-trace-state-*`,
`trace-state-{baseline,confirm}-profile-*`, `trace-state-comparison.json`,
`leading-zero-*`, focused/mutation logs and `trace-state-final-verification`.
These are local Windows/.NET 8.0.29 measurements, not Linux CI or full-gameplay
acceptance. FixedMathSharp's completed leading-zero performance record retains
the separate arithmetic measurement and portable-target verification.

#### Follow-up: reduce interval-sort payload copying

On 2026-09-14 UTC, the next focused change starts from Trailblazer `74dbd15`,
GridForge `847458b`, FixedMathSharp `29bfa28` and SwiftCollections `4b5715b`.
Only GridForge runtime source changes (`GF-Benchmark-007`). Its existing heap
sort carries the root interval once, moves each selected child up once and
writes the saved interval at the final position. Comparisons take readonly
references. The comparator, child selection and equal-key permutation are
unchanged; a bounded parent loop replaces the open-ended loop. No cache, public
API, retained storage, geometry shortcut or runtime-specific API is introduced.
The same implementation supports `netstandard2.1` and `net8.0`.

A fresh Flow/500 profile motivates the change: sorting accounts for about
77 ms of 3,340 ms sampled measured-root time, falling to about 40 ms of 3,149 ms
in the confirmation profile. Roots include benchmark validation; samples overlap
and are not predicted frame savings. Flow/100 does not show the same inclusive
sorting reduction, so this is not a universal isolated-sort speedup claim.

Four serial captures use the existing three-case/three-launch protocol, with
one warmup and three actual blocks per launch. Labels are `prepared-prism-baseline`
(original), `interval-sort-candidate`, `interval-sort-control` (original again)
and `interval-sort-confirm` (the same final candidate). The first label reflects
an investigation only: no prepared-prism implementation was added. Every capture
has 27 actual, nine warmup and nine diagnostic blocks. Repeat medians follow;
ordinary/LOS/block sample sizes are 540/36/nine per case, with no trimming.

| Case | Repeat ordinary median, original / final | Repeat LOS median, original / final | Repeat complete-block median, original / final |
| --- | ---: | ---: | ---: |
| A*/100 | 2.1365 / 2.1450 ms | 25.1145 / 23.7378 ms | 230.0874 / 225.1843 ms |
| Flow/100 | 0.8791 / 1.0391 ms | 15.4540 / 14.4889 ms | 113.3585 / 126.6763 ms |
| Flow/500 | 5.0646 / 5.1390 ms | 73.5019 / 67.4599 ms | 599.4426 / 570.4502 ms |

LOS medians improve in both pairs: **6.9% then 5.5%**, **8.6% then 6.2%** and
**8.3% then 8.2%**, respectively. A*/100 and Flow/500 complete-block medians also
improve in both pairs. Ordinary frames do not establish a repeatable improvement.
**Short-protocol Flow/100 regresses:** ordinary medians rise **51.6% then 18.2%**,
and complete-block medians rise **25.7% then 11.7%**. Its ordinary/block P95 worsens
in the first pair but improves in the repeat; do not call this a repeated tail
regression or hide the containing-block median regression behind faster LOS.

Slower intermediate Flow/100 blocks persist longer in some candidate launches;
later diagnostic ordinary medians settle near 0.77-0.81 ms in all four captures.
To distinguish that observation from sustained throughput, two separate Flow/100
captures use **ten warmup and twenty actual blocks per launch**, still with three
fresh launches and unchanged authored harness source, frame preparation and
runtime settings. This longer pair ran candidate then original; it is not a
fully counterbalanced experiment and is not pooled with the short results.

```powershell
$env:UseLocalLsfStack = 'true'
dotnet tests/Trailblazer.Benchmarks/bin/Release/net8.0/Trailblazer.Benchmarks.dll navigation-guided-frame --filter '*AgentCount: 100, Algorithm: "FlowField"*' --launchCount 3 --warmupCount 10 --iterationCount 20 --keepFiles --artifacts artifacts/benchmark005/guided-interval-sort-confirm-long
```

Rebuild each version first using the baseline command; use a distinct
`guided-interval-sort-control-long` directory for the original. All 60 actual
blocks per version are retained, including BDN-identified outliers. Original to
final ordinary medians are **0.7869 to 0.7927 ms (+0.7%)**, LOS medians
**15.3143 to 13.6863 ms (-10.6%)**, and complete-block medians
**107.9576 to 101.7507 ms (-5.8%)**. Ordinary P95/P99/max are slightly worse;
LOS and block P95/P99/max improve. Every launch-number comparison improves LOS
and block medians, while ordinary direction varies. No ordinary frame exceeds
2 ms in either longer capture. This supports sustained LOS/block improvement
and protocol sensitivity, **not a confirmed JIT/tiering cause or a fix for the
short-protocol regression**. The longer run's sub-100 ms iteration advisory is
retained; it is not a failed execution.

Independent raw/source audits verify all **366 records / 23,424 frame checksums**
across the six captures as exact signed Int64 replay, including warmup and
diagnostics, with zero observed frame allocations/collection masks and zero BDN
GC/allocation records. All **378** frozen child-file hashes match. Portable PDB
authored hashes identify only `GridTracer.TraceIntervals.cs` as changed between
versions; the harness and other upstream authored source are unchanged. Generated
short/long runners differ with the protocol, and rebuilt harness binaries need
not be byte-identical. All 42 child executions succeed. These are serial local
Windows/i7-9700K/.NET 8.0.29 observations, not Linux or engine-runtime evidence;
A*/500 remains outside the selected capture.

New public behavior tests trace 31/32/33-cell corridors in both directions and
assert every interval's exact identity, payload, parameter and tie position.
They pass on the original sort, fail a deliberately reversed heap comparison,
and pass with the final implementation (83 focused tracing tests). An additional
ignored diagnostic compares the complete original/final permutations in 56
empty/singleton, heap-boundary and equal/duplicate-key cases on the local .NET
10 host. Independent correctness and Ponytail reviews find no actionable issue.

**Full local verification:** FixedMathSharp, GridForge, Gravitas and Trailblazer
pass their complete Release/ReleaseLean solution builds and configured test/
coverage gates against `UseLocalLsfStack=true`, with zero warnings, errors,
test failures or skips. Both `netstandard2.1` and `net8.0` library targets build.
Every configured line, branch and method is fully covered, without new exclusions
or relaxed gates. GridForge passes **890 tests per configuration**, with exact
**8,957/8,957 lines, 3,857/3,857 branches and 1,118/1,118 fully covered methods**.
Trailblazer passes **2,493 / 2,431** core tests plus **65** adapter tests in each
configuration, with exact **30,858/30,858 lines, 12,101/12,101 branches and
3,012/3,012 fully covered methods**. These are local source-stack checks, not
Linux CI or released-package validation.

**Remaining acceptance:** all 36 final Flow/500 LOS frames still exceed 31.25 ms
(median 67.5 ms, maximum 73.2 ms). Its ordinary median remains about 5.1 ms;
A*/100 ordinary frames also remain above 2 ms. Final short Flow/100 has one
ordinary frame above 2 ms. Keep `TRB-Benchmark-005` active. Candidate collection,
mapping, geometry and chain validation remain measurable; no further structural
change is justified solely by this sorting result. Full-trace failure priority,
dependencies, live-world synchronization and the default 16-frame LOS cadence
remain unchanged.

Ignored evidence: `artifacts/benchmark005/guided-prepared-prism-baseline*`,
`guided-interval-sort-*`, `interval-sort-comparison.json`,
`{prepared-prism-baseline,interval-sort-confirm}-profile-*`,
`interval-sort-{characterization,mutation,focused}.log`,
`interval-sort-permutation-verification.json` and
`interval-sort-final-verification`.

#### Follow-up: calculate only the axis queried during candidate narrowing

On 2026-09-14 UTC, this slice starts from Trailblazer `e8059b6`, GridForge
`8a9de6f`, FixedMathSharp `29bfa28` and SwiftCollections `4b5715b`. Only GridForge
runtime source changes (`GF-Benchmark-008`). Eligible rectangular candidate
probes calculate X or Z directly instead of building a complete world position.
The expression is exactly the topology's saturating multiply followed by its
separate saturating add, using the same origin and metric. It is not a fused,
incremental or inverse-coordinate shortcut. Extreme-prism validation, binary
search over potentially repeated centers, full candidate/work charges, sparse
presence, closed-set contacts and failure precedence are unchanged. No cache,
public API, retained storage or framework-specific code is introduced; both
`netstandard2.1` and `net8.0` use this implementation.

The existing three-case, three-launch, one-warmup/three-actual protocol runs
serially as `chain-baseline` (original), `axis-candidate`, `axis-control`
(original again) and `axis-confirm` (same final candidate). Every capture retains
27 actual, nine warmup and nine diagnostic blocks. Actual ordinary/LOS/block
sample sizes remain 540/36/nine per case, with no trimming.

| Case | Repeat ordinary median, original / final | Repeat LOS median, original / final | Repeat complete-block median, original / final |
| --- | ---: | ---: | ---: |
| A*/100 | 2.2139 / 2.1565 ms | 24.1289 / 22.6284 ms | 229.2059 / 224.7099 ms |
| Flow/100 | 1.2394 / 0.9320 ms | 14.6147 / 13.0754 ms | 134.7648 / 104.1028 ms |
| Flow/500 | 5.2465 / 5.2449 ms | 68.3507 / 63.7945 ms | 594.3401 / 565.4016 ms |

LOS medians improve **6.2% then 6.2% / 11.1% then 10.5% / 7.0% then 6.7%**,
respectively. Complete-block medians improve **2.1% then 2.0% / 18.5% then
22.8% / 3.7% then 4.9%**. These block measurements include the full containing
operation, not a sum of nested frame timers. Ordinary Flow/500 stays essentially
flat. The unchanged A* ordinary path varies by launch, including a slow control
launch; do not attribute its apparent ordinary-tail reduction to this ray patch.

**Short-protocol Flow/100 ordinary tails worsen in both pairs.** Frames above
2 ms rise **9 to 136**, then **43 to 75**, of 540 per capture. First-pair P95/P99
rise **1.8912/2.0600 to 2.1777/2.4117 ms**; repeat P95/P99 rise **2.1208/2.3025
to 2.1351/2.3328 ms**. The first candidate's third launch has ordinary/LOS/block
medians **1.9745 / 15.5589 / 193.0783 ms**, so the pooled median improvement
is not a uniform launch-level win. Retain these excursions and all outliers.

A separate Flow/100 pair uses ten warmup and twenty actual blocks per launch,
with three launches, unchanged authored harness/preparation and default runtime
settings. It runs candidate (`axis-confirm-long`) then original
(`axis-control-long`), not fully counterbalanced, and is not pooled with the
short protocol. Use the longer command in the preceding follow-up with these
artifact labels, rebuilding each version with `UseLocalLsfStack=true` first.
Each version retains 60 actual blocks / 3,600 ordinary / 240 LOS frames.
Original to final medians are **0.7864 to 0.8112 ms (+3.1%)** ordinary,
**13.7156 to 12.7511 ms (-7.0%)** LOS, and **102.6354 to 98.4398 ms (-4.1%)**
complete block. Ordinary P95/P99 slightly worsen; neither capture has an
ordinary frame above 2 ms. LOS P95/P99/maximum improve. Block P95 improves,
but P99/maximum rise slightly from **106.7434/106.7729 to 106.8567/106.8924 ms**.
This supports a measured LOS/block benefit with protocol-sensitive tails, not
a confirmed JIT/tiering cause or an ordinary-frame performance fix.

Independent raw/source audits verify **366 records / 23,424 frame checksums**
across all six captures, including warmup and diagnostics, with exact signed
Int64 replay, zero observed frame allocations/collection masks and zero BDN
GC/allocation diagnostics. All **378** frozen child-file hashes validate and
all **42** child executions succeed. Portable PDBs identify only the GridForge
trace-interval source as changed; the other runtime and harness authored source
is unchanged. Original/control runtime binaries match, as do candidate/confirm
and corresponding short/long runtime binaries. Rebuilt benchmark binaries can
differ; generated runners differ between protocols but match within each pair.
These serial local Windows/i7-9700K/.NET 8.0.29 observations are not Linux or
engine-runtime evidence. A*/500 is outside the selected capture.

Separate profiles of the frozen original/final children show Flow/500 candidate
collection falling from about **250 to 48 ms**, against sampled measured roots
of **3,120 and 2,994 ms**. A*/100 collection is about 61/62 ms; no universal
isolated-method speedup is claimed. Roots include benchmark validation, sampled
shares overlap, and these profiles do not replace the containing-frame evidence.

Behavior tests extend the existing spatial-diagonal theory to negative translated
origins with fractional unequal-axis metrics, dense/sparse storage and both ray
directions. They assert all 29 exact contacts and parameters, physical presence,
continuous coverage, and exact/one-below candidate, work and output budgets.
All eight rows pass on original source; omitting the Z origin deliberately fails
exactly the four new rows. The final patch passes all 87 focused tracing tests.
Independent correctness/Ponytail review finds no actionable issue.

**Full local verification:** FixedMathSharp, GridForge, Gravitas and Trailblazer
pass all eight Release/ReleaseLean solution builds and their configured test/
coverage gates against `UseLocalLsfStack=true`, with zero warnings, errors,
test failures or skips. Both `netstandard2.1` and `net8.0` library targets build.
Every configured line, branch and method is fully covered without new exclusions
or relaxed gates. GridForge passes **894 tests per configuration**, with exact
**8,960/8,960 lines, 3,857/3,857 branches and 1,118/1,118 fully covered methods**.
Trailblazer passes **2,493 / 2,431** core tests plus **65** adapter tests in each
configuration, with exact **30,858/30,858 lines, 12,101/12,101 branches and
3,012/3,012 fully covered methods**. These are local source-stack checks, not
Linux CI or released-package validation.

**Remaining acceptance:** all 36 final Flow/500 LOS frames still exceed 31.25 ms
(median **63.8 ms**, maximum **69.1 ms**). Its ordinary median is **5.24 ms**;
A*/100 ordinary median is **2.16 ms**, and short Flow/100 retains **75/540**
ordinary frames above 2 ms. Keep `TRB-Benchmark-005` active. Mapping and chain/body
validation remain material; source review did not justify reintroducing the
withdrawn map-local cache or removing physical/component validation. Dependencies,
world synchronization and the default 16-frame LOS cadence remain unchanged.

**Lead carried into the following slice:** incoming ordinary-portal
reconstruction still reached `BuildFootprintIntersection`, using general polygon
containment for both sets of vertices. The proposed experiment was to reuse
existing rectangle point containment only for rectangular, four-vertex
footprints, retaining generic default/invalid validation and all rounded edge
intersections, uniqueness and hull processing. This was distinct from the
withdrawn per-edge rejection experiment. Intersection accounted for about 78 ms
of the final 2,994 ms sampled root (2.6%); benefit was then unmeasured and likely
modest, not evidence for a broad refactor or another cache. The following
follow-up records the implementation and measured outcome.

Ignored evidence: `artifacts/benchmark005/guided-chain-baseline*`, `guided-axis-*`,
`axis-comparison.json`, `{chain-baseline,axis-confirm}-profile-*`,
`axis-{characterization,mutation,focused}.log` and `axis-final-verification`.

#### Follow-up: reuse rectangular containment during contact construction

On 2026-09-14 UTC, this slice starts from Trailblazer `94d0eec`, GridForge
`011c422`, FixedMathSharp `29bfa28` and SwiftCollections `4b5715b`. Only GridForge
runtime source changes (`GF-Benchmark-009`). `BuildFootprintIntersection` reuses
the existing planar containment predicate when the prism being tested is
rectangular and has four footprint vertices. Factory-created rectangles have
exact symmetric bounds, so four inclusive coordinate comparisons replace the
generic widened polygon-edge tests without changing the closed set. This holds
at translated scalar extremes as well as near the origin. Hexagonal footprints
retain generic containment; default prisms retain its empty-footprint exception
after vertical admission. Offset preparation, rounded edge intersections,
candidate uniqueness, hull construction and area/contact classification are
unchanged. No public API, cache, retained storage or target-specific code is added.

The unchanged short protocol runs serially as `contact-baseline` (original),
`contact-candidate`, `contact-control` (original again) and `contact-confirm`
(same final candidate). Each capture has three launches per case, one warmup,
three actual and one diagnostic 64-frame block per launch. Actual ordinary/LOS/
block sample sizes are 540/36/nine per case; all observations are retained.

| Case | Repeat ordinary median, original / final | Repeat LOS median, original / final | Repeat complete-block median, original / final |
| --- | ---: | ---: | ---: |
| A*/100 | 2.1186 / 2.1668 ms | 22.7572 / 21.2390 ms | 224.1101 / 218.1768 ms |
| Flow/100 | 0.8671 / 0.8563 ms | 13.0754 / 12.5091 ms | 104.4479 / 102.2288 ms |
| Flow/500 | 5.1756 / 5.2749 ms | 63.3116 / 59.8006 ms | 573.2471 / 561.8745 ms |

LOS medians improve **7.3% then 6.7% / 3.5% then 4.3% / 4.4% then 5.5%**,
respectively. A*/100 and Flow/500 block medians improve in both pairs; Flow/100
blocks move **105.8836 to 106.5883 ms (+0.7%)**, then **104.4479 to 102.2288 ms
(-2.1%)**. These are complete containing-operation measurements, not sums of
nested frame timers. Ordinary gains do not repeat: A* medians worsen **0.5%
then 2.3%**, and Flow/500 moves **-1.7% then +1.9%**.

**Short Flow/100 ordinary tails worsen in both pairs.** Frames above 2 ms rise
**34 to 74**, then **62 to 72**, of 540 per capture; P99 rises **2.2090 to
2.2434 ms**, then **2.2004 to 2.4142 ms**. The first candidate's third-launch
LOS median is **14.1842 ms**, versus **12.8083 ms** originally, so pooled gains
are not uniform across launches. Repeat A* block P95/maximum also worsen from
**233.5566/233.7140 to 234.0708/241.5988 ms** despite its lower median.
Flow/100 block P95/maximum worsen in both pairs as well.

A separate Flow/100 pair uses three launches with ten warmup and twenty actual
blocks per launch, retaining 60 actual blocks / 3,600 ordinary / 240 LOS frames
per version. It runs original (`contact-control-long`) then final
(`contact-confirm-long`), not fully counterbalanced, and is not pooled with the
short protocol. With the matching local-stack binary rebuilt first, its command is:

```powershell
$env:UseLocalLsfStack = 'true'
dotnet tests/Trailblazer.Benchmarks/bin/Release/net8.0/Trailblazer.Benchmarks.dll navigation-guided-frame --filter '*AgentCount: 100, Algorithm: "FlowField"*' --launchCount 3 --warmupCount 10 --iterationCount 20 --keepFiles
```

Original to final medians are **0.7900 to 0.7913 ms (+0.2%)** ordinary,
**12.7955 to 12.0469 ms (-5.9%)** LOS and **98.9626 to 96.6949 ms (-2.3%)**
complete block. LOS/block P95, P99 and maximum improve; ordinary P95/P99 slightly
worsen, with no actual ordinary frame above 2 ms in either capture. Warmup
excursions remain retained. Keep both protocols:
this supports a focused LOS benefit, not a confirmed JIT cause, an ordinary-frame
fix or a universal containing-frame win.

Independent raw/source audits verify **366 records / 23,424 frame checksums**
across all six captures, including warmup and diagnostics, with exact signed
Int64 replay and zero observed frame allocations, collection masks and BDN
GC/allocation diagnostics. All **378** frozen child-file hashes validate and
all **42** child executions succeed. Portable PDBs identify only GridForge's
`GridCellGeometry.cs` as changed among 698 authored documents. Original/control
and candidate/confirmation runtime binaries match, including their corresponding
short/long versions. Authored harness source is unchanged; generated runners
match within each protocol. The long original capture ran between short control
and confirmation, with the long final capture last. Captures, profiles and
validation jobs run serially, not concurrently.

Separate frozen-child profiles attribute about **78 to 48 ms** to footprint
intersection in Flow/500, against measured sampled roots of **3,138 and
3,116 ms**. Samples include benchmark validation, overlap inclusively and do not
establish isolated-method speedups or replace full-frame measurements.
Independent checks match all six raw stack totals to their saved splits,
validate all 126 frozen-profile file hashes and confirm exact replay with zero
frame allocations/collection masks in 50 profile blocks / 3,200 frames. These
profile observations are separate from the unprofiled timing comparisons.

Fifteen new behavior cases cover nested rectangles without crossing edges,
exact ordered polygons/area/contact kind in both argument orders, stacked faces,
translations near both scalar extremes, opposite-extreme separation, and default
prism failure precedence. All pass on original source. Deliberately disabling
containment fails all 12 nested cases; removing the footprint-count guards fails
the default-prism test. Both mutations are removed. Final source passes all
102 focused geometry tests in Release and ReleaseLean, and all 906 Debug tests.
Independent correctness and Ponytail review finds no actionable issue.

**Full local verification:** FixedMathSharp, GridForge, Gravitas and Trailblazer
pass all eight Release/ReleaseLean solution builds and all 12 configured test
runs against `UseLocalLsfStack=true`: **20,200 tests**, zero warnings/errors,
failures or skips. Both `netstandard2.1` and `net8.0` library targets build.
Every configured line, branch and method is fully covered without new exclusions
or relaxed gates. GridForge passes **909 tests per configuration**, with exact
**8,968/8,968 lines, 3,865/3,865 branches and 1,118/1,118 fully covered methods**.
Trailblazer passes **2,493 / 2,431** core tests plus **65** adapter tests in each
configuration, with exact **30,858/30,858 lines, 12,101/12,101 branches and
3,012/3,012 fully covered methods**. These are local source-stack checks, not
Linux CI or released-package validation.

**Remaining acceptance:** all 36 final Flow/500 LOS frames still exceed 31.25 ms
(median **59.8 ms**, maximum **66.4 ms**). Its ordinary median is **5.27 ms**;
A*/100 ordinary median is **2.17 ms**, and short Flow/100 retains **72/540**
ordinary frames above 2 ms. Keep `TRB-Benchmark-005` active. Physical/semantic
admission, candidate/work budgets, dependencies, world synchronization and the
default 16-frame LOS cadence are unchanged. These are serial local
Windows/i7-9700K/.NET 8.0.29 observations, not Linux or engine-runtime evidence;
A*/500 remains outside the selected capture. A bounded follow-up source review
finds no further small simplification justified by these profiles: mapping,
chain/body admission, dependency checks and synchronized world reads remain
material, but sampled parent attribution does not show which work is redundant.
Keep the profiles as the next baseline without adding a cache, bypassing checks
or changing synchronization.

Ignored evidence: `artifacts/benchmark005/guided-contact-*`,
`contact-comparison.json`, `contact-independent-review.json`,
`contact-{baseline,confirm}-profile-*`,
`contact-{characterization,mutation,default-mutation,focused,focused-lean,debug}.log`
and `contact-final-verification`.

#### Follow-up: reject small mapping/ordering experiments and repair dependencies

On 2026-09-14 UTC, this slice starts from Trailblazer `e5d0381`, GridForge
`52e9d94`, FixedMathSharp `29bfa28` and SwiftCollections `4b5715b`. Two bounded
Trailblazer experiments are **withdrawn**, not shipped as optimizations:

- Passing immutable configuration keys by readonly reference through
  `PersistentGridConfigurationMap` avoids copies in source, but the three guided
  cases are flat to slower. LOS medians move **20.03 to 20.30 / 12.94 to 13.01 /
  57.87 to 58.88 ms** for A*/100, Flow/100 and Flow/500. The original lookup and
  storage declarations are restored. Existing lookup tests pass originally;
  a wrong-key mutation fails two tests and is removed.
- Continuation ordering can interpolate only X, or Z when X is stationary,
  instead of constructing two complete vectors. Characterization covers both
  directions, native/explicit anchors, full-domain coordinates and rounded ties;
  admitting ties fails all ten cases. However, the complete-frame evidence does
  not justify keeping the change. The implementation, internal test seam and
  experiment-only tests are removed; their execution evidence remains ignored.

The scalar short captures run original/candidate, then candidate/original.
Each has three launches per case, one warmup, three actual and one diagnostic
64-frame block per launch: 540 ordinary frames, 36 LOS frames and nine complete
blocks per case. The first scalar pair contains the component-identity fix below
on both sides; the repeat also contains the corrected component-byte formula on
both sides. Compare within pairs, not across these different correctness baselines.

| Scalar trial, original to candidate | A*/100 LOS median | Flow/100 LOS median | Flow/500 LOS median | Flow/500 complete-block median |
| --- | ---: | ---: | ---: | ---: |
| First short pair | +0.90% | -2.21% | -1.35% | +1.02% |
| Reverse-order repeat | +0.36% | -8.14% | -1.71% | -2.45% |
| Longer-warmed Flow/500 pair | — | — | -0.99% | -0.18% |

The separate long pair runs original then candidate, with three launches,
ten warmup and twenty actual blocks per launch. It is not fully counterbalanced
or pooled with the short protocol. Across 60 actual blocks per version, LOS
medians move **58.75015 to 58.17080 ms**, ordinary medians **4.75050 to 4.74895 ms**,
and complete-block medians **518.41865 to 517.49835 ms**. Launch ranges overlap;
the candidate's first launch is slightly slower in both LOS and block medians.
LOS maximum worsens **65.5893 to 66.3108 ms**; ordinary maximum worsens too.
Both versions retain **240/240 LOS frames above 31.25 ms** and **3,600/3,600
ordinary frames above 2 ms**. The first short Flow/100 candidate also has seven
ordinary frames above 2 ms versus zero originally. All observations are retained.
The small pooled LOS shifts do not establish a useful complete-frame gain.

Independent raw/summary/BenchmarkDotNet audits verify all eight captures:
**456 records / 29,184 frames**, 60 successful child exits, exact signed-Int64
replay and zero observed frame allocations/collection masks and BDN allocation/GC
diagnostics. All **504** frozen-file hashes validate. Within each matched pair,
portable PDBs identify exactly one changed authored Trailblazer source document:
the configuration map for the copy trial, or `NavigationRayWork.cs` for the
ordering trials. All 30 benchmark source-document hashes, generated source,
project/build files and upstream binaries match within each pair. These are
serial local Windows/i7-9700K/.NET 8.0.29 observations; A*/500 is not measured.

The source review does uncover two confirmed correctness defects, fixed at their
shared owners rather than bypassed for the measured case:

- **TRB-Issue-121:** dependency accumulation used only the representative address,
  collapsing distinct Solid/Gas/Liquid component identities. A dedicated bounded
  full-key stamp set now preserves each medium during recording, full-capacity
  duplicate checks and union preflight. Eight regressions fail originally and
  pass after the fix, including public A* and bounded Flow guides that must go
  stale after a remote Gas-only change while other dependency stamps stay equal.
- **TRB-Issue-122:** component dependency records occupy 40 bytes, but payload
  accounting charged 32. Correct the common formula, the default single-payload
  ceilings for the same workspace envelopes, and exact-fit/one-byte-short tests.
  Actual struct-size assertions now protect the formula. The original semantic
  determinism digests remain unchanged. See the [issue tracker](../issue-tracker.md)
  for failure evidence and verification.

The new full-key workspace table has wider elements than the address-only table;
this is fixed construction storage, not a steady-state allocation. Correctly
retaining distinct components also consumes their real dependency slots and
payload bytes. No public API, lookup work-budget bypass, cache or changed LOS
cadence is introduced. Keep `TRB-Benchmark-005` open: this pass repairs correctness
but claims no retained performance improvement. Future work should return to
measured mapping/chain/body-validation costs, not repeat these copy/ordering trials.

Ignored evidence: `artifacts/benchmark005/guided-keycopy-*`, `guided-scalar-*`,
`keycopy-comparison.json`, `scalar-final-comparison.json`,
`scalar-reviewer-evidence.json`, `keycopy-{characterization,mutation}.log`,
`scalar-tie-mutation.log`, `medium-dependency-red.log`,
`component-byte-accounting-red.log` and `dependency-final-verification`.

**Final local verification:** both Trailblazer solution configurations build for
`netstandard2.1` and `net8.0` with zero warnings/errors. Release passes 2,501 core
and 65 Gravitas-adapter tests; ReleaseLean passes 2,439 core and 65 adapter tests
(5,070 total, no failures/skips). Both retain exact configured coverage of
**30,883/30,883 lines, 12,109/12,109 branches and 3,017/3,017 fully covered methods**,
without new exclusions. Independent correctness and Ponytail review finds no
blocker. Upstream repositories are unchanged; these are local source-stack checks,
not Linux CI or released-package validation.

A final correctness-only guided capture (`dependency-final`) completes all nine
child executions and 45 records / 2,880 frames, with exact replay against the
unchanged starting capture and zero observed frame allocations/collections and
BDN memory diagnostics. Its 63 frozen-file hashes validate. Authored PDB changes
are limited to the dependency workspace, dependency byte formula, default query
ceilings and the new component stamp set; both experimental hot paths match the
starting source. This is a final replay/allocation check, not a speedup claim.
The DocFX site also builds with warnings treated as errors and reports none.
Evidence: `guided-dependency-final-*`, `dependency-final-replay.json` and
`dependency-docfx.log` under `artifacts/benchmark005`.

#### Follow-up: withdraw page-proof reuse and end the micro-optimization sweep

On 2026-09-14 UTC, this bounded pass starts from Trailblazer `f9c3d37` and
unchanged GridForge `52e9d94`, FixedMathSharp `29bfa28` and SwiftCollections
`4b5715b`. Fresh sampled-thread-time profiles use the frozen `dependency-final`
runtime: ten measured 64-frame blocks each for A*/100 and Flow/100, and five for
Flow/500. Preparation is outside `RunMeasured`. In Flow/500, direct-heading work
accounts for **35.7%** of measured-root sampled time; `AreDependenciesCurrent`
accounts for **8.1%** of that direct-heading time inclusively. Mapping, tracing,
body validation, guide/cache checks and steering remain other substantial costs.
These overlapping samples locate work; they are not elapsed-time savings.

One source-equivalent experiment skips only the page-stamp comparison loop when
the expected and current graph are the same immutable object. Recorded page
keys belong to that graph, including pages accumulated by explicit and volume
body checks. Area-policy content, component checks and both live-world sequence
fences remain unchanged. A whole-dependency identity shortcut is **not** valid:
already-closed components must still reject a same-root negative proof as stale.

The unchanged short protocol runs original/candidate, then candidate/original,
with three launches per case and one warmup, three actual and one diagnostic
block per launch. Each capture retains 540 ordinary frames, 36 LOS frames and
nine actual complete blocks per case. Whole-block times include validation and
instrumentation outside the nested frame timer.

| Case | First LOS median, original / candidate (ms) | First block median (ms) | Reverse-order LOS median, original / candidate (ms) | Reverse-order block median (ms) |
| --- | ---: | ---: | ---: | ---: |
| A*/100 | 20.8242 / 19.9955 | 211.2661 / 211.4297 | 19.9871 / 20.2216 | 203.7243 / 222.5180 |
| Flow/100 | 12.8350 / 12.6995 | 116.7450 / 100.9453 | 14.1685 / 12.2914 | 105.9182 / 132.3312 |
| Flow/500 | 60.4916 / 55.2785 | 544.5352 / 524.7930 | 57.6370 / 55.0505 | 516.2721 / 514.1295 |

Flow/500 LOS medians improve **8.6% then 4.5%**, but its complete-block gain
shrinks from **3.6% to 0.4%**. A* blocks worsen in both pairs; Flow/100's initial
block gain reverses to a **24.9%** increase. Ordinary medians also move against
the candidate in the repeat: A*/100 **2.0351 to 2.2896 ms**, Flow/100 **0.8559 to
1.2679 ms**, and Flow/500 **4.7808 to 4.8837 ms**. Repeat Flow/100 ordinary frames
above 2 ms rise from **0/540 to 61/540**. Repeat Flow/500 ordinary maximum rises
from **5.6237 to 6.2048 ms**. Every Flow/500 LOS frame remains over 31.25 ms on
both versions. No observation is trimmed, and these serial short captures do
not establish the cause of their ordinary-frame variation.

Independent raw-log/summary/BenchmarkDotNet audits verify all four captures:
**180 records / 11,520 frames**, 36 successful child exits, all 252 frozen-file
hashes and exact signed-Int64 replay. Frame allocation/collection masks and BDN
allocation/GC diagnostics remain zero. Baseline/control frozen runtimes are
byte-identical, as are candidate/confirmation. Portable PDBs identify only
`NavigationRayWork.cs` as changed authored source; all upstream documents, 30
benchmark source documents and three generated build inputs match. Benchmark
assemblies are normally rebuilt too: this is not a single-DLL swap. The serial
Windows/i7-9700K/.NET 8.0.29 protocol excludes A*/500 and is not a warmed
steady-state or portable tail-latency claim.

**Disposition:** restore `NavigationRayWork.cs` exactly to the starting source.
Do not count the isolated/repeated LOS improvement as a shipped optimization,
or keep extending the protocol to pursue this small conditional. Retain four
useful page-dependency behavior cases: a Solid ray blocked by a Gas-only cell
records a page but no component; unchanged/equivalent graphs remain blocked,
while removed/dormant map publications make that negative proof stale without
changing the raw-world sequence. They pass on the original implementation.
An unconditional page-skip mutation fails the two stale cases; a broader
same-root dependency-skip mutation fails two existing closure cases. Both
mutations are removed. No new runtime defect is established by those deliberate
mutations, so they do not create another issue-tracker entry.

Source review also finds one duplicate source-prism lookup in native-edge
enumerator construction, but no profile evidence strong enough to pursue that
smaller target. Retaining an incoming portal across winning continuations would
add 104 bytes per provisioned ray record and require replacement/re-ready
ownership rules; a one-value cache would be incorrect. Neither is implemented.

**Recommended next scope, not yet implemented:** discuss an opt-in,
host-assigned deterministic phase for recurring LOS refreshes. Today the public
setting controls the interval, not a phase, and the cooldown counts completed
heading steps rather than absolute context frames. Spread only periodic work;
keep initial admission, mandatory freshness checks and forced retries immediate.
Define phase entry, pause/resume, held transitions, interval/profile changes,
reset and save/load before adding behavior. Evenly distributing 500 agents over
16 slots would assign 31-32 recurring checks per slot, but that is a work-count
example, **not a frame-time prediction**. This reduces synchronization, not
total ray work, and simultaneous acquisition/invalidation can still burst.
The existing acquisition scheduler does not own these synchronous Navigator
checks. Preserve the original synchronized fixture and introduce separate
phase-aware acceptance evidence only with that feature's explicit contract.
`TRB-Benchmark-005` stays open; its original full-frame budget is not met.

**Final verification:** both Trailblazer solution configurations build for
`netstandard2.1` and `net8.0` with zero warnings/errors. Release passes 2,505 core
and 65 Gravitas-adapter tests; ReleaseLean passes 2,443 core and 65 adapter tests
(5,078 total, no failures/skips). Both retain exact configured coverage of
**30,883/30,883 lines, 12,109/12,109 branches and 3,017/3,017 fully covered
methods**, without new exclusions. DocFX builds with warnings treated as errors
and reports none. Independent correctness, Ponytail and evidence reviews support
withdrawal and the retained behavior tests. These are local source-stack checks,
not Linux CI or released-package validation. Upstream repositories are unchanged.

Ignored evidence under `artifacts/benchmark005`: `dependency-final-profile-*`,
`guided-page-proof-{baseline,candidate,confirm,control}*`,
`page-proof-comparison.json`, `page-proof-{characterization,mutation,focused}.log`,
`page-proof-pages-{characterization,mutation}.log`,
`page-proof-final-verification` and `page-proof-docfx.log`.

#### Follow-up: explicit periodic LOS phase plan

On 2026-09-14, the agreed next direction was promoted into the
[Deterministic LOS Phase Spreading plan](navigationLineOfSightPhasePlan.md).
That plan owns contract review, shared steering implementation, lifecycle/load
hardening and distinct phase-aware full-frame evidence. At creation, Phase 0
was next; drafting alone claimed no implementation or new benchmark result.
The historical synchronized results above remain the control, and this signal
stays active until its remaining budget misses receive an explicit disposition.

**Completed follow-up:** The archived plan holds the repeated ABBA comparison,
all launch/block/tail statistics, phase-entry and recovery costs, and independent
binary/replay audit. Keep explicit phase spreading: both predeclared relative
gates pass without a frequency reduction or steady-state allocation. Balanced
Flow/500 has no observed 31.25 ms steady-frame miss, but all 576 frames in each
repeat still exceed 2 ms; A*/100 also misses throughout, and Flow/100 misses
161/576 and 159/576. Required initial/recovery checks remain outside phasing.
This resolves the synchronized-peak part of the signal for the selected balanced
workloads, not its overall allowance. Next isolate ordinary sampling/body and
controller costs, or explicitly review recovery-acquisition ownership, before
choosing another change. Do not repeat the ended open-ended micro-optimization
sweep, lower check frequency, or enlarge the budgets to call the signal closed.

#### Follow-up: ungrouped steering scans only its useful radius

After the user merged LOS phase spreading into `develop`, the next bounded pass
started from `b234b8606dbbe9110338b765e16b4730f401da9d`. Nearby-occupant scanning
accounted for about 18% of the pre-change Flow/500 sampled CPU time. The host's
ungrouped, radius-1/4 agents scanned the default group radius **2.5** even though
only occupants within avoidance radius **0.75** could affect their steering.

**Change:** ungrouped steering now scans the nonnegative avoidance radius.
Grouped sessions retain the maximum of group and avoidance radii, including
after leaving/rejoining a group. Negative computed avoidance radii keep the old
path until `TRB-Issue-129` settles live validation. Nearest-neighbor ordering,
force arithmetic, default/explicit LOS cadence, guide freshness and budgets are
unchanged. There is no new cache, API, dependency or upstream modification.

Four focused tests protect scan-cell tie order, live group-range restoration,
negative-radius behavior, and unwanted result-buffer growth. Adding 128
outside-avoidance occupants after warming reproduced **4,088 bytes** of growth
before the change and **zero** afterwards, with the same exact avoidance force.

**2026-09-22 correctness follow-up:** `TRB-Issue-129` now rejects negative
steering factors and direct body-radius arguments at their owning boundaries.
The signed-radius compatibility branch and its test were removed; valid-range
scan ordering and allocation tests remain. This is not a new timing claim.

**Matched evidence:** eight captures with nonoverlapping benchmark-child runs
cover original and balanced cadence, each in baseline/candidate/candidate/baseline
order. One wrapper's post-run analysis overlapped the next wrapper's build,
not its benchmark children; timestamps are retained in the evidence progress log.
Every capture has
three selected cases, three launches, one warmup and three actual blocks per
launch: **72 successful child executions, 216 actual 64-frame blocks**, and 360
complete stage records. Preparation, setup and semantic validation remain
outside containing-frame timing. The executed-child archives verify stable
upstream binaries and repeat identities. All **23,040 Int64 frame-checksum
comparisons** match; actual-frame allocations and collection-overlap counts are
zero. Balanced runs retain exactly four periodic checks per agent per block.

The predeclared keep gates required at least 5% lower Flow/500 block median in
both repeats of each mode, with no selected case worsening by more than 10% in
block median or observed frame P95. All gates pass. These are local Windows
.NET 8.0.29 headless observations, not confidence intervals or portable limits.

| Flow/500 mode / repeat | Baseline / candidate block median (ms) | Block reduction | Baseline / candidate frame P95 (ms) |
| --- | ---: | ---: | ---: |
| Original / 1 | 561.08 / 482.88 | 13.94% | 48.56 / 49.09 |
| Original / 2 | 548.00 / 490.89 | 10.42% | 49.16 / 48.94 |
| Balanced / 1 | 590.22 / 500.05 | 15.28% | 10.32 / 9.02 |
| Balanced / 2 | 564.94 / 499.47 | 11.59% | 9.78 / 8.65 |

A*/100 block medians improve in every comparison (3.98–10.09% original,
4.24–6.16% balanced). Flow/100 is mixed: original block changes are -20.24% and
+0.36%; balanced changes are +5.81% and -0.30%. Its P95 worsens by as much as
9.81%, within the predeclared gate. Do not claim a universal small-population
speedup or hide that variation. Original Flow/500 still has **36/576 frames**
over 31.25 ms in each candidate repeat. Balanced Flow/500 has none, with maxima
**10.54 / 10.84 ms**, but all 576 frames in each repeat still miss 2 ms.
Balanced A*/100 also misses 2 ms throughout; Flow/100 misses 246/576 and 178/576.

**Next boundary:** profiles include only stacks containing both `RunMeasured`
and `SimulateAgents`, excluding preparation and post-frame semantic validation.
The fresh candidate Flow/500 profile assigns roughly 45% of this sampled root
to direct-heading rays, 20% to guide sampling, and 35% to other controller work.
Scanning falls from about 17.5% to 10.8% of the balanced sampled root; retained
GridForge scan cells still test their contained occupants. The three categories
partition this root; individual inclusive method shares overlap and are
diagnostic attribution, not additive latency savings. An independent guide
audit found no safe focused deletion of cache or
freshness checks: steering's status check permits same-call stale reacquisition,
whereas a stale sample defers retry. Keep those boundaries intact.

Retain this focused improvement. **TRB-Benchmark-005 remains open:** neither
the 2 ms allowance nor required acquisition/recovery bursts are resolved.
The next investigation should target the design of expensive ray/sampling work
or explicitly reviewed acquisition ownership, not another reduction in check
frequency or removal of validation. Do not revive the withdrawn page-proof
experiment or infer a new safe spatial-pruning contract from occupant buckets.

**Verification:** both solution configurations build `netstandard2.1` and
`net8.0` with zero warnings/errors. Release passes **2,576 core + 65 adapter**
tests; ReleaseLean passes **2,504 core + 65 adapter**, with no failures/skips.
Both preserve exact **31,021/31,021 lines, 12,185/12,185 branches and
3,032/3,032 covered and fully covered methods**, with no new exclusions.
The tested Release DLL matches the frozen benchmark candidate. Independent
correctness and Ponytail reviews found no actionable source/test issues.
An independent raw-evidence review verifies the comparisons, replay, archived
binaries and disclosed timing scope, with no remaining findings.
DocFX builds with warnings treated as errors and reports none.
This is local source-stack verification, not Linux CI or released-package
validation.

Evidence: `artifacts/los-phase/postphase-*` holds raw captures, full stage
summaries, commands/source state and frozen executed children;
`artifacts/benchmark005-postphase` holds the red/green logs, profile probes,
comparison, verification and independent reviews. No benchmark project or CI
machinery was added.

#### Follow-up: withdraw the rectangular body-interior shortcut

The next bounded pass started from Trailblazer `152c8e06` and GridForge
`52e9d947`. The existing measured-frame profile attributed about 125/2,804
sampled milliseconds inclusively to guide-sampling body validation. This was
a reason to investigate, not a prediction of avoidable latency.

GridForge's 20-line candidate positively certified unclipped rectangular body
sweeps whose endpoints lie inside the closed radius-inset rectangle, after all
existing endpoint/height checks. Checked overflow, wall-adjacent, clipped and
hex cases kept the original portal/wall authority. No budgets, dependencies,
LOS cadence, geometry tolerance or public contract changed. Independent source
correctness and Ponytail reviews found no actionable implementation issues.

**Decision: candidate withdrawn (`GF-Benchmark-010`).** Before measuring it,
the keep gate required at least 2% lower Flow/500 block median in each original
and balanced repeat, and no selected case worsening over 10% in block median
or observed frame P95. Eight serial captures use B1/C1/C2/B2 per mode; every
capture retains A*/100, Flow/100 and Flow/500, three launches, one warmup and
three actual 64-frame blocks per launch. All observations, including the failed
comparison, remain in the evidence.

| Flow/500 mode / repeat | Baseline / candidate block median (ms) | Block reduction | Baseline / candidate frame P95 (ms) |
| --- | ---: | ---: | ---: |
| Original / 1 | 477.94 / 435.83 | 8.81% | 47.14 / 45.36 |
| Original / 2 | 459.06 / 439.24 | 4.32% | 45.59 / 45.43 |
| Balanced / 1 | 514.46 / 440.20 | 14.43% | 8.84 / 7.29 |
| Balanced / 2 | 457.65 / 448.31 | 2.04% | 7.82 / 7.38 |

The larger case improves, but balanced Flow/100 block costs change
**+22.84% / +8.49%**: **103.98 / 127.73 ms** and **98.57 / 106.94 ms**.
The first pair fails the keep gate. Original Flow/100 changes **+0.47% / -7.63%**.
A*/100 improves **1.53% / 0.44%** original and **6.85% / 1.15%** balanced.
No observed P95 regression exceeds 10%. Baseline variation and correlated
frames limit causal attribution; this does not establish a universal
small-population regression. It does prevent a safe improvement claim from
this protocol. Do not substitute the best repeat or expand the gate afterward.

All **72 guided child executions**, **216 actual blocks**, and **360 complete
stage records** are retained. Exact replay passes **23,040 Int64 comparisons**;
actual-frame allocation and collection-overlap counts remain zero. Frozen
runtime hashes match within each variant. The benchmark DLL's differing
identity was investigated: all 603 method bodies, source checksums and build
options match; only deterministic/debug identity tracks the changed GridForge
reference. Other principal runtime DLLs are byte-identical. No benchmark logic
or runtime settings were changed to obtain the comparison.

The isolated candidate run is complete, but its interior timings vary during
actual iterations. Further isolated comparisons were omitted once the
containing-frame gate failed; there is no isolated before/after gain claim.
GridForge retains 13 useful boundary/overflow behavior cases and one six-case
fixture in its existing benchmark project. Its generated-job dependency issue
is fixed through documented inherited build settings (`GF-Issue-008`), not a
new build system. The original GridForge runtime is restored exactly.

**Next boundary:** source audits reject target-only selected-edge lookup:
ordinals describe a native/explicit/seam merge, and stream lookahead plus
rejected candidates contribute to the sample budget. A native-only merge bypass
is possible in principle, but its attributed scope is only about 2.25% of the
sampled root and it remains unmeasured; no new branch/index is added speculatively.
Likewise, stopping the generic ray at the first apparent wall is not equivalent:
complete tracing establishes failure precedence and dependency evidence, and
later overlapping/seam records can unlock earlier reachable records.

For a larger next step, prefer an explicitly designed **Navigator-only blocked
visibility query**, backed by an ordered incremental GridForge trace and a
certified reachable frontier. Specify prefix failure precedence, exact counted
work and dependency/publication behavior before implementation; keep generic
endpoint/search/guide rays unchanged. This is a cross-library feature decision,
not authorization to skip freshness checks or silently reinterpret `Blocked`.
It remains a recommendation, with no performance guarantee or implementation
in this pass. **TRB-Benchmark-005 stays open** for the 2 ms allowance and required
acquisition/recovery bursts; the preceding steering improvement remains intact.

**Final verification:** GridForge and Trailblazer build both `netstandard2.1`
and `net8.0` in Release and ReleaseLean with zero warnings/errors. GridForge
passes **922 tests** per configuration. Trailblazer passes **2,576 core + 65
adapter** tests in Release and **2,504 core + 65 adapter** in ReleaseLean,
with no failures or skips. Both configurations retain exact coverage:
GridForge **8,968 lines / 3,865 branches / 1,118 covered and fully covered
methods**; Trailblazer and its adapter **31,021 / 12,185 / 3,032**. No coverage
exclusions are added. Final Release runtime DLLs match the initial frozen
baselines. Both DocFX sites build with warnings treated as errors and report
none. Independent retained-diff and evidence reviews have no outstanding
findings. This is local sibling-source verification, not Linux CI,
released-package validation or a rerun of standalone Gravitas tests.

Evidence: `artifacts/benchmark005-edge-ray` contains the candidate diff,
comparison, mutation/restored checks, source audits and evidence review;
`artifacts/los-phase/edge-ray-*` retains the raw guided logs, all stage summaries,
commands/source state and frozen executed children. No further profiling loop,
new benchmark project, CI machinery or production instrumentation is retained.

#### Follow-up: retain certified direct-visibility rejection

The [completed direct-visibility plan](navigationDirectVisibilityPlan.md)
consolidates proof, implementation, all measurements and the corrected history
of the premature calibration-only no-go. GridForge `4a6b1bd` adds complete slab
observation; Trailblazer `4a1f94d` adds a narrow negative certificate with
single-meter complete continuation. Generic ray consumers and Navigator
production steering are unchanged. Local host math-selection prerequisites are
resolved in `TRB-Issue-135`, `GF-Issue-009` and Gravitas `GRV-Issue-071`.

The unchanged eight-case protocol compares two candidate repeats per cadence
against all four preserved pre-change captures and two post-candidate baseline
controls. Each reference uses the lowest matching baseline median/P95; no
captures or outliers are discarded. Independently audited Flow/500 block costs
are **459.831 ms → 347.445 / 304.583 ms** in the original cadence
(**24.44% / 33.76%** lower), and **454.282 ms → 328.391 / 330.299 ms** with
balanced phases (**27.71% / 27.29%** lower). Blocks contain 64 complete frames.
Original Flow/500 maxima fall from **61.724–70.717 ms** across baselines to
**26.852 / 20.907 ms**; phased candidate maxima are **6.055 / 6.769 ms**.
A*/100, Flow/100 and the separate late/sparse blocked scenes also improve.

**Retention explicitly accepts two target misses:** original Clear100 C1 block
median **+10.1025%**, and balanced Short100 C1 P95 **+10.8732%**, versus the 10%
non-regression limit. Their second repeats are **+5.4458% / +3.8421%** respectively.
Other median/P95 checks remain within 10%; these two are not rounded into passes
or attributed to an unproven environmental cause. Clear/short/ineligible cases
are not advertised as speedups. No selected workload newly fails 31.25 ms.

All **138,240 actual frames** across ten captures preserve exact Int64 replay,
zero recorded allocation/collection overlap and audited executed-binary hashes.
Exact local Release/Lean coverage passes for Trailblazer, its adapter, GridForge
and Gravitas; both library TFMs build. Separate initial-query work counts show
32,490 fewer trace intervals/lookup probes for Flow/500 and 185,531 fewer for
Sparse500, with unchanged covered-address admission and compatible outcomes.
These counts are not game-wide eligibility or elapsed-time estimates.

**TRB-Benchmark-005 remains open.** Every phased Flow/500 measured frame still
exceeds 2 ms. Separate single-run startup/recovery diagnostics preserve behavior
but remain expensive (roughly 254–514 ms for several admission/recovery events);
their allocations are not warmed-frame regressions. The next bounded candidates
are avoiding fences on slabs that cannot certify and examining repeated invariant
setup in the shared collector. Their actual cost and relation to the two target
misses are unproven; any implementation needs separate before/after evidence.
The earlier body-interior shortcut remains withdrawn. This is local source-stack
evidence, not Windows/Linux released-package validation or release approval.

#### Follow-up: withdraw the non-certifying-slab fence experiment

After the user merged the direct-visibility work, this focused slice starts from
Trailblazer `557bd12`, GridForge `4a6b1bd` and Gravitas `aa48f7c` on `develop`.
Only Trailblazer changes. The previous feature's frozen **candidate** is this
slice's pre-change runtime; its source matches the merged runtime and all 613
saved inputs were rehashed before reuse. Earlier pre-feature baselines are not
used to measure this new change.

**Implemented, tested, measured, then withdrawn:** the candidate skipped the
slab observer's intermediate world/graph freshness check when the certificate
was disarmed, a cell was admitted, or the slab did not strictly separate the
endpoints. Possible certificates retained both immediate fences and accumulated
dependency validation; complete continuation retained the original world stamp
and final dependency authority. No public API, budget, allocation, retained
state, geometry arithmetic, cadence or upstream dependency was changed.

The candidate could perform additional bounded mapping work after concurrent
raw-world mutation before returning `Stale`, without authorizing a certificate
or success. Unchanged-world and graph-only-publication outcomes and exact debits
were preserved. The original runtime source is restored exactly: this tradeoff
is not shipped. Retained characterization tests cover clear-path publication, mutation
after the last admitted slab, and mutation before a later geometry ceiling.
The certificate-mutation test now injects at the actual separating wall.

**Matched evidence:** the unchanged eight-case protocol uses three launches,
ten warmups and nine actual 64-frame blocks per launch, separately for original
and balanced cadence. Two fresh unchanged controls and two candidate captures
add **55,296 actual frames**. Comparisons also include the four preserved
identical-runtime controls from the previous feature, for **110,592 actual
frames** with exact cross-capture Int64 replay, zero recorded actual-frame
allocation and no collection overlap. No outlier or completed capture is removed.

| Flow/500 cadence | Preserved unchanged block medians (ms) | Fresh unchanged / candidate block median (ms) | Fresh unchanged / candidate frame P95 (ms) |
| --- | ---: | ---: | ---: |
| Original | 347.445 / 304.583 | 339.680 / 329.008 | 20.803 / 20.072 |
| Balanced | 328.391 / 330.299 | 347.765 / 343.794 | 6.417 / 6.484 |

Original Flow/500 block cost falls **3.14%** against its fresh control, but the
unaffected Ineligible100 control falls **3.37%**. Balanced Flow/500 falls only
**1.14%**, with a **1.05% higher P95**. Clear100 changes **-4.04% / +0.67%**
against fresh original/balanced controls; Short100 changes **+0.41% / +0.63%**,
and Sparse500 **-4.35% / +0.61%**. These are mixed observations, not an
attributable full-frame improvement.

All original median/P95 checks meet the 10% non-regression target against the
best preserved matching baseline. Five balanced P95 checks do not: A*/100
**+20.41%**, Flow/100 **+18.08%**, Flow/500 **+15.96%**, Late100 **+33.34%**
and Sparse500 **+13.33%**. The fresh unchanged balanced control also misses
those five comparisons, plus Short100 (**+10.56%**, versus the candidate's
**+9.73%**). Keep the misses visible without assigning their cause
to the candidate or an unproven environmental explanation. All balanced block
median comparisons remain within 10%.

**Decision:** no attributable benefit is demonstrated, so retain the simpler
original runtime and the useful tests. This does not establish that skipping
fences has no effect, nor does it establish a regression. Every measured
Flow/500 frame still exceeds 2 ms. **TRB-Benchmark-005 remains open.**

The existing sampled trace, filtered to both `RunMeasured` and `SimulateAgents`
to exclude post-frame validation, assigns about **19%** to direct-heading work,
**24%** to guide sampling and **58%** to other controller work (rounded shares).
Sampling is a locator, not a lock-cost measurement or predicted saving. Source
audits find no safe deletion of the pre-sampling lease check: it permits
same-call reacquisition, whereas a stale sample defers retry. Moving occupant
distance checks ahead of type checks would newly read host position getters on
unrelated types. Neither shortcut is implemented. The collector's small
invariant-arithmetic hoist remains unmeasured, not a proven next win.

The follow-up is captured in the
[Navigator Acquisition And Recovery plan](navigationRecoveryPlan.md), implemented
on `codex/navigator-recovery` and approved for squash integration on 2026-09-18.
The user approved opt-in scheduling and requires compatible-work sharing and
multiple requests per frame through the existing queue. Waiting movement,
current-foot adoption, retry, cancellation and guide ownership have explicit
design requirements. The existing four-phase minimum for each warm request is
not acceptable population throughput; phase work must share a real remaining
frame allowance rather than refilling it per request.

The 2026-09-16 baseline lifecycle smoke passes and reproduces 514.013 ms initial
admission, 310.131 ms rebake, 259.267 ms following-frame retry and 13.122 ms warm
post-restore admission. These are single-run diagnostics, not comparative
acceptance. The separate sampled later-frame root attributes about 78.75% to
Flow search; it does not identify the number of cold/prefix builds. The design
owns the evidence details, baseline protocol and implementation checklist.
The reviewed recovery harness and hash-pinned immediate runtime now have two
complete three-process captures: 270 successful actual episodes, exact replay
and no failed/cancelled/censored original requests. The plan owns the detailed
baseline table and build/promotion counts. Final same-build explicit-B captures
reduce Flow/500 cold peak medians from 243.131 / 256.098 ms to 8.939 / 8.960 ms,
but raise cumulative host-frame cost from 243.131 / 256.098 ms to
340.051 / 341.488 ms and last-ready latency from one to 57 frames. Same-map
rebake removes a duplicate build, lowering its cumulative cost 27.03% / 30.15%.
Matched Flow-only C limits trade higher peaks for 28-frame cold readiness;
defaults are unchanged and unsuitable for this crowd burst.

The final Immediate guided controls expose an additional concern: median
64-frame block costs rise 4.5% / 2.2% for A*/100, 6.5% / 4.9% for Flow/100,
and 9.0% / 6.6% for Flow/500 against the paired frozen baseline captures.
Within-launch trends are broadly stable. These are measured regressions without
a source attribution, not an established new correctness defect or a reason to
silently waive non-regression. The plan retains both captures and all first-use,
latency, allocation and work-counter qualifications. Independent source reviews
approve the implementation; final evidence review independently accepts these
measurements with concerns, not unconditional performance approval. The allocation
measurement blocker is now corrected and verified; the Immediate comparisons
and their reviewed acceptance disposition belong to the recovery plan, not a
standalone signal.
Follow-up private-state, cold-path and occupancy corrections left an earlier
complete six-arm Immediate comparison at AStar/100 +1.4–1.6%, Flow/100 +3.3–3.5%
and Flow/500 +3.2–5.0% against both untouched develop controls; they do not clear
the gate. A separate identical-correctness comparison puts Flow medians between
corrected controls and AStar below both, identifying no two-sided scheduling regression
under equal occupancy behavior without replacing the total comparison.
Slower thin-wrapper and lease-layout experiments were reverted. Native hardware watchpoints
now prove the exact retained 6,008-byte failure came from background-GC counter
bookkeeping, not a managed allocation in the measured loop. Strict shared-oracle
corrections pass fresh full Windows/Linux configurations, exact coverage and
documentation checks in v3 without relaxed assertions. Fresh v4 verification
also passes with additional public occupancy tests and two Scheduled semantic
smokes. A subsequent retained Flow-entry experiment was rejected after its fixed
five-arm comparison: a small Flow/100 gain did not extend to both Flow/500
controls, and both Flow cases still failed original total cost. Its portable
characterizations remain. A narrower same-root A* duplicate dependency-walk
optimization preserves both world checks and publication boundaries. It passes
focused Release/Lean review and tests, and its five-arm comparison improves
AStar/100 23.2–23.6% against the parent and 21.3–22.0% against the original
controls. It is retained, with fresh full validation still required. Flow/100
remains 4.4–5.1% and Flow/500 3.1–5.7% slower than the originals; the plan's
total-cost gate stays red. A lazy group-steering reciprocal was rejected after
both Flow populations lost against both parent controls; stronger behavior tests
remain. Public sparse-grid and publication cases expose an inherited Flow
edge-order mismatch. The initial sampler-only correction was incomplete; reviewed
structural numbering now aligns acquisition, sampling and constrained recovery
rays. Three public regressions pass with 973 Release / 968 Lean focused cases.
Reusing two already computed prisms subsequently improves Flow by 1.4–3.7%
against that corrected parent without added state or relaxed validation. The
prism-reuse comparison retains 23.4–23.6% AStar improvement, but Flow still
costs 2.8–3.2% more than the originals. Fresh full Windows/Linux validation
passes 3,046 Release / 2,968 Lean core tests and 65 adapter tests per configuration,
with exact 100% line/branch/full-method coverage and documentation checks green.
Subsequent GridForge world-owned occupancy tracking fixes a reproduced
strong-reference retention bug. Its completed five-arm comparison has drifting
controls with the candidate between both corrected parents in every case; no
speedup, slowdown or equivalence is established. It is retained for ownership
correctness, not claimed to close this performance gap. The recovery plan holds
the separate original/parent comparisons and current verification evidence.
On 2026-09-18 the user authorized committing the Trailblazer implementation for
review and indicated that modest cost for hardened behavior is acceptable.
Fresh Release/Lean precommit verification passes; the user completed review and
approved squash integration on 2026-09-18. The recovery plan is archived. This
does not establish that all cost is explained or bounded by 2–3%; the complete
original/parent ranges and adverse observations remain in the recovery plan.
Other historical
failures are not individually attributed. The unchanged original baseline's
intermittent interval-sort exception remains unresolved after a bounded native
diagnostic non-reproduction. A live-validated occupancy-ticket experiment did
not justify its added state and was removed; all unfavorable measurements remain.
Current verification and diagnostic details
remain in the [archived investigation](navigationRecoveryPlan.md#blocking-branch-regressions).
**TRB-Benchmark-005 stays open**: reduce avoidable
work, measure complete frames and useful-guidance latency, and do not treat
deferring the same work as a total-cost improvement or a 2 ms solution.

Evidence is retained under `artifacts/benchmark005-slab-refinement`; fresh
unchanged controls use `artifacts/direct-visibility-phase0/slab-baseline-*`.
Verified candidate binaries were copied into an isolated, hash-pinned snapshot,
then checked against the actual BenchmarkDotNet children. The original-cadence
capture initially failed its benchmark-host hash gate: short-preflight and full
job PDB paths/identities differed. All 657 method bodies and the normalized whole
assembly match; raw binaries, the original failed gate, normalization recipe and
successful remaining checks are preserved in `host-provenance-reconciliation.md`.
The balanced capture passes the full-job pin directly. Failed profiling-driver
and project-discovery attempts are preserved but provide no timing evidence.

**Final verification:** the same 86 focused cases pass on the original and
candidate implementations. After restoring the runtime, full local Release
passes **2,662 core + 65 adapter tests**, and ReleaseLean **2,590 + 65**, without
failures or skips. Both TFMs build with zero warnings/errors. Both configurations
retain exact **31,135 lines / 12,243 branches / 3,040 covered and fully covered
methods** across core and adapter, without new exclusions. DocFX builds without
warnings. All 4,227 restored Release runtime method bodies match the frozen
pre-change binary; the informational version identifies the newer merged commit.
Independent correctness/Ponytail and evidence reviews have no outstanding
findings. GridForge and Gravitas remain unchanged. This is local Windows
source-stack validation, not Linux CI, released-package validation or release
approval. No new source defect was established, so no issue-tracker entry is added.

#### 2026-09-18 — Recovery integrated; turn-target reuse experiment withdrawn

The user-reviewed recovery branch was squashed into local `develop` as
`f5d53a5`; its plan is archived. Nothing was pushed or released. Fresh merged-tree
tests passed in Release (**3,046 core + 65 adapter**) and ReleaseLean
(**2,968 + 65**), with code/test inputs identical to the reviewed feature.

The first resumed performance experiment reused the target quaternion already
computed by `NavTurning.NeedsTurn` when accepting a turn request. A private
`out` helper removed the second pure conversion without changing public APIs,
arithmetic, thresholds, pending-state semantics or navigation work. Source review
found no correctness issue, and candidate Release/Lean tests and exact coverage
passed. It nevertheless did not establish a convincing whole-frame benefit.

A fresh committed-stack baseline was captured **before** implementation. The
fixed baseline-before / candidate / same-baseline-after protocol used three fresh
processes per arm, each with the unchanged balanced A*/100, Flow/100 and Flow/500
cases, ten warmup / thirty Actual / one diagnostic 64-frame blocks. Candidate
runtime changes were limited to Trailblazer DLL/PDB; all upstream and benchmark
bytes were identical. The initial old-binary hash stop was resolved before any
timing: unchanged source/build inputs had new commit-specific informational
versions and SourceLink metadata. No older binary was silently substituted.

| Case | Before / candidate / after median 64-frame block (ms) | Candidate vs before / after |
| --- | ---: | ---: |
| A*/100 | 108.24030 / 108.81220 / 112.41350 | +0.53% / -3.20% |
| Flow/100 | 64.39215 / 63.09800 / 63.50245 | -2.01% / -0.64% |
| Flow/500 | 340.44790 / 334.43430 / 335.20625 | -1.77% / -0.23% |

Lower is faster. The near-after Flow differences are small relative to process
variation. More importantly, one candidate A* process sustained a **145.79720 ms**
block median throughout its Actual phase; this was not a single outlier. Candidate
A* frame P99 was **2.418441 ms**, versus **1.933582 / 2.147232 ms** in the controls;
frames over 2 ms were **1,928**, versus **33 / 412**. The later unchanged control
also had a slower process, but that does not explain away the worse candidate
observation or prove its cause. No process, frame or unfavorable result was
excluded, and no benchmark was retried. This is not a confirmed source regression.

All **1,107** records retained identical checksum/ray/allocation/GC arrays. The
checksums cover position, velocity and committed cells, not quaternion components.
Nested frame allocations/GC masks were zero; broader BDN diagnostics separately
reported **1,296 B/op for both Flow cases**, unchanged across all arms. All Flow/500
Actual frames still exceeded 2 ms; none of the measured cases exceeded 31.25 ms.

**Decision:** withdraw the runtime change and its private helper. Production source
is exactly the accepted squash again. Keep the useful test improvements: the old
snap test asserted an untouched mock rotation; its replacement checks the returned
rotation for zero/unit/scaled targets, and another test verifies that a rejected
request preserves both the pending target and interpolation. All four new cases
failed under an intentional wrong-target mutation, which was removed before
candidate verification. Independent correctness/Ponytail and evidence reviews
support this bounded no-performance-claim disposition. No new issue-tracker entry
is warranted.

Raw controls, candidate evidence and the rejected implementation diff remain under
`artifacts/benchmark005-post-recovery/turn-target-reuse`; `COMPARISON.md` retains
per-process distributions, tails, stage separation and integrity evidence. The
broader `TRB-Benchmark-005` goal remains open.

Final restored-source validation passes in Windows Release (**3,049 core + 65
adapter**) and ReleaseLean (**2,971 + 65**), including both library target
frameworks with no build warnings or errors. Windows exact coverage remains
**32,108/32,108 lines, 13,164/13,164 branches and 3,158/3,158 methods** for core,
and **186/186, 28/28 and 11/11** for the adapter, in both configurations; full
method coverage also remains exact. All four suites pass on Linux using exact
copies of those Windows outputs, with no skipped tests. This is Linux execution,
not a separate Linux build or coverage collection. Source/runtime integrity
checks pass; `restored-verification` retains the results and final manifest.

After withdrawing the experiment, one **20-second PID-attached diagnostic profile** used the unchanged
frozen Flow/500 baseline, not the rejected candidate. It retained **5,992 scoped
managed samples**, with no lost/truncated events or stacks. All 41 benchmark
records matched the unprofiled baseline's replay/ray/allocation/GC arrays. Sample
scope includes only instrumented host-frame stacks, not acquisition preparation
or outside-frame validation; it spans benchmark phases rather than being an
Actual-only timing comparison.

Current locators are `GridWorld.ChangeSequence` (**1,157 exclusive samples**),
Flow payload lookup (**807 exclusive**), occupancy ticket lookup (**772 exclusive**)
and Flow guide status (**770 inclusive / 764 exclusive**). Turn requests occupy
only **92 inclusive samples**. Inclusive counts overlap, and these are sampling
locations—not additive time, guaranteed savings or a before/after comparison
with the older trace. Evidence: `restored-profile/restored-stacks.json` and its
verification record under the same experiment directory.

**Next focus:** investigate synchronization around world-change and guide-payload
validation. The world-sequence getter currently takes the committed-change lock;
replacing that with an unchecked read would change its synchronization guarantee.
Any experiment must preserve in-progress mutation, graph publication, lease
generation and invalidation boundaries, including reentrant host hooks. Previously
rejected fence-batching and retained-entry experiments remain rejected; a new
attempt needs a distinct, justified mechanism and matched complete-frame evidence.
No such runtime change has been made in this slice.

#### Follow-up: validation-cost audit and scan-distance experiment

On 2026-09-18, the next pass started from Trailblazer `3658197` and GridForge
`9c712ec`. **No runtime optimization is retained.** The synchronization audit
found no safe small removal: the world-change getter waits for in-progress
mutation and publication ordering; Flow checks protect generation, invalidation,
and reentrant host boundaries. Raw sequence reads, fence batching, and retained
cache-entry shortcuts remain unjustified.

The previous managed profile is a locator, not a CPU-time breakdown. All 5,992
scoped samples are marked Managed, but the leading world/cache/status leaves
map near `Monitor.Enter` calls in interpolated managed IL; native instructions
were not captured. That does not measure the helper's cost or establish a
percentage available to optimize. One native WPR
attempt failed to start with `0xc5585011` (system-performance profiling privilege);
no recording or policy change resulted.

Two process-local diagnostics used copies of the existing frozen runtime:

- The world-sequence getter measured 14.46–15.05 ns per call over seven
  million-call observations. A separately counter-instrumented 64-frame block
  counted **152,000 reads**, or 2,348–2,417 per frame. Multiplying those separate
  measurements gives about 35 microseconds per frame as an illustrative scale,
  **not a full-frame measurement, upper bound, or predicted saving**.
- Entry/exit timers around existing components preserved replay and 2,000
  periodic rays in each of five 64-frame blocks. In the final detailed block,
  occupant scanning accounts for about 0.82 ms, Flow sampling 1.28 ms, and
  direct-heading work 1.03 ms of the instrumented frame. Sampling includes
  structural edge resolution (0.28 ms) and body geometry (0.34 ms); these nested
  values must not be added again. Instrumentation changes execution and these
  observations are diagnostic, not accepted uninstrumented performance.

**Implemented experiment:** GridForge's shared 3D scan-distance predicate
rejected after the X square when it already exceeded the squared radius.
Nonnegative saturated sums make that rejection exact, including scalar extremes.
The candidate preserved the original remaining arithmetic, one live-position
read, type/filter order and all synchronization. No API, cache or 2D change was
introduced. Independent correctness and Ponytail review found no source defect.

Use the unchanged `capture-steady.ps1` / `analyze-steady.ps1` helpers under
`.superpowers/sdd/navigationRecoveryPlan`. Each arm ran three fresh processes,
the existing balanced A*/100, Flow/100 and Flow/500 cases, ten warmups, thirty
actuals and one diagnostic block. The candidate cloned the same frozen runtime
and replaced only GridForge DLL/PDB/XML; no benchmark or other runtime was rebuilt
inside a capture. All captures ran serially, without task-owned builds, tests or
profilers overlapping them.

| Case | Before / candidate / after block median (ms) | Before / candidate / after frame P95 (ms) |
| --- | ---: | ---: |
| A*/100 | 108.12 / 107.65 / 110.84 | 1.811 / 1.967 / 1.860 |
| Flow/100 | 64.61 / 63.15 / 64.28 | 1.124 / 1.094 / 1.101 |
| Flow/500 | 346.51 / 336.04 / 343.21 | 6.105 / 5.985 / 6.028 |

Flow/500 pooled block medians improve **3.02% / 2.09%**, but launch medians
overlap: 342.95–355.12 ms before, 332.72–348.00 ms candidate, and 332.39–351.55 ms
after. A*/100 P95 worsens **8.63% / 5.74%**, failing the predeclared maximum 5%
increase against both controls. Retain all observations, including the slower
third candidate A* launch. **Withdraw the runtime candidate**: this is insufficient
evidence to keep it, not proof of a portable regression or an environmental cause.

All **1,107 stage records / 810 actual blocks / 51,840 actual frames** are
retained. The 738 candidate/after-to-before record comparisons match literal
checksums, phase assignments, preparation/periodic rays, allocations and GC masks.
Every measured frame has zero allocated bytes and zero GC-overlap mask. Both
59-file frozen runtime inventories remain unchanged. The restored GridForge
Release DLL exactly matches the baseline hash. GridForge retains **17 meaningful
typed/untyped scan cases** for equality, independent product rounding, saturated
squares/sums, and live positions with saturated subtraction; its
`GF-Benchmark-011` records the upstream disposition.

**Restored-state validation:** Windows Release and ReleaseLean solution builds
cover both `netstandard2.1` and `net8.0` without warnings/errors. GridForge passes
**1,003 tests** in each configuration; Trailblazer passes **3,049 / 2,971 core**
tests plus **65 adapter** tests in each. No tests fail or skip. Exact coverage
remains **9,104 lines / 3,953 branches / 1,132 methods** for GridForge,
**32,108 / 13,164 / 3,158** for Trailblazer, and **186 / 28 / 11** for its adapter,
all fully covered in both configurations with no new exclusions. Linux execution,
CI, standalone Gravitas suites and released-package validation were not rerun.

Evidence lives under `artifacts/benchmark005-validation-costs`: diagnostic
scripts and copied runtimes, raw captures, fixed protocol, candidate patch,
per-process distributions and `comparison-audit.json`. This does not close
`TRB-Benchmark-005`: every Flow/500 actual frame still exceeds 2 ms.

**Next distinct target:** assess reuse of resolved selected-edge geometry while
the exact graph root, guide binding, source and medium are unchanged. Today each
Flow sample repeats structural enumeration and immutable node/prism extraction.
The existing proof-version field cannot certify geometry because `GetStatus`
updates it independently. Any design must preserve exact budget exhaustion and
remaining-meter behavior, within-call rebases, transition completion, freshness
fences, and accounted per-guide retention. This has not been implemented or timed;
do not infer a win from the diagnostic 0.28 ms resolver cost or revive target-only
edge lookup. Broader reuse needs a bounded design, not another lock shortcut.

#### Follow-up: per-guide native-edge geometry reuse

On 2026-09-18, implementation continued from `3658197` in the isolated sibling
worktree `Trailblazer-trb005`, branch `codex/trb005-resolved-flow`. Existing
checkout and upstream changes were preserved. Local-stack dependency versions,
the benchmark source, LOS cadence, work budgets, and frame composition are unchanged.

The implementation keeps one native structural edge, its source/target node
states and cell prisms, and the corresponding Flow payload node inside each
guide. Edge/geometry reuse requires the exact graph version, source node, and
canonical outgoing ordinal. The node lookup also requires the exact address;
each binding pins its original immutable payload even after same-key cache
promotion. Binding/stale/disposal
boundaries clear the memo. Graph-store versions increase strictly, so the key
does not need to retain a graph root. Solid sampling alone uses these cached
node states; Gas/Liquid retain their existing volume path. Explicit connections
and automatic seams retain their existing resolution, avoiding references to
graph-owned portal pages or seam objects.

Every sample still validates current guide/world freshness, checks the actual
body position, and performs portal, heading, recovery, and transition work.
The cache records the **actual structural enumeration debit**, including merge
prefetch and rejected candidates, and that node's exact binary-search debit.
A warm hit consumes the same debit. If the allowance is too small, the original
enumeration or binary search consumes its original partial prefix before failure.
Lookup accounting is captured separately for each within-call source rebase.
Warm reuse therefore does not change sample status,
cursor progress, or any remaining work-meter category.

Thirty-five new cases cover warm/cold outputs and complete-meter equality, exact
budget boundaries and retries, mixed incident candidates, moved feet and source
rebasing, sparse pointy/flat hex grids, compatible publication, and pooled reuse
against different geometry. Changed-root and changed-ordinal resolver cases
assert independently specified targets and debits. Same-key payload promotion
and a rebased node with a different lookup depth have exact/one-below checks.
Deliberately removing graph
identity fails three cases; removing ordinal identity fails two; replacing the
actual debit with ordinal-plus-one fails all six mixed-candidate cases. Replacing
the node lookup debit with one fails all five new promotion/rebase cases. The
correct implementation is restored. Independent correctness and Ponytail
reviews found no remaining source defect.

The fixed memory tradeoff is **856 additional bytes per preallocated Flow guide**
on this Windows x64 .NET 8 runtime (construction at map capacity one: 1,176 to
2,032 bytes, measured over 1,000 retained shells). That is 428,000 bytes for 500
configured guide slots, including idle slots, not a per-frame allocation or a
graph-retention increase. The copied node contains value fields and map-ID strings,
not payload arrays, maps, or graph roots. Payload byte counters do not count these existing
guide shells and are not presented as total memory. The edge-only prototype
added 168 bytes; the geometry-only version added 784 bytes. Their separate
captures remain available for comparison.

Windows local-stack Release and ReleaseLean build both `netstandard2.1` and
`net8.0`. The retained core passes **3,084 / 3,006 tests**, with **65 adapter tests**
in each configuration. Exact merged coverage remains **32,353 lines / 13,226
branches / 3,174 methods**, all fully covered, with no exclusions added. The
initial return-to-Release command incorrectly reused Lean restore assets;
restoring the Release graph corrected that command failure without a source
change. Linux, CI, standalone upstream suites, and released-package validation
were not rerun for this slice.

Measurement evidence is retained in the isolated worktree under
`artifacts/trb005-resolved-flow`: baseline, edge-only, node/prism, and final
frozen runtimes; full logs and manifests; construction-size observations;
mutation logs; exact coverage; and matched capture analyses.

**Geometry-only confirmation.** The original baseline and native-geometry candidate
use the same frozen benchmark/dependency files. Recursive inventories each
contain 57 files; only `Trailblazer.dll`, `.pdb`, and `.xml` differ. The unchanged
three cases run in six fresh processes, ordered baseline/candidate,
candidate/baseline, baseline/candidate. Each process uses 10 warmup, 30 actual,
and one diagnostic block per case, with the established in-process frozen
assembly runner. No builds, tests, or profilers run during timing.

| Case | Median 64-frame block, baseline / candidate (ms) | Change | Median complete frame, baseline / candidate (ms) | Frame P95 change |
| --- | ---: | ---: | ---: | ---: |
| A*/100 control | 108.41 / 110.08 | +1.54% | 1.69 / 1.70 | +1.49% |
| Flow/100 | 63.70 / 57.63 | -9.53% | 0.98 / 0.89 | -8.84% |
| Flow/500 | 335.51 / 305.36 | -8.99% | 5.14 / 4.66 | -9.12% |

Flow/500 process block medians are **334.14 / 340.62 / 334.20 ms** for the
baseline and **303.23 / 305.18 / 307.45 ms** for the candidate. This is a
repeatable roughly 9% local improvement, not a claim of portable precision or
independent samples for every correlated nested frame. Earlier baseline/edge-only/
returning-baseline captures and the first node/prism capture remain archived;
this establishes the geometry-only contribution. The final combined comparison
below is the primary result, not the larger gain against the earliest, slower
baseline.

Both arms together contain 738 exported stage records, including 540 actual
blocks and 34,560 actual complete frames. Literal checksums, periodic ray counts,
preparation counts, phase assignments, frame allocations, and frame GC masks
match across arms and all stages. All measured nested frames allocate zero
current-thread bytes and have zero collection-change masks. This does **not**
mean the outer BenchmarkDotNet operation allocates zero: its separate diagnostics
report 960/1,296/1,296 bytes for Flow/500 control processes and 1,296 bytes for
each candidate process. No causal allocation attribution is established outside
the measured host-frame boundary.

Flow/500 P99 improves from 6.07 to 5.52 ms and the observed maximum from 7.78 to
6.76 ms. A*/100's small measured increase remains visible and within the existing
5% P95 guard; its runtime path is unchanged. Every Flow/500 actual frame still
exceeds the 2 ms allowance. **This is retained progress, not closure of
`TRB-Benchmark-005`.**

**Incremental node-lookup reuse.** A diagnostic-only copy of the geometry
candidate placed about 0.16 ms/frame in the repeated Flow-node binary search
for Flow/500. This inclusive, instrumented observation selected the next target;
it is not acceptance timing or an additive CPU-cost breakdown. Reusing that
binding-local node and source reference adds 72 bytes per guide and still charges
its exact lookup debit. Before capture, the incremental keep gate required at
least 2% improvement in Flow/500 block median, improvement in every corresponding
process pair, and no greater than 5% pooled P95 regression in any control.

The same six-process interleaved protocol passes that gate: geometry-only to
lookup candidate is **304.32 to 295.92 ms/block (-2.76%)** for Flow/500, with
process pairs **308.82 / 297.94**, **304.39 / 296.79**, and **301.80 / 293.39 ms**.
P95 improves **5.31 to 5.14 ms (-3.18%)**. Flow/100 improves **2.78%** per block
and **3.28%** at P95; A*/100 changes **+0.86% / +0.93%**, respectively. All six
literal arrays still match, with zero nested allocation/GC. Outer BDN allocation
is 0 bytes for A* and 1,296 bytes for Flow in every process for this comparison.
Independent source/Ponytail and raw-evidence reviews accept the bounded addition.
The `selection-*` captures retain this comparison separately from the original
baseline so its contribution is not inferred by multiplying percentages.

**Final combined result.** After the node-lookup addition and restored mutation
checks, a further six-process interleaved capture compares the complete retained
candidate directly against the original baseline. The newly built standard
runtime hashes match the frozen timed candidate exactly. This comparison uses
the same unchanged fixture, stages, cases, budgets, and local dependencies.

| Case | Median 64-frame block, original / retained (ms) | Block change | Median complete frame, original / retained (ms) | Complete-frame P95, original / retained (ms) |
| --- | ---: | ---: | ---: | ---: |
| A*/100 control | 107.88 / 110.61 | +2.53% | 1.68 / 1.72 | 1.82 / 1.85 |
| Flow/100 | 62.92 / 55.46 | -11.85% | 0.97 / 0.86 | 1.08 / 0.96 |
| Flow/500 | 333.23 / 294.79 | **-11.53%** | **5.10 / 4.50** | **5.78 / 5.11** |

Flow/500's three process block medians are **329.93 / 334.11 / 337.08 ms**
for the original and **295.76 / 295.20 / 291.62 ms** for the retained candidate.
Its observed P95 improves **11.58%**, P99 from **6.15 to 5.43 ms**, and maximum
from **6.93 to 6.39 ms**. All 738 exported stage records preserve the six exact
arrays; all nested frame allocations and GC masks remain zero. Outer BDN
allocation is 1,296 bytes for all Flow/500 launches and most Flow/100 launches;
Flow/100 control launch one reports 960 bytes versus the candidate's 1,296 bytes.
This outside-frame difference is retained without causal attribution. A*/100's
**+2.53% block / +1.91% P95** observation remains explicit, within the 5% P95
guard, rather than being reported as a zero-cost control. Frames are correlated,
and these headless measurements exclude preparation, initial acquisition,
post-frame validation, physics, rendering, and network work.

**Disposition:** retain the small binding-local refactor and its behavior tests.
No public contract, ray cadence, phase assignment, mutable-world fence, or body
check changed. Diagnostic review of the remaining direct-ray, neighbour-scan,
and commit/controller work found no further small safe deletion: scan filters,
live-position getter order, and publication fencing remain observable behavior.
No upstream runtime change, new benchmark project, or CI mechanism is needed.
This slice has an implemented and independently verified gain; the benchmark
signal remains active because **all 5,760 final Flow/500 actual frames still
exceed 2 ms**. The retained improvement must not be presented as meeting that
allowance or as closing acquisition/recovery latency concerns.

The verified source/tests and updated tracker are brought back to the existing
`develop` checkout without staging or committing. The isolated worktree retains
all frozen runtimes, raw logs, exact-coverage results, and failed mutation evidence.
All seven transferred files match the validated worktree; a fresh Release solution
build and all **316 focused Flow tests** also pass in the existing checkout.

#### Follow-up: lockstep-preserving scan, occupancy, and ray cleanup

On 2026-09-19, investigation continued from Trailblazer `6e4124a`, GridForge
`9c712ec`, and SwiftCollections `4b5715b` in the isolated sibling worktree
`Trailblazer-trb005-spatial` (`codex/trb005-spatial`). The user clarified that
lockstep operation is a stack-wide contract, not an optional navigation mode.
Every experiment preserves fixed-frame ordering, sequential per-agent simulate/
commit, live scan getter/filter order, callbacks, publication checks, budgets,
LOS cadence, and phase assignment. No frame snapshot, parallel simulation,
extra cache, benchmark project, or CI mechanism was introduced.

**Withdrawn candidates.** These were implemented and measured, not rejected
from a source-only estimate:

| Candidate | Flow/500 median 64-frame block, control / candidate (ms) | Change | Decision |
| --- | ---: | ---: | --- |
| Remove redundant metric normalization and enumerate dictionary values directly | 322.59 / 323.37 | +0.24% | Withdrawn; no repeatable improvement |
| Skip discarded nearest-voxel distance arithmetic | 316.53 / 321.56 | +1.59% | Withdrawn; no repeatable improvement |
| Skip the previous-cell prism when occupancy cannot change | 324.43 / 321.60 | -0.87% | Withdrawn; too small and one process pair slower |
| Reuse rectangular opposite corners for bounds and skip a second terminal-ray reference-clear scan | 322.02 / 322.70 | +0.21% | Withdrawn; no repeatable combined improvement |

The same predeclared keep gate applies to each matched comparison: at least
2% lower pooled Flow/500 block median, improvement in each corresponding process
pair, no selected-case pooled frame-P95 increase above 5%, identical replay/
ray/workload metadata, and zero nested-frame allocations/GC. All four fail
the improvement gates; all pass the tail and semantic/allocation gates. Their
three Flow/500 process-pair changes are respectively **+4.21%, +0.14%, -0.81%**;
**-0.35%, +3.22%, +0.96%**; **+0.60%, -2.50%, -1.46%**; and
**+2.98%, -2.13%, +0.01%**. A prior
normalization-only pilot improves 1.81% against its preceding control, below
the keep threshold; it is not used to override the interleaved result.
These observations do not establish a portable regression or a cause for host
variation. All candidate runtime changes above, including the proposed new
SwiftCollections enumerator factory, are removed.

Scan-cell deduplication removal was also source-reviewed but not implemented:
caller-owned result lists can override `Add`, and a shortcut would need a more
complete ownership argument than assuming collection is unobservable. No
unsupported concurrent-use scenario is recorded as a confirmed product bug.

Useful behavior tests remain for exact nearest-cell/tie/distance selection,
noncanonical-but-valid metric fields, scan order and live registration changes,
same-cell tickets, sparse-hole containment, and grid replacement during occupancy
callbacks. The occupancy tests also protect existing invalid-index diagnostics.
Initial test constructor/discard compile errors were corrected before baseline
execution; they were not runtime failures or flaky-test retries.

**Measurement protocol.** Each matched comparison uses six fresh processes in
control/candidate, candidate/control, control/candidate order. Each process runs
A*/100, Flow/100, and Flow/500 with 10 warmup, 30 actual, and one diagnostic block
per case. A block retains the existing 32 untimed preparation frames and 64
complete measured frames at 32 Hz. Together, the two arms contain 738 exported
stage records,
540 actual blocks, and 34,560 actual frames; frames within a block are correlated.
The comparison checks all six literal arrays: checksums, periodic rays,
preparation rays, phase assignments, frame allocation bytes, and GC masks.
Only candidate library binaries, symbols, and corresponding XML documentation
differ in copies of the same
57-file frozen runtime. No build, test, or profiler runs during capture. Outer
BenchmarkDotNet allocation is outside the nested zero-allocation claim.

Raw captures, analyses, source-validation logs, and recursive SHA-256 manifests
are retained under `artifacts/trb005-spatial` in the isolated worktree. `confirm-*`
is the withdrawn normalization/enumerator pair (`final-runtime` is its historical
artifact name, not an accepted final runtime); `distance-*` and `occupancy-*`
identify the other withdrawn comparisons. Absolute timings from this session
must not be compared causally with the preceding session's 4.50 ms result.

`ray-bounds-*` is the final combined experiment, not independent per-patch
attribution. The seven new prism-bound cases cover exact unequal dimensions,
translated coordinates, raw-unit and representable-limit bounds, both hex
orientations, and default prisms. Existing real-corridor, exception, terminal
reset, and reuse tests cover the ray lifetime invariant without synthetic
interruption state. Independent source/Ponytail reviews accepted both changes'
correctness; that did not substitute for the failed performance gate.

**Disposition:** stop this bounded local pass. All runtime experiments from
this follow-up are withdrawn; no performance gain is claimed. The prior accepted
native-edge/node reuse remains intact. Final control and candidate Flow/500
median frames are both about 4.90 ms, and all 5,760 actual Flow/500 frames in each
arm still exceed 2 ms. `TRB-Benchmark-005` remains active. Further work should
first establish a larger repeatable cost reduction, with an explicit ownership
and observation-order contract if spatial queries or controller work are shared.
Lockstep compatibility does not authorize silently changing those semantics.

**Final verification:** restored production source and the retained behavior
tests pass Windows local-stack Release and ReleaseLean builds for both
`netstandard2.1` and `net8.0`, with zero warnings/errors. GridForge passes
**1,038 tests in each configuration**, with exact **9,104 lines / 3,953 branches /
1,132 fully covered methods**. Trailblazer passes **3,093 / 3,015 core tests**
plus **65 adapter tests** per configuration. Core coverage is exactly
**32,167 lines / 13,198 branches / 3,163 fully covered methods**; the adapter adds
**186 / 28 / 11**, respectively. Every total is fully covered, with no new
exclusion or weakened gate. Logs and reports are under `verification` in the
artifact root. Linux, CI, DocFX, and released-package validation were not rerun;
no public API, serialization, wiki, or API-site source changed.

Independent measurement review reparsed all 24 matched logs and 2,952 stage
records, reproduced the summaries and gate failures, and verified runtime
manifests and interleaved process order. The four retained Trailblazer files
were copied back to `develop` with matching SHA-256 hashes; all nine new
occupancy cases also pass in that checkout. Nothing was staged or committed.

#### Follow-up: exact binary-power division and bounded structural mapping reuse

On 2026-09-19, work continued from clean Trailblazer `develop` `0bc60b2`,
GridForge `b288586`, FixedMathSharp `29bfa28`, and SwiftCollections `4b5715b`
in `Trailblazer-trb005-structural` (`codex/trb005-structural`). The frozen
baseline has the same runtime source as those commits; intervening changes
from its Trailblazer `6e4124a` / GridForge `9c712ec` builds were tests and docs.
Lockstep ordering, sequential agent simulate/commit, live getter/filter/callback
observations, exact arithmetic, publication fences, and work budgets stay intact.

**Implemented changes.** FixedMathSharp recognizes binary-power divisors in its
existing unsigned-magnitude division routine. Exact shifts plus the existing
nearest-even right-shift primitive preserve signs, saturation, fractional bits,
and the full unsigned internal dividend range. All other divisors use the
unchanged algorithm. This is portable integer arithmetic, not a .NET 8-only
intrinsic or a relaxed `Fast*` path.

Trailblazer's context-owned immediate-ray workspace retains at most 1,024
immutable mapping facts for qualified single-map Solid direct rays. The key is
the owning graph store, its monotonically increasing published version, and the
exact voxel index; collisions replace entries rather than weakening identity.
A hit reuses node/component/physical lookup facts, not passability or a ray
result. Each attempt still validates live intervals, charges the original work,
records page then component dependencies, reads the effective cell, and applies
the current profile and policy. General rays retain the original path.
Reset and disposal clear the entries, as does the next qualified attempt that
observes a changed published version; publication does not clear them eagerly.
No graph or map root is retained. The measured .NET 8 x64 construction cost is
**65,600 bytes per world context**, including the memo object and its 1,024-entry
array; snapshots are 64 bytes on this runtime and the array remains below the
default large-object threshold.
There is no new public API, serialized state, cadence, or parallel execution.

**Measured selection, not source intuition.** Diagnostic-only copied assemblies
counted 2,332,368 magnitude divisions per 64-frame Flow/500 block, of which
1,666,000 had a binary-power divisor. Separate mapping counters showed 27.43%,
40.33%, and 67.57% hits at 256, 512, and 1,024 entries. These counts select
experiments; they are not CPU shares or predicted speedups. Timed acceptance
uses uninstrumented binaries. Removing the cached `NavigationCell` permits the
larger lookup table without a large-object allocation or a second cell copy.

The one-process pilots also rejected plausible changes: prepared rectangular
slab arithmetic improved only 0.81%; forced multiplication inlining regressed
4.35%; a positive-One multiplication shortcut regressed 4.11%; and a zero-product
shortcut changed only -0.40%. These are diagnostic observations, not established
portable regressions or full acceptance failures. Those runtime edits are all
withdrawn. Seven literal GridForge geometry rows and independent multiplication
boundary/oracle tests remain useful without the rejected implementations.

**Final combined comparison.** After the reachable-code cleanup described below,
the unchanged three-case fixture runs in six fresh
processes, control/candidate, candidate/control, control/candidate. Each process
retains 10 warmup, 30 actual, and one diagnostic block per case; each block has
32 untimed preparation and 64 measured complete host frames at 32 Hz. No build,
test, or profiler runs concurrently. Only FixedMathSharp and Trailblazer DLL,
PDB, and XML files differ in the 57-file frozen runtimes. All observations,
including slow tails, are retained; nested frames are correlated, not independent
replicates. The predeclared keep gate remains at least 2% lower pooled Flow/500
block median, improvement in all three process pairs, and no selected-case P95
regression above 5%.

| Case | Median 64-frame block, control / candidate (ms) | Block change | Median complete frame, control / candidate (ms) | Complete-frame P95, control / candidate (ms) |
| --- | ---: | ---: | ---: | ---: |
| A*/100 | 114.17 / 104.37 | -8.58% | 1.78 / 1.64 | 1.93 / 1.79 |
| Flow/100 | 55.94 / 49.27 | -11.93% | 0.87 / 0.76 | 0.96 / 0.85 |
| Flow/500 | 306.18 / 283.88 | **-7.28%** | **4.73 / 4.39** | **5.32 / 5.01** |

The Flow/500 process medians are **308.45 / 306.65 / 304.72 ms** for the control
and **283.46 / 288.79 / 281.52 ms** for the candidate: every pair improves
(8.10%, 5.82%, 7.61%). Its frame P99 improves **5.44 to 5.15 ms**, and maximum
**5.72 to 5.53 ms**. All 369 paired stage records match the six literal replay,
ray, phase, allocation, and GC arrays plus workload metadata. Every measured
frame has zero current-thread allocation and no collection-count change.
All **5,760 actual Flow/500 frames in each arm still exceed 2 ms**; none exceeds
31.25 ms. Preparation, first acquisition, post-frame validation/export, physics,
rendering, networking, and recovery episodes are outside this timing claim.
The unchanged short Flow/100 blocks emit BenchmarkDotNet's minimum-iteration-
time warning; it is retained, not suppressed. Outer BDN allocation is separate;
no within-frame allocation claim is inferred from those outer measurements.
In the final capture, all six Flow/500 launches report 1,296 B/op outside that
inner frame bracket. Flow/100 control launches report 1,296 / 1,296 / 1,296 B/op
and candidate launches 1,296 / 960 / 960 B/op; A*/100 reports zero. Outer GC
counts also remain zero. The independent audit rehashed all 57 files in each
executed runtime, checked all 738 stage records and 540 outer actual values
against their exports, and reproduced the result without dropping observations.
Timing is not uniformly flat: candidate Flow/500 launch two's early-ten to
late-ten block median rises **287.05 to 290.97 ms**, while its complete process
still improves. A*/100's maximum rises slightly **2.9246 to 2.9373 ms**, despite
better median, P95, and P99; no claim that every tail improves is made.

The earlier pre-cleanup `acceptance-*` comparison is retained separately:
Flow/500 **319.28 to 290.56 ms/block (-8.99%)**, frame median **4.90 to 4.49 ms**,
P95 **5.56 to 5.14 ms**, with all three process pairs improving and identical
replay/allocation checks. It measured a different math binary, so it is not the
final result and is not averaged with the `final-*` confirmation. Different
absolute timings across captures do not establish a cleanup-specific gain.

**Incremental cache acceptance.** A separate pre-cleanup six-process comparison uses
division-only FixedMathSharp in both arms and changes only Trailblazer's mapping
memo. Flow/500 blocks improve **297.12 to 290.22 ms (-2.32%)**; corresponding
process pairs improve **2.89%, 2.43%, and 1.42%**. P95 improves **5.20 to 5.13 ms**.
A*/100 and Flow/100 blocks improve **3.52% and 6.61%**, with P95 improvements of
**3.54% and 6.83%**. This independently passes the same keep gate and justifies
the bounded storage addition; its percentages are not added to the combined
result. Every stage again preserves the six exact arrays and metadata, with
zero nested frame allocation/GC. The `selection-*` artifacts retain this
comparison separately, including all slow observations.

**Behavioral proof and reachable-code cleanup.** Removing the memo's exact
voxel key, published-version invalidation, and store-identity rejection one at
a time makes the corresponding behavior test fail. The failures detect wrong
admission results or a changed lookup/dependency prefix, not just whether the
cache was populated. All three mutations were restored and the 22 focused reuse
cases pass again. The tests also cover profile/policy changes, dense/sparse maps,
physical-grid replacement, reset/republish, budgets and scratch capacities,
allocation-free warm use, and exact construction storage. Tight budgets can
select the generic fallback; those rows prove observable contract parity, not
that every attempted query hits the memo.

The first full FixedMathSharp coverage run passed all tests but exposed one
uncovered line and three branch outcomes in the old generic divider's final
rounding-carry guard. Independent arithmetic review proved that the sole input
pair is full-width dividend `ulong.MaxValue` with divisor `2^33`, now owned by
the binary-power path. The redundant guard was removed at this call only;
the shared rounding helper and its other callers keep overflow handling.
Six literal signed-result cases cover that divisor and its nearest non-power
neighbors. The original red coverage report remains evidence; no exclusion,
invalid-domain test, or weakened gate is used to make it green.

**Final-source validation.** Windows local-stack Release and ReleaseLean builds
pass for `net8.0` and `netstandard2.1` with zero warnings and errors. Trailblazer
passes **3,115 / 3,037** core tests (Release / Lean), plus **65** Gravitas-adapter
tests in each configuration. Separate coverage runs pass the same counts.
Both configurations retain exact **32,213 lines / 13,220 branches / 3,169 fully
covered methods** for Trailblazer and **186 / 28 / 11** for its adapter.

FixedMathSharp passes **2,754 / 2,733** core tests and **8** Chronicler tests per
configuration. Its existing coverage collection, including the FluentAssertions
assembly, is exact **47,872 / 8,852 / 3,453** in Release and
**47,965 / 8,852 / 3,449** in Lean (lines / branches / fully covered methods).
Four independent division-oracle Facts also execute against each actual
`netstandard2.1` math DLL on the local .NET host, with loaded assembly, target,
dependency family, and SHA-256 checks. This is not Mono/Unity or universal
cross-platform certification. Two portable-host setup/audit failures remain
recorded: an incompatible net8 MemoryPack dependency in the first copied host,
and an audit that incorrectly expected the unused Lean attribute shim already
loaded. Correcting those ignored harnesses required no runtime-source change.

Downstream verification also passes in both configurations. GridForge has
**1,045 tests** per configuration and exact **9,104 / 3,953 / 1,132** coverage.
Unmodified Gravitas passes **3,950 / 3,895 tests**, with exact
**56,093 / 15,906 / 5,341** in Release and **56,091 / 15,906 / 5,340** in Lean.
All counts are lines / branches / fully covered methods; no tests failed or
were skipped. Both downstream solution builds are warning/error-free.
Their raw TRX, collector outputs, summaries, and build logs are under
`verification/<repository>-<configuration>` in the same artifact root.
Duplicate collector/TRX coverage attachments have identical hashes within
each run; they are not retries or independent coverage observations.

The final measured Release binaries match the full Trailblazer validation:
Trailblazer SHA-256 `34E8268AE917D317176E9F669FAAE1B0EC2A0557A2D7C48993F023400BFBB25A`,
FixedMathSharp `AE79553F4E98D579FFCCA47F1CD4F41E0418D414151B4370C09A022D7E20192B`.
Independent correctness and simplicity review found no outstanding source
findings; a separate measurement audit reproduced the final result from raw
records and manifests. No test retry or new coverage exclusion was needed for
the final full matrix. Linux, CI, released packages, and DocFX were not rerun.

The nine retained Trailblazer files were transferred back to clean `develop`
`0bc60b2` with matching SHA-256 hashes. A fresh Release solution build in that
checkout passes with zero warnings/errors, followed by all **3,115 core + 65
adapter tests**, with none failed or skipped. The rebuilt upstream math DLL
still matches the final measured hash. Transfer logs and TRX are under
`main-transfer`; nothing was staged or committed. FixedMathSharp has three
changed files, GridForge two test/documentation files, and Gravitas and
SwiftCollections remain source-clean.

**Disposition at the 2026-09-19 checkpoint.** Retain this reproducible improvement
and its behavior tests. `TRB-Benchmark-005` remained active at this checkpoint:
the final Flow/500 median is **4.39 ms**, about
**2.39 ms above the 2 ms target**. This pass did not establish another substantial
safe reduction without changing the live-observation, callback, commit, or
freshness contracts. That is not a proven lower bound or a claim that 2 ms is
impossible. Acquisition and recovery performance are not measured by this
steady-state comparison, and are not closed by it.

Raw pilots, full `acceptance-*`, `selection-*`, and `final-*` logs, frozen runtimes,
SHA-256 manifests, copied
diagnostic binaries, and analyses remain in `artifacts/trb005-structural` in the
isolated worktree. Failed setup attempts are retained separately and are not
substituted into accepted timing evidence. No benchmark project or CI mechanism
was added.

### TRB-Benchmark-004 - Tiny cold Flow protocol has an iteration-position excursion

- **Discovered:** 2026-09-10 while measuring `TRB-Benchmark-003`.
- **Status:** Closed locally on 2026-09-10 with a measurement-protocol correction
  and a documented no-runtime-change decision. This was not established as a
  runtime regression, correctness issue, release blocker, or reason to reopen
  `TRB-Issue-114`.
- **Original evidence:** In the historical `ColdPublicFlow(Plane100)` capture,
  actual invocation 2 was slower in all three launches of both versions:
  baseline 13.472–13.864 ms versus 10.351–10.616 ms for the other invocations;
  candidate 12.385–12.499 ms versus 9.356–9.797 ms. Retain those original
  six sequences in `artifacts/benchmark003/{baseline,candidate}-cold`.
- **Scope:** A payload-cache miss against warmed graph/workspaces/pools is not
  necessarily warmed execution of cold integration. Global setup's repeated
  cache-hit acquisitions do not establish that distinction.

#### Ordered isolation and disposition

All five captures ran serially against unchanged local-stack Release binaries:
Trailblazer `4a022509e99d89a36cd5a5980f0a1c3d7beb6214`, GridForge
`7179ccecb7d32107fec31461177a34d2221fd666`, SwiftCollections
`4b5715b2232930480c207fa6e00944713f5000d6`. This is a new protocol-isolation
build, not the historical candidate. The Windows host used .NET 8.0.29,
BenchmarkDotNet 0.15.8 and the High performance power plan. No inherited
`DOTNET_`/`COMPlus_` overrides were present; only the explicitly labelled
diagnostic changed tiering. Child jobs used concurrent workstation GC.

Every launch used Monitoring, one operation per invocation and no unrolling.
The exact filter `'*ColdPublicFlow*Plane100?)'` selected only 100 nodes, unlike
the historical `Plane100*` filter that also selects 10K/100K. Commands are in
the [benchmark guide](../../benchmarking.md#cold-caches-versus-runtime-warmup).
For the diagnostic, add `--envVars DOTNET_TieredCompilation:0` to the 1-warmup,
100-actual command. Repeat the original short command afterwards.

| Capture in execution order | Launches | Warmups / actuals per launch | Actual observations | Actual min / median / max (ms) |
| --- | ---: | ---: | ---: | ---: |
| Original normal control | 3 | 1 / 3 | 9 | 9.742 / 10.172 / 13.270 |
| Extend actual count only | 3 | 1 / 100 | 300 | 2.280 / 2.630 / 20.600 |
| Extend warmup count | 3 | 100 / 100 | 300 | 2.239 / 2.329 / 5.996 |
| Tiering-disabled diagnostic | 3 | 1 / 100 | 300 | 2.375 / 2.431 / 3.150 |
| Repeat normal short control | 3 | 1 / 3 | 9 | 9.774 / 10.218 / 13.892 |

All **312 warmup and 918 actual observations** were retained and independently
cross-checked against full JSON, with no mismatches. `WorkloadResult` duplicates
were not counted again. The mixed early/late 1/100 median is not a steady-state
statistic; no P99 claim is made from nine observations.

The extended normal runs repeat excursions at total post-setup timed invocation
ordinals **3 and 8**, not specifically an actual-stage boundary:

- With one warmup: actual 2 is 12.891–14.110 ms; actual 7 is 20.516–20.600 ms.
- With 100 warmups: warmup 3 is 12.882–12.988 ms; warmup 8 is 20.129–20.317 ms.
- With tiering disabled: the corresponding actual 2/7 values are 2.388–2.499 ms.
- Returning to the normal short control reproduces actual 2 at 12.955–13.892 ms.

Normal 1/100 actual first-20 means of 8.693 / 10.469 / 10.771 ms fall to
last-20 means of 2.336 / 2.401 / 2.445 ms. Normal 100/100 first-20 means are
2.350 / 2.352 / 2.618 ms, versus last-20 means of 2.291 / 2.347 / 2.351 ms.
The latter still includes about 10% launch-3 drift and actual excursions of
5.857 and 5.996 ms. Keep those observations; longer warmup is not proof of a
perfectly stationary distribution or a universal latency guarantee.

All 15 launch cleanup records match: matched internal preflight settles 100
nodes with 2,048 evaluated edges and 2,079 lookups; Flow payload retention is
8,192 bytes; warm allocation preflight and drained active/reserved/detached
ownership are zero. Separate allocation diagnostics all report 18,576 bytes/op.
These are not per-actual public-request work or GC counters: BenchmarkDotNet
collects extra allocation statistics in a separate invocation after actual
timing, as shown in its [tagged engine source](https://raw.githubusercontent.com/dotnet/BenchmarkDotNet/v0.15.8/src/BenchmarkDotNet/Engines/Engine.cs).

**Decision:** close the narrow watch as warmup/tiering-sensitive measurement
behavior. The exact runtime/JIT mechanism was not traced; no production fix or
change to the runtime configuration is justified. .NET documents
[tiered compilation](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/compilation)
as background optimization, but that general mechanism does not identify which
work caused an individual excursion. The diagnostic is not a recommendation to
disable tiering. Retain short controls as early-invocation evidence and inspect
ordered longer-warmed observations before making warmed tiny-request claims.
Do not reclassify the historical larger-node measurements as steady state,
apply a correction factor, or invalidate their matched-protocol comparisons.

Raw logs/full JSON, generated jobs/runtime configurations, frozen assemblies
and SHA256 provenance are under `artifacts/benchmark004`: `original-control`,
`sequence-1w-100a`, `warmed-100w-100a`, `no-tiering-1w-100a`, `control-repeat`,
`frozen-bin` and `provenance.json`. Reopen only for a new reproducible regression
under a matched protocol or if a specific host needs causal/tail investigation.

### TRB-Benchmark-003 - Remaining traversal cost needs focused isolation

- **Discovered:** 2026-09-10
- **Status:** Closed locally on 2026-09-10; two focused changes are implemented,
  measured and verified, with a bounded no-change decision for prefix skipping.
  This does not close the coordinated release gates or claim that every workload
  is frame-safe. `TRB-Issue-114` remains closed.
- **Evidence:** The matched capture in `TRB-Benchmark-002` below still measures
  median cold Flow acquisition of 287.615 ms at 10K cells and 3,068.373 ms at
  100K. Large cold A* also remains above the full 31.25 ms frame. The supplemental
  `RectObstructed2DAStar` case takes about 160 ms with only 27 settled medium
  states, but evaluates 607 candidates, 406 volume-union checks and 6,140 covered
  voxel intervals. The warm volume Flow acquisition/sample control takes about
  3.6 ms despite zero allocations. These supplemental timings are diagnostic
  observations, not established steady-state distributions.
- **Why it matters:** Scheduling distributes work; it does not remove the
  total cost or guarantee timely arrival of a useful result. Node count alone
  also conceals expensive body-clearance and sampling work. The selected
  input-driven frame results do not establish guided-agent or physics-host
  throughput.
- **Source/profile leads:** In the retained baseline Flow trace, native surface
  candidate preparation occupies about 37% of sampled request time inclusively;
  native edge evaluation and enumeration overlap that share. Incoming traversal
  currently rediscovers an already selected forward edge by enumerating its
  outgoing prefix. Repeated prism construction is another possible contributor,
  but some prism evidence is consumed by Release navigation rays and cannot
  simply be put behind `DEBUG`.
- **Initial isolation scope:** Establish a stable out-of-process timing protocol
  for `RectObstructed2DAStar` and `WarmFlowCacheHit`, then profile the full public
  acquisition/sample boundary to separate union geometry, ray work and cache
  validation. In parallel source analysis, quantify Flow's outgoing-prefix
  rediscovery. Attempt only the smallest measured reuse change after proving
  that it preserves exact cost, edge budgets, dependencies, stale detection and
  failure ordering. Prefix edges currently contribute observable work and
  failure behavior; skipping them is not a safe mechanical optimization.
- **Initial reproduction:** Use the cold command and supplemental protocol recorded
  below. The existing `navigation-volume-routing` benchmark selection contains
  both volume cases; use its out-of-process configuration from the
  [benchmark guide](../../../tests/Trailblazer.Benchmarks/README.md) for the next
  timing decision. Ten diagnostic warmups did not establish steady state in
  every case, so do not use the pooled supplemental deltas as a speedup gate.
- **Exit gate:** Record either a matched improvement with unchanged semantic,
  work, allocation and full-coverage gates, or a bounded no-change disposition
  explaining the remaining workload limits. Do not infer that the library is
  universally fast enough from the first pass or silently weaken query budgets.

#### Isolated cost and focused changes

The follow-up begins from Trailblazer `develop`
`c7bb60973ac14c1ab52121decd76f69357f0d3dc` and GridForge `develop`
`b693e383c1a04e07fd8f4048a6c863b3f7af515d`. Both were clean before the changes.
Use `UseLocalLsfStack=true`; upstream feature changes remain unreleased.

Baseline sampled-thread traces are restricted to the measured execution root,
excluding setup and warmup. Obstructed A* spends about 67% inclusively in body
tracing and 50% in positive body/prism overlap; warm Flow acquire/sample spends
about 81% in body tracing and 66% in positive overlap. These nested shares
overlap and must not be summed or treated as predicted speedups.

Two small changes retain the existing algorithms:

1. **GridForge body tracing:** Reject disjoint whole-sweep/prism AABBs before
   expensive exact positive-overlap math, for both candidates and missing
   neighbors. Reuse existing checked sweep bounds and exact prism-vertex AABBs.
   Inclusive zero-tolerance overlap leaves tangency decisions to the existing
   narrow phase. Work debits and prism validation still precede rejection;
   closure, canonical order, physical snapshots and failure statuses are intact.
   The upstream change is tracked as `GF-Benchmark-002` in GridForge's benchmark
   backlog, not as a Trailblazer-owned geometry implementation.
2. **Trailblazer native evaluation:** Return and reuse the two prisms already
   constructed while resolving source/target passability. Retain complete
   Release ray evidence, exact portals/cost, source-before-target validation
   and default evidence on failure. No retained cache, capacity, public API,
   query budget or dependency rule changes.

The outgoing-prefix audit explains why an apparent shortcut was left alone.
A fully passable degree-`d` node visits `d` incoming candidates plus two
outgoing prefixes of length `d(d+1)/2`, or `d² + 2d` evaluated candidates.
The 10K/100K planes retain exactly 236,408 / 2,388,308 evaluations. Skipping
prefixes would skip work debits, dependency merges and possible earlier
overflow/capacity failures. That is not a safe mechanical optimization.
Prism reuse instead removes two redundant constructions per evaluated native
prefix member: 196,808 / 1,989,608 constructions in these planes. These counts
are source-derived, not independently instrumented timing measurements.

#### Matched measurements

Captures ran serially without competing builds, tests or profiling on Windows
11, Intel i7-9700K, .NET 8.0.29, SDK 10.0.302 and BenchmarkDotNet 0.15.8.
Both versions use the same out-of-process Monitoring protocols and retain all
observations, including outliers. Times below are milliseconds. These are
combined two-patch stack results, not separately measured gains per patch.

Volume: three launches, **100 warmups and 100 actual single-operation
iterations per launch**, or 300 observations per case/version. The longer
warmup replaces the earlier diagnostic ten-warmup comparison. Per-launch
first/last-20 means are retained; candidate obstructed A* ranges from
84.097–85.655 ms across those windows and warm Flow from 1.261–1.344 ms.
Small residual variation remains, but not the earlier large timing maturation.

| Volume boundary | Baseline min / median / P95 / observed P99 / max | Candidate min / median / P95 / observed P99 / max | Median reduction | Bytes, both |
| --- | ---: | ---: | ---: | ---: |
| Internal obstructed A* construction/disposal | 163.354 / 164.125 / 168.066 / 169.481 / 176.321 | 83.346 / 84.491 / 87.275 / 90.754 / 91.927 | 48.52% | 4,544 |
| Public warm Flow acquisition, one sample, disposal | 3.671 / 3.737 / 3.842 / 3.882 / 4.298 | 1.241 / 1.273 / 1.389 / 1.445 / 1.559 | 65.95% | 0 |

Sub-100 ms iterations trigger BenchmarkDotNet's minimum-iteration-time warning;
single requests intentionally remain unbatched. Observed P99 is interpolated
from all 300 raw observations, not a universal latency guarantee.

Cold public acquisition/disposal, **without sampling**: three launches, one
warmup and three actual single-operation iterations per launch, or nine
observations per case/version. This is the existing cold protocol, not a
steady-state tail study. No P95/P99 claims are made from nine observations.

| Cold public case | Baseline min / median / max | Candidate min / median / max | Median reduction | Bytes, both |
| --- | ---: | ---: | ---: | ---: |
| Flow, 100 cells | 10.351 / 10.610 / 13.864 | 9.356 / 9.613 / 12.499 | 9.40% | 18,576 |
| A*, 100 cells | 2.949 / 3.027 / 3.197 | 2.619 / 2.675 / 2.805 | 11.62% | 6,480 |
| Flow, 10K cells | 286.566 / 293.391 / 297.379 | 261.110 / 264.253 / 265.686 | 9.93% | 779,656 |
| A*, 10K cells | 82.010 / 83.084 / 84.823 | 73.590 / 74.655 / 79.724 | 10.14% | 35,320 |
| Flow, 100K cells | 3,171.907 / 3,232.861 / 3,286.268 | 2,910.909 / 2,936.949 / 2,999.373 | 9.15% | 7,698,392 |
| A*, 100K cells | 903.425 / 908.124 / 925.291 | 774.229 / 786.905 / 824.507 | 13.35% | 164,456 |

Commands, after the local-stack Release benchmark build:

```powershell
dotnet tests/Trailblazer.Benchmarks/bin/Release/net8.0/Trailblazer.Benchmarks.dll navigation-volume-routing --filter '*RectObstructed2DAStar*' '*WarmFlowCacheHit*' --launchCount 3 --warmupCount 100 --iterationCount 100 --keepFiles --artifacts artifacts/benchmark003/candidate-volume
dotnet tests/Trailblazer.Benchmarks/bin/Release/net8.0/Trailblazer.Benchmarks.dll navigation-cold-guide --filter '*ColdPublicFlow*Plane100*' '*ColdPublicAStar*Plane100*' --launchCount 3 --warmupCount 1 --iterationCount 3 --keepFiles --artifacts artifacts/benchmark003/candidate-cold
```

Baseline uses the same commands with `baseline-` artifact destinations before
source changes. Profiling uses the existing `dotnet-trace` sampled-thread-time
tool on an ignored harness calling the unchanged volume benchmark. Obstructed
A* uses 100 warmups / 80 measured calls; warm Flow uses 500 / 4,000. Only the
`RunMeasured` root is included in attribution, not the fixture's cold setup.

#### Semantic checks, provenance and remaining limits

All six volume and 18 cold cleanup records match exactly between versions,
including result signals, statuses, work, payload/dependency and drain evidence.
Allocations match in all eight cases. **Warm volume search counters describe
cold preflight**, not the timed sample. A separate untimed diagnostic using a
byte-identical benchmark/probe pair inspects the final immediate-ray meter:
both versions retain 11 lookups, 7 evaluated edges (3 primary / 4 shortcut),
5 union checks, 5 trace intervals, 126 covered intervals and 1 portal check;
all other recorded counters and the sample signal match too. This supplements
behavior/budget tests; it is one final immediate-ray observation, not complete
acquisition/sample accounting or a snapshot of every timed iteration. It is
not a substitute for those tests or a new public API.

Retained local evidence is under `artifacts/benchmark003`: full JSON/logs,
raw traces and stack summaries, frozen binaries and SHA256/version manifests,
the warm meter probe, strict `summarize.ps1 -RequireComplete`,
`verify-evidence.ps1`, and `verify.ps1` with test/coverage artifacts.
The summary requires the exact eight case identities, every launch and sample,
and unchanged allocations; missing suites cannot silently pass the final gate.

The baseline volume child was frozen before mutations and also supplies the
baseline profiling and meter probes. Baseline cold ran from the same unchanged
source/build sequence before mutations, but its separate child binaries were
not hashed before that job directory was reused: no separately verified cold
baseline binary-identity claim is made. Both candidate child sets are frozen;
their seven runtime/dependency hashes match. The benchmark harness is rebuilt
from unchanged source but has different hashes across builds/suites. In the
separate warm diagnostic, the probe, benchmark and unchanged dependencies are
byte-identical, with only the two changed runtime assemblies swapped.

| Runtime assembly | Baseline volume SHA256 | Candidate SHA256 |
| --- | --- | --- |
| Trailblazer | `54B01CB68B51080F742749A84AADD5E748160FDA861D5BB3CD8A550FED3C2CB3` | `120C0168581D082106E7E4A663108ED3DC07996E728F9D9B661A44E611114E42` |
| GridForge | `BC4BD60001024E4372031864805A5F88ECADC812DED79D27565665B6B443BE6A` | `86372D229795D9E834FB25B52055D58245991BA9C22AF4483AD192ACF78B9CAF` |

This is a focused cost reduction, not a claim that navigation is now universally
fast enough. Every large cold candidate observation still exceeds the 31.25 ms
frame, and the small obstructed volume request still takes about 84 ms. One
warm sample is much cheaper but does not establish throughput for 100 guided
agents. Existing frame controls are input-driven and do not include guided
movement or physics. Keep cold preparation/scheduling explicit; measure a real
containing guided-host frame before claiming a crowd-size or frame-budget win.
Do not add a prefix cache or weaken deterministic budgets speculatively.

#### Verification and disposition

- GridForge's six new translating-body cases pass against the pre-change
  implementation; the full 42-test body-trace class passes after the change in
  both configurations. Existing tangency, one-raw overlap, sparse/hex geometry,
  budget and zero-allocation tests remain unchanged.
- Trailblazer's six new native-evidence rows pass before prism reuse. The
  candidate's 306-test focused suite passes in Release and Lean, including
  native/incoming traversal, exact Flow budgets, independent search oracles and
  surface/volume rays. These characterize preserved semantics; the matched
  benchmark is the before/after evidence for the performance change.
- Full local-stack solution builds pass with zero warnings/errors and build
  both library targets. Final Release passes **2,467 core + 65 adapter** tests;
  Lean passes **2,405 core + 65 adapter**, with no failures or skips. Both reports
  contain exactly **30,842/30,842 lines, 12,089/12,089 branches and 3,011/3,011
  fully covered methods**. GridForge passes **825/825** tests in each package
  configuration with **8,848/8,848 lines, 3,777/3,777 branches and 1,114/1,114
  fully covered methods**. Existing coverage settings/exclusions are unchanged.
- The first covered Trailblazer Release run failed one exact-node allocation
  guard at 1,992 bytes. [TRB-Issue-118](../issue-tracker.md#trb-issue-118---rebaserejoin-allocation-guards-use-different-warmup-and-measurement-bodies)
  records the confirmed duplicate warmup/measurement-body inconsistency, shared
  helper alignment and deliberate 22,528-byte mutation failure. The original
  allocation remains unattributed; no allocator fix or cured-flakiness claim is
  made. The first failed run is retained separately from the fresh passing
  `artifacts/benchmark003/validated` matrix, with no retry/tolerance gate. A
  second fresh covered Release core confirmation also passes 2,467/2,467.
- Final reports consume only fresh run directories. Duplicate TRX coverage
  attachments are byte-identical pairs, not independent coverage observations.
  Current Release runtime DLL hashes still match the measured candidate.
- At this pass's closeout, extra GridForge Debug validation passed 818/822,
  with four cursor/contact
  allocation failures. Restoring its complete pre-change production source
  reproduces the same failures and counts; restoring this patch then passes all
  42 body-trace tests in Debug. GridForge's `GF-Benchmark-003` records this
  separate pre-existing signal and its SwiftDictionary generic-key source lead.
  The Debug gate was not green at that point; this patch's local closeout did
  not waive it. The subsequent `GF-Benchmark-003` follow-up on 2026-09-10 confirms
  and fixes value-key boxing in SwiftDictionary's null guards, restoring all
  822 GridForge Debug tests. Its independently reproduced typed-indexer boxing
  is fixed too. SwiftCollections, GridForge and Trailblazer retain exact full
  Release/Lean coverage together against the local stack; Swift also has exact
  full Debug coverage. GridForge's tracker owns the complete closeout, and
  `artifacts/gf-benchmark003` retains its separate baseline, isolation and final
  evidence. This is an upstream allocation fix, not another traversal-speed claim.
- Independent source/test and evidence review found no blocking issue after
  documenting combined-patch attribution, warm-meter scope and binary provenance.
  These are local Windows results, not Linux CI or released-package validation.
- Close this narrow optimization slice. Keep the observed workload limits.
  The subsequent `TRB-Benchmark-004` entry closes the measurement watch with
  ordered protocol evidence; `TRB-Benchmark-005` measures representative
  guided-host frames. Neither follow-up authorizes speculative prefix skipping.

### TRB-Benchmark-002 - Avoidable controller allocations and A* epoch reads

- **Discovered:** 2026-09-10
- **Status:** Closed locally on 2026-09-10; two focused runtime changes and
  behavior/allocation regressions are implemented, verified and independently
  reviewed. This closes the first optimization slice, not the remaining
  performance work in `TRB-Benchmark-003` or the coordinated release gates.
- **Baseline:** Clean Trailblazer `develop` at
  `12988b4c8af943659ed4e496eb589ec4db6a5435`; candidate is that commit plus the
  occupancy-resolution and A* epoch-check changes. No benchmark source, public
  API, scheduler, search budget, serialization schema or upstream source changed.
  Windows 11, Intel Core i7-9700K, .NET SDK 10.0.302 / runtime 8.0.29, Release,
  `UseLocalLsfStack=true`. Captures ran serially without competing test/build
  commands from this task.

#### Narrow causes and changes

1. `NavigatorOccupancyTracker.TryResolveVoxel` normalized an already bound grid
   configuration on every resolution, constructing a topology object. It now
   uses GridForge's existing `GridCellGeometry.TryGetPrism` against live grid
   geometry. On this host that removes 56 bytes per resolution, or 112 bytes
   per moving Navigator frame with two resolutions. No retained cache or new
   GridForge API is needed. Containment rejection still clears the outputs;
   dense/sparse rectangular and pointy/flat hex resolution retain exact identity.
2. `NavigationSurfaceAStarWork.IsWorldCurrent` eagerly read the lock-taking
   `GridWorld.ChangeSequence` property even when no live-world epoch was needed.
   It now short-circuits like Flow. A required world stamp **or** a completed
   simplification proof still forces the epoch comparison. The sampled A* trace
   highlighted this getter, but its roughly 79% sampled attribution is not a
   measured or predicted 79% speedup.

#### Matched cold acquisition

Run the following once for the clean baseline and once after rebuilding the
candidate, changing the artifact label to keep both captures:

```powershell
dotnet build tests/Trailblazer.Benchmarks/Trailblazer.Benchmarks.csproj -c Release -f net8.0 -p:UseLocalLsfStack=true
dotnet tests/Trailblazer.Benchmarks/bin/Release/net8.0/Trailblazer.Benchmarks.dll navigation-cold-guide --filter '*ColdPublicFlow*Plane100*' '*ColdPublicAStar*Plane100*' --launchCount 3 --warmupCount 1 --iterationCount 3 --keepFiles --artifacts artifacts/performance-pass/baseline-cold
```

Each row has three fresh-process launches with three actual samples per launch
and one operation per sample. Times below are **minimum / median / maximum** in
milliseconds, not reliable P99 estimates from nine observations.

| Case | Baseline ms | Candidate ms | Bytes/op, unchanged |
| ---- | ----------- | ------------ | ------------------- |
| Flow, 100 cells | 10.343 / 10.493 / 13.636 | 10.384 / 10.575 / 13.670 | 18,576 |
| A*, 100 cells | 2.951 / 2.988 / 3.064 | 2.937 / 2.955 / 3.085 | 6,480 |
| Flow, 10K cells | 286.681 / 291.647 / 300.005 | 277.347 / 287.615 / 289.803 | 779,656 |
| A*, 10K cells | 85.419 / 86.841 / 90.763 | 80.688 / 82.777 / 84.321 | 35,320 |
| Flow, 100K cells | 3,146.105 / 3,181.650 / 3,217.363 | 3,016.988 / 3,068.373 / 3,096.713 | 7,698,392 |
| A*, 100K cells | 906.486 / 930.817 / 944.929 | 850.420 / 865.609 / 886.003 | 164,456 |

A* medians improved by an observed 4.68% / 7.01% at 10K / 100K. Unmodified Flow
also shifted by 1.38% / 3.56%, so attributing the entire A* delta to the edit would
overstate isolation. No Flow speedup is claimed. All 18 emitted cold counter
records match across versions, as do allocations in every row. Large synchronous
cold requests remain unsuitable for the measured fixed-frame budget.

#### Controller allocation and representative controls

A temporary harness invokes the existing benchmark setup, preparation, body,
validation and cleanup. Per version it captures three fresh processes with ten
warmup and 100 actual invocations for each of ten cases: 10K input-driven frames
with no requests, one warm request and four warm requests; 100/1,000-node A*
corridors; obstructed volume A*, ladder and mixed-action routes; and warm A*/Flow
volume reuse. This is 3,000 actual observations per version, **not** a replacement
for the benchmark suite's canonical timing protocol.

| 100-Navigator frame | Samples per version | Baseline bytes/frame | Candidate bytes/frame |
| ------------------ | ------------------- | -------------------- | --------------------- |
| No acquisitions | 300 | 11,200 in every sample | 0 in every sample |
| One warm acquisition | 300 | 11,200 in every sample | 0 in every sample |
| Four warm acquisitions | 300 | 11,200 in every sample | 0 in every sample |

All 900 measured candidate frames allocate zero bytes; all matching baseline
frames allocate 11,200 bytes. Every corresponding launch retains the same result
signal and emitted semantic/work/retention counters. Non-frame allocation values
are unchanged, and both warm volume controls remain zero-allocation.

The frame includes context simulation, all 100 Navigator simulations and motion
commits, and the selected acquisitions. Its 32 preparation frames per invocation
are untimed. It does not include a physics solver, rendering, networking or
existing-guide following; ladder/mixed cases build routes rather than execute
host actions. Several supplemental cases show within-run timing maturation
after ten warmups, so their pooled timing medians/tails are retained only as
diagnostics, not causal improvements, regressions or steady-state latency gates.

#### Verification and retained evidence

- New moving-frame regression reproduces 28,672 bytes before the fix across
  256 frames and requires zero afterward, while checking movement, current-frame
  committed-cell state, occupancy and absence of duplicate entry events. Four
  topology/storage resolution rows reproduce 14,336 bytes each before and zero
  after across 256 resolutions, with exact physical cell identity assertions.
- A new semantic regression keeps immutable surface A* valid after an unrelated
  raw-world mutation. Existing volume-mutation coverage protects required world
  stamps; the completed-proof mutation test now explicitly proves that its
  admission does not require a world stamp and that the proof has completed.
- The new allocation tests use the repository's 256-invocation warmup and the
  same helper for warmup/measurement. Earlier focused Lean runs during test
  development observed 4,088 / 6,680-byte transients; isolated checks passed.
  Final broad focused runs and the full matrix below pass strict zero-byte
  assertions without tolerances or retries. These observations do not identify
  the cause of the historical, closed `TRB-Issue-114`.
- Final solution builds pass with zero warnings/errors. Release passes 2,461
  core + 65 adapter tests; ReleaseLean passes 2,399 core + 65 adapter tests, no
  failures or skips. Both configurations cover exactly **30,838/30,838 lines,
  12,089/12,089 branches and 3,009/3,009 fully covered methods**, using the
  existing coverage settings without new exclusions.
- Independent source/test and evidence review found no remaining actionable
  findings after clarifying binary provenance and supplemental timing limits.
  Local Windows validation is not Linux CI or released-package validation.
- Local, ignored evidence lives under `artifacts/performance-pass/`: full cold
  BenchmarkDotNet JSON/logs in `baseline-cold` / `candidate-cold`, thread-sampling
  traces and stack summaries, retained assemblies in `baseline-bin` /
  `candidate-bin`, assembly/version/SHA256 manifests, the supplemental harness
  and its 60 logs, `summary.json`, and final test/TRX/Cobertura/HTML reports.
  `capture-scenarios.ps1`, `summarize.ps1` and `verify.ps1` retain the exact local
  supplemental capture, summarization and full-coverage commands.
- Baseline Trailblazer SHA256 is
  `2FC0B7782371F9C85D232CF474FEB58B973613E94B03AD36F0D1184288E5449F`;
  candidate is
  `9811A2020094D046893773DD8CB62F2AB55A4BAFF1B4E3778AF4A299C645C755`.
  All captured runtime dependency hashes match. The cold benchmark assembly was
  rebuilt from unchanged source/configuration and has a different hash; the
  supplemental harness and benchmark assembly are byte-identical across the
  retained before/after directories. Retained manifests, not the reused
  BenchmarkDotNet job output folder, identify the baseline binaries.

### TRB-Benchmark-001 - Guide acquisition exceeds the provisional navigation allowance

- **Discovered:** 2026-09-08
- **Status:** Closed locally on 2026-09-09; focused optimizations and the approved
  [deterministic scheduling plan](navigationSchedulingPlan.md) are implemented,
  verified and independently reviewed. CI/released-package validation remains
  part of the coordinated release gates, not a claim of this local closeout.
- **Evidence:** The Phase 3 out-of-process `SlowAcquisition` protocol measures
  median public Flow acquisition of 5.51 seconds at 10K nodes and 55.42 seconds
  at 100K nodes; public A* medians are 2.14 and 21.92 seconds. Four distinct cold
  requests produce median containing-frame costs of 21.73 and 221.11 seconds.
  Every large cold sample exceeds the full 31.25 ms frame. The canonical 100K
  four-warm-request frame also exceeds the 2 ms allowance in all 300 samples
  (minimum 2.535 ms; sample P99 2.810 ms). Distributions, counters and artifacts are in
  [the acquisition execution record](navigationHardeningPlan.md#phase-3---measurement-protocol-and-baseline).
- **Budget:** Provisional 32 Hz headless host, 2 ms navigation allowance, 100
  existing Navigators and bursts of one or four requests. Finite query work
  limits do not bound elapsed time to one frame.
- **Reproduction:** Run the cold guide/frame and canonical-control commands in the
  [benchmark guide](../../benchmarking.md#cold-public-acquisition-and-containing-frames)
  against the recorded local source stack without competing builds or load.
- **Investigation:** The [request-root profile and source audit](navigationSchedulingPlan.md)
  attributes about 91-92% of sampled cold Flow/A* time to the simple surface-route
  path, including unused Release diagnostic geometry. Warm 100K acquisition
  spends about 95-97% in dependency validation; six full passes visit 9,378 page
  entries per successful acquisition in this workload. These overlapping sampled
  shares are attribution, not predicted speedups. `TRB-Issue-114` is closed as
  an inconclusive investigation in the [issue tracker](../issue-tracker.md); its
  unattributed covered-test observation does not confound these separate
  acquisition traces, and no production allocator fix is claimed.
- **Focused fix result:** After resolving `TRB-Issue-115`, matched cold public
  Flow medians are 1.864 seconds at 10K and 18.924 seconds at 100K; A* medians
  are 0.717 and 7.343 seconds. The same nine-sample protocol shows 65.85-66.50%
  median reductions against the retained historical baseline, with unchanged
  allocations and reported reference counters. Every selected sample still
  exceeds the full frame allowance. Warm/frame performance was not remeasured;
  the [execution record](navigationSchedulingPlan.md#cpu-cost-improvements)
  retains the distributions, provenance limits and remaining decision.
- **Further focused result:** Guarded rectangular portal reuse and method-local
  dependency-proof reuse reduce cold Flow medians to 293.612 ms / 3,225.761 ms
  and A* medians to 87.841 ms / 904.471 ms at 10K / 100K. All 36 cold samples
  still exceed 31.25 ms. The directly measured 100K four-warm-request frame now
  has observed P99 1.870 ms and maximum 1.915 ms across 300 samples, with
  unchanged allocations and reference counters. See the
  [full follow-up evidence](navigationSchedulingPlan.md#cpu-cost-improvements).
- **Final result:** The scheduler-enabled build's four-warm-request P99 is
  1.940 ms across 300 observations, with one 2.129 ms excursion. All 81 scheduled
  actual operations have observed containing-frame P99 below 2 ms (highest
  1.933 ms). The cold cases retain 653,175 frames, including 34 above 2 ms and
  none above 31.25 ms; maximum is 3.924 ms. A* publication reaches 2.669 ms, so
  completion is not universally below the allowance. Both configurations retain
  exact 100% line/branch/method coverage.
- **Disposition:** Warm reuse meets the selected observed-P99 allowance.
  Synchronous cold acquisition remains rejected for the measured fixed frame;
  use loading/off-frame preparation or explicit scheduling. Scheduling preserves
  deterministic ownership and bounds continuation work but has substantial FIFO
  latency: 100K Flow takes about 6 simulated minutes for one request and 24.25
  minutes for the fourth at these conservative defaults. The
  [complete results and limits](navigationSchedulingPlan.md#final-disposition)
  retain every phase, outlier, completion frame and binary identity. No universal
  timing guarantee, automatic Navigator queuing or further speculative search
  optimization is implied by closure.

<a id="experimental-signals"></a>

### TRB-Benchmark-009 - Large sparse movement groups warrant scan attribution

- **Discovered:** 2026-11-25 in the
  [dense-member pilot](swiftCollectionsV9AdoptionPlan.md#phase-2-result--retain-slotmap-2026-11-25);
  follow-up options recorded 2026-11-26 after consultation with the
  [SwiftCollections feature owner](codex://threads/01a1ecc9-e5c4-7062-be1d-731b88753800).
- **Resolved 2026-12-07.** Measured the cost of scanning unused slots in the
  existing movement-group workload. Retain `SwiftSlotMap<MovementGroupMember>`.
- **Original storage pilot.** Use the archived plan's frozen Release/net10.0
  source-mode hosts and exact inputs: baseline `group-capture 5`, candidate
  `group-capture 6`, candidate `group-capture 7`, baseline `group-capture 8`.
  All 2,688 timed frames had matching per-case replay hashes. At 500 controllers,
  SparseLargex4 balanced mean frame cost was **20.652 ms SlotMap / 15.265 ms
  dense** (-26.08%), but the ungrouped control also shifted **7.826 / 7.264 ms**
  (-7.18%) despite doing no member scanning. At 100 controllers Sparse8x16 was
  adverse (**1.322 / 1.603 ms**, +21.31%). These are full-frame observations,
  not exclusive enumeration costs or proof of a general dense-storage benefit.
  The pilot added **75% backing-array element storage**, grew sessions from
  **48 to 64 allocated bytes**, and increased 500 SparseLargex4 population/
  admission median from **44.654 to 132.354 ms**. The plan retains source/DLL
  identities, complete rows, allocation exceptions and measurement limits.
#### Same-capacity scan attribution

The coordinator walks the member slots to reduce position and radius. It scans
again to update formation offsets and bound spread when at least two members
are eligible. SwiftSlotMap checks each slot through its high-water mark. The
frame fixture uses a 100×100 map, 32 Hz, and 100 or 500 guided controllers.
Sparse cases leave holes before the live members.
[Coordinator](../../../src/Trailblazer/Navigation/MovementGroups/MovementGroupCoordinatorState.cs)
and [frame capture protocol](../../benchmarking.md#movement-group-storage-frames).

Use a clean copy of `d7732c8c5817` and build the benchmark project with
`-c Release -p:UseLocalLsfStack=false -m:1`. The Windows x64 capture used
SDK 10.0.400, runtime 10.0.11, an Intel Core i7-9700K, and default tiering.
The frozen host used SwiftCollections 9.1.0, GridForge 12.0.0, and
FixedMathSharp 9.1.1. SHA-256 prefixes for the loaded Trailblazer and
SwiftCollections DLLs were `a3c42e2384fd` and `be7b5736ba41`.
Use a fresh scratch tree and empty output directories for each build. Freeze
the unmodified host and run `group-capture 5`. For the disposable probes,
replace only `Trailblazer.Benchmarks.dll` in a copy of that host.

- **Containing frames.** In both arms, complete ordinary sparse admission and
  all four preparation frames. In the packed arm only, snapshot the live
  references in iteration order, clear each sparse SlotMap, add those same
  references in order, and remap the owning sessions' `GroupIndex` values.
  Assert live order, counts, and backing capacity. This preserves the formation
  history established during admission and leaves ordinary and churn cases
  untouched as controls. Time the existing complete frames after the repack.
  Run `group-capture` 5 and 8 sparse and 6 and 7 packed, in 5/6/7/8 order.
- **Within-process comparison.** Use the same repack logic in a paired capture
  driver that switches arms between blocks for 500-controller Ungrouped, Large,
  SparseLargex4, and ChurnLarge.
  Alternate both arms during warmup, then take eight adjacent 16-frame block
  pairs per case. Alternate which arm goes first, and reverse the initial
  arm and case order between launches 11 and 12.
- **Scan-only probe.** After the unmodified sparse setup, construct a packed
  SlotMap of the same capacity for each group using the same live references
  in order. Per modeled frame, run two concrete `foreach` scans per live group
  member. A non-inlined counting loop sums raw X positions with unchecked
  arithmetic. Warm both layouts for at least 400 ms, then alternate which
  layout runs first in each of 12 pairs of 96 modeled frames. Repeat in
  processes 9 and 10 with opposite initial orders. Check equal checksums and
  zero measured current-thread allocation in every block.

The scan-only median paired deltas below use the 24 block pairs across the two
processes. The additional inspection counts model two complete passes per live
member of each group.

| Controllers | Workload | Extra slot inspections per modeled frame | Added scan time |
| ---: | --- | ---: | ---: |
| 100 | Sparse8x16 | 23,520 | 0.017 ms |
| 100 | SparseLargex4 | 60,000 | 0.046 ms |
| 500 | Sparse8x16 | 119,520 | 0.110 ms |
| 500 | SparseLargex4 | 1,500,000 | 1.134 ms |

For 500 SparseLargex4, the actual scan range was 2,000 versus 500 slots, with
2,048 slots of backing capacity in both arms. The two processes gave paired
scan deltas of 1.266 and 1.102 ms per modeled frame. The unchanged 500-agent
layouts had pooled median differences of at most 0.013 ms. The scan-only
probe uses a fixed member snapshot and a checksum instead of formation math.

In the 5/6/7/8 full-frame runs, per-launch medians for 500 SparseLargex4
were 17.720 and 15.330 ms sparse and 13.293 and 15.193 ms packed. Comparing
the same launch order gives differences of 2.528 ms (odd) and 2.037 ms (even).
Ungrouped shifted by 0.123 and 1.953 ms and ChurnLarge by 3.804 and 0.108 ms
in those same comparisons. All launches exited zero with 42 complete blocks
and 672 timed frames each. Frame hashes matched the unmodified baseline.

With both arms in the same process, the median paired difference for 500
SparseLargex4 was **1.502 ms per full frame** across the 16 block pairs.
Launch medians were 0.938 and 1.502 ms, and 12 of 16 pairs favored packing.
Individual pairs ranged from -1.222 to +4.853 ms. Taking only frames 9–16
of each block gave a 1.612 ms median difference. The pooled control deltas
were 0.000 ms for Ungrouped, +0.050 ms for Large, and +0.010 ms for ChurnLarge.
Both launches exited zero with 64 complete blocks and 1,024 timed frames
each. All hashes matched, no timed frames observed a collection, and both
SparseLargex4 arms allocated zero during the measured frames.

The matched frame result includes lookup and cache effects from changing live
slot locations. The repack runs outside the timer and may affect memory warmth.
These measurements cover fixed membership with prefix holes. Churn cases are
unchanged-layout controls, so future storage work needs its own sparse churn
and admission measurements.

The focused `FullyQualifiedName~MovementGroup` suite passed all 22 tests in
each package profile, `Release` and `ReleaseLean`.

#### Reopening storage work

- **Provider enumeration.** Any hole-skipping experiment must preserve stable
  indices, ascending live-slot order, free-slot reuse, and mutation checks.
  Measure ordinary and churn costs alongside the sparse gain.
- **Conditional consumer experiments:** If an intended large sparse workload
  meets the archived reopening criteria, compare the prior dense pilot with
  an incremental `SwiftSortedList<MovementGroupMember>` ordered view instead
  of rebuilding/sorting the whole view after structural changes. Existing v9
  `Add`, `Remove` and `AsReadOnlySpan` suffice to test the hypothesis. Keep order
  keys immutable while indexed, remove before index reuse, reserve before
  publication and retain one membership authority. Charge shifts, storage and
  failure handling. This does not solve order divergence when ticket generations
  retire. Separately inspect the duplicated session index (`GroupIndex` and
  `GroupTicket.Index`); measure actual allocation size and lookup cost before
  claiming any layout saving.
- **Separate cold-storage experiment:** Existing construction from the map's
  current `State` can rebuild compact dense arrays while preserving ticket
  generations and free-slot order. Test only at a boundary owned by one logical
  group, with its stable identity token and no escaping old map references,
  borrows or enumerators. Fully construct before replacement; never rewind an
  abandoned snapshot. State extraction/reconstruction allocates, copies and
  scans issued-slot history; account for transient old/new storage and regrowth.
  Dense-only compaction leaves the ordered view and larger sessions. This is
  an unmeasured consumer option, not a promised cheap/in-place trim operation.
  Consider a provider trim API only if a successful consumer experiment shows
  reconstruction cost is the remaining material obstacle.
- **Revisit/acceptance:** Require a justified workload and explicit memory,
  admission and churn budgets; repeatable containing-frame gains beyond the
  unchanged-control shift; exact replay/order/issuer behavior; and all archived
  runtime-adoption gates. Test each change separately for attribution, including
  retained heap, transient peaks, and warm allocation. This baseline includes
  the allocation fixes from
  [#008](#trb-benchmark-008---movement-group-updates-allocate-membership-records)
  and [#007](#trb-benchmark-007---heightmap-fallback-allocation-depends-on-executed-codegen).

