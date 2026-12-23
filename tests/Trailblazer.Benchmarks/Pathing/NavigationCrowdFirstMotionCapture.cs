using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using FixedMathSharp;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;

namespace Trailblazer.Benchmarks.Pathing;

/// <summary>Measures scheduled trek submission through first committed guided displacement.</summary>
internal static class NavigationCrowdFirstMotionCapture
{
    private const int Width = 48;
    private const int Length = 36;
    private const int MaximumFrames = 65_536;
    private const int FrameRate = 32;
    private const string MapId = "crowd-first-motion";

    private static readonly NavigationSchedulingSettings LargerQueue = new(
        maxRetainedRequests: 512, maxRetainedDescriptorBytes: 262_144);
    private static readonly NavigationSchedulingSettings LargerSlices = new(
        maxRetainedRequests: 512, maxRetainedDescriptorBytes: 262_144, lookupStepLimit: 65_536,
        endpointCandidateStepLimit: 128, nodeStepLimit: 4_096, edgeStepLimit: 8_192, operationStepLimit: 256);

    internal static int Run(int launch, string selection)
    {
        using Process process = Process.GetCurrentProcess();
        process.PriorityClass = ProcessPriorityClass.BelowNormal;
        Console.WriteLine("CROWD_FIRST_MOTION_RUNTIME " + JsonSerializer.Serialize(new
        {
            launch,
            runtime = Environment.Version.ToString(),
            benchmark = typeof(NavigationCrowdFirstMotionCapture).Assembly.Location,
            core = typeof(Navigator).Assembly.Location
        }));

        (string Name, int Count, int PerFrame, bool Distinct)[] workloads =
        [
            ("Single", 1, 1, false), ("Shared", 100, 100, false),
            ("Distinct", 100, 100, true), ("Staggered", 100, 10, false), ("Shared500", 500, 500, false)
        ];
        (string Name, NavigationSchedulingSettings Settings)[] budgets =
        [
            ("Default", NavigationSchedulingSettings.Default), ("LargerQueue", LargerQueue), ("LargerSlices", LargerSlices)
        ];
        PathAlgorithm[] algorithms = [PathAlgorithm.AStar, PathAlgorithm.FlowField];
        foreach (PathAlgorithm algorithm in algorithms)
            Capture(launch, "Warmup", algorithm, "Shared", 100, 100, false, "LargerSlices", LargerSlices);
        if (launch % 2 == 0)
        {
            Array.Reverse(workloads);
            Array.Reverse(budgets);
            Array.Reverse(algorithms);
        }

        int cases = 0;
        foreach (PathAlgorithm algorithm in algorithms)
        foreach (var workload in workloads)
        foreach (var budget in budgets)
        {
            if ((selection != null && selection != workload.Name)
                || (budget.Name == "LargerQueue" && workload.Name != "Shared"))
                continue;
            Capture(launch, "Actual", algorithm, workload.Name, workload.Count, workload.PerFrame,
                workload.Distinct, budget.Name, budget.Settings);
            cases++;
        }
        Require(cases != 0, "No crowd first-motion cases selected.");
        Console.WriteLine($"CROWD_FIRST_MOTION_COMPLETE launch={launch} cases={cases} warmup=2");
        return 0;
    }

    private static void Capture(int launch, string stage, PathAlgorithm algorithm, string workload, int count,
        int perFrame, bool distinct, string budgetName, NavigationSchedulingSettings scheduling)
    {
        var fixture = new BenchmarkPathFixture();
        var agents = new BenchmarkNavigator[count];
        var queries = new PathQuery[count];
        try
        {
            var configuration = NavigationGraphBenchmarkScenario.CreateConfiguration(Width, Length);
            fixture.Setup(configuration, NavigationGraphBenchmarkScenario.CreateSettings(
                Width * Length, concurrentQueries: 1, cacheEntries: count, activeLeaseCapacity: count, scheduling: scheduling));
            var context = fixture.Context;
            context.SetFrameRate(FrameRate);
            var queryBudget = new NavigationWorkBudget(10_240_000, 16, 10_000, 320_000, 0, 0, 0, 0, 160_000, 320_000, 1_024);
            PathQuery template = NavigationGraphBenchmarkScenario.Publish(
                fixture, configuration, MapId, Width, Length, queryBudget, includeCell: (x, z) => x != 24 || z >= 31);
            Require(configuration.TryNormalize(out var binding), "Invalid crowd grid configuration.");
            for (int i = 0; i < count; i++)
            {
                Vector3d start = NavigationGraphBenchmarkScenario.GetFoot(binding, new VoxelIndex(2 + i % 20, 0, 2 + i / 20));
                var endCell = distinct ? new VoxelIndex(29 + i % 15, 0, 3 + i / 15) : new VoxelIndex(43, 0, 15);
                Vector3d end = NavigationGraphBenchmarkScenario.GetFoot(binding, endCell);
                queries[i] = new PathQuery(new NavigationEndpoint(start, MapId), new NavigationEndpoint(end, MapId),
                    template.Agent, template.AreaPolicy, template.Traversal, algorithm, queryBudget, allowTransitions: false);
                Require(context.Guides.TryGetDirectHeading(queries[i], start, out _) == NavigationRayStatus.Blocked,
                    "The wall must block each original direct route.");
                var agent = new BenchmarkNavigator(context, start, template.Agent, i);
                agents[i] = agent;
                agent.PrepareFrame();
                agent.Steering.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
                agent.Steering.ConfigurePathRechecks(16, i % 16);
                agent.Steering.GroupFactor = Fixed64.Zero;
            }
            Require(context.Guides.Scheduler.RetainedRequestCount == 0, "Capture must start with an empty queue.");
            var aStarCache = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
            var flowCache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
            Require(aStarCache.Count == 0 && flowCache.Count == 0, "Capture must start with cold payload caches.");
            var diagnostics = algorithm == PathAlgorithm.AStar ? aStarCache.AcquisitionDiagnostics : flowCache.AcquisitionDiagnostics;

            var submitted = new int[count];
            var admitted = new int[count];
            var adopted = new int[count];
            var firstMotion = new int[count];
            var failure = new string[count];
            var sawCapacity = new bool[count];
            var ticks = new long[MaximumFrames];
            var bytes = new long[MaximumFrames];
            var collections = new int[MaximumFrames];
            var operations = new int[MaximumFrames];
            var retained = new int[MaximumFrames];
            int started = 0, finished = 0, frames = 0;
            long hash = 1_469_598_103_934_665_603L;
            for (int frame = 1; frame <= MaximumFrames && finished < count; frame++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long timestamp = Stopwatch.GetTimestamp();
                int end = Math.Min(started + perFrame, count);
                for (; started < end; started++)
                {
                    submitted[started] = frame;
                    agents[started].ApplyGuidedTrekRequest(queries[started], TrekSpeed.Slow);
                }

                context.Simulate();
                foreach (BenchmarkNavigator agent in agents)
                {
                    agent.Simulate();
                    agent.LateSimulate();
                }
                context.LateSimulate();
                ticks[frame - 1] = Stopwatch.GetTimestamp() - timestamp;
                bytes[frame - 1] = GC.GetAllocatedBytesForCurrentThread() - before;
                collections[frame - 1] = (GC.CollectionCount(0) != g0 ? 1 : 0)
                    | (GC.CollectionCount(1) != g1 ? 2 : 0) | (GC.CollectionCount(2) != g2 ? 4 : 0);
                operations[frame - 1] = context.Guides.Scheduler.LastFrameOperationCount;
                retained[frame - 1] = context.Guides.Scheduler.RetainedRequestCount;
                frames = frame;

                for (int i = 0; i < count; i++)
                {
                    BenchmarkNavigator agent = agents[i];
                    Vector3d position = agent.Position;
                    hash = Fold(Fold(hash, position.X.m_rawValue), position.Z.m_rawValue);
                    if (i >= started || firstMotion[i] != 0 || failure[i] != null)
                        continue;

                    NavigationGuideStatus? status = agent.Steering.LastAcquisitionStatus;
                    if (status == NavigationGuideStatus.Pending && admitted[i] == 0)
                        admitted[i] = frame;
                    if (status == NavigationGuideStatus.CapacityExceeded)
                        sawCapacity[i] = true;
                    if (agent.Steering.HasNavigationGuidance && adopted[i] == 0)
                        adopted[i] = frame;

                    if (position.X != agent.LastPosition.X || position.Z != agent.LastPosition.Z)
                    {
                        bool valid = adopted[i] != 0 && agent.Steering.HasNavigationGuidance
                            && agent.Steering.TargetDirection != Vector3d.Zero
                            && agent.LastCommittedCell is { } committed && committed.SimulationFrame == context.FrameCount
                            && committed.Address.MapId == MapId && committed.Medium == TraversalMedium.Solid
                            && NavigatorOccupancyTracker.TryResolveVoxel(fixture.World, position, out _, out Voxel voxel)
                            && voxel.Index == committed.Address.Index
                            && GridOccupantManager.TryGetOccupancyTicket(fixture.World, agent, voxel.WorldIndex, out _);
                        if (!valid)
                            throw new InvalidOperationException($"Frame {frame}, agent {i}: first displacement lacked guided committed occupancy.");
                        firstMotion[i] = frame;
                        finished++;
                    }
                    else if (agent.Steering.IsAtDestination || !agent.IsGuided)
                    {
                        failure[i] = status?.ToString() ?? "NoGuidedIntent";
                        finished++;
                    }
                }
            }

            Require(stage != "Warmup" || firstMotion.All(frame => frame != 0), "Warmup could not move all agents.");
            Console.WriteLine("CROWD_FIRST_MOTION_SAMPLES " + JsonSerializer.Serialize(new
            {
                launch, stage, workload, algorithm = algorithm.ToString(), budgetName, scheduling, queryBudget,
                count, perFrame, distinct, frames, frameRate = FrameRate, maximumFrames = MaximumFrames,
                stopwatchFrequency = Stopwatch.Frequency, submitted, admitted, adopted, firstMotion, failure,
                censored = count - finished,
                statusAtEnd = Array.ConvertAll(agents, agent => agent.Steering.LastAcquisitionStatus?.ToString()),
                sawCapacity, ticks = ticks.AsSpan(0, frames).ToArray(), bytes = bytes.AsSpan(0, frames).ToArray(),
                collections = collections.AsSpan(0, frames).ToArray(), operations = operations.AsSpan(0, frames).ToArray(),
                retained = retained.AsSpan(0, frames).ToArray(), hash,
                builds = diagnostics.BuildStarts, cacheHits = diagnostics.CacheCheckoutHits,
                sharedFollowers = diagnostics.SharedFollowerCheckouts, coverageMisses = diagnostics.SharedCoverageMisses
            }));
        }
        finally
        {
            try
            {
                foreach (BenchmarkNavigator agent in agents)
                    agent?.Reset();
                if (fixture.Context is { } context)
                    Require(context.Guides.Scheduler.RetainedRequestCount == 0
                        && context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount == 0
                        && context.Pathing.NavigationFlowAdmissionGate.PayloadCache.ActiveLeaseCount == 0,
                        "Capture leaked scheduled requests or guide leases.");
            }
            finally { fixture.Teardown(); }
        }
    }

    private static long Fold(long hash, long value) => unchecked((hash ^ value) * 1_099_511_628_211L);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
