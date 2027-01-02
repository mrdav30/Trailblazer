# Contributing to Trailblazer

Check the [issue tracker](docs/feature-work/issue-tracker.md) and
[GitHub issues](https://github.com/mrdav30/Trailblazer/issues) before reporting
a bug. Include the package version and profile, expected and observed behavior,
and a minimal reproduction. Discuss substantial API, serialization, or
performance changes before implementation. See [Support](.github/SUPPORT.md) for
usage questions and [Security](SECURITY.md) for private vulnerability reports.
Follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## Find the code

Start with the public operation and its closest behavior test. Put a regression
beside that test, then change the type that owns the decision. The main file
usually shows the sequence. Open a companion such as `.Validation` or
`.Serialization` for one part of it.

- **A map change did not reach a query.** Follow the
  [map operation](src/Trailblazer/Pathing/Map) into
  [graph publication](src/Trailblazer/Pathing/Graph/Publication/NavigationGraphRuntime.cs).
  Check the [publication tests](tests/Trailblazer.Tests/Pathing/Graph) before
  changing search.
- **An agent chose the wrong route.** Start with
  [query inputs](src/Trailblazer/Pathing/Query) and
  [endpoint admission](src/Trailblazer/Pathing/Search/Admission). Compare
  [A*](src/Trailblazer/Pathing/Search/AStar) and
  [Flow](src/Trailblazer/Pathing/Search/Flow). For planar routes, follow
  [top-down](src/Trailblazer/Pathing/Search/Planar/TopDown) or
  [side-view](src/Trailblazer/Pathing/Search/Planar/SideView) from the corresponding
  [guide service](src/Trailblazer/Pathing/Search/Guide) partial.
- **Agents bunch up.** Check [movement groups](src/Trailblazer/Navigation/MovementGroups)
  for how agents travel together. For distinct destinations, check
  [formation placement](src/Trailblazer/Navigation/Formation) and the host's
  reservations. Joining a group alone does not reserve a place.
- **The route is right but motion is wrong.** Compare the
  [spatial motor](src/Trailblazer/Navigation/Motor/Spatial/NavMotor.cs) and
  [planar motor](src/Trailblazer/Navigation/Motor/Planar/NavMotor2D.cs) in
  [standalone tests](tests/Trailblazer.Tests/Navigation/Motor/Core). Matching
  [locomotion modules](src/Trailblazer/Navigation/Motor/Locomotion) live
  together by behavior. To see steering and a motor work together without a
  Navigator, start at [PlanarMovement](src/Trailblazer/Navigation/Motion/PlanarMovement.cs)
  or [SpatialMovement](src/Trailblazer/Navigation/Motion/SpatialMovement.cs).
- **The actor follows the wrong waypoint.** Start with
  [`NavSteering.Simulate`](src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Frame.cs)
  in 3D or
  [`NavSteering2D.Simulate`](src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Frame.cs)
  for standalone 2D. Compare [spatial](src/Trailblazer/Navigation/Steering/Spatial/NavSteering.Steps.cs)
  and [planar](src/Trailblazer/Navigation/Steering/Planar/NavSteering2D.Steps.cs)
  waypoint progress in the matching `.Steps` files.
  Compare the proposal with the motion the host accepted. For an integrated
  actor, trace [Navigator](src/Trailblazer/Navigation/Navigator/Spatial) or
  [Navigator2D](src/Trailblazer/Navigation/Navigator/Planar) through accepted
  motion and
  [occupancy](src/Trailblazer/Navigation/Navigator/NavigatorOccupancyTracker.cs).
  Check physics resolution in the
  [adapter tests](tests/Trailblazer.Gravitas.Tests).
- **A replay diverged.** Check the
  [world clock and frame order](src/Trailblazer/Runtime/TrailblazerWorldContext.cs)
  and the owner's `RecordData` against the
  [restore contract](docs/site/guides/Serialization.md). Compare the next
  committed frame in the
  [spatial](tests/Trailblazer.Tests/Navigation/Navigator/NavigatorSerialization.Tests.cs)
  and
  [planar](tests/Trailblazer.Tests/Navigation/Navigator/Planar/Navigator2DTests.Serialization.cs)
  continuation tests.

### Trace a Flow request

Suppose a second agent requests a field for the same destination. Can it reuse
the first agent's work?

1. [`context.Guides.RequestFlowField`](src/Trailblazer/Pathing/Search/Guide/TrailblazerGuideService.cs)
   checks the profile and algorithm. The
   [Flow admission gate](src/Trailblazer/Pathing/Search/Flow/NavigationFlowAdmissionGate.cs)
   gives this synchronous call a
   [one-request batch](src/Trailblazer/Pathing/Search/Flow/NavigationFlowBatchWork.cs).
2. [`PrepareSearchOrCheckout`](src/Trailblazer/Pathing/Search/Flow/NavigationFlowQueryWork.cs)
   runs
   [shared admission](src/Trailblazer/Pathing/Search/Admission/NavigationQueryAdmissionWork.cs)
   and
   [endpoint resolution](src/Trailblazer/Pathing/Search/Admission/NavigationEndpointResolutionWork.cs).
   Even a warm request must establish that this agent's start is valid.
3. A current field covering that start can skip
   [reverse integration](src/Trailblazer/Pathing/Search/Flow/Integration/NavigationFlowFieldWork.cs).
   On a cache miss, the search works back from the destination. Follow
   `PublishReadyPrefix` and `TakeResult` back to the guide service.
4. The
   [payload cache](src/Trailblazer/Pathing/Search/Flow/Payloads/NavigationFlowFieldPayloadCache.cs)
   creates a separate
   [lease](src/Trailblazer/Pathing/Search/Flow/NavigationFlowFieldLease.cs) for
   each successful request. The caller disposes it. Sharing the field never
   shares the agent's cursor. For a wrong turn on a valid field, follow
   [sampling](src/Trailblazer/Pathing/Search/Flow/Sampling) from the lease.

### Trace a Scheduled request

1. [`context.Guides.Schedule`](src/Trailblazer/Pathing/Search/Guide/TrailblazerGuideService.cs)
   returns a ticket when it accepts a spatial request. Keep that ticket while
   the request is pending. Resubmitting would enqueue another order.
2. [`context.Simulate()`](src/Trailblazer/Runtime/TrailblazerWorldContext.cs)
   calls `AdvanceScheduled` after graph maintenance. Start at
   [`NavigationGuideScheduler.Advance`](src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideScheduler.cs)
   to see which requests can run this frame. Follow `.Admission` for waiting
   steering sessions, `.Flow` for the limits on sharing work and `.Planar` for
   top-down and side-view requests.
3. Inspect [`Status`](src/Trailblazer/Pathing/Search/Scheduling/NavigationGuideRequest.cs)
   after each step. For spatial Flow, call `TryTakeFlowField` on success.
   Transfer rechecks the field and can change the status to `Stale`. Use and
   dispose the lease only if the call returns true. Dispose the ticket even
   when cancelling before transfer.

Check
[endpoint tests](tests/Trailblazer.Tests/Pathing/Graph/NavigationEndpointResolutionTests.cs)
for a rejected start. For a field that went stale, run
`SparseNeighborPublication_ShouldInvalidateTheRetainedGuideAndAllowFreshAcquisition`
in the
[Flow guide tests](tests/Trailblazer.Tests/Pathing/Graph/NavigationFlowFieldGuideTests.cs).
The
[Flow benchmarks](tests/Trailblazer.Benchmarks/Pathing/NavigationFlowFieldBenchmarks.cs)
measure the field builder directly in `ColdReverseIntegration` and repeated
public requests in `WarmAgentBatch`.

## Set up, build, and test

Install the .NET SDK selected by [global.json](global.json). From the repository
root, build and test both package profiles. The default mode restores published
dependencies.

```bash
dotnet build Trailblazer.slnx -c Release
dotnet test Trailblazer.slnx -c Release --no-build
dotnet build Trailblazer.slnx -c ReleaseLean
dotnet test Trailblazer.slnx -c ReleaseLean --no-build
```

### Coordinated source development and IDE restore

For coordinated changes, place the Chronicler, FixedMathSharp, SwiftCollections,
GridForge, and Gravitas checkouts beside Trailblazer. Use the revisions in
[build-and-test.yml](.github/workflows/build-and-test.yml) to reproduce CI.

```powershell
$lsf = '-p:UseLocalLsfStack=true', '-p:DisableTransitiveProjectReferences=true', '-p:BuildInParallel=false', '-m:1'
dotnet restore Trailblazer.slnx -p:Configuration=Release @lsf
dotnet build Trailblazer.slnx -c Release --no-restore @lsf
dotnet test Trailblazer.slnx -c Release --no-build @lsf
```

For IDE restore, launch the IDE from a fresh process with the same environment
properties. See
[source mode in Releasing](docs/RELEASING.md#sibling-source-mode) for the IDE
setup and mode-switching details.

## Coverage validation

Require 100% reported line, branch and executable-method coverage for both
`Trailblazer` and `Trailblazer.Gravitas` in `Release` and `ReleaseLean`. Core
and adapter runsettings instrument their owning assembly separately. Use a fresh
results directory for each configuration and run the raw gate after both test
projects:

```powershell
dotnet test tests/Trailblazer.Tests/Trailblazer.Tests.csproj -c Release -p:UseLocalLsfStack=false --collect:"XPlat Code Coverage" --settings tests/Trailblazer.Tests/coverlet.runsettings --results-directory artifacts/coverage/Release/core
dotnet test tests/Trailblazer.Gravitas.Tests/Trailblazer.Gravitas.Tests.csproj -c Release -p:UseLocalLsfStack=false --collect:"XPlat Code Coverage" --settings tests/Trailblazer.Gravitas.Tests/coverlet.runsettings --results-directory artifacts/coverage/Release/adapter
./.assets/scripts/assert-full-coverage.ps1 -CoverageDirectory artifacts/coverage/Release
```

Repeat with `ReleaseLean` in the configuration and output paths. For coordinated
source validation, use `UseLocalLsfStack=true` and pass
`-p:DisableTransitiveProjectReferences=true -m:1` on each .NET command, as for
restore/build. Source validation does not establish released-package readiness.

The raw gate checks both assemblies in every CI test lane. See the
[complexity register](docs/complexity-exceptions.md) for complexity review.

## Check formatting and documentation

After restoring in the dependency mode you intend to check, run:

```bash
dotnet format Trailblazer.slnx --severity error --no-restore --include src tests --verify-no-changes
npx --yes prettier@3.9.5 --check .
```

Use the Release assemblies and XML comments to build the documentation site.

```bash
dotnet build Trailblazer.slnx -c Release
dotnet tool restore
dotnet tool run docfx docs/site/docfx.json --warningsAsErrors
```

Keep integration guides under [docs/site/guides](docs/site/guides) and leave
generated output under the ignored `docs/site/obj` directory. Use current public
signatures in runnable examples and label host placeholders. The
[Pages procedure](docs/RELEASING.md#pages-and-coverage) shows how to validate
the assembled site.

## Submit a focused pull request

- Follow [AGENTS.md](AGENTS.md) for deterministic behavior, ownership, and C#
  conventions. Add a regression for each bug and test the relevant boundaries.
- Update public XML, guides, and migration notes when their contracts change.
- State the behavior change, affected profiles, and commands and results in the
  PR. Link any issue or plan. See the [benchmarking guide](docs/benchmarking.md)
  if the change depends on a performance claim.
