using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids.Storage;
using GridForge.Grids.Topology;
using GridForge.Spatial;
using Trailblazer.Pathing;
using static Trailblazer.Benchmarks.NavigationGraphBenchmarkScenario;

namespace Trailblazer.Benchmarks.Pathing;

/// <summary>Replays the D5 blocked sparse Flow wave against uncached Immediate answers.</summary>
internal static class NavigationSparseGateCapture
{
    private const string MapId = "sparse-gate";
    private const int Side = 19, Center = 9, Count = 64;

    public static int Run(int repetitions)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(repetitions);
        foreach (HexOrientation? orientation in new HexOrientation?[] { null, HexOrientation.PointyTop, HexOrientation.FlatTop })
        {
            string topology = orientation?.ToString() ?? "Rectangular";
            var reference = new (long Cost, Vector3d Terminal)[Count];
            Capture(orientation, reference, immediate: true, reverse: false);
            // The origin already recorded one component. With a second slot
            // the scheduler can replay the region without rescanning every goal.
            foreach (int componentSlots in new[] { 1, 2 })
                foreach (bool reverse in new[] { false, true })
                {
                    int[] expected = null;
                    long expectedBuilds = 0, expectedCandidates = 0;
                    for (int i = 0; i < repetitions; i++)
                    {
                        var (frames, builds, candidates, hash) = Capture(orientation, reference, false, reverse, componentSlots);
                        if (expected != null && (expectedBuilds != builds || expectedCandidates != candidates
                            || !frames.AsSpan().SequenceEqual(expected)))
                            throw new InvalidOperationException($"Sparse Flow replay changed for {topology}, reverse={reverse}.");
                        expected = frames;
                        expectedBuilds = builds;
                        expectedCandidates = candidates;
                        Console.WriteLine("SPARSE_GATE " + JsonSerializer.Serialize(new
                        {
                            topology,
                            componentSlots,
                            order = reverse ? "reverse" : "forward",
                            repetition = i + 1,
                            first = frames.Min(),
                            last = frames.Max(),
                            builds,
                            candidates,
                            hash,
                            frames
                        }));
                    }
                }
        }
        return 0;
    }

    private static (int[] Frames, long Builds, long Candidates, long Hash) Capture(
        HexOrientation? orientation, (long Cost, Vector3d Terminal)[] reference, bool immediate, bool reverse, int componentSlots = 1)
    {
        var fixture = new BenchmarkPathFixture();
        var tickets = new NavigationGuideRequest[Count];
        var leases = new NavigationFlowFieldLease?[Count];
        var frames = new int[Count];
        try
        {
            fixture.Setup(settings: CreateSettings(2_048, concurrentQueries: 1, cacheEntries: immediate ? 0 : 128,
                activeLeaseCapacity: 128, scheduling: new NavigationSchedulingSettings(lookupStepLimit: 240, endpointCandidateStepLimit: 32),
                flowComponentCapacity: componentSlots));
            var context = fixture.Context;
            var queries = PublishGate(fixture, orientation);
            var cache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
            long hash = 1_469_598_103_934_665_603L;
            try
            {
                if (!immediate)
                {
                    for (int n = 0; n < Count; n++)
                    {
                        int i = reverse ? Count - 1 - n : n;
                        var status = context.Guides.Schedule(queries[i], out tickets[i]);
                        if (status != NavigationGuideStatus.Pending)
                            throw new InvalidOperationException($"Sparse Flow submission {i} failed with {status}.");
                    }
                    int pending = Count;
                    for (int frame = 1; frame <= 4_096 && pending > 0; frame++)
                    {
                        context.Simulate();
                        context.LateSimulate();
                        for (int i = 0; i < Count; i++)
                        {
                            if (frames[i] != 0 || tickets[i].Status == NavigationGuideStatus.Pending)
                                continue;
                            if (!tickets[i].TryTakeFlowField(out leases[i]))
                                throw new InvalidOperationException($"Sparse Flow transfer {i} failed with {tickets[i].Status}.");
                            frames[i] = frame;
                            pending--;
                        }
                    }
                    if (pending != 0)
                        throw new InvalidOperationException($"{pending} sparse Flow tickets timed out.");
                }

                // Hold the entire scheduled wave. Compare and hash in actor order regardless of submission.
                for (int i = 0; i < Count; i++)
                {
                    if (immediate)
                    {
                        var status = context.Guides.RequestFlowField(queries[i], out leases[i]);
                        if (status != NavigationGuideStatus.Success)
                            throw new InvalidOperationException($"Immediate sparse Flow {i} failed with {status}.");
                    }
                    var lease = leases[i].Value;
                    long cost = lease.OriginIntegrationCost.m_rawValue;
                    Vector3d terminal = Follow(lease, queries[i].Start.Position, context.Settings.GuideSampleBudget);
                    if (immediate)
                        reference[i] = (cost, terminal);
                    else if (reference[i] != (cost, terminal))
                        throw new InvalidOperationException($"Sparse Flow {i} disagreed with Immediate on cost or terminal.");
                    hash = Fold(Fold(Fold(Fold(hash, cost), terminal.X.m_rawValue), terminal.Y.m_rawValue), terminal.Z.m_rawValue);
                }
            }
            finally
            {
                foreach (var lease in leases) lease?.Dispose();
                foreach (var ticket in tickets) ticket?.Dispose();
            }
            var scheduler = context.Guides.Scheduler;
            if (scheduler.RetainedRequestCount != 0 || scheduler.RetainedDescriptorBytes != 0 || scheduler.RetainedFlowProofBytes != 0
                || cache.ActiveLeaseCount != 0 || cache.LeasedBytes != 0 || cache.ReservedPayloadBytes != 0)
                throw new InvalidOperationException("Sparse Flow retained tickets, proofs or leases after teardown.");
            return (frames, cache.AcquisitionDiagnostics.BuildStarts, cache.AcquisitionDiagnostics.EndpointCandidates, hash);
        }
        finally { fixture.Teardown(); }
    }

    private static PathQuery[] PublishGate(BenchmarkPathFixture fixture, HexOrientation? orientation)
    {
        var layout = new GridLayout(GridStorageKind.Sparse);
        var configuration = orientation.HasValue
            ? new GridConfiguration(Vector3d.Zero, new Vector3d(160, 0, 160), layout, GridTopologyKind.HexPrism,
                GridTopologyMetrics.Hex((Fixed64)2, (Fixed64)2, orientation.Value))
            : new GridConfiguration(Vector3d.Zero, new Vector3d(Side - 1, 0, Side - 1), layout);
        var cells = new List<VoxelIndex>(Side * Side);
        var blocked = new List<NavigationCellOverlayOperation>(15);
        var starts = new List<VoxelIndex>(Count);
        // Actor IDs increase by X, then Z, along the square index ring (axial Q, R on hexes).
        for (int x = -Center; x <= Center; x++)
            for (int z = -Center; z <= Center; z++)
            {
                var index = new VoxelIndex(Center + x, 0, Center + z);
                cells.Add(index);
                if (Math.Max(Math.Abs(x), Math.Abs(z)) == 8) starts.Add(index);
                if (x is >= -2 and <= 0 && Math.Abs(z) <= 2) blocked.Add(NavigationCellOverlayOperation.Suppress(index));
            }
        if (!configuration.TryNormalize(out var binding) || !fixture.World.TryAddGrid(configuration, cells, out _))
            throw new InvalidOperationException("Sparse Flow grid registration failed.");
        var budget = new NavigationWorkBudget(1_048_576, 1_024, 2_048, 32_768, 0, 0, 0, 0, 65_536, 65_536, 0);
        var template = Publish(fixture, configuration, MapId, Side, Side, budget);
        var context = fixture.Context;
        var gate = new NavigationOverlayCommitOperation(new PreparedNavigationOverlay(new NavigationOverlayTransaction(
            [new NavigationMapOverlayDelta(MapId, blocked.ToArray())])), 3, context.FrameCount + 1);
        if (!context.Pathing.Admit(gate))
            throw new InvalidOperationException("Sparse Flow gate was rejected.");
        for (int frame = 0; frame < 4_096 && gate.Receipt.Status == NavigationOperationStatus.Pending; frame++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        if (gate.Receipt.Status != NavigationOperationStatus.Applied)
            throw new InvalidOperationException($"Sparse Flow gate failed with {gate.Receipt.Status}.");
        var end = new NavigationEndpoint(GetFoot(binding, new VoxelIndex(Center, 0, Center)), MapId);
        return starts.ConvertAll(index => new PathQuery(new NavigationEndpoint(GetFoot(binding, index), MapId),
            end, template.Agent, template.AreaPolicy, template.Traversal, PathAlgorithm.FlowField, budget,
            allowTransitions: false, arrivalRadius: (Fixed64)(orientation.HasValue ? 4 : 2))).ToArray();
    }

    private static Vector3d Follow(NavigationFlowFieldLease lease, Vector3d foot, GuideSampleWorkBudget budget)
    {
        for (int step = 0; step < Side * Side; step++)
        {
            var status = lease.TrySample(foot, budget, out var sample);
            if (status != NavigationGuideStatus.Success || sample.HasTransition || sample.Medium != TraversalMedium.Solid)
                throw new InvalidOperationException($"Unexpected sparse Flow sample at {foot} with {status}.");
            if (sample.IsGoalReached) return foot;
            foot = sample.Target;
        }
        throw new InvalidOperationException("Sparse Flow did not reach its terminal.");
    }

    private static long Fold(long hash, long value) => unchecked((hash ^ value) * 1_099_511_628_211L);
}
