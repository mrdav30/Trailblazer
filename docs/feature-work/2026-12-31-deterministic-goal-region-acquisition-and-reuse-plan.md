# Deterministic Goal-Region Acquisition and Reuse

**D1–D3 complete. D4 under review before D5.** [#078](benchmark-signal-hardening-backlog.md#trb-benchmark-078)
and [#077](benchmark-signal-hardening-backlog.md#trb-benchmark-077) started
with [disposable trials](done/benchmark-signal-evidence.md#goal-region-experiments)
on `da3cde1c`. Recheck pacing before changing the defaults.

When 64 walkers head for the same patch of ground, let them share the
work of finding possible destinations. Each still needs a legal start,
a reachable goal and an independent guide. A radius grants permission to
finish nearby. [Formation Placement](2026-12-24-deterministic-formation-placement-plan.md)
owns any promise of distinct places.

## Two lifetimes

- A **published guide** may outlive a graph revision when all its reads
  remain valid. Prove that an edit could neither change the candidate set
  nor invalidate the route.
- A **destination scan** can serve compatible orders in one scheduling
  wave on the same graph and raw world. Discard it across publication,
  even if some published guides survive. Keep it out of saves and the
  long-lived guide cache.

Preserve [arrival semantics](../site/guides/Pathing.md), deterministic
ordering, public APIs, exact orders, defaults and early delivery. A clear
ray to the nearest point can miss a cheaper goal. Keep graph selection.

## D1 — Validate named regions after publication

**Implemented.** A* and Flow now use the same decision from
[spatial admission](../../src/Trailblazer/Pathing/Search/Admission/NavigationEndpointResolutionWork.cs).
A named Solid region can rely on its candidate pages when transitions
are off, registrations cannot overlap, the graph has no closed structural
scope and every enumerated address has a slot. Record the page before
testing eligibility. Otherwise keep the exact graph version, including
for planar regions. Keep raw world, policy, component and route checks.

Each scan reads GridForge's overlap flag once. Registration changes advance
the world sequence. Admission still rejects a graph change mid-scan and
checks the raw sequence around dependency validation. Removing the redundant
result flag recovered 128 B per 128-reader test world. D1 adds no cache or
per-guide storage.

### D1 replay

Repeat the [gate and publication controls](done/benchmark-signal-evidence.md#goal-region-experiments)
against `5184875d` with the same CI pins. All 24 trips repeated with the
same movement hashes, step counts and final positions as the baseline.
The table shows a distant overlay at radius three, A* / Flow.

| 64 walkers | Baseline | D1 |
| --- | ---: | ---: |
| Stale leases | 64 / 64 | 0 / 0 |
| New builds | 64 / 2 | 0 / 0 |
| Frame when the last walker started | 76 / 93 | 74 / 74 |
| Final arrival frame | 106 / 173 | 104 / 104 |

Closing the actual gate still invalidated all 64 readers per algorithm
and required 64 / 1 builds. All 40 combinations of edit, map qualification
and algorithm matched fresh-world status and raw cost on reissue in both
Immediate and Scheduled modes. Only the two fully covered named distant
cases retained a guide. Rebaking the gate map invalidated both algorithms.
With one cache entry, requesting radius one after the distant edit
evicted the radius-three result. The original lease stayed valid and
reissuing radius three rebuilt the route.
The [regressions](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.RegionalPublication.cs)
also cover a rejected page becoming usable, a blocked route reopening,
a second Flow origin, one-below capacity, registration during discovery,
policy changes and reuse of the same admission workspace.

Use the [direct ticket timing method](done/benchmark-signal-evidence.md#delivery-and-frame-cost)
on Windows x64, .NET 10.0.16 Release, four alternating pairs of tiered
processes pinned to CPU 2. Prime 64 starts, then toggle (6, 5) on the
distant map before each wave. Exclude publication itself. Measure 160
waves after 350 warmups. For unchanged regional and exact controls,
measure again after 2,390 warmups. Each entry is the median of process
medians. Frame cost covers acquisition and transfer without movement.

| Scheduled wave | Million cycles, baseline → D1 | Busiest frame, thousand cycles | Allocated bytes |
| --- | ---: | ---: | ---: |
| A* distant edit | 12.75 → 5.50 | 353 → 98 | 103,768 → 23,040 |
| Flow distant edit | 8.81 → 4.74 | 273 → 87 | 43,392 → 23,040 |
| A* unchanged | 4.57 → 4.17 | 71 → 65 | 23,040 → 23,040 |
| Flow unchanged | 4.54 → 4.11 | 73 → 67 | 23,040 → 23,040 |

Warm Immediate checkout allocated 0 B. Earlier short trials of the first
implementation measured 69% more median cycles for exact Flow after repeated
edits. The increase disappeared in exact-only and reversed runs. With
the final scan and longer warmup, exact waves fell from 947 to 889
thousand cycles for A* and 897 to 873 for Flow. Keep both warmup windows
in D4. Avoid attributing startup variation to a specific JIT decision.

Earlier delivery returned end-of-frame lease counts to the unchanged
control. At radii ¼ and one that meant one more simultaneous A* reader
than after a forced rebuild (up to 1,440 B more live payload). Keep
reader pressure in D4. D1's 2,304 candidate visits at radius three
provide the baseline for D2.

## D2 — Share ordered spatial candidates

**Implemented.** For D1's named Solid case the [scheduler](../../src/Trailblazer/Pathing/Search/Guide/NavigationGuideScheduler.cs)
freezes the current submission horizon. Even a later follower in a newer
A* cohort must be inside that original window. No queue reordering or
additional graph leases. Each reader resolves its own start and pays the
original destination cost against its query budget.

The [two buffers](../../src/Trailblazer/Pathing/Search/Admission/NavigationRegionWindow.cs)
match the algorithm, destination and resolution, radius, profile, traversal,
policy and field options on the same graph generation and world sequence.
Each holds up to 32 ordered goals, eight pages and eight components.
The [proof](../../src/Trailblazer/Pathing/Search/Admission/NavigationRegionProof.cs)
captures rejected reads and those already seen by the start independently
of Flow's search recorder. Charge each copied goal and distinct dependency
against lookup credits on save and replay. Tight space or credit falls
back before changing the reader. Drop incomplete captures when work ends,
invalidate on publication and clear references when idle or reset.

### Spatial replay

Against `7e5bc200`, use the [64-order controls](done/benchmark-signal-evidence.md#sharing-destination-work)
at one and 32 candidates per frame. Compare each status and raw cost,
including short budgets, cancelled leaders, reversed starts, blocked
cells, exact orders and unnamed destinations. Count physical probes
separately from the lookup allowance spent copying.

| Warm radius three, 32 candidates | D1 | A* | Flow |
| --- | ---: | ---: | ---: |
| Candidate visits | 2,304 | 99 | 99 |
| Lookup probes | 3,168 | 837 | 837 |
| Last transfer frame | 72 | 7 | 4 |

Alternating radii one and three took 1,472 visits and 46 frames.
Saving only the first scan took 387 and 13. A lazy second buffer took
108 and seven. Replacing general stamp sets with eight-entry lists
released obsolete map references and cut the first buffer from 4,408
to 3,072 B. The second adds 3,024 B. Treat these as per-world high
water marks. No request or guide owns a buffer.

The [budget regressions](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.RegionSharing.cs)
include a missing end slot and a single slotted hex at the center of
a dense grid. Sweep lookup slices 1–230 with two candidate credits
(one start and one goal), both orientations. D1 falsely exhausted the
budget in 106 of 460 trials. Sharing alone shifted the failures to
102 trials. A spatial cursor now waits for frame output room before
spending the next lookup. With no query candidates left it may finish
empty probes, rejecting only when another output is necessary.
All 460 trials then succeeded. With a missing end slot and eight
lookup probes, the last output now gives `InvalidEnd` at one, five
and 32 candidates per frame. This corrects slice-dependent failures.

Across 108 waves (6,912 ticket positions), status and raw cost agreed
with D1. All 24 gate trips kept their movement sequences, step counts
and final places. For a distant edit at radius three the last walker
started on frame 9 / 7 instead of 74 and arrived on 85 / 84 instead
of 104 (A* / Flow). With a blocked center the last arrivals moved
from 200 / 186 to 183 / 172.

Earlier movement increased the peak end-of-frame reader count in
the distant radius-three trip. A* went from 37 to 53 readers and
51,320 to 65,400 leased bytes. Flow went from 38 to 59 readers and
held at 10,232 B. Keep these cases in D4's tight-pool comparisons.

## D3 — Avoid repeated planar admission

**Implemented.** [Planar scheduling](../../src/Trailblazer/Pathing/Search/Planar/NavigationGuideScheduler.Planar.cs)
uses a live route to prove its destination. A compatible follower on
the same source map resolves its own start and deducts the builder's
full destination charge. It can take that route or wait. An admitted
Flow mismatch skips repeated offers on the same publication. Promotion
always enumerates the region again. Exact Flow alone can continue a
frontier. Include the region center in both reader headroom and the
minimum steering reservation. With insufficient room, use ordinary
admission.

Repeat the [planar fan-out](done/benchmark-signal-evidence.md#planar-fan-out)
at radius three. Cycle through eight origins for 64 Flow requests.
The first route arrived on frame one in both modes.

| Mode | D1 visits / last frame | Skip known mismatches | Also reuse destination |
| --- | ---: | ---: | ---: |
| Top-down | 3,744 / 117 | 1,560 / 49 | 216 / 9 |
| Side-view | 4,608 / 144 | 1,920 / 60 | 240 / 9 |

Across 160 planar waves, all routes, costs and expected failures
matched, including exact orders and missing centers. Neither first
nor last delivery slipped. With grouped A* starts, top-down visits fell
from 832 to 160 and side-view from 1,024 to 184. Last transfers moved
from 26 and 32 to six.
Interleaved distinct A* starts still need separate builds. The
[top-down](../../tests/Trailblazer.Tests/Pathing/Search/TopDown/NavigationTopDownTests.RegionalFlow.cs)
and [side-view](../../tests/Trailblazer.Tests/Pathing/Search/SideView/NavigationSideViewTests.RegionalFlow.cs)
tests cover capacity, differing source maps and support costs. Switching
only planar destination reuse on and off also matched 6,960 hex requests
across both orientations, four radii and tight lookup or candidate
limits. All 3,356 successes agreed on step count and cost. The remaining
3,604 exhausted their budgets. In the 160-wave comparison, 56 last
transfers improved and 104 tied. Node and edge counts never changed.

### Cost to carry into D4

Repeat D1's Release method with three alternating pairs of fresh
processes on CPU 2. Prime 64 starts, measure 160 waves after 2,390
warmups and compare medians of process medians. Count the entire
Scheduled wave including collection. For each wave take the maximum
frame cycles before computing its median. No movement in this timing.

| 64 warm tickets | Thousand cycles per wave, D1 → D3 | Busiest frame, thousand cycles |
| --- | ---: | ---: |
| Regional A* | 4,161 → 1,229 | 65 → 210 |
| Regional Flow | 4,089 → 1,098 | 66 → 380 |
| Exact A* | 912 → 962 | 168 → 180 |
| Exact Flow | 889 → 875 | 206 → 208 |

All four still allocated 23,040 B per warm wave. Setup grew 152 B
in the same x64 world. In the first radius-three wave after priming,
A* allocated 4,832 B more and Flow 3,072 B more. Planar destination
accounting uses a lazy 64 B object. Immediate checkout stayed at 0 B.
An early version raised Immediate regional costs. Reusing the named
map ordinal across addresses brought 64 Immediate regional requests
from 3.38 to 3.26 million cycles for A* and 3.62 to 3.21 for Flow
(240 samples after 1,200 warmups). Exact Immediate medians moved from
719 to 749 and 733 to 715 thousand cycles respectively, with one A*
pair reversing direction. Repeat both controls.

At one candidate per frame, the first spatial transfer stayed at
frame 36 and the last moved from 2,304 to 99. The short A* controls
also showed a 12,336 B second-wave variation on D1 at 32 credits and
on D3 at one credit. It disappeared by wave three. Keep first-use
and warm measurements separate.

Both source profiles built with the pinned siblings. Release passed
5,773 core and 348 adapter tests. ReleaseLean passed 5,526 and 324.
Both assemblies passed the raw coverage gate in each profile.

## D4 — Bound the work in a busy frame

### Separate warmup from queue history

Repeat the [D3 controls](#cost-to-carry-into-d4) with **one world per
algorithm**. In order, prime and measure 64 exact requests, radius
three, exact again, then alternating exact and regional requests.
Keep the same 64 starts. In two reversed pairs of D1 and D3 processes
the earlier 5.5% exact A* increase did not repeat.

| Exact A* after 2,390 warmups | D1, thousand cycles | D3, thousand cycles |
| --- | ---: | ---: |
| Before the region | 1,159 / 1,150 | 1,109 / 1,090 |
| After the region | 902 / 891 | 894 / 893 |

Check `JitInfo.GetCompiledMethodCount()` across each 160-wave sample.
After 350 warmups the first exact A* sample still compiled 107–239
methods. After 2,390 warmups it compiled 3–29. The later exact sample
compiled at most one. This makes measurement order important. It does
not isolate a particular JIT decision. With tiering disabled, restoring
only D1's equality comparison also failed to explain a 5.5% difference.

### Keep a completed scan through cancellation

With one candidate per frame, queue a radius-two order, a radius-one
order and a second start for radius two. Cancel the middle order
during discovery. Both algorithms visited five candidates on the final
order because the unfinished buffer hid the other result. Restore
the completed buffer on abandonment. Only the start needs a visit.
Publishing while the second scan is paused invalidates both buffers.
The first region needs all five visits again.

### Pacing the copies

Keep the existing controls. In the [direct ticket trial](done/benchmark-signal-evidence.md#delivery-and-frame-cost)
prime 64 different starts. Allow 32 candidate credits and 8,192 lookups.
Replace one regional request with an exact one in a separate run.
The table shows A* / Flow transfer frames on `2361dd60`. Each
experimental cap counts admissions with a saved scan and yields before
the next one, across cohorts.

| Operations | Replay cap | First | Last | Exact at position 33 | Exact at position 64 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 96 | None | 2 / 2 | 7 / 4 | 4 / 4 | 7 / 5 |
| 88 | None | 2 / 2 | 7 / 4 | 4 / 4 | 7 / 5 |
| 64 | None | 2 / 3 | 9 / 6 | 6 / 4 | 9 / 7 |
| 48 | None | 2 / 2 | 12 / 8 | 7 / 6 | 12 / 9 |
| 32 | None | 2 / 2 | 17 / 11 | 10 / 7 | 17 / 12 |
| 96 | 16 | 2 / 2 | 7 / 5 | 4 / 4 | 7 / 6 |
| 96 | 8 | 2 / 2 | 9 / 9 | 5 / 6 | 9 / 10 |

At 64 operations the first Flow frame went entirely to grouping.
At 88 the maximum lookup spend fell from 480 / 960 to 440 / 880.
Eight replays lowered it to 360 / 360 but delayed the unrelated order.
A separate replay cap would add a control specific to spatial copies.
Both planar modes already pace their own work with the shared limits.

Lowering **lookup** credits exposed a different problem. The reader
could afford a saved result, but after checking its start it sometimes
lacked room to copy the whole list in the same frame. A cold scan
then repeated work. Waiting for an entire fresh slice cost up to 26
extra frames on the warm all-regional wave at 30 credits.

[Copy goals in order](../../src/Trailblazer/Pathing/Search/Admission/NavigationRegionProof.cs)
using the reader's existing goal count. Charge each copy in its actual
frame. The writer had to fit all goals and dependencies in one frame,
so the dependencies always fit a fresh slice. Record them together and
deduct the logical charge once. If the proof becomes stale, discard
the unfinished reader. Tests split inside the list and just before
the dependency records. No change to query budgets, default pacing,
planar admission, public APIs or saves.

### Replay against D3

Use the [same gate](done/benchmark-signal-evidence.md#sharing-destination-work)
in each algorithm. Sweep lookup limits 16, 24, 28–50, 60, 80, 90,
100, 128, 140, 160, 180, 200, 220, 240, 260, 280, 300, 320, 350,
400, 440, 480, 640, 880, 900, 959–961, 1,024 and 8,192.
Compare a cold wave, a warm wave, one exact order at position 33 or
64 and alternating exact and regional orders. Transfer each lease
on its first eligible frame. Across 520 waves all 33,280 raw costs
matched. First delivery always tied. 19,023 orders transferred sooner,
none later. The last transfer improved in 385 waves and tied in 135.

| 240 lookups per frame | A* | Flow |
| --- | ---: | ---: |
| Warm candidate visits | 239 → 99 | 239 → 99 |
| Warm first / last frame | 2 / 13 → 2 / 12 | 2 / 13 → 2 / 12 |
| Cold first / last frame | 2 / 34 → 2 / 33 | 16 / 43 → 16 / 42 |
| Warm peak live leases | 6 → 7 | 7 → 8 |
| Exact at position 33 | 7 → 7 | 7 → 7 |
| Exact at position 64 | 13 → 12 | 14 → 13 |

Peak pre-collection leases held steady in 471 waves, fell by one in
20 and rose by one or two in 29. Default warm peaks stayed at 12 / 25.
Default cold allocation stayed at 405,856 / 346,104 B. All warm waves
allocated 23,040 B. At 16 credits a full capture still cannot fit.
Each algorithm visited 2,304 candidates and delivered the last guide
on frame 198. Leave room for an initial capture when pacing a host.

The separate one- and 32-candidate controls matched across all 108
waves, including cancellation and budget failures. All 160 planar
waves and 24 spatial Navigator trips matched, including the trajectories
and final places. Prime and release each guide separately to repeat
radius three with one, two and four live leases per pool. All 12
distant-edit and blocked-center trips matched and drained. A single
lease still serialized movement, taking up to 4,203 frames for the
last arrival. Size the reader pools separately from frame pacing.

At 240 lookups all 16 Navigator trips also matched movement sequences
and last arrivals with one, four, eight and 128 leases. The distant edit
at 128 leases raised peak readers from 50 / 51 to 51 / 52. Pool
limits stayed fixed. Review the higher peak before D5, then recheck
these limits with avoidance enabled.

### Admission and checkout cost

Use the [shared index](../../src/Trailblazer/Pathing/Search/Admission/NavigationBatchIndex.cs)
to retain only ordinal and input mapping. After sorting, each input
knows its rank in the admitted prefix. Pass immutable cache keys and
cohort queries by reference. Returning an admission flag to avoid a
second lock did not consistently improve the result. Keep the gate
contracts. The 64-ticket scheduler admits singletons, so these
measurements do not estimate the benefit of faster multi-item polling.
The two eight-entry arrays shrank by 3,840 B per default world on x64.
No new regional buffers. Copy progress lives in the endpoint workspace.

Screen one change at a time with tiering disabled. In thousands of
cycles per warm regional wave, passing only the slot back to callers
gave 1,329 / 1,165. The compact index gave 1,288 / 1,134. Readonly
comparisons alone gave 1,266 / 1,161. Combining index and comparisons
gave 1,207 / 1,094 against 1,323–1,356 / 1,184–1,211 on D3.
These short trials informed the design before incremental copying.

Repeat D3's regional-first order with three alternating pairs, separate
worlds in the same process. Before splitting copies across frames,
exact Scheduled A* moved from 960 to 906 thousand cycles. That brings
it close to D1's 912. Exact Flow moved from 859 to 803. Regional Flow
varied by process (940–1,022 vs 884–1,252). Warm Immediate checkout
kept 0 B. Exact orders moved from 715 / 724 to 681 / 694, regional
orders from 3,182 / 3,286 to 3,093 / 3,173.

### Final comparison with D3

Compare `2361dd60` with D4 on Windows x64, .NET 10 Release, pinned
to one logical processor. Run four alternating process pairs at 8,192
lookups using the same-world order above (160 waves after 2,390 warmups).
At 240 lookups run three pairs with tiering disabled (360 waves after
360 warmups). Compare builds within each row. Keep 32 candidates and
96 operations per frame. Prime all 64 starts with Immediate requests.

Wave cycles include submission through disposal. Frame samples include
`Simulate`, collection, disposal and `LateSimulate` without movement.
Use the median of process medians for wave cycles and the highest
frame cycles in each wave. Pool elapsed frame samples for the tails.

| Regional wave | Wave kcycles | Busiest frame kcycles | p95 µs | p99 µs | Max µs |
| --- | ---: | ---: | ---: | ---: | ---: |
| A* at 8,192 | 1,100 → 995 | 200 → 172 | 61 → 50 | 69 → 62 | 224 → 659 |
| Flow at 8,192 | 895 → 821 | 308 → 275 | 106 → 80 | 128 → 95 | 2,058 → 284 |
| A* at 240 | 1,652 → 1,298 | 157 → 118 | 44 → 34 | 57 → 44 | 286 → 250 |
| Flow at 240 | 1,526 → 1,221 | 147 → 115 | 42 → 33 | 49 → 43 | 594 → 115 |

Regional peak cycles improved in every pair. Across the 640 waves at
8,192 lookups, p99 of the busiest frame fell from 284 to 237 thousand
cycles for A* and 465 to 374 thousand for Flow. The earlier exact A*
signal varied with run order. At 8,192 lookups, exact A* before and
after a regional wave used 1,154 → 1,076 and 890 → 840 thousand cycles.
Flow used 873 → 830 and 919 → 819. Alternating orders used 951 → 899
and 975 → 959. Individual pairs disagreed on some controls. At 240
lookups alternating A* stayed at 205 thousand peak cycles even as
total cycles fell 15%.

Elapsed time varied more. Exact A* after a region rose from 64 to 73 µs
at p99. Alternating Flow rose from 65 to 75 µs and one frame took
11.5 ms. That wave peaked at only 331 thousand thread cycles. Both
builds had exact frames over 9 ms during waves with JIT activity.

Repeat at 8,192 with tiering disabled, four pairs and 360 waves
after 360 warmups. Alternating Flow p99 moved from 104 to 100 µs
and the maximum from 948 to 272 µs. Exact A* after a region moved
from 101 to 99 µs at p99. Regional Flow p99 rose from 146 to 150 µs
despite lower peak cycles in every pair. Elapsed tails remain noisy
on a shared machine. Repeat the mixed queues with whole crowds in D5.

Both pinned source builds passed all core and adapter tests on Windows
(5,784 + 348 Release, 5,537 + 324 ReleaseLean) with 100% reported
line, branch and executable-method coverage in each assembly.

## D5 — Verify whole crowds and hand off to F1

Repeat the [M6 gate](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#shared-rebuild-after-publication)
and planar routes with original, reversed and grouped submissions. Include
standalone tickets and Navigators, one and many origins, cold and warm
worlds, live edits, blocked centers, default local forces and zero weights.
Compare 64 and 128 actors before a 1,000-reader pressure run. Check
rectangular, sparse and both hex topologies where supported.

Track first committed movement separately from transfer and arrival.
Compare route costs, selected terminals, accepted trajectories, holds,
late searches, overlap and spacing. Require repeatable same-build replay,
explain any timing-induced movement differences and agree on measured
tradeoffs. Rerun exact controls, both profiles, full coverage and guide
checks. Document any changed behavior and send the results to
[F1](2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough).
