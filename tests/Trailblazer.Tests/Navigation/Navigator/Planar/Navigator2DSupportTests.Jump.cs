using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    private static LocomotionProfile2D JumpProfile(NavigationMotorSettings2D settings) =>
        new LocomotionProfile2D(settings).WithJump(new JumpLocomotion2D(
            extraJumpHeight: Fixed64.One, cooldownTime: Fixed64.Half, perpendicularJumpAmount: Fixed64.Zero));

    [Fact]
    public void DisabledJumpKeepsTheGuideAndReenabledJumpReleasesIt()
    {
        using var context = GuidedStepScene(flat: true);
        var profile = JumpProfile(Settings);
        using var host = new Host(profile, context);
        host.Sample(Ground);
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);

        var launch = new NavigationInput2D(null, true);
        profile.Jump!.IsEnabled = false;
        Step(context, host, launch);
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.Quarter);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);

        host.Locomotion.Jump!.IsEnabled = true;
        Step(context, host, launch);
        host.Pose.Center.Should().Be(new Vector2d(Fixed64.Quarter, Fixed64.Quarter));
        host.GuidanceStatus.Should().BeNull();
    }

    [Fact]
    public void OnlyAnAdmittedJumpReleasesGuidanceAtTheCooldownBoundary()
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(JumpProfile(Settings), context);
        host.Sample(Ground);
        host.RefreshSupport();
        var jump = new NavigationInput2D(null, true);
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, new NavigationInput2D(null, true, blockJump: true));
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        host.Pose.Center.Should().Be(Vector2d.Zero);

        // Clip the launch to 1 unit/s so the actor lands well before the eight-step cooldown expires.
        context.Simulate();
        host.PrepareFrameMotion(jump);
        host.Request.Target.Center.Should().Be(Vector2d.Forward * Fixed64.Quarter);
        host.Accept(Vector2d.Forward * Fixed64.FromFraction(1, 16), null);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.GuidanceStatus.Should().BeNull();
        host.Velocity.Y.Should().Be(Fixed64.One);
        Step(context, host, default);
        context.Simulate();
        host.PrepareFrameMotion();
        host.Request.Target.Center.Should().Be(Vector2d.Zero);
        host.Accept(Vector2d.Zero, Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.IsGrounded.Should().BeTrue();
        host.Locomotion.IsCoolingDown.Should().BeTrue();

        for (int elapsed = 3; elapsed <= 5; elapsed++)
            Step(context, host, default);
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, jump); // Six steps elapsed. Consume the source anchor.
        Step(context, host, jump); // Seven steps elapsed. Continue along the guide.
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.Quarter);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
        host.Locomotion.IsCoolingDown.Should().BeTrue();
        Step(context, host, jump);
        host.Pose.Center.Should().Be(new Vector2d(Fixed64.Quarter, Fixed64.Quarter));
        host.GuidanceStatus.Should().BeNull();
        context.Pathing.NavigationAStarAdmissionGate.PayloadCache.ActiveLeaseCount.Should().Be(0);
    }

    [Fact]
    public void HoldingNeverSpendsAnExtraLaunchAndReleaseRequiresANewEdge()
    {
        using var context = Scene();
        using var host = new Host(JumpProfile(ExtraJumpSettings), context);
        host.Sample(Ground);
        host.RefreshSupport();
        var edge = new NavigationInput2D(null, true).WithJumpHeld();
        var held = default(NavigationInput2D).WithJumpHeld();
        Step(context, host, edge);
        host.Sample(null);
        host.RefreshSupport();
        Step(context, host, new NavigationInput2D(null, false, blockJump: true).WithJumpHeld());
        host.Velocity.Y.Should().Be((Fixed64)4);
        host.Locomotion.IsCoolingDown.Should().BeFalse();
        Step(context, host, default);
        host.Velocity.Y.Should().Be((Fixed64)3);
        host.Locomotion.IsHoldingJump.Should().BeFalse();
        Step(context, host, held);
        host.Velocity.Y.Should().Be(Fixed64.Two);

        // The second edge adds four to the remaining upward speed after this step's gravity.
        Step(context, host, edge);
        host.Velocity.Y.Should().Be((Fixed64)5);
        host.Locomotion.IsCoolingDown.Should().BeTrue();
        for (int i = 1; i <= 4; i++)
        {
            Step(context, host, held);
            host.Velocity.Y.Should().Be((Fixed64)5);
        }
        Step(context, host, held);
        host.Velocity.Y.Should().Be((Fixed64)4);
    }

    [Fact]
    public void FullyBlockedLaunchSpendsNothingAndDisablingJumpEndsTheHold()
    {
        using var context = Scene();
        var profile = JumpProfile(Settings);
        using var host = new Host(profile, context);
        host.Sample(Ground);
        host.RefreshSupport();
        var jump = new NavigationInput2D(null, true).WithJumpHeld();
        context.Simulate();
        host.PrepareFrameMotion(jump);
        host.Request.Target.Center.Should().Be(Vector2d.Forward * Fixed64.Quarter);
        host.Accept(Vector2d.Zero, Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.Locomotion.IsHoldingJump.Should().BeFalse();
        host.Locomotion.IsCoolingDown.Should().BeFalse();
        Step(context, host, jump);
        host.Locomotion.IsHoldingJump.Should().BeTrue();
        host.Velocity.Y.Should().Be((Fixed64)4);

        host.SetLocomotionProfile(profile.WithoutJump());
        host.Locomotion.IsHoldingJump.Should().BeFalse();
        host.Velocity.Y.Should().Be((Fixed64)4);
        Step(context, host, jump);
        host.Velocity.Y.Should().Be((Fixed64)3);
        host.SetLocomotionProfile(profile);
        Step(context, host, jump);
        host.Velocity.Y.Should().Be(Fixed64.Two);
    }
}
