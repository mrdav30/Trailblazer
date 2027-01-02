# Issue Tracker

Track confirmed defects and investigations in Trailblazer and its adapters.
Use the [benchmark backlog](benchmark-signal-hardening-backlog.md) for measured
performance signals and the [feature overview](feature-work-overview.md) for
design work.

## Intake rules

- Assign the next unused ID, `TRB-Issue-204`. Check Git history before advancing
  the counter and keep retired IDs reserved.
- Record priority, status, affected revision and profile, expected and actual
  behavior, impact, reproduction, and next action. Label unconfirmed reports.
- Keep exact inputs and results in tracked files. Link the existing regression,
  plan, or evidence record. Handle regressions introduced by active feature work
  in the owning plan.
- Close with the date, outcome, and verification or reopening criteria. Keep
  the same ID if a confirmed reproduction returns.

## Active Issues

Order entries by priority, with simulation behavior
and host contracts ahead of local tooling for ties.

### TRB-Issue-203 - A restored top-down walker backs up on a straight leg

**P2, confirmed 2027-01-01.** On `6f514c57` and F4 (Windows x64,
Release, .NET 10), save one [aisle worker](../../tests/Trailblazer.Tests/Navigation/MovementGroups/StationAisle.cs)
walking from X = 5 to 12 with quarter-unit steps. Use no formation or
group. After accepting X = 6.25, populate a matching shell in a fresh
published world. The uninterrupted next step reaches 6.5. Immediate
returns to 6 then 6.25. Scheduled waits at 6.25 then makes the same
reversal. A* and Flow matched with JSON and MemoryPack.

Check [restored intent](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Session.cs)
against [#198](#trb-issue-198---planar-reversal-after-a-live-edit). Prove
the fresh first leg before skipping a source. Compare side-view and
spatial, bends, actions and displaced starts. Preserve each lease's
own progress. A wait to reacquire at an exact center is expected.

## Resolved Issues

### TRB-Issue-202 - Baseline search replay exited before timing completed

**Closed as unreproduced 2027-01-01 (P1).** One Release baseline
process on `01f50a9b` exited with an access violation after the first
Flow result. All [53 full replays](done/issue-evidence.md#trb-issue-202---baseline-search-replay)
passed. Only uncached A* simplification reached the reported math
helper in the instrumented replay. No faulty result or lease leak
surfaced. The cause remains unknown. Reopen on one recurrence or a
cost, ratio or lease mismatch.

### TRB-Issue-201 - Scheduled replacement keeps the old reader

**Fixed 2027-01-01 (P2).** On `1f545aff` (Release, .NET 10), have a
[`NavSteering` subclass](../../tests/Trailblazer.Tests/Navigation/Steering/AStarReturnTests.cs)
set `_shouldRequestPathThisFrame` a quarter cell into a guided bend.
Scheduled A* kept cancelling the new validation turn and was still
waiting 64 frames later. Scheduled Flow arrived but left one reader
after `StopMove()`. Both Immediate controls released their readers.

[Steering](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Validation.cs)
now retires the previous lease before replacement admission. Reopen
if a refresh cannot take its turn, owns two readers or leaves one
after stopping.

### TRB-Issue-200 - Spatial A* reversal after a live edit

**Fixed 2027-01-01 (P2).** On `1f545aff` (Release, .NET 10), raise the
cost beyond the [blind corner](../../tests/Trailblazer.Tests/Navigation/Steering/AStarReturnTests.cs)
after ¼, ½ or ¾ cell of travel. Test Immediate and Scheduled with exact
and radius-one goals at default and zero waypoint tolerance. At ¼ and ½,
A* steered back to X = 2 before applying tolerance, reversing in 16 of
24 trips. Spatial Flow sampled the new field without reversing.

[Steering](../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Validation.cs)
now shares [#198's first-leg check](../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayload.cs)
on a fresh lease at the same elevation. All 48 trips finished without
reversing. Holding every graph snapshot for one frame at X = 2.25 now
delays movement, then the walker reaches 2.5 instead of 2. Reopen if a
second edit loses stationary progress or a closed corridor or moved
origin bypasses a necessary return.

### TRB-Issue-198 - Planar reversal after a live edit

**Fixed 2027-01-01 (P2).** On `5184875d`, `614fe355` and `894216bb`
(Release, .NET 10), schedule regional Flow on [the D5 line](done/2026-12-31-deterministic-goal-region-acquisition-and-reuse-plan.md#planar-trips-and-live-edits)
at 16 Hz. Start at X = 0, target 18 with radius three and accept ½ unit
per frame. Suppress cell 18 before frame three. Both planar modes walked
from ½ back to zero to accept the new guide's first anchor. Editing one
frame later at X = 1 avoided the reversal.

[Steering](../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Guidance.cs)
can now resume inside a fresh same-map Solid segment. The [lease](../../src/Trailblazer/Pathing/Search/AStar/NavigationAStarGuideLease.cs)
checks the first leg and advances only its own source cursor. Reopen if
[accepted progress](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.AcceptedMotion.cs)
reverses on that segment, or a [moved rider or bend](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Joins.cs)
skips the checked return.

Replayed 64 walkers cycling X = 0…7, with no local forces. Run Scheduled
A* and Flow in both modes through standalone steering and Navigator.
Suppress X = 18 on each frame 3…16 in separate runs, plus an unedited
control. Backward steps fell from 1,730 to zero over 120 trips. All
7,680 walkers arrived at X = 15. Last arrival improved by up to three
frames in 58 trips and tied in 62.

### TRB-Issue-199 - A default map loses untouched cells after an overlay

**Fixed 2027-01-01 (P1).** On `5184875d` and `72dd87b2` (Release,
.NET 10), publish (0,0,0)…(4,1,0) with `SetDefaultCell(Open)`,
top-down layer 1 at Y = ½. After six frames suppress only (0,1,0).
Immediate Flow from X = 2 to 4 with body radius ¼ and arrival radius
one returned `InvalidStart` for 100 frames. Scheduled requests failed
too. The map remained materialized with one slot instead of five.

[Publication](../../src/Trailblazer/Pathing/Graph/NavigationWorldGraph.StructuralPreparationWork.cs)
had compared the graph's discovery generation (1) with the overlay's
counter (0). Same-bake edits now keep the published slots and physical
pages. [Replacements](../../src/Trailblazer/Pathing/Graph/Cells/NavigationMapInstance.ComposeWork.cs)
follow the bake that began the reservation history. Reopen if an edit
loses unrelated cells, a replacement imports unreserved discoveries,
or a reverted reservation changes identity under preservation.

Verified [scheduled top-down starts](../../tests/Trailblazer.Tests/Pathing/Search/TopDown/NavigationTopDownTests.RegionalFlow.cs),
[side-view supports](../../tests/Trailblazer.Tests/Pathing/Search/SideView/NavigationSideViewTests.Guides.cs)
and [sparse spatial closure and restoration](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationSparseVolumeCoverageTests.cs).
[Replacement controls](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationMapStateOwnershipTests.cs)
cover folded edits and one-credit resumption.

### TRB-Issue-197 - Spatial slope predicates disagree at the Move limit

**Fixed 2026-12-30 (P2).** On `61d35bef` and `b478c974`, a Solid walker
on `new Vector3d(1, 1, 0).Normalized` reported both `IsOnSlope` and
`IsTooSteep` at the default 45° limit. `IsGrounded` was correctly false.
`IsOnSlope` used limit plus epsilon. Both checks now use the live
[Move cutoff](../site/guides/NavMotor.md#check-a-spatial-slope), one
epsilon below the limit at 45°.

[Regression tests](../../tests/Trailblazer.Tests/Navigation/Motor/Core/NavMotorSlopeLimit.Tests.cs)
cover both signs, the exclusive 1° floor, adjacent raw units, extreme
limits and profile replacement. At a walkable 45°, the default curve
turns a 0.25 unit/s target into 0.20 uphill and 0.30 downhill before
friction and acceleration.
Reopen if the predicates overlap or a cutoff change alters signed speed
on a walkable ramp.

### TRB-Issue-196 - Publication between side-view supports

**Fixed 2026-12-30 (P1).** On `48e7fe91` a grounded walker moving from
X = 0 to 1 stopped at ¼ after a rebake. A* and Flow returned `Stale`
then `InvalidStart` in both acquisition modes. Releasing the route lost
the evidence that the same order had made an accepted partial step.

Steering now checks the committed contact and proves a return to a
fresh anchor. See [R6](done/2026-12-25-deterministic-guide-retention-and-route-recovery-plan.md#recover-from-accepted-support).
The [standalone regressions](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Admission.cs)
also interrupt the first commit and a return already in progress. The
[Navigator replay](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DSupportTests.Joins.cs)
covers both directions at a grounded valley bend. Reopen if a supported
walker loses the order again or an unsupported or deflected walker
inherits permission to return.

### TRB-Issue-195 - A full direct ray workspace can strand a Scheduled walker

**Fixed 2026-12-30 (P1).** When the direct trace exceeds its buffer,
steering can request A* or Flow, including from a moved foot. A
direct-only order stops with `CapacityExceeded` in either mode.
A busy snapshot remains retryable.
The [regression tests](../../tests/Trailblazer.Tests/Navigation/Steering/ScheduledSteeringAdmissionTests.cs)
also check that a failed shortcut preserves a usable guide.

On `b5ed8c37` (Windows x64 Release, .NET 10) a single
spatial Navigator with pathfinding enabled stayed still for 1,200 frames.
It alternated `Pending` and `CapacityExceeded` 600 times without starting
Flow. The exact Immediate Flow order succeeded (9,895 expansions, 232,278
edge checks). Even priming that field did not unblock the direct check.

Use the [100 × 100 wall](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#m1-measurements)
with unit Solid cells at (x + 1, 1, z + 1) in a grid starting at (−1, −1, −1).
For x and z from 0 through 99 omit x = 50 below z = 95. Walk from (2, 2)
to (98, 50) in XZ, radius ¼, height 1, no transitions or tolls. Use one
query slot, 10,000 nodes, 4,096 ray addresses and intervals, 64 tickets
and readers, 32 candidates, 4 MiB active and
`NavigationWorkBudget(10240000, 16, 10000, 320000, 0, 0, 0, 0, 160000, 320000, 64)`.
GridForge exhausted even 10,000 candidate addresses. At 20,000 it used
10,098 candidates and 290 intervals.

For a shorter regression, use a 22 × 12 floor with wall X = 10 open
only at Z = 5. Travel from (1, 2) to (16, 5) in XZ with the
[gate profile](done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#what-changed-after-the-first-start),
4,096 nodes and 128 ray addresses and intervals. The trace needs 216
candidates and 44 intervals. At 128 a warm Flow walker still alternated
for all 24 frames. At 256 it moved on frame 3.

Reproduced on `35b877c9`. After the fix, at 32 Hz, 96 operations and
256 edge steps per frame, the 4,096-address wall walker first moved /
arrived on 1,082 / 2,761 for cold Flow, 3 / 1,682 for primed Flow and
121 / 1,797 for cold A*. All 45 Scheduled graph-enabled replays matched
Immediate committed XZ movement hashes at identical limits, including
215 vs 216 candidate addresses and 43 vs 44 intervals at the gate.
Reopen if fixed storage alone strands a viable graph order, or releasing
a snapshot no longer lets a waiting direct order resume.

### TRB-Issue-194 - Extra start evidence blocked Flow promotion

**Fixed 2026-12-30 (P1).** On `9bc2d3cd`, project the near start past
a touching map, then publish a wider field from an exact start.
Both worked alone. Together, prefix validation threw because only
the near start read the touching map. Validate shared rows and retain
independent evidence where needed. The five
[publication cases](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationEndpointResolutionTests.cs)
in `FlowPublication_OnlyTheNearestStartDependsOnTheTouchingMap` failed
before the fix. Reopen if Immediate, Scheduled or batch publication
throws or removing that map also invalidates the exact reader.

### TRB-Issue-193 - Unit hex portals confine walkers to one axis

**Fixed 2026-12-29 (P1).** GridForge now resolves a body crossing
on both sides of a sloping face. Trailblazer charges and follows both
anchors. All [96 neighboring requests](done/issue-evidence.md#trb-issue-193---unit-hex-portals-confine-walkers-to-one-axis)
succeeded, preserving all 64 previous costs. Reopen if a legal profile
cannot cross, clips a wall or stalls between the anchors.

### TRB-Issue-192 - Spatial avoidance repeatedly turns away and snaps back

**Fixed 2026-12-29.** [Spatial and top-down guided dodges](done/issue-evidence.md#trb-issue-192---spatial-avoidance-repeatedly-turns-away-and-snaps-back)
use the route heading and cap the effect of overlap. Spatial walkers
also check the turn back toward a direct goal near departure. Reopen
if the same neighbor repeatedly causes hard alternating turns on an
open leg or the 90-walker wall requires a late search at the post.

### TRB-Issue-191 - A third Gas cell makes a static A* guide stale

**Fixed 2026-12-28.** [Spatial A* and Flow](done/issue-evidence.md#trb-issue-191---a-third-gas-cell-makes-a-static-a-guide-stale)
reject the obstructed diagonal and keep searching. Reopen if a current
map gap causes repeated `Stale` results or filling the gap leaves the
old detour valid.

### TRB-Issue-190 - Flow publication between integration costs

**Fixed 2026-12-28.** [Spatial Flow coverage](done/issue-evidence.md#trb-issue-190---flow-publication-between-integration-costs)
now extends up to the first excluded cost. Reopen if a valid margin
between costs returns `Stale`, leaves a ticket pending after publication
or lets a follower reuse a field missing a required cost group.

### TRB-Issue-189 - Spatial turns trigger stuck recovery during progress

**Fixed 2026-12-28.** [Automatic stuck detection](done/issue-evidence.md#trb-issue-189---spatial-turns-trigger-stuck-recovery-during-progress)
credits consecutive accepted steps toward their sampled targets, including
the step that would trigger a retry. Reopen if a progressing walker loses
guidance to a turn, a reversal escapes recovery or a host minimum is ignored.

### TRB-Issue-187 - Rounding rejects an aligned authored entry

**Fixed 2026-12-27.** [Spatial rays](done/issue-evidence.md#trb-issue-187---rounding-rejects-an-aligned-authored-entry)
check anchors on the original segment and order consecutive connections
on all three axes. Reopen if a rounded contact rejects an aligned entry,
or if a backward, off-line or clipped leg passes.

### TRB-Issue-188 - Distinct crossings can lose the interval between faces

**Fixed 2026-12-27.** [Spatial rays](done/issue-evidence.md#trb-issue-188---distinct-crossings-can-lose-the-interval-between-faces)
keep the intermediate cell when two directed crossings round to the
same time. Reopen if reversal changes the side charged, an open
diagonal stalls or an overlapping shoulder passes a blocked cell.

### TRB-Issue-186 - An open ray past a rectangular vertex still fails

**Fixed 2026-12-27.** [Two adjacent faces](done/issue-evidence.md#trb-issue-186---an-open-ray-past-a-rectangular-vertex-still-fails)
can share clearance while retaining both directed crossings. The 45 by
44 span now clears both ways and one-ray A* reduces 179 points to two
at cost 89. Reopen if a positive-length intermediate leg loses a charge,
admits a blocked shoulder or rejects a clear crossing. Track intervals
lost to rounding separately in [#188](#trb-issue-188---distinct-crossings-can-lose-the-interval-between-faces).

### TRB-Issue-185 - Spatial movement rejects an open four-cell corner

**Fixed 2026-12-27.** [Motion, direct guidance and A*](done/issue-evidence.md#trb-issue-185---spatial-movement-rejects-an-open-four-cell-corner)
can cross an open vertex on a level rectangular floor. One ray reduces
the 45-corner route from 181 points to two at cost 90. Reopen if an
exact crossing stalls, cuts through a closed neighbor or bypasses a
directed charge.

### TRB-Issue-184 - Spatial neighbor scan interrupted a recovery capture

**Closed as unreproduced 2026-12-26 (P2).** Three [same-binary replays](done/issue-evidence.md#trb-issue-184---spatial-neighbor-scan-interrupted-a-recovery-capture)
matched all 60 records, including one launch under a debugger. The original
exception remains unexplained. Reopen on the next matching scan failure
and capture the first-chance fault before changing code.

### TRB-Issue-183 - A walker keeps aiming through a gatepost after A* simplification

**Fixed 2026-12-26.** After a blocked straight step, a displaced walker
can [return to the current A* segment](done/issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
on the same lease. All 64 walkers arrived in both acquisition modes.
Reopen if a legal return stalls, a step clips a post or a physical veto
alone redirects a walker.

### TRB-Issue-182 - Large squared spacing limits can hide a dispersed group

**Fixed 2026-12-25.** Top-down and spatial groups compare
[spacing and goal limits](done/issue-evidence.md#trb-issue-182---exact-formation-spacing)
without rounding or saturating either square. A dispersed group keeps
the shared goal. Reopen if preview and admission disagree, an exact
boundary fails or a member beyond either limit gets a formation target.

### TRB-Issue-177 - Formation centers saturate far from the origin

**Fixed 2026-12-25.** [Translated groups](done/issue-evidence.md#trb-issue-177---formation-centers-far-from-the-origin)
now keep the same slots in top-down and spatial travel. Preview and
admission average the complete totals before rounding. A slot beyond
the coordinate range falls back to the shared goal, including on restore.
Reopen if translating a compact group changes its targets, or a frozen
offset or restored target clips at either coordinate limit.

### TRB-Issue-181 - An unused second map can stall a short spatial step

**Fixed 2026-12-25.** The [second grid](done/issue-evidence.md#trb-issue-181---a-second-grid-at-the-gate)
extended back over the gate. Its registration alone forced expensive
body traces. Spatial steps now check the visible floor and shoulders
locally when possible. All 32 stalled A* and Flow runs reached the
goal with the default budget. Disjoint maps also keep the short check
when the start map is named.

Reopen if a [visible gate](../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
stalls again or a [masked shoulder](../../tests/Trailblazer.Tests/Pathing/Graph/NavigationInteriorMotionTests.cs)
is accepted.

### TRB-Issue-180 - A spatial dodge can wait a full visibility interval

**Fixed 2026-12-25.** [The parked pair and crowd replay](done/issue-evidence.md#trb-issue-180---spatial-gatepost-recovery)
showed two causes. A blocked straight step now retires the direct leg
after one refusal. A Solid A* dodge also checks up to one body diameter
toward its waypoint. Across four 64-walker runs with default forces,
recovery holds fell from 230 to 48 actor-frames and budget holds rose
from 43 to 63. Every actor arrived.

Reopen if the [gatepost cases](../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
again wait for visibility or strand a guided walker. Track the remaining
detours and acquisition costs in [TRB-Benchmark-050](benchmark-signal-hardening-backlog.md#trb-benchmark-050---spatial-crowd-reacquisition).

### TRB-Issue-179 - A spatial direct leg can change after saving across a cell face

**Fixed 2026-12-25.** [The checkpoint replay](done/issue-evidence.md#trb-issue-179---spatial-direct-starts-across-open-faces)
now reaches the same formation offset at X 12.5625 on frame 18 with or
without a reload. Spatial direct rays can begin across an open cell face
after checking the complete body. All 312 standalone and Navigator runs
arrived, including Scheduled orders and every-frame rechecks.

Reopen if the [restored walker](../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
again loses a clear leg solely because its starting footprint spans cells.
[TRB-Benchmark-049](benchmark-signal-hardening-backlog.md#trb-benchmark-049---repeated-spatial-direct-checks)
tracks the cost of longer direct routes.

### TRB-Issue-178 - A top-down dodge strands the actor beside a gatepost

**Resolved 2026-12-24.** Reproduction on `5db552a6`, Windows x64 Release. On the
[gate floor](done/2026-12-22-movement-groups-and-local-steering-plan.md#gate-replay),
use two ungrouped top-down Navigators with steering and motor, radius ⅜,
speed 4 and 32 Hz. Park one at (11.375, 5.75). Send the other from
(11, 5) to (11, 4) with only `Avoidance = 1`. Prepare both before committing
every proposal unchanged. Neither body touches the other.

On frame 4 the mover reaches (10.84309, 4.68115), rounded. The step clears
the post at (10.5, 4.5), but the next straight step clips it. Frames 5–40
hold at `NoPath` with the guide still active. Zero weights reach the goal
on frame 9. Both A* and Flow reproduce in Immediate and Scheduled modes.

The [top-down check](../../src/Trailblazer/Pathing/Search/Planar/NavigationPlanarWork.Controller.cs)
now proves the continuation before committing to a bend. Both sweeps and
the straight retry share the order budget. [Standalone and integrated actors](../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Gate.cs)
match through arrival. Reopen if an accepted dodge again strands a cart.
[TRB-Issue-180](#trb-issue-180---a-spatial-dodge-can-wait-a-full-visibility-interval)
covers the same corner for spatial walkers.

### TRB-Issue-176 - Exercise composite traversal declarations

**Resolved 2026-12-24.** At `67ad3667`, the enum had no composite aliases.
The [single-bit guard](../../src/Trailblazer/Pathing/Traversal/TraversalCapabilityMask.cs)
therefore covered only three of four branches in both profiles. The builder
now accepts the declarations as input. Runtime still builds the same mask
once. The [regression](../../tests/Trailblazer.Tests/Pathing/Query/NavigationProfileContracts.Tests.cs)
includes a composite with an otherwise unnamed bit. All four branches ran.
Reopen if a composite grants an undeclared ability or a new individual bit
is rejected.

### Closed Investigations

| Issue | Outcome and reopening evidence |
| --- | --- |
| <a id="trb-issue-119---guided-a-setup-reported-an-exception-in-wide-geometry"></a> [TRB-Issue-119 — Guided A\* setup reported an exception in wide geometry](done/issue-evidence.md#trb-issue-119---guided-a-setup-reported-an-exception-in-wide-geometry) | Closed as unreproduced on 2026-09-24 after bounded replays. Reopen if guided A* setup fails again. Capture the executed child and the exact failing simplification inputs. |
| <a id="trb-issue-114---intermittent-allocation-signal-in-the-covered-warm-flow-attach-guard"></a> [TRB-Issue-114 — Intermittent allocation signal in the covered warm Flow attach guard](done/issue-evidence.md#trb-issue-114---intermittent-allocation-signal-in-the-covered-warm-flow-attach-guard) | Closed as inconclusive on 2026-09-10. The covered warm guard once observed 616 bytes, then passed unchanged. Reopen on an attributable recurrence under the original warmed lifecycle. |

### Verified Changes

Follow each issue link for its tests and any limits on the verification. The [historical suite results](done/issue-evidence.md#verification-record)
cover the 2026-09-01 coverage-hardening pass.

| Issue and evidence | Recorded outcome |
| --- | --- |
| <a id="trb-issue-175"></a> [TRB-Issue-175 — Spatial formation offsets](done/issue-evidence.md#trb-issue-175---spatial-steering-aims-at-an-unverified-formation-offset) | Fixed 2026-12-24. Reopen if either host follows an unverified offset, reuses stale evidence, clips a post or stalls in the zero-weight pair replay. |
| <a id="trb-issue-174"></a> [TRB-Issue-174 — Spatial avoidance ties](done/issue-evidence.md#trb-issue-174---equal-distance-neighbors-can-reverse-a-spatial-dodge) | Fixed 2026-12-23. The lowest actor ID wins an equal-distance tie inside avoidance range. Reopen if scan order changes the dodge or the accepted replay for identical inputs. |
| <a id="trb-issue-173---spatial-acceleration-can-lose-its-bound-at-extreme-magnitudes"></a> [TRB-Issue-173 — Spatial acceleration](done/issue-evidence.md#trb-issue-173---spatial-acceleration-can-lose-its-bound-at-extreme-magnitudes) | Fixed 2026-12-23. Reopen if a spatial steering change or horizontal flight target exceeds its budget after rounding, or a clipped climb grants extra speed on the next step. |
| <a id="trb-issue-172---zero-sideways-speed-leaves-a-spatial-traversal-open"></a> [TRB-Issue-172 — Zero sideways speed](done/issue-evidence.md#trb-issue-172---zero-sideways-speed-leaves-a-spatial-traversal-open) | Fixed 2026-12-23. Disabling strafe preserves forward, reverse and swim depth control. Reopen if the query or motor throws, tiny lateral limits erase forward input, or a waypoint adds or cancels lateral motion. |
| <a id="trb-issue-168--local-zip-creation-depends-on-the-checkout-name"></a> [TRB-Issue-168 — Local core ZIPs in renamed checkouts](done/issue-evidence.md#trb-issue-168---local-core-zips-in-renamed-checkouts) | Fixed 2026-12-22. The helper stages four package-mode ZIPs. Reopen if a renamed checkout skips a target, includes source-mode dependencies or overwrites development outputs. |
| <a id="trb-issue-171--align-posture-requests-from-physical-exit-callbacks"></a> [TRB-Issue-171 — Posture requests during physical exit callbacks](done/issue-evidence.md#trb-issue-171---posture-requests-during-physical-exit-callbacks) | Fixed 2026-12-22. Both controllers return `UnsafeLifecycle` for nested replacements. Reopen if a listener can replace the same actor's posture or the guard survives a callback failure. |
| <a id="trb-issue-170--compare-blocked-direct-only-spatial-steering-across-acquisition-modes"></a> [TRB-Issue-170 — Blocked direct-only spatial steering](done/issue-evidence.md#trb-issue-170---blocked-direct-only-spatial-steering) | Fixed 2026-12-22. Both policies count usable samples toward stuck recovery. Reopen if queued frames consume retries or a periodic slot delays a required retry. |
| <a id="trb-issue-169--flow-transition-race-can-miss-the-final-stale-check"></a> [TRB-Issue-169 — Flow transition race can miss the final stale check](done/issue-evidence.md#trb-issue-169---flow-transition-race-can-miss-the-final-stale-check) | Fixed 2026-12-22. The test waits for the blocked transition ray and verifies that it ran. Reopen if an earlier stale return can pass or the final branch loses coverage. |
| <a id="trb-issue-167--spatial-handler-can-remove-jump-during-traversal"></a> [TRB-Issue-167 — Spatial handler can remove Jump during traversal](done/issue-evidence.md#trb-issue-167---spatial-handler-can-remove-jump-during-traversal) | Fixed 2026-12-17. Spatial modules stay installed until finalization or abort. Reopen if a callback can replace a live module or a closed frame still blocks edits. |
| <a id="trb-issue-166--spatial-slide-reverses-under-braking-and-survives-support-loss"></a> [TRB-Issue-166 — Spatial Slide reverses under braking and survives support loss](done/issue-evidence.md#trb-issue-166---spatial-slide-reverses-under-braking-and-survives-support-loss) | Fixed 2026-12-16. Both motors share downhill speed, braking and friction. Spatial Slide and Fall follow accepted support. Reopen on uphill braking, stale airborne steering or a delayed landing. |
| <a id="trb-issue-165--flow-cannot-sample-a-volume-anchor-with-a-foot-outside-its-prism"></a> [TRB-Issue-165 — Flow cannot sample a volume anchor with a foot outside its prism](done/issue-evidence.md#trb-issue-165---flow-cannot-sample-a-volume-anchor-with-a-foot-outside-its-prism) | Fixed 2026-12-07. Exact-address volume rays locate logical cells on the body centerline and prove clearance with the original feet. Standing Flow samples, arrives, and reacquires across the generated seams. |
| <a id="trb-issue-164---gravitasnavigator3d-exposes-inactive-heightmap-settings"></a> [TRB-Issue-164 — GravitasNavigator3D exposes inactive heightmap settings](done/issue-evidence.md#trb-issue-164---gravitasnavigator3d-exposes-inactive-heightmap-settings) | Closed 2026-12-07 with API and guide clarification. A conflicting registered heightmap left the adapter's accepted pose and collider support identical in disabled and configured modes in both profiles. |
| <a id="trb-issue-163---five-coordinate-limit-tests-require-grids-that-current-gridforge-rejects"></a> [TRB-Issue-163 — Five coordinate-limit tests require grids that current GridForge rejects](done/issue-evidence.md#trb-issue-163---five-coordinate-limit-tests-require-grids-that-current-gridforge-rejects) | The side-view fixtures now admit a unit singleton at `Z = int.MaxValue` with sufficient semantic clearance. A larger capsule exercises the checked normal offset and half-axis addition independently. |
| <a id="trb-issue-162---an-absent-sparse-coverage-cell-makes-volume-search-report-stale"></a> [TRB-Issue-162 — An absent sparse coverage cell makes volume search report Stale](done/issue-evidence.md#trb-issue-162---an-absent-sparse-coverage-cell-makes-volume-search-report-stale) | Fixed 2026-12-06. A* and Flow find the open Gas and Liquid routes and still return `NoPath` across a disconnected layer. Filling a sparse corner invalidates held detours and permits the diagonal. |
| <a id="trb-issue-161---native-2d-kinematic-yaw-drifts-at-rest"></a> [TRB-Issue-161 — Native 2D kinematic yaw drifts at rest](done/issue-evidence.md#trb-issue-161---native-2d-kinematic-yaw-drifts-at-rest) | Fixed in coordinated Gravitas source as GRV-Issue-157. |
| <a id="trb-issue-160---arrival-radius-belongs-to-the-request"></a> [TRB-Issue-160 — Arrival radius belongs to the request](done/issue-evidence.md#trb-issue-160---arrival-radius-belongs-to-the-request) | The 2D and 3D profiles contain agent configuration. `PathQuery` and the planar requests take an optional arrival radius. |
| <a id="trb-issue-159---stale-guide-retry-test-races-the-initial-direct-ray"></a> [TRB-Issue-159 — Stale-guide retry test races the initial direct ray](done/issue-evidence.md#trb-issue-159---stale-guide-retry-test-races-the-initial-direct-ray) | Observe the lease count while holding the immediate-ray monitor, whose scope includes releasing the ray lease. |
| <a id="trb-issue-158---transient-sync-fails-on-inherited-private-setters"></a> [TRB-Issue-158 — Transient sync fails on inherited private setters](done/issue-evidence.md#trb-issue-158---transient-sync-fails-on-inherited-private-setters) | The shared transient-property discovery resolves an unwritable reflection view to the same property by metadata token on its declaring type. |
| <a id="trb-issue-157---stationary-rotated-platform-produces-residual-carry"></a> [TRB-Issue-157 — Stationary rotated platform produces residual carry](done/issue-evidence.md#trb-issue-157---stationary-rotated-platform-produces-residual-carry) | Retain the exact height-adjusted accepted foot point while the attachment uses the current carrier pose. A changed carrier or an explicitly replaced local point invalidates it. |
| <a id="trb-issue-156---moving-platform-replay-diverges-on-the-first-restored-frame"></a> [TRB-Issue-156 — Moving-platform replay diverges on the first restored frame](done/issue-evidence.md#trb-issue-156---moving-platform-replay-diverges-on-the-first-restored-frame) | Apply the saved platform pose before the ninth world-only step, so partition preparation commits the saved geometry before actor population and the next platform command. |
| <a id="trb-issue-155---the-final-allowed-jump-cancels-its-held-input-extension"></a> [TRB-Issue-155 — The final allowed jump cancels its held-input extension](done/issue-evidence.md#trb-issue-155---the-final-allowed-jump-cancels-its-held-input-extension) | Only released input clears the hold in `ResolveTraversalForces`. |
| <a id="trb-issue-154---stale-controller-commits-could-mutate-motion-before-rejecting"></a> [TRB-Issue-154 — Stale controller commits could mutate motion before rejecting](done/issue-evidence.md#trb-issue-154---stale-controller-commits-could-mutate-motion-before-rejecting) | Pending motor transactions retain the context's process-local clock identity. |
| <a id="trb-issue-153---held-jump-duration-mixed-absolute-time-with-height"></a> [TRB-Issue-153 — Held-jump duration mixed absolute time with height](done/issue-evidence.md#trb-issue-153---held-jump-duration-mixed-absolute-time-with-height) | Compare the wide elapsed duration since jump start with `ExtraJumpHeight / jumpSpeed`. |
| <a id="trb-issue-152---legacy-hex-inverse-disagrees-with-the-quantized-forward-lattice"></a> [TRB-Issue-152 — Legacy hex inverse disagrees with the quantized forward lattice](done/issue-evidence.md#trb-issue-152---legacy-hex-inverse-disagrees-with-the-quantized-forward-lattice) | Invert the actual quantized width and row step. |
| <a id="trb-issue-151---generalized-capsule-contact-classification-loses-exact-corner-touch"></a> [TRB-Issue-151 — Generalized capsule contact classification loses exact corner touch](done/issue-evidence.md#trb-issue-151---generalized-capsule-contact-classification-loses-exact-corner-touch) | Retain exact unnormalized axes and radial extents through contact classification and minimum-depth ordering; round the selected output only afterward. |
| <a id="trb-issue-150---gravitas2d-exact-touch-circle-sweeps-return-the-probe-center-as-the-surface-point"></a> [TRB-Issue-150 — Gravitas2D exact-touch circle sweeps return the probe center as the surface point](done/issue-evidence.md#trb-issue-150---gravitas2d-exact-touch-circle-sweeps-return-the-probe-center-as-the-surface-point) | Carry the overlap's actual rigid-frame target anchor into the sweep result, retaining zero travel and honest point representability. |
| <a id="trb-issue-149---slope-direction-is-reversed-and-projected-velocity-is-flipped"></a> [TRB-Issue-149 — Slope direction is reversed and projected velocity is flipped](done/issue-evidence.md#trb-issue-149---slope-direction-is-reversed-and-projected-velocity-is-flipped) | Classify horizontal travel from its exact normal projection and retain the surface-projected velocity without a second sign rewrite. |
| <a id="trb-issue-148---adapter-population-leaves-a-discarded-prepared-frame-live"></a> [TRB-Issue-148 — Adapter population leaves a discarded prepared frame live](done/issue-evidence.md#trb-issue-148---adapter-population-leaves-a-discarded-prepared-frame-live) | Successful population clears adapter-local contact and preparation state after base validation/commit. |
| <a id="trb-issue-147---navigator-restore-discards-pending-and-active-turning"></a> [TRB-Issue-147 — Navigator restore discards pending and active turning](done/issue-evidence.md#trb-issue-147---navigator-restore-discards-pending-and-active-turning) | Navigator schema 8 records queued/active targets, interpolation, and the collision latch. |
| <a id="trb-issue-146---guided-action-approaches-can-oscillate-across-exact-entry"></a> [TRB-Issue-146 — Guided action approaches can oscillate across exact entry](done/issue-evidence.md#trb-issue-146---guided-action-approaches-can-oscillate-across-exact-entry) | Explicit action-approach metadata reaches the motor, which bounds only controlled displacement at a crossing. |
| <a id="trb-issue-144---identical-ordinary-a-cache-hits-dropped-newly-admitted-endpoint-dependencies"></a> [TRB-Issue-144 — Identical ordinary A\* cache hits dropped newly admitted endpoint dependencies](done/issue-evidence.md#trb-issue-144---identical-ordinary-a-cache-hits-dropped-newly-admitted-endpoint-dependencies) | Ordinary A\* hits use the existing counted endpoint certificate comparison and, only when needed, reserved lease-local proof capture. |
| <a id="trb-issue-138---motion-commit-refreshed-occupancy-before-host-contact-correction"></a> [TRB-Issue-138 — Motion commit refreshed occupancy before host contact correction](done/issue-evidence.md#trb-issue-138---motion-commit-refreshed-occupancy-before-host-contact-correction) | `CommitFrameMotion` refreshes occupancy after `CheckTrekCondition`, matching the final position used for velocity and committed-cell resolution. |
| <a id="trb-issue-136---ordinary-flow-cache-hits-discard-follower-endpoint-proof"></a> [TRB-Issue-136 — Ordinary Flow cache hits discard follower endpoint proof](done/issue-evidence.md#trb-issue-136---ordinary-flow-cache-hits-discard-follower-endpoint-proof) | Ordinary Flow hits and shared followers use one metered, version-aware endpoint-subset certificate. |
| <a id="trb-issue-135---local-stack-test-hosts-execute-the-released-math-dependency"></a> [TRB-Issue-135 — Local-stack test hosts execute the released math dependency](done/issue-evidence.md#trb-issue-135---local-stack-test-hosts-execute-the-released-math-dependency) | Exclude competing math compile/runtime package assets only in local host builds, with explicit sibling project references where missing. |
| <a id="trb-issue-134---phased-replay-proof-omits-construction-order-and-restored-sequences"></a> [TRB-Issue-134 — Phased replay proof omits construction-order and restored sequences](done/issue-evidence.md#trb-issue-134---phased-replay-proof-omits-construction-order-and-restored-sequences) | Extend the shared real-movement fixture with actual reversed construction and stable explicit logical IDs, phase assignments and simulation order. |
| <a id="trb-issue-133---candidate-los-evidence-loses-per-agent-check-identity"></a> [TRB-Issue-133 — Candidate LOS evidence loses per-agent check identity](done/issue-evidence.md#trb-issue-133---candidate-los-evidence-loses-per-agent-check-identity) | Preallocated observations retain each agent's actual check. |
| <a id="trb-issue-132---candidate-benchmark-requires-an-ignored-local-baseline"></a> [TRB-Issue-132 — Candidate benchmark requires an ignored local baseline](done/issue-evidence.md#trb-issue-132---candidate-benchmark-requires-an-ignored-local-baseline) | Remove the capture-specific reader and ancestor probing. |
| <a id="trb-issue-131---candidate-analyzer-can-accept-an-unfinished-case-or-extra-launch"></a> [TRB-Issue-131 — Candidate analyzer can accept an unfinished case or extra launch](done/issue-evidence.md#trb-issue-131---candidate-analyzer-can-accept-an-unfinished-case-or-extra-launch) | Register every declared case, reject repeated/unfinished headers, and require a unique exact `1..n` launch sequence with successful child exits. |
| <a id="trb-issue-130---candidate-guided-frame-analyzer-pools-unscaled-ticks"></a> [TRB-Issue-130 — Candidate guided-frame analyzer pools unscaled ticks](done/issue-evidence.md#trb-issue-130---candidate-guided-frame-analyzer-pools-unscaled-ticks) | Convert each sample with its own frequency before pooling. |
| <a id="trb-issue-129---runtime-steering-ranges-bypass-restored-value-validation"></a> [TRB-Issue-129 — Runtime steering ranges bypass restored-value validation](done/issue-evidence.md#trb-issue-129---runtime-steering-ranges-bypass-restored-value-validation) | Same-named non-negative properties reject before mutation through `SwiftThrowHelper`. |
| <a id="trb-issue-128---new-request-initialization-changes-the-legacy-stale-ray-cadence"></a> [TRB-Issue-128 — New-request initialization changes the legacy stale-ray cadence](done/issue-evidence.md#trb-issue-128---new-request-initialization-changes-the-legacy-stale-ray-cadence) | Only enabled new sessions clear timing debt. |
| <a id="trb-issue-127---phasing-prevents-initial-direct-only-travel"></a> [TRB-Issue-127 — Phasing prevents initial direct-only travel](done/issue-evidence.md#trb-issue-127---phasing-prevents-initial-direct-only-travel) | Trust-loss boundaries establish the existing due-now marker before configuration can arm a future slot. |
| <a id="trb-issue-126---reconfiguration-can-discard-reset-identity-before-invalidating-direct-travel"></a> [TRB-Issue-126 — Reconfiguration can discard reset identity before invalidating direct travel](done/issue-evidence.md#trb-issue-126---reconfiguration-can-discard-reset-identity-before-invalidating-direct-travel) | Invalidate direct travel and prepare admission when the lifetime change is detected, before replacing configuration or clearing its identity. |
| <a id="trb-issue-125---local-steering-divides-by-zero-for-an-admitted-zero-radius-body"></a> [TRB-Issue-125 — Local steering divides by zero for an admitted zero-radius body](done/issue-evidence.md#trb-issue-125---local-steering-divides-by-zero-for-an-admitted-zero-radius-body) | A computed zero group radius uses a zero reciprocal. |
| <a id="trb-issue-124---world-publication-cannot-advance-across-signed-frame-count-wrap"></a> [TRB-Issue-124 — World publication cannot advance across signed frame-count wrap](done/issue-evidence.md#trb-issue-124---world-publication-cannot-advance-across-signed-frame-count-wrap) | One ChronicleClock supplies long frames and wide elapsed time. |
| <a id="trb-issue-123---navigator-migration-and-restore-guidance-disagree-with-current-records"></a> [TRB-Issue-123 — Navigator migration and restore guidance disagree with current records](done/issue-evidence.md#trb-issue-123---navigator-migration-and-restore-guidance-disagree-with-current-records) | Document implemented outer schema 6 and nested schema 1, persisted configuration versus non-persisted runtime schedule, enabled fresh admission versus preserved unphased behavior, and the corrected evergreen link. |
| <a id="trb-issue-122---component-dependency-byte-accounting-omits-the-medium-slot"></a> [TRB-Issue-122 — Component dependency byte accounting omits the medium slot](done/issue-evidence.md#trb-issue-122---component-dependency-byte-accounting-omits-the-medium-slot) | Charge 40 bytes per component in the shared retained-byte formula, which feeds A* and Flow payload accounting. |
| <a id="trb-issue-121---dependency-workspace-merges-components-from-different-media"></a> [TRB-Issue-121 — Dependency workspace merges components from different media](done/issue-evidence.md#trb-issue-121---dependency-workspace-merges-components-from-different-media) | A fixed-capacity generation-stamped set now uses the complete `NavigationSurfaceComponentKey` in recording, full-capacity duplicate checks and dependency-union preflight. |
| <a id="trb-issue-120---benchmark-launcher-discards-failure-status"></a> [TRB-Issue-120 — Benchmark launcher discards failure status](done/issue-evidence.md#trb-issue-120---benchmark-launcher-discards-failure-status) | All routes return `1` for critical validation errors, failed reports/builds, missing executables and nonzero/unknown returned child exits. |
| <a id="trb-issue-118---rebaserejoin-allocation-guards-use-different-warmup-and-measurement-bodies"></a> [TRB-Issue-118 — Rebase/rejoin allocation guards use different warmup and measurement bodies](done/issue-evidence.md#trb-issue-118---rebaserejoin-allocation-guards-use-different-warmup-and-measurement-bodies) | Resolved locally on 2026-09-10 for harness consistency only. |
| <a id="trb-issue-117---saturated-native-center-spacing-can-admit-a-crossing-without-a-portal"></a> [TRB-Issue-117 — Saturated native center spacing can admit a crossing without a portal](done/issue-evidence.md#trb-issue-117---saturated-native-center-spacing-can-admit-a-crossing-without-a-portal) | Reuse rectangular native templates only for matching actual displacement. |
| <a id="trb-issue-116---profiling-provenance-inferred-dependency-origins-from-one-runtime-fingerprint"></a> [TRB-Issue-116 — Profiling provenance inferred dependency origins from one runtime fingerprint](done/issue-evidence.md#trb-issue-116---profiling-provenance-inferred-dependency-origins-from-one-runtime-fingerprint) | Corrected the investigation record, recorded separate parent/child fingerprints, and qualified the historical baseline's missing complete binary manifest. |
| <a id="trb-issue-115---release-executes-assertion-only-surface-geometry-calculations"></a> [TRB-Issue-115 — Release executes assertion-only surface geometry calculations](done/issue-evidence.md#trb-issue-115---release-executes-assertion-only-surface-geometry-calculations) | Guarded the complete diagnostic calculations with `DEBUG`, preserving Debug's original assertion order. |
| <a id="trb-issue-113---benchmark-backlog-documented-a-nonexistent-physics-workload"></a> [TRB-Issue-113 — Benchmark backlog documented a nonexistent physics workload](done/issue-evidence.md#trb-issue-113---benchmark-backlog-documented-a-nonexistent-physics-workload) | Replaced the stale commands with the actual benchmark catalog and public guide-service smoke selection, identified the unreleased local-stack build requirement, and removed the unrelated physics recommendation. |
| <a id="trb-issue-112---parallel-local-stack-solution-builds-could-race-identical-project-outputs"></a> [TRB-Issue-112 — Parallel local-stack solution builds could race identical project outputs](done/issue-evidence.md#trb-issue-112---parallel-local-stack-solution-builds-could-race-identical-project-outputs) | `Trailblazer.csproj` now owns the intended 2.0.0 local-stack version defaults when GitVersion or explicit version inputs are absent. |
| <a id="trb-issue-111---same-lease-flow-rejoin-allocation-gate-did-not-establish-its-measured-capacity-state"></a> [TRB-Issue-111 — Same-lease Flow rejoin allocation gate did not establish its measured capacity state](done/issue-evidence.md#trb-issue-111---same-lease-flow-rejoin-allocation-gate-did-not-establish-its-measured-capacity-state) | The test now uses one named 256-iteration count for both setup and measurement, matching the adjacent exact-node rebase allocation gate. |
| <a id="trb-issue-110---physical-notification-failure-could-split-an-accepted-adapter-replacement-across-libraries"></a> [TRB-Issue-110 — Physical notification failure could split an accepted adapter replacement across libraries](done/issue-evidence.md#trb-issue-110---physical-notification-failure-could-split-an-accepted-adapter-replacement-across-libraries) | Gravitas now invokes an optional synchronized-state publisher after physical publication but before separation callbacks, retaining `Applied` as the transaction result. |
| <a id="trb-issue-109---profile-replacement-callback-failure-could-skip-a-required-capability-loss-notification"></a> [TRB-Issue-109 — Profile replacement callback failure could skip a required capability-loss notification](done/issue-evidence.md#trb-issue-109---profile-replacement-callback-failure-could-skip-a-required-capability-loss-notification) | Capability-loss notification now runs from a `finally` around committed-cell publication. |
| <a id="trb-issue-108---gravitas-profile-replacement-did-not-reject-a-scaled-physical-owner-before-mutation"></a> [TRB-Issue-108 — Gravitas profile replacement did not reject a scaled physical owner before mutation](done/issue-evidence.md#trb-issue-108---gravitas-profile-replacement-did-not-reject-a-scaled-physical-owner-before-mutation) | The adapter now preflights lossy world scale and rejects anything other than exact `Vector3d.One`. A regression verifies a scaled body preserves its original profile and physical state. |
| <a id="trb-issue-107---group-steering-can-erase-a-valid-path-heading-indefinitely"></a> [TRB-Issue-107 — Group steering can erase a valid path heading indefinitely](done/issue-evidence.md#trb-issue-107---group-steering-can-erase-a-valid-path-heading-indefinitely) | Treat group and avoidance output as directional shaping. |
| <a id="trb-issue-106---surface-guidance-pitches-the-default-facing-direction-vertically"></a> [TRB-Issue-106 — Surface guidance pitches the default facing direction vertically](done/issue-evidence.md#trb-issue-106---surface-guidance-pitches-the-default-facing-direction-vertically) | Project only the implicit surface and falling facing direction onto the world X/Z plane. |
| <a id="trb-issue-105---grounded-motion-discards-legal-upward-surface-guidance"></a> [TRB-Issue-105 — Grounded motion discards legal upward surface guidance](done/issue-evidence.md#trb-issue-105---grounded-motion-discards-legal-upward-surface-guidance) | Preserve the bounded upward component of an otherwise valid grounded surface-movement request so the host can accept or reject it against physical geometry. |
| <a id="trb-issue-104---falling-has-no-fall-preserving-controlled-descent-contract"></a> [TRB-Issue-104 — Falling has no fall-preserving controlled-descent contract](done/issue-evidence.md#trb-issue-104---falling-has-no-fall-preserving-controlled-descent-contract) | Add the smallest explicit controlled-descent intent to the required `FallLocomotion`: it activates only for a configured agent already falling in Gas, retains `IsFalling`, approaches a configured terminal descent speed with bounded deceleration, applies configured lateral control, and never creates upward velocity. |
| <a id="trb-issue-103---local-source-graph-can-build-swiftcollections-with-two-assembly-versions"></a> [TRB-Issue-103 — Local source graph can build SwiftCollections with two assembly versions](done/issue-evidence.md#trb-issue-103---local-source-graph-can-build-swiftcollections-with-two-assembly-versions) | Local-stack solution builds retain their requested configuration; the SwiftCollections FixedMathSharp bridge uses core 7.0.0 explicitly; and test or benchmark entry points consume direct, versioned lower-stack references instead of rebuilding unqualified transitive instances. |
| <a id="trb-issue-102---ground-contact-conflates-the-support-normal-with-platform-orientation"></a> [TRB-Issue-102 — Ground contact conflates the support normal with platform orientation](done/issue-evidence.md#trb-issue-102---ground-contact-conflates-the-support-normal-with-platform-orientation) | Replace the derived-only `GroundNormal` contract with one explicit, serialized `GroundCondition.SurfaceNormal` world-space value that is independent of `PlatformSnapshot.Transform`. `Vector3d.Zero` is the sole no-sample value; the runtime must not infer `Platform.Transform.Up`. A host that wants flat-ground behavior supplies `Vector3d.Up`. |
| <a id="trb-issue-101---direct-heading-allocation-gate-warms-below-its-measurement-window"></a> [TRB-Issue-101 — Direct-heading allocation gate warms below its measurement window](done/issue-evidence.md#trb-issue-101---direct-heading-allocation-gate-warms-below-its-measurement-window) | Warm the exact direct-heading path through one complete measurement-sized window before recording current-thread allocations, while retaining the strict zero-byte assertion over the following window. |
| <a id="trb-issue-100---coverage-cleanup-mixes-runtime-guards-with-internal-invariants"></a> [TRB-Issue-100 — Coverage cleanup mixes runtime guards with internal invariants](done/issue-evidence.md#trb-issue-100---coverage-cleanup-mixes-runtime-guards-with-internal-invariants) | Route exact public, lifecycle, serialization, and corruption guards through `SwiftThrowHelper`; retain direct throws only where the helper cannot preserve the exception contract or terminal control flow; keep proven internal ownership as diagnostic assertions; express ingress work with an explicit bound; and remove the hollow double-bind test. |
| <a id="trb-issue-099---transition-enumeration-assertion-checks-validity-not-ownership"></a> [TRB-Issue-099 — Transition enumeration assertion checks validity, not ownership](done/issue-evidence.md#trb-issue-099---transition-enumeration-assertion-checks-validity-not-ownership) | Diagnose exact graph directory and slot ownership before direct transition-page enumeration. |
| <a id="trb-issue-098---empty-graph-guard-tests-manufacture-unowned-graph-references"></a> [TRB-Issue-098 — Empty-graph guard tests manufacture unowned graph references](done/issue-evidence.md#trb-issue-098---empty-graph-guard-tests-manufacture-unowned-graph-references) | Keep durable missing-address and generation behavior, remove manufactured unowned references, and express graph-owned inputs as diagnostic invariants. |
| <a id="trb-issue-097---flow-status-mapper-tests-preserve-unsupported-inputs"></a> [TRB-Issue-097 — Flow status mapper tests preserve unsupported inputs](done/issue-evidence.md#trb-issue-097---flow-status-mapper-tests-preserve-unsupported-inputs) | Test only reachable terminal statuses and assert the caller-owned input invariant inside each mapper. |
| <a id="trb-issue-096---failed-full-rebuild-reconciliation-leaves-stale-readers-admitted"></a> [TRB-Issue-096 — Failed full-rebuild reconciliation leaves stale readers admitted](done/issue-evidence.md#trb-issue-096---failed-full-rebuild-reconciliation-leaves-stale-readers-admitted) | Mark the graph store safety-pending until an exact physical and topology rebuild publishes; an already all-closed materialized owner may remain readable. |
| <a id="trb-issue-095---rejected-operation-reopens-before-its-full-seam-rebuild"></a> [TRB-Issue-095 — Rejected operation reopens before its full seam rebuild](done/issue-evidence.md#trb-issue-095---rejected-operation-reopens-before-its-full-seam-rebuild) | Transfer rejected-operation rollback to the pending full rebuild; expose only no graph or an all-closed graph until exact topology publication. |
| <a id="trb-issue-094---force-override-serialization-runs-memorypack-in-releaselean"></a> [TRB-Issue-094 — Force-override serialization runs MemoryPack in ReleaseLean](done/issue-evidence.md#trb-issue-094---force-override-serialization-runs-memorypack-in-releaselean) | Keep JSON coverage in both configurations and compile the MemoryPack row only when the transport is present. |
| <a id="trb-issue-093---completed-seam-lifecycle-revalidates-an-impossible-concurrent-mutation"></a> [TRB-Issue-093 — Completed seam lifecycle revalidates an impossible concurrent mutation](done/issue-evidence.md#trb-issue-093---completed-seam-lifecycle-revalidates-an-impossible-concurrent-mutation) | Keep same-boundary revalidation as a diagnostic ownership assertion and publish the completed result through the singular lifecycle path. |
| <a id="trb-issue-092---runtime-baseline-scan-retains-an-impossible-blocked-owner-skip"></a> [TRB-Issue-092 — Runtime baseline scan retains an impossible blocked-owner skip](done/issue-evidence.md#trb-issue-092---runtime-baseline-scan-retains-an-impossible-blocked-owner-skip) | Remove the impossible runtime skip while retaining direct bounded- worker capacity behavior. |
| <a id="trb-issue-091---completed-seam-work-rechecks-its-proven-capacity-allowance"></a> [TRB-Issue-091 — Completed seam work rechecks its proven capacity allowance](done/issue-evidence.md#trb-issue-091---completed-seam-work-rechecks-its-proven-capacity-allowance) | Keep the invariant as a diagnostic assertion and let publication revalidation alone choose complete versus restart. |
| <a id="trb-issue-090---writer-preflight-publication-fallbacks-model-unsupported-races"></a> [TRB-Issue-090 — Writer-preflight publication fallbacks model unsupported races](done/issue-evidence.md#trb-issue-090---writer-preflight-publication-fallbacks-model-unsupported-races) | Express the writer-ownership guarantee diagnostically and keep the supported deterministic publication path singular. |
| <a id="trb-issue-089---affected-closure-regression-retains-its-red-phase-assertion"></a> [TRB-Issue-089 — Affected-closure regression retains its red-phase assertion](done/issue-evidence.md#trb-issue-089---affected-closure-regression-retains-its-red-phase-assertion) | Require the supported affected-catch-up boundary to be observed and remove temporary trace scaffolding. |
| <a id="trb-issue-088---volume-anchor-coverage-injects-an-unowned-node-reference"></a> [TRB-Issue-088 — Volume-anchor coverage injects an unowned node reference](done/issue-evidence.md#trb-issue-088---volume-anchor-coverage-injects-an-unowned-node-reference) | Remove the invalid-node row, express graph ownership as a diagnostic invariant, and retain the atomic dependency-capacity behavior. |
| <a id="trb-issue-087---transition-refresh-test-bypasses-duplicate-rule-validation"></a> [TRB-Issue-087 — Transition refresh test bypasses duplicate-rule validation](done/issue-evidence.md#trb-issue-087---transition-refresh-test-bypasses-duplicate-rule-validation) | Keep duplicate ownership rejection at the supported fold boundary and express refresh-time uniqueness as a diagnostic invariant. |
| <a id="trb-issue-086---exact-coverage-omits-the-releaselean-assembly"></a> [TRB-Issue-086 — Exact coverage omits the ReleaseLean assembly](done/issue-evidence.md#trb-issue-086---exact-coverage-omits-the-releaselean-assembly) | Collect and enforce an independent exact summary for both Release configurations without merging unlike assemblies. |
| <a id="trb-issue-085---coverage-workflow-can-validate-a-different-commit-after-failure"></a> [TRB-Issue-085 — Coverage workflow can validate a different commit after failure](done/issue-evidence.md#trb-issue-085---coverage-workflow-can-validate-a-different-commit-after-failure) | Bind post-main reporting to the successful triggering SHA and enforce exact coverage in the pull-request validation path. |
| <a id="trb-issue-084---graph-value-tests-aggregate-unrelated-contracts"></a> [TRB-Issue-084 — Graph value tests aggregate unrelated contracts](done/issue-evidence.md#trb-issue-084---graph-value-tests-aggregate-unrelated-contracts) | Split the aggregate rows into cohesive behavioral groups without creating one hollow test per branch. |
| <a id="trb-issue-083---tests-use-random-guids-for-stable-identities"></a> [TRB-Issue-083 — Tests use random GUIDs for stable identities](done/issue-evidence.md#trb-issue-083---tests-use-random-guids-for-stable-identities) | Use named fixed GUID values that preserve the intended distinct- identity relationships. |
| <a id="trb-issue-082---coverage-tests-force-unsupported-traversal-medium-values"></a> [TRB-Issue-082 — Coverage tests force unsupported traversal-medium values](done/issue-evidence.md#trb-issue-082---coverage-tests-force-unsupported-traversal-medium-values) | Remove invalid-enum rows and collapse internal default handling to the proven supported-medium invariant where necessary. |
| <a id="trb-issue-081---one-use-runtime-classifiers-exist-only-for-direct-coverage-tests"></a> [TRB-Issue-081 — One-use runtime classifiers exist only for direct coverage tests](done/issue-evidence.md#trb-issue-081---one-use-runtime-classifiers-exist-only-for-direct-coverage-tests) | Inline trivial one-use decisions, remove their direct coverage rows, and retain only multi-state classifiers whose precedence is itself a meaningful contract. |
| <a id="trb-issue-080---materialized-catch-up-drops-an-owned-affected-closure"></a> [TRB-Issue-080 — Materialized catch-up drops an owned affected closure](done/issue-evidence.md#trb-issue-080---materialized-catch-up-drops-an-owned-affected-closure) | Transfer the source graph's complete primary, additional, and all-close ownership state onto materialized output. |
| <a id="trb-issue-079---structural-carryover-tests-construct-invalid-public-inputs"></a> [TRB-Issue-079 — Structural carryover tests construct invalid public inputs](done/issue-evidence.md#trb-issue-079---structural-carryover-tests-construct-invalid-public-inputs) | Keep every authored cell inside normalized bounds and align the one-cell overlay limit with the one-slot lifetime ceiling so the fixtures reach their intended deterministic runtime boundaries. |
| <a id="trb-issue-078---carryover-test-stops-at-a-partial-fail-closed-physical-update"></a> [TRB-Issue-078 — Carryover test stops at a partial fail-closed physical update](done/issue-evidence.md#trb-issue-078---carryover-test-stops-at-a-partial-fail-closed-physical-update) | Assert the obstacle page update during carryover without conflating it with baseline completion, then wait for rematerialization and verify final structural publication retains both values. |
| <a id="trb-issue-077---composition-capacity-rollback-loses-its-closure-baseline"></a> [TRB-Issue-077 — Composition capacity rollback loses its closure baseline](done/issue-evidence.md#trb-issue-077---composition-capacity-rollback-loses-its-closure-baseline) | Materialization completed on behalf of a structural candidate must preserve that candidate's closure baseline until composition publication or rollback owns the terminal transition; capacity rejection must remain atomic and reopen the exact pre-operation scope. |
| <a id="trb-issue-076---delayed-physical-resnapshot-reopens-stale-composition-ownership"></a> [TRB-Issue-076 — Delayed physical resnapshot reopens stale composition ownership](done/issue-evidence.md#trb-issue-076---delayed-physical-resnapshot-reopens-stale-composition-ownership) | Retained materialized completion must preserve the operation's currently requested structural closure; a published retained-materialization owner must skip the redundant deferred fallback; stale composition may narrow or reopen only after its exact restart/publication lifecycle permits it. |
| <a id="trb-issue-075---initial-composition-duplicates-its-aggregate-capacity-rejection"></a> [TRB-Issue-075 — Initial composition duplicates its aggregate capacity rejection](done/issue-evidence.md#trb-issue-075---initial-composition-duplicates-its-aggregate-capacity-rejection) | Let the combined `work + closed root` check own both budget-yield and capacity-yield cases, preserving one atomic initial-composition rejection. |
| <a id="trb-issue-074---terminal-composition-rollback-models-an-impossible-immediate-reopen"></a> [TRB-Issue-074 — Terminal composition rollback models an impossible immediate reopen](done/issue-evidence.md#trb-issue-074---terminal-composition-rollback-models-an-impossible-immediate-reopen) | Assert the terminal ownership invariant, always defer the reopen to the next maintenance pass, and remove the orphaned classifier and static matrix. |
| <a id="trb-issue-073---internal-graph-identities-expose-unsupported-boxed-equality-paths"></a> [TRB-Issue-073 — Internal graph identities expose unsupported boxed equality paths](done/issue-evidence.md#trb-issue-073---internal-graph-identities-expose-unsupported-boxed-equality-paths) | Remove the redundant boxed overrides and four internal equality operators, route their call sites through typed `Equals`, and retain exact equality, hashing, ordering, and generic collection-deduplication behavior. |
| <a id="trb-issue-072---automatic-seam-start-models-impossible-post-materialization-capacity-loss"></a> [TRB-Issue-072 — Automatic-seam start models impossible post-materialization capacity loss](done/issue-evidence.md#trb-issue-072---automatic-seam-start-models-impossible-post-materialization-capacity-loss) | Assert the dominating materialized-capacity invariant, retain unpublished requeue and successful lifecycle start as the only dispositions, and remove the unreachable no-effect dispatch and hollow static rows. |
| <a id="trb-issue-071---address-stamp-exhaustion-coverage-overwrites-private-generation-state"></a> [TRB-Issue-071 — Address-stamp exhaustion coverage overwrites private generation state](done/issue-evidence.md#trb-issue-071---address-stamp-exhaustion-coverage-overwrites-private-generation-state) | Route address-stamp resets through one production-owned bounded generation counter and test the exact exhaustion policy directly, without mutating a live set's private state. |
| <a id="trb-issue-070---search-coverage-tests-manufacture-private-lease-lifecycle-states"></a> [TRB-Issue-070 — Search coverage tests manufacture private lease lifecycle states](done/issue-evidence.md#trb-issue-070---search-coverage-tests-manufacture-private-lease-lifecycle-states) | Keep the public stale-alias behavior, make public alias disposal exercise the atomic single-winner detach path, remove impossible ordinal and second-bind guards with their reflected fixtures, remove duplicate returns and boxed-key paths, and exercise guide/slot generation retirement through production-owned pooling and no-wrap policies. |
| <a id="trb-issue-069---navmotor-coverage-tests-bypass-the-traversal-lifecycle-through-reflection"></a> [TRB-Issue-069 — NavMotor coverage tests bypass the traversal lifecycle through reflection](done/issue-evidence.md#trb-issue-069---navmotor-coverage-tests-bypass-the-traversal-lifecycle-through-reflection) | Remove private-reflection rows, cover reachable behavior through supported traversal frames, and replace the four impossible duplicate arms with explicit ownership diagnostics. |
| <a id="trb-issue-068---retained-graph-work-rechecks-impossible-ownership-losses"></a> [TRB-Issue-068 — Retained graph work rechecks impossible ownership losses](done/issue-evidence.md#trb-issue-068---retained-graph-work-rechecks-impossible-ownership-losses) | Preserve diagnostic assertions for exact map identity and retained-capacity ownership, keep the live `capacityExceeded` rejection, and remove the unreachable fallback branches. |
| <a id="trb-issue-067---explicit-ray-ordering-consolidation-leaves-an-orphaned-wrapper"></a> [TRB-Issue-067 — Explicit ray ordering consolidation leaves an orphaned wrapper](done/issue-evidence.md#trb-issue-067---explicit-ray-ordering-consolidation-leaves-an-orphaned-wrapper) | Remove the unreferenced wrapper and keep the production-used comparison through explicit first-leg and continuation behavior. |
| <a id="trb-issue-066---coincident-guide-append-rechecks-impossible-non-node-ownership"></a> [TRB-Issue-066 — Coincident guide append rechecks impossible non-node ownership](done/issue-evidence.md#trb-issue-066---coincident-guide-append-rechecks-impossible-non-node-ownership) | Assert node ownership diagnostically and assign the appended path-node ordinal directly. |
| <a id="trb-issue-065---completed-seam-invalidation-rechecks-all-close-republication-ownership"></a> [TRB-Issue-065 — Completed seam invalidation rechecks all-close republication ownership](done/issue-evidence.md#trb-issue-065---completed-seam-invalidation-rechecks-all-close-republication-ownership) | Assert the affected-closure ownership invariant and publish the all-close rollback directly after failed completed-work revalidation. |
| <a id="trb-issue-064---pre-begin-seam-invalidation-resets-retained-work-twice"></a> [TRB-Issue-064 — Pre-begin seam invalidation resets retained work twice](done/issue-evidence.md#trb-issue-064---pre-begin-seam-invalidation-resets-retained-work-twice) | Return immediately when completed-cursor revalidation has already reset the work. |
| <a id="trb-issue-063---ray-replay-rechecks-an-impossible-prior-explicit-exit-miss"></a> [TRB-Issue-063 — Ray replay rechecks an impossible prior explicit exit miss](done/issue-evidence.md#trb-issue-063---ray-replay-rechecks-an-impossible-prior-explicit-exit-miss) | Retain a diagnostic assertion that the prior exit lies on the following ordinary portal leg and remove the impossible Release rejection. |
| <a id="trb-issue-062---exact-overlay-deltas-retain-an-impossible-empty-baseline-capture"></a> [TRB-Issue-062 — Exact overlay deltas retain an impossible empty baseline capture](done/issue-evidence.md#trb-issue-062---exact-overlay-deltas-retain-an-impossible-empty-baseline-capture) | Assert that a cell-only delta reaching snapshot capture owns at least one new canonical address and capture its GridForge baseline directly; full zero-address captures remain supported. |
| <a id="trb-issue-061---seam-changed-map-capture-rechecks-its-assigned-ownership-phase"></a> [TRB-Issue-061 — Seam changed-map capture rechecks its assigned ownership phase](done/issue-evidence.md#trb-issue-061---seam-changed-map-capture-rechecks-its-assigned-ownership-phase) | Assert the assigned ownership phase diagnostically and execute changed-map canonicalization directly, preserving component and dependency budget retry behavior. |
| <a id="trb-issue-060---ray-interval-consolidation-leaves-an-orphaned-forwarding-helper"></a> [TRB-Issue-060 — Ray interval consolidation leaves an orphaned forwarding helper](done/issue-evidence.md#trb-issue-060---ray-interval-consolidation-leaves-an-orphaned-forwarding-helper) | Remove the unreferenced overload and retain the production-used closed-interval predicate shared by portal and target policies. |
| <a id="trb-issue-059---final-ray-admission-rechecks-an-impossible-post-segment-interval-entry"></a> [TRB-Issue-059 — Final ray admission rechecks an impossible post-segment interval entry](done/issue-evidence.md#trb-issue-059---final-ray-admission-rechecks-an-impossible-post-segment-interval-entry) | Assert the normalized `TEnter <= Fixed64.One` invariant diagnostically, while retaining destination containment, suffix, exact finish address, and selected-edge predecessor checks as runtime behavior. |
| <a id="trb-issue-058---deferred-operation-safety-closure-rechecks-prior-publication"></a> [TRB-Issue-058 — Deferred operation safety closure rechecks prior publication](done/issue-evidence.md#trb-issue-058---deferred-operation-safety-closure-rechecks-prior-publication) | Assert the no-prior-publication ownership invariant and publish the exact all-closed safety candidate for deferred work without composition. |
| <a id="trb-issue-057---automatic-seam-lifecycle-allowance-counts-impossible-composition-ownership"></a> [TRB-Issue-057 — Automatic-seam lifecycle allowance counts impossible composition ownership](done/issue-evidence.md#trb-issue-057---automatic-seam-lifecycle-allowance-counts-impossible-composition-ownership) | Assert lifecycle/composition mutual exclusion diagnostically and calculate allowance from the current graph, baselines, and operation owner only. |
| <a id="trb-issue-056---transition-rule-seam-scans-retain-terminal-only-lookahead"></a> [TRB-Issue-056 — Transition-rule seam scans retain terminal-only lookahead](done/issue-evidence.md#trb-issue-056---transition-rule-seam-scans-retain-terminal-only-lookahead) | Rule scans should advance and consume the canonical seam cursor directly after the host-slice guard. |
| <a id="trb-issue-055---boundary-contact-seam-discovery-rechecks-owned-cell-prisms"></a> [TRB-Issue-055 — Boundary-contact seam discovery rechecks owned cell prisms](done/issue-evidence.md#trb-issue-055---boundary-contact-seam-discovery-rechecks-owned-cell-prisms) | Assert both endpoint-prism ownership checks diagnostically, while preserving navigation-portal construction failure as a supported geometry outcome. |
| <a id="trb-issue-054---seam-constructor-allocation-gates-are-sensitive-to-runtime-tiering"></a> [TRB-Issue-054 — Seam constructor allocation gates are sensitive to runtime tiering](done/issue-evidence.md#trb-issue-054---seam-constructor-allocation-gates-are-sensitive-to-runtime-tiering) | Execute and discard one complete allocation-sized construction window after the broad warmup, then enforce the exact per-instance contract on the following window for both seam-refresh and seam-lifecycle work. |
| <a id="trb-issue-053---affected-medium-capture-rechecks-a-canonical-cursor-pair"></a> [TRB-Issue-053 — Affected-medium capture rechecks a canonical cursor pair](done/issue-evidence.md#trb-issue-053---affected-medium-capture-rechecks-a-canonical-cursor-pair) | Assert the canonical address/medium cursor ownership diagnostically while preserving unchanged-medium filtering and one-below dependency-budget retry behavior. |
| <a id="trb-issue-052---source-row-seam-filtering-tolerates-an-impossible-absent-source-record"></a> [TRB-Issue-052 — Source-row seam filtering tolerates an impossible absent source record](done/issue-evidence.md#trb-issue-052---source-row-seam-filtering-tolerates-an-impossible-absent-source-record) | Assert source-record ownership diagnostically and filter dependency rows by geometry changes while filtering active rows by geometry or activity changes. |
| <a id="trb-issue-051---graph-node-readers-revalidate-immutable-traversal-ownership"></a> [TRB-Issue-051 — Graph node readers revalidate immutable traversal ownership](done/issue-evidence.md#trb-issue-051---graph-node-readers-revalidate-immutable-traversal-ownership) | Assert exact-medium and structural-source ownership diagnostically, while preserving closed-medium rejection, raw-state lookup, present-state filtering, and suppressed effective-cell behavior as supported graph outcomes. |
| <a id="trb-issue-050---covered-address-rebase-rechecks-an-impossible-graph-prism-miss"></a> [TRB-Issue-050 — Covered-address rebase rechecks an impossible graph-prism miss](done/issue-evidence.md#trb-issue-050---covered-address-rebase-rechecks-an-impossible-graph-prism-miss) | Assert the retained configuration-prism ownership diagnostically, while preserving exact-prism containment, mapped-node, closed/present state, payload lookup, checked distance, and work-budget rejection as live candidate-admission behavior. |
| <a id="trb-issue-049---initial-composition-capacity-rejection-retains-a-stale-closure-baseline"></a> [TRB-Issue-049 — Initial composition capacity rejection retains a stale closure baseline](done/issue-evidence.md#trb-issue-049---initial-composition-capacity-rejection-retains-a-stale-closure-baseline) | Build the prospective closure against the current baseline, verify its exact combined capacity, and only then capture runtime ownership. |
| <a id="trb-issue-048---default-baseline-discovery-rechecks-impossible-stale-output"></a> [TRB-Issue-048 — Default baseline discovery rechecks impossible stale output](done/issue-evidence.md#trb-issue-048---default-baseline-discovery-rechecks-impossible-stale-output) | Assert the stale-with-zero-output producer contract diagnostically and let positive output enter baseline capture directly, while preserving stale reset, recapture identity validation, and exact probe accounting. |
| <a id="trb-issue-047---default-backed-suppression-fails-to-reserve-a-dynamic-semantic-address"></a> [TRB-Issue-047 — Default-backed suppression fails to reserve a dynamic semantic address](done/issue-evidence.md#trb-issue-047---default-backed-suppression-fails-to-reserve-a-dynamic-semantic-address) | Unbaked `Set` and default-backed `Suppress` operations both reserve a stable dynamic address. |
| <a id="trb-issue-046---internal-area-policy-lookups-retained-impossible-null-branches"></a> [TRB-Issue-046 — Internal area-policy lookups retained impossible null branches](done/issue-evidence.md#trb-issue-046---internal-area-policy-lookups-retained-impossible-null-branches) | Successful catalog lookup should expose a non-null policy, and dependency validation should rely on its non-nullable stamp contract while continuing to reject missing or content-mismatched policies. |
| <a id="trb-issue-045---seam-discovery-rechecks-an-impossible-completed-output"></a> [TRB-Issue-045 — Seam discovery rechecks an impossible completed output](done/issue-evidence.md#trb-issue-045---seam-discovery-rechecks-an-impossible-completed-output) | Assert the producer contract diagnostically and handle `Complete` directly, while preserving one-contact resumability and all completion side effects. |
| <a id="trb-issue-044---seam-refresh-reclassifies-an-already-owned-discovery-key"></a> [TRB-Issue-044 — Seam refresh reclassifies an already-owned discovery key](done/issue-evidence.md#trb-issue-044---seam-refresh-reclassifies-an-already-owned-discovery-key) | Assert the queued key's map-mode ownership diagnostically and requeue it directly whenever it is present. |
| <a id="trb-issue-043---transition-guide-allocation-gate-is-sensitive-to-runtime-tiering"></a> [TRB-Issue-043 — Transition guide allocation gate is sensitive to runtime tiering](done/issue-evidence.md#trb-issue-043---transition-guide-allocation-gate-is-sensitive-to-runtime-tiering) | Require a zero-allocation steady-state window after bounded stabilization, while still failing persistent or recurring allocations from `TryGetCurrentStep`. |
| <a id="trb-issue-042---transition-rule-seam-scans-retain-unreachable-completed-state-guards"></a> [TRB-Issue-042 — Transition-rule seam scans retain unreachable completed-state guards](done/issue-evidence.md#trb-issue-042---transition-rule-seam-scans-retain-unreachable-completed-state-guards) | Advance seam lookahead whenever none is owned, assert that the active phase is not already complete, and preserve bounded edge-budget, lookahead, and canonical predecessor behavior. |
| <a id="trb-issue-041---strict-solid-endpoint-overflow-is-overwritten-as-invalid"></a> [TRB-Issue-041 — Strict solid endpoint overflow is overwritten as invalid](done/issue-evidence.md#trb-issue-041---strict-solid-endpoint-overflow-is-overwritten-as-invalid) | Stop candidate enumeration whenever qualification has already set a terminal status, while preserving ordinary non-qualifying solid and volume candidate behavior. |
| <a id="trb-issue-040---baseline-rebuild-repeats-an-impossible-configuration-key-mismatch"></a> [TRB-Issue-040 — Baseline rebuild repeats an impossible configuration-key mismatch](done/issue-evidence.md#trb-issue-040---baseline-rebuild-repeats-an-impossible-configuration-key-mismatch) | Rely on GridForge's exact-key capture contract while retaining the world spawn token, grid index, grid spawn token, and last-change sequence identity checks across retained chunks. |
| <a id="trb-issue-039---materialized-work-repeats-immutable-graph-ownership-fallbacks"></a> [TRB-Issue-039 — Materialized work repeats immutable graph ownership fallbacks](done/issue-evidence.md#trb-issue-039---materialized-work-repeats-immutable-graph-ownership-fallbacks) | Keep unrelated event configurations as ordinary misses, assert index/directory and transition-before-seam ownership, and publish from the exact transition graph. |
| <a id="trb-issue-038---dependency-currentness-repeats-immutable-index-identity-checks"></a> [TRB-Issue-038 — Dependency currentness repeats immutable index identity checks](done/issue-evidence.md#trb-issue-038---dependency-currentness-repeats-immutable-index-identity-checks) | Assert component-key ownership diagnostically, perform each map lookup once, preserve the null-stamp guard, and retain all meaningful dependency-currentness failures. |
| <a id="trb-issue-037---transition-refresh-exposes-impossible-source-and-sort-states"></a> [TRB-Issue-037 — Transition refresh exposes impossible source and sort states](done/issue-evidence.md#trb-issue-037---transition-refresh-exposes-impossible-source-and-sort-states) | Create published transition source pages from asserted owner and source-slot invariants, retain optional cross-map destination resolution, and treat only zero- or one-record initialized sorts as immediate completion. |
| <a id="trb-issue-036---traversal-paths-repeat-impossible-same-graph-reference-resolution"></a> [TRB-Issue-036 — Traversal paths repeat impossible same-graph reference resolution](done/issue-evidence.md#trb-issue-036---traversal-paths-repeat-impossible-same-graph-reference-resolution) | Assert same-graph address, node, and prism ownership diagnostically; preserve legitimate medium, closure, presence, dependency, ordering, and budget outcomes. |
| <a id="trb-issue-035---retained-materialized-work-exposes-an-impossible-absent-closure-baseline"></a> [TRB-Issue-035 — Retained materialized work exposes an impossible absent closure baseline](done/issue-evidence.md#trb-issue-035---retained-materialized-work-exposes-an-impossible-absent-closure-baseline) | Assert baseline ownership diagnostically and publish completed materialized work against the exact retained baseline. |
| <a id="trb-issue-034---unmatched-structural-link-deltas-expose-impossible-nonpositive-guards"></a> [TRB-Issue-034 — Unmatched structural-link deltas expose impossible nonpositive guards](done/issue-evidence.md#trb-issue-034---unmatched-structural-link-deltas-expose-impossible-nonpositive-guards) | Assert positive unmatched deltas diagnostically and emit their structural-link rows directly, while preserving matched removal and replacement handling. |
| <a id="trb-issue-033---default-baseline-rebuild-carries-impossible-capacity-and-counter-fallbacks"></a> [TRB-Issue-033 — Default baseline rebuild carries impossible capacity and counter fallbacks](done/issue-evidence.md#trb-issue-033---default-baseline-rebuild-carries-impossible-capacity-and-counter-fallbacks) | Express all three states as diagnostic ownership invariants while preserving the exact cursor begin, unique rediscovery, structural-state removal, and count consumption behavior. |
| <a id="trb-issue-032---endpoint-policy-validation-repeats-impossible-successful-null-checks"></a> [TRB-Issue-032 — Endpoint policy validation repeats impossible successful-null checks](done/issue-evidence.md#trb-issue-032---endpoint-policy-validation-repeats-impossible-successful-null-checks) | Preserve expected/current lookup failure and policy `ContentEquals` rejection, but rely on the successful-lookup ownership contract for non-null policy values. |
| <a id="trb-issue-031---volume-ray-allocation-gate-warms-below-the-tiering-boundary"></a> [TRB-Issue-031 — Volume-ray allocation gate warms below the tiering boundary](done/issue-evidence.md#trb-issue-031---volume-ray-allocation-gate-warms-below-the-tiering-boundary) | Warm the exact volume-ray path through at least one complete measurement-sized window before recording current-thread allocations, while retaining the strict zero-byte assertion over the following window. |
| <a id="trb-issue-030---explicit-replay-repeats-an-impossible-exit-anchor-suffix-check"></a> [TRB-Issue-030 — Explicit replay repeats an impossible exit-anchor suffix check](done/issue-evidence.md#trb-issue-030---explicit-replay-repeats-an-impossible-exit-anchor-suffix-check) | Keep initial entry/exit containment, every witnessed portal and body-segment check, and final target-node validation; remove only the impossible repeated exit-anchor suffix test. |
| <a id="trb-issue-029---navigation-trace-mapping-repeats-an-impossible-map-directory-miss"></a> [TRB-Issue-029 — Navigation trace mapping repeats an impossible map-directory miss](done/issue-evidence.md#trb-issue-029---navigation-trace-mapping-repeats-an-impossible-map-directory-miss) | Keep the configuration-index miss for physically traced grids with no navigation map, assert the index-to-directory ownership invariant, and retain all real world/grid generation mismatch checks. |
| <a id="trb-issue-027---endpoint-ranking-contains-an-impossible-same-address-medium-tie"></a> [TRB-Issue-027 — Endpoint ranking contains an impossible same-address medium tie](done/issue-evidence.md#trb-issue-027---endpoint-ranking-contains-an-impossible-same-address-medium-tie) | Rank equal-distance candidates solely by canonical address; keep the deterministic per-node medium choice inside candidate qualification. |
| <a id="trb-issue-026---grid-ingress-exposes-an-impossible-untracked-scope-fallthrough"></a> [TRB-Issue-026 — Grid ingress exposes an impossible untracked-scope fallthrough](done/issue-evidence.md#trb-issue-026---grid-ingress-exposes-an-impossible-untracked-scope-fallthrough) | Collapse the zombie fallthrough to a diagnostic invariant while preserving counted scope removal and global-overflow behavior unchanged. |
| <a id="trb-issue-025---graph-terminal-cleanup-ownership-proof-was-incomplete"></a> [TRB-Issue-025 — Graph terminal cleanup ownership proof was incomplete](done/issue-evidence.md#trb-issue-025---graph-terminal-cleanup-ownership-proof-was-incomplete) | Retain the final deferred-capacity, terminal cleanup, closure rollback, lifecycle-result, and composition-result checks unless every owner can transfer the same state atomically. |
| <a id="trb-issue-024---a-publication-performs-a-non-authoritative-immediate-recheck"></a> [TRB-Issue-024 — A\* publication performs a non-authoritative immediate recheck](done/issue-evidence.md#trb-issue-024---a-publication-performs-a-non-authoritative-immediate-recheck) | Treat cache publication as proof that the payload was current at publication time and leave subsequent currency validation to the guide consumer boundary that can act on it. |
| <a id="trb-issue-023---a-publication-exposes-an-impossible-capacity-fallback"></a> [TRB-Issue-023 — A\* publication exposes an impossible capacity fallback](done/issue-evidence.md#trb-issue-023---a-publication-exposes-an-impossible-capacity-fallback) | Assert the reservation invariant in diagnostic builds and map the only live publication failure to `Stale`. |
| <a id="trb-issue-022---query-preparation-duplicates-world-epoch-rejection"></a> [TRB-Issue-022 — Query preparation duplicates world-epoch rejection](done/issue-evidence.md#trb-issue-022---query-preparation-duplicates-world-epoch-rejection) | Keep epoch ownership in admission, cache validation, and the search workers; remove the duplicate handoff checks. |
| <a id="trb-issue-021---structural-resume-contains-an-impossible-safety-closure-branch"></a> [TRB-Issue-021 — Structural resume contains an impossible safety-closure branch](done/issue-evidence.md#trb-issue-021---structural-resume-contains-an-impossible-safety-closure-branch) | Remove the impossible middle branch while retaining the entry guard and post-advance stale revalidation paths that can actually publish an all-close safety root. |
| <a id="trb-issue-020---explicit-corridor-shortcuts-can-clip-blocked-geometry"></a> [TRB-Issue-020 — Explicit corridor shortcuts can clip blocked geometry](done/issue-evidence.md#trb-issue-020---explicit-corridor-shortcuts-can-clip-blocked-geometry) | Publication validates the authored connection, while runtime routing still validates the exact profile-sized entry, witness, and exit segments selected for the current query. |
| <a id="trb-issue-019---dormant-automatic-seams-can-be-published-as-traversable"></a> [TRB-Issue-019 — Dormant automatic seams can be published as traversable](done/issue-evidence.md#trb-issue-019---dormant-automatic-seams-can-be-published-as-traversable) | Durable dormant seam geometry remains available for structural composition, while a live traversal edge is published only when both exact runtime endpoints are present. |
| <a id="trb-issue-018---flow-traversal-projection-can-misclassify-cost-overflow"></a> [TRB-Issue-018 — Flow traversal projection can misclassify cost overflow](done/issue-evidence.md#trb-issue-018---flow-traversal-projection-can-misclassify-cost-overflow) | Flow search maps every internal terminal traversal status to its exact public guide meaning without relying on enum ordinal alignment. |
| <a id="trb-issue-017---flow-payload-lease-slot-generation-can-wrap-onto-a-stale-identity"></a> [TRB-Issue-017 — Flow payload lease-slot generation can wrap onto a stale identity](done/issue-evidence.md#trb-issue-017---flow-payload-lease-slot-generation-can-wrap-onto-a-stale-identity) | A slot whose generation reaches `ulong.MaxValue` is permanently retired and reduces configured Flow lease capacity rather than wrapping. |
| <a id="trb-issue-016---retired-flow-guide-shell-leaves-a-reusable-slot-without-a-shell"></a> [TRB-Issue-016 — Retired Flow guide shell leaves a reusable slot without a shell](done/issue-evidence.md#trb-issue-016---retired-flow-guide-shell-leaves-a-reusable-slot-without-a-shell) | Normal guide returns remain allocation-free. A rare permanently retired shell may allocate exactly one replacement so configured guide capacity remains available without reusing the exhausted identity. |
| <a id="trb-issue-015---flow-completion-ordinal-wrap-aliases-an-earlier-action"></a> [TRB-Issue-015 — Flow completion ordinal wrap aliases an earlier action](done/issue-evidence.md#trb-issue-015---flow-completion-ordinal-wrap-aliases-an-earlier-action) | Flow guides must fail closed before source, completion, or lease generation progression would wrap an exact occurrence identity. |
| <a id="trb-issue-014---a-pending-action-leaks-an-undefined-public-status"></a> [TRB-Issue-014 — A\* pending action leaks an undefined public status](done/issue-evidence.md#trb-issue-014---a-pending-action-leaks-an-undefined-public-status) | Every internal status, including `Pending`, must project to a declared public status; an ordinary advance at an action remains `Stale`. |
| <a id="trb-issue-013---synchronous-a-rejection-publishes-through-an-absent-search"></a> [TRB-Issue-013 — Synchronous A\* rejection publishes through an absent search](done/issue-evidence.md#trb-issue-013---synchronous-a-rejection-publishes-through-an-absent-search) | Publication must preserve synchronous admission statuses when no search was created and must never dereference absent search state. |
| <a id="trb-issue-012---explicit-ray-maps-profile-impassability-to-stale"></a> [TRB-Issue-012 — Explicit ray maps profile impassability to stale](done/issue-evidence.md#trb-issue-012---explicit-ray-maps-profile-impassability-to-stale) | Explicit-edge profile impassability must report `Blocked` while structural certificate failures remain `Stale` and checked arithmetic remains `CostOverflow`. |
| <a id="trb-issue-011---combined-volume-union-work-reports-the-wrong-limit"></a> [TRB-Issue-011 — Combined volume-union work reports the wrong limit](done/issue-evidence.md#trb-issue-011---combined-volume-union-work-reports-the-wrong-limit) | Candidate-work exhaustion derived from `NavigationWorkMeter.RemainingGridCandidateWork` must report `BudgetExceeded`; workspace grid, address, and output ceilings must continue to report `CapacityExceeded` at their exact boundaries. |
| <a id="trb-issue-010---null-legend-tokens-alias-the-empty-built-in-token"></a> [TRB-Issue-010 — Null legend tokens alias the empty built-in token](done/issue-evidence.md#trb-issue-010---null-legend-tokens-alias-the-empty-built-in-token) | Registration and lookup reject null deterministically while preserving ordinal trimming and the intentional empty/whitespace token. |
| <a id="trb-issue-009---stale-copied-a-reservation-can-release-its-replacement"></a> [TRB-Issue-009 — Stale copied A\* reservation can release its replacement](done/issue-evidence.md#trb-issue-009---stale-copied-a-reservation-can-release-its-replacement) | Each A\* reservation must have exact cache-owned identity so a stale alias cannot release, publish, or otherwise mutate a replacement slot. |
| <a id="trb-issue-008---partial-navigator-load-dereferences-absent-steering"></a> [TRB-Issue-008 — Partial Navigator load dereferences absent steering](done/issue-evidence.md#trb-issue-008---partial-navigator-load-dereferences-absent-steering) | Post-load committed-cell rebuilding must preserve an absent steering component and use a null area policy for the unguided partial shell. |
| <a id="trb-issue-007---cell-only-overlay-capture-reads-past-its-frame-change-batch"></a> [TRB-Issue-007 — Cell-only overlay capture reads past its frame-change batch](done/issue-evidence.md#trb-issue-007---cell-only-overlay-capture-reads-past-its-frame-change-batch) | Exhausting the final overlay map must finish the raw-scope cursor and return to `HasNextRawMapId` without indexing past the frame-change batch. |
| <a id="trb-issue-006---a-snapshot-pressure-discards-active-steering-intent"></a> [TRB-Issue-006 — A\* snapshot pressure discards active steering intent](done/issue-evidence.md#trb-issue-006---a-snapshot-pressure-discards-active-steering-intent) | An active A* lease that becomes capacity-blocked must preserve the exact query and schedule a retry, matching initial A* admission and Flow sampling behavior. |
| <a id="trb-issue-005---failed-jump-registration-partially-mutates-public-state"></a> [TRB-Issue-005 — Failed jump registration partially mutates public state](done/issue-evidence.md#trb-issue-005---failed-jump-registration-partially-mutates-public-state) | Required context state must be validated and captured before mutating jump lifecycle fields; a failed registration must leave the object unchanged. |
| <a id="trb-issue-004---validation-workflow-names-the-wrong-library"></a> [TRB-Issue-004 — Validation workflow names the wrong library](done/issue-evidence.md#trb-issue-004---validation-workflow-names-the-wrong-library) | The workflow should name Trailblazer and its real release gates. |
| <a id="trb-issue-003---off-axis-explicit-progress-can-steer-back-to-a-completed-entry"></a> [TRB-Issue-003 — Off-axis explicit progress can steer back to a completed entry](done/issue-evidence.md#trb-issue-003---off-axis-explicit-progress-can-steer-back-to-a-completed-entry) | Once the actual foot is on the certified directed `entry -> portal -> exit` corridor, guide sampling should select the current or next directed leg and must not steer back to the completed entry approach. |
| <a id="trb-issue-002---operation-rollback-can-reopen-stale-physical-state"></a> [TRB-Issue-002 — Operation rollback can reopen stale physical state](done/issue-evidence.md#trb-issue-002---operation-rollback-can-reopen-stale-physical-state) | Operation rollback must not reopen a structural scope from a stale snapshot while safety or resnapshot work is pending. |
| <a id="trb-issue-001---large-map-delta-baseline-capture-can-drop-new-addresses"></a> [TRB-Issue-001 — Large-map delta baseline capture can drop new addresses](done/issue-evidence.md#trb-issue-001---large-map-delta-baseline-capture-can-drop-new-addresses) | Delta capture should be bounded by the number of new canonical addresses, not the map's total address count, and should retain resumable work when the new-address delta exceeds available scratch capacity. |
