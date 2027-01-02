# Trailblazer

![Trailblazer Icon](https://raw.githubusercontent.com/mrdav30/trailblazer/main/icon.png)

**Deterministic navigation and character control**

[![Build](https://github.com/mrdav30/Trailblazer/actions/workflows/build-and-test.yml/badge.svg?branch=main)](https://github.com/mrdav30/Trailblazer/actions/workflows/build-and-test.yml)
[![Coverage](https://mrdav30.github.io/Trailblazer/coverage/badge_branchcoverage.svg)](https://mrdav30.github.io/Trailblazer/coverage/)
[![License](https://img.shields.io/github/license/mrdav30/Trailblazer.svg)](https://github.com/mrdav30/Trailblazer/blob/main/LICENSE)
[![Documentation](https://img.shields.io/badge/docs-guides%20%26%20API-f4511e)](https://mrdav30.github.io/Trailblazer/)
[![Discord](https://img.shields.io/badge/discord-join%20community-5865F2?logo=discord&logoColor=white)](https://discord.gg/mhwK2QFNBA)

Trailblazer helps you move agents through a GridForge world in lockstep .NET
games and simulations. Plan routes, run a motor directly, or
[choose steering, motor and turning for each Navigator](https://mrdav30.github.io/Trailblazer/guides/Navigator.html#choose-controller-modules).

- Find an A\* route for one agent or share a flow field across a crowd.
- Guide walking, flying, and swimming agents on the same map.
- [Follow a route with your own vehicle controller](https://mrdav30.github.io/Trailblazer/guides/NavSteering.html).
- [Aim a turret or turn a character](https://mrdav30.github.io/Trailblazer/guides/NavTurning.html)
  without a map or motor. On a route,
  [turn before moving](https://mrdav30.github.io/Trailblazer/guides/NavTurning.html#turn-before-moving)
  at each corner.
- [Assign distinct workstations](https://mrdav30.github.io/Trailblazer/guides/Navigator.html#assign-seven-stations-to-ten-workers)
  to a top-down or spatial squad.
- Use your own collision resolver or connect Gravitas for 2D and 3D movement.

## Install

Choose one package for your project.

| Profile                   | Install                               |
| ------------------------- | ------------------------------------- |
| Standard                  | `dotnet add package Trailblazer`      |
| Lean (without MemoryPack) | `dotnet add package Trailblazer.Lean` |

Trailblazer targets .NET Standard 2.1 and .NET 10. Compare the Standard and Lean
profiles and their optional Gravitas adapters in the
[package table](https://mrdav30.github.io/Trailblazer/#package-family).

## Get started

- [Create a world and request your first route](https://mrdav30.github.io/Trailblazer/guides/GettingStarted.html)
- [Browse the navigation, controller, and serialization guides](https://mrdav30.github.io/Trailblazer/guides/)
- [Integrate Gravitas collision and movement](https://mrdav30.github.io/Trailblazer/guides/Gravitas.html)
- [API reference](https://mrdav30.github.io/Trailblazer/api/Trailblazer.html)
- [Migration guide](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md)
- [Contributing and finding the code](https://github.com/mrdav30/Trailblazer/blob/main/CONTRIBUTING.md#find-the-code)

Trailblazer is available under the
[MIT License](https://github.com/mrdav30/Trailblazer/blob/main/LICENSE). See the
[notice](https://github.com/mrdav30/Trailblazer/blob/main/NOTICE) for branding
and redistribution terms.
