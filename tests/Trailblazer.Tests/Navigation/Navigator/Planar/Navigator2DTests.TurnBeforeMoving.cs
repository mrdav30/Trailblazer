using FixedMathSharp;
using GridForge.Grids;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Steering;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Lets the host decide when an accepted heading permits travel on a scheduled route.</content>
public sealed partial class Navigator2DTests
{
    [Theory]
    [InlineData(PathAlgorithm.AStar, true)]
    [InlineData(PathAlgorithm.FlowField, true)]
    [InlineData(PathAlgorithm.AStar, false)]
    [InlineData(PathAlgorithm.FlowField, false)]
    public void TurnBeforeMovingUsesTheCurrentLegAndLastAcceptedAngle(PathAlgorithm algorithm, bool powered)
    {
        using var context = CreateScene(portal: false);
        var start = Vector2d.Right;
        var corner = start + Vector2d.Forward;
        var end = corner + Vector2d.Right;
        var modules = powered ? NavigatorModules.All : NavigatorModules.Steering | NavigatorModules.Turning;
        using var host = new Host(context, start, Fixed64.Quarter, modules: modules);
        host.Turning.Settings = TurnSettings.Immediate;
        host.ConfigureAcquisitionMode(NavigationAcquisitionMode.Scheduled);
        var tolerance = FixedMath.DegToRad((Fixed64)5);
        bool Aligned(Vector2d leg) => NavTurning2D.IsAligned(host.Pose.RotationRadians, leg, tolerance);

        int selections = 0;
        Vector2d selectedLeg = default;
        if (powered)
            host.SelectGuidedRate = (leg, requested) =>
            {
                selections++;
                selectedLeg = leg;
                return Aligned(leg) ? requested : TrekRate.Stationary;
            };
        else
            host.HostDisplacement = travel => Aligned(host.Steering.PreparedHeading) ? travel : default;

        // Submit after this frame's scheduler pass. Aim while waiting, then accept the source anchor.
        context.Simulate();
        Assert.Equal(NavigationGuideStatus.Pending, host.ApplyGuidedTrekRequest(Cell(2, 1), Policy.Key, algorithm, Budget));
        Frame(start, start, facing: -Vector2d.Forward);
        Assert.Equal(NavigationGuideStatus.Pending, host.GuidanceStatus);
        for (int i = 0; i < 128 && host.GuidanceStatus == NavigationGuideStatus.Pending; i++)
        {
            context.Simulate();
            Frame(start, start, facing: -Vector2d.Forward);
        }
        Assert.Equal(NavigationGuideStatus.Success, host.GuidanceStatus);

        // Reject the first turn. Even the accepted retry cannot open travel until the next step.
        Leg(corner, start, rejectTurn: true);
        Leg(corner, start);
        var first = start + Vector2d.Forward * Fixed64.Quarter;
        Leg(corner, first, facing: Vector2d.Right);
        Leg(corner, first); // The explicit aim took us out of alignment.
        for (int i = 2; i <= 4; i++)
            Leg(corner, start + Vector2d.Forward * (Fixed64.Quarter * i));
        Leg(end, corner); // Reusing the previous leg would move straight through this turn.
        for (int i = 1; i <= 4; i++)
            Leg(end, corner + Vector2d.Right * (Fixed64.Quarter * i));
        Assert.Equal(Cell(2, 1), host.LastCommittedCell!.Value.Address);

        void Leg(Vector2d waypoint, Vector2d expected, Vector2d? facing = null, bool rejectTurn = false)
        {
            context.Simulate();
            Frame(waypoint, expected, facing, rejectTurn);
        }

        void Frame(Vector2d waypoint, Vector2d expected, Vector2d? facing, bool rejectTurn = false)
        {
            var prior = host.Pose;
            var leg = waypoint - prior.Center;
            var aim = facing ?? leg;
            selections = 0;
            if (powered)
            {
                host.PrepareFrameMotion(new TrekRequest2D(null, false, facing));
                Assert.Equal(leg == default ? 0 : 1, selections);
                Assert.Equal(leg, selectedLeg);
            }
            else
                host.PrepareHostFrameMotion(Fixed64.Quarter, facing);
            Assert.Equal(leg, host.Steering.PreparedHeading);
            Assert.Equal(expected, host.Request.Target.Center);
            Assert.True(NavTurning2D.IsAligned(host.Request.Target.RotationRadians, aim));
            host.Accept(expected, rejectTurn ? prior.RotationRadians : null);
            host.CommitFrameMotion();
            context.LateSimulate();
            Assert.Equal(!rejectTurn, Aligned(aim));
            Assert.Equal(expected, host.Pose.Center);
            Assert.Equal((expected - prior.Center) * (Fixed64)16, host.Velocity);
            Assert.Equal(expected == end, host.HasArrived);
        }
    }

    [Fact]
    public void PushDuringATurnChangesOccupancyAndShortensTheHeldLeg()
    {
        using var context = CreateScene(false);
        using var host = new Host(context, default, Fixed64.Quarter);
        host.Turning.Settings = TurnSettings.Immediate;
        host.SelectGuidedRate = (leg, rate) =>
            NavTurning2D.IsAligned(host.Pose.RotationRadians, leg) ? rate : TrekRate.Stationary;
        Assert.Equal(NavigationGuideStatus.Success,
            host.ApplyGuidedTrekRequest(Cell(0, 1), Policy.Key, PathAlgorithm.AStar, Budget));
        Step(context, host);
        Assert.Equal(Cell(0, 0), host.LastCommittedCell!.Value.Address);
        var original = Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, host));

        context.Simulate();
        host.PrepareFrameMotion();
        Assert.Equal(Vector2d.Zero, host.Request.Target.Center);
        var pushed = Vector2d.Forward * Fixed64.FromFraction(3, 4);
        host.Accept(pushed);
        host.CommitFrameMotion();
        context.LateSimulate();
        Assert.Equal(pushed, host.Pose.Center);
        Assert.Equal(pushed * (Fixed64)16, host.Velocity);
        Assert.Equal(Cell(0, 1), host.LastCommittedCell!.Value.Address);
        Assert.NotEqual(original, Assert.Single(GridOccupantManager.GetOccupiedIndices(context.World, host)));
        Assert.False(host.HasArrived);

        context.Simulate();
        host.PrepareFrameMotion();
        Assert.Equal(Vector2d.Forward - pushed, host.Steering.PreparedHeading);
        host.Accept(host.Request.Target.Center);
        host.CommitFrameMotion();
        context.LateSimulate();
        Assert.Equal(Vector2d.Forward, host.Pose.Center);
        Assert.True(host.HasArrived);
    }
}
