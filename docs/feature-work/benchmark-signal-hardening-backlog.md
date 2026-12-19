# Benchmark Signal Hardening Backlog

Track measured performance, allocation, scaling, and benchmark reliability
including observations from active feature plans. Use the [benchmarking guide](../benchmarking.md)
for current workloads and the [issue tracker](issue-tracker.md) for confirmed
correctness defects.

## Intake rules

- Assign the next unused ID, `TRB-Benchmark-031`. Check Git history and keep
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

### TRB-Benchmark-030 - Isolate top-down swim time for 64 actors

**Low priority.** Against `ee7485c5`, [Phase 14](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-14-timing) measured 0 B and identical
accepted motion. Switching between four swim and four coast frames cost 353 vs 331 ns
per actor in the mixed run and 349 vs 338 ns in isolation (15/16 pairs slower).
The isolated difference adds about 0.7 µs per 64-actor frame. Steady swim
also rose 8 ns in isolation but split by CPU. No listeners were installed.

Repeat the linked WSL .NET 10 Release loop with local siblings on CPUs 2 and 3.
Use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 4096 Pool PoolFlip`.
Alternate revisions and order. At 16 Hz set speed 4, acceleration 256,
drag 0 and buoyancy 1. Use `NavigationWaterContact2D.TopDown()` for wet
contact at the surface. Reverse direction every eight frames.
Compare one and 64 actors. Separate water sampling and contact publication
from start/stop dispatch before tuning. Keep unsampled and dry distinct.

### TRB-Benchmark-021 - Isolate tuned side-view Jump time

**Low priority.** The [Phase 2 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#full-frame-comparison)
against `3233abf` kept the tuned arc and 0 B but added 0.4% and 4.0% to
the two CPU medians. Earlier passes also varied. Settings-only and matched
impulses showed mixed results. The cause and crowd impact are unproven.

Repeat the [three Jump controls](done/benchmark-signal-evidence.md#matching-the-arc)
in a temporary standalone .NET 10 Release driver on WSL with local sources.
Use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 4096 settings match tuned`
and repeat on CPU 3. Alternate revisions and case order. Set gravity 16
and an uncapped world on Phase 2. Compare one and 64 actors with a single
batch timer, separating airborne and idle frames. Vary only the cap next
to isolate checked uncapped integration. Preserve the tuned 26/16 peak.

### TRB-Benchmark-024 - Check swim cost at a quarter turn

**Low priority.** With default Water and drag, a spatial swimmer moving
right at 90° yaw took 1,609 vs 1,581 ns per frame on CPU 2 and 1,586 vs
1,554 on CPU 3. Six process pairs per CPU against `f41e972` had overlapping
ranges, identical motion and 0 B. Straight swimming improved by 25–27%.
The 180° results varied by CPU. A rotation cost is unconfirmed.

Repeat the [Phase 5 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-5-verification)
on WSL .NET 10 Release with local sources. Leave Water and drag at defaults.
Run `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 8192 steady turned yaw`
and repeat on CPU 3. Compare fixed yaw (quaternion 0, 1, 0, 1) with a
changing heading, keeping input and traces matched across revisions.
Isolate local speed selection if the slowdown repeats on both CPUs.

### TRB-Benchmark-025 - Isolate default swim frame time

**Low priority.** In the [Phase 9 mixed runs](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-9-timing)
against `83fadd76`, default spatial swimming at identity rotation took
55 and 29 ns more per frame on CPUs 2 and 3. Tuned swimming stayed within
1.2%. Top-down swimming varied by CPU. In isolation across 12 pairs per
CPU, spatial medians fell 1.6–1.9% and top-down fell 1.0–3.6%. Ranges
overlapped, traces matched and movement allocated 0 B. The cost of rate
selection is inconclusive. This case needs no turn or guide.

[Phase 10](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-10-timing)
against `e61ab2c9` split the default spatial result across CPUs. Tuned
swimming took 29 and 20 ns more. Include `PoolTuned` as a control.

Use the linked WSL .NET 10 Release drivers with local siblings. Compare
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 131072 Pool`
and `dotnet Probe.dll 32768 Swim` under the same settings on both CPUs.
Alternate builds. Repeat after warming flight first. Vary drag alone,
then sideways speed, before attributing a difference to rate selection.

### TRB-Benchmark-027 - Isolate movement notification cost

**Low priority.** In [Phase 11](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-11-timing)
against `dffdc37f`, single-actor side-view jumps and spatial walks with
no listeners took 14–55 ns more per step. Both increases reversed on one
CPU with 64 actors. In that batch, side-view jumps with four counter
callbacks every 16 frames cost 16 / 25 ns more per actor per frame than
unobserved jumps. Traces matched and warmed steps allocated 0 B.

Repeat the linked WSL .NET 10 Release driver using local sources and
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 2048 SideJump XYZWalk`
for 64 actors on CPUs 2 and 3. Compare untouched motors, an accessed
`Events` container after unsubscribing and active counters. Separate
transition and steady steps before changing signal collection or dispatch.

### TRB-Benchmark-029 - Isolate top-down occupancy crossings

**Low priority.** In [Phase 13](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-13-timing)
against `32cd4900`, alternating between two adjacent cells took 0.4% more
per frame by median paired change. In isolation the difference was +1.0%
(16 of 24 pairs slower). CPU medians moved in opposite directions. Traces
matched and both builds allocated 0 B. A repeatable cost is unconfirmed.

Repeat the linked WSL .NET 10 Release driver with local sources using
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 131072 TopCross`
and CPU 3. Alternate revisions and compare stationary and crossing frames
for one and 64 actors, with and without a cell listener. Include side-view
as a control. [Phase 14](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-14-timing) saw both planar stationary costs rise, too.
If both CPUs reproduce the increase, time ticket transfer and notification separately.

## Resolved Signals

<a id="closed-signals"></a>

### TRB-Benchmark-028 - Blocked side-view mantle cost

**Resolved 2026-12-18.** Before skipping zero-velocity projections, the
[Phase 12 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-12-timing)
against `cc1403d7` showed 1.2–2.3% higher blocked side-view medians without
a validator. The final isolated run took 1,213 / 1,207 ns on CPUs 2 / 3
against 1,214 / 1,219 ns at baseline. Opting in cost 1,225 / 1,225 ns.
The earlier increase did not persist. Timings overlap and warmed steps
allocated 0 B.

The [Phase 14](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-14-timing)
blocked retry rose 3.1% against Phase 8 while moving cycles fell 1.1%. The preceding retry split by CPU. Repeat against the original
Phase 12 baseline with local siblings in WSL .NET 10 Release using
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 131072 Side`
and CPU 3. Reopen if both CPUs consistently show an increase without
validation. Compare stationary retries with moving steps and isolate
host callback cost before changing the admission checks.

### TRB-Benchmark-026 - Guided contact publication

**Resolved 2026-12-18.** The [Phase 10 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-10-timing)
against `e61ab2c9` showed 10.0% and 3.3% higher side-view A* frame times
on CPUs 2 and 3. With guides alone, medians fell from 5,149 / 5,203 to
4,772 / 5,115 ns for A* and from 5,194 / 5,164 to 4,921 / 5,108 ns for
Flow. Ranges overlapped. Arrival, cell and 0 B movement checks held.

Repeat the linked WSL .NET 10 Release comparison with local siblings.
Use `DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 65536 AStar FlowField`
and repeat on CPU 3. Alternate six pairs per CPU, warming 64 then timing
2,048 six-step legs per algorithm. Exclude acquisition. Reopen if both
CPUs reproduce a slowdown with guides alone. Separate the blocked step
from ordinary advancement before changing contact publication.

### TRB-Benchmark-023 - Spatial platform departure cost

**Resolved 2026-12-17.** Early [Phase 4 runs](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-4-verification)
against `1573432` took 2–10% longer to jump from a translating carrier
and return to the deck. The motor now reuses the transformed anchor and
skips contact refresh during detached drift. The final comparison restored
33 missing steps per cycle at 0 B, with departure medians within 0.7% of
baseline and continuous riding 2.6–3.1% faster. Repeat the linked workload
if the transfer path changes. Reopen if a slowdown repeats on both CPUs
and measure attached and airborne steps separately.

### TRB-Benchmark-022 - Spatial tap timing

**Resolved 2026-12-17.** The [Phase 3 comparison](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-3-verification)
against `35deb45` showed a 5.53% tap slowdown on CPU 3 and a 0.26% gain
on CPU 2. Running taps alone for four times as many frames gave +0.50%
and −1.38% on CPUs 2 and 3. Paired median changes were −0.89% and −0.63%.
The 17/16 peak and 0 B held. No consistent cost emerged.

To repeat, time one spatial motor from simulation through late simulation
in a .NET 10 Release driver on WSL with local sources. Use 32 Hz, gravity 8,
base and extra height 1, one press every 64 frames and a flat floor at zero.
Accept all travel down to the floor. Warm up for 64 cycles, then run
`DOTNET_TieredCompilation=0 taskset -c 2 dotnet Probe.dll 8192 tap`
and repeat on CPU 3. Alternate revision order for 12 pairs per CPU.
Reopen if taps alone slow on both CPUs across repeated runs. Separate
airborne and grounded frames before changing the motor.

### TRB-Benchmark-017 - Settings-only Jump cost

**Resolved 2026-12-17.** Matching the jump arc and separating airborne
steps from idle showed no repeatable ownership penalty. Reusing accepted
vertical speed without vertical carry saved about 3–4% per motor in the
64-actor runs with a single batch timer. Single-actor timing was mixed.
All runs stayed at 0 B after warmup.
Reopen if the [matched comparison](done/benchmark-signal-evidence.md#trb-benchmark-017---settings-only-jump-cost)
shows a settings-specific slowdown on both CPUs.

### TRB-Benchmark-020 - Profile the two forward scans in cold Flow

**Resolved 2026-12-17.** Deriving the native forward edge from the reverse
direction cut median cold integration time by **19% on a corridor** and
**22% on a filtered map**. Allocations and budget charges held steady.
Reopen if the [paired workloads](done/benchmark-signal-evidence.md#trb-benchmark-020---profile-the-two-forward-scans-in-cold-flow)
regress or a profile shows that merging connections and seams dominates
a representative map.

### TRB-Benchmark-019 - Cold Flow preflight rejects the evaluated edge count

**Resolved 2026-12-17.** The preflight missed the forward traversal scan
added for medium-aware Flow. Counting both scans restored all four cold
benchmarks without changing search or budgets. Reopen if a corridor misses
the [expected counts](done/benchmark-signal-evidence.md#trb-benchmark-019---cold-flow-preflight-rejects-the-evaluated-edge-count)
or stops before timing.

### TRB-Benchmark-015 - Separate guided ladder acquisition and action allocations

**Resolved 2026-12-17.** Reusing query state cut the guided climb pair
from **12,160 B to 4,048 B**. Both requests own independent guides. Holding,
moving and completing the action allocated 0 B. Reopen if the two-point guide
exceeds 2 KiB per acquisition, action steps allocate or lane reuse disturbs
a live guide. [Stage breakdown and controls](done/benchmark-signal-evidence.md#trb-benchmark-015---separate-guided-ladder-acquisition-and-action-allocations).

### TRB-Benchmark-016 - Isolate allocation on planar cell crossings

**Resolved 2026-12-17 in coordinated sources.** SwiftCollections reuses
inactive pool storage. Emptying a cell now allocates **0 B** after warmup,
down from **32 B per crossing** in top-down and side-view flight and swimming.
Shared cells stayed at 0 B. Reopen if returns allocate at stable depth or
occupancy tickets or notifications change.
[Measurements and regression checks](done/benchmark-signal-evidence.md#trb-benchmark-016---isolate-allocation-on-planar-cell-crossings).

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

### TRB-Benchmark-014 - Side-view Slide repeats support work on a walkable miss

**Resolved 2026-12-17 in coordinated sources.** Gravitas ranks walkable
and steep hits together. Steep and empty probes each use half the previous
work. Median complete steep frames fell from 165 to 95 µs for one rider and
2.50 to 1.32 ms for 16 riders, at 0 B after warmup. Reopen if Slide repeats
discovery or geometry, hides a walkable floor or publishes an incomplete hit.
[Workloads, controls and regression checks](done/benchmark-signal-evidence.md#trb-benchmark-014---side-view-slide-repeats-support-work-on-a-walkable-miss).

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
