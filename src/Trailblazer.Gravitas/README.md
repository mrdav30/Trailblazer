# Trailblazer.Gravitas

Connect Trailblazer Navigators to host-owned Gravitas kinematic bodies in 2D and
3D. Prepare the Navigator targets, resolve all bodies together, then commit the
motion Gravitas accepted. Use this adapter when guided movement needs collision
and ground support in a deterministic fixed-step simulation.

## Install

```bash
dotnet add package Trailblazer.Gravitas
```

The adapter targets .NET Standard 2.1 and .NET 10 and installs the matching
Trailblazer and Gravitas packages. See the
[package table](https://mrdav30.github.io/Trailblazer/#package-family).

## Get started

- [Create bodies and wire the fixed-frame host loop](https://mrdav30.github.io/Trailblazer/guides/Gravitas.html)
- [Planar setup and support](https://mrdav30.github.io/Trailblazer/guides/Gravitas.html#native-planar-bodies)
- [2D adapter API](https://mrdav30.github.io/Trailblazer/api/Trailblazer.Navigation.GravitasNavigator2D.html)
- [3D adapter API](https://mrdav30.github.io/Trailblazer/api/Trailblazer.Navigation.GravitasNavigator3D.html)
- [Find the controller and adapter tests](https://github.com/mrdav30/Trailblazer/blob/main/CONTRIBUTING.md#find-the-code)
- [Migration guide](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md)
