# Deterministic Guide Retention and Route Recovery

**Completed 2026-12-30.** Recover onto an active guide where possible.
After invalidation, [rebuild on demand](#r6--repair-a-popular-route-after-publication).
[Cache verification](../done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#c6--verify-the-payoff-and-hand-off-to-r6)
and [shared rebuilding](../done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#shared-rebuild-after-publication)
are complete.
This plan followed
[TRB-Benchmark-050](../benchmark-signal-hardening-backlog.md#trb-benchmark-050---spatial-crowd-reacquisition).

A squad walks through a gate. One walker sees a clear line to its goal,
leaves its guide and dodges a neighbor. A moment later the shortcut is
blocked. Can it keep moving without asking for the whole route again?

Start with the simplest safe way to keep moving.

| Situation | First question | Evidence of success |
| --- | --- | --- |
| The guide still works | Should steering leave it at all? | A shortcut improves actual travel without giving up a required action or a useful formation target. |
| A dodge or push took the actor off course | Can the current guide still serve the accepted pose? | The actor safely resumes progress sooner or with less work than ordinary reacquisition. |
| A published change invalidated the route | Can pathfinding reuse any work to build a new result? | [R6](#r6--repair-a-popular-route-after-publication) compares equivalent results and cost against a shared rebuild. |

Keeping a lease through arrival is one option. It occupies capacity
another actor might need. Measure what better shortcut choices and
existing recovery already solve before extending any lifetime. A stopped
actor can also be the right outcome. Preserve the host's choice to wait,
retry or change orders.

## Before R2

1. **Complete.** [TRB-Issue-189](../done/issue-evidence.md#trb-issue-189---spatial-turns-trigger-stuck-recovery-during-progress)
   removed both late waits and the extra search from the cached wall.
   Keeping walkers in their groups exposed [late target switches](#late-formation-switches-after-189).
2. **Complete.** [TRB-Benchmark-061](../done/benchmark-signal-evidence.md#trb-benchmark-061---scheduled-flow-recovery-waits-behind-the-first-crowd)
   isolated repeated field builds. Keep the cold queue as the baseline.
   Also schedule one covering origin first on the two reversed layouts.
   Count waiting episodes and their duration separately. Walker 20
   started direct and had no lease to keep.
3. **Complete.** [TRB-Issue-190](../done/issue-evidence.md#trb-issue-190---flow-publication-between-integration-costs)
   fixed publication between node costs. A margin of ½ matched the
   original zero-cost margin on all four Scheduled Flow gates.
4. **Complete.** Use [the refreshed replay](#r2--decide-when-a-shortcut-earns-the-switch)
   on `3e0c0ddc` for R2–R4. Keep `543728bb` for the overall comparison.

## What the gate replay tells us

The original [64-walker comparison](../done/issue-evidence.md#crowd-recovery-and-cost)
(`a1e64336` → `f8cb0d9f`) accepted every proposal unchanged. Avoidance alone
can disrupt a shortcut. No physics push was needed.

| Immediate A* walker 24 | Accepted X/Z | Observation |
| --- | --- | --- |
| Frame 32 | 10.000, 5.047 | Following the guide toward (10,5). |
| Frame 33 | 10.125, 5.058 | Switched to direct travel and released the guide. |
| Frame 48 | 11.792, 4.286 | The previous waypoint is now behind the walker. |
| Frame 49 | 11.792, 4.286 | Lost direct visibility and held position. |
| Frame 50 | 11.865, 4.185 | Moving again toward (12,4). |

Matching per-actor preparation allocations after frame 16 to heading
and position history suggested a rise in Immediate A* acquisitions
from 35 to 50 across the group, adding 24,184 B in preparation and 3.22%
more cycles per trip. Of the 50, seven followed direct starts and 43
followed a switch away from guidance. For 42 of those 43, the last
sampled waypoint was behind the actor relative to the common goal.
Forty of the 43 switches back followed a heading recheck. Three followed
a refused step. [R1](#explain-each-interruption) counts actual
searches on the current runtime.

These are historical observations. Across the four default-force runs,
local holds fell from 230 to 48 actor-frames. Budget holds rose from 43
to 63, including 6 to 22 for Immediate Flow. Scheduled Flow's median
arrival improved by six frames while its last arrival slipped by 17.
Track both the crowd and the last walker.

## Ownership and parity

The guide service owns immutable route data, dependency checks and the
proof that an actor can rejoin. Each lease owns its cursor, medium and
pending action. A hundred actors may share data while only one rejoins.
An unused cached spatial route can outlive its last lease. Neither sharing nor
exclusive ownership grants permission to edit a published route.

Steering chooses which heading to follow. A Navigator or standalone host
supplies accepted motion. Retaining a guide must never create a second
active cursor, execute a transition twice or require a motor, turning
module or physics adapter. Keep direct path queries independently usable.

| Mode | Starting behavior | What to bring across |
| --- | --- | --- |
| Spatial A* | [Accepting a shortcut](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Acquisition.cs) releases the guide. Scheduled adoption can prove a connector to step zero. | [R3](#r3--rejoin-an-a-segment-before-searching-for-a-waypoint) checks the current or next ordinary segment before advancing on accepted progress. |
| Spatial Flow | A [covered field](../../../src/Trailblazer/Pathing/Search/Flow/Sampling/NavigationSelectedEdgeProgressWork.Recovery.cs) can rebase or lead back to an anchor. | Recover on the active field in one attempt. Release on a shortcut. |
| Top-down | [Opt-in Solid lookahead](../../../src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Visibility.cs) previews one ordinary leg from the exact center with no connector. | After deflection, retry the same-map leg using fresh circle sweeps. |
| Side-view | [Ordered stages](../../site/guides/Pathing.md#immediate-side-view-guides) preserve support, lift, crossing and descent. | Recover only at a compatible stage with proved support, capsule clearance and direction. |

Both planar algorithms retain a [selected route](../../site/guides/Pathing.md#retained-top-down-guides).
Planar Flow cannot sample arbitrary cells like a spatial field. Both use
[detached payloads](../../../src/Trailblazer/Pathing/Search/AStar/Payloads/NavigationAStarPayloadCache.cs)
under the A* capacity limits. A frozen cohort can share them, but there
is no idle planar cache entry to recover after final release. Share rules
where they agree and preserve native geometry and proof requirements.

## R1 — Account for every lost route

**Complete on `543728bb`.** Both late waits on the cached wall came from
stuck detection while following a valid route. At the original gate,
Immediate Flow lost 72 direct legs and served all 72 replacements from
cache. See the [follow-up results](#before-r2) for false retries and queue latency.
Keeping every lease would address only a fraction of the interruptions.

### Reproduce current trips

Freeze the [source pins](../../../.github/workflows/build-and-test.yml) at that
commit (GridForge `291bedb`). On Windows x64 .NET 10 set
`$env:UseLocalLsfStack = 'true'` and build
`dotnet build tests/Trailblazer.Benchmarks -c Release -m:1`.
Use separate disposable hosts for observation, alternate outcomes and
timing. Keep the shipped runtime for timing and the reference poses.
Disable tiering and concurrent GC. Use one logical processor per host.

- **Gate.** Use the [#058 recipe](../done/benchmark-signal-evidence.md#reproduce-the-crowd)
  at 32 Hz. Cross the four layouts with Immediate and Scheduled, A* at
  0, 1 and 64 rays and Flow at 64. Compare default weights and countdown,
  zero weights and countdown, then default weights with 16 staggered
  slots. Stop at last arrival or 1,024 frames. All 6,144 orders arrived,
  including the shifted, reversed Flow tails at 388 and 402.
- **Trace.** Record zero-based actor, accepted foot, active target,
  heading, cursor, next waypoint, formation preference and statuses
  around preparation and commit. Log periodic checks, failed strides,
  stuck retries, requests and adoption separately. Match origin and
  frame to [builds and checkouts](../../../src/Trailblazer/Pathing/Search/NavigationAcquisitionDiagnostics.cs).
  Read cumulative deltas between frames. A follower can share a cached
  leader. A failed coverage check can add a completed admission without
  a successful lease. Count actual search starts.
- **Wall.** Extend `recovery-capture 1 Scheduled '8192,1,256,1024,64,64' AStar100`
  past [first readiness](../../benchmarking.md#navigator-acquisition-and-recovery-episodes).
  Use [Fast and the 10,000-frame guard](../done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#check-the-actual-trips),
  64 rays, phased checks and [#060's pool order](../done/benchmark-signal-evidence.md#what-to-compare).
  Run `ColdInitial` and `WarmCompatible` in separate processes.
  Sample lease counts and bytes at steering entry and exit.

### Explain each interruption

A loss below means that a direct leg failed its periodic visibility check
or its straight stride after any dodge retry. A switch is a guide giving
way to direct travel, including on an arrival sample. Count a stuck retry
separately, even when it immediately requests another direct check.
These are events, so one actor can appear several times.

| Original gate, default weights and countdown | Switches | Visibility / stride losses | Had old guide | Stuck retries | Wait after first adoption¹ | Total builds / hits / followers |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Immediate A* 0 | 54 | 1 / 3 | 1 | 0 | 0 | 60 / 0 / 0 |
| Scheduled A* 0 | 56 | 5 / 2 | 2 | 0 | 26 | 63 / 0 / 0 |
| Immediate A* 1 | 57 | 1 / 4 | 1 | 10 | 0 | 61 / 0 / 0 |
| Scheduled A* 1 | 53 | 4 / 4 | 3 | 2 | 35 | 63 / 0 / 0 |
| Immediate A* 64 | 41 | 1 / 8 | 6 | 16 | 0 | 65 / 0 / 0 |
| Scheduled A* 64 | 34 | 5 / 5 | 2 | 10 | 69 | 66 / 0 / 0 |
| Immediate Flow | 122 | 48 / 24 | 65 | 16 | 0 | 2 / 126 / 0 |
| Scheduled Flow | 114 | 51 / 17 | 61 | 3 | 259 | 2 / 31 / 90 |

¹ Sum of `IsAwaitingGuidance` actor-frames after each actor first had a
direct leg or guide. Immediate still loses the refusal frame. Scheduled
A* 64 spent 39 of its 69 later waits on lost legs and 30 on stuck retries.
Scheduled Flow spent 250 and nine respectively.

At final initial adoption (frame 34), Scheduled A* 64 had started
61 builds. By arrival it had used 1,372 operations and 5,734 node
credits. Scheduled Flow finished initial adoption on frame 53 with two
builds, one hit and 59 follower checkouts. By arrival it had used
1,302 operations and 2,168 node credits. Initial and replacement
requests overlap. Count them per actor even before the last adoption.

Eight walkers started direct in each row. The other 56 A* starts built
distinct routes. On Immediate A* 0, actor 23 still switched on frame 33
but now continued through frame 49 at (12.055, 5.535). The original
50 later acquisitions fell to four on this build. The last Scheduled
Flow actor from (1,9) adopted on frame 53 and switched to direct travel
on its arrival sample at 213.

Across all layouts the default countdown lost 384 direct legs and the
staggered checks lost 318. With zero weights the crowd switched 1,676
times without a single loss or stuck retry. Of 354 stuck retries with
local forces enabled, 225 followed a moving step that got closer to its
target. Consecutive retries can belong to the same interruption.

### What could the old guide do?

On a second replay set aside the actual released lease without exposing
it to steering. Probe it on the next sample after loss, from the accepted
foot. No action or publication occurred in this fixture. Verify poses,
statuses, switches, checkouts and scheduler charges against the ordinary
run. They matched across all 96 controller trips and eight standalone
repeats. A copy of a lease would share its cursor.

| All four layouts, both acquisition modes | Prior leases, countdown / phased | Forward A* candidate or usable Flow sample | Only a non-forward A* return |
| --- | ---: | ---: | ---: |
| A* 0 | 18 / 13 | 18 / 13 | 0 / 0 |
| A* 1 | 18 / 14 | 17 / 14 | 1 / 0 |
| A* 64 | 26 / 22 | 9 / 3 | 15 / 15 |
| Flow | 224 / 174 | 47 / 44 | — |

Of 702 direct losses, 193 had no previous guide. For A* test the current
ordinary step and up to three successors in order. Share one query meter
across neutral body rays with `DirectStart` and `FinishAt` the exact
address. Here “forward” means closer to the common goal. At the original
gate the seven forward returns at 0 or 1 ray took at most three candidates
and 40 lookup probes. With 64 rays, none of eight had a clear forward
anchor. Six could go back. For example, walker 7 on Immediate frame 35
could return to (9,5), exactly where the fresh guide sent it. A simplified
leg can leave little between the previous bend and the blocked goal.

For Flow, call `TrySample` once with the normal sample budget. At the
original gate it succeeded for 11 of 65 Immediate and 13 of 61 Scheduled
returns. In all 102 refusals the sample rebased to another cell, then
needed another local recovery in the same call. [The sampler](../../../src/Trailblazer/Pathing/Search/Flow/Sampling/NavigationSelectedEdgeProgressWork.cs)
bounds that work and returned `LocalRecoveryRequired`. In 37 of those
cases the new checkout succeeded on the **same payload object**.
[R4](#one-flow-recovery-attempt) compares fresh entry with the old
cursor's rebase on the same field.

For the original layout, replay one intervention at a time. Verify the
whole crowd's rolling hash through the loss. Resume the candidate on the
next frame, rearm the countdown and keep normal motor and sweep checks.
Across 37 trials all moved on that frame. After 16 frames, five of seven
forward A* trials were closer to the shared goal than normal, two farther.
Five Immediate backward returns tied and one Scheduled return gained
0.251 units. All 11 Immediate Flow trials tied. All 13 Scheduled Flow
trials moved two frames earlier and gained a median 0.141 units.
These are short progress checks. They omit production proof storage and
fair validation turns and cannot predict final arrival or slot quality.

### When a cache hit still waits

On Scheduled Flow, changing only the order of the starts made the first
field cover fewer followers. [Frozen cohorts](../../site/guides/Pathing.md#ordering-capacity-and-latency)
finish before later requests. All builds below came from original starts.

| Default countdown | Builds / coverage misses / promotions | Last initial adoption | Later waits | Last arrival |
| --- | ---: | ---: | ---: | ---: |
| Original | 2 / 1 / 1 | 53 | 259 | 213 |
| Opening at Z = 6 | 1 / 0 / 0 | 31 | 30 | 211 |
| Reversed starts | 8 / 120 / 7 | 171 | 2,906 | 344 |
| Both | 9 / 172 / 8 | 188 | 457 | 388 |

With both changes walker 20 started direct on frame 19, lost visibility
on 35, queued on 36, hit cache on 188 and moved on 189. It had no
previous guide. [The same request in isolation](../done/benchmark-signal-evidence.md#trb-benchmark-061---scheduled-flow-recovery-waits-behind-the-first-crowd)
moved on its third frame with the final field. On the reversed layout, holding old leases raised
sampled peak leased bytes from 85,656 to 132,944. Some leases remained
held until teardown. On the original layout the peak stayed
37,984 B but active leases rose from 55 to 62. Count slots as well as bytes.

### Two waits on a cached wall trip

| Scheduled 100 | First / last ready | Median / last arrival | Distance | Wait frames | Builds / hits at readiness → arrival | Peak active leases / leased bytes |
| --- | ---: | ---: | ---: | ---: | --- | ---: |
| Cold | 36 / 3,290 | 3,096 / 4,749 | 16,528.05 | 166,372 | 100 / 0 → 100 / 0 | 33 / 313,632 |
| Primed | 4 / 202 | 1,551.5 / 1,797 | 17,078.69 | 10,223 | 0 / 100 → 1 / 100 | 100 / 950,400 |

Both late waits were [false stuck retries](../issue-tracker.md#trb-issue-189---spatial-turns-trigger-stuck-recovery-during-progress).
Walkers 9 and 2 moved at speed 4, turning more than 60° on each of
nine steps. They closed on (49,95) by 0.695 and (53,95) by 0.673 units.
Both still had valid A* guides. Their shoulders straddled open faces.
Addressed rays allowing that start reached both the current and next
anchors. Strict starts refused them.

- Walker 9 waited on frames 921–940. A new build began on 927. Work
  after readiness totaled 3,430 node and 12,010 edge credits.
  Resetting only that ninth slow count in an
  isolated replay matched through 920, removed both waits and the build,
  and moved its arrival from 1,564 to 1,527. Last arrival stayed 1,797.
- Walker 2 waited on 1,004–1,006 and resumed direct. Suppressing only
  that trigger matched through 1,003 and moved its arrival from 1,552
  to 1,549, but another walker took three waits. Compare the whole crowd.

### Whole-trip cost

Original gate, median of 12 warmed trips per row (four launches,
three trips each, alternating ray order). Include submission, every
fixed frame and the late step. Setup allocated 83,249,728 B Immediate
or 83,255,360 B Scheduled. Peak leased bytes are frame-end observations.
Cached and leased storage can overlap.

| Gate | Median / last arrival | Distance | Trip ms / million thread cycles | Trip B | Peak leased B |
| --- | ---: | ---: | ---: | ---: | ---: |
| Immediate A* 0 | 135 / 157 | 976.66 | 273 / 945 | 192,764 | 130,072 |
| Scheduled A* 0 | 151 / 184 | 971.36 | 263 / 939 | 231,292 | 137,232 |
| Immediate A* 1 | 137.5 / 156 | 986.32 | 266 / 949 | 192,948 | 129,344 |
| Scheduled A* 1 | 148 / 184 | 971.71 | 265 / 951 | 226,440 | 132,472 |
| Immediate A* 64 | 121 / 147 | 874.18 | 305 / 1,089 | 116,076 | 50,032 |
| Scheduled A* 64 | 145.5 / 175 | 894.27 | 317 / 1,135 | 152,128 | 53,216 |
| Immediate Flow | 154.5 / 172 | 1,074.86 | 323 / 1,042 | 70,936 | 37,984 |
| Scheduled Flow | 180 / 213 | 1,050.49 | 335 / 1,124 | 143,808 | 37,984 |

For the wall, trips two and three in the quieter launch took 9.48–10.65 s
cold and 5.04–5.06 s primed. Setup allocated 94.25 and 95.24 MB.
Cold frames allocated 1,061,552 and 1,056,104 B. Primed frames allocated
156,376 and 120,864 B including 88,576 and 53,064 B of occupancy.
Both peaked at 950,400 cached bytes and ended with zero leased bytes.
Early contended runs took up to 27.82 and 12.78 s. Gate times also varied
(e.g. Scheduled A* 64 took 298–587 ms). Treat timing as descriptive.
Repeat under matched load for policy comparisons.

### Host and dimensional controls

- **Spatial.** All eight original gate replays with standalone steering
  and motor matched Navigator poses and arrival. On one zero heading
  per Immediate A* run the host skipped propulsion and had no movement
  status. Navigator checked a zero step and reported success. The
  original eight Navigator runs also matched in ReleaseLean.
- **Independent motion.** At ⅛ unit per step, 24 standalone and
  motorless Navigator comparisons matched. The [open floor](../done/issue-evidence.md#open-floor-detours)
  now finished direct in 39/41 frames Immediate/Scheduled. On the
  (5,5) → (16,5) lane with 64-frame rechecks, push the 33rd nonwaiting
  proposal to (9.0625,5.5).
  A direct start needed one build. With range ⅛ the guide stayed active.
  A* returned to the current segment after one refusal and Flow headed
  toward (9,5). Neither needed another build. A parked neighbor allowed
  all ten gatepost cases to finish with at most one local hold each.
  Two consumers of one route kept independent cursors in A* and Flow.
- **Veto.** With repeated vetoes and `CanPathfind = false`, the derived
  threshold returned to zero and intent remained after 256 frames.
  A standalone threshold of 1 stopped on frame 13/23 without arrival.
- **Planar.** At 16 Hz compare standalone and steering-only Navigator2D
  in separate worlds. Across 60 paired trips (958 frames), proposals,
  committed centers, occupancy, cursors and outcomes matched. Test both
  algorithms and acquisition modes, accepting, blocking, clipping,
  deflecting or aborting. Each trip used one lease, 648 B peak sampled
  detached storage and zero cached bytes at completion.
- **Top-down.** Walk (1,0) → (1,1) → (2,1) around blocked (2,0) in ¼
  steps. Immediate lookahead every frame saved one frame (9 → 8).
  Deflect the first moving proposal to (⅞,¼). Preview kept cursor zero
  and returned to the start. Travel rose from 2.040 to 2.559 units and
  arrival from 10 to 11. Scheduled arrived on 11 either way.
  [R4](#the-top-down-corner) proves the next center before advancing.
- **Side-view.** Move (0,0) → (0,¼) → (1,¼) in ⅛ steps. Clipping,
  blocking or aborting the second proposal cost one frame. Deflection
  one raw X unit left of the bend returned `InvalidStart` in all four
  combinations. No new request through frame 64. Preserve host reissue.

## R2 — Decide when a shortcut earns the switch

**Complete.** Keep checking for shortcuts and release the guide on a
successful switch. Change only [late formation choices](../../site/guides/NavSteering.md#check-what-the-route-guarantees)
on a spatial direct leg. Here both remaining distances are meaningful.
A guide can still have corners ahead. A straight line to its end says
little about the travel left. Planar routes keep their ordered steps.

Repeat [R1's recipe](#reproduce-current-trips) against `3e0c0ddc` with
Chronicler `9cf9296f`, FixedMathSharp `b2cf4205`, SwiftCollections `ca432c1d`,
GridForge `11caa680` and Gravitas `0915f871`. Count earlier and later
**last arrivals** across 96 crowds. Sum accepted distance in world units
and count walkers finishing at an offset. Keep the same recheck schedule
for each pair.

| Policy | Earlier / later | Distance | Offset finishes |
| --- | ---: | ---: | ---: |
| Baseline | 0 / 0 | 89,364 | 57 |
| Probe as usual but stay guided | 28 / 47 | 88,759 | 11 |
| Defer a switch to the goal after local steering deflects the heading | 29 / 19 | 88,882 | 41 |
| Require two clear guided checks for the goal | 30 / 40 | 88,665 | 35 |
| Always prefer an existing clear slot | 17 / 41 | 90,474 | 627 |
| Avoid longer sideways or backward switches both ways | 13 / 5 | 89,292 | 96 |
| Avoid switches that more than double the trip both ways | 6 / 0 | 89,319 | 62 |
| **Avoid longer turns back for a slot, allow up to twice the distance for the goal** | **10 / 0** | **89,292** | **57** |

Skipping optional guided probes reproduced the stay-guided trips.
On the original Flow gate that saved about 7% Immediate and 6% Scheduled
cycles compared with probing and declining (two launches of three warm
trips each). That gate alone favors staying guided. Elsewhere the same
decision lost useful slots and delayed nearly half the crowds.

The selected rule gives the requested goal priority while avoiding a
large reversal. A twofold threshold in both directions missed both
[A* reversals](#late-formation-switches-after-189). At equal distance,
allow the new slot. At exactly twice the distance, allow the return
to the goal. Use the accepted foot and exact projection and distance
comparisons. Keep the existing radius preference and prove clearance
as usual. The comparison itself needs no probe or persistent state.
Preferring a slot can still spend the remaining ray budget on a second
trace after the common goal passes.

All 6,144 arrived. Twelve crowds changed trajectory. Ten finished
earlier and 86 tied. On direct steps aimed at an offset, count a
reversal when successive accepted XZ displacements have a negative
dot product. Reversals fell from 319 to 294. Final spacing can change.
Reversed Immediate Flow finished on 162 instead of 215 with six offset
finishes instead of 11. Shifted, reversed Scheduled A* at 64 rays and
zero weights finished on 187 instead of 196 and lost its only offset.
Other trips gained six. On original Scheduled A* at one ray the median
slipped from 147 to 148 even as the last arrival improved by a frame.
Use the same build on all lockstep peers.

### Check the shortcut and the cost

- **One walker.** On the [R1 open diagonal](#host-and-dimensional-controls),
  set entry cost to one in column X = 13. Compare checks every frame
  against every 1,024 frames. Switching after the column saved two
  frames on A* (49 → 47 Immediate, 60 → 58 Scheduled) and cut travel
  from 5.865 to 5.607. Flow switched but tied at 54 and 74. Without
  the cost both finished direct at 39 and 41. Both builds matched,
  including repeated vetoes and the stop without arrival.
- **Timing.** At 64 rays use separate processes for each acquisition
  mode. Pin one logical processor and alternate builds ABBA then BAAB.
  Compare median submission-through-arrival cycles over three warm trips
  per launch. Immediate changed +0.1% on original A*, −1.8% on shifted
  reversed A* and −3.1% on reversed Flow. Scheduled changed +2.8%,
  +0.7% and −0.5%. Original Scheduled A* repeated at +0.6% with five
  warm trips. Launches overlapped. Earlier arrivals are the clear gain.
  On reversed Immediate Flow, frame p99 rose from 7.51 to 9.10 ms.
  At 215 frames this samples the third slowest frame, at 162 the second.
  The second heaviest frame by cycles used 27.75 vs 27.86 million.
  Compare the same ranks alongside percentiles when trip lengths differ.
- **Storage.** No new actor or lease state. Reversed Immediate Flow
  spent 792 B more on each of warm trips two and three, then 1,608 B
  less on each of eight and nine. Compare the same pool history.
  Cold wall totals varied by 224 B within each build. The cached wall
  used 271,104 B in frames on both.
- **Replay.** All 96 Navigator and eight standalone gate traces matched
  across Windows and Ubuntu in Release and ReleaseLean. The standalone
  runs matched Navigator poses and arrival with the [same zero-step
  status distinction as R1](#host-and-dimensional-controls).

### Replay the remaining losses

Guide-to-direct switches rose from 5,314 to 5,325. All 692 losses still
matched by actor, frame, accepted foot, cursor and cause. Only 499
followed a guide. Keep the 193 direct starts separate. Both runs had
89,697 waiting frames, 729 other holds and zero stuck retries.

| Algorithm | Visibility / stride losses | Previously guided | Later waits / frames | Builds / cache hits / followers |
| --- | ---: | ---: | ---: | ---: |
| A* | 91 / 149 | 111 | 127 / 561 | 4,509 / 11 / 0 |
| Flow | 321 / 131 | 388 | 223 / 6,054 | 120 / 981 / 776 |

Start R3 and R4 with these original-layout walkers at 64 rays and
default weights. Record X and Z as raw Fixed64 at the loss. Compare
release and fresh acquisition from that foot against a bounded hold
and a hold through arrival. A moved A* start can miss the original key.

| Mode and walker | Switch frame and cursor or Flow source | Loss frame and reason | Accepted X, Z |
| --- | --- | --- | --- |
| Immediate A* 7 | 33, 1/3 | 35 stride | 39240866982, 20458470512 |
| Scheduled A* 27 | 51, 1/2 | 70 stride | 39155359395, 23236941801 |
| Immediate Flow 11 | 17, (4, 4) | 33 visibility | 23869509386, 24306249422 |
| Scheduled Flow 23 | 43, (8, 5) | 45 stride | 39304941305, 20507399039 |

Keep [#061's covering-origin control](../done/benchmark-signal-evidence.md#trb-benchmark-061---scheduled-flow-recovery-waits-behind-the-first-crowd).
On the reversed Scheduled Flow gates at Z = 5 and 6, one field instead
of eight or nine cut later waits from 2,906 and 304 frames to 153 and
12. Both builds reproduced those counts. The 100-walker A* wall matched
readiness, waits, scheduler work and checksums through frames 4,749 cold
and 1,797 cached. Neither trip waited again after adoption.

### Late formation switches after #189

Separate leaving a guide from changing the destination of an already
direct leg. A stuck retry also used to remove the walker from its group.
Keeping walkers in formation changes which offsets become eligible as
the crowd thins. On `d00883ae` plus #189, Immediate A* walker 9 was at
(15.125,5) on frame 128. The recheck on 129 replaced (16,5) with
(14.1,5.8). On 145 it turned back to (16,5). Keeping the common goal
for that one check restored the group's last arrival from 165 to 147.

Replay the [96 gate trips](#reproduce-current-trips) with the same
budgets, cadence and body checks. In [the periodic recheck](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Validation.cs),
change only a proposed switch from an active direct common goal to an
offset. Test two controls before the usual proof. First, decline a slot
with nonpositive projection onto the vector from the foot to the goal.
Then decline it only if also farther from the foot than the goal.

| 64 rays, last arrival | Before #189 | With #189 | Decline farther slots behind | Distinct endpoints with #189 → experiment |
| --- | ---: | ---: | ---: | ---: |
| Immediate A*, original | 147 | 165 | 147 | 3 → 3 |
| Immediate A*, shifted and reversed | 146 | 190 | 146 | 4 → 4 |
| Immediate Flow, reversed | 189 | 215 | 162 | 12 → 7 |
| Scheduled A*, shifted and reversed, zero weights | 196 | 196 | 187 | 2 → 1 |

The first rule lost 14 offset finishes and failed the [one-raw-unit
boundary](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs).
A slot just behind the actor can be closer. The narrower rule passed all
100 formation and spatial recovery cases. Six trips finished earlier,
90 tied and travel fell by 59 units across the suite. Offset finishes
still fell from 57 to 51. Four zero-weight replays changed even though
none triggered stuck recovery. On the original Immediate A* gate the
narrower rule saved 18 frames but left median trip cycles within 0.1%
and allocations unchanged across six measured trips per build.

Both controls stayed out of #189. [R2](#r2--decide-when-a-shortcut-earns-the-switch)
also tested the reverse decision when a walker already has a slot.
Keep [distinct placement](2026-12-24-deterministic-formation-placement-plan.md)
separate from a preference during travel.

### Flow at the gate after #186

This [64-walker gate](../done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#beside-a-vertex)
used Flow and default spatial weights on `121d7755` and `aa93e00b`.
The last column skipped periodic direct checks while guided, preserving
initial direct travel, reacquisition and every step check. That also
removed opportunities to adopt a formation slot.

The [#058 replay](../done/benchmark-signal-evidence.md#trb-benchmark-058---crowded-gate-after-earlier-guide-adoption)
separates timing from the decision to leave. On Immediate frame 17,
spreading checks over 16 slots cut direct-heading attempts from 64 to
four, but the last arrival moved from 172 to 176. Staying on the field
left eight attempts and finished on 155. Compare the decision at the
same recheck opportunities before varying cadence or lease lifetime.

| Immediate Flow | Last arrival before | After | Staying on the guide |
| --- | ---: | ---: | ---: |
| Gate at Z = 5 | 156 | 172 | 155 |
| Shift only the opening to Z = 6 | 163 | 181 | 162 |
| Assign starts in reverse order | 171 | 189 | 155 |
| Both changes | 195 | 159 | 164 |

On the first layout, walker 22 (zero-based) is heading directly for
(16, 5) but reaches (9.122, 3.848) beside the lower post. Both builds
hold on frame 30. The new check recognizes the obstruction immediately
and heads back toward (9, 4) on frame 31. The old check exhausts its
budget and starts back on frame 32. Forcing a full trace for movement
restores the original last arrival but also restores 11 budget holds.

Across all walkers the sum of first frames reaching X ≥ 10 rises from
4,769 to 5,242. They recover 193 actor-frames after crossing. Before
X = 10, walkers lose direct legs 72 times, up from 53. Guided steps
toward decreasing X rise from 222 to 370.
Keeping the field reduces those counts to 6 and 34, and cuts travel
from 1,075 to 916 units. Scheduled last arrival goes from 231 to 213
with #186 and to 211 with the field kept.

With all weights zero both builds reach X ≥ 10 on identical frames
and finish on 153. Removing formation offsets alone finishes on 170.
Checking a body diameter back toward the direct target after each
dodge finishes on 158 but slips to 214 with reversed starts. Limiting
the combined local force to the path direction's magnitude takes 304
frames. Don't tune weights or suppress all shortcuts for one gate.

### Compare shortcut policies

[TRB-Benchmark-052](../done/benchmark-signal-evidence.md#trb-benchmark-052---reuse-guide-clearance-during-movement)
found that guided and direct legs can share a current floor visibility
check. Both still need the actual stride from the accepted foot, as
[the off-line approach](../issue-tracker.md#trb-issue-183---a-walker-keeps-aiming-through-a-gatepost-after-a-simplification)
shows. Measure stride checks separately from continuation or Flow passage.

The [switch rules](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Validation.cs)
still keep a working guide while straddling a face. Direct-only orders
stay guide-free. Ranged orders bypass direct shortcuts. Preserve area
costs, media and action order. A physics veto gives no permission to
slide or pick another destination.

### Separate ownership from the active heading

Keep one movement source and at most one ticket or lease. During direct
travel `HasLineOfSightPath` stays true and `HasNavigationGuidance` false.
At R2, keeping an idle A* lease would have changed the step after a
dodge. Since #192, [both algorithms](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Motion.cs)
exclude guide constraints during direct travel. A direct departure
has its own check within one body radius of the proved origin.

Exercise both a failed visibility recheck and a refused straight stride
after any dodge retry. Resume only from the accepted pose with current
evidence. A dormant connector must not consume
[validation turns](../../../src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.Validation.cs)
or bypass reproof later. Account for slots, pins and proof bytes. Define
a deterministic release rule under pressure, including before replacement
work, and prove a waiting unrelated caller can progress.

**Decision.** Release on switch. Neither [R3](#r3--rejoin-an-a-segment-before-searching-for-a-waypoint)
nor [R4](#would-retaining-the-field-help) found a consistent benefit
under pressure. In the diagnostic that held leases until teardown, reversed Scheduled Flow rose
from 85,656 to 132,944 leased bytes. On the original layout peak slots
rose from 55 to 62 with unchanged bytes. Measure both for each lifetime.
Add a host setting only if workloads justify different choices.

## R3 — Rejoin an A* segment before searching for a waypoint

A walker pushed into a side passage can find a wall between its new
position and the corner it was approaching. **Recover on the active
guide. Release it on a switch to direct travel.** The two decisions
have different costs and different outcomes for a crowd.

### Return to the active route

- A failed straight sweep triggers recovery. Continue ordinary steering
  after a successful dodge, a clip or a physical veto alone.
  Preserve [#183's gatepost correction](../done/issue-evidence.md#trb-issue-183---rejoining-a-simplified-leg)
  for a short sideways return to an axial final leg. Within one diameter
  the walker can check each stride without retracing the entire leg.
- For a bend, a larger displacement or a failed short correction,
  [search from the accepted foot](../../../src/Trailblazer/Pathing/Search/Guide/TrailblazerGuideService.Recovery.cs).
  Prefer the next contiguous ordinary leg only with positive progress
  beyond the bend. On each eligible level Solid leg try the nearest
  interior point, one distinct point a radius ahead on a miss, then the
  exact endpoint. If the successor fails, return to the current leg.
  This bounds the search to two legs and permits necessary backtracking.
- During a search, check the approach and the way out of an interior join. Require
  neutral directed motion, the same map and matching addresses at the
  join, and the exact downstream address. A transition ends the window.
  Share one query budget and graph snapshot across the attempt. Recheck
  freshness before use. Keep the lease cost and shared payload intact.
- [Steering](../../../src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Motion.cs)
  reserves a Scheduled validation turn on refusal when the sampled foot
  already needs a search. Repeat from the actual foot. Waiting suspends
  stuck checks. A proposal cannot advance the cursor. Confirm the join
  on a later accepted sample before passing the bend. A valid miss or
  budget exhaustion defers fresh work. Leave an unsupported body to the
  host. Preserve the exact moved-origin connector even on a mode change.

### Replay the displaced walker

Use [AStarReturnTests](../../../tests/Trailblazer.Tests/Navigation/Steering/AStarReturnTests.cs)
for standalone and Navigator acceptance, clips, refusal, a costly cell,
point bodies, seams, shared cursors and work limits. The point-body
fallback fits 22 intervals. Retrying the same projection took 28.
[SpatialRecoveryTests](../../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
covers both shoulders, sub-epsilon clearance and the larger Scheduled
push that otherwise delayed walker 28 at the one-ray gate by one frame.
The final [gate matrix](#reproduce-current-trips) matched all 96 R2
Navigator trips and eight standalone controls by pose and status hash
on Windows and Ubuntu in both profiles. Use the bend fixture to exercise
the new behavior directly.

For the one-way control, use a point footprint and three Solid cells at
X = 2, 3, 4 and Z = 2. Charge one extra unit for entering the middle
cell. An eastbound connection from X = 2 to the face at 3.5 can use the
middle cell as a clearance witness. The exact waypoint check succeeded
eastbound and required local recovery westbound.

Two disposable checks extended the bend fixture. Aborting the first
Navigator return left the walker in the bay and the next sample could
still merge. Replacing the floor before that sample with just the bay
column (X = 9, Z = 6 through 10) cleared the approach without movement
or false arrival in both modes and through both public entry points.

For the timing control, use the R1 22 × 12 floor at 32 Hz, steering only,
⅜ radius, ⅛ stride and arrival radius, 64 rays and braking power 65,536.
Open Z = 2 from X = 2 through 8, X = 8 throughout, and X = 9 from Z = 6.
Go from (2,2) to (8,10). Accept (9,5 15/16) on the first guided step.
The old waypoint (8,2) is blocked. The new join is (8,5 15/16).
For the straight control use the original Z = 5 opening from (5,5) to
(16,5) and accept (9 1/16,5½) on moving frame 33.

| Trip | `d4c4ecbd` | Rejoin | Reissue from the displaced foot |
| --- | ---: | ---: | ---: |
| Bend, Immediate | Still blocked at 130 | 43 | 40 |
| Bend, Scheduled | Still blocked at 130 | 64 | 84 |
| Gatepost, Immediate | 94 | 94 | 96 |
| Gatepost, Scheduled | 115 | 115 | 144 |

Reissue once after the refusal with a warmed exact origin. The Immediate
bend hit took a shorter path. Scheduled reissue added 23 waiting frames
at the bend and 27 at the gatepost, plus 360 B per trip. An arbitrary
push need not hit a cached origin. Keep one behavior for both modes.

On Windows .NET 10 Release, pin the R1 host to logical CPU 4 and
alternate builds in ABBA then BAAB order. Take the median of launch
medians, five warmups and 40 trips each. Include order submission
through the last accepted frame. Retracing the full final leg on each
correction originally cost 48–51% extra cycles per gatepost trip.
The short correction brought that down to about 3% extra during
moving frames 35–39 alone. Comparing lateral overlap on one axis
instead of squaring a 3D distance reduced that cost further.

| Gatepost, two eight-launch comparisons | Immediate | Scheduled |
| --- | ---: | ---: |
| Five-frame window, first run | +1.0% | −1.1% |
| Five-frame window, final build | 100,260 → 102,420 cycles | 101,520 → 103,320 cycles |
| Complete trip, final build | 2.578 → 2.532 million cycles | 2.797 → 2.767 million cycles |

Keep the checks. The extra work during a push is small. Unpushed
controls also ran 3–4% faster, so the whole-trip numbers do not
establish a general speedup. Both corrections allocated 0 B. Trip
allocations stayed at 0 B Immediate and 432 B Scheduled, including
the ticket.

The [Gas guide failure](../issue-tracker.md#trb-issue-191---a-third-gas-cell-makes-a-static-a-guide-stale)
also reproduced on the baseline. The fix lets search reject an obstructed
diagonal before adoption. Walking recovery still applies only to Solid.

### Keep release on shortcut

Replay [the R2 losses](#replay-the-remaining-losses) over 72 A* crowds.
Of 111 losses with a previous guide, 102 occurred within five frames of
the switch and all within 53. Six had no reachable waypoint among the
current and three successors. Only 22 offered a nearer waypoint.
Two neutral traces found 106 interior joins, 104 at the projection and
two a radius ahead. Only 40 were closer to the goal. A legal join alone
says little about how soon the whole group will finish.

| Experimental hold and return | Builds saved | Wait frames saved | Change in reversals | Crowds earlier / later | Worst delay |
| --- | ---: | ---: | ---: | ---: | ---: |
| Through arrival, waypoint only | 92 | 103 | +83 | 12 / 7 | 3 |
| Through arrival, current segment first | 99 | 106 | +85 | 11 / 18 | 15 |
| Five frames, passed bend first | 92 | 89 | −5 | 12 / 18 | 15 |
| Five frames, prefer a radius ahead | 89 | 80 | −119 | 8 / 19 | 5 |

The last variant covered the 39 affected crowds. These disposable probes
gave reuse an advantage by omitting fair Scheduled revalidation and
retained proof charges. Even a passive five-frame hold raised the sum of
end-of-frame lease counts from 381,176 to 401,149. Holding through arrival
raised it to 540,045. Per-trip peaks grew by up to one slot and 2,448 B
or three slots and 6,224 B respectively. Passive holds matched all 72
movement hashes.

Immediate walker 7 on frame 35 could join the next segment at
(9.13648,5) in 24 probes. That finished on 118 instead of 116. Joining a
radius ahead at (9.51148,5) in 26 probes reduced travel from 9.486 to
7.789 and finished on 99, yet the last walker arrived two frames later.
Scheduled walker 27 could join at (9.11657,5) in 21 probes and finish
on 144 instead of 145. Keep Flow's shared-field economics separate in R4.

## R4 — Resume Flow and prove planar recovery

**Decision.** Recover on an active guide. Continue releasing on a
shortcut. An old field can often serve the displaced walker, but
holding it longer did not reliably improve the crowd's journey.

### One Flow recovery attempt

Replay the original R1 gate on `f278f507` with the pinned siblings, 64
walkers, 32 Hz, default forces and 64 rays. In an isolated replay retain
the old cursor on switch. At the accepted foot on the frame after loss,
compare one sample against fresh entry on that field and ordinary
acquisition. Keep the probes separate from the movement replay.

| Old cursor | Immediate | Scheduled |
| --- | ---: | ---: |
| Before | 11/65 | 13/61 |
| With anchor return | 65/65 | 61/61 |

All 102 refusals had located a covered cell. The body straddled a
different opening from the selected passage. The sampler had spent
its only recovery attempt locating that cell and declined to check
its anchor. It now tests the selected passage first, then finishes
that attempt with a swept return to the same cell's anchor. No second
lookup for a replacement cell, extra allowance or larger field is needed.

All 126 matched fresh entry on source, heading, target and rejoin
state. Windows and Linux agreed on all 25,188 rows of the instrumented
replay in both profiles. All 125 ordinary checkouts agreed on source, passage and
target. Scheduled actor 21 returned to direct travel on frame 78
before checkout. Of the original failures, 24 Immediate and 13
Scheduled checkouts used the same immutable payload.

Read charges in order of node lookups, leg scans, rebases, portals,
prisms, trace intervals and recovery attempts. The 102 had median
charges of `40/6/1/2/12/0/1` on refusal, `64/6/1/2/15/2/1` on return
and `56/3/1/1/13/2/1` on fresh entry, excluding checkout. Peak counts
of `67/8/1/2/15/2/1` fit the `128/128/8/32/32/32/1` allowance.

| Walker and sample frame | Old passage → new passage | Old return | Fresh entry | Ordinary entry |
| --- | --- | --- | --- | --- |
| Immediate 11, 34 | (4,4)–(4,5) → (6,6)–(6,5) | 66/5/1/2/15/2/1 | 58/2/1/1/13/2/1 | 56/2/1/1/13/2/1 on 34 |
| Scheduled 23, 46 | (8,5)–(9,5) → (9,5)–(10,5) | 65/8/1/2/15/2/1 | 57/4/1/1/13/2/1 | 59/4/1/1/13/2/1 on 54 |

Each rejoin aimed at the new passage's source. Ordinary checkout
selected a different payload in both examples.

The permission ends at an authored crossing or a reached anchor.
Proposed steps cannot rebase. Failed proofs preserve the cursor. Repeated
pushes can revisit more cells than the field contains, so a sample
ordinal cannot be bounded by the node count. See the
[shared lease and work limits](../../../tests/Trailblazer.Tests/Navigation/Steering/SpatialRecoveryTests.cs)
and [standalone and integrated replay](../../../tests/Trailblazer.Tests/Navigation/Steering/StandaloneNavSteering.Tests.cs).
Keep explicit witnesses, one-way travel, transitions, unsupported
feet, exhausted work and scheduled adoption under their existing rules.

### Would retaining the field help?

With countdown rechecks, reactivate on loss plus one frame without
rearming the clock. Across four default-weight 64-ray layouts Immediate
arrival was unchanged. On the original gate its peak leased slots rose
from 56 to 61 and 63 respectively. Scheduled last arrivals follow.

| Lifetime | Z5 | Reverse Z5 | Z6 | Reverse Z6 |
| --- | ---: | ---: | ---: | ---: |
| Release at switch | 218 | 344 | 179 | 390 |
| Hold five frames | 232 | 344 | 208 | 392 |
| Hold through arrival | 226 | 369 | 182 | 387 |

On reversed Z5, holding through arrival reduced waits from 6,690 to
4,750 but used 119,384 peak leased bytes instead of 85,656 and finished
25 frames later. Neither longer lifetime ships.

### The top-down corner

Repeat the R1 public standalone and Navigator control trips on both
algorithms and acquisition modes. Of 40 top-down and 20 side-view
trips, only the two Immediate deflections with lookahead changed.
At (⅞,¼), steering kept the source at (1,0) and proved a quarter step
and its continuation toward (1,1). This shortened travel from 2.559
to 2.040 units and arrival from frame 11 to 9. Scheduled still took
11. Each pair agreed on proposals, accepted poses, cursor and occupancy.
Each trip used one lease and released all requests and leases.
The 60 traces matched across Windows and Linux in both Release and
ReleaseLean.

The [corner tests](../../../tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Steering.cs)
require a prior deflection and progress toward a same-map ordinary
center. A failed forward sweep can retry the original center at the
chosen speed within the remaining budget. Aborts and vetoes cannot
retire that center. A side-view stage still requires its authored
support and a volume step still requires its own sweep. Reissue from
a valid pose on `InvalidStart`. Neither can use this Solid shortcut.

### Cost of a usable heading

On Windows x64 .NET 10 Release, compare `f278f507` and R4 using
the same pinned siblings. Alternate six paired launches on logical
CPU 4 with tiering off. Warm each case for half a batch, then take
the median of seven batches per launch and the median across launches.
Use current-thread cycles and allocated bytes. Treat small changes
as noise, especially with other work on this machine.

| Warm case | Before | R4 | Bytes per operation |
| --- | ---: | ---: | ---: |
| Flow, ordinary sample | 2,061 | 2,042 | 0 |
| Flow, push and reset, stop at first result | 17,528 | 50,521 | 0 |
| Flow, push and reset, require the same rejoin target | 95,615 | 50,668 | 0 |
| Top-down A*, clear trip without preview | 458,422 | 458,510 | 3,264 → 3,240 |
| Top-down A*, clear trip with preview | 450,442 | 450,375 | 3,264 → 3,240 |
| Top-down A*, pushed trip with preview | 540,389 | 509,461 | 3,264 → 3,240 |

Use the open x=2 lane from `FlowCanReturnToTheRebasedAnchorWithinOneAttempt`.
Repeat 1,500 ordinary samples, 600 push/reset pairs or 300 pairs with
success required. In each pair sample the push, then the original foot
on the original lease. A refusal alone is cheap and supplies no movement.
For the matched result, on refusal request a warm field from the pushed
foot, sample once, verify the target and dispose that checkout before
resetting. The original lease remains live in both cases.

Run 250 standalone corner trips per batch including construction,
admission and disposal. In a separate 1,500-frame motorless Navigator
control, veto each requested step. Warm frames allocated 0 B with and
without preview. The first implementation split normal and recovery
proofs and raised warm frame cost. Reusing the existing bend proof
removed that signal. R5 should check full crowds before generalizing
these single-actor measurements.

## R5 — Verify the whole journey and cost

**Complete.** A last-arrival check alone missed three unnecessary searches.
Keep releasing a lease on a shortcut. When a walker still has its guide,
check whether it can line up with the route before asking for a new one.

### Three walkers beside the wall

Run the [100-walker wall](#reproduce-current-trips) twice per process.
On the cached trip R3 (`06720ea6`) introduced three late builds. They
survived through R4 (`ca458288`). Walker 67 stopped at XZ (49.2743,
94.6244) on frame 984 beside the post at (49.5, 94.5). Its projection
clamped to the start of the leg from (49.5, 95) to (50, 95). The diagonal
clipped the post. Walkers 53 and 78 hit the same problem on 1011 and 1041.

After the waypoint fails, try a short diagonal toward the leg start.
Use two FixedMathSharp midpoints to take a quarter of that distance
and require an interior point on both axes. If a body is already flush
with the post, only a sideways approach may clear it. Limit both options
to level ordinary Solid legs along X or Z within one body diameter of
the start on each axis. Check the approach and continuation together,
including the exact cell at the join. Equal coordinates can straddle
different surfaces. Stop on exhausted work and advance only on acceptance.

[Both axes](../../../tests/Trailblazer.Tests/Navigation/Steering/AStarReturnTests.cs)
failed before the fix. Try a clipped step, a tangent body, a walker
level with the start, one trace interval short and midpoint ties that
round to either endpoint.

| Cached wall, second trip | Late builds | Waiting actor-frames | Frame allocations | Of which occupancy |
| --- | ---: | ---: | ---: | ---: |
| R1 start `543728bb` | 1 | 10,223 | 137,136 B | 69,336 B |
| Before R2 `3e0c0ddc` | 0 | 10,200 | 134,464 B | 74,600 B |
| Before R5 | 3 | 10,260 | 173,696 B | 61,704 B |
| R5 | 0 | 10,200 | 135,848 B | 75,984 B |

All four finished on frame 1,797. R5 served 100 cache hits and removed
8,286 node expansions, 34,332 edge evaluations and 192 simplification rays.
Occupancy grew by 14,280 B compared with R4. The remaining work saved
52,128 B for a net reduction of 37,848 B. The first cached trip used
294,960–295,408 B before and 244,328 B after. Setup stayed at 94,131,008 B.
The cold trip matched R4's frame checksums and work counters with 100
builds, last readiness at 3,290 and arrival at 4,749.

### How much walkers turned

Measure successive nonzero accepted XZ steps through the finish, carrying
the previous heading across holds. Count from frame 985, the first
recovery. A zigzag here means two consecutive turns over 30° each,
one left and one right. Compute angles offline. Use identical orders
for all variants and check the first turn after each refusal separately.

| Approach | First turns, walkers 67 / 53 / 78 | Turns over 90° | Zigzags | Median arrival |
| --- | ---: | ---: | ---: | ---: |
| R4, fresh route | 140° / 159° / 144° | 380 | 2,577 | 1,556 |
| Sideways only | 104° / 116° / 109° | 441 | 2,713 | 1,552 |
| Halfway toward the start | 73° / 85° / 76° | 466 | 2,917 | 1,555 |
| Quarter of the way | 73° / 85° / 76° | 339 | 2,193 | 1,544 |

The shorter approach left more room for the next turn. The halfway approach
gave the same initial headings but different accepted distances. A
sideways step alone saved more occupancy storage but increased zigzags.
Trying it before the waypoint could divert a clear approach.

Walkers 67, 53 and 78 finished 23, 70 and 26 frames earlier. Across the
crowd 44 finished earlier, 38 tied and 18 finished later by up to 24
frames. The p95 and p99 arrivals held at 1,708 and 1,760. Total distance
fell from 17,038 to 17,002 units.

The first recovery turn also softened at 80 and 99 walkers. The rest
of the crowd can still change course. With 99 walkers and trip frames
from 916 onward, turns over 90° rose from 587 to 622 and zigzags from
3,528 to 3,601. The median and last arrival stayed at 1,538 and 1,797.
[TRB-Issue-192](../done/issue-evidence.md#trb-issue-192---spatial-avoidance-repeatedly-turns-away-and-snaps-back)
addresses the separate straight/dodge alternation on open ground.
Use its later wall and gate results when comparing recovery changes.

### What changed across the gates

Repeat the [gate matrix](#reproduce-current-trips) with the same pinned
siblings from `ca458288`. Check every accepted sweep against the posts. All 6,144 orders
arrived. The 96 crowds, 16 one- and two-walker controls and two
crowds with an extra covering request gave matching position checksums,
arrival frames and work counters on Windows and Linux in both profiles.
The R5 fallback changed none of those 114 paths.

| 96 crowds | Stuck retries | Direct losses | Waiting / other holds | Distance | Reversals |
| --- | ---: | ---: | ---: | ---: | ---: |
| R1 start | 354 | 844 | 90,244 / 1,006 | 89,431 | 23,288 |
| Before R2 | 0 | 692 | 89,697 / 729 | 89,364 | 23,308 |
| R5 | 0 | 692 | 89,697 / 729 | 89,292 | 23,267 |

Count a reversal when successive nonzero accepted moves have a negative
dot product. [#189](../issue-tracker.md#trb-issue-189---spatial-turns-trigger-stuck-recovery-during-progress) removed the false retries.
Compared with pre-R2, ten crowds finished sooner and 86 tied. Their
position checksums already matched R5 at `d4c4ecbd`. Against R1, 26
finished sooner, 59 tied and 11 finished up to five frames later.
Compare the final accepted foot with the requested goal. There were
57 off-center finishes. Counting the previous approach target would
give 61 because four walkers still finished at the center.
[Placement](2026-12-24-deterministic-formation-placement-plan.md)
still owns distinct destinations.

Each revision started 4,629 searches. R5 had 992 cache hits and 776 follower
checkouts. First movement ranged from frame 1 to 26, lower median arrival
from 105 to 248 and last arrival from 145 to 396. The longest stationary
stretch was 187 frames. Peak leased and cached bytes across trips stayed
at 152,192 and 158,064. At 64 rays, one and two walkers finished on
75/85 with Immediate A* and 77/87 with Scheduled. Flow took 81/98 and
96/113 respectively.

In a separate trace, count successful samples, including repeat checks
of the same correction. A* used 22 local projections and 382 segment
returns with no waypoint fallback. Flow supplied 1,037 rejoin samples.
The [shared-payload control](../done/benchmark-signal-evidence.md#shared-payload-control)
matched fresh floor checks across 109,478 trace lines including poses,
targets and charges. From a shared start, each 64-walker run finished
on 145 with 9,216 motion checks, one build and 63 hits. Peak lease bytes
were 2,784 for unsimplified A*, 880 at 64 rays and 18,728 for Flow.
Hold the second of two walkers for five frames, push it ⅛ along Z on
frame six and optionally replace the map without (6, 2) on frame 22.
Last arrivals with and without replacement were 153/153, 163/162 and
150/150 respectively. No new proof lives on a lease.

### Capacity and ownership

Repeat [the large orders](../done/2026-12-26-deterministic-path-simplification-and-corridor-optimization-plan.md#more-orders-than-slots)
with four rays. Compare the R5 pool with 1,000 places, 128 endpoint
credits and 1,024 edges per frame. With leases held, R5 defaults
admitted eight. [Current defaults](../../site/guides/Pathing.md#sizing-a-crowd)
separate readers from tickets. With room for all callers, Scheduled
checkout finished on
40/79 for 500/1,000 shared orders even on repeat. Distinct orders went
from 359/717 cold to 63/125 on repeat. At 1,000, repeat checkout allocated
360,000 B Scheduled and 0 B Immediate. Cold Scheduled allocated 533,032 B
shared or 1,937,616 B distinct. The sized scene used 17,989,792 B to set up,
compared with 18,006,384 B at R1. Measure travel separately with
standalone steering, no avoidance or physics.

| Scheduled travel | First / median / last, cold | First / median / last, repeat |
| --- | --- | --- |
| 500 shared | 10 / 112 / 132 | 10 / 112 / 132 |
| 500 distinct | 3 / 278.5 / 504 | 3 / 108 / 166 |
| 1,000 shared | 18 / 140 / 180 | 18 / 140 / 180 |
| 1,000 distinct | 3 / 483.5 / 912 | 3 / 143 / 239 |

The longest distinct wait at 1,000 fell from 821 to 141 frames. Repeat
travel allocated 432,000 B shared or 504,632 B distinct. Immediate started
on frame one with zero repeat frame bytes. Last arrivals were 83 shared
and 105/106 distinct. All 16 travel checksums matched both baselines. At 1,000,
creating the steering sessions uses 24,000 B more than at R1 for the
accepted velocity retained since #189.

- The [existing session cases](../../../tests/Trailblazer.Tests/Navigation/Steering/NavSteeringAcquisitionTests.cs)
  cover pauses, mode changes, replacement, manual input, arrival and reset.
- [One operation and one lease](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
  suffice for a queued caller after a shortcut. Stopping the first walker
  leaves the unclaimed result in charge of that slot until disposal.
- [Gravitas](../../../tests/Trailblazer.Gravitas.Tests/GravitasNavigator3D.Detour.Tests.cs)
  vetoed a step on a real direct shortcut and on the ranged guide under
  the shared resolve barrier. The standalone and integrated hosts agreed.
- [Checkpoint tests](../../../tests/Trailblazer.Tests/Navigation/Navigator/RouteCheckpointTests.cs)
  cover the shortcut and A* and Flow returns in both modes. Rejected
  JSON or MemoryPack loads matched uninterrupted travel. Two successful
  loads reacquired independently and agreed through one arrival. No
  schema change or extra retained state.

### What the frames cost

Windows x64 .NET 10 Release, pinned sources, tiering off. Keep tracing
out of timings. On one logical CPU alternate builds and reverse case
order for six passes. Discard the first two and report the median of the
remaining four. Include order submission in trip cycles. Time each
frame from world simulation through the late step.

| Original gate, 64 walkers | Trip cycles (millions), R1 / pre-R2 / R4 / R5 | R5 frame p95 / p99 / worst (ms) |
| --- | ---: | ---: |
| Immediate A* 0 | 932 / 872 / 881 / 891 | 4.17 / 6.30 / 14.65 |
| Scheduled A* 0 | 936 / 898 / 906 / 899 | 2.64 / 3.82 / 5.34 |
| Immediate A* 1 | 905 / 907 / 923 / 928 | 4.32 / 7.05 / 19.96 |
| Scheduled A* 1 | 934 / 940 / 945 / 965 | 3.08 / 4.77 / 8.34 |
| Immediate A* 64 | 1,082 / 1,096 / 1,092 / 1,087 | 4.26 / 10.85 / 45.59 |
| Scheduled A* 64 | 1,143 / 1,132 / 1,133 / 1,144 | 3.67 / 4.72 / 5.17 |
| Immediate Flow | 1,006 / 1,037 / 1,038 / 1,018 | 4.52 / 8.51 / 14.65 |
| Scheduled Flow | 1,094 / 1,104 / 1,134 / 1,118 | 3.64 / 6.44 / 16.62 |

Small differences on unchanged paths varied between launches. No general
gate speedup follows from R5. Immediate search can still dominate one
frame. Scheduled spreads that work.

On the wall, alternate R4 and R5 in two launches per build and scenario.
Take the second trip per process and average the two samples. First
movement / median arrival / last arrival was 36 / 3,096 / 4,749 cold
and 4 / 1,544 / 1,797 cached on R5.

| Wall | Trip cycles (billions), R4 → R5 | Frame p95 / p99 / worst (ms), R4 → R5 |
| --- | ---: | ---: |
| Cold | 34.32 → 32.53 | 5.88 / 12.07 / 74.71 → 3.72 / 5.55 / 16.89 |
| Cached | 18.28 → 17.65 | 5.62 / 7.26 / 23.60 → 4.95 / 6.13 / 17.71 |

Even the unchanged cold trip varied more than the cached cycle difference.
Use the saved searches and allocation counts as the evidence for this fix.

[Scheduling one covering request first](../done/benchmark-signal-evidence.md#what-the-crowd-costs)
on reversed Flow reduced builds from 8 and 9 to one. Z5 and Z6 respectively
waited 6,690 → 1,836 and 4,969 → 1,703 actor-frames. The first step moved
from 19/18 to 25, but last arrival improved from 344/390 to 208/185.
Peak movers rose from 52/49 to 64. World simulation fell from 131/136
to 45/34 million cycles while preparation and commit rose from 859/830
to 1,039/970 million. Whole trips rose from 992/968 to 1,085/1,005 million.
Leave this pacing choice with the host.

- [Step clearance](../benchmark-signal-hardening-backlog.md#trb-benchmark-047---reuse-spatial-step-clearance)
  still requires a current sweep. Force 64 Flow walkers along X by ⅛ per
  frame. Against `f278f507`, R4 supplied 210 more successful proposals
  across 896 samples on frames 3–16. Those frames cost 10.5% more cycles
  with default weights and 16.7% more with zero weights. The extra work
  bought movement where the old result required recovery. Compare the
  [same successful target](#cost-of-a-usable-heading) before changing it.
- [Direct checks](../benchmark-signal-hardening-backlog.md#trb-benchmark-049---repeated-spatial-direct-checks)
  on the short and long lanes showed no consistent slowdown. Warm vetoes
  allocated 0 B. Keep the existing reopening criteria for both controls.

## R6 — Repair a popular route after publication

**Decision, 2026-12-30.** Request a fresh result on demand. Let compatible
Scheduled Flow orders share the rebuild. Keep no extra route, field or
search state for repair. A legal A* detour can lose a tie, and the small
gate already needs only one Flow build. [Large fields](#when-flow-repair-helped)
deserve a separate trial. We did fix [a side-view stop](#recover-from-accepted-support)
that rebuilding alone could not solve.

### What needs rebuilding

Repeat [the shared rebuild](../done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#shared-rebuild-after-publication)
on `48e7fe91` with its pinned sources, Windows x64, .NET 10 Release. Close
the short gate with an overlay. Compare cold orders with the same orders
after warming the cache and either releasing the old leases or holding
them through replacement. Across 192 cases (6,336 walkers) a second run
matched every row. Within a case, committed movement and step counts
matched across all three ownership choices.

All 64 exact leases went stale. Half of the walkers were past the gate.
They could walk directly but still queued behind the earlier orders.
The [M6 table](../done/2026-12-29-deterministic-multi-origin-guide-acquisition-plan.md#shared-rebuild-after-publication)
reproduced exactly. The target to beat is 32 A* builds or **one** Flow
field with 31 followers. The field let the first walkers leave on frames
12–13 and the direct walkers on 13–14. A radius of ¼ raised endpoint
candidates from 64 to 640. Flow still built once but the last start moved
to frame 32. Publishing on a separate map left exact spatial leases
usable but invalidated the regional world stamp.

Keep the [cache controls](../done/2026-12-28-deterministic-guide-cache-lifecycle-and-reuse-plan.md#after-publication).
A direct Immediate request can report `Stale` on its first lookup.
Scheduled can treat the invalid entry as a miss. Holding stale leases
raised peak Flow charges from 10,312 to 30,096 B and A* from 90,880 to
182,424 B. With one slot, hold the stale field until frame 30 in the two-walker
test. The first Immediate lookup returned `Stale`. The blocked walker
moved on 30 in Immediate and 40 in Scheduled after 28 capacity responses
in each.

With no new request, R6 adds no work or storage on publication, idle
frames, eviction or cancellation. [Scheduling tests](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationGuideSchedulingTests.cs)
cover invalidation during work and before transfer. No old cursor,
instruction or proof crosses into a replacement.

### Why a local A* patch lost

Use a rectangular Solid map of width 12, 24 or 48 and depth 12. Start
at (2,5), end at (width − 2,5), Y = −½, radius ¼ and height 1. Disable
transitions, caching and simplification. In the middle column, leave
Z = 5 and 11 open. Close the first opening, seal both, reopen, or remove
a toll of 30. Also test a fork at 3 and 7, a single lane with a three-cell
bypass at 6, an isolated closure or unit toll on an open floor, an
off-axis end at 8 and a separate map edit.

For each offset 1, 2, 3, 4, 8 and 16, take the last old point at or
left of the middle minus that offset and the first at or right of the
middle plus it. Skip endpoints. On the new graph run `RequestGuide`
between those anchors and separately prove both outer legs. Require
the original prefix and suffix positions. Compare the joined positions
and summed fixed-point cost with a fresh end-to-end search.

| Result | Candidates |
| --- | ---: |
| Same cost and positions | 45 |
| Same cost, different route | 42 |
| More expensive | 33 |
| Outer leg changed | 6 |

On the 12-wide closure, offset two spent 78 expansions and 319 edges
against 93 and 378. Both cost 20, yet they chose different exits.
Reopening cost 12 via the old anchors versus 8 fresh. The [dense and
sparse ring test](../../../tests/Trailblazer.Tests/Pathing/Graph/NavigationPublicGuideMatrixTests.cs)
keeps the equal-cost case for both algorithms. Reopening restores the
original A* addresses and Flow heading even when the detour remains legal.

All 27 reachable queries succeeded at their exact node and edge limits.
Removing one of either gave 54 `BudgetExceeded` results. A speculative
patch cannot spend those credits and still promise a fallback. With
64 simplification rays the original short crossing retained just two
points (768 B versus 17 points and 1,608 B). There were no interior
anchors. No candidate advanced to testing general seams, swept joins
or action replacement.

Even supplying the optimal cost for free and skipping queue insertions
above it saved **zero expansions, edges or lookup probes** in all 27
cases. Keeping equal scores matters for ties. On the 48-wide open
floor with one closure, pushes fell from 225 to 135 and heap comparisons
from 1,603 to 963. At width 96 that shortcut saved about 29 µs, less
than the 45 µs middle search alone. On the 96-wide gate the ideal bound
took 2,326 µs versus 2,271 µs.

For the three actual searches at offset two on that gate, median time
fell from 2,276 to 581 µs but the tie was wrong and allocations grew
from 13,656 to 15,824 B. The single lane matched the answer and cost
226 → 242 µs and 11,640 → 13,752 B. These are acquisition totals before
joining, copying or publishing a combined result. Four launches alternated
order with tiering and concurrent GC off, dropping two warmups per launch
(40 pairs for patches and 48 for the bound per case).

### When Flow repair helped

A changed cell can alter predecessors throughout the field. On a square
Solid floor use start (1,2), goal (width − 2, Z), radius ¼, Z = 5 or 21
for widths 12 and 44. The central wall opens at Z and at the last row.
Close the first opening, reopen it, suppress (3, width − 3) off to the
side or suppress (width − 3, Z) beside the goal.

In a disposable one-map prototype, rebind old rows in increasing cost
order. Drop changed 64-slot pages, their neighboring cells and rows whose
chosen exit no longer has a proved target. Seed the remaining boundary
and goal. Use the reverse edge enumerators to integrate again through
the entire final cost layer. Rebuild sorted lookups and dependencies.
The optimistic control knew exactly which cell changed. The published
page evidence alone cannot give that precision.

| Edit | Fresh → page repair expansions | Fresh → page repair edges | Median µs fresh / page / known cell |
| --- | ---: | ---: | ---: |
| 12² gate | 127 → 127 | 2,502 → 2,502 | 972 / 1,012 / 732 |
| 12² side | 117 → 57 | 2,312 → 1,150 | 909 / 538 / 299 |
| 12² near goal | 119 → 119 | 2,344 → 2,344 | 923 / 956 / 937 |
| 44² gate | 1,887 → 1,107 | 43,014 → 24,739 | 17,298 / 11,291 / 10,564 |
| 44² side | 1,877 → 265 | 42,824 → 5,707 | 17,262 / 4,630 / 2,383 |
| 44² near goal | 1,879 → 1,879 | 42,856 → 42,856 | 17,285 / 17,901 / 17,606 |

Rotate the three builds after three warmups on one logical processor,
tiering and concurrent GC off. Two launches gave 42 samples per small
case and 18 per large one. Time admission through immutable payload
construction, excluding map publication, scheduling and motion. Measure
whole frames separately. The 44² scratch used 129,928 B in
addition to the old 144,896 B field. It indexed the full map. A sparse
world needs a bounded alternative.

On the 12² gate, 118 rows became 127. Ten appeared and one disappeared.
Among retained addresses, 54 costs and 32 target choices changed. One
more exit changed only its ordinal. The fresh query succeeded with
127 nodes, 2,502 edges and 2,821 lookup probes. Taking one from any
limit returned `BudgetExceeded`. A version that rechecked old exits
used 2,621 edges. A failed speculation could exhaust a successful
request even on this small map.

For the sparse check use rectangular, pointy and flat hex grids of
widths 12 and 24, cost margins 0 and 100. Include a corner edit, toll,
discount and sealed wall. The 84 reachable cases matched fresh costs,
goals, exits, ordinals, sorted lookups, first excluded cost and stamps.
Twelve seals returned `NoPath`. Both 12-wide hex gates still needed
127 expansions and 4,664 edges.

### What a shared Flow rebuild costs

[#072](../benchmark-signal-hardening-backlog.md#trb-benchmark-072---large-flow-fields-after-publication)
keeps fresh acquisition. Native edges carry a direction and read the
portal from the current map. Empty connection rows require no lookahead.
An established exit already proves its source page and component for
this search. Goal seeds still need that check. Orders without transitions
skip counting and replay. A lone reader now gets the same metered check
for sorted rows as a cohort when the budget can also fund both sorts.

Repeat the four edits above against `e9ad1c26` on Windows x64, .NET 10
Release, CPU 6, tiering and concurrent GC off. Use default scheduling,
zero extra cost, 4M lookups, 4,096 nodes and 500,000 edges. Release the
old lease, publish, then submit identical orders together. Measure from
submission through transfer, including both world steps. Reverse case
order each round and run baseline, candidate, candidate, baseline.
Discard round zero. Medians below cover eight trips per build. Time the
preceding [overlay publication](../benchmark-signal-hardening-backlog.md#trb-benchmark-074---publishing-one-cell-on-a-large-solid-floor)
separately. Its worst frame on closure fell from 9.60 to 6.67 ms.

| 44 × 44 edit | One reader, ms | 32 readers, ms | 32 readers, cycles saved | Last transfer frame, 32 |
| --- | ---: | ---: | ---: | ---: |
| Close | 17.52 → 12.01 | 17.59 → 12.57 | 28.5% | 188 |
| Reopen | 17.68 → 11.87 | 17.95 → 12.46 | 30.5% | 187 |
| Side | 17.43 → 11.90 | 17.59 → 12.50 | 28.9% | 187 |
| Near goal | 17.55 → 11.86 | 17.51 → 12.57 | 28.3% | 187 |

All 32 shared one build and 31 follower transfers. Across the 12 × 12
edits the 32-reader median fell from 1.15 to 0.86 ms. On the large closure,
one ticket took 36,397 instead of 71,341 probes and 187 instead of 206
frames. The shared search already skipped those passes. Its 43,014
edge evaluations alone need at least 169 frames at 256 per frame.
Allocation held at 146,312 B for one and 160,448 B for 32. Holding the stale field
raised peak leased plus reserved bytes from 360,896 to 505,792.
Cancellation on frame 30 drained the search and its reservations.
With no requests, 256 frames caused no rebuild. Across 80 cases, Release
and Lean matched field contents, charges, delivery frames and allocations
for both target assemblies hosted on .NET 10.

Run the same orders through motor and steering at 32 Hz, speed four,
zero local weights, with old leases held and released. Twelve measured
trips per edit and crowd size matched moving X/Z hashes and passed
every gate-crossing check.
On closure one walker first moved on frame 189 instead of 208 and
arrived on 928 instead of 947. With 32 walkers both builds started on
189–190 and finished on 929. Full trip p99 fell from 446 to 434 µs and
the median worst frame from 674 to 648 µs. Across 144 smaller publication
controls, 12 Scheduled regional Flow trips finished one or two frames
earlier. The rest tied.

The largest near-goal frame came well after transfer, on frame 348.
At 32 walkers, acquisition peaked around 0.5 ms but movement peaked at
4.42 → 4.29 ms. In a separate four-trip control, spreading the 16-frame
rechecks by actor index cut that movement peak from 4.18 to 0.68 ms.
Both finished on 685. On closure the same change delayed the last
arrival from 929 to 1,022 in both builds. Keep phasing opt-in.
[#073](../benchmark-signal-hardening-backlog.md#trb-benchmark-073---separate-periodic-checks-from-flow-guide-sampling)
tracks a separate attribution failure in the guided benchmark.

#### Tiered startup

With .NET 10 tiering enabled and no affinity restriction, alternate one
and 32 tickets for closure and side edits in fresh worlds. Use two
launches per build with no forced collections. During rounds 1–6 after
round zero, 32-reader median trip time fell from 15.00 to 10.41 ms but
median frame p99 rose from 145 to 303 µs. In rounds 7–11 the same p99
fell from 122 to 89 µs. Running just 32-reader waves narrowed the early
difference to 617 → 629 µs. Allowing 65 ms between mixed orders with
collections between trials gave 121 → 117 µs in rounds 1–6. Forcing
optimized compilation of the heap loop alone did not remove the effect.
On closure both builds spent 8,192 probes on each of frames 183–186
and delivered 17 tickets on 187 and the remaining 15 on 188.
Keep startup samples separate from sustained costs.

#### When an old field is available

Warm eight goals at X = 42, Z = 18…25, then close the gate. All eight
fields (1,161,224 B) became stale. Request each again in waves of 32.
With eight cache entries, all eight were available before eviction.
Inserting four new destinations at X = 43 first left zero available
on oldest-first replay and four on newest-first replay. Interleaving
eight new keys with the old ones left three. Repeating just two hot keys
needed two fields. With 16 slots every requested old key survived.
These are controlled demand patterns, not an estimate of live hit rate.

#### Why repair stays experimental

Before admission, try repair only for a cached field of at least 1,024
rows on a dense map of at most 2,048 slots, with at most 32 page stamps.
Require one changed page outside the goal page and its immediate page
neighbors, plus room for the field and about 127 KiB of scratch. This
heuristic fell back at 128 KiB spare and chose three repairs at 320 KiB.
Page numbers alone cannot prove which routes changed.

Using the R6 timing boundary above, fresh versus selected repair took
11.50 / 8.43 ms on closure, 11.40 / 8.33 on reopening and 11.63 / 3.71
on the side edit. Near the goal the rule rebuilt in 11.55 ms. Forced
repair took 12.84 ms. These optimistic times exclude scheduling and the
prototype had no frame budget for scanning and rebinding the old field.

The closure exposed the problem. With a tight limit the fresh build skips
the optional order check and pays for both sorts. It still succeeded at
1,887 nodes, 43,014 edges and 71,341 probes. Removing one from any limit
failed. Repair matched exits, costs, order, cutoff and stamps with a
generous budget, but sorting and admission alone used 68,924 probes.
Charging just one lookup for each of 4,916 address resolutions exhausted
the exact budget before the address index finished.

On this dense, single-map Solid floor, reuse the scratch cost array
after sorting by cost. Clear it, store each row ordinal at X × width + Z
and scan in address order. Charging all three passes and rebinding
reduced the closure to 45,321 probes. The exact budget passed. With
the same selection rule the closure took 8.03 versus 11.36 ms fresh,
and the side edit took 3.33 versus 11.65 ms.

Changing only the new start to (42,22) exposed a missing dependency.
The old 1,878-row field still qualified because the cache key omits
the start. After either closure or the side edit, both builds returned
the same five rows and exits. Fresh expansion read pages 26–29 with
34 probes. Repair recorded only 27–29 with 5,830 or 6,083 probes.
A later change to page 26 could escape validation. A future repair
must account for reads beyond the returned rows and bound its work
for the actual start before taking credit from a shared search.

### Recover from accepted support

On `48e7fe91`, R4 and R1 a side-view walker at X = 1¼ could lose its
guide on a distant publication and then stop with `InvalidStart`. Asking
again from the old anchor could never match its actual center. Even a
fresh route needs a valid way onto it.

[Issue 196](../issue-tracker.md#trb-issue-196---publication-between-side-view-supports)
keeps the interrupted order eligible to find a fresh support using the
accepted contact point. This includes a grounded valley bend. Recheck
every return step under the existing connector rules. The walker may
briefly backtrack. Deflection or missing support on the stale frame
denies that return, including on a second edit. A new order still needs
an exact start. An airborne step bend has no support to reuse. No extra
lease, session field or saved state is needed.

For the planar comparison, use a 19-cell row at 16 Hz, 16 tickets,
eight leases, 4 MiB, eight nodes, eight candidates and 64 operations.
Walk toward 18 from X = 0…3 and 10…13. After two half steps, at
X = 1…4 and 11…14, close cell 9. Allow a jump from 8 to 10 costing three.
Compare Scheduled standalone steering and Navigator across 168 cases.
Frames below show first movement, last start and last arrival from the
edit, with R1 and the completed implementation using the same limits.

| Mode | A* in both | Flow at R1 | Flow now | Flow nodes / edges |
| --- | --- | --- | --- | --- |
| Top-down | 14 / 57 / 67 | 15 / 62 / 71 | 13 / 45 / 58 | 458 / 156 → 316 / 32 |
| Side-view | 13 / 55 / 64 | 14 / 60 / 68 | 12 / 42 / 55 | 440 / 236 → 298 / 48 |

Planar routes also went stale on distant publication. Holding all eight
charged 9,440 B. No charge survived disposal. Sealing the jump returned
`NoPath` on the blocked side. Reissuing after reopening worked. An old
instruction could not complete twice. Top-down already starts from the
accepted center. Its turns need no return to a floor contact.

**Cost.** Alternate six pairs of Windows x64 .NET 10 Release launches
against `48e7fe91`, tiering off. Per launch warm four trips and measure
nine, including world and actor phases through the late step. Use the
eight Scheduled walkers above with both algorithms and hosts. At 1/64
unit per frame, 1,088 uninterrupted frames (5,376 actor steps) allocated
0 B. Median paired cycles changed by −1.3% there, −0.6% on a distant
edit at an exact anchor and −1.2% with the jump. Every range crossed
zero. Allocation totals matched on each control.

At ¼ unit per frame, publish the distant edit a quarter step beyond
each start. Previously all eight stopped on frame two. They now finish
in 98 frames with A* or 87 with Flow, one frame more than restarting
at the anchor. The first connector cost 576 B across eight actors
(72 B each). Median complete Navigator trips took 3.77 versus 3.67 ms
for A* and 2.04 versus 1.95 ms for Flow against the anchor control.

### Compare the whole journey with R1

Use `543728bb` and `48e7fe91` with their respective pinned stacks and
R1 limits (64 operations, 1,024 endpoint candidates). The spatial
results include the intervening search and steering work. R6 changes
only side-view steering.

- Repeat [R5](#r5--verify-the-whole-journey-and-cost) across 114 gate
  trips per build. In the 96 full crowds all 6,144 walkers arrived.
  Waiting fell from 90,244 to 67,793 actor-frames, other holds from
  1,006 to 565 and stuck retries from 354 to zero. The worst finish
  improved from 402 to 215. Across paired last arrivals 27 improved,
  30 tied and 39 took longer, by up to 32 frames. The median improved
  from 175½ to 172½.
- Open a bypass at (10,10) and suppress (10,5) three frames after first
  motion. Use 32 Hz, 64 rays, 128 readers and 96 MiB. Repeat both modes
  and algorithms with two and 64 walkers, both weight settings and
  reversed large crowds. All 1,040 arrived in each set of 24 edited
  trips and in the unedited controls. With closure, waiting fell from
  50,132 to 30,226 actor-frames, holds from 157 to 104 and retries
  from 54 to zero. Reversed Scheduled Flow at default weights finished
  on 362 instead of 578. A* there finished on 337 instead of 317.
- In the [R3 bend](#replay-the-displaced-walker), accept (9, 5 15/16)
  then suppress (8,8) two frames later. Across 192 cases per build the
  standalone and Navigator traces agreed. With radius ⅛, Immediate A*
  moved again on frame 3 and arrived on 39. Scheduled took 7 and 43.
  Flow took 4 and 46 or 7 and 49. Closing (9,8) as well stopped travel
  without false arrival. Reverting on the next frame let it finish.
  A physical veto without publication left the proof valid for 256
  frames with automatic stuck recovery disabled. With no edit the
  regional A* walker stalled for 256 frames on R1 and now finishes on
  43 or 45.

**Arrival spacing.** In the same 96 crowds, count the last direct
approach aimed away from the shared goal, then compare the first
accepted arrival X/Z with the original goal. R5 recorded 61 targets
and 57 off-center positions. [#192](issue-evidence.md#trb-issue-192---spatial-avoidance-repeatedly-turns-away-and-snaps-back)
gave 33 and 29. The completed build gave 56 and 52. All four differences
were reversed zero-weight A* cases with zero or one ray. The extra
counter preserved all 114 final replay hashes and work totals.
[Formation placement](2026-12-24-deterministic-formation-placement-plan.md#f1--establish-when-a-radius-is-enough)
should measure actual spacing as well as intended assignments.

### Verification

Windows x64 and Linux (Ubuntu on WSL), .NET 10, CI source pins.
Both target frameworks built. On each OS, Release passed 5,689 core
and 279 adapter tests. ReleaseLean passed 5,442 and 256. Both assemblies
reported 100% line, branch and executable method coverage in every
lane. DocFX with warnings as errors and the assembled Pages checks
passed.

Across all four lanes, 600 planar replays matched on behavior and work
counts after excluding allocated bytes. Use the 168 cases above,
384 slope controls and 48 repeated interruptions. On a second edit
during a stationary or moving return, all 16 undisturbed walkers
arrived. All 32 deflected or unsupported walkers rejected the return.
Use [the public workflow](../../site/guides/NavSteering.md#follow-a-supported-or-airborne-route)
for either controller or standalone steering. No API or save format
change. Update lockstep peers together.
