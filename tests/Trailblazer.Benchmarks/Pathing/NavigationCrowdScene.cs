using System;
using System.Text.Json.Serialization;
using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Spatial;
using Trailblazer.Pathing;

namespace Trailblazer.Benchmarks.Pathing;

/// <summary>Spatial trip inputs shared by the gate, wall and publication replays.</summary>
internal sealed record NavigationCrowdScene(
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PathAlgorithm>))] PathAlgorithm Algorithm,
    int Count, bool ZeroWeights = false, bool NearFirst = false, bool HoldReader = false)
{
    internal bool TwoFloors => Name is "exact" or "distant" or "closed" or "reopened";
    internal bool Wide => Name == "wide";
    internal bool Wall => Name == "wall";
    internal int Barrier => TwoFloors ? 6 : Wide ? 34 : Wall ? 50 : 10;
    internal int Opening => Wide ? 3 : Wall ? 95 : 5;

    internal TrailblazerWorldContextSettings Settings()
    {
        var defaults = TrailblazerWorldContextSettings.Default;
        if (!Wide && !Wall)
            return defaults;

        // M6 gives a wall search enough nodes for the entire map. The wide
        // wave needs readers and descriptor storage independently of tickets.
        var q = defaults.QueryLimits;
        int nodes = Wall ? 10_000 : q.FlowWorkspaceNodeCapacity;
        int points = 2 * nodes - 1;
        int readers = Wide ? 1_008 : 101;
        const long active = 96L * 1024 * 1024;
        var limits = new NavigationQueryLimits(
            q.MaxBatchItems, q.MaxBatchDescriptorBytes, Wide ? 8 : 1,
            q.AStarWorkspaceMapCapacity, q.AStarWorkspaceEndpointPageCapacity, q.AStarWorkspaceComponentCapacity,
            nodes, q.MaxAStarCacheEntries, q.MaxAStarReusablePayloadBytes,
            NavigationAStarPayload.GetMaximumRetainedBytes(points, nodes - 1, q.AStarWorkspaceComponentCapacity,
                q.AStarWorkspaceEndpointPageCapacity), active, readers,
            q.FlowWorkspaceMapCapacity, q.FlowWorkspaceEndpointPageCapacity, q.FlowWorkspaceComponentCapacity,
            nodes, q.RayWorkspaceCoveredAddressCapacity, q.RayWorkspaceTraceIntervalCapacity, points,
            q.MaxFlowCacheEntries, q.MaxFlowReusablePayloadBytes,
            NavigationFlowFieldPayload.GetMaximumRetainedBytes(nodes, nodes - 1, q.FlowWorkspaceComponentCapacity,
                q.FlowWorkspaceEndpointPageCapacity), active, readers);
        var scheduling = Wide
            ? new NavigationSchedulingSettings(maxRetainedDescriptorBytes: 1_048_576)
            : new NavigationSchedulingSettings(maxRetainedRequests: Count);
        return WithLimits(limits, scheduling);
    }

    internal static TrailblazerWorldContextSettings WithLimits(NavigationQueryLimits limits, NavigationSchedulingSettings scheduling)
    {
        var defaults = TrailblazerWorldContextSettings.Default;
        return new(defaults.OperationLimits, defaults.MaintenanceBudget, defaults.GuideSampleBudget,
            defaults.MovementGroupPadding, defaults.MaxIngressEntries, defaults.MaxIngressBytes,
            defaults.MaxActiveSnapshots, defaults.MaxActiveSnapshotBytes, defaults.MaxRetiredSnapshots,
            defaults.MaxRetiredSnapshotBytes, defaults.MaxPersistentGraphPages, defaults.MaxDynamicCellSlotsPerMap,
            defaults.MaxDynamicCellSlots, defaults.NavigationAreaCount, defaults.MaxAreaPolicies,
            defaults.MaxAreaRulesPerPolicy, defaults.MaxAreaRules, defaults.MaxConcurrentSnapshotLeases, limits, scheduling);
    }

    internal PathQuery[] Publish(TrailblazerWorldContext context)
    {
        context.SetFrameRate(32);
        context.Forces.GravityForce = Fixed64.Zero;
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            [new NavigationAreaRule(true, Fixed64.Zero)]);
        int width = TwoFloors ? 12 : Wide ? 44 : Wall ? 100 : 22;
        int depth = TwoFloors ? 12 : Wide ? 40 : Wall ? 100 : 4 + Count / 8;
        var ground = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None,
            default, default, Fixed64.One, Fixed64.One);
        int offset = TwoFloors ? 0 : 1;
        var grid = new GridConfiguration(new Vector3d(-offset, -offset, -offset),
            TwoFloors ? new Vector3d(11, 0, 11) : new Vector3d(width, 3, depth));
        AddFloor("route", grid, 1);
        if (TwoFloors)
            AddFloor("far", new GridConfiguration(new Vector3d(100, 0, 100), new Vector3d(111, 0, 111)), 2);
        var rule = new NavigationAreaPolicyCommitOperation(policy, 3, context.FrameCount + 1);
        Require(context.Pathing.Admit(rule), "Policy admission");
        Apply(context, rule.Receipt);

        var profile = Wall || TwoFloors
            ? new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
                Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None)
            : new NavigationAgentProfile(new KinematicBodyShape(Fixed64.FromFraction(3, 8), Fixed64.One, Fixed64.Half),
                Fixed64.One, Fixed64.One, TraversalMedia.Solid | TraversalMedia.Gas,
                TraversalCapability.Fly | TraversalCapability.Climb);
        var budget = TwoFloors ? new NavigationWorkBudget(65536, 4096, 4096, 65536, 4096, 0, 0, 0, 256, 500, 0)
            : Wall ? new NavigationWorkBudget(10240000, 16, 10000, 320000, 0, 0, 0, 0, 160000, 320000, 64)
            : new NavigationWorkBudget(1048576, 1024, 4096, 65536, 65536, 1024, 1024, 1024, 65536, 65536, 64);
        var goal = TwoFloors ? Foot(10, 5) : Wide ? Foot(41, 3) : Wall ? Foot(98, 50) : Foot(16, 5);
        var orders = new PathQuery[Count];
        for (int actor = 0; actor < Count; actor++)
        {
            int i = Count - 1 - actor;
            int j = actor * 5 % 32;
            var origin = TwoFloors ? Foot(actor < 32 ? 1 + j % 4 : j % 4 == 3 ? 11 : 7 + j % 4, 2 + j / 4)
                : Wide ? Foot(1 + actor % 32, 37 - actor / 32)
                : Wall ? Foot(2 + i % 25, 2 + 2 * (i / 25)) : Foot(1 + i % 8, 2 + i / 8);
            orders[actor] = new PathQuery(origin, goal, profile, policy.Key,
                new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), Algorithm, budget,
                allowTransitions: false, arrivalRadius: TwoFloors && Name != "exact" ? (Fixed64)3 : null);
        }
        return orders;

        static NavigationEndpoint Foot(int x, int z) => new(new Vector3d((Fixed64)x, -Fixed64.Half, (Fixed64)z), "route");

        void AddFloor(string map, GridConfiguration configuration, int sequence)
        {
            Require(context.World.TryAddGrid(configuration, out _), "Grid admission");
            var builder = new NavigationMapBuilder(map, configuration);
            for (int x = 0; x < width; x++)
                for (int z = 0; z < depth; z++)
                    if (map == "far" || x != Barrier || z == Opening || (Wall && z > Opening) || (TwoFloors && z == 11))
                        builder.AddCell(new VoxelIndex(x + offset, offset, z + offset), ground);
            var op = new NavigationMapCommitOperation(new PreparedNavigationMap(builder.Build(), 1),
                OverlayReplacementPolicy.Clear, sequence, context.FrameCount + 1);
            Require(context.Pathing.Admit(op), "Map admission");
            Apply(context, op.Receipt);
        }
    }

    internal void Edit(TrailblazerWorldContext context, bool reopen = false)
    {
        var gate = new VoxelIndex(Barrier, 0, Opening);
        var delta = new NavigationMapOverlayDelta(Name == "distant" ? "far" : "route",
            cells: [reopen ? NavigationCellOverlayOperation.RevertToBake(gate) : NavigationCellOverlayOperation.Suppress(gate)]);
        var op = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(new NavigationOverlayTransaction([delta])),
            reopen ? 5 : 4, context.FrameCount + 1);
        Require(context.Pathing.Admit(op), "Overlay admission");
        Apply(context, op.Receipt);
    }

    private static void Apply(TrailblazerWorldContext context, NavigationOperationReceipt receipt)
    {
        for (int i = 0; i < 4096 && receipt.Status == NavigationOperationStatus.Pending; i++)
        {
            context.Simulate();
            context.LateSimulate();
        }
        if (receipt.Status != NavigationOperationStatus.Applied)
            throw new InvalidOperationException($"Publication: {receipt.Status}");
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
