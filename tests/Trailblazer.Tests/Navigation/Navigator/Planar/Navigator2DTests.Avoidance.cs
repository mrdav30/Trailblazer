using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Checks repeated accepted movement past one parked top-down neighbor.</content>
public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, false)]
    [InlineData(PathAlgorithm.FlowField, true)]
    public void TopDownGuidedAvoidancePassesAnOverlappingNeighborWithoutRepeatedHardTurns(
        PathAlgorithm algorithm, bool avoid)
    {
        using var context = CreateScene(false);
        using var actor = new Host(context, default, Fixed64.Quarter, modules: NavigatorModules.Steering);
        var parked = new Vector2d(-1, 3) / (Fixed64)16;
        using var peer = new Host(context, parked, Fixed64.Quarter, alternateId: true);
        Step(context, peer);
        if (avoid)
            actor.Steering!.BehaviorWeights = new() { Avoidance = Fixed64.One };
        Assert.Equal(NavigationGuideStatus.Success, actor.ApplyGuidedTrekRequest(Cell(1, 0), Policy.Key, algorithm, Budget));

        // A short stride keeps the same overlapping neighbor in range for many commits.
        // Feeding each dodge into the next approach used to cause 39 turns over 30 degrees.
        const int straightSteps = 128;
        var stride = Fixed64.One / (Fixed64)straightSteps;
        var cosine30 = FixedMath.Sqrt(Fixed64.Three) * Fixed64.Half;
        var previous = Vector2d.Right;
        bool dodged = false;
        Assert.Equal(Vector2d.Zero, Move()); // Consume the source.
        for (int step = 1; step <= 2 * straightSteps && !actor.HasArrived; step++)
        {
            var start = actor.Pose.Center;
            var center = Move();
            var direction = (center - start).Normalized;
            Assert.True(Vector2d.Dot(previous, direction) >= cosine30, $"Hard turn on step {step}.");
            Assert.True(Vector2d.CompareMagnitudeSquared(center - parked, start - parked) > 0);
            Assert.True(Vector2d.CompareMagnitudeSquared(Vector2d.Right - center, Vector2d.Right - start) < 0);
            if (!avoid)
                Assert.Equal(start + Vector2d.Right * stride, center);
            dodged |= center.Y < Fixed64.Zero;
            previous = direction;
        }
        Assert.Equal(avoid, dodged);
        Assert.True(actor.HasArrived);
        Assert.Equal(Vector2d.Right, actor.Pose.Center);

        Vector2d Move()
        {
            context.Simulate();
            actor.Simulate(stride);
            actor.Accept(actor.Request.Target.Center);
            actor.LateSimulate();
            context.LateSimulate();
            return actor.Pose.Center;
        }
    }
}
