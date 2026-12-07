# Contributing to Trailblazer

Check the [issue tracker](docs/feature-work/issue-tracker.md) and
[GitHub issues](https://github.com/mrdav30/Trailblazer/issues) before reporting
a bug. Include the package version and profile, expected and observed behavior,
and a minimal reproduction. Discuss substantial API, serialization, or
performance changes before implementation. See [Support](.github/SUPPORT.md) for
usage questions and [Security](SECURITY.md) for private vulnerability reports.
Follow the [Code of Conduct](CODE_OF_CONDUCT.md).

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
