using System;
using System.Diagnostics;
using System.Text.Json;
using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Benchmarks.Pathing;

/// <summary>Measures identical scheduled orders on the tolled line from benchmark 070.</summary>
internal static class NavigationIdenticalOrdersCapture
{
    public static int Run(int repetitions)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(repetitions, 1);
        foreach (var algorithm in new[] { PathAlgorithm.AStar, PathAlgorithm.FlowField })
            foreach (int readers in new[] { 64, 1_000 })
            {
                Replay? cold = null, warm = null;
                for (int i = 0; i < repetitions; i++)
                    Capture(algorithm, readers, i + 1, ref cold, ref warm);
            }
        return 0;
    }

    private static void Capture(PathAlgorithm algorithm, int readers, int repetition, ref Replay? cold, ref Replay? warm)
    {
        int waves = readers == 64 ? 80 : 5;
        int warmup = readers == 64 ? 20 : 2;
        var samples = new Timing[waves];
        var frameTicks = new long[10_000];
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        using var context = TrailblazerWorldContext.CreateOwned(settings: Settings(readers + 4));
        context.SetFrameRate(32);
        PathQuery query = PublishLine(context, algorithm);
        var tickets = new NavigationGuideRequest[readers];
        long setupTicks = Stopwatch.GetTimestamp() - start;
        long setupBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // The cold wave is the first of the original 20/2 warmups. Keep it separate.
        Timing firstUse = default;
        for (int wave = -warmup; wave < waves; wave++)
        {
            Replay result = Measure(context, query, tickets, frameTicks, out Timing timing);
            bool first = wave == -warmup;
            if (first)
            {
                firstUse = timing;
                cold ??= result;
            }
            else
                warm ??= result;
            if (result != (first ? cold : warm) || result.Builds != (first ? 1 : 0)
                || result.Builds + result.CacheHits + result.SharedFollowers != readers)
                throw new InvalidOperationException($"Unexpected {algorithm}/{readers} replay at wave {wave}: {result}.");
            if (wave >= 0)
                samples[wave] = timing;
        }
        Console.WriteLine("IDENTICAL_ORDERS " + JsonSerializer.Serialize(new
        {
            algorithm = algorithm.ToString(),
            readers,
            repetition,
            stopwatchFrequency = Stopwatch.Frequency,
            setupTicks,
            setupBytes,
            warmup,
            cold,
            firstUse,
            warm,
            samples
        }, JsonSerializerOptions.Web));
    }

    private static Replay Measure(TrailblazerWorldContext context, PathQuery query, NavigationGuideRequest[] tickets,
        long[] frameTicks, out Timing timing)
    {
        var aStar = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        var flow = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        var counters = query.Algorithm == PathAlgorithm.AStar ? aStar.AcquisitionDiagnostics : flow.AcquisitionDiagnostics;
        long builds = counters.BuildStarts, hits = counters.CacheCheckoutHits, followers = counters.SharedFollowerCheckouts;
        long lookups = counters.LookupProbes, candidates = counters.EndpointCandidates, nodes = counters.ExpandedNodes;
        int completed = 0, first = 0, frames = 0;
        long hash = 7;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        long frameStart = started;
        for (int i = 0; i < tickets.Length; i++)
            if (context.Guides.Schedule(query, out tickets[i]) != NavigationGuideStatus.Pending)
                throw new InvalidOperationException($"Order {i} was refused.");

        // Collect the ready prefix in submission order. Include submission in frame one.
        while (completed < tickets.Length && frames < frameTicks.Length)
        {
            context.Simulate();
            while (completed < tickets.Length && tickets[completed].Status != NavigationGuideStatus.Pending)
            {
                using var ticket = tickets[completed];
                if (TakeCost(ticket) != (Fixed64)11)
                    throw new InvalidOperationException($"Order {completed} did not pay the unit toll.");
                completed++;
            }
            context.LateSimulate();
            frameTicks[frames++] = Stopwatch.GetTimestamp() - frameStart;
            if (first == 0 && completed > 0)
                first = frames;
            hash = unchecked(hash * 31 + completed + frames * 7);
            frameStart = Stopwatch.GetTimestamp();
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (completed != tickets.Length || context.Guides.Scheduler.RetainedRequestCount != 0
            || aStar.ActiveLeaseCount != 0 || flow.ActiveLeaseCount != 0
            || aStar.ReservedPayloadBytes != 0 || flow.ReservedPayloadBytes != 0)
            throw new InvalidOperationException($"Identical orders failed to drain after {frames} frames.");
        Array.Sort(frameTicks, 0, frames);
        timing = new Timing(frameStart - started, bytes, frameTicks[(frames - 1) / 2], frameTicks[frames - 1]);
        return new Replay(first, frames, hash, counters.BuildStarts - builds, counters.CacheCheckoutHits - hits,
            counters.SharedFollowerCheckouts - followers, counters.LookupProbes - lookups,
            counters.EndpointCandidates - candidates, counters.ExpandedNodes - nodes);
    }

    private static Fixed64 TakeCost(NavigationGuideRequest ticket)
    {
        if (ticket.Algorithm == PathAlgorithm.FlowField && ticket.TryTakeFlowField(out var field))
        {
            using var lease = field.Value;
            return lease.OriginIntegrationCost;
        }
        if (ticket.Algorithm == PathAlgorithm.AStar && ticket.TryTakeGuide(out var guide))
        {
            using var lease = guide.Value;
            return lease.TotalCost;
        }
        throw new InvalidOperationException($"Could not transfer {ticket.Algorithm} order: {ticket.Status}.");
    }

    private static PathQuery PublishLine(TrailblazerWorldContext context, PathAlgorithm algorithm)
    {
        const string mapId = "route";
        var grid = NavigationGraphBenchmarkScenario.CreateConfiguration(18, 5);
        if (!context.World.TryAddGrid(grid, out _) || !grid.TryNormalize(out var binding))
            throw new InvalidOperationException("Could not create the line grid.");
        var builder = new NavigationMapBuilder(mapId, binding);
        for (int x = 0; x <= 16; x++)
            builder.AddCell(new VoxelIndex(x, 0, 1), new NavigationCell(TraversalMedia.Solid, TraversalCapability.None,
                default, x == 2 ? Fixed64.One : Fixed64.Zero, (Fixed64)4, (Fixed64)4));
        var map = new NavigationMapCommitOperation(new PreparedNavigationMap(builder.Build(), 1),
            OverlayReplacementPolicy.Clear, 1, context.FrameCount + 1);
        var key = new NavigationAreaPolicyKey(mapId, 1);
        var policy = new NavigationAreaPolicyCommitOperation(new NavigationAreaPolicy(key,
            new[] { new NavigationAreaRule(true, Fixed64.Zero) }), 2, context.FrameCount + 1);
        if (!context.Pathing.Admit(map) || !context.Pathing.Admit(policy))
            throw new InvalidOperationException("Line map or policy refused.");
        for (int i = 0; i < 4_096 && (map.Receipt.Status == NavigationOperationStatus.Pending
            || policy.Receipt.Status == NavigationOperationStatus.Pending); i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        if (map.Receipt.Status != NavigationOperationStatus.Applied || policy.Receipt.Status != NavigationOperationStatus.Applied)
            throw new InvalidOperationException("Line map or policy publication failed.");

        NavigationEndpoint Endpoint(int x) => new(
            NavigationGraphBenchmarkScenario.GetFoot(binding, new VoxelIndex(x, 0, 1)), mapId);
        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Zero, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var budget = new NavigationWorkBudget(65_536, 256, 256, 8_192, 1_024, 1_024, 1_024, 1_024, 65_536, 65_536, 64);
        return new PathQuery(Endpoint(10), Endpoint(0), profile, key, new TraversalIntent(TraversalMedium.Solid,
            TraversalMedia.Solid), algorithm, budget, allowTransitions: false);
    }

    private static TrailblazerWorldContextSettings Settings(int capacity)
    {
        // Match the original single search slot and independent 4 MiB A* / 256 MiB Flow reader pools.
        var scheduling = new NavigationSchedulingSettings(capacity, 1_048_576,
            endpointCandidateStepLimit: 8, operationStepLimit: 64);
        var query = new NavigationQueryLimits(
            maxBatchItems: 8, maxBatchDescriptorBytes: 65_536, maxConcurrentNavigationQueries: 1,
            aStarWorkspaceMapCapacity: 16, aStarWorkspaceEndpointPageCapacity: 512,
            aStarWorkspaceComponentCapacity: 512, aStarWorkspaceNodeCapacity: 256,
            maxAStarCacheEntries: 128, maxAStarReusablePayloadBytes: 16_777_216, maxAStarSinglePayloadBytes: 1_163_576,
            maxAStarActivePayloadBytes: 4_194_304, maxAStarActivePayloadLeases: capacity,
            flowWorkspaceMapCapacity: 16, flowWorkspaceEndpointPageCapacity: 512,
            flowWorkspaceComponentCapacity: 512, flowWorkspaceNodeCapacity: 256,
            rayWorkspaceCoveredAddressCapacity: 4_096, rayWorkspaceTraceIntervalCapacity: 4_096,
            aStarWorkspaceGuidePointCapacity: 511, maxFlowCacheEntries: 128,
            maxFlowReusablePayloadBytes: 33_554_432, maxFlowSinglePayloadBytes: 1_016_120,
            maxFlowActivePayloadBytes: 268_435_456, maxFlowActivePayloadLeases: capacity);
        return NavigationCrowdScene.WithLimits(query, scheduling);
    }

    private readonly record struct Timing(long Ticks, long Bytes, long MedianFrameTicks, long PeakFrameTicks);
    private readonly record struct Replay(int First, int Last, long Hash, long Builds, long CacheHits,
        long SharedFollowers, long LookupProbes, long EndpointCandidates, long ExpandedNodes);
}
