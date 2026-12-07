# Benchmark Signal Hardening Backlog

Track measured performance, allocation, scaling, and benchmark reliability
outside active feature plans. Use the [benchmarking guide](../benchmarking.md)
for current workloads and the [issue tracker](issue-tracker.md) for confirmed
correctness defects.

## Intake rules

- Assign the next unused ID, `TRB-Benchmark-014`. Check Git history and keep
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

### TRB-Benchmark-013 - Recovery readiness smoke stops at the invalid-end check

**Low priority.** On Windows Release/net10.0 in normal package mode,
`recovery-readiness-smoke` exits nonzero both on clean `7de234eb22fe`
and with the crowd-capture changes. Build the benchmark project with
`-c Release -p:UseLocalLsfStack=false`, then pass `recovery-readiness-smoke`
to its DLL. The scenario submits (200,0,200) for the already-ready agent
and stops at “Regression must exercise the real invalid-path/arrival
callback after first readiness.” An instrumented baseline replay observed
`InvalidEnd`, `IsAtDestination == false` and `ShouldMove == false`.
Trace the terminal callbacks and decide which observable result should
verify that the original successful measurement stays latched.
[Smoke scenario](../../tests/Trailblazer.Benchmarks/Support/NavigationRecoveryScenario.cs).

## Resolved Signals

<a id="closed-signals"></a>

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
