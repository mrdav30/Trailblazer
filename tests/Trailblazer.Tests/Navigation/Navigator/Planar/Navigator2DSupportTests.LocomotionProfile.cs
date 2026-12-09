using System;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Fact]
    public void SideViewLocomotionProfilesKeepJumpOptionalAndStatePerActor()
    {
        using var context = Scene();
        var jumping = new LocomotionProfile2D(Settings);
        var walking = jumping.WithoutJump();
        walking.WithoutJump().Settings.Should().Be(walking.Settings);
        jumping.JumpEnabled.Should().BeTrue();
        walking.JumpEnabled.Should().BeFalse();
        using var jumper = new Host(jumping, context);
        using var walker = new Host(walking, context, id: Guid.Parse("b48301f7-1501-4a50-ba3a-096ee82b4469"),
            pose: new NavigationPose2D(-Vector2d.Right, Fixed64.Zero));
        using var otherJumper = new Host(jumping, context, id: Guid.Parse("2bc6d0f1-52e3-4ff2-b3dd-9d2144ac1c85"),
            pose: new NavigationPose2D(Vector2d.Right, Fixed64.Zero));
        jumper.Locomotion.Should().NotBeSameAs(otherJumper.Locomotion);
        jumper.Sample(Ground);
        jumper.RefreshSupport();
        otherJumper.Sample(Ground);
        otherJumper.RefreshSupport();
        var platform = new NavigationSupport2D(default, Vector2d.Forward, Fixed64.One,
            new NavigationCarrier2D(7, 11, default, default));
        walker.Sample(platform);
        walker.RefreshSupport();
        walker.CarrierPose = new NavigationPose2D(Vector2d.Right * Fixed64.Quarter, Fixed64.Zero);

        context.Simulate();
        var jump = new NavigationInput2D(Vector2d.Right, true);
        jumper.PrepareFrameMotion(jump);
        walker.PrepareFrameMotion(jump);
        otherJumper.PrepareFrameMotion(Vector2d.Zero);
        jumper.Accept(jumper.Request.Target.Center, null);
        walker.Accept(walker.Request.Target.Center, platform);
        otherJumper.Accept(otherJumper.Request.Target.Center, Ground);
        jumper.CommitFrameMotion();
        walker.CommitFrameMotion();
        otherJumper.CommitFrameMotion();
        context.LateSimulate();

        jumper.Pose.Center.Should().Be(new Vector2d(Fixed64.Quarter, Fixed64.FromFraction(3, 16)));
        jumper.IsGrounded.Should().BeFalse();
        walker.Pose.Center.Should().Be(-Vector2d.Right * Fixed64.Half);
        walker.IsGrounded.Should().BeTrue();
        otherJumper.IsGrounded.Should().BeTrue();

        walker.Sample(null);
        walker.RefreshSupport();
        context.Simulate();
        otherJumper.PrepareFrameMotion(jump);
        walker.PrepareFrameMotion(jump);
        otherJumper.Accept(otherJumper.Request.Target.Center, null);
        walker.Accept(walker.Request.Target.Center, null);
        otherJumper.CommitFrameMotion();
        walker.CommitFrameMotion();
        context.LateSimulate();
        otherJumper.Velocity.Y.Should().Be((Fixed64)3);
        walker.Velocity.Y.Should().Be(-Fixed64.One);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void ActivePlanarLocomotionRestoresIntoMatchingProfileOnly(bool memoryPack)
    {
        using var context = Scene();
        using var restoredContext = Scene();
        using var incompatibleContext = Scene();
        var profile = new LocomotionProfile2D(Settings);
        using var source = new Host(context);
        using var restored = new Host(profile, restoredContext);
        using var incompatible = new Host(profile.WithoutJump(), incompatibleContext);
        source.Sample(Ground);
        source.RefreshSupport();
        Step(context, source, new NavigationInput2D(-Vector2d.Right, true));
        source.Velocity.Y.Should().Be((Fixed64)3);
        object record = SerializationUtility.SerializeRecord(source, memoryPack);

        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(incompatible, record, memoryPack));
        incompatible.Pose.Center.Should().Be(Vector2d.Zero);
        incompatible.Facing.Should().Be(Vector2d.Right);
        SerializationUtility.PopulateRecord(restored, record, memoryPack);
        restored.Pose.Should().Be(source.Pose);
        restored.Facing.Should().Be(source.Facing);

        var extraJump = new NavigationInput2D(Vector2d.Zero, true);
        Step(context, source, extraJump);
        Step(restoredContext, restored, extraJump);
        restored.Pose.Should().Be(source.Pose);
        restored.Velocity.Should().Be(source.Velocity);
        restored.Velocity.Y.Should().Be(Fixed64.Two);
    }
}
