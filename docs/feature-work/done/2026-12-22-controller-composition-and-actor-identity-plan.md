# Controller Composition and Actor Identity Parity

**Completed 2026-12-22, starting at `4a383fb8`.** A direct host and a
Navigator can now drive equivalent Solid routes with the same acceleration,
approach limit and accepted motion. See the [call replacements](../../MIGRATION.md#unreleased)
before rebuilding. Live leases stay with their original session.

## C1 — Drive the same route from public calls

The [planar](../../../tests/Trailblazer.Tests/Navigation/Composition/PlanarRouteTests.cs)
and [spatial](../../../tests/Trailblazer.Tests/Navigation/Composition/SpatialRouteTests.cs)
examples compare matching actors frame by frame. The planar pair uses
different IDs in one world. Spatial walkers use the same ID in separate
worlds. All eight cases also ran outside the friend assembly in both profiles.

- On the baseline, feeding planar steering into the motor proposed 21/16
  at an endpoint of 16/16 in both top-down and supported side-view travel.
  A heading alone lost the short leg.
- At the spatial bend on frame three, the standalone motor proposed 1/2
  instead of 1/4. After accepting 1/8 it proposed 3/8 on retry instead of
  the remaining 1/8. Only the controller supplied the approach constraint.
- With C4, proposals, accepted motion, queued turns and progress agree.
  The spatial walker reaches the endpoint on frame nine, observes arrival
  on the next sample and stays there on frame eleven. Planar steering sees
  acceptance during the late phase.

## C2 — Give each actor one identity

The [context allocator](../../../src/Trailblazer/Navigation/Navigator/NavigatorGlobalIdAllocatorState.cs)
tracks explicit and generated IDs across modes and maps. Generation follows
command order, skips live reservations even after a world reset and fails
before counter wrap. A controller reserves once even without steering.
Installed modules borrow that ID. Direct motors and turning need none.

Planar bindings last until disposal. Spatial controllers bind at setup and
release at reset. Standalone spatial steering borrows the host actor's
identity for the active trek. A rejected rebind preserves the current
route. Restore checks the planar shell or reserves a changed spatial ID
before retiring the previous one. Host occupancy tickets remain host-owned.
See [identity lifetimes](../../site/guides/NavSteering.md#reserve-one-actor-id)
and [restore requirements](../../site/guides/Serialization.md#match-the-controller-installation).

## C3 — Separate actor input from neighbor discovery

A spatial host can now steer without registering a body. The route reads
[`ISteer`](../../../src/Trailblazer/Navigation/Steering/Spatial/ISteer.cs)
and gets shape from the navigation profile. A candidate value snapshot
occupied 152 B on .NET 10 x64. Passing a class reference lets the host
reuse accepted state without assembling the snapshot or boxing a value.
The direct frame measurements below include this path.

A registered [`ISteeringNeighbor`](../../../src/Trailblazer/Navigation/Steering/Spatial/ISteeringNeighbor.cs)
supplies identity, position, radius and accepted velocity for avoidance.
Spatial Navigators supply both views. GridForge scan groups filter discovery.
Trek groups coordinate destinations. Planar sessions already take snapshots.
The [local steering plan](../2026-12-22-movement-groups-and-local-steering-plan.md)
owns their first neighbor consumer and clearance after avoidance.

## C4 — Put each reusable decision on its owner

For [independent modules](../../site/guides/NavMotor.md#follow-a-guide-with-independent-modules),
pass the spatial steering sample's approach point to the motor. On either
planar Solid route, `PlanarMovement.Simulate` prepares both peers once.
It shares leg selection with the Navigator. Steering proves the leg, the
motor limits travel and turning owns its queue. A stationary rate can
hold a corner without losing the intended heading.

The host resolves once and sends the same accepted result to every prepared
peer, or aborts them. The planar helper leaves transitions, fluid and air
coordination, occupancy and notifications to the caller or Navigator.

## C5 — Align the simulation lifecycle

Use the [phase table](../../../AGENTS.md#runtime-architecture) and the
[Gravitas example](../../site/guides/Gravitas.md#one-fixed-frame).

1. Execute ordered commands and simulate the worlds.
2. Call each controller or its independent peers once in stable order.
   Supply a displacement budget in world units for host propulsion.
   The host checks spatial clearance and changes to a proven planar leg.
3. Resolve shared physics once. Run each prepared actor's late phase in
   the same order, then finish the navigation world.

Both controllers expose nullable peers for all seven installations.
A paused peer keeps its state. A missing one has no work to schedule.
A [held action](../../site/guides/Navigator.md#submit-a-held-action) keeps
its exact instruction through a blocked departure. Both modes recheck
permission before retry and require an accepted landing for completion.

## C6 — Prove the complete host lifecycle

Review uncovered four lifetime hazards. Reset could expose a previous
actor's peers, a throwing support callback could strand a planar ID,
an obsolete group slot could remove a new member and an idle observer
could evict another session. Regression tests reproduce the failures.
Reset now detaches old peers, disposal retires ownership before callbacks
and group changes require the owning session. See the
[movement-group capture](../benchmark-signal-hardening-backlog.md#trb-benchmark-035---restore-movement-group-order-preflight).

A saved mid-turn retains its queued successor. Restoring the scheduled
route obtains a fresh ticket and one lease. JSON and standard MemoryPack
continuation tests compare the next accepted turn and cleanup. This work
adds no saved fields. Keep IDs unique and restore matching installations.

### Cost comparison

A temporary Windows x64 .NET 10 Release host used the same pinned sibling
binaries and compared C1, C5 before the final review and C6. The C1 baseline
was captured before C2 and rerun from `4a383fb8` in reverse process order
as well. Tiering and concurrent GC were off. These are warm throughput
samples, not worst-case frame budgets.

Run all peers at 32 Hz on a straight, immediate A* Solid leg with zero
gravity. For each mode, compare a Navigator and a direct host at one and
64 actors. Idle has no command. Travel advances 1/4096 world unit per
second to stay on the opening leg. Blocked requests 4 units per second
and retains the original pose. C1 direct planar travel manually normalizes
the heading. C6 uses the shared leg and supplies the spatial approach point.
After 32 warm frames, time complete world steps totaling 1,024 actor steps
per sample. Discard one sample per process and take three in each order.
All 36 cases matched final pose and proposal digests and allocated **0 B**
during warm steps.

| Host | Actors | C6 vs C1 | C6 vs C5 | Bind C1 / C5 / C6 | Release C1 / C5 / C6 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Navigator | 1 | -2.3% | -2.4% | 10,050 / 11,300 / 11,000 | 5,000 / 5,950 / 5,700 |
| Navigator | 64 | +1.6% | -1.6% | 1,773 / 1,973 / 1,917 | 1,143 / 1,211 / 1,195 |
| Direct | 1 | -0.7% | +0.2% | 6,800 / 7,600 / 7,800 | 2,600 / 2,900 / 3,000 |
| Direct | 64 | -0.9% | -1.7% | 1,718 / 1,722 / 1,715 | 826 / 833 / 897 |

Percentages are medians of nine per-case elapsed changes per row.
Bind and release are median ns per actor outside the timed steps, excluding
world construction, trek submission and world disposal. Single-actor
setup timings vary with process order. The world now stores live IDs.
At 64 actors the set added 3,888 B of binding allocations in C5 and C6.
Direct spatial steering pays on the first order instead. At one actor
binding allocation was unchanged. Separate forced-GC samples put the
additional live heap at roughly 2.8–3.0 KB for 64 bound actors. Idle
standalone spatial sessions hold no IDs.

The largest initial increases on top-down idle, blocked spatial travel
and single-actor direct spatial movement did not persist across longer
runs. For example, 64 idle top-down actors went from 1,198 to 1,276 ns
per actor in the short run and 1,216 to 1,212 ns at 8,192 actor steps.
At 16,384 steps one direct spatial walker took 3,792 ns on C1, 3,709 ns
with the new API omitting the limit and 3,790 ns with the limit. See
[TRB-Benchmark-036](../benchmark-signal-hardening-backlog.md#trb-benchmark-036---isolate-spatial-frame-cost-at-64-actors)
for the remaining uncertainty at 64 actors.

### Verification

- Pinned sibling sources with `UseLocalLsfStack=true` on Windows and Linux
  (Ubuntu under WSL). Both targets built in both profiles. Each OS passed
  4,826 core and 263 adapter tests in Release, 4,601 and 240 in ReleaseLean.
  Each pair passed the raw 100% coverage gate including 4,489 core and 65
  adapter executable methods.
- On Windows both profiles passed the separate consumer, steering guide
  example, guided-phase smoke, recovery-readiness smoke and Churn8 capture.
  Checked the [complexity register](../../complexity-exceptions.md),
  built DocFX with warnings as errors and checked 551 assembled pages and
  36 required files. Reviewed guide layout at 390 and 1,280 px.
- The source matrix covers development builds. Verify the released
  dependency graph separately before publishing.
