using System;
using System.Runtime.CompilerServices;
using FixedMathSharp;
using FluentAssertions;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void ReleasedCopyDoesNotKeepTheCacheAlive(PathAlgorithm algorithm)
    {
        var (copy, cache) = RetireWorld(algorithm);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(cache.IsAlive);
        GC.KeepAlive(copy);
    }

    // Keep the caller's copy alive, but leave no stack roots from the world.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (object Copy, WeakReference Cache) RetireWorld(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var query);
        if (algorithm == PathAlgorithm.AStar)
        {
            context.Guides.RequestGuide(query, out var guide).Should().Be(NavigationGuideStatus.Success);
            using var lease = guide!.Value;
            return (lease, new WeakReference(context.Pathing.NavigationAStarAdmissionGate.PayloadCache));
        }

        context.Guides.RequestFlowField(query, out var field).Should().Be(NavigationGuideStatus.Success);
        using var flow = field!.Value;
        return (flow, new WeakReference(context.Pathing.NavigationFlowAdmissionGate.PayloadCache));
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    public void DisposingWorldRetiresAllCachedRoutes(PathAlgorithm algorithm, bool releaseFirst)
    {
        using var context = CreateContext(algorithm, out var query);
        var astar = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        var flow = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        using var ticket = Schedule(context, query);
        Complete(context, ticket);
        NavigationGuideLease? guide = null;
        NavigationFlowFieldLease? field = null;
        if (algorithm == PathAlgorithm.AStar)
            Assert.True(ticket.TryTakeGuide(out guide));
        else
            Assert.True(ticket.TryTakeFlowField(out field));
        ticket.Dispose();
        long charged = astar.LeasedBytes + flow.LeasedBytes;
        Assert.True(charged > 0);
        Assert.Equal(1, astar.Count + flow.Count);
        if (releaseFirst)
        {
            guide?.Dispose();
            field?.Dispose();
        }
        context.Dispose();

        Assert.Equal(NavigationGuideStatus.Stale, guide?.Status ?? field!.Value.Status);
        Assert.Equal(0, astar.Count + flow.Count);
        Assert.Equal(0, astar.CachedBytes + flow.CachedBytes);
        Assert.Equal(releaseFirst ? 0 : charged, astar.LeasedBytes + flow.LeasedBytes);
        Assert.Equal(releaseFirst ? 0 : charged, astar.DetachedBytes + flow.DetachedBytes);
        guide?.Dispose();
        field?.Dispose();
        Assert.Equal(0, astar.LeasedBytes + flow.LeasedBytes);
        Assert.Equal(0, astar.DetachedBytes + flow.DetachedBytes);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void CancellingAtEachSliceLeavesTheFirstRouteIntact(PathAlgorithm algorithm)
    {
        using var context = CreateContext(algorithm, out var query,
            new NavigationSchedulingSettings(operationStepLimit: 1, lookupStepLimit: 1));
        Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(context, query));
        var end = new NavigationEndpoint(query.End.Position - Vector3d.Right * Fixed64.Quarter, "scheduled");
        var other = new PathQuery(query.Start, end, query.Agent, query.AreaPolicy, query.Traversal,
            algorithm, query.Budget, false);

        // Sweep the cancellation boundary through publication without relying
        // on a particular number of slices for endpoint admission or sorting.
        for (int stop = 1; stop <= 256; stop++)
        {
            using var ticket = Schedule(context, other);
            for (int frame = 0; frame < stop && ticket.Status == NavigationGuideStatus.Pending; frame++)
                context.Simulate();
            var status = ticket.Status;
            ticket.Dispose();
            AssertDrained(context);
            if (status == NavigationGuideStatus.Success)
            {
                Assert.True(stop > 1);
                var diagnostics = Diagnostics(context, algorithm);
                var hits = diagnostics.CacheCheckoutHits;
                Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(context, query));
                Assert.Equal(hits + 1, diagnostics.CacheCheckoutHits);
                AssertDrained(context);
                return;
            }
            Assert.Equal(NavigationGuideStatus.Pending, status);
            Assert.Equal(NavigationGuideStatus.Cancelled, ticket.Status);
        }
        Assert.Fail("The independent order never reached publication.");
    }

    [Fact]
    public void SharedStampChecksEveryRowAndVersionAcrossSlices()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query, cells: 70);
        var graph = context.Pathing.NavigationGraphStore.Current;
        Assert.True(graph.AreaCatalog.TryGet(query.AreaPolicy, out var policy));
        Assert.True(graph.TryGetSurfaceComponent(new NavigationCellAddress("scheduled", default),
            TraversalMedium.Solid, out NavigationSurfaceComponentKey component, out _));
        var components = new[] { component };
        var pages = new[] { new GraphPageDependencyAddress("scheduled", 0), new GraphPageDependencyAddress("scheduled", 1) };

        GraphDependencyStamp Capture(GraphDependencyStamp? candidate = null, bool rules = false, bool exact = false)
        {
            var work = new NavigationDependencyStampWork(graph, policy, components, 1, pages, 2, rules, exact, candidate);
            var meter = new NavigationWorkMeter(query.Budget);
            Assert.False(work.Advance(meter, 1));
            Assert.False(work.Advance(meter, 1));
            Assert.True(work.Advance(meter, 1));
            Assert.Equal(3, meter.LookupProbes);
            Assert.True(work.IsValid);
            return work.Result;
        }

        var original = Capture();
        Assert.Same(original, Capture(original));
        var withRules = Capture(original, rules: true);
        Assert.True(withRules.HasTransitionRuleDependency);
        Assert.Same(withRules, Capture(withRules, rules: true));
        var oldRules = new GraphDependencyStamp(policy.Key, withRules.Components, withRules.Pages,
            true, withRules.TransitionRuleVersion + 1);
        Assert.Equal(withRules.TransitionRuleVersion, Capture(oldRules, rules: true).TransitionRuleVersion);
        Assert.Equal(graph.GraphVersion, Capture(original, exact: true).RequiredGraphVersion);

        var changed = (GraphPageDependency[])original.Pages.Clone();
        var tail = changed[1];
        changed[1] = new GraphPageDependency(tail.MapId, tail.BakeVersion, tail.DynamicSlotGeneration,
            tail.PageIndex, tail.SemanticVersion + 1, tail.PhysicalVersion, tail.TransitionVersion);
        var different = new[] { new GraphComponentDependency(component, original.Components[0].Version + 1) };
        foreach (var candidate in new[]
        {
            new GraphDependencyStamp(new NavigationAreaPolicyKey("scheduled", 2), original.Components, original.Pages),
            new GraphDependencyStamp(policy.Key, Array.Empty<GraphComponentDependency>(), original.Pages),
            new GraphDependencyStamp(policy.Key, original.Components, Array.Empty<GraphPageDependency>()),
            new GraphDependencyStamp(policy.Key, different, original.Pages),
            new GraphDependencyStamp(policy.Key, original.Components, changed)
        })
        {
            var result = Capture(candidate);
            Assert.NotSame(candidate, result);
            Assert.Equal(original.AreaPolicy, result.AreaPolicy);
            Assert.Equal(original.Components, result.Components);
            Assert.Equal(original.Pages, result.Pages);
        }
        Assert.NotEqual(tail, changed[1]);
        Assert.NotEqual(original.Components[0], different[0]);
    }

    [Fact]
    public void MatchingFlowBuildAvoidsTemporaryTablesAndKeepsTheHeldFieldIntact()
    {
        const int cells = 32;
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            cells: cells, limits: CohortLimits(2, entries: 1));
        var cache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        // Distinct profiles force independent searches over the same flat line.
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(query, out var first));
        using var held = first!.Value;
        var original = cache.PeekStorageCandidate(cells)!;
        Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(context, WithStepHeight(query, 1)));
        var next = WithStepHeight(query, 2);
        NavigationGuideStatus status = default;
        long bytes = AllocationTestUtility.MeasureAllocatedBytes(() => status = RequestSynchronously(context, next));
        Assert.Equal(NavigationGuideStatus.Success, status);
        Assert.Equal(3, cache.AcquisitionDiagnostics.BuildStarts);
        var shared = cache.PeekStorageCandidate(cells)!;
        Assert.Same(original.Nodes, shared.Nodes);
        Assert.Same(original.AddressLookupOrdinals, shared.AddressLookupOrdinals);
        // Even a temporary lookup alone would add at least 128 bytes.
        Assert.Equal(656, bytes);

        var reverse = new PathQuery(query.End, query.Start, query.Agent, query.AreaPolicy,
            query.Traversal, query.Algorithm, query.Budget, false);
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(reverse, out var second));
        using var reversed = second!.Value;
        Assert.NotSame(shared.Nodes, cache.PeekStorageCandidate(cells)!.Nodes);
        var budget = context.Settings.GuideSampleBudget;
        Assert.Equal(NavigationGuideStatus.Success, held.TrySample(query.Start.Position, budget, out var forward));
        Assert.Equal(NavigationGuideStatus.Success, reversed.TrySample(query.End.Position, budget, out var back));
        Assert.Equal(query.Start.Position + Vector3d.Right, forward.Target);
        Assert.Equal(query.End.Position - Vector3d.Right, back.Target);
    }

    [Fact]
    public void ChangedOriginCostAfterRebakePreservesTheMatchingPrefix()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query, expensiveCell: 1);
        var cache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(query, out var first));
        using var held = first!.Value;
        var original = cache.PeekStorageCandidate(3)!;
        Assert.Equal((Fixed64)5, held.OriginIntegrationCost);

        // Removing the toll changes only the last settled node. Use a fresh
        // key so the old field remains available for storage comparison.
        Rebake(context);
        Assert.Same(original, cache.PeekStorageCandidate(3));
        Assert.Equal(NavigationGuideStatus.Success, context.Guides.RequestFlowField(WithStepHeight(query, 1), out var next));
        using var replacement = next!.Value;
        var current = cache.PeekStorageCandidate(3)!;
        Assert.Equal(NavigationGuideStatus.Stale, held.Status);
        Assert.Equal((Fixed64)5, original.Nodes[^1].IntegrationCost);
        Assert.Equal((Fixed64)2, replacement.OriginIntegrationCost);
        for (int x = 0; x < 3; x++)
        {
            var address = new NavigationCellAddress("scheduled", new VoxelIndex(x, 0, 0));
            Assert.True(current.TryGetNode(address, TraversalMedium.Solid, out var node));
            Assert.Equal((Fixed64)(2 - x), node.IntegrationCost);
        }
        Assert.Equal(NavigationGuideStatus.Success,
            replacement.TrySample(query.Start.Position, context.Settings.GuideSampleBudget, out var sample));
        Assert.Equal(query.Start.Position + Vector3d.Right, sample.Target);
    }

    [Fact]
    public void MatchingAndPrivateFlowSortsConsumeTheSameSlices()
    {
        var settings = new NavigationSchedulingSettings(nodeStepLimit: 1, lookupStepLimit: 1);
        using var shared = CreateContext(PathAlgorithm.FlowField, out var query, settings, cells: 9);
        using var separate = CreateContext(PathAlgorithm.FlowField, out _, settings, cells: 9);
        var reverse = new PathQuery(query.End, query.Start, query.Agent, query.AreaPolicy,
            query.Traversal, query.Algorithm, query.Budget, false);
        Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(shared, query));
        Assert.Equal(NavigationGuideStatus.Success, RequestSynchronously(separate, reverse));
        var cache = shared.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        var donor = cache.PeekStorageCandidate(9)!;
        var lookup = (int[])donor.AddressLookupOrdinals.Clone();
        var nodes = (NavigationFlowFieldNode[])donor.Nodes.Clone();
        var order = WithStepHeight(query, 1);
        using var left = Schedule(shared, order);
        using var right = Schedule(separate, order);
        for (int i = 0; i < 4096 && left.Status == NavigationGuideStatus.Pending; i++)
        {
            shared.Simulate();
            separate.Simulate();
            Assert.Equal(right.Status, left.Status);
            Assert.True(shared.Guides.Scheduler.LastFrameCountedWork.HasSameRemaining(
                separate.Guides.Scheduler.LastFrameCountedWork));
            Assert.Equal(lookup, donor.AddressLookupOrdinals);
            Assert.Equal(nodes, donor.Nodes);
        }
        Assert.Equal(NavigationGuideStatus.Success, left.Status);
        Assert.Same(donor.Nodes, cache.PeekStorageCandidate(9)!.Nodes);
    }

    private static PathQuery WithStepHeight(PathQuery query, int raw) => new(query.Start, query.End,
        new NavigationAgentProfile(query.Agent.Shape, Fixed64.FromRaw(raw),
            query.Agent.MaxDropDown, query.Agent.AllowedMedia, query.Agent.Capabilities),
        query.AreaPolicy, query.Traversal, query.Algorithm, query.Budget, false);

    [Fact]
    public void SharedFieldRequiresIdenticalLookupAndSelectedSteps()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query);
        var cache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        context.Guides.RequestFlowField(query, out var first).Should().Be(NavigationGuideStatus.Success);
        using var lease = first!.Value;
        var original = cache.PeekStorageCandidate(256)!;
        Assert.Null(cache.PeekStorageCandidate(257));
        var nodes = (NavigationFlowFieldNode[])original.Nodes.Clone();
        var lookup = (int[])original.AddressLookupOrdinals.Clone();
        (lookup[0], lookup[1]) = (lookup[1], lookup[0]);
        NavigationFlowFieldPayloadCache.ShareStorage(original, ref nodes, ref lookup);
        Assert.NotSame(original.Nodes, nodes);
        Assert.NotSame(original.AddressLookupOrdinals, lookup);
        (lookup[0], lookup[1]) = (lookup[1], lookup[0]);
        var last = nodes[^1];
        nodes[^1] = new NavigationFlowFieldNode(last.Address, last.Medium, last.IntegrationCost,
            last.SelectedEdge, last.TransitionInstructionOrdinal, !last.SelectedTargetIsGoal);
        NavigationFlowFieldPayloadCache.ShareStorage(original, ref nodes, ref lookup);
        Assert.NotSame(original.Nodes, nodes);
        Assert.NotSame(original.AddressLookupOrdinals, lookup);
        Assert.Equal(last.SelectedTargetIsGoal, original.Nodes[^1].SelectedTargetIsGoal);

        // A match can become available after the build has started sorting private rows.
        nodes[^1] = last;
        NavigationFlowFieldPayloadCache.ShareStorage(original, ref nodes, ref lookup);
        Assert.Same(original.Nodes, nodes);
        Assert.Same(original.AddressLookupOrdinals, lookup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedFieldStoragePreservesIndependentArrivalAfterEviction(bool releaseOlderFirst)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var query,
            new NavigationSchedulingSettings(operationStepLimit: 1, nodeStepLimit: 1),
            limits: CohortLimits(2, entries: 1));
        var cache = context.Pathing.NavigationFlowAdmissionGate.PayloadCache;
        PathQuery Region(Fixed64 radius) => new(query.Start, query.End, query.Agent, query.AreaPolicy,
            query.Traversal, query.Algorithm, query.Budget, false, arrivalRadius: radius);

        context.Guides.RequestFlowField(Region(Fixed64.Quarter), out var first).Should().Be(NavigationGuideStatus.Success);
        using var wider = first!.Value;
        var original = cache.PeekStorageCandidate(3)!;
        using var ticket = Schedule(context, Region(Fixed64.FromFraction(1, 8)));
        Complete(context, ticket);
        ticket.TryTakeFlowField(out var second).Should().BeTrue();
        using var narrower = second!.Value;
        var current = cache.PeekStorageCandidate(3)!;
        Assert.NotSame(original, current);
        Assert.Same(original.Dependencies, current.Dependencies);
        Assert.Same(original.Nodes, current.Nodes);
        Assert.Same(original.AddressLookupOrdinals, current.AddressLookupOrdinals);
        Assert.Equal(2, cache.AcquisitionDiagnostics.BuildStarts);
        Assert.Equal(original.RetainedBytes, cache.DetachedBytes);
        Assert.Equal(current.RetainedBytes, cache.CachedBytes);
        Assert.Equal(original.RetainedBytes + current.RetainedBytes, cache.LeasedBytes);

        var insideWideOnly = query.End.Position - Vector3d.Right * Fixed64.FromFraction(3, 16);
        var budget = context.Settings.GuideSampleBudget;
        foreach (var lease in new[] { wider, narrower })
        {
            Assert.Equal(NavigationGuideStatus.Success, lease.TrySample(query.Start.Position, budget, out var approach));
            Assert.Equal(NavigationGuideStatus.Success, lease.TrySample(approach.Target, budget, out _));
        }
        Assert.Equal(NavigationGuideStatus.Success, wider.TrySample(insideWideOnly, budget, out var arrived));
        Assert.Equal(NavigationGuideStatus.Success, narrower.TrySample(insideWideOnly, budget, out var moving));
        Assert.True(arrived.IsGoalReached);
        Assert.False(moving.IsGoalReached);
        Assert.Equal(query.End.Position, moving.Target);

        var released = releaseOlderFirst ? wider : narrower;
        var survivor = releaseOlderFirst ? narrower : wider;
        released.Dispose();
        Assert.Equal(NavigationGuideStatus.Stale, released.Status);
        Assert.Equal(releaseOlderFirst ? 0L : original.RetainedBytes, cache.DetachedBytes);
        Assert.Equal(current.RetainedBytes, cache.LeasedBytes);
        Assert.Equal(NavigationGuideStatus.Success, survivor.TrySample(query.End.Position, budget, out var last));
        Assert.True(last.IsGoalReached);
        survivor.Dispose();
        ticket.Dispose();
        AssertDrained(context);
    }

    [Fact]
    public void IndependentAStarOrdersShareEvidenceButKeepTheirOwnStepsAndPrices()
    {
        using var context = CreateContext(PathAlgorithm.AStar, out var query, limits: CohortLimits(2, entries: 1));
        var cache = context.Pathing.NavigationAStarAdmissionGate.PayloadCache;
        context.Guides.RequestGuide(query, out var first).Should().Be(NavigationGuideStatus.Success);
        using var longer = first!.Value;
        var original = cache.PeekStorageCandidate(3)!;
        var start = new NavigationEndpoint(query.Start.Position + Vector3d.Right, "scheduled");
        var other = new PathQuery(start, query.End, query.Agent, query.AreaPolicy, query.Traversal,
            query.Algorithm, query.Budget, false);
        context.Guides.RequestGuide(other, out var second).Should().Be(NavigationGuideStatus.Success);
        using var shorter = second!.Value;
        var current = cache.PeekStorageCandidate(3)!;
        Assert.Same(original.Dependencies, current.Dependencies);
        Assert.NotSame(original.GuidePoints, current.GuidePoints);
        Assert.Equal(original.RetainedBytes, cache.DetachedBytes);
        Assert.Equal(2, cache.AcquisitionDiagnostics.BuildStarts);
        Assert.Equal(shorter.TotalCost + Fixed64.One, longer.TotalCost);
        Assert.Equal(NavigationGuideStatus.Success, longer.TryAdvanceStep());
        Assert.Equal(NavigationGuideStatus.Success, shorter.TryGetCurrentStep(out var step));
        Assert.Equal(start.Position, step.Position);
        longer.Dispose();
        Assert.Equal(0, cache.DetachedBytes);
        Assert.Equal(NavigationGuideStatus.Success, shorter.Status);
        Rebake(context);
        Assert.Equal(NavigationGuideStatus.Stale, shorter.Status);
        shorter.Dispose();
        AssertDrained(context);
    }
}
