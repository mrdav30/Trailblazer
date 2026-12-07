# Trailblazer.Gravitas

Connect Trailblazer Navigators to host-owned Gravitas kinematic bodies in 2D and
3D. Prepare the Navigator targets, resolve all bodies together, then commit the
motion Gravitas accepted. Use this adapter when guided movement needs collision
and ground support in a deterministic fixed-step simulation.

## Install

Choose the package that matches your Trailblazer and Gravitas family. Both
target .NET Standard 2.1 and .NET 10 and bring in the matching core Trailblazer
package.

**Standard** with JSON and MemoryPack support.

```bash
dotnet add package Trailblazer.Gravitas
```

**Lean** with JSON support.

```bash
dotnet add package Trailblazer.Gravitas.Lean
```

## Get started

- [Create bodies and wire the fixed-frame host loop](https://mrdav30.github.io/Trailblazer/guides/Gravitas.html)
- [Planar setup and support](https://mrdav30.github.io/Trailblazer/guides/Gravitas.html#native-planar-bodies)
- [2D adapter API](https://mrdav30.github.io/Trailblazer/api/Trailblazer.Navigation.GravitasNavigator2D.html)
- [3D adapter API](https://mrdav30.github.io/Trailblazer/api/Trailblazer.Navigation.GravitasNavigator3D.html)
- [Migration guide](https://github.com/mrdav30/Trailblazer/blob/main/docs/MIGRATION.md)
