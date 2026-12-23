using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Uses the same guided speed choice for supported travel, flight and swimming.</content>
public sealed partial class Navigator2DSupportTests
{
    [Fact]
    public void TurnBeforeMovingFlipsTheSideViewActorOnItsSupport()
    {
        using var context = GuidedStepScene();
        using var host = new Host(context, pose: new NavigationPose2D(HighAnchor, default));
        host.Sample(SupportAt(HighAnchor));
        host.RefreshSupport();
        // A purely vertical leg never requires a flip.
        host.SelectGuidedSpeed = (leg, speed) =>
            NavTurning2D.NeedsTurn(host.Facing, new Vector2d(leg.X, default)) ? TrekSpeed.Stationary : speed;
        Assert.Equal(NavigationGuideStatus.Success, ApplySideView(host, descending: true));

        Frame(HighAnchor, Vector2d.Right);
        Frame(HighAnchor, -Vector2d.Right);
        for (int i = 3; i >= 0; i--)
            Frame(Bend + Vector2d.Right * (Fixed64.Quarter * i), -Vector2d.Right);
        Frame(default, -Vector2d.Right);
        Assert.True(host.HasArrived);

        void Frame(Vector2d center, Vector2d facing)
        {
            context.Simulate();
            host.Simulate();
            Assert.Equal(new NavigationPose2D(center, default), host.Request.Target);
            host.Accept(center, SupportAt(center));
            host.LateSimulate();
            context.LateSimulate();
            Assert.Equal(facing, host.Facing);
            Assert.Equal(SupportAt(center).HasValue, host.IsGrounded);
        }
    }

    [Theory]
    [InlineData(TraversalMedium.Gas)]
    [InlineData(TraversalMedium.Liquid)]
    public void TurnBeforeMovingKeepsTheVolumeHeadingAtRestAndResumesAtTheRequestedSpeed(TraversalMedium medium)
    {
        using var context = GuidedScene(MediaMap(NavigationMode2D.TopDown, medium));
        using var host = MediaHost(context, NavigationMode2D.TopDown, medium, Vector2d.Right);
        bool flying = medium == TraversalMedium.Gas;
        var contact = flying ? NavigationWaterContact2D.Dry : NavigationWaterContact2D.TopDown(true);
        host.Result = Sample(host.Pose);
        host.RefreshSupport();
        host.Turning!.Settings = TurnSettings.Immediate;
        host.SelectGuidedSpeed = (leg, speed) =>
            NavTurning2D.IsAligned(host.Pose.RotationRadians, leg) ? speed : TrekSpeed.Stationary;
        Assert.Equal(NavigationGuideStatus.Success,
            host.ApplyGuidedTrekRequest(UpperVolume, SideViewPolicy, PathAlgorithm.AStar, MediaBudget));

        Frame(default, default);
        Frame(default, Fixed64.HalfPi);
        for (int i = 1; i <= 8; i++)
            Frame(Fixed64.Eighth * i, Fixed64.HalfPi);
        Assert.True(host.HasArrived);

        NavigationMotionResult2D Sample(NavigationPose2D pose) =>
            new(pose, NavigationSupportStatus.NotApplicable, water: contact);

        void Frame(Fixed64 distance, Fixed64 rotation)
        {
            context.Simulate();
            host.Simulate(default(TrekRequest2D).WithFlightPermission(flying).WithSpeed(TrekSpeed.Moderate));
            Assert.Equal(new NavigationPose2D(Vector2d.Right + Vector2d.Forward * distance, rotation), host.Request.Target);
            host.Result = Sample(host.Request.Target);
            host.LateSimulate();
            context.LateSimulate();
            Assert.Equal(medium, host.CurrentMedium);
        }
    }
}
