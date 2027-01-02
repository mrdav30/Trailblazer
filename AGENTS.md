# Trailblazer Contributor Guide

## Purpose

Trailblazer is a deterministic, engine-agnostic navigation and character
controller library for lockstep simulations and games. Correctness and
cross-runtime determinism come before convenience or raw speed.

The library targets `netstandard2.1` and `net10.0`, uses C# 11 and C# 14
respectively, and relies on FixedMathSharp for simulation math.

## Start Here

Read these in order before making a non-trivial change:

1. [`README.md`](README.md) for package orientation and documentation routes.
2. [`docs/site/guides/GettingStarted.md`](docs/site/guides/GettingStarted.md)
   for the public integration path and
   [`docs/site/guides/Overview.md`](docs/site/guides/Overview.md) for
   architecture and ownership.
3. [`Trailblazer.slnx`](Trailblazer.slnx),
   [`src/Trailblazer/Trailblazer.csproj`](src/Trailblazer/Trailblazer.csproj),
   and the project file for the matching test or benchmark area.
4. the relevant folder under [`src/Trailblazer`](src/Trailblazer)
5. the matching area under [`tests/Trailblazer.Tests`](tests/Trailblazer.Tests)
6. [`tests/Trailblazer.Benchmarks/README.md`](tests/Trailblazer.Benchmarks/README.md)
   before changing measured hot paths or benchmark cases.
7. [`docs/feature-work/feature-work-overview.md`](docs/feature-work/feature-work-overview.md)
   and the evergreen issue or benchmark tracker when a task belongs to an active
   coordination thread.

Read [`docs/site/guides/Serialization.md`](docs/site/guides/Serialization.md)
before changing records or load behavior. Read
[`docs/site/guides/MapPublication.md`](docs/site/guides/MapPublication.md)
before changing map, overlay, policy, or graph lifecycle behavior.

## Source Of Truth

Code and tests are authoritative when prose disagrees. Keep public behavior
aligned across:

- [`README.md`](README.md);
- [`AGENTS.md`](AGENTS.md) and [`CONTRIBUTING.md`](CONTRIBUTING.md);
- [`docs/site/guides/Overview.md`](docs/site/guides/Overview.md);
- the relevant behavioral or integration guide;
- [`docs/site`](docs/site) for the generated API-site configuration, landing
  content, namespace overrides, logo, repository link, and custom theme;
- [`docs/feature-work`](docs/feature-work) for tracker state and active plans;
- public XML comments;
- source, tests, benchmarks, and relevant workflows.

Keep links inside `docs/site/guides` repository-friendly with their `.md`
extensions. DocFX publishes these guides alongside the API reference. Treat
`docs/site/index.md`, `docs/site/toc.yml`, DocFX configuration, templates, and
overwrite files as authored source. Never edit or commit generated
`docs/site/obj` output.

## Repository Map

| Path                                                                     | Purpose                                                                               |
| ------------------------------------------------------------------------ | ------------------------------------------------------------------------------------- |
| [`src/Trailblazer/Runtime`](src/Trailblazer/Runtime)                     | World context, clock, settings, and lifecycle ownership                               |
| [`src/Trailblazer/Pathing/Map`](src/Trailblazer/Pathing/Map)             | Immutable maps, cells, connections, transitions, overlays, and publication operations |
| [`src/Trailblazer/Pathing/Graph`](src/Trailblazer/Pathing/Graph)         | Immutable graph composition, dependencies, topology traversal, and diagnostics        |
| [`src/Trailblazer/Pathing/Query`](src/Trailblazer/Pathing/Query)         | Public queries, endpoints, profiles, budgets, statuses, and query records             |
| [`src/Trailblazer/Pathing/Traversal`](src/Trailblazer/Pathing/Traversal) | Area policies, traversal media, and medium masks                                      |
| [`src/Trailblazer/Pathing/Search`](src/Trailblazer/Pathing/Search)       | Endpoint admission, A\*, Flow, guide leases, and internal navigation rays             |
| [`src/Trailblazer/Navigation`](src/Trailblazer/Navigation)               | Navigator, steering, turning, motor, locomotion, occupancy, and controller records    |
| [`src/Trailblazer/Heightmaps`](src/Trailblazer/Heightmaps)               | Context-owned deterministic ground-height storage and sampling                        |
| [`src/Trailblazer.Gravitas`](src/Trailblazer.Gravitas)                   | Optional collision-backed 2D and 3D Navigator adapters                                |
| [`tests/Trailblazer.Tests`](tests/Trailblazer.Tests)                     | xUnit v3 behavior, determinism, allocation, serialization, and API coverage           |
| [`tests/Trailblazer.Gravitas.Tests`](tests/Trailblazer.Gravitas.Tests)   | Adapter behavior and snapshot continuation                                            |
| [`tests/Trailblazer.Benchmarks`](tests/Trailblazer.Benchmarks)           | BenchmarkDotNet performance and semantic preflight scenarios                          |
| [`docs/site`](docs/site)                                                 | DocFX configuration, branded landing content, namespace overrides, and theme          |
| [`docs/site/guides`](docs/site/guides)                                   | Behavioral and integration guides published by DocFX                                  |
| [`docs/feature-work`](docs/feature-work)                                 | Active plans plus evergreen issue and benchmark-signal trackers                       |

Use the [contributor walkthrough](CONTRIBUTING.md#trace-a-flow-request) to
follow a request from admission to a disposable lease.

- Keep authored rules in
  [Map/Transitions](src/Trailblazer/Pathing/Map/Transitions) and published edges
  in [Graph/Transitions](src/Trailblazer/Pathing/Graph/Transitions). Graph owns
  published dependencies.
  [Search/Dependencies](src/Trailblazer/Pathing/Search/Dependencies) collects
  the evidence used to validate retained work.
- Keep service entry points with their owners. Start at
  [Pathing](src/Trailblazer/Pathing) for map and motion queries or
  [Search/Guide](src/Trailblazer/Pathing/Search/Guide) for guide acquisition.
  [Admission](src/Trailblazer/Pathing/Search/Admission) validates spatial
  endpoints. [Scheduling](src/Trailblazer/Pathing/Search/Scheduling) owns
  tickets, fairness and frame allowances across modes.
- [Planar](src/Trailblazer/Pathing/Search/Planar) shares route construction
  between its `TopDown` and `SideView` implementations. Follow the algorithm
  into A* or Flow for shared search work. In
  [Flow](src/Trailblazer/Pathing/Search/Flow), use `Integration` to build a
  field, `Payloads` to retain it and `Sampling` to follow it.
- [Motion](src/Trailblazer/Navigation/Motion) contains the standalone
  composition entry points and movement checks.
  [MovementGroups](src/Trailblazer/Navigation/MovementGroups) coordinates
  travel. [Formation](src/Trailblazer/Navigation/Formation) assigns and
  optionally reserves destinations independently of group membership.
- [Motor](src/Trailblazer/Navigation/Motor),
  [Navigator](src/Trailblazer/Navigation/Navigator) and
  [Steering](src/Trailblazer/Navigation/Steering) group implementations under
  `Spatial` and `Planar`. Both 2D modes use the planar owners. Keep shared
  steering rules for acquisition, frame phases and media at the Steering root.
  Compare [locomotion](src/Trailblazer/Navigation/Motor/Locomotion) by behavior,
  with shared rules beside the dimensional modules.

## Composition And Dimensional Parity

Treat top-down, side-view, and spatial as first-class integration modes across
Trailblazer. Preserve these integration choices in each mode.

- **Pathfinding.** Query paths and acquire guides through `context.Pathing` and
  `context.Guides` without creating a controller.
- **Independent modules.** Design steering, locomotion and turning as peers.
  Hosts should be able to use each alone or compose them directly. A motor needs
  intent, physical evidence and accepted motion. Turning needs a clock and actor
  snapshots. Neither should require a map or guide.
- **Integrated controller.** `Navigator` and `Navigator2D` coordinate those same
  modules with guidance, action handling and occupancy. Keep sequencing and
  distribution of the accepted result with the controller or direct host.

Give each component an explicit entry point, state owner, and lifecycle. Check
parity in both directions. Compare what a host can discover, configure, run
independently, replace, and restore. Use the stronger behavior wherever the
contracts match, even when the newer implementation establishes it. Review
existing callers and examples for the same improvement.

Before extending a dependency, trace a host that omits the other module. Flag
lost choices and ownership conflicts early, even when the plan calls for the
current arrangement. For example, a paused turn still owns its queue. A
motor-only host should need no turn instance or turn record. Prove direct and
composed paths through prepare, accept, abort and restore. Report any remaining
differences and their rationale at phase handoff.

Prove composition from outside the assembly. Run the same guided step with
public standalone modules and with a Navigator. Compare the proposal, accepted
pose, route progress and next step. Flag any need to copy motor math or route
validation into host code. Compare optional module access, callback units and
failure behavior across dimensions.

Both controllers and Gravitas adapters support
[all seven nonempty module sets](docs/site/guides/Navigator.md#choose-controller-modules).
Check `Modules` before using a peer and `HasPreparedFrame` for an outstanding
submission. Keep frame validation and occupancy working even without a motor.
Test omission separately from pausing an installed module. Match the restore
shell to the saved installation and preserve spatial partial-load behavior.

Share matching enums, policies, validation, and algorithms at their closest
common owner, as with `JumpAllowance` and `ControlledDescent`. Keep geometry,
axes, physical evidence, and lifecycle rules specific to a mode where needed.
Explain differences in the owning guide and verify shared changes through each
affected mode's direct and composed production callers where applicable.

### Movement Intent And Blocked Steps

Keep manual input, guided steering and physical response independent.
Only redirect manual input when the host explicitly requests assistance.
Physics can clip or deflect a proposal. Preserve the [Gravitas default](docs/site/guides/Gravitas.md#collision-and-traversal-limits)
of stopping at a blocker and allowing explicitly requested travel along it.

A [blocked step](docs/site/guides/NavSteering.md#read-the-result-of-a-step)
can leave a route active. Check each mode's recovery rules. When
[spatial stuck recovery](docs/site/guides/NavSteering.md#when-a-clear-route-is-physically-blocked)
exhausts its retries, report the stop without arrival. Leave the decision
to wait, retry, change goals or abandon the order to the host.

### Motor And Locomotion Architecture

- **Profiles** supply tuning. Use
  [`CreateForActor()`](docs/site/guides/NavMotor.md#share-tuning-across-actors)
  to reuse a template. Copying a profile can retain references to live modules.
- **Handlers** own installed `ILocomotion` modules and expose discovery through
  `LocomotionHandler` and `LocomotionHandler2D`. Mutable modules belong to one
  handler. Decide which state follows the actor across replacements, such as the
  planar jump allowance.
- **Motors** integrate movement and reconcile accepted motion. Keep them usable
  without maps or guides. Change spatial profiles outside traversal. Replace
  planar profiles before the first frame or after the late step and before the
  next frame. Check direct handler edits for ways to bypass motor guards.
- **Navigators** combine the same motors with guidance, action coordination, and
  occupancy. Guidance supplies intent and route constraints. Hosts supply
  physical evidence and resolve collisions directly or through an adapter.

Distinguish a requested target from accepted motion. Base committed pose and
occupancy on the accepted result. Check route evidence before advancing a guide.
Define what commits or survives rejection and abort. Distinguish passive effects
from manual overrides and specify when lost eligibility suspends, retries, or
cancels an action. See
[guided swimming and flight](docs/site/guides/Navigator.md#guide-a-swimmer-or-flyer).

## Runtime Architecture

The optional `src/Trailblazer.Gravitas` project packages `GravitasNavigator2D`
and `GravitasNavigator3D`. Core must not acquire a Gravitas dependency. Follow
[Gravitas.md](docs/site/guides/Gravitas.md) for the shared-world all-prepare /
one-resolve / all-commit barrier.

One `TrailblazerWorldContext` owns one active GridForge `GridWorld` binding and
all Trailblazer state for that world.

Create an owned context or attach one to a host-owned `GridWorld`. For
pathfinding, create GridForge grids, build immutable `NavigationMap` values and
exact `NavigationAreaPolicy` revisions, then admit maps, policies, removals, and
overlays through `context.Pathing`.

Direct callers acquire A\* or Flow leases through `context.Guides` synchronously
or poll their own scheduled request after each fixed frame. For integrated
guidance, submit a trek to the Navigator. It owns acquisition and the lease.

Call `context.Simulate()` once per fixed frame to advance graph publication,
scheduled acquisition within shared frame allowances, and ordered simulation
hooks. Prepare motion through the chosen entry point, resolve any host motion,
then commit each successfully prepared request. See the
[motor guide](docs/site/guides/NavMotor.md) for inputs, accepted results, and
abort rules.

| Entry point                           | Simulate                                                    | LateSimulate                        |
| ------------------------------------- | ----------------------------------------------------------- | ----------------------------------- |
| Either controller or Gravitas adapter | Ordinary input, motorless distance or exact action and pose | Read resolved motion once           |
| Standalone spatial steering           | Actor snapshot and action output                            | Next sample observes accepted state |
| Standalone planar steering            | Travel budget or held instruction                           | Accepted motion result              |
| Standalone motor                      | Trek request and any travel constraint                      | Resolved pose and physical evidence |
| Standalone turning                    | Actor pose, optional aim and heading                        | Accepted rotation or facing         |

For a guided planar Solid leg, `PlanarMovement.Simulate` prepares both direct
peers. Commit both with the same result. For an ordinary spatial heading,
`SpatialMovement.Simulate` checks the bounded motor step. A motorless host
can use `steering.SuggestDisplacement(maxDistance)`. The raw heading and
motor alone leave clearance to the host. Never schedule an installed peer separately.
Reserve one ID per actor across all modes. Keep registration, group slots and
ownership of that ID independent. See
[actor identity](docs/site/guides/NavSteering.md#reserve-one-actor-id).

Finish the frame with `context.LateSimulate()` after all commits. At teardown,
dispose caller-owned leases and Navigators before disposing the context.

For new or revised frame APIs, match the host phase. Use `Simulate` for the
ordinary fixed step and `LateSimulate` for work scheduled in the late step.
Preserve the shared physics barrier and require an accepted result before
commit. Keep explicit commit and abort operations where the host owns that
decision. Update the table above and the host guides when these calls change.

`PathQuery` describes spatial A\*/Flow requests. Search state is an exact
`NavigationCellAddress` plus `TraversalMedium`. Solid, Gas, and Liquid movement
share one graph, cost model, dependency system, and guide contract.

`TrailblazerGuideService` returns immutable-payload leases. Cursor, current
medium, and pending transition state belong to each lease acquisition. Never
cross an action by advancing an ordinary step; execute the host action once and
complete its exact `NavigationTransitionInstruction`.

Scheduled acquisition uses a bounded FIFO across both algorithms.
Give each waiting steering session one place for its current order.
Keep direct ticket refusal explicit. A temporarily blocked steering
ticket keeps its capacity charge and releases its workspace. Count
offers and probes, and let runnable work pass. Freeze
the submission horizon and world sequence at the first member. Long scans
can pause for the oldest build. Resume at the saved cursor and keep the
first incompatible pending order as the boundary. Preserve independent
follower endpoint proofs and capacity-accounted source-pin/lease ownership. Covered
followers may finish before uncovered members within that frozen cohort.
A scheduled spatial Flow miss may reuse its own endpoint reads in original
order. Continue only an intact reverse frontier for the same cohort, resolved
key, graph and raw world. Charge inherited integration to query totals once,
keep frame counters physical and publish independent answers at whole cost
layers. Never hold an extra graph lease between builds.
Preserve deterministic submission order, query total budgets, exactly-once
result transfer and cancellation before pathing reset/disposal. Completed
unclaimed results consume retention capacity. Counted slices do not bound atomic
ray, allocation or publication time; measure full containing frames before
making timing claims. The canonical contract is in
[`Pathing.md`](docs/site/guides/Pathing.md#spreading-acquisition-across-fixed-frames).

Navigator defaults to Immediate acquisition; Scheduled is explicit durable
policy. Waiting yields zero guided heading but must preserve
motor/gravity/platform and commit processing. Moved-origin A\* adoption must
prove the exact ordinary index-zero anchor, reprove from the current foot on
every connector heading under the existing fair validation turn, and
retain/account proof only on that lease. Mode changes control future
acquisition, not permission to bypass an adopted connector. Release its
proof/interest on advancement and every session/reset/teardown boundary.

## Determinism Rules

The context composes Chronicler's clock: absolute frames are `long`, elapsed
time and jump-start times are `ChronicleTimestamp`, and integration steps stay
Fixed64. Subtract timestamps before bounded conversion; do not recreate a narrow
or unsigned parallel timeline. `GetFrameCountForDuration` counts complete
current steps, not historical frames. Preserve clock-lifetime checks at reset
and reject stale prepared motion before changing accepted pose or occupancy.

Always prefer:

- `Fixed64`, `Vector3d`, and `FixedQuaternion` over floating-point simulation
  math;
- explicit frame state from `TrailblazerWorldContext`;
- stable canonical ordering at authoring/publication boundaries;
- explicit capacities, budgets, statuses, and serialization schemas;
- iterative bounded work in hot paths.

Do not introduce:

- `float`, `double`, or `System.Numerics` into deterministic runtime logic;
- wall-clock time, timers, unseeded randomness, or platform-dependent ordering;
- hidden unbounded scans, recursion, or storage growth;
- engine APIs in the core package;
- search-time terrain/material callbacks whose result can change without
  publication.

FixedMathSharp owns deterministic math. GridForge owns topology, world identity,
cell prisms, contacts, and covered-body geometry. Trailblazer owns navigation
semantics, search, dependencies, guide orchestration, and controllers. Hosts own
terrain classification, physics, animation, and semantic action execution.

## Public API And Documentation

Public APIs should be explicit, difficult to misuse, and documented with concise
XML summaries. Breaking changes are acceptable only when they intentionally
improve the long-term contract.

When changing public behavior:

1. add or update behavior tests;
2. update README and guide content, public XML, and the API landing/namespace
   content in the same change when affected;
3. update JSON and MemoryPack coverage when wire behavior changes.

Examples presented as runnable C# must use current public signatures. Label
partial snippets, host placeholders, or engine-adapter pseudocode explicitly.

## Serialization

Trailblazer uses explicit Chronicler `IRecordable.RecordData(...)` paths. JSON
and MemoryPack are active in the standard package; `ReleaseLean` omits the
MemoryPack transport.

The load model is populate-existing-instance only:

- hosts create and initialize runtime shells first;
- grids, maps, policies, and persisted overlays are restored before guided
  Navigators;
- staged validation completes before live shell mutation;
- host bindings, graph payloads, guide leases/cursors, pending actions,
  scheduled requests/continuations, dependencies, and committed-cell
  notifications are not serialized;
- old schema shapes reject instead of flowing through compatibility aliases.

## Performance And Collections

For short, synchronous current-thread allocation assertions, use
[`AllocationTestUtility`](tests/Trailblazer.Tests/Support/AllocationTestUtility.cs).
The core test executable sets `ConcurrentGarbageCollection=false` so .NET
background-GC allocation-context accounting cannot inflate the byte counter.
Keep that test-host setting enabled. The non-inlined helper measures exactly one
invocation; it does not warm up, retry, force collection or reserve a no-GC
region. Callers own warmup and keep assertions outside the measured action. Real
allocations still count across blocking collections, and action exceptions
propagate unchanged. This setup does not change library/consumer or benchmark GC
settings and is not suitable for asynchronous/global allocation measurements.

Correctness and determinism precede performance. For hot paths:

- avoid allocations, LINQ, and hidden collection growth;
- prefer SwiftCollections when a suitable deterministic low-allocation type
  exists;
- preserve obvious ownership for pooled or retained state;
- measure before adding caches, topology-specific paths, or copies;
- update exact retained-byte and allocation gates when layouts change.

Cache reuse must never weaken dependency validation. A stale guide is worse than
a small allocation.

## Testing Workflow

`global.json` selects the .NET 10 SDK for `.slnx` tooling consistency. Install
the .NET 10 runtime as well to execute the `net10.0` tests and benchmarks. CI
validates Windows and Linux in both `Release` and `ReleaseLean`.

```bash
dotnet restore Trailblazer.slnx --property:Configuration=Release
dotnet build Trailblazer.slnx --configuration Release --no-restore
dotnet test Trailblazer.slnx --configuration Release --no-build
```

Repeat with `ReleaseLean`. The library itself must build for both
`netstandard2.1` and `net10.0`; tests and benchmarks target `net10.0`.

Build the generated API site after a Release build:

```bash
dotnet tool restore
dotnet tool run docfx docs/site/docfx.json --warningsAsErrors
```

Build CI uses immutable sibling commits on `develop` pushes and PRs targeting
`develop`. PRs targeting `main` and other package lanes validate released NuGet
dependencies. Keep the source pins aligned with the pinned Gravitas dependency
graph, and verify the released packages before promoting to `main`.

Require 100% reported line, branch and executable-method coverage for both
`Trailblazer` and `Trailblazer.Gravitas` in `Release` and `ReleaseLean`. Run
`.assets/scripts/assert-full-coverage.ps1` against fresh results containing both
assembly-specific test runs. Every Windows/Linux build/test lane and the Pages
workflow enforce this raw Cobertura gate.
[Complexity exceptions](docs/complexity-exceptions.md) justify complexity only;
they cannot waive a coverage gap. Add behavioral tests for reachable paths, or
prove and remove unreachable runtime branches. Do not hide gaps through
exclusions or partial-coverage exceptions.

See [Releasing](docs/RELEASING.md) for the full package and Pages procedure.
After a successful push to `main`, the coverage workflow checks out the exact
tested commit, builds and validates the DocFX site, and deploys one Pages
artifact with guides and API reference at the root and coverage under
`/coverage/`.

For focused work, filter the test project first:

```bash
dotnet test tests/Trailblazer.Tests/Trailblazer.Tests.csproj --configuration Release --filter FullyQualifiedName~NavSteering
```

The library generates packages during build. Keep standard and Lean dependency
families consistent; do not mix package families in one validation run.

For coordinated source development, use `UseLocalLsfStack=true` as a
command-line global property or the environment of a freshly launched IDE. A
repo-only local property may not reach sibling NuGet restores. See
[CONTRIBUTING.md](CONTRIBUTING.md#coordinated-source-development-and-ide-restore).
Keep package mode the default; never infer release readiness from source builds.

## Test Design

For locomotion changes, select cases that can expose the affected contract.

- Compare standalone motor and Navigator motion with equivalent inputs. Check
  default and tuned profiles. Exercise the Gravitas batch when resolution
  matters.
- Accept, clip, reject, or deflect the target. Check committed state, progress,
  and the next frame. Lose permission or contact before and during an action,
  then restore it and verify retry and exactly-once completion.
- When a transform rounds a pose, compare unchanged acceptance of that encoding
  with a small physical deflection. Verify the body pose, queue order and next
  step after restore.
- Exercise disablement, replacement, and reuse with two actors sharing tuning.
  Verify independent state and replay from a meaningful mid-action checkpoint
  where supported.
- Compare warmed complete frames during steady movement and repeated
  transitions. Isolate costs such as water entry or occupancy handoff. For
  multi-phase runtime changes, also compare the final build with the feature's
  starting commit. Separate setup costs from warm time and bytes.

For scheduled Navigator changes, verify moving-foot adoption and waiting motion,
not just ticket completion. A\* connector proofs belong to one lease and consume
the existing active-byte ceiling and fair scheduler validation turns. Include
shared-payload isolation, repeated host movement, mode changes, transactional
loads, and reset/disposal in lifecycle tests. See
[NavSteering](docs/site/guides/NavSteering.md#scheduled-acquisition-and-moving-origins).

Use separate core and adapter coverage settings: the adapter's include filter is
`[Trailblazer.Gravitas]*`. The raw gate requires both assemblies across the
separate reports, meaningful method data for each, and no missed line or branch
points in any report; overlapping runs cannot hide one another's gaps. During
coordinated feature work use `UseLocalLsfStack=true` for source tests;
unpublished private-feed consumers use the normal package graph, an isolated
cache, and source mapping. Do not treat source-mode nuspecs or fixture versions
as release artifacts.

Use the existing context-first fixtures:

- [`tests/Trailblazer.Tests/Support/TrailblazerFixture.cs`](tests/Trailblazer.Tests/Support/TrailblazerFixture.cs)
- [`tests/Trailblazer.Tests/Support/PathingFixture.cs`](tests/Trailblazer.Tests/Support/PathingFixture.cs)
- [`tests/Trailblazer.Tests/Support/PathTestFactory.cs`](tests/Trailblazer.Tests/Support/PathTestFactory.cs)
- [`tests/Trailblazer.Tests/Support/GuidedPathTestScene.cs`](tests/Trailblazer.Tests/Support/GuidedPathTestScene.cs)

Tests must dispose successful guide leases and context/world ownership. Prefer
public observable behavior for acceptance tests; internal diagnostics are for
focused accounting or teardown evidence, not substitutes for behavior.

Prioritize:

- deterministic order and exact fixed-point cost;
- sparse, dense, rectangular, pointy-hex, and flat-hex topology;
- capacity/budget one-below boundaries;
- dependency invalidation and publication races;
- transition completion, mismatch, stale, and retry behavior;
- JSON/MemoryPack transactional population;
- zero-allocation steady-state hot paths where required.

## Contributor Workflow

1. Read the canonical docs, source, and matching tests.
2. Identify deterministic, lifetime, and global-world implications.
3. Capture a focused regression before fixing behavior.
4. Make the smallest coherent change and preserve unrelated worktree edits.
5. Run focused `Release` and `ReleaseLean` checks.
6. Run the full required matrix before claiming completion.
7. Update docs/XML when public behavior changed.
8. Report exact failures and evidence; do not hide or work around a red gate.

Keep the root README concise, product-focused, and safe for NuGet rendering. Put
architecture, lifecycle, subsystem behavior, and troubleshooting detail in the
matching guide or generated API reference.

Do not stage, commit, tag, push, publish packages, or create releases unless the
user explicitly requests it. Preserve unrelated worktree changes.

Treat graph publication, cache invalidation, transition ownership, controller
load staging, and serialized schemas as high-risk boundaries.

## Shared Diagnostics Ownership

Use the independent `Chronicler.Diagnostics` package for diagnostic channels,
lazy logging handlers, and `ChronicleGuard` guards. It does not depend on
`Chronicler.Core`. Keep library-specific channels, formatters, and logger
facades in their owning library. `UseLocalLsfStack=true` selects the sibling
diagnostics project; standard and Lean builds use the same diagnostics package.

## C# File Layout

Keep each namespace-level type or delegate in its own file. Put public and
internal nested types in companion files that preserve their declaring type.
Private nested helpers can stay with their owner. Keep construction, lifecycle
and the main operation sequence in the primary file. Name companion files for a
cohesive responsibility, such as `NavSteering.Validation.cs`. Keep a resumable
algorithm with its cursor when a split would obscure ordering or budget use.
Summarize the primary type in each file and use `<content>` to describe a
secondary partial file. Use the existing MIT header with the filename in
authored `src` C# files. Test and benchmark C# files omit the header.
