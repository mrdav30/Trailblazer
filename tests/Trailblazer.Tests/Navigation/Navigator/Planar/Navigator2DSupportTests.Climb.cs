using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Fact]
    public void ClimbInputRequiresASignedUnitAxis()
    {
        var input = default(TrekRequest2D);
        Assert.Throws<ArgumentException>(() => input.WithClimb(-Fixed64.One - Fixed64.MinIncrement));
        Assert.Throws<ArgumentException>(() => input.WithClimb(Fixed64.One + Fixed64.MinIncrement));
    }

    [Fact]
    public void SideViewClimb_OnlyAFreshGrabReplacesGuidanceAndBypassesCarrierMotion()
    {
        using var context = GuidedStepScene(flat: true);
        var body = new NavigationAgentProfile2D(Profile.Mode, Profile.Radius, Profile.AxisLength, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia, TraversalCapability.Climb);
        var profile = new LocomotionProfile2D(Settings).WithClimb(new ClimbLocomotion2D((Fixed64)8, (Fixed64)128));
        using var host = new Host(profile, context, body);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        var ladder = new Ladder();
        host.Motor.Handler.Climb!.ClimbResolver = ladder;
        var input = default(TrekRequest2D).WithClimb(Fixed64.Half)
            .WithFlight(Vector2d.Right, false).WithJumpHeld().WithSwim(Vector2d.Right).WithControlledDescent();
        Step(context, host, input);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        var climb = host.Motor.Handler.Climb!;
        climb.IsClimbing.Should().BeFalse();

        host.Sample(new NavigationSupport2D(default, Vector2d.Forward, Fixed64.One,
            new NavigationCarrier2D(7, 11, default, default)));
        host.RefreshSupport();
        host.OnCarrier = () => Assert.Fail("A manual grab should bypass carrier motion.");
        ladder.Available = true;
        context.Simulate();
        host.PrepareFrameMotion(input);
        climb.IsClimbing.Should().BeFalse();
        host.Request.Target.Center.Should().Be(host.Pose.Center + Vector2d.Forward * Fixed64.Quarter);
        host.Accept(host.Pose.Center + Vector2d.Forward * Fixed64.FromFraction(1, 8), null);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().BeNull();
        host.HasArrived.Should().BeFalse();
        host.Velocity.Should().Be(Vector2d.Forward * Fixed64.Two);
        climb.IsClimbing.Should().BeTrue();
        climb.AttachmentId.Should().Be(19);
        ladder.Available = false;
        Step(context, host, input);
        climb.IsClimbing.Should().BeFalse();
    }

    [Fact]
    public void ClimbGripSurvivesRejectedPostureButEndsWhenTheBodyChanges()
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new PostureHost(context, initial: Posture(Profile.AxisLength, TraversalCapability.Climb));
        host.SetLocomotionProfile(host.Motor.Handler.Profile.WithClimb());
        host.Motor.Handler.Climb!.ClimbResolver = new Ladder { Available = true };
        host.RefreshSupport();
        host.Turning.RequestTurnDirection(Vector2d.Right, -Vector2d.Right);
        context.Simulate();
        host.PrepareFrameMotion(default(TrekRequest2D).WithClimb(Fixed64.Zero));
        host.CommitFrameMotion();
        context.LateSimulate();
        var climb = host.Motor.Handler.Climb!;
        climb.IsClimbing.Should().BeTrue();

        host.Facing.Should().Be(Vector2d.Right);
        host.Turning.HasPendingTurn.Should().BeTrue();
        var compact = new NavigationAgentProfile2D(Profile.Mode, Fixed64.FromFraction(1, 8), default, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia, TraversalCapability.Climb);
        host.AcceptReplacement = false;
        host.TryReplaceNavigationProfile(compact).Should().Be(NavigationProfileReplacementStatus.PhysicalFitRejected);
        climb.AttachmentId.Should().Be(19);
        host.Turning.CollisionRadius.Should().Be(Profile.Radius);
        host.AcceptReplacement = true;
        host.TryReplaceNavigationProfile(compact).Should().Be(NavigationProfileReplacementStatus.Applied);
        climb.IsClimbing.Should().BeFalse();
        climb.AttachmentId.Should().BeNull();
        host.Turning.CollisionRadius.Should().Be(compact.Radius);
        host.Turning.HasPendingTurn.Should().BeTrue();
        context.Simulate();
        host.PrepareFrameMotion();
        host.CommitFrameMotion();
        context.LateSimulate();
        host.Facing.Should().Be(-Vector2d.Right);
    }

    private sealed class Ladder : IClimbAffordanceResolver2D
    {
        internal bool Available { get; set; }

        public bool TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot)
        {
            var foot = new Vector2d(pose.Center.X, Fixed64.Zero);
            snapshot = new(ClimbAffordanceKind.Ladder, 19, 1, foot, foot + Vector2d.Forward);
            return Available;
        }
    }
}
