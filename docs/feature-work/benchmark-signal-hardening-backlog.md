# Benchmark Signal Hardening Backlog

Track measured performance, allocation, scaling, and benchmark reliability
including observations from active feature plans. Use the [benchmarking guide](../benchmarking.md)
for current workloads and the [issue tracker](issue-tracker.md) for confirmed
correctness defects.

## Intake rules

- Assign the next unused ID, `TRB-Benchmark-019`. Check Git history and keep
  IDs reserved after closure or promotion.
- Cite a completed benchmark, allocation guard, profile, or repeatable run.
  Record workload, revision, environment, profile, command, comparison,
  impact, priority, and next isolation step.
- Keep evidence in tracked files. Promote cross-system or multi-phase work
  into a linked feature plan.
- Close with verified evidence or a documented decision. Reopen the same ID
  when a matched run reproduces the signal or meets its stated trigger.

## Active Signals

Highest priority first. Break ties by impact on representative workloads.

### TRB-Benchmark-014 - Side-view Slide repeats support work on a walkable miss

**Medium · Open · `787041c` · Release, Ubuntu, pinned sources.** With Slide
enabled, `GravitasNavigator2D` can probe again after a completed walkable
miss. The steep fallback spends the **remaining** budget. Crowds on ramps
may repeat most of the support work or exhaust a limit before finding support.

- [Matched 16 Hz runs](done/2026-12-07-planar-locomotion-profiles-plan.md#slide-measurements)
  on the same 45° ramp at a 3/4 threshold took 87 µs/frame for a miss with
  Slide off and 160 µs/frame for a steep hit with Slide on. Discovery,
  candidate and geometry counts rose from 23/17/139 to 46/34/278 at 0 B.
  These are whole frames for one stationary capsule. The
  [TRB-Issue-166](done/issue-evidence.md#trb-issue-166---spatial-slide-reverses-under-braking-and-survives-support-loss)
  rerun measured 88 and 159 µs/frame with identical work counts and 0 B.
  A walkable hit with Slide enabled took 87 µs/frame and one pass.
- Recheck the shared limits with
  `dotnet test tests/Trailblazer.Gravitas.Tests -c Release --filter FullyQualifiedName~SideViewSlide_WalkableAndSteepProbesShareEveryWorkLimit`.
- Evaluate retaining the best steep candidate during walkable selection in
  Gravitas. Compare full frames, work counts and allocations for walkable,
  steep and empty scenes with one rider and a crowd. Preserve walkable
  priority even over nearer steep hits, filters, stable ties and bounded
  work. Incomplete queries must still return unavailable support.

### TRB-Benchmark-016 - Isolate allocation on planar cell crossings

**Medium · Open · `3275c32` and Phase 9 · Ubuntu, .NET 10 Release, pinned sources.**
The [paired controls](done/2026-12-07-planar-locomotion-profiles-plan.md#navigation-measurements)
allocated **262,144 B in 32,768 frames** with 8,192 cell crossings, or **32 B
per crossing** averaged over the run. Alternating within one cell allocated
0 B. Repeated crossings in a crowd can scale with the number of handoffs.
The control uses manual movement and no guide or action.

- On `f566141`, warm 4,096 frames and run the same eight-frame round trip
  for 131,072 frames with tiering off. In both modes and both media, 32,768
  crossings allocated **1,048,576 B**. Keep a second occupant in each cell
  throughout and repeat with the same moving actor. All four runs drop to
  **0 B** despite the same ticket handoffs.
- Runtime allocation ticks sampled 32 B stack nodes for
  `SwiftSlotMap<OccupantEntry>`. When the last occupant leaves, GridForge
  `ScanCell` (`6ac3d32`) returns the empty bucket to the pool. SwiftCollections
  `SwiftObjectPool.Release` (`4f07acb`) pushes it onto a `ConcurrentStack`.
- Evaluate reuse at the pool boundary with the GridForge and SwiftCollections
  owners. Measure empty and shared cells separately. Preserve concurrent pool
  safety, bounded retention, exact tickets and event order. Do not skip handoffs.

### TRB-Benchmark-015 - Separate guided ladder acquisition and action allocations

**Low · Open · `73ac5f0` · Release, Ubuntu, pinned sources.** The
[Phase 8 comparison](done/2026-12-07-planar-locomotion-profiles-plan.md#climbing-measurements)
reproduced **12,560 B per ascent and descent** before and after manual Climb.
Repeated guided trips can create allocation pressure. The pair includes two
immediate A\* acquisitions, six shared physics steps and two completions.
The total cannot identify which stage allocates.
[Phase 9](done/2026-12-07-planar-locomotion-profiles-plan.md#navigation-measurements)
removed a duplicate route request and reduced the pair to **12,288 B**.
Use that result as the new comparison point.

- Run `NavigationPlanarFrameBenchmarks --filter "*SideViewLadder*" "*SideViewSupport*"`
  using the [benchmarking guide](../benchmarking.md). Supported motion alone
  measured 0 B per pair.
- Separate acquisition, held actions, motion and completion in the
  [existing workload](../../tests/Trailblazer.Benchmarks/Pathing/NavigationPlanarFrameBenchmarks.cs).
  Compare repeated trips with a matched route without actions. Identify
  required lease ownership costs and any avoidable per-step allocations while
  preserving the supported exit and once-only completion checks.

### TRB-Benchmark-017 - Settings-only Jump cost

**Low · Open · Ubuntu under WSL, .NET 10 Release, pinned sources.** The
[ownership comparison](done/2026-12-07-planar-locomotion-profiles-plan.md#3-move-jump-and-fall)
measured 876 → 917 ns/frame for settings-only Jump. A fixed CPU rerun of
`1dd3084` → `6c796e3` → `f566141` gave 878 → 956 → 904 on CPU 2 and
867 → 865 → 961 on CPU 3. The original increase did not repeat consistently.
All cases allocated 0 B and matched the peak and rest checks.

- Run a side-view motor at 16 Hz with speed 4, gravity 16, no horizontal
  movement and one press per 32 frames. Accept each target above zero and
  ground at zero otherwise. With tiering off, warm 4,096 frames and time
  32,768 per process. Alternate all three revisions in forward and reverse
  order, six processes per case per CPU. Compare median ns/frame.
- Against `f566141` the hardening pass measured 890 → 900 and 922 → 912
  ns/frame on CPUs 2 and 3. With 262,144 frames, reversing the order gave
  949 → 969 and 917 → 936. Alternating both orders over 16 processes per
  revision per CPU gave 930 → 919 and 920 → 915. The longer tuned control
  gave 1,029 → 1,019 and 990 → 997. No consistent timing change emerged.
- Isolate the airborne step from grounded idle and compare with tuned Jump
  before attributing a cost to module ownership. Require a repeatable change
  on both CPUs before tuning further.

## Resolved Signals

<a id="closed-signals"></a>

### TRB-Benchmark-018 - Spatial liquid entry allocated a module iterator

**Resolved 2026-12-17.** On `f566141`, Windows .NET 10 packages in both
profiles measured 163,840 B per 4,096 dry/wet pairs and per 4,096 isolated
`ClearAllTransientState` calls. Steady wet and dry controls each measured
0 B after warmup. The shared handler now visits installed slots in order
without constructing a discovery iterator. Public enumeration remains available.
The warmed guard measured 10,240 B for 256 entries before the fix and
0 B after it. The final guard includes the late step in both profiles.

- Run `dotnet test tests/Trailblazer.Tests -c Release --filter FullyQualifiedName~RepeatedWaterEntry`
  and repeat in ReleaseLean. Reopen if the [complete frame guard](../../tests/Trailblazer.Tests/Navigation/Motor/Locomotion/WaterLocomotion.Tests.cs)
  allocates on repeated crossings or a reset touches disabled modules.

### TRB-Benchmark-013 - Recovery readiness smoke stops at the invalid-end check

Updated the smoke to expect `InvalidEnd`, invalid-path then stop callbacks,
and a clear arrival flag. It verifies that the original success and failure
stay latched across later treks. Reopen if the smoke fails again and record
the failed agent, acquisition status, callbacks, and latched outcome.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-013---recovery-readiness-smoke-stops-at-the-invalid-end-check).

### TRB-Benchmark-012 - Scheduled crowd bursts need first-motion measurements

Measured cold guided starts through first committed movement. In the
100-agent shared burst, larger slices brought P95 from 2,748 to 252 fixed
frames for A* and from 367 to 10 for Flow, at higher per-frame cost. Queue
capacity alone left the movement wait essentially the same. Both launches
matched replay with all 6,808 measured agents moving. Reopen if a
representative host cannot meet its first-motion and frame-time budgets
together with the existing settings.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-012---scheduled-crowd-bursts-need-first-motion-measurements).

### TRB-Benchmark-009 - Large sparse movement groups warrant scan attribution

Measured a 500-member group with 1,500 empty prefix slots. The extra scan cost
was 1.13 ms per modeled frame. Packing the same members in the same capacity
reduced the median paired full-frame time by 1.50 ms with identical replay.
Retained SlotMap storage. Reopen storage work for a representative workload
with explicit frame, memory, admission, and churn budgets.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-009---large-sparse-movement-groups-warrant-scan-attribution)

### TRB-Benchmark-007 - Heightmap fallback allocation depends on executed codegen

Fixed the boxed enumerator in heightmap fallback. Warmed fallback hits and
misses went from 48 B per sample to zero. Matched full-frame captures preserved
replay, and neither candidate launch showed the spike seen in one empty-registry
baseline run. Reopen if a warmed fallback allocates again or a matched frame
capture reproduces a fallback-correlated allocation.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-007---heightmap-fallback-allocation-depends-on-executed-codegen)

### TRB-Benchmark-008 - Movement-group updates allocate membership records

Fixed by refreshing the existing record for each owner. All four warmed,
steady grouped cases went from 5,600 B/frame at 100 controllers and
28,000 B/frame at 500 to zero, with identical replay hashes. Reopen if a
warmed membership refresh allocates again.
[Reproduction and verification](done/benchmark-signal-evidence.md#trb-benchmark-008---movement-group-updates-allocate-membership-records)

### TRB-Benchmark-011 - Two-worker contention fixtures stop before publication

Fixed the benchmark slices that paused A* in guide replay and reused Flow
workspaces in payload construction. Workers now finish their selected requests
through publication readiness under the original query budgets. Reopen if a
fixture again stops before publication. Record the worker phase, search stage,
and both slice and query allowances.
[Reproduction, traces, and verification](done/benchmark-signal-evidence.md#trb-benchmark-011---two-worker-contention-fixtures-stop-before-publication)

### TRB-Benchmark-010 - Query concurrency sets the up-front cost of a navigation context

Closed after sizing the existing setting. Attachment grows by about 7.41 MiB
per additional query slot. First A* and Flow allocations were constant across
one, two, four, and eight slots, and overlapping A*/Flow reservations completed
up to each ceiling. Use one slot when the host serializes acquisitions. Reopen
for a representative host that needs overlap and exceeds its startup or
two-world handoff memory budget.
[Measurements and reproduction](done/benchmark-signal-evidence.md#trb-benchmark-010---query-concurrency-sets-the-up-front-cost-of-a-navigation-context)

### TRB-Benchmark-005 - Guided frames spend most time in long blocked segment tracing

Closed by maintainer decision. Flow/500 reached a 4.39 ms median and 5.01 ms P95. The original 2 ms navigation allowance remains unmet. Reopen on a representative budget miss or a matched regression.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-005---guided-frames-spend-most-time-in-long-blocked-segment-tracing)

### TRB-Benchmark-004 - Tiny cold Flow protocol has an iteration-position excursion

Corrected the measurement protocol after isolating the second-iteration excursion without changing runtime code. Repeat the matched ordered protocol if the excursion returns.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-004---tiny-cold-flow-protocol-has-an-iteration-position-excursion)

### TRB-Benchmark-003 - Remaining traversal cost needs focused isolation

Reduced measured traversal work and withdrew prefix skipping. Retained semantic, allocation and cold/warm acquisition checks. Revisit for a matched workload with evidence of remaining traversal cost.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-003---remaining-traversal-cost-needs-focused-isolation)

### TRB-Benchmark-002 - Avoidable controller allocations and A* epoch reads

Removed per-resolution occupancy allocation and avoided unnecessary A* epoch reads. Verified matched acquisition, controller allocation, and topology controls.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-002---avoidable-controller-allocations-and-a-epoch-reads)

### TRB-Benchmark-001 - Guide acquisition exceeds the provisional navigation allowance

Reduced acquisition cost and implemented deterministic fixed-frame scheduling. All 81 scheduled operations met the selected observed P99 allowance. Synchronous cold work still exceeded one frame, and conservative FIFO latency remains material.
[Measurements and verification](done/benchmark-signal-evidence.md#trb-benchmark-001---guide-acquisition-exceeds-the-provisional-navigation-allowance)
