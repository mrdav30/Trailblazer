using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids.Storage;
using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void NamedRegionKeepsIndependentReadersAcrossDistantPublication(PathAlgorithm algorithm, bool scheduled)
    {
        using var context = CreateRegionWorld(algorithm, out var query);
        using var first = AcquireRegion(context, query, scheduled);
        Assert.Equal((Fixed64)3, first.Cost);
        var diagnostics = Diagnostics(context, algorithm);
        var builds = diagnostics.BuildStarts;

        RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
        Assert.Equal(NavigationGuideStatus.Success, first.Status);
        using var second = AcquireRegion(context, query, scheduled);
        Assert.Equal(builds, diagnostics.BuildStarts);
        Assert.Equal(first.Cost, second.Cost);
        first.Dispose();
        Assert.Equal(NavigationGuideStatus.Success, second.Status);

        var closest = new VoxelIndex(63, 0, 0);
        RegionEdit(context, "road", NavigationCellOverlayOperation.Suppress(closest));
        Assert.Equal(NavigationGuideStatus.Stale, second.Status);

        // This goal is also the only way through to the other candidates.
        using var blocked = Schedule(context, query);
        for (int frame = 0; frame < 256 && blocked.Status == NavigationGuideStatus.Pending; frame++)
            context.Simulate();
        Assert.Equal(NavigationGuideStatus.NoPath, blocked.Status);
        RegionEdit(context, "road", NavigationCellOverlayOperation.Set(closest, GuidedPathTestScene.Cell(TraversalMedia.Solid)));
        using var restored = AcquireRegion(context, query, true);
        Assert.Equal((Fixed64)3, restored.Cost);
        Assert.Equal(NavigationGuideStatus.Stale, second.Status);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void HeldRegionStillLeadsToTheSameGoalWhenAnotherMapLeaves(PathAlgorithm algorithm)
    {
        using var context = CreateRegionWorld(algorithm, out var query);
        using var request = Schedule(context, query);
        Complete(context, request);
        var store = context.Pathing.NavigationGraphStore;
        Assert.Equal(1, store.Current.FindMapOrdinal("road"));

        // Remove only the navigation map. Removing its grid would also change the raw world.
        var remove = new NavigationMapRemoveOperation("far", 4, context.FrameCount + 1);
        Assert.True(context.Pathing.Admit(remove));
        GuidedPathTestScene.AdvanceUntilApplied(context, remove.Receipt);
        Assert.Equal(0, store.Current.FindMapOrdinal("road"));

        var goal = query.Start.Position + Vector3d.Right * (Fixed64)3;
        if (algorithm == PathAlgorithm.AStar)
        {
            Assert.True(request.TryTakeGuide(out var result));
            using var guide = result!.Value;
            for (int i = 1; i < guide.StepCount; i++)
                Assert.Equal(NavigationGuideStatus.Success, guide.TryAdvanceStep());
            Assert.Equal(NavigationGuideStatus.Success, guide.TryGetCurrentStep(out var step));
            Assert.Equal("road", step.Address.MapId);
            Assert.Equal(goal, step.Position);
        }
        else
        {
            Assert.True(request.TryTakeFlowField(out var result));
            using var field = result!.Value;
            var budget = context.Settings.GuideSampleBudget;
            var foot = query.Start.Position;
            for (int i = 0; i < 3 && foot != goal; i++)
            {
                Assert.Equal(NavigationGuideStatus.Success, field.TrySample(foot, budget, out var sample));
                foot = sample.Target;
            }
            Assert.Equal(goal, foot);
            Assert.Equal(NavigationGuideStatus.Success, field.TrySample(foot, budget, out var end));
            Assert.True(end.IsGoalReached);
        }
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void RejectedRegionalCandidatesStillDependOnTheirPage(PathAlgorithm algorithm)
    {
        // The old path ends at 63. All candidates on the next page initially lack clearance.
        using var context = CreateRegionWorld(algorithm, out var query, lowCeiling: true);
        using var held = AcquireRegion(context, query, true);
        Assert.Equal((Fixed64)3, held.Cost);
        RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
        Assert.Equal(NavigationGuideStatus.Success, held.Status);
        RegionEdit(context, "road", NavigationCellOverlayOperation.Set(new VoxelIndex(64, 0, 0),
            GuidedPathTestScene.Cell(TraversalMedia.Solid)));
        Assert.Equal(NavigationGuideStatus.Stale, held.Status);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    public void MissingSlotsAndUnrestrictedRegionsStillRequireTheOriginalGraph(PathAlgorithm algorithm, bool hole)
    {
        using var context = CreateRegionWorld(algorithm, out var query, hole: hole);
        if (!hole)
            query = new PathQuery(query.Start, new NavigationEndpoint(query.End.Position), query.Agent,
                query.AreaPolicy, query.Traversal, algorithm, query.Budget, false, arrivalRadius: query.ArrivalRadius);
        using var held = AcquireRegion(context, query, false);
        RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
        Assert.Equal(NavigationGuideStatus.Stale, held.Status);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void RegionProofFromAPartiallyClosedGraphExpiresWhenItReopens(PathAlgorithm algorithm)
    {
        using var context = CreateRegionWorld(algorithm, out var query);
        var store = context.Pathing.NavigationGraphStore;
        var graph = store.Current;
        Assert.True(graph.TryGetSurfaceComponent(new NavigationCellAddress("far", default),
            TraversalMedium.Solid, out var component, out _));
        var closed = graph.WithClosedStructuralComponents(NavigationSurfaceComponentKeySet.Empty.Add(component),
            false, graph.GraphVersion + 1);
        Assert.Equal(NavigationCandidatePublication.Published, store.TryPublish(closed));
        using var held = AcquireRegion(context, query, false);
        var reopened = closed.WithClosedStructuralComponents(NavigationSurfaceComponentKeySet.Empty,
            false, closed.GraphVersion + 1);
        Assert.Equal(NavigationCandidatePublication.Published, store.TryPublish(reopened));
        Assert.Equal(NavigationGuideStatus.Stale, held.Status);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar)]
    [InlineData(PathAlgorithm.FlowField)]
    public void NamedRegionStillChecksPolicyAndRawWorldChanges(PathAlgorithm algorithm)
    {
        using var context = CreateRegionWorld(algorithm, out var query);
        using var held = AcquireRegion(context, query, true);
        var key = new NavigationAreaPolicyKey("walk", 2);
        var publish = new NavigationAreaPolicyCommitOperation(
            new NavigationAreaPolicy(key, [new NavigationAreaRule(true, Fixed64.Zero)]), 4, context.FrameCount + 1);
        Assert.True(context.Pathing.Admit(publish));
        GuidedPathTestScene.AdvanceUntilApplied(context, publish.Receipt);
        Assert.Equal(NavigationGuideStatus.Stale, held.Status);
        var revised = new PathQuery(query.Start, query.End, query.Agent, key,
            query.Traversal, algorithm, query.Budget, false, arrivalRadius: query.ArrivalRadius);
        using var fresh = AcquireRegion(context, revised, false);
        Assert.True(context.World.TryAddGrid(new GridConfiguration(new Vector3d(200, 0, 0),
            new Vector3d(201, 0, 0)), out _));
        Assert.Equal(NavigationGuideStatus.Stale, fresh.Status);
    }

    [Fact]
    public void NamedRegionalFlowCanExtendCoverageAcrossPublicationWithoutMovingItsFirstReader()
    {
        using var context = CreateRegionWorld(PathAlgorithm.FlowField, out var query);
        using var near = AcquireRegion(context, query, false);
        RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
        using var farther = AcquireRegion(context, FromCell(query, -4), true);
        Assert.Equal((Fixed64)7, farther.Cost);
        Assert.Equal(NavigationGuideStatus.Success, near.Status);
        Assert.Equal((Fixed64)3, near.Cost);
        using var again = AcquireRegion(context, query, false);
        Assert.Equal(near.Cost, again.Cost);
        Assert.Equal(2, Diagnostics(context, query.Algorithm).BuildStarts);
    }

    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void NamedRegionRejectsPublicationDuringAdmissionAndRefreshesOverlap(PathAlgorithm algorithm, bool addLayer)
    {
        using var context = CreateRegionWorld(algorithm, out var query,
            pacing: new NavigationSchedulingSettings(endpointCandidateStepLimit: 1));
        var layer = new GridConfiguration(new Vector3d(200, 0, 0), new Vector3d(201, 0, 0));
        if (addLayer)
            Assert.True(context.World.TryRegisterGrid(new GridRegistrationDefinition(layer, "lower", 1), out _));

        using var request = Schedule(context, query);
        for (int i = 0; i < 64 && request.Phase != NavigationGuideRequestPhase.Admission; i++)
            context.Simulate();
        // Spend the start credit and at least one destination credit before publication.
        context.Simulate();
        context.Simulate();
        Assert.Equal(NavigationGuideRequestPhase.Admission, request.Phase);
        Assert.False(context.World.MayHaveOverlappingRegistrations);
        if (addLayer)
            Assert.True(context.World.TryRegisterGrid(new GridRegistrationDefinition(layer, "upper", 2), out _));
        else
            RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));

        for (int i = 0; i < 64 && request.Status == NavigationGuideStatus.Pending; i++)
            context.Simulate();
        Assert.Equal(NavigationGuideStatus.Stale, request.Status);
        Assert.Equal(addLayer, context.World.MayHaveOverlappingRegistrations);
        using var next = AcquireRegion(context, query, true);
        Assert.Equal((Fixed64)3, next.Cost);
        if (addLayer)
        {
            RegionEdit(context, "far", NavigationCellOverlayOperation.Suppress(default));
            Assert.Equal(NavigationGuideStatus.Stale, next.Status);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RegionProofNeedsTheRejectedPageAndIsScopedToOneAdmission(int pages)
    {
        using var context = CreateRegionWorld(PathAlgorithm.AStar, out var query, lowCeiling: true);
        var store = context.Pathing.NavigationGraphStore;
        var endpoints = new NavigationEndpointWorkspace(2, pages, 2, 8);
        var rays = new NavigationRayWorkspace(2, pages, 2, 16, 16);
        using var admission = new NavigationQueryAdmissionWork(context.World, store, endpoints, rays, query.Algorithm);
        foreach (bool transitions in new[] { false, true, false })
        {
            var order = new PathQuery(query.Start, query.End, query.Agent, query.AreaPolicy,
                query.Traversal, query.Algorithm, query.Budget, transitions, arrivalRadius: query.ArrivalRadius);
            admission.Begin(store.TryAcquire()!, order, TraversalMedium.Solid, TraversalMedia.Solid);
            for (int i = 0; i < 64 && admission.Status == NavigationQueryAdmissionStatus.Pending; i++)
                admission.Advance(64, 1);
            if (pages == 1)
            {
                Assert.Equal(NavigationQueryAdmissionStatus.CapacityExceeded, admission.Status);
                Assert.Equal(0, store.ActiveLeaseCount);
                return;
            }
            Assert.Equal(NavigationQueryAdmissionStatus.Success, admission.Status);
            using var result = admission.Result;
            Assert.True(result.RequiresWorldStamp);
            Assert.Equal(transitions, result.RequiresGraphVersion);
            admission.Dispose();
        }
    }

    private static TrailblazerWorldContext CreateRegionWorld(PathAlgorithm algorithm, out PathQuery query,
        bool lowCeiling = false, bool hole = false, NavigationSchedulingSettings? pacing = null,
        int? concurrentQueries = null, bool sparse = false)
    {
        var settings = PlanarSchedulingTestSettings.Create(pacing ?? NavigationSchedulingSettings.Default,
            concurrentQueries: concurrentQueries);
        var context = TrailblazerWorldContext.CreateOwned(settings: settings);
        var road = new GridConfiguration(Vector3d.Zero, new Vector3d(66, 0, 0),
            layout: new GridLayout(sparse ? GridStorageKind.Sparse : GridStorageKind.Dense));
        var far = new GridConfiguration(new Vector3d(100, 0, 0), new Vector3d(101, 0, 0));
        // Sparse storage includes the candidate at 66 even if the map
        // omits its slot. Leave the unused stretch of road unallocated.
        int firstCell = sparse ? 56 : 0;
        if (sparse)
        {
            var indices = new VoxelIndex[67 - firstCell];
            for (int x = 0; x < indices.Length; x++)
                indices[x] = new VoxelIndex(firstCell + x, 0, 0);
            Assert.True(context.World.TryAddGrid(road, indices, out ushort _));
        }
        else
            Assert.True(context.World.TryAddGrid(road, out _));
        Assert.True(context.World.TryAddGrid(far, out _));
        Assert.True(road.TryNormalize(out var binding));
        Assert.True(far.TryNormalize(out var other));
        var builder = new NavigationMapBuilder("road", binding);
        var cell = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        var low = new NavigationCell(TraversalMedia.Solid, TraversalCapability.None, default,
            Fixed64.Zero, Fixed64.One, Fixed64.Eighth);
        for (int x = firstCell; x <= (hole ? 65 : 66); x++)
            builder.AddCell(new VoxelIndex(x, 0, 0), lowCeiling && x >= NavigationSemanticPage.SlotCount ? low : cell);
        var policy = new NavigationAreaPolicyKey("walk", 1);
        GuidedPathTestScene.PublishMapAndPolicy(context, builder.Build(), 1, OverlayReplacementPolicy.Clear,
            1, new NavigationAreaPolicy(policy, [new NavigationAreaRule(true, Fixed64.Zero)]), 2);
        var remote = new NavigationMapBuilder("far", other).AddCell(default, cell).Build();
        var publish = new NavigationMapCommitOperation(new PreparedNavigationMap(remote, 1),
            OverlayReplacementPolicy.Clear, 3, context.FrameCount + 1);
        Assert.True(context.Pathing.Admit(publish));
        GuidedPathTestScene.AdvanceUntilApplied(context, publish.Receipt);

        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Zero),
            Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var start = GuidedPathTestScene.Anchor(binding, new VoxelIndex(60, 0, 0));
        var end = GuidedPathTestScene.Anchor(binding, new VoxelIndex(65, 0, 0));
        query = new PathQuery(new NavigationEndpoint(start, "road"), new NavigationEndpoint(end, "road"), profile, policy,
            new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), algorithm,
            new NavigationWorkBudget(4096, 128, 128, 1024, 128, 0, 0, 0, 256, 256, 0), false, arrivalRadius: (Fixed64)2);
        return context;
    }

    private static void RegionEdit(TrailblazerWorldContext context, string map, NavigationCellOverlayOperation change)
    {
        var delta = new NavigationMapOverlayDelta(map, cells: [change]);
        var operation = new NavigationOverlayCommitOperation(
            new PreparedNavigationOverlay(new NavigationOverlayTransaction([delta])), context.FrameCount + 10,
            context.FrameCount + 1);
        Assert.True(context.Pathing.Admit(operation));
        GuidedPathTestScene.AdvanceUntilApplied(context, operation.Receipt);
    }

    private static RegionReader AcquireRegion(TrailblazerWorldContext context, PathQuery query, bool scheduled)
    {
        NavigationGuideLease? guide = null;
        NavigationFlowFieldLease? flow = null;
        bool star = query.Algorithm == PathAlgorithm.AStar;
        if (scheduled)
        {
            using var request = Schedule(context, query);
            Complete(context, request);
            Assert.True(star ? request.TryTakeGuide(out guide) : request.TryTakeFlowField(out flow));
        }
        else
        {
            Assert.Equal(NavigationGuideStatus.Success, star
                ? context.Guides.RequestGuide(query, out guide)
                : context.Guides.RequestFlowField(query, out flow));
        }
        return new RegionReader(guide, flow);
    }

    private readonly struct RegionReader(NavigationGuideLease? guide, NavigationFlowFieldLease? flow) : System.IDisposable
    {
        internal NavigationGuideStatus Status => guide?.Status ?? flow!.Value.Status;
        internal Fixed64 Cost => guide?.TotalCost ?? flow!.Value.OriginIntegrationCost;

        public void Dispose()
        {
            guide?.Dispose();
            flow?.Dispose();
        }
    }
}
