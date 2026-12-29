using System;
using FixedMathSharp;
using GridForge.Spatial;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Steering;

public sealed class SpatialAvoidanceTests
{
    [Fact]
    public void ARearNeighborCannotReverseTheDodgeAtTheNormalizationTolerance()
    {
        var heading = (Vector3d.Right * (Fixed64.One + Fixed64.Epsilon / 2)).Normalized;
        var offset = -Vector3d.Right * Fixed64.Half;
        Assert.Equal(Vector3d.Zero, LocalSteering.Dodge(heading, offset, offset.MagnitudeSquared,
            Fixed64.Half, Fixed64.One, guided: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParallelWalkersDoNotAlternateHardTurnsOnAnOpenFloor(bool hostSeparatesBodies)
    {
        using var context = PathTestFactory.CreateContextWithGrid(new Vector3d(-2, -1, -10), new Vector3d(13, 3, 13));
        context.SetFrameRate(32);
        Assert.True(context.World.TryGetGrid(Vector3d.Zero, out var grid));
        var map = new NavigationMapBuilder("road", grid!.Configuration);
        var floor = GuidedPathTestScene.Cell(TraversalMedia.Solid);
        for (int x = 0; x <= 12; x++)
            for (int z = 0; z <= 12; z++)
                map.AddCell(new VoxelIndex(x, 1, z), floor);
        var policy = new NavigationAreaPolicy(new NavigationAreaPolicyKey("road", 1),
            new[] { new NavigationAreaRule(true, Fixed64.Zero) });
        GuidedPathTestScene.PublishMapAndPolicy(context, map.Build(), 1, OverlayReplacementPolicy.Clear, 1, policy, 2);
        context.LateSimulate();

        var profile = new NavigationAgentProfile(new KinematicBodyShape(Fixed64.Quarter, Fixed64.One, Fixed64.Half),
            Fixed64.One, Fixed64.One, TraversalMedia.Solid, TraversalCapability.None);
        var diameter = profile.Shape.Radius * 2;
        var heading = Vector3d.Right - Vector3d.Forward;
        var goal = heading * 8;
        var offset = new Vector3d(8, 0, 5) / 16;
        var a = new TestNavigator(context);
        var b = new TestNavigator(context);
        try
        {
            Start(a, Vector3d.Zero, 1);
            Start(b, offset, 2);
            var previous = heading;
            var lastSide = 0;
            var changes = 0;
            var dodged = false;
            var separated = false;
            for (int frame = 0; frame < 24; frame++)
            {
                context.Simulate();
                a.Simulate(Fixed64.Eighth);
                b.Simulate(Fixed64.Eighth);
                var first = a.RequestedFramePosition;
                var second = b.RequestedFramePosition;

                // Only the neighbor is displaced by the host. The observed walker
                // always commits its own proposal, even when their bodies overlap.
                if (hostSeparatesBodies && (second - first).Magnitude < diameter)
                {
                    second = first + (second - first).Normalized * (diameter + Fixed64.Epsilon);
                    separated = true;
                }

                var before = a.Position;
                a.AcceptPosition(first);
                b.AcceptPosition(second);
                context.LateSimulate();

                var step = a.Position - before;
                Assert.True(Vector3d.CompareDistanceSquared(a.Position, goal, before, goal) < 0);
                if (hostSeparatesBodies)
                    Assert.True((b.Position - a.Position).Magnitude >= diameter);
                dodged |= step.X != -step.Z;

                // Detect turns over 30 degrees in XZ without normalizing either step.
                // Allow a dodge and a correction, but no sustained zigzag.
                var dot = Vector3d.Dot(previous, step);
                var cross = previous.X * step.Z - previous.Z * step.X;
                var sharp = dot < Fixed64.Zero || 3 * cross * cross > dot * dot;
                var side = sharp ? cross.CompareTo(Fixed64.Zero) : 0;
                changes = side != 0 && lastSide == -side ? changes + 1 : 0;
                Assert.True(changes < 2, $"Alternating sharp turns at frame {frame}.");
                lastSide = side;
                previous = step;
            }
            Assert.True(dodged);
            Assert.Equal(hostSeparatesBodies, separated);
        }
        finally
        {
            a.Reset();
            b.Reset();
        }

        void Start(TestNavigator actor, Vector3d start, int index)
        {
            var foot = Vector3d.Down * profile.Shape.RootToFootOffsetY;
            var query = new PathQuery(new NavigationEndpoint(start + foot, "road"),
                new NavigationEndpoint(goal + foot, "road"), profile, policy.Key,
                new TraversalIntent(TraversalMedium.Solid, TraversalMedia.Solid), PathAlgorithm.AStar,
                new NavigationWorkBudget(65536, 256, 256, 4096, 4096, 0, 0, 0, 1024, 4096, 64), false);
            actor.Activate(new TrekCondition { Medium = TraversalMedium.Solid }, start, profile,
                velocity: heading.Normalized * 4, globalId: new Guid(index, 0, 0, new byte[8]),
                modules: NavigatorModules.Steering);
            actor.Steering!.BrakingPower = (Fixed64)64;
            actor.ApplyGuidedTrekRequest(query);
        }
    }
}
