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

Next, [prove formation assignment with public calls](2026-12-24-deterministic-formation-placement-plan.md#f2--prove-assignment-with-public-calls).
Choose places early and test switching from a shared approach near the goal.
Use [the updated planar search baseline](done/benchmark-signal-evidence.md#first-planar-searches)
to separate placement costs from route acquisition.

The [Gravitas Phase 15 integration replay](https://github.com/mrdav30/Gravitas/blob/develop/docs/feature-work/2026-12-19-dimensional-physics-parity-and-hardening-plan.md#phase-15)
remains on the [release path](../RELEASING.md#branch-validation-and-dependency-order).

## Deferred / Evidence-Gated

- [Experimental signals](benchmark-signal-hardening-backlog.md#experimental-signals)
  list the conditions for further scheduler, cache and recovery work.
- [Top-down platforms](2026-12-20-top-down-platforms-plan.md) and
  [destination probes](2026-12-07-navigation-destination-probes-plan.md)
  remain planned separately. A placement probe cannot promise a route.
- Keep [collision response](../site/guides/Gravitas.md#collision-and-traversal-limits)
  under host control. Revisit optional wall sliding when a host needs it,
  with separate choices for manual and guided movement.
- Leave visual playtesting to the engine adapters.
