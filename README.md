# Trailblazer

![Trailblazer Icon](https://raw.githubusercontent.com/mrdav30/trailblazer/main/icon.png)

**Deterministic navigation and character control for lockstep simulations and
games.**

[![Build](https://github.com/mrdav30/Trailblazer/actions/workflows/build-and-test.yml/badge.svg)](https://github.com/mrdav30/Trailblazer/actions/workflows/build-and-test.yml)
[![Coverage](https://mrdav30.github.io/Trailblazer/coverage/badge_branchcoverage.svg)](https://mrdav30.github.io/Trailblazer/coverage/)
[![NuGet](https://img.shields.io/nuget/v/Trailblazer.svg)](https://www.nuget.org/packages/Trailblazer)
[![License](https://img.shields.io/github/license/mrdav30/Trailblazer.svg)](https://github.com/mrdav30/Trailblazer/blob/main/LICENSE)
[![Documentation](https://img.shields.io/badge/docs-guides%20%26%20API-f4511e)](https://mrdav30.github.io/Trailblazer/)
[![Discord](https://img.shields.io/badge/discord-join%20community-5865F2?logo=discord&logoColor=white)](https://discord.gg/mhwK2QFNBA)

Trailblazer provides deterministic navigation and character control for .NET
lockstep games and simulations. Publish immutable navigation maps over a
GridForge world, request an A\* route for one agent or a flow field for many,
and feed the result into an optional Navigator. Grounded, flying, and swimming
agents share the same pathing model. For controller-only use, drive a planar or
spatial motor directly. The host runs the fixed-step loop and owns collision
resolution, animation, and actions such as ladders and teleports.

## Install

Packages target .NET Standard 2.1 and .NET 10. Choose one package family across
your LSF dependencies.

**Standard** supports JSON and MemoryPack snapshots.

```bash
dotnet add package Trailblazer
```

**Lean** supports JSON snapshots.

```bash
dotnet add package Trailblazer.Lean
```

For collision-backed 2D or 3D movement, add
[`Trailblazer.Gravitas`](https://www.nuget.org/packages/Trailblazer.Gravitas) or
[`Trailblazer.Gravitas.Lean`](https://www.nuget.org/packages/Trailblazer.Gravitas.Lean)
in the same family.

## Get started

- [Create a world and request your first route](https://mrdav30.github.io/Trailblazer/guides/GettingStarted.html)
- [Browse the navigation, controller, and serialization guides](https://mrdav30.github.io/Trailblazer/guides/)
- [Integrate Gravitas collision and movement](https://mrdav30.github.io/Trailblazer/guides/Gravitas.html)
- [API reference](https://mrdav30.github.io/Trailblazer/api/Trailblazer.html)
- [Migration guide](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md)
- [Contributing](https://github.com/mrdav30/Trailblazer/blob/main/CONTRIBUTING.md)

Trailblazer is available under the
[MIT License](https://github.com/mrdav30/Trailblazer/blob/main/LICENSE). See the
[notice](https://github.com/mrdav30/Trailblazer/blob/main/NOTICE) for branding
and redistribution terms.
