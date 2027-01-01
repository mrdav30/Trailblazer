using System;
using System.Diagnostics;
using System.Globalization;
using FixedMathSharp;
using GridForge.Configuration;
using Trailblazer.Pathing;

namespace Trailblazer.Benchmarks.Pathing;

/// <summary>Measures attachment and first use while varying only the query slot ceiling.</summary>
internal static class NavigationQueryCapacityCapture
{
    private const int Width = 16;
    private const int Length = 8;
    private static readonly Fixed64 ExpectedCost = (Fixed64)(Width - 1);

    internal static int Run(int samples)
    {
        if (samples < 1)
            throw new ArgumentOutOfRangeException(nameof(samples));

        Console.WriteLine("slots,sample,phase,allocated_bytes,elapsed_us,admitted,completed");
        int[] slotCounts = [1, 2, 4, 8];
        var settings = Array.ConvertAll(slotCounts, slots => SettingsFor(slots));
        for (int sample = -3; sample < samples; sample++)
        {
            for (int ordinal = 0; ordinal < slotCounts.Length; ordinal++)
            {
                // Alternate slot order so warmup or process drift is not confounded with capacity.
                int index = sample % 2 == 0 ? ordinal : slotCounts.Length - ordinal - 1;
                int slots = slotCounts[index];
                TrailblazerWorldContextSettings selected = settings[index];
                // Reclaim retired fixture worlds before timing a fresh attachment.
                GC.Collect();
                var world = BenchmarkEnvironment.PrepareWorld();
                try
                {
                    var start = Snapshot.Start();
                    using var context = TrailblazerWorldContext.Attach(world, settings: selected);
                    Write(slots, sample, "attach", start.Stop());
                }
                finally
                {
                    BenchmarkEnvironment.ResetWorld();
                }

                CaptureOnMap(selected, slots, sample, "first-astar", FirstAStar);
                CaptureOnMap(selected, slots, sample, "first-flow", FirstFlow);
                CaptureOnMap(selected, slots, sample, "mixed", Mixed);
            }
        }
        return 0;
    }

    private static void CaptureOnMap(TrailblazerWorldContextSettings settings, int slots, int sample, string phase,
        Action<TrailblazerWorldContext, PathQuery, int, int, string> capture)
    {
        var fixture = new BenchmarkPathFixture();
        GridConfiguration configuration = NavigationGraphBenchmarkScenario.CreateConfiguration(Width, Length);
        try
        {
            fixture.Setup(configuration, settings);
            PathQuery query = NavigationGraphBenchmarkScenario.Publish(fixture, configuration, "capacity",
                Width, Length, NavigationGraphBenchmarkScenario.CreateBudget(Width * Length, edgeSlack: Width * Length * 16));
            var end = new NavigationEndpoint(new Vector3d(query.End.Position.X, query.End.Position.Y, query.Start.Position.Z),
                query.End.MapId);
            var route = new PathQuery(query.Start, end, query.Agent, query.AreaPolicy, query.Traversal,
                PathAlgorithm.AStar, query.Budget, allowTransitions: false);
            // Keep collection pressure from building the fixture outside the acquisition sample.
            GC.Collect();
            capture(fixture.Context, route, slots, sample, phase);
        }
        finally
        {
            fixture.Teardown();
        }
    }

    private static void FirstAStar(TrailblazerWorldContext context, PathQuery query, int slots, int sample, string phase)
    {
        var start = Snapshot.Start();
        var status = context.Guides.RequestGuide(query, out var result);
        var measurement = start.Stop();
        using var lease = result.GetValueOrDefault();
        if (status != NavigationGuideStatus.Success || lease.TotalCost != ExpectedCost)
            throw new InvalidOperationException($"Unexpected first A* result: {status}, cost={lease.TotalCost}.");
        Write(slots, sample, phase, measurement, 1, 1);
    }

    private static void FirstFlow(TrailblazerWorldContext context, PathQuery template, int slots, int sample, string phase)
    {
        PathQuery query = FlowQuery(template, 0);
        var start = Snapshot.Start();
        var status = context.Guides.RequestFlowField(query, out var result);
        var measurement = start.Stop();
        using var lease = result.GetValueOrDefault();
        if (status != NavigationGuideStatus.Success || lease.OriginIntegrationCost != ExpectedCost)
            throw new InvalidOperationException($"Unexpected first Flow result: {status}, cost={lease.OriginIntegrationCost}.");
        Write(slots, sample, phase, measurement, 1, 1);
    }

    private static void Mixed(TrailblazerWorldContext context, PathQuery template, int slots, int sample, string phase)
    {
        var items = new PathQueryBatchItem[Length];
        for (int i = 0; i < items.Length; i++)
            items[i] = new PathQueryBatchItem(i, FlowQuery(template, i));

        var start = Snapshot.Start();
        var aStarGate = context.Pathing.NavigationAStarAdmissionGate;
        var aStarStatus = aStarGate.Begin(template, out var aStar);
        using (aStar)
        {
            if (aStarStatus != NavigationAStarQueryStatus.Pending || aStar.AdmittedCount != 1)
                throw new InvalidOperationException($"A* failed to reserve one slot: {aStarStatus}.");
            var flowStatus = context.Pathing.NavigationFlowAdmissionGate.Begin(new PathQueryBatch(items, items.Length), out var flow);
            using (flow)
            {
                if (flowStatus != NavigationFlowQueryStatus.Pending || flow.AdmittedCount != slots - 1)
                    throw new InvalidOperationException($"Flow failed to reserve the remaining {slots - 1} slots: {flowStatus}.");

                // Reserve both lanes before advancing either so every capacity claim is live at once.
                aStar.AdvanceAdmission(int.MaxValue, int.MaxValue);
                flow.AdvanceAdmission(int.MaxValue, int.MaxValue);
                if (!aStar.IsAdmissionComplete || !flow.IsAdmissionComplete)
                    throw new InvalidOperationException("Endpoint admission exceeded the capture slice.");
                int admittedFlow = flow.AdmittedCount;
                for (int pass = 0; pass < 16 && !aStar.IsReadyToPublish(0); pass++)
                    aStar.AdvanceSearch(0, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
                for (int i = 0; i < admittedFlow; i++)
                {
                    for (int pass = 0; pass < 16 && !flow.IsReadyToPublish(i); pass++)
                        flow.AdvanceSearch(i, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
                }

                int publishedAStar = aStar.PublishReadyPrefix(1);
                int publishedFlow = flow.PublishReadyPrefix(Length);
                var measurement = start.Stop();
                if (publishedAStar != 1 || aStar.GetStatus(0) != NavigationAStarQueryStatus.Success
                    || publishedFlow != admittedFlow)
                    throw new InvalidOperationException("The mixed batch did not publish its admitted prefix.");
                using var aStarLease = aStar.TakeResult(0);
                if (aStarLease.Payload.Cost != ExpectedCost)
                    throw new InvalidOperationException("The mixed A* query returned a different route cost.");
                for (int i = 0; i < items.Length; i++)
                {
                    var status = flow.GetStatus(i);
                    if (i >= admittedFlow)
                    {
                        if (status != NavigationFlowQueryStatus.CapacityExceeded)
                            throw new InvalidOperationException($"Overflow Flow query {i} returned {status}.");
                        continue;
                    }
                    if (status != NavigationFlowQueryStatus.Success)
                        throw new InvalidOperationException($"Admitted Flow query {i} returned {status}.");
                    using var result = flow.TakeResult(i);
                    if (result.PayloadLease.TryGetPayload(out var payload) != NavigationFlowFieldStatus.Success
                        || !payload.TryGetNode(result.ResolvedOrigin, TraversalMedium.Solid, out var node)
                        || node.IntegrationCost != ExpectedCost)
                        throw new InvalidOperationException($"Flow query {i} returned a different route cost.");
                }
                Write(slots, sample, phase, measurement, slots, admittedFlow + 1);
            }
        }
    }

    private static PathQuery FlowQuery(PathQuery template, int row)
    {
        var shift = Vector3d.Forward * (Fixed64)row;
        return new PathQuery(new NavigationEndpoint(template.Start.Position + shift, template.Start.MapId),
            new NavigationEndpoint(template.End.Position + shift, template.End.MapId),
            template.Agent, template.AreaPolicy, template.Traversal, PathAlgorithm.FlowField, template.Budget,
            allowTransitions: false, new FlowFieldQueryOptions(Fixed64.Zero));
    }

    internal static TrailblazerWorldContextSettings SettingsFor(int slots, int? readersPerPool = null)
    {
        var settings = TrailblazerWorldContextSettings.Default;
        var q = settings.QueryLimits;
        var query = new NavigationQueryLimits(q.MaxBatchItems, q.MaxBatchDescriptorBytes, slots,
            q.AStarWorkspaceMapCapacity, q.AStarWorkspaceEndpointPageCapacity, q.AStarWorkspaceComponentCapacity,
            q.AStarWorkspaceNodeCapacity, q.MaxAStarCacheEntries, q.MaxAStarReusablePayloadBytes,
            q.MaxAStarSinglePayloadBytes, q.MaxAStarActivePayloadBytes, readersPerPool ?? q.MaxAStarActivePayloadLeases,
            q.FlowWorkspaceMapCapacity, q.FlowWorkspaceEndpointPageCapacity, q.FlowWorkspaceComponentCapacity,
            q.FlowWorkspaceNodeCapacity, q.RayWorkspaceCoveredAddressCapacity, q.RayWorkspaceTraceIntervalCapacity,
            q.AStarWorkspaceGuidePointCapacity, q.MaxFlowCacheEntries, q.MaxFlowReusablePayloadBytes,
            q.MaxFlowSinglePayloadBytes, q.MaxFlowActivePayloadBytes, readersPerPool ?? q.MaxFlowActivePayloadLeases);
        return new TrailblazerWorldContextSettings(settings.OperationLimits, settings.MaintenanceBudget, settings.GuideSampleBudget,
            settings.MovementGroupPadding, settings.MaxIngressEntries, settings.MaxIngressBytes, settings.MaxActiveSnapshots,
            settings.MaxActiveSnapshotBytes, settings.MaxRetiredSnapshots, settings.MaxRetiredSnapshotBytes,
            settings.MaxPersistentGraphPages, settings.MaxDynamicCellSlotsPerMap, settings.MaxDynamicCellSlots,
            settings.NavigationAreaCount, settings.MaxAreaPolicies, settings.MaxAreaRulesPerPolicy, settings.MaxAreaRules,
            settings.MaxConcurrentSnapshotLeases, query, settings.Scheduling);
    }

    private static void Write(int slots, int sample, string phase, (long Bytes, double Microseconds) measurement,
        int admitted = 0, int completed = 0)
    {
        if (sample >= 0)
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{slots},{sample},{phase},{measurement.Bytes},{measurement.Microseconds:F3},{admitted},{completed}"));
    }

    private readonly record struct Snapshot(long Bytes, long Timestamp)
    {
        internal static Snapshot Start() => new(GC.GetAllocatedBytesForCurrentThread(), Stopwatch.GetTimestamp());

        internal (long Bytes, double Microseconds) Stop() =>
            (GC.GetAllocatedBytesForCurrentThread() - Bytes, Stopwatch.GetElapsedTime(Timestamp).TotalMicroseconds);
    }
}
