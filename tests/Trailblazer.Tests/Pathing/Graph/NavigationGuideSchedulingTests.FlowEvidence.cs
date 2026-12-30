using GridForge.Spatial;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationGuideSchedulingTests
{
    [Fact]
    public void SharingEvidenceKeepsTheSurvivingReaderAtItsOwnStart()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line,
            new NavigationSchedulingSettings(operationStepLimit: 1), cells: 10);
        using var first = Schedule(context, FromCell(line, 7));
        using var middle = Schedule(context, FromCell(line, 3));
        using var last = Schedule(context, line);
        for (int i = 0; i < 256 && last.FlowProof == null; i++)
            context.Simulate();
        Assert.NotNull(middle.FlowProof);
        Assert.NotNull(last.FlowProof);
        Assert.Same(middle.FlowProof.Reads, last.FlowProof.Reads);
        Assert.NotEqual(middle.FlowProof.Start.Node, last.FlowProof.Start.Node);
        middle.Dispose();
        Assert.Null(middle.FlowProof);
        Complete(context, last);
        Assert.True(last.TryTakeFlowField(out var result));
        using var held = result!.Value;
        Assert.Equal((FixedMathSharp.Fixed64)9, held.OriginIntegrationCost);
        Assert.Equal(6, Diagnostics(context, line.Algorithm).EndpointCandidates);
        Assert.Equal(0, context.Guides.Scheduler.RetainedFlowProofBytes);
    }

    [Fact]
    public void EvidenceMustMatchTheStampBudgetAndOriginalReadOrder()
    {
        using var context = CreateContext(PathAlgorithm.FlowField, out var line);
        var store = context.Pathing.NavigationGraphStore;
        Assert.True(store.Current.AreaCatalog.TryGet(line.AreaPolicy, out var policy));
        using var resolved = new NavigationResolvedPathQuery();
        var meter = new NavigationWorkMeter(line.Budget);
        void Bind(ulong stamp)
        {
            resolved.Dispose();
            resolved.Bind(store.TryAcquire()!, line, default, default, policy!, TraversalMedium.Solid,
                TraversalMedia.Solid, meter, stamp, false);
        }
        Bind(1);
        var deps = new NavigationDependencyWorkspace(2, 1);
        deps.TryRecordPage("a", 0);
        deps.TryRecordPage("a", 1);
        var first = new NavigationFlowAdmissionProof(resolved, line.Budget, deps, null);
        var reads = first.Reads;
        Assert.True(reads.Matches(resolved, line.Budget, deps));
        Bind(2);
        Assert.False(reads.Matches(resolved, line.Budget, deps));
        Bind(1);
        var depleted = new NavigationFlowAdmissionProof(resolved, default, deps, first);
        Assert.NotSame(reads, depleted.Reads);
        Assert.Equal(default, depleted.Reads.Remaining);
        Assert.Equal(line.Budget, reads.Remaining);
        deps.TryRecordComponent(Key(0));
        Assert.False(reads.Matches(resolved, line.Budget, deps));
        deps.Reset();
        deps.TryRecordPage("a", 1);
        Assert.False(reads.Matches(resolved, line.Budget, deps));
        deps.TryRecordPage("a", 0);
        Assert.False(reads.Matches(resolved, line.Budget, deps));
        deps.Reset();
        deps.TryRecordPage("b", 0);
        deps.TryRecordPage("a", 1);
        Assert.False(reads.Matches(resolved, line.Budget, deps));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FirstLargeSearchPreservesEveryReadWhenGrowingItsScratch(bool manyPages)
    {
        var workspace = new NavigationFlowFieldWorkspace(1, 40, 8, 64, 64, 64);
        var deps = workspace.EndpointWorkspace.Dependencies;
        using var context = CreateContext(PathAlgorithm.FlowField, out var line);
        var store = context.Pathing.NavigationGraphStore;
        Assert.True(store.Current.AreaCatalog.TryGet(line.AreaPolicy, out var policy));
        using var resolved = new NavigationResolvedPathQuery();
        var meter = new NavigationWorkMeter(line.Budget);
        resolved.Bind(store.TryAcquire()!, line, default, default, policy!, TraversalMedium.Solid,
            TraversalMedia.Solid, meter, 1, false);
        var frontier = new NavigationFlowContinuation(workspace);
        frontier.Begin(resolved, deps);
        deps.RecordTransitionDependency();
        int pages = manyPages ? 40 : 1;
        int components = manyPages ? 1 : 8;
        for (int i = 0; i < pages; i++)
            Assert.True(deps.TryRecordPage("map", i));
        for (int i = 0; i < components; i++)
            Assert.True(deps.TryRecordComponent(Key(i)));
        frontier.EndCapture(deps);
        frontier.Save(meter);
        deps.Reset();
        Assert.True(deps.TryRecordPage("map", 0));
        Assert.True(frontier.TryResume(resolved, workspace, null));
        int lookups = 2 * (pages + components);
        Assert.True(frontier.Restore(deps, ref lookups, out bool fits));
        Assert.True(fits);
        Assert.True(deps.HasTransitionDependency);
        Assert.Equal(pages, deps.PageCount);
        Assert.Equal(components, deps.ComponentCount);
        for (int i = 0; i < pages; i++)
            Assert.Equal(i, deps.Pages[i].PageIndex);
        for (int i = 0; i < components; i++)
            Assert.Equal(Key(i), deps.Components[i]);
    }

    private static NavigationSurfaceComponentKey Key(int x) => new(
        new NavigationCellAddress("map", new VoxelIndex(x, 0, 0)), TraversalMedium.Solid);
}
