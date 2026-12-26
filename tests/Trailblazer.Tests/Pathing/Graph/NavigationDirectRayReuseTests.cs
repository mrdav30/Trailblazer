using System;
using FixedMathSharp;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Pathing.Graph;

public sealed partial class NavigationDirectRayTests
{
    [Fact]
    public void AnIdenticalGoalSkipsTheTraceButChargesTheSameWork()
    {
        using var scene = new Scene(endZ: 5);
        var query = scene.Query();
        var guides = scene.Context.Guides;
        var workspace = scene.Context.Pathing.ImmediateRayWorkspace;
        var observe = workspace.ObserveSlab;
        int slabs = 0;
        SetObserver(workspace, slab =>
        {
            slabs++;
            return observe(slab);
        });

        Assert.Equal(NavigationRayStatus.Success, guides.TryGetDirectHeading(query, scene.Start, out var initial));
        Assert.True(slabs > 0);
        int[] charges = Debits(workspace.WorkMeter);
        long unions = workspace.WorkMeter.VolumeUnionChecks;
        slabs = 0;
        Assert.Equal(NavigationRayStatus.Success, guides.TryGetDirectHeading(query, scene.Start, out var repeated));
        Assert.Equal(initial, repeated);
        Assert.Equal(0, slabs);
        Assert.Equal(charges, Debits(workspace.WorkMeter));
        Assert.Equal(unions, workspace.WorkMeter.VolumeUnionChecks);

        var moved = scene.Start + Vector3d.Right * Fixed64.MinIncrement;
        guides.TryGetDirectHeading(query, moved, out _);
        Assert.True(slabs > 0);
        scene.PublishWall();
        Assert.Equal(NavigationRayStatus.Blocked, guides.TryGetDirectHeading(query, scene.Start, out var blocked));
        Assert.Equal(Vector3d.Zero, blocked);
    }

    [Fact]
    public void ADirectStartCannotAuthorizeLeavingAWorkingGuide()
    {
        using var scene = new Scene(endZ: 0);
        var start = scene.Start + Vector3d.Right * Fixed64.FromFraction(3, 4);
        var query = scene.Walker(start, scene.End);
        var guides = scene.Context.Guides;
        Assert.Equal(NavigationRayStatus.Success, guides.TryGetDirectHeading(query, start, out _));
        Assert.Equal(NavigationRayStatus.Blocked,
            guides.TryGetDirectHeading(query, start, scene.End, out _, out _, replacingGuide: true));
    }

    [Fact]
    public void AClearFloorDoesNotProveTheSameFlight()
    {
        using var scene = new Scene(endZ: 0);
        var query = scene.Query();
        var flyer = new NavigationAgentProfile(Scene.Profile.Shape, Fixed64.Zero, Fixed64.Zero,
            TraversalMedia.Solid | TraversalMedia.Gas, TraversalCapability.None);
        PathQuery Leg(TraversalMedium medium) => new(query.Start, query.End, flyer, query.AreaPolicy,
            new TraversalIntent(medium, TraversalMedia.Solid | TraversalMedia.Gas), query.Algorithm,
            query.Budget, allowTransitions: false);
        var guides = scene.Context.Guides;
        Assert.Equal(NavigationRayStatus.Success, guides.TryGetDirectHeading(Leg(TraversalMedium.Solid), scene.Start, out _));
        Assert.Equal(NavigationRayStatus.Blocked, guides.TryGetDirectHeading(Leg(TraversalMedium.Gas), scene.Start, out _));
    }

    [Fact]
    public void AJumpCapableActorCannotOpenTheSameGoalForAWalker()
    {
        using var scene = new Scene(wallKind: 2, endZ: 5);
        var query = scene.Query();
        var jumping = new NavigationAgentProfile(Scene.Profile.Shape, Fixed64.Zero, Fixed64.Zero,
            TraversalMedia.Solid, TraversalCapability.Jump);
        var capable = new PathQuery(query.Start, query.End, jumping, query.AreaPolicy, query.Traversal,
            query.Algorithm, query.Budget, allowTransitions: false);
        var guides = scene.Context.Guides;
        Assert.Equal(NavigationRayStatus.Success, guides.TryGetDirectHeading(capable, scene.Start, out _));
        Assert.Equal(NavigationRayStatus.Blocked, guides.TryGetDirectHeading(query, scene.Start, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChangeDuringLookupLeavesTheFullBudgetForAFreshTrace(bool changeWorld)
    {
        using var scene = new Scene(endZ: 5);
        var workspace = scene.Context.Pathing.ImmediateRayWorkspace;
        var request = Copy(scene.Request(), allowance: NavigationRayEndpointAllowance.DirectStart);
        ulong sequence = request.World.ChangeSequence;
        Assert.Equal(NavigationRayStatus.Success,
            scene.Context.Guides.TryGetDirectHeading(scene.Query(), scene.Start, out _));
        var meter = new NavigationWorkMeter(Scene.Budget);
        Assert.True(workspace.DirectMemo.TryReuse(request, sequence, Scene.Budget, meter));
        Assert.True(meter.LookupProbes > 0);
        meter.Reset(Scene.Budget);
        if (changeWorld)
            MutateDistantObstacle(scene);
        else
            scene.PublishWall(blocked: false);
        Assert.False(workspace.DirectMemo.TryReuse(request, sequence, Scene.Budget, meter));
        Assert.Equal(Debits(new NavigationWorkMeter(Scene.Budget)), Debits(meter));
        Assert.Equal(changeWorld ? NavigationRayStatus.Stale : NavigationRayStatus.Success,
            scene.Context.Guides.TryGetDirectHeading(scene.Query(), scene.Start, out _));
    }

    [Fact]
    public void GoalReuseIsBoundedAndRequiresExactOrderedEndpointsAndPolicy()
    {
        using var scene = new Scene(endZ: 0);
        var workspace = scene.Context.Pathing.ImmediateRayWorkspace;
        var request = Copy(scene.Request(), allowance: NavigationRayEndpointAllowance.DirectStart);
        ulong sequence = request.World.ChangeSequence;
        var meter = new NavigationWorkMeter(Scene.Budget);
        bool Hit(NavigationRayRequest ray)
        {
            meter.Reset(Scene.Budget);
            return workspace.DirectMemo.TryReuse(ray, sequence, Scene.Budget, meter);
        }

        var query = scene.Query();
        for (int i = 0; i <= NavigationDirectRayMemo.Capacity; i++)
        {
            var start = scene.Start + Vector3d.Right * Fixed64.FromRaw(i);
            Assert.Equal(NavigationRayStatus.Success, scene.Context.Guides.TryGetDirectHeading(query, start, out _));
        }
        Assert.False(Hit(request));
        var second = Copy(request, start: scene.Start + Vector3d.Right * Fixed64.MinIncrement);
        Assert.True(Hit(second));
        Assert.False(Hit(Copy(second, start: second.End, end: second.Start)));
        Assert.False(Hit(Copy(second, end: scene.End - Vector3d.Right * Fixed64.MinIncrement)));
        var revised = new NavigationAreaPolicy(new NavigationAreaPolicyKey("direct", 2),
            new[] { new NavigationAreaRule(false, Fixed64.Zero) });
        Assert.False(Hit(WithAdmission(second, Scene.Profile, revised)));
    }

    [Fact]
    public void GoalReuseFitsWithinTheSpaceSavedBySingleMapSlots()
    {
        GC.KeepAlive(new NavigationDirectRayMemo());
        long bytes = AllocationTestUtility.MeasureAllocatedBytes(() => GC.KeepAlive(new NavigationDirectRayMemo()));
        Assert.Equal(168 + 24 + 80L * NavigationDirectRayMemo.Capacity, bytes);
    }
}
