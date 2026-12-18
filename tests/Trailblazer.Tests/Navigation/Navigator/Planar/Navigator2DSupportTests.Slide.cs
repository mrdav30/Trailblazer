using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    private static NavigationSupport2D Steep(int direction) => new(Vector2d.Zero,
        new Vector2d(Fixed64.FromFraction(12 * direction, 13), Fixed64.FromFraction(5, 13)), Fixed64.Zero);

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void SideViewSlideUsesAcceptedMotionAndRestoresGroundControl(int direction)
    {
        using var context = Scene();
        var profile = new LocomotionProfile2D(Settings).WithSlide(new SlideLocomotion2D((Fixed64)13));
        using var host = new Host(profile, context);
        var ramp = Steep(direction);
        host.Sample(ramp);
        host.RefreshSupport();
        host.IsGrounded.Should().BeFalse();
        host.Motor.Handler.Slide!.IsSliding.Should().BeTrue();
        context.Simulate();
        host.PrepareFrameMotion();
        var expected = new Vector2d(5 * direction, -12) * Fixed64.FromFraction(1, 16);
        (host.Request.Target.Center - expected).Magnitude.Should().BeLessThanOrEqualTo(Fixed64.Epsilon);
        host.Accept(expected * Fixed64.Half, Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.Pose.Center.Should().Be(expected * Fixed64.Half);
        host.IsGrounded.Should().BeTrue();
        host.Motor.Handler.Slide.IsSliding.Should().BeFalse();
        Step(context, host, new TrekRequest2D(null, true));
        host.Velocity.Should().Be(new Vector2d(0, 3));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredSlideRequiresANewPhysicalSample(bool memoryPack)
    {
        using var context = Scene();
        using var other = Scene();
        var profile = new LocomotionProfile2D(Settings).WithSlide(new SlideLocomotion2D(Fixed64.Two));
        using var source = new Host(profile, context);
        using var restored = new Host(profile.CreateForActor(), other);
        source.Sample(Steep(1));
        source.RefreshSupport();
        Step(context, source, default);
        other.Simulate();
        other.LateSimulate();
        var payload = SerializationUtility.SerializeRecord(source, memoryPack);
        var slide = restored.Motor.Handler.Slide!;
        slide.IsEnabled = false;
        SerializationUtility.PopulateRecord(restored, payload, memoryPack);
        slide.IsEnabled.Should().BeTrue();
        slide.IsSliding.Should().BeFalse();
        restored.SupportStatus.Should().Be(NavigationSupportStatus.Unavailable);
        restored.Sample(Steep(1));
        restored.RefreshSupport();
        slide.IsSliding.Should().BeTrue();
        var brake = new TrekRequest2D(-Vector2d.Right, false);
        Step(context, source, brake);
        Step(other, restored, brake);
        restored.Pose.Should().Be(source.Pose);
        restored.Velocity.Should().Be(source.Velocity);
    }

    [Fact]
    public void CertifiedBendKeepsItsTargetOverSteepEvidence()
    {
        using var context = GuidedStepScene();
        using var host = new Host(new LocomotionProfile2D(Settings).WithSlide(), context);
        host.Sample(SupportAt(Vector2d.Zero));
        host.RefreshSupport();
        ApplySideView(host).Should().Be(NavigationGuideStatus.Success);
        Step(context, host, default);
        context.Simulate();
        host.PrepareFrameMotion();
        host.Request.Target.Center.Should().Be(Bend);
        host.Accept(Bend, Steep(-1));
        host.CommitFrameMotion();
        context.LateSimulate();
        host.Motor.Handler.Slide!.IsSliding.Should().BeTrue();
        Step(context, host, default);
        host.Request.Target.Center.Should().Be(Bend + Vector2d.Right * Fixed64.Quarter);
        host.GuidanceStatus.Should().Be(NavigationGuideStatus.Success);
    }
}
