# Deterministic Path Simplification and Corridor Optimization

**Ready for S1.** Record the starting commit and sibling revisions.
Use the [top-down dodge comparison](done/benchmark-signal-evidence.md#trb-benchmark-048---reuse-top-down-clearance-work-across-a-dodge)
when measuring the cost of following a changed route.

A* found a way around a wall. How much work should it spend trying to
walk straight through it? Use what the search already learned to build
a guide that agents can follow cheaply and safely. Judge success from
the order through arrival, including the cost of getting back on course.

## Why revisit the algorithm?

The [current builder](../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.Finalization.cs)
tries the farthest eligible path node first, then backs up one node per
miss. After a successful shortcut it starts again from the new anchor.

- In [TRB-Benchmark-054](done/benchmark-signal-evidence.md#trb-benchmark-054---measure-unsuccessful-a-simplification-rays),
  100 wall detours spent 32 million covered-address credits. Of 7,455
  attempts, 7,355 were blocked and 100 exhausted that budget. Every
  guide kept its raw path. Reusing map lookups cut mapping cycles by
  14%, but the last guide was still ready on frame 3,773. Disabling
  simplification brought that down to 3,458.
- On an open 64-cell route, one ray reduced 127 points to two and
  allocation from 8,080 to 1,080 B. Keep that opportunity.
- [The gatepost regression](done/issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
  shows how a valid long leg can become hard to follow after a dodge.
  Measure accepted movement even when every guide looks correct.

Keep #054 closed. This plan owns how a new guide is built.
[Guide retention and route recovery](2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md)
owns the decision to leave, rejoin or repair a guide in use.

## What can change?

Treat the current algorithm as a control. Replace it outright if a
simpler or more capable approach wins. S3–S5 are competing experiments.
They need not become successive layers in the shipped implementation.
Try new algorithms and combinations when they make a testable prediction.
Record what each saves, what it adds and what would disqualify it.
Run the open route, wall and displaced walker after each experiment.
Compare guide quality and complete trips before expanding a prototype.

- **Internal optimization.** Match guide points, status, dependencies,
  counters, readiness and replay against the starting build.
- **Algorithm change.** Identify intended differences in points, work
  accounting, invalidation and readiness before adoption. Charge the
  bounded work actually required, including candidate selection and
  fallback. Review observable changes and measured tradeoffs with the
  user. Require identical replay for identical inputs on the new contract.

Both approaches must preserve exact endpoint and medium, selected actions
in order, body clearance and traversal permissions. Apply the
[existing cost rule](../../src/Trailblazer/Pathing/Search/NavigationSearchFinalizationRules.cs)
to each replacement. A shorter line through expensive terrain can cost
more than the original leg. Keep authoritative search costs distinct
from the cost of following the emitted guide.

## S1 — Establish the baseline

1. Reproduce the [cold wall episode](../benchmarking.md#navigator-acquisition-and-recovery-episodes)
   with `recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100`.
   In matched runs vary only `MaxSimplificationRays` through 0, 1, 4, 8,
   16, 64 and 1,024. Keep the covered-address limit, FIFO settings,
   failure guard and frame cap fixed. Include the open route and a
   [blocked far candidate with a clear nearer one](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSurfaceAStarTests.cs).
2. Trace each attempted source and endpoint. Separate geometric blocks,
   failed chain or cost checks, exhausted budgets and accepted shortcuts.
   Count repeated encounters with a proven obstruction and cases where
   no unique obstruction can be identified. Distinguish charged addresses
   from emitted intervals. Use disposable probes outside timed runs.
3. Pair acquisition with the [64-walker gate](done/2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay).
   Record first, median and last readiness, first committed movement and
   arrival. Count holds, retries, rejections, failed orders and agents
   still waiting at the cap. Keep the cold acquisition and full trip
   results separate.

**Decision.** Establish the best result available through today's budgets.
Use it alongside the raw and current high-budget controls in later phases.

## S2 — Inspect the corridor A* already provides

Follow the selected edges through [reconstruction](../../src/Trailblazer/Pathing/Search/AStar/NavigationSurfaceAStarWork.cs),
[portal crossings](../../src/Trailblazer/Pathing/Graph/Surface/NavigationSurfaceEdgeRouteWork.cs)
and immutable publication. [#055](done/benchmark-signal-evidence.md#trb-benchmark-055---isolate-and-reduce-selected-edge-replay-costs)
recovers a native portal from the selected pair of cells without storing
extra geometry per search node. Inspect the span before both direct and
resumable replay compact coincident anchors. A single point cannot describe
the usable width of a doorway. Identify which ordered cells, costs and
clearance evidence survive publication.

Mark mandatory stops at actions and boundaries where a continuous leg
cannot be proved. Compare consuming crossing evidence during reconstruction
with retaining bounded scratch for a later pass. Measure bytes per query,
concurrent capacity and replay cost. Sketch a hand-worked narrow doorway
and a route with two equal-cost corners before choosing a representation.

## S3 — Spend rays where they can help

Compare the current order with checking the destination once, then
prioritizing bends, portal changes and endpoints of straight runs. Try
exponentially increasing the distance skipped after misses, then refining
promising spans within budget. Include a useful shortcut between bends.

Visibility can fail, succeed and fail again along one route. A failed test
cannot justify discarding an entire interval by binary search. Distinguish
a candidate omitted by a bounded policy from one proved unreachable.
Specify deterministic ties, progress after rejection, and what happens
when the last allowed test fails. Compare rays saved against useful
shortcuts lost, guide size, travel cost and arrival.

## S4 — Prove when one obstruction rules out several candidates

Start with a flat rectangular surface and one fixed source. Can a known
impassable region prove that several candidate segments must cross it?
Try a conservative range of blocked directions **and distances**. A
candidate in front of the wall or through a gap must remain eligible.

Test tangency, one fixed-point increment of clearance, different radii,
overlapping floors, seams and a grid replacement. A failed cost check,
budget stop or generic blocked status supplies no geometric proof.
Scope evidence to its source, body, policy, medium and valid snapshot.
Track dependencies for the decision and fall back to ordinary validation
when uncertain. Keep the proof only if it beats S3 after construction,
invalidation and storage costs.

## S5 — Build a guide from the corridor

Try pulling a taut path through the ordered portal openings using a
funnel algorithm. Compare with directly emitting validated straight runs
and the strongest earlier candidate. Also test whether reconstruction
can avoid writing points that simplification immediately discards. For
example, maintain the range of headings that can still pass through
every opening since the last anchor. When the range closes, test a turn
at the limiting opening. Count any replay needed to recover the raw
route if the turn fails or the scheduler yields.

Start on a flat surface. Derive
body-safe openings from GridForge geometry and verify the swept body
through turns. Define stable handling of collinear edges, pinched portals,
repeated points, reversed travel and overflow using FixedMathSharp.

Test weighted areas, one-way edges, steps, slopes, mixed grids, rectangular
and both hex orientations. Split at mandatory witnesses and transitions.
Prove the resulting addresses, costs and dependencies before publication.
Where the corridor cannot establish a safe leg, keep the validated raw
section within the remaining budget or return the appropriate failure.
Never publish a partially proved shortcut. Compare against independent
small-map examples and measure worst-case work on long zigzags.

**Decision.** Select the simplest approach that wins across representative
trips. A smaller budget, a new algorithm or retaining the existing builder
are all valid outcomes. Remove losing prototypes and superseded paths.

## S6 — Integrate the winner and check dimensional parity

- Start with spatial A* through public queries and guide leases. Keep
  [shared ray callers](../site/guides/PathGuides.md#internal-direct-path-simplification)
  working independently. Spatial Flow selects exits from a field. Verify
  its sampling and rejoin behavior separately.
- Review [top-down routes](../site/guides/Pathing.md#retained-top-down-guides)
  and [side-view stages](../site/guides/Pathing.md#immediate-side-view-guides)
  for both algorithms. Compare top-down lookahead with spatial shortcuts.
  Preserve addressed centers, circle sweeps, capsule support, ordered lift,
  crossing and descent, and native Gas and Liquid checks. Share policy
  where contracts match. Document deliberate differences.
- Keep zero rays meaningful. Prefer the existing [work budget](../site/guides/Pathing.md#work-budget).
  Add a host choice only if measured use cases need one. Check defaults,
  validation, cache keys, compatible followers, query records and restore.
- Bound scans, scratch and atomic work. Preserve [scheduler fairness](../site/guides/Pathing.md#spreading-acquisition-across-fixed-frames),
  cancellation, capacity and independent cursors. Test exact and one-below
  limits, yielding mid-build, changing a blocker or policy before publication,
  stale results, reset and disposal. Invalidate every decision that depends
  on changed evidence, including rejections that affected route selection.

## S7 — Verify the whole trip and hand off

Repeat S1 against the starting build and the best simpler control.
Run Immediate and Scheduled, cold and warm, one actor, the gate crowd
and the 100-agent wall. Scale to 500 and 1,000 actors with shared and
distinct requests where capacity permits. Report admission limits and
queue delays separately from work per guide. Include a narrow
opening, an open lane, an unreachable target and a physical deflection.
Compare standalone guidance with Navigator, including the Gravitas barrier
where physical resolution matters. Check accepted poses, action order,
recovery and terminal outcomes. Never count a stopped actor as arrived.

Use balanced launches and report dispersion, frame p95/p99 and worst
frames, CPU per trip, guide points, distance, turns, setup and warm
allocations, workspace and retained bytes. Explain conflicting results.
Require a demonstrable benefit on the target workload without hiding
costs in movement, memory or rare frames. Resolve regressions or obtain
explicit acceptance before keeping them.

Run the [repository gates](../../AGENTS.md#testing-workflow) and compare
fixed-input replay on Windows and Linux in Release and ReleaseLean.
Get independent review of the first shared change and the complete diff.
Update guides, XML and [migration notes](../MIGRATION.md) for changed
contracts, including whether hosts must rebuild or restart saved replays.
Record decisions and rejected alternatives here, reconcile the trackers
and give route recovery the winning guide behavior and trip baselines.
