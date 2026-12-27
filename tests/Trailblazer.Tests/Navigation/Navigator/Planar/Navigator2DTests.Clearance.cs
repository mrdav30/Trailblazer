using FixedMathSharp;
using GridForge.Configuration;
using GridForge.Grids;
using GridForge.Grids.Topology;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, 0)]
    [InlineData(PathAlgorithm.AStar, 1)]
    [InlineData(PathAlgorithm.AStar, 1, true)]
    [InlineData(PathAlgorithm.FlowField, 0)]
    [InlineData(PathAlgorithm.FlowField, 1)]
    public void TopDownDodgeFallsBackOnlyWhenTheBodyWouldClipTheWall(PathAlgorithm algorithm, int row, bool gradual = false)
    {
        using var context = CreateScene(false);
        var start = Vector2d.Forward * (Fixed64)row;
        using var host = new Host(context, start, Fixed64.Quarter, speed: (Fixed64)6);
        // At 16 Hz this reaches straight travel speed in one frame, but cannot rotate
        // all six units of velocity onto the (1, 2) dodge in the next frame.
        if (gradual)
            host.SetLocomotionProfile(host.Motor!.Handler.Profile.WithMove(new MoveLocomotion2D((Fixed64)96, Fixed64.One)));
        using var direct = new NavSteering2D(context, "plane", null, At(start), host.NavigationProfile);
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(Cell(1, row), Policy.Key, algorithm, Budget));
        Assert.Equal(NavigationGuideStatus.Success, direct.ApplyGuidedTrekRequest(Cell(1, row), Policy.Key, algorithm, Budget));
        var distance = Fixed64.FromFraction(3, 8);
        Assert.Equal(start, Frame());
        Assert.Equal(start + Vector2d.Right * distance, Frame());

        var peer = new PlanarBody(1, new Vector3d(distance + Fixed64.Half, Fixed64.One, start.Y))
        {
            TopDownCell = Cell(1, row)
        };
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(1, row).Index, peer));
        host.Steering!.BehaviorWeights = direct.BehaviorWeights = new() { Avoidance = Fixed64.Two };
        Assert.Equal(Vector2d.Forward * Fixed64.Two, direct.ComputeCombinedSteering(host.Velocity, host.Velocity.Magnitude));
        int selections = 0;
        host.SelectGuidedSpeed = (leg, speed) =>
        {
            Assert.Equal(Vector2d.Right * (Fixed64.One - distance), leg);
            selections++;
            return speed;
        };
        var target = Frame();
        Assert.Equal(1, selections);
        if (row == 0)
        {
            // The same dodge in row one keeps its center inside the lane but crosses the last open face.
            Assert.True(target.Y > Fixed64.Quarter && target.Y < Fixed64.Half);
        }
        else
        {
            Assert.Equal(start + Vector2d.Right * (distance * Fixed64.Two), target);
            if (gradual)
                Assert.Equal(Vector2d.Right * (Fixed64)6, host.Motor!.Handler.MoveVelocity);
            host.SelectGuidedSpeed = null;
            Assert.Equal(start + Vector2d.Right, Frame());
            Assert.True(host.HasArrived && direct.HasArrived);
        }

        Vector2d Frame()
        {
            context.Simulate();
            var proposed = direct.Simulate(distance, host.Velocity);
            host.Simulate();
            Assert.Equal(NavigationGuideStatus.Success, direct.GuidanceStatus);
            Assert.Equal(direct.GuidanceStatus, host.GuidanceStatus);
            Assert.Equal(proposed, host.Request.Target.Center);
            Assert.Equal(direct.PreparedHeading, host.Motor!.PreparedTravelHeading);
            direct.LateSimulate(At(proposed));
            host.Accept(proposed);
            host.LateSimulate();
            context.LateSimulate();
            return proposed;
        }

        static NavigationMotionResult2D At(Vector2d center) =>
            new(new NavigationPose2D(center, default), NavigationSupportStatus.NotApplicable);
    }

    [Theory]
    [InlineData(1, NavigationGuideStatus.BudgetExceeded)]
    [InlineData(2, NavigationGuideStatus.Success)]
    public void TopDownBendAndStraightSweepShareTheEdgeAllowance(int edges, NavigationGuideStatus expected)
    {
        using var context = CreateScene(false);
        Assert.True(context.Pathing.TryGetPlanarBinding("plane", out var binding));
        var start = Vector2d.Forward;
        var bend = start + new Vector2d(Fixed64.Quarter, Fixed64.FromFraction(3, 8));
        var straight = start + Vector2d.Right * Fixed64.Half;
        var budget = new NavigationWorkBudget(512, 32, 0, edges, 0, 0, 0, 0, 0, 128, 0);
        Assert.Equal(NavigationGuideStatus.NoPath, context.Pathing.ValidatePlanarBend("plane", binding,
            start, bend, start + Vector2d.Right, Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, budget,
            ("plane", "plane"), out var remaining));
        Assert.True(remaining.MaxLookupProbes < budget.MaxLookupProbes);
        Assert.True(remaining.MaxCoveredVoxelIntervals < budget.MaxCoveredVoxelIntervals);
        Assert.Equal(expected, context.Pathing.ValidatePlanarMotion("plane", binding, start, straight, Fixed64.Quarter,
            Policy.Key, TraversalMedium.Solid, TraversalCapability.None, remaining, ("plane", "plane")));
    }

    [Theory]
    [InlineData(1, 1, NavigationGuideStatus.BudgetExceeded)]
    [InlineData(2, 1, NavigationGuideStatus.Success)]
    [InlineData(2, 20, NavigationGuideStatus.NoPath)]
    public void TopDownDodgeMustAffordAContinuationToTheSelectedWaypoint(int edges, int x, NavigationGuideStatus expected)
    {
        using var context = CreateScene(false);
        Assert.True(context.Pathing.TryGetPlanarBinding("plane", out var binding));
        var start = Vector2d.Forward;
        var bend = start + new Vector2d(Fixed64.Quarter, -Fixed64.Eighth);
        var budget = new NavigationWorkBudget(512, 32, 0, edges, 0, 0, 0, 0, 0, 128, 0);
        Assert.Equal(expected, context.Pathing.ValidatePlanarBend("plane", binding,
            start, bend, new Vector2d(x, 1), Fixed64.Quarter, Policy.Key, TraversalMedium.Solid,
            TraversalCapability.None, budget, ("plane", "plane"), out _));
    }

    [Theory]
    [InlineData(1, 1, 0, 0, 2)] // Interior
    [InlineData(3, 0, 8, 0, 4)] // Portal
    [InlineData(3, 3, 8, 8, 8)] // Diagonal with both shoulders
    [InlineData(1, 0, 2, 0, 3)] // Tangency on the return adds a candidate
    public void TopDownBendChargesTheEntireReturnFootprint(int x, int y, int goalX, int goalY, int addresses)
    {
        using var context = CreateScene(false);
        Assert.True(context.Pathing.TryGetPlanarBinding("plane", out var binding));
        var bend = new Vector2d(x, y) * Fixed64.Eighth;
        var goal = new Vector2d(goalX, goalY) * Fixed64.Eighth;

        Assert.Equal(NavigationGuideStatus.Success, Check(addresses));
        Assert.Equal(NavigationGuideStatus.BudgetExceeded, Check(addresses - 1));

        NavigationGuideStatus Check(int limit) => context.Pathing.ValidatePlanarBend("plane", binding,
            Vector2d.Zero, bend, goal, Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None,
            new NavigationWorkBudget(512, 32, 0, 2, 0, 0, 0, 0, 0, limit, 0), ("plane", "plane"), out _);
    }

    [Fact]
    public void TopDownBendCannotFillInTheFourthCornerOfAnLShapedSweep()
    {
        using var context = CreateScene(false);
        Assert.True(context.Pathing.TryGetPlanarBinding("plane", out var binding));
        var start = new Vector2d(1, 1);
        var bend = start + new Vector2d(Fixed64.Quarter, -Fixed64.Quarter);
        var goal = new Vector2d(2, 1);
        var radius = Fixed64.FromFraction(11, 32);
        // The bend is clear of (2, 0), but the diagonal back to the route clips it.
        Assert.Equal(NavigationGuideStatus.NoPath, context.Pathing.ValidatePlanarBend("plane", binding,
            start, bend, goal, radius, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, Budget,
            ("plane", "plane"), out var remaining));
        Assert.Equal(Budget.MaxCoveredVoxelIntervals - 8, remaining.MaxCoveredVoxelIntervals);
        Assert.Equal(NavigationGuideStatus.Success, context.Pathing.ValidatePlanarMotion("plane", binding,
            start, goal, radius, Policy.Key, TraversalMedium.Solid, TraversalCapability.None, remaining));
    }

    [Theory]
    [InlineData(GridTopologyKind.HexPrism, 1, 1)]
    [InlineData(GridTopologyKind.RectangularPrism, 2, 1)]
    [InlineData(GridTopologyKind.RectangularPrism, 2, 2)]
    public void TopDownBendSupportsHexAndWideFootprints(GridTopologyKind kind, int columns, int rows)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        var metrics = kind == GridTopologyKind.HexPrism
            ? GridTopologyMetrics.Hex(Fixed64.One, Fixed64.One)
            : GridTopologyMetrics.Rectangular(Fixed64.One / columns, Fixed64.One, Fixed64.One / rows);
        var grid = new GridConfiguration(Vector3d.Zero, new Vector3d(12, 0, 12),
            topologyKind: kind, topologyMetrics: metrics);
        Assert.True(context.World.TryAddGrid(grid, out _));
        Assert.True(context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)));
        var map = new NavigationMapBuilder("plane", grid).SetPlanarLayer(NavigationMode2D.TopDown, 0, Fixed64.Zero)
            .SetDefaultCell(Open);
        PublishLayer(context, map.Build(), 2);
        Assert.True(context.Pathing.TryGetPlanarBinding("plane", out var binding));
        Assert.True(map.GridBinding.TryGetCellPrism(new(3, 0, 3), out var prism));
        var start = prism.Center.ToVector2d();
        var bend = start + Vector2d.Right * Fixed64.Eighth;
        Assert.Equal(NavigationGuideStatus.Success, context.Pathing.ValidatePlanarBend("plane", binding,
            start, bend, start, Fixed64.FromFraction(3, 8), Policy.Key, TraversalMedium.Solid,
            TraversalCapability.None, Budget, ("plane", "plane"), out _));
    }

    [Theory]
    [InlineData(16, NavigationGuideStatus.BudgetExceeded)] // Rebinding the layer
    [InlineData(17, NavigationGuideStatus.BudgetExceeded)]
    [InlineData(18, NavigationGuideStatus.Success)]
    public void TopDownBendStillChargesTheLastGridLookup(int probes, NavigationGuideStatus expected)
    {
        using var context = CreateScene(false);
        Assert.True(context.Pathing.TryGetPlanarBinding("plane", out var binding));
        var bend = Vector2d.Right * Fixed64.Eighth;
        var goal = Vector2d.Forward * Fixed64.Eighth;
        var budget = new NavigationWorkBudget(probes, 32, 0, 2, 0, 0, 0, 0, 0, 2, 0);
        Assert.Equal(expected, context.Pathing.ValidatePlanarBend("plane", binding, default, bend, goal, Fixed64.Quarter,
            Policy.Key, TraversalMedium.Solid, TraversalCapability.None, budget, ("plane", "plane"), out _));
    }

    [Fact]
    public void TopDownBendChecksBothGridsAcrossASeam()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        Assert.True(context.Pathing.Admit(new NavigationAreaPolicyCommitOperation(Policy, 1, 1)));
        AddLayer("west", 0, 2);
        AddLayer("east", 2, 3);
        Assert.True(context.Pathing.TryGetPlanarBinding("west", out var binding));
        var start = Vector2d.Right;
        var bend = start + Vector2d.Right * Fixed64.FromFraction(3, 8);
        var goal = Vector2d.Right * Fixed64.Two;
        Assert.Equal(NavigationGuideStatus.Success, context.Pathing.ValidatePlanarBend("west", binding,
            start, bend, goal, Fixed64.Quarter, Policy.Key, TraversalMedium.Solid, TraversalCapability.None,
            Budget, ("west", "east"), out _));

        void AddLayer(string name, int x, long sequence)
        {
            var grid = new GridConfiguration(new Vector3d(x, 0, 0), new Vector3d(x + 1, 1, 0));
            Assert.True(context.World.TryAddGrid(grid, out _));
            PublishLayer(context, new NavigationMapBuilder(name, grid)
                .SetPlanarLayer(NavigationMode2D.TopDown, 1, Fixed64.One).SetDefaultCell(Open).Build(), sequence);
        }
    }

    [Theory]
    [InlineData(14, NavigationGuideStatus.Success)]
    [InlineData(15, NavigationGuideStatus.NoPath)]
    public void TopDownBendCanClipAMissingCornerEvenWithAllCentersInOneCell(int numerator, NavigationGuideStatus expected)
    {
        using var context = CreateScene(false);
        Assert.True(context.Pathing.TryGetPlanarBinding("plane", out var binding));
        var start = new Vector2d(1, 1);
        var bend = start + Vector2d.Right * Fixed64.FromFraction(3, 8);
        var goal = start - Vector2d.Forward * Fixed64.FromFraction(3, 8);
        var radius = Fixed64.FromFraction(numerator, 32);
        // Both straight segments from the start clear (2, 0). Only the wider
        // body on the diagonal from bend to goal touches its interior.
        Assert.Equal(NavigationGuideStatus.Success, Straight(bend, Budget));
        Assert.Equal(NavigationGuideStatus.Success, Straight(goal, Budget));
        Assert.Equal(expected, context.Pathing.ValidatePlanarBend("plane", binding, start, bend, goal, radius,
            Policy.Key, TraversalMedium.Solid, TraversalCapability.None, Budget, ("plane", "plane"), out var remaining));
        if (expected == NavigationGuideStatus.NoPath)
        {
            Assert.Equal(Budget.MaxCoveredVoxelIntervals - 6, remaining.MaxCoveredVoxelIntervals);
            Assert.Equal(Budget.MaxEvaluatedEdges - 2, remaining.MaxEvaluatedEdges);
            Assert.Equal(NavigationGuideStatus.Success, Straight(goal, remaining));
        }

        NavigationGuideStatus Straight(Vector2d target, NavigationWorkBudget budget) =>
            context.Pathing.ValidatePlanarMotion("plane", binding, start, target, radius, Policy.Key,
                TraversalMedium.Solid, TraversalCapability.None, budget, ("plane", "plane"));
    }

    [Fact]
    public void TopDownDodgeCannotClaimARegionalArrivalAfterAnOffRoutePush()
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter, speed: (Fixed64)6);
        Assert.Equal(NavigationGuideStatus.Success, host.ApplyGuidedTrekRequest(Cell(2, 0), Policy.Key,
            PathAlgorithm.AStar, Budget, groupId: 7, arrivalRadius: Fixed64.One + Fixed64.Half));
        Step(context, host);
        Step(context, host);
        var peer = new PlanarBody(1, new Vector3d(-Fixed64.Eighth, Fixed64.One, default));
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(0, 0).Index, peer));
        host.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.Two };
        context.Simulate();
        host.Simulate();
        var target = host.Request.Target.Center;
        Assert.Equal(Vector2d.Right * Fixed64.FromFraction(3, 4), target);
        // Both centers are in range of the blocked goal. Only the straight step was certified.
        var pushed = target + Vector2d.Forward * Fixed64.Eighth;
        host.Accept(pushed);
        host.LateSimulate();
        context.LateSimulate();
        Assert.Equal(pushed, host.Pose.Center);
        Assert.Equal(NavigationStepOutcome.Deflected, host.LastStepOutcome);
        Assert.False(host.HasArrived);
        Assert.Equal(7, host.MovementGroupId);
        Step(context, host);
        Assert.True(host.HasArrived);
        Assert.Equal(-1, host.MovementGroupId);
    }

    [Fact]
    public void TopDownDodgeCannotRecoverByReusingALegAfterTheWorldChanges()
    {
        using var context = CreateScene(false);
        using var host = new Host(context, Vector2d.Forward, Fixed64.Quarter, speed: (Fixed64)6);
        Assert.Equal(NavigationGuideStatus.Success,
            host.ApplyGuidedTrekRequest(Cell(1, 1), Policy.Key, PathAlgorithm.AStar, Budget));
        Step(context, host);
        Step(context, host);
        var start = host.Pose.Center;
        var peer = new PlanarBody(1, new Vector3d(start.X + Fixed64.Half, Fixed64.One, start.Y))
        {
            TopDownCell = Cell(1, 1)
        };
        Assert.True(context.World.TryGetGrid(peer.Position, out var grid));
        Assert.True(grid!.TryAddVoxelOccupant(Cell(1, 1).Index, peer));
        host.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.Two };
        host.SelectGuidedSpeed = (leg, speed) =>
        {
            var extra = new GridConfiguration(new Vector3d(10, 0, 10), new Vector3d(12, 1, 12));
            Assert.True(context.World.TryAddGrid(extra, out _));
            return speed;
        };
        Step(context, host);
        Assert.Equal(NavigationGuideStatus.Stale, host.GuidanceStatus);
        Assert.Equal(start, host.Pose.Center);
        Assert.False(host.HasArrived);
    }
}
