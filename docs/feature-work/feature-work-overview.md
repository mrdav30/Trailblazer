# Feature Work Overview

## Purpose

This document is a living overview of Trailblazer feature work. It tracks the
active scope, recently completed work, and deferred or evidence-gated plans. It
is a curated view rather than a backlog of every possible feature.

## Coordination Trackers

Keep these trackers empty when possible, and promote broad work into dated plans
instead of burying it in notes.

1. [`Benchmark Signal Hardening Backlog`](benchmark-signal-hardening-backlog.md)
   - Measured allocation or runtime-cost signals must be reproduced, resolved,
     or closed with a documented accepted outcome and retained limitations.
2. [`Issue Tracker`](issue-tracker.md)
   - Pre-existing bugs, correctness risks, documentation defects, and issues
     outside the current feature should be triaged and verified independently.
     Regressions introduced by a feature branch belong in that feature's active
     plan, including their fixes and verification; they are not deferred here.

## Active Coordination

[C6](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#c6--verify-the-payoff-and-hand-off-to-r6)
found that a thousand walkers can share one build and still queue for
individual endpoint checks. Measure startup with
[#066's Flow storage reuse](benchmark-signal-hardening-backlog.md#trb-benchmark-066---moving-flow-field-sort-arrays)
in place.

1. [Deterministic Multi-Origin Guide Acquisition](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md)
   — Long queues deliver guides during discovery. Spatial Flow can reuse
   each origin’s admission and continue one search across publications.
   [M5F](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#m5f--continue-top-down-and-side-view-flow)
   continues planar Flow across starts with independent routes. [M5G](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#m5g--give-every-waiting-navigator-a-fair-turn)
   gives both steering modules and Navigators fair turns before admission
   and keeps their tickets through temporary reader shortages.
   [M5H](2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#m5h--size-defaults-for-readers-and-reduce-sampling-storage)
   sizes default worlds and resolves [#067](benchmark-signal-hardening-backlog.md#trb-benchmark-067---spatial-flow-sampling-scratch).
   Address [#195](issue-tracker.md#trb-issue-195---a-full-direct-ray-workspace-can-strand-a-scheduled-walker)
   before verifying the integrated runtime and busy crowd frames in M6. Then resume R6.
2. [R6 — Repair after publication](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#r6--repair-a-popular-route-after-publication)
   — Use observed demand to compare repairing a popular route with the
   best verified shared rebuild on the new graph.
3. [Deterministic Formation Placement](2026-12-24-deterministic-formation-placement-plan.md)
   — Start with an arrival radius for rallies and a moving objective for
   pursuit. Evaluate optional distinct assignments for limited places,
   including how to report a full formation and reuse a released place.

### Other planned work

- [Top-Down Platforms](2026-12-20-top-down-platforms-plan.md)
  - Use the Phase 5B composition rules for host-supplied attachment, anchor travel and
    optional inherited rotation independently of steering.
- [Destination Probes Before Path Requests](2026-12-07-navigation-destination-probes-plan.md)
  - Use GridForge voxel lookup and Trailblazer placement checks to resolve a
    bounded destination vector before issuing a trek. Start with top-down
    placement and carry the contract to the spatial and side-view proof owners.

## Deferred / Evidence-Gated

**Registration-Aware Spatial Queries.** Use the
[G6 spatial and top-down crowds](done/2026-12-22-movement-groups-and-local-steering-plan.md#g6--verify-crowds-recovery-and-cost)
to evaluate [GF-Benchmark-018](https://github.com/mrdav30/GridForge/blob/develop/docs/feature-work/benchmark-signal-hardening-backlog.md#gf-benchmark-018--registration-aware-spatial-queries).
[TRB-Benchmark-044](benchmark-signal-hardening-backlog.md#trb-benchmark-044---isolate-ungrouped-spatial-avoidance)
attributed about 3% of the 64-actor ungrouped spatial frame to checking
registration tickets. GridForge could return the exact registration with
each hit. Navigator would still verify ownership and steering would still
select eligible neighbors. Adopt only if complete frames improve without
changing replay, stale-ticket rejection or warm allocations.

**Configurable character collision response.** Keep the [current default](../site/guides/Gravitas.md#collision-and-traversal-limits)
of stopping at a blocker and accepting explicitly requested travel along it.
Revisit when a host needs automatic wall sliding. Compare preserving
tangential motion with optional assistance tuned by impact angle and speed
retention. Let hosts choose independently for manual and guided movement.
Across top-down, side-view and spatial controllers, decide where Trailblazer
policy and adapter coordination meet Gravitas contact and friction handling.
Require deterministic, bounded collision checks for every redirected step.

The unmet **2 ms** Flow/500 navigation allowance is a deferred stretch target,
not an active optimization assignment. The accepted closeout preserves the
existing benchmark and its limits; reopen only with the evidence described in
the tracker. Acquisition/recovery latency and total-work tradeoffs remain
documented, not certified for every host or silently waived.

Engine-host visual playtesting remains deferred until engine-specific adapter
work. Individual performance changes remain evidence-gated: the archived
scheduling plan records remaining cold-readiness limits. The benchmark backlog
records the observed tradeoff between first committed movement and frame cost
during simultaneous guided starts.
[Scheduled crowd measurement](benchmark-signal-hardening-backlog.md#trb-benchmark-012---scheduled-crowd-bursts-need-first-motion-measurements).

## Recently Completed

- [Deterministic Guide Cache Lifecycle and Reuse](done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md)
  - Keep independent searches on a miss. Sharing identical map evidence
    saved 868,824 B of A* allocations on the 100-walker wall in C5.
    Disposing a guide now releases its link to the world in both algorithms.

- [Deterministic Path Simplification and Corridor Optimization](done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#s7--verify-the-whole-trip-and-hand-off)
  - Spatial A* can [shorten a detour around a wall](../site/guides/PathGuides.md#going-around-a-wall).
    On the 100-walker wall, guides fell from 439 to six points apiece.
    All 100 walkers arrived, with the last arrival 1,274 frames earlier.

- [Movement Groups and Local Steering Parity](done/2026-12-22-movement-groups-and-local-steering-plan.md)
  - Run [standalone steering](../site/guides/NavSteering.md#movement-groups)
    or [send a squad through a gate](../site/guides/Navigator.md#send-a-squad-through-a-gate).
    A formation preference can survive a save. Hosts still own collision
    resolution and any requirement for distinct destinations.

- [Configurable Trek Speeds](done/2026-12-22-configurable-trek-speeds-plan.md)
  - Give actors the same order and let each module resolve its pace.
    See [configuration examples](../site/guides/NavMotor.md#configure-move-speeds)
    and [upgrade steps](../MIGRATION.md#configure-move-speeds-as-a-set).

- [Controller Composition and Actor Identity Parity](done/2026-12-22-controller-composition-and-actor-identity-plan.md)
  - Direct hosts and Navigators follow the same short legs, turns and retries.
    Both reserve actor IDs in the world. See the [migration guide](../MIGRATION.md#unreleased)
    for phase names, displacement units and spatial neighbor discovery.

- [Deterministic Turning and Dimensional Parity](done/2026-12-19-deterministic-turning-and-dimensional-parity-plan.md)
  - Aim independently or combine steering, motor and turning on either
    Navigator. A blocked turn retries before its successor. The
    [final review](done/2026-12-19-deterministic-turning-and-dimensional-parity-plan.md#phase-8--verify-replay-cost-and-migration)
    covers replay, measured costs and migration.

- [Standalone NavSteering2D and Spatial Steering Parity](done/2026-12-20-standalone-navsteering2d-plan.md)
  - Standalone and installed sessions follow the same routes, protect accepted
    work during replacement and reacquire after restore. See the
    [64-actor restart comparison](done/2026-12-20-standalone-navsteering2d-plan.md#s3-restart-comparison).

- [Dimensional Locomotion Parity](done/2026-12-16-dimensional-locomotion-parity-plan.md)
  - Verified standalone motors, guided controllers and shared Gravitas frames.
    [Phase 14](done/2026-12-16-dimensional-locomotion-parity-plan.md#phase-14--verify-the-whole-journey)
    links the replay examples and timing comparisons.

- [Planar and Spatial Locomotion Parity](done/2026-12-07-planar-locomotion-profiles-plan.md)
  - Both planar modes support standalone motors, per-actor profiles and guided
    swimming and flight through authored transitions. Side-view also supports
    jump, fall, carrier departure, sliding, climbing and mantling.

- [Heightmap Grounding Alongside Mesh Physics](done/2026-12-07-heightmaps-and-mesh-physics-plan.md)
  - The adapter test suite demonstrates both grounding paths in one fixed
    frame and compares bilinear samples with a mesh built from the same heights.

- [End-to-End Navigation on Generated GridForge Volumes](done/2026-11-29-generated-grid-navigation-map-plan.md)
  - `Trailblazer.Tests` exercises host-authored Gas and Liquid maps across
    both automatic seams. A* and Flow reach the destination after sector reload.

- [SwiftCollections v9 Adoption Evaluation](done/swiftCollectionsV9AdoptionPlan.md)
  - Closed with retain decisions for heightmap scanning and movement-group
    SlotMap storage; TicketStore has no demonstrated issuer/consumer. The
    archived plan preserves the source audit, profiling, isolated dense pilot,
    focused verification and workload-specific reopening criteria.
  - No runtime adoption was retained. The full runtime-adoption matrix was not
    run. The [heightmap](benchmark-signal-hardening-backlog.md#trb-benchmark-007---heightmap-fallback-allocation-depends-on-executed-codegen)
    and [movement-group](benchmark-signal-hardening-backlog.md#trb-benchmark-008---movement-group-updates-allocate-membership-records)
    allocation fixes are documented separately.

- [Bounded Physics Queries — 2D And 3D](done/physicsQueryBudgetPlan.md)
  - All four phases are complete in the coordinated source stack. Native support
    and posture clearance use caller-owned work limits and fixed scratch in both
    dimensions. Adapters retain synchronous defaults, expose incomplete support,
    and support per-call bounded profile replacement with atomic publication.
  - Windows/Linux Release and ReleaseLean source suites retain exact core and
    adapter coverage, matched baseline allocations, and exact posture, crowd and
    native replay. The [closeout record](done/physicsQueryBudgetPlan.md#phase-3---bounded-posture-and-final-hardening)
    separates native query costs from navigation and complete-frame costs.

- [First-Class 2D Navigation](done/twoDimensionalNavigationPlan.md)
  - Native top-down and side-view A* and Flow reuse the shared graph, search,
    and acquisition queue. The 2D controller supports host-executed actions,
    atomic posture replacement, and deterministic restore.
  - The optional Gravitas adapter verifies real collision, support, posture,
    traversal and exact checkpoint replay in both modes. Phase 3 validates
    released GridForge 10.1.0 and Gravitas 2.0.1 in both package families.
    [Phase 3 closeout](done/twoDimensionalNavigationPlan.md#2026-11-14---released-package-verification-and-closeout)

- Shared Deterministic Simulation Timing (canonical plan in Chronicler:
  `docs/feature-work/done/deterministicSimulationTimingPlan.md`)
  - All seven phases are complete. Trailblazer and its Gravitas adapter use the
    shared long-frame/wide-time contract; `TRB-Issue-124`, the held-jump units
    defect `TRB-Issue-153`, and stale commit ordering `TRB-Issue-154` are resolved.
    The separate final-jump policy defect `TRB-Issue-155` is also resolved:
    new-jump admission no longer cancels the current held-input extension.
  - Cross-stack Windows/Linux Release/ReleaseLean suites pass, introduced timing
    code and downstream gates retain exact coverage, and all four API sites
    build cleanly. Independent review and isolated normal-package consumers
    pass with verified Standard/Lean dependencies and assembly provenance.
    The archived plan retains exact evidence and legacy Chronicler coverage
    gaps. Private fixture packages are not released-package proof; final
    versions, dependency floors and public release validation remain below.

- [Gravitas Kinematic Integration](done/gravitasIntegrationPlan.md)
  - All four phases are complete locally. The optional 3D adapter commits
    collision-accepted motion without a core-to-core dependency. Real-body
    stairs, ladders, portals/groups, airborne movement, wall/corner/slope
    controls, dynamic pushes, posture changes, platform replay, and
    restore/teardown are verified. The
    [joint movement record](done/gravitasIntegrationPlan.md#2026-09-20---joint-movement-hardening)
    retains the owning fixes and limits.
  - Standard/Lean packaging and evergreen integration/API documentation are in
    place. The behavioral tests serve as executable examples; the standalone
    sample and its runner were not retained after user review. Windows/Linux
    matrices retain exact 100% core/adapter coverage. Independent review and
    clean DocFX pass; historical private-consumer trace evidence remains recorded.
    [Phase 3 evidence](done/gravitasIntegrationPlan.md#2026-09-21---package-and-consumer-closeout)
    records isolated private-package provenance, not public release proof.
    Final dependency pins and released-chain verification remain in the
    coordinated release gates below. Native 2D integration stays in its own plan.

- [Guided-Frame Performance Campaign — TRB-Benchmark-005](benchmark-signal-hardening-backlog.md#trb-benchmark-005---guided-frames-spend-most-time-in-long-blocked-segment-tracing)
  - Closed on **2026-09-20 by explicit user acceptance** of a reasonable stopping
    point. The final paired Flow/500 comparison improves measured block cost by
    **7.28%**, reaching **4.39 ms median / 5.01 ms P95 / 5.53 ms maximum** for the
    complete headless navigation update of all 500 agents. Balanced LOS phases
    spread periodic checks; every agent still updates each 32 Hz simulation tick.
    These observations fit its **31.25 ms** tick budget on the tested host, not
    a whole-game or cross-platform guarantee.
  - The **2 ms navigation allowance is unmet and explicitly deferred**, not
    retroactively passed. It would require about **54%** more reduction from
    the final median. Earlier accepted geometry, mapping, native-edge reuse,
    LOS spreading, direct visibility and acquisition/recovery work remain intact.
    Withdrawn experiments are not counted as shipped savings.
  - The tracker and archived plans retain matched results, control exceptions,
    acquisition/recovery tradeoffs, allocation/replay proofs, exact coverage,
    independent reviews and source-stack provenance. Reopen for a representative
    target-hardware budget miss, a reproducible regression, or a concrete profiled
    opportunity with a justified benefit. Release verification remains separate.

- [Navigator Acquisition And Recovery](done/navigationRecoveryPlan.md)
  - Completed, user-reviewed and merged as `f5d53a5`. Opt-in Navigator ownership
    uses the existing bounded shared-work scheduler for acquisition and recovery.
    The archived plan retains lower peak-cost measurements alongside readiness
    latency, cumulative-work tradeoffs, correctness fixes and unresolved setup
    evidence. Its acceptance does not establish a universal timing guarantee.

- [Certified Navigator Direct-Visibility Rejection](done/navigationDirectVisibilityPlan.md)
  - GridForge exposes bounded completed-slab observation; Trailblazer certifies
    only a strict obstruction and otherwise continues the complete authority.
    Existing Navigator lifecycle, public request and generic ray contracts remain
    intact. Both cadence comparisons show substantial blocked-workload benefit.
    The plan records the two explicit target exceptions, exact local coverage,
    independent reviews and source-stack provenance. The user has reviewed and
    merged the work. The broader campaign is now closed as accepted above;
    its recorded exceptions and coordinated release gates remain unchanged.

- [Deterministic LOS Phase Spreading](done/navigationLineOfSightPhasePlan.md)
  - One opt-in host-assigned phase policy spreads A*/Flow periodic checks while
    preserving the default countdown and required admission/recovery boundaries.
    Both repeated relative performance gates pass, with about 81% lower Flow/500
    P95 and no observed balanced steady frame over 31.25 ms. Exact local coverage,
    serialization/replay, documentation/examples and independent reviews pass.
    The archived plan consolidates the measurements and remaining limits;
    those historical limits remain recorded under the accepted campaign closeout.

- [Shared Convex Containment Performance Slice](done/benchmark-signal-evidence.md#follow-up-ordinary-frame-control-and-shared-containment-work)
  - FixedMathSharp widens an already-world-space query point once instead of
    repeating its general transform for every polygon edge. Public behavior
    stays unchanged; unused internal offset/forwarding machinery is removed.
    Eight isolated benchmark cases improve by 26-37%; selected guided-block
    medians improve by about 10%. Executed-child archives and source-checksum
    audits strengthen the evidence; correlated frame variability and the
    still-unmet frame budgets remain explicit. FixedMathSharp, GridForge,
    Gravitas and Trailblazer pass the full local Release/ReleaseLean matrix
    with exact 100% line, branch and fully covered method coverage.

- [Cold-Request Protocol Isolation](benchmark-signal-hardening-backlog.md#trb-benchmark-004---tiny-cold-flow-protocol-has-an-iteration-position-excursion)
  - Retained and independently checked 312 warmup and 918 actual observations
    across five ordered captures. Excursions move into warmup, change in the
    tiering-disabled diagnostic, and return with the original configuration.
    Closed narrowly as measurement-protocol sensitivity, without a production
    patch, runtime-setting recommendation or exact JIT attribution.

- [First Guided-Frame Performance Slice](benchmark-signal-hardening-backlog.md#trb-benchmark-005---guided-frames-spend-most-time-in-long-blocked-segment-tracing)
  - Added a replay-checked headless guided-host benchmark and raw-frame analyzer.
    A small GridForge rejection removes expensive exact math for provably
    disjoint candidates, preserving contacts, budgets and failure order.
    Observed maxima fall from roughly 1.25 s / 1.22 s / 4.12 s to
    147 ms / 116 ms / 501 ms for A*/100, Flow/100 and Flow/500. The narrow
    optimization is verified; the broader campaign is now closed as accepted above.

- [Focused Traversal Performance Pass](benchmark-signal-hardening-backlog.md#trb-benchmark-003---remaining-traversal-cost-needs-focused-isolation)
  - Existing whole-body bounds reject disjoint prisms before exact sweep math;
    native evaluation reuses already-built prisms. Selected obstructed A* drops
    from 164.125 to 84.491 ms and warm Flow acquire/sample from 3.737 to 1.273 ms.
    Allocation, semantic/work and full-coverage gates remain intact. Prefix
    skipping is explicitly rejected because it would change observable budgets,
    dependencies and failure order. `TRB-Issue-118` records adjacent allocation-
    guard cleanup without claiming attribution of an intermittent allocation.

- [First Focused Performance Pass](benchmark-signal-hardening-backlog.md#trb-benchmark-002---avoidable-controller-allocations-and-a-epoch-reads)
  - Live grid geometry replaces repeated offline normalization; all 900 measured
    100-Navigator candidate frames allocate zero bytes versus 11,200 before.
    A* avoids locking the live-world epoch when no stamp or completed proof
    requires it. Cold A* median improvements are modest and recorded with the
    unchanged Flow control and measurement limits. Subsequent work and its
    accepted stopping point are recorded under `TRB-Benchmark-005`.

- [Navigation Hardening](done/navigationHardeningPlan.md)
  - Closed all three phases: headless vertical/airborne acceptance, safe runtime
    profile/collider replacement and cold acquisition measurement. The baseline
    measurement record is consolidated into the archived plan. Engine-host
    visual playtesting remains deferred to engine-specific adapter work.

- [Deterministic Guide Acquisition Scheduling](done/navigationSchedulingPlan.md)
  - Closed `TRB-Benchmark-001` with focused geometry/validation improvements,
    opt-in deterministic A*/Flow scheduling, bounded reused Flow cleanup and
    repeated containing-frame evidence. Warm and scheduled observed P99 fit the
    selected allowance; rare excursions and long cold FIFO latency remain
    documented limits, not a universal timing guarantee. Profiling and optimization
    evidence is consolidated into the archived plan.
- [`Grid Topology Navigation Map Refactor`](done/gridTopologyNavigationMapRefactorPlan.md)
  - Replaced the dense chart/partition lattice with immutable per-grid maps,
    deterministic overlays, and one topology-native navigation graph. The final
    hard cut removed the compatibility surface and archived the release evidence.
- [`Closest-transition lookup research`](done/closestTransitionLookupPlan.md)
  - Superseded by the unified map/graph transition query and cache model.
- [`Managed-transition lifecycle research`](done/managedTransitionLifecyclePlan.md)
  - Superseded by explicit transition definitions, rules, and overlay publication.
