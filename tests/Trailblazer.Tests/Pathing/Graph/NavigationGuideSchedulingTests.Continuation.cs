using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SuccessiveOriginsPayOnceEvenWhenTheCacheIsDisabled(bool cache)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(lookupStepLimit: 1, nodeStepLimit: 1, edgeStepLimit: 1,
                operationStepLimit: 1), cells: 10, limits: CohortLimits(8, reusable: cache));
        using var first = Schedule(context, FromCell(line, 7));
        using var middle = Schedule(context, FromCell(line, 3));
        using var far = Schedule(context, line);
        Complete(context, first);
        Assert.Equal(NavigationGuideStatus.Pending, middle.Status);
        Assert.True(first.TryTakeFlowField(out var early));
        using var held = early!.Value;
        Assert.Equal((Fixed64)2, held.OriginIntegrationCost);

        Complete(context, far);
        Assert.True(middle.TryTakeFlowField(out var six));
        using var second = six!.Value;
        Assert.Equal((Fixed64)6, second.OriginIntegrationCost);
        Assert.True(far.TryTakeFlowField(out var nine));
        using var last = nine!.Value;
        Assert.Equal((Fixed64)9, last.OriginIntegrationCost);
        Assert.Equal(NavigationGuideStatus.Success, held.TrySample(FromCell(line, 7).Start.Position,
            context.Settings.GuideSampleBudget, out var step));
        Assert.Equal(Vector3d.Right, step.Heading);
        var work = Diagnostics(context, line.Algorithm);
        Assert.Equal(3, work.SharedCoverageMisses);
        Assert.Equal(6, work.EndpointCandidates);
        Assert.Equal(10, work.ExpandedNodes);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
    }

    [Theory]
    [InlineData(10, NavigationGuideStatus.Success, false)]
    [InlineData(9, NavigationGuideStatus.BudgetExceeded, false)]
    [InlineData(10, NavigationGuideStatus.Success, true)]
    [InlineData(9, NavigationGuideStatus.BudgetExceeded, true)]
    public void PromotedBuilderPaysForAllExpandedNodesAndLeavesEarlierLeaseUsable(
        int maxNodes, NavigationGuideStatus expected, bool regional)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(nodeStepLimit: 1), cells: 10);
        var budget = new NavigationWorkBudget(4096, regional ? 16 : 2, maxNodes, 4096, 4096, 0, 0, 0, 0, 0, 0);
        var far = new PathQuery(line.Start, line.End, line.Agent, line.AreaPolicy, line.Traversal,
            line.Algorithm, budget, false, arrivalRadius: regional ? Fixed64.One : null);
        using var first = Schedule(context, FromCell(far, 6));
        using var last = Schedule(context, far);
        Complete(context, first);
        for (int i = 0; i < 100 && last.Status == NavigationGuideStatus.Pending; i++)
            context.Simulate();

        Assert.Equal(expected, last.Status);
        Assert.Equal(maxNodes, Diagnostics(context, line.Algorithm).ExpandedNodes);
        Assert.True(first.TryTakeFlowField(out var result));
        using var guide = result!.Value;
        Assert.Equal(regional ? Fixed64.Two : (Fixed64)3, guide.OriginIntegrationCost);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
    }

    [Theory]
    [InlineData(639, 6)]
    [InlineData(640, 4)]
    public void OptionalProofSpaceCannotConsumeTicketCapacity(int bytes, int candidates)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(maxRetainedDescriptorBytes: bytes, operationStepLimit: 1));
        using var leader = Schedule(context, FromCell(line, 1));
        using var follower = Schedule(context, line);
        Complete(context, follower);
        Assert.Equal(candidates, Diagnostics(context, line.Algorithm).EndpointCandidates);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CancelOrRebakeBetweenCoverageMissAndPromotionReleasesProof(bool cancel)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(operationStepLimit: 1));
        using var leader = Schedule(context, FromCell(line, 1));
        using var follower = Schedule(context, line);
        for (int i = 0; i < 64 && follower.FlowProof == null; i++)
            context.Simulate();
        Assert.NotNull(follower.FlowProof);
        Assert.True(context.Guides.Scheduler.RetainedFlowProofBytes > 0);
        if (cancel)
        {
            follower.Dispose();
            Assert.Equal(NavigationGuideStatus.Cancelled, follower.Status);
        }
        else
        {
            Rebake(context, disconnected: true);
            for (int i = 0; i < 64 && follower.Status == NavigationGuideStatus.Pending; i++)
                context.Simulate();
            Assert.Equal(NavigationGuideStatus.NoPath, follower.Status);
        }
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
        Assert.Null(follower.FlowProof);
    }

    [Theory]
    [InlineData(3, NavigationGuideStatus.Success)]
    [InlineData(2, NavigationGuideStatus.CapacityExceeded)]
    public void OneLookupSlicesCheckTheDistinctPageUnionBeforeRestoring(int pages, NavigationGuideStatus expected)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(lookupStepLimit: 1), cells: 201, limits: CohortLimits(4, pages: pages));
        // The first search reads pages 1 and 0. The second admission
        // already contains 2 and 0, leaving exactly one free position.
        var reverse = new PathQuery(FromCell(line, 128).Start, line.Start, line.Agent, line.AreaPolicy,
            line.Traversal, line.Algorithm, new NavigationWorkBudget(100000, 2, 201, 4096, 4096, 0, 0, 0, 0, 0, 0), false);
        using var near = Schedule(context, FromCell(reverse, -63));
        using var far = Schedule(context, reverse);
        for (int i = 0; i < 50000 && far.Status == NavigationGuideStatus.Pending; i++)
            context.Simulate();
        Assert.Equal(NavigationGuideStatus.Success, near.Status);
        Assert.Equal(expected, far.Status);
        if (expected == NavigationGuideStatus.Success)
            Assert.Equal(129, Diagnostics(context, line.Algorithm).ExpandedNodes);
    }

    [Theory]
    [InlineData(2968, false, NavigationGuideStatus.Success)]
    [InlineData(2967, false, NavigationGuideStatus.BudgetExceeded)]
    [InlineData(2969, true, NavigationGuideStatus.Success)]
    [InlineData(2968, true, NavigationGuideStatus.BudgetExceeded)]
    public void ThreePagePromotionPreservesEachCallersColdLookupLimit(
        int lookups, bool shifted, NavigationGuideStatus expected)
    {
        using var context = CreateCorridor(false, lookups, out var line);
        var start = line.Start.Position + Vector3d.Right * (shifted ? Fixed64.Quarter : Fixed64.Zero);
        var target = line.WithStartState(start, TraversalMedium.Solid);
        using var first = Schedule(context, FromCell(line, -125));
        using var middle = Schedule(context, FromCell(line, -63));
        using var last = Schedule(context, target);
        Complete(context, middle);
        for (int i = 0; i < 128 && last.Status == NavigationGuideStatus.Pending; i++)
            context.Simulate();
        Assert.Equal(expected, last.Status);
        Assert.Equal(129, Diagnostics(context, line.Algorithm).ExpandedNodes);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
    }

    private static TrailblazerWorldContext CreateCorridor(bool gap, int lookups, out PathQuery line)
    {
        var configuration = new GridConfiguration(Vector3d.Zero, new Vector3d(200, 0, 4));
        var world = new GridWorld();
        Assert.True(world.TryAddGrid(configuration, out _));
        var context = TrailblazerWorldContext.Attach(world, takeOwnership: true);
        Assert.True(configuration.TryNormalize(out var binding));
        var builder = new NavigationMapBuilder("route", binding);
        VoxelIndex Cell(int x) => new(x, 0, 1);
        for (int x = 0; x <= 200; x++)
            if (!gap || x != 6)
                builder.AddCell(Cell(x), new NavigationCell(TraversalMedia.Solid, TraversalCapability.None,
                    default, x == 2 ? Fixed64.One : Fixed64.Zero, (Fixed64)4, (Fixed64)4));
        if (gap)
            builder.AddTransition(new TraversalTransitionDefinition("gap", TraversalTransitionType.Custom,
                Cell(7), TraversalMedium.Solid, new NavigationCellAddress("route", Cell(5)),
                TraversalMedium.Solid, actionCost: (Fixed64)2));
        var key = new NavigationAreaPolicyKey("route", 1);
        GuidedPathTestScene.PublishMapAndPolicy(context, builder.Build(), 1,
            OverlayReplacementPolicy.Clear, 1,
            new NavigationAreaPolicy(key, new[] { new NavigationAreaRule(true, Fixed64.Zero) }), 2);
        var agent = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        NavigationEndpoint At(int x) => new(GuidedPathTestScene.Anchor(binding, Cell(x)), "route");
        line = new PathQuery(At(128), At(0), agent, key,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.FlowField,
            new NavigationWorkBudget(lookups, 16, 201, 4096, 1024, 1024, 1024, 1024, 65536, 65536, 64), gap);
        return context;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegionalOffersKeepEachStartAndExtendFromAllGoals(bool steering)
    {
        using var context = CreateRegionWorld(PathAlgorithm.FlowField, out var line,
            pacing: new NavigationSchedulingSettings(operationStepLimit: 1, nodeStepLimit: 1));
        var center = new NavigationEndpoint(FromCell(line, 1).Start.Position, "road");
        var region = new PathQuery(line.Start, center, line.Agent, line.AreaPolicy, line.Traversal,
            line.Algorithm, line.Budget, false, arrivalRadius: Fixed64.One);
        // The region covers cells 60–62. Submit offsets from cell 60.
        using var near = Submit(-1);
        using var middle = Submit(-2);
        using var far = Submit(6);

        using var early = TakeRegion(context, near);
        Assert.Equal(Fixed64.One, early.Cost);
        Assert.Equal(NavigationGuideStatus.Pending, middle.Status);
        using var next = TakeRegion(context, middle);
        Assert.Equal(Fixed64.Two, next.Cost);
        Assert.NotNull(far.FlowProof);
        using var last = TakeRegion(context, far);
        // The far walker approaches from the right, so its closest goal is 62.
        Assert.Equal((Fixed64)4, last.Cost);
        Assert.Equal(NavigationGuideStatus.Success, early.Status);
        var work = Diagnostics(context, line.Algorithm);
        Assert.Equal(3, work.SharedCoverageMisses);
        Assert.Equal(11, work.ExpandedNodes);
        // Three goals, three starts and a fresh start for each promotion.
        Assert.Equal(8, work.EndpointCandidates);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);

        NavigationGuideRequest Submit(int offset)
        {
            var query = FromCell(region, offset);
            if (!steering)
                return Schedule(context, query);
            var attempt = new NavigationAdmissionAttempt(null);
            Assert.Equal(NavigationGuideStatus.Pending, context.Guides.Scheduler.Schedule(query,
                out var ticket, NavigationGuideRequestFlavor.NavigatorGraphOnly, ref attempt));
            return ticket!;
        }
    }

    [Fact]
    public void RegionalOffersRecheckAWaitingStartAfterPublication()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(operationStepLimit: 1), cells: 10);
        var region = new PathQuery(line.Start, line.End, line.Agent, line.AreaPolicy, line.Traversal,
            line.Algorithm, line.Budget, false, arrivalRadius: Fixed64.One);
        using var near = Schedule(context, FromCell(region, 7));
        using var middle = Schedule(context, FromCell(region, 4));
        using var far = Schedule(context, region);
        for (int i = 0; i < 128 && far.FlowProof == null; i++)
            context.Simulate();
        Assert.NotNull(far.FlowProof);

        RegionEdit(context, "scheduled", NavigationCellOverlayOperation.Suppress(default));
        using var next = TakeRegion(context, middle);
        Assert.Equal((Fixed64)4, next.Cost);
        for (int i = 0; i < 128 && far.Status == NavigationGuideStatus.Pending; i++)
            context.Simulate();
        Assert.Equal(NavigationGuideStatus.InvalidStart, far.Status);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
    }

    [Fact]
    public void RawChangeKeyChangeAndInsufficientCreditRefuseAFrontier()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line);
        var store = context.Pathing.NavigationGraphStore;
        Assert.True(store.Current.AreaCatalog.TryGet(line.AreaPolicy, out var policy));
        var workspace = new NavigationFlowFieldWorkspace(1, 2, 2, 4, 16, 16);
        var saved = new NavigationFlowContinuation(workspace);
        var meter = new NavigationWorkMeter(line.Budget);
        using var resolved = new NavigationResolvedPathQuery();
        void Bind(ulong stamp, TraversalMedia target)
        {
            resolved.Dispose();
            resolved.Bind(store.TryAcquire()!, line, default, default, policy!, TraversalMedium.Solid,
                target, meter, stamp, false);
        }
        Bind(1, TraversalMedia.Solid);
        var admission = workspace.EndpointWorkspace.Dependencies;
        saved.Begin(resolved, admission);
        var component = new NavigationSurfaceComponentKey(
            new NavigationCellAddress("scheduled", new VoxelIndex(0, 0, 0)), TraversalMedium.Solid);
        Assert.True(admission.TryRecordComponent(component));
        Assert.True(meter.TryConsumeLookupProbes(1));
        saved.Save(meter);
        Bind(2, TraversalMedia.Solid);
        Assert.False(saved.TryResume(resolved, workspace, null));
        Bind(1, TraversalMedia.Gas);
        Assert.False(saved.TryResume(resolved, workspace, null));
        Bind(1, TraversalMedia.Solid);
        Assert.True(meter.TryConsumeLookupProbes(meter.RemainingLookupProbes));
        Assert.False(saved.TryResume(resolved, workspace, null));
        meter.Reset(line.Budget);
        var graph = store.Current;
        Assert.Equal(NavigationCandidatePublication.Published,
            store.TryPublish(graph.WithGraphVersion(graph.GraphVersion + 1)));
        using var newer = new NavigationResolvedPathQuery();
        newer.Bind(store.TryAcquire()!, line, default, default, policy!, TraversalMedium.Solid,
            TraversalMedia.Solid, meter, 1, false);
        Assert.False(saved.TryResume(newer, workspace, null));
        Assert.True(saved.TryResume(resolved, workspace, null));
        Assert.False(saved.TryResume(resolved, workspace, null));
    }

    [Fact]
    public void OneSpareComponentFitsAnOverlappingFrontier()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line);
        var store = context.Pathing.NavigationGraphStore;
        Assert.True(store.Current.AreaCatalog.TryGet(line.AreaPolicy, out var policy));
        var workspace = new NavigationFlowFieldWorkspace(1, 2, 2, 4, 16, 16);
        var deps = workspace.EndpointWorkspace.Dependencies;
        var saved = new NavigationFlowContinuation(workspace);
        var meter = new NavigationWorkMeter(line.Budget);
        using var resolved = new NavigationResolvedPathQuery();
        resolved.Bind(store.TryAcquire()!, line, default, default, policy!, TraversalMedium.Solid,
            TraversalMedia.Solid, meter, 1, false);
        saved.Begin(resolved, deps);
        Assert.True(deps.TryRecordComponent(Key(1)));
        Assert.True(deps.TryRecordComponent(Key(0)));
        saved.Save(meter);
        saved.EndCapture(deps);
        deps.Reset();
        Assert.True(deps.TryRecordComponent(Key(0)));
        Assert.True(saved.TryResume(resolved, workspace, null));
        int credit = 4;
        Assert.True(saved.Restore(deps, ref credit, out bool fits));
        Assert.True(fits);
        Assert.Equal(0, credit);
        Assert.Equal(Key(1), deps.Components[1]);
    }

    [Fact]
    public void AnotherLayerRequiresARepresentableInclusiveMargin()
    {
        Assert.False(NavigationFlowFieldWork.NeedsAnotherLayer(Fixed64.MaxValue, Fixed64.One, Fixed64.One, out _));
        Assert.False(NavigationFlowFieldWork.NeedsAnotherLayer(Fixed64.One, Fixed64.Half, (Fixed64)2, out _));
        Assert.True(NavigationFlowFieldWork.NeedsAnotherLayer(Fixed64.One, Fixed64.One, (Fixed64)2, out var limit));
        Assert.Equal((Fixed64)2, limit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FrozenHeadroomExcludesLateReaders(bool late)
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(operationStepLimit: 1), limits: CohortLimits(10));
        var tickets = new NavigationGuideRequest[7];
        for (int i = 0; i < tickets.Length; i++)
            tickets[i] = Schedule(context, i == 0 ? FromCell(line, 1) : line);
        context.Simulate();
        using var extra = late ? Schedule(context, line) : null;
        foreach (var ticket in tickets)
        {
            Complete(context, ticket);
            ticket.Dispose();
        }
        Assert.Equal(3, Diagnostics(context, line.Algorithm).ExpandedNodes);
        Assert.True(context.Guides.Scheduler.CanSaveFlowProof(8));
        Assert.False(context.Guides.Scheduler.CanSaveFlowProof(9));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(9)]
    public void InheritedWorkCannotOverdrawAnyFlowAllowance(int index)
    {
        NavigationWorkBudget Budget(int reduced) => new(
            reduced == 0 ? 0 : 1, reduced == 1 ? 0 : 1, reduced == 2 ? 0 : 1,
            reduced == 3 ? 0 : 1, reduced == 4 ? 0 : 1, reduced == 5 ? 0 : 1,
            reduced == 6 ? 0 : 1, 0, reduced == 8 ? 0 : 1, reduced == 9 ? 0 : 1, 0);
        var spent = Budget(-1);
        var meter = new NavigationWorkMeter(Budget(index));
        Assert.False(meter.CanAffordReplay(spent));
        meter.Reset(spent);
        Assert.True(meter.CanAffordReplay(spent));
        meter.DeductReplay(spent);
        Assert.Equal(default, meter.RemainingBudget);
        Assert.Equal(0, meter.ExpandedNodes);
        Assert.Equal(0, meter.LookupProbes);
    }

    private static PathQuery FromCell(PathQuery line, int x) =>
        line.WithStartState(line.Start.Position + new Vector3d(x, 0, 0), TraversalMedium.Solid);
}
