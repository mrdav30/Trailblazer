# Trailblazer Benchmarks

Use these BenchmarkDotNet workloads to measure Trailblazer path queries, map
publication, and complete controller frames. They help contributors isolate
navigation costs and check that a change preserves route or replay behavior.

From the repository root, use the .NET SDK in [global.json](../../global.json)
and list the available workloads:

```bash
dotnet run --project tests/Trailblazer.Benchmarks -c Release -- list
```

Run a quick guide-service smoke check:

```bash
dotnet run --project tests/Trailblazer.Benchmarks -c Release -- navigation-guide-service --job short --inProcess
```

Use the [whole-crowd replays](../../docs/benchmarking.md#whole-crowd-replays)
to follow walkers from order submission through arrival and compare
repeated runs before timing a change.

See the [benchmarking guide](../../docs/benchmarking.md) for workload inputs,
source and package modes, standalone captures, and acceptance criteria. Use the
[benchmark backlog](../../docs/feature-work/benchmark-signal-hardening-backlog.md)
to report measured signals. The
[pathing guide](https://mrdav30.github.io/Trailblazer/guides/Pathing.html) and
[API reference](https://mrdav30.github.io/Trailblazer/api/Trailblazer.html)
describe the behavior under measurement.
