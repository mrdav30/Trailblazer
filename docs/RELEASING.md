# Releasing Trailblazer

## Branch validation and dependency order

The [build workflow](../.github/workflows/build-and-test.yml) tests Windows and
Linux in `Release` and `ReleaseLean`. Pushes to `develop` and PRs targeting
`develop` use the immutable sibling commits in the workflow. PRs targeting
`main` and the release job use published NuGet dependencies. Match the source
pins to the Gravitas release's dependency closure and verify the source lane
independently.

Release Chronicler and FixedMathSharp first, followed by SwiftCollections,
GridForge, Gravitas, and finally Trailblazer. Restore and build both Trailblazer
profiles in normal package mode. Inspect resolved dependencies for each target
framework and confirm that every direct pin agrees with NuGet's resolved graph.
Use published NuGet packages for upstreams. When testing unpublished Trailblazer
artifacts, use an isolated cache and source mapping.

## Sibling source mode

`Directory.Build.props` controls source assembly and package identities.
Trailblazer and the adapter use `0.0.0-tb-local-lsf` in source mode. The sibling
projects use their own labels, with assembly and file versions at `0.0.0.0`.
Source-mode NuGet output is for local builds.

For VS Code design-time restore, fully exit **all VS Code windows** first, then
run the following from an external PowerShell terminal at the Trailblazer root:

```powershell
$env:UseLocalLsfStack = 'true'
$env:DisableTransitiveProjectReferences = 'true'
dotnet restore Trailblazer.slnx -p:Configuration=Debug -p:BuildInParallel=false -m:1
dotnet build Trailblazer.slnx -c Debug --no-restore -p:BuildInParallel=false -m:1
code .
```

The new IDE process and its child services inherit the source-mode variables. To
switch back to package mode, close the IDE and relaunch it from a shell without
them. Use the same mode for restore and build. In a source-enabled shell, pass
`-p:UseLocalLsfStack=false` explicitly for package validation. A
repository-local property can leave sibling restores in package mode.

## Package release

A published GitHub release starts the
[NuGet workflow](../.github/workflows/publish-nuget.yml). GitVersion derives the
package version and the workflow checks it against the release tag. It builds
and tests Standard and Lean, checks that all eight package and symbol artifacts
were produced at that version, and publishes to NuGet using trusted publishing.

Before publishing the GitHub release, inspect the candidate `.nupkg` files for
`Trailblazer`, `Trailblazer.Lean`, `Trailblazer.Gravitas`, and
`Trailblazer.Gravitas.Lean`. Check each included README, icon, license,
`netstandard2.1` and `net10.0` library folder, and matching dependency group.
The Gravitas NuGet packages carry their own adapter assembly and declare the
matching core and physics packages as dependencies. If a host bundles DLLs, use
one complete restored output for its target and profile. See
[Migration](MIGRATION.md) for the consumer steps.

After the NuGet publish, the workflow announces the release through
[Discord](../.github/workflows/github-releases-to-discord.yml). The release
channel webhook uses the repository Actions secret `WEBHOOK_URL`.

## Local core ZIPs

With Git history and tags available and `dotnet-gitversion` on your path, run
the [archive helper](../.assets/scripts/set-version-and-build.ps1) from the
repository root. The checkout directory can have any name.

```powershell
pwsh -File .assets/scripts/set-version-and-build.ps1
```

The helper builds the core project against NuGet packages even in a
source-enabled shell. It uses fresh build directories and leaves ordinary `bin`
and `obj` outputs alone. It stages all four ZIPs before replacing any previous
archives. If a build or validation fails, fix the reported error before using
the files in `artifacts/releases`.

Expect `Trailblazer-v<MajorMinorPatch>-<framework>-<profile>.zip` for
`netstandard2.1` and `net10.0` with both `release` and `releaselean`. Check the
assembly version, XML, symbols and bundled DLLs against the matching
`.deps.json`. Use the NuGet workflow above for the Gravitas adapter and
full-solution release checks.

## Pages and coverage

A successful `main` push triggers the
[coverage workflow](../.github/workflows/coverage.yml), which checks out the
tested commit. Reproduce the
[coverage run](../CONTRIBUTING.md#coverage-validation) with fresh core and
adapter results in `artifacts/coverage/Release`. The raw Cobertura gate enforces
full coverage before ReportGenerator creates the report. Build DocFX with
warnings treated as errors, using the Standard `net10.0` DLL and adjacent XML
for each assembly.

Generate the report and assemble it with the built site. Use a fresh Pages
directory.

```powershell
reportgenerator "-reports:artifacts/coverage/Release/**/coverage.cobertura.xml" "-targetdir:artifacts/coverage-report" "-reporttypes:Html;MarkdownSummaryGithub;Badges;JsonSummary"
New-Item -ItemType Directory artifacts/pages/coverage -Force
Copy-Item docs/site/obj/_site/* artifacts/pages -Recurse
Copy-Item artifacts/coverage-report/* artifacts/pages/coverage -Recurse
python .assets/scripts/check-pages.py artifacts/pages docs/site/guides
```

Pages serves the landing page, guides, and API reference at the site root, with
the generated report under `/coverage/`. Keep those reader links stable when the
source layout changes.

### v2.0.0 Pages route comparison

The December 6, 2026 capture found the deployed guides on the GitHub wiki. The
assembled site adds the DocFX guides under `/guides/`. The ten captured wiki
guide pages have matching guide sections in the new output, and the wiki home
keeps its existing address.

The assembled artifact contains all 129 captured `/api/` paths and all 251
captured `/coverage/` paths. The landing page keeps the former
`#part-of-the-lsf-stack` fragment. The v2 API changes retire 25 generated member
fragments across 12 API pages. The replacement APIs and record requirements are
in [Migration](MIGRATION.md). Of the 70,617 captured coverage fragments, 54,927
match the regenerated report. Coverage section and source-line fragments depend
on the report generator and code layout.
