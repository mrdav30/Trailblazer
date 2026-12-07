# Benchmark Signal Hardening Backlog

Track measured performance, allocation, scaling, and benchmark reliability
outside active feature plans. Use the [benchmarking guide](../benchmarking.md)
for current workloads and the [issue tracker](issue-tracker.md) for confirmed
correctness defects.

## Intake rules

- Assign the next unused ID, `TRB-Benchmark-012`. Check Git history and keep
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

### TRB-Benchmark-010 - Query concurrency sets the up-front cost of a navigation context

**High priority.** At `ac2564bc9b2c`, default context attachment
allocates 81,019,896 B before registering a map or actor. A single query slot
allocates 26,643,840 B and cuts the two-world retained footprint from 155.29
to 51.58 MiB. Reproduce by warming one lifecycle, then measuring current-thread
bytes around a fresh `TrailblazerWorldContext.Attach` in Release and
ReleaseLean. Next, compare attachment, first acquisition, and overlapping
requests at one, two, four, and eight slots.
[Workload and next checks](benchmark-signal-evidence.md#trb-benchmark-010---query-concurrency-sets-the-up-front-cost-of-a-navigation-context)

### TRB-Benchmark-011 - Two-worker contention fixtures stop before publication

**Medium priority. Confirmed 2026-12-06.** On Windows, .NET 10.0.11,
Release with published dependencies, the A* fixture with two workers rejects
publication readiness in setup. The Flow `SameKey:2` fixture reports that
worker 0 did not finish on the first call after setup. Both failures reproduce
on committed Trailblazer `e76d047` and the loop-audit candidate. The affected
runs yield no timing data. Capture the per-worker request stage, status and
remaining budgets after each phase before changing the contention protocol.
[Reproduction and controls](done/unconditional-loop-audit.md#existing-contention-fixture-failures)

### TRB-Benchmark-008 - Movement-group updates allocate membership records

**Medium priority.** In the Release/net10.0 local-stack
`group-capture 5` and `8` controls, grouped frames allocate 5,600 B at 100
controllers and 28,000 B at 500. Ungrouped controls allocate zero.
`MovementGroupCoordinatorState.UpdateMembership` constructs a membership
record on every update, even if unchanged. Test updating the existing record
and preserve owner identity, freshness, removal, and planar isolation.
[Workload and next checks](benchmark-signal-evidence.md#trb-benchmark-008---movement-group-updates-allocate-membership-records)

### TRB-Benchmark-007 - Heightmap fallback allocation depends on executed codegen

**Medium priority.** In one of three Release/net10.0 frozen
`heightmap-capture` processes, Missing64 allocated an additional 48 B per
fallback at 500 controllers. The separate controlled `TrySampleGround` loop
reproduced 4,800,000 B over 100,000 misses three times. The preferred hit
allocated zero. Compare concrete dictionary-entry enumeration and verify sample
order, values, warm allocations, and containing frames under ordinary tiering.
[Workload and next checks](benchmark-signal-evidence.md#trb-benchmark-007---heightmap-fallback-allocation-depends-on-executed-codegen)

### TRB-Benchmark-009 - Large sparse movement groups warrant scan attribution

**Low priority, exploratory.** The Release/net10.0
`group-capture` 5/6/7/8 comparison kept exact replay over 2,688 frames.
At 500 controllers, the large sparse row improved from 20.652 to 15.265 ms,
while the ungrouped control also moved and the candidate grew backing storage
by 75%. Attribute existing sparse slot scanning with ungrouped, ordinary and
churn controls if a representative workload meets the documented reopening
criteria. The dense adoption remains closed.
[Workload and next checks](benchmark-signal-evidence.md#trb-benchmark-009---large-sparse-movement-groups-warrant-scan-attribution)

## Resolved Signals

<a id="closed-signals"></a>

### TRB-Benchmark-005 - Guided frames spend most time in long blocked segment tracing

Closed by maintainer decision. Flow/500 reached a 4.39 ms median and 5.01 ms P95. The original 2 ms navigation allowance remains unmet. Reopen on a representative budget miss or a matched regression.
[Measurements and verification](benchmark-signal-evidence.md#trb-benchmark-005---guided-frames-spend-most-time-in-long-blocked-segment-tracing)

### TRB-Benchmark-004 - Tiny cold Flow protocol has an iteration-position excursion

Corrected the measurement protocol after isolating the second-iteration excursion without changing runtime code. Repeat the matched ordered protocol if the excursion returns.
[Measurements and verification](benchmark-signal-evidence.md#trb-benchmark-004---tiny-cold-flow-protocol-has-an-iteration-position-excursion)

### TRB-Benchmark-003 - Remaining traversal cost needs focused isolation

Reduced measured traversal work and withdrew prefix skipping. Retained semantic, allocation and cold/warm acquisition checks. Revisit for a matched workload with evidence of remaining traversal cost.
[Measurements and verification](benchmark-signal-evidence.md#trb-benchmark-003---remaining-traversal-cost-needs-focused-isolation)

### TRB-Benchmark-002 - Avoidable controller allocations and A* epoch reads

Removed per-resolution occupancy allocation and avoided unnecessary A* epoch reads. Verified matched acquisition, controller allocation, and topology controls.
[Measurements and verification](benchmark-signal-evidence.md#trb-benchmark-002---avoidable-controller-allocations-and-a-epoch-reads)

### TRB-Benchmark-001 - Guide acquisition exceeds the provisional navigation allowance

Reduced acquisition cost and implemented deterministic fixed-frame scheduling. All 81 scheduled operations met the selected observed P99 allowance. Synchronous cold work still exceeded one frame, and conservative FIFO latency remains material.
[Measurements and verification](benchmark-signal-evidence.md#trb-benchmark-001---guide-acquisition-exceeds-the-provisional-navigation-allowance)
