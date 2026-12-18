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
    public void SteeringFollowsCommittedFallAndChangesOnlyBetweenFrames()
    {
        using var context = Scene();
        var profile = new LocomotionProfile2D(Settings).WithControlledDescent(Fixed64.One, (Fixed64)4, Fixed64.Half);
        var locked = profile.WithControlledDescent(Fixed64.One, (Fixed64)4, Fixed64.Zero);
        using var host = new Host(profile, context);
        host.Sample(Ground);
        host.RefreshSupport();
        var walk = new NavigationInput2D(Vector2d.Right * Fixed64.Half, false);
        var deploy = walk.WithControlledDescent();
        context.Simulate();
        host.PrepareFrameMotion(new NavigationInput2D(walk.Move, true).WithControlledDescent());
        host.Accept(host.Request.Target.Center, null);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.Velocity.Should().Be(new Vector2d(Fixed64.Two, (Fixed64)3));
        foreach (int vertical in new[] { 2, 1, 0, -1 })
        {
            Step(context, host, deploy);
            host.Velocity.Should().Be(new Vector2d(Fixed64.Two, (Fixed64)vertical));
        }

        context.Simulate();
        host.PrepareFrameMotion(deploy);
        var target = host.Request.Target.Center;
        (target - host.Pose.Center).Should().Be(new Vector2d(Fixed64.FromFraction(1, 16), -Fixed64.FromFraction(1, 16)));
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(locked));
        host.Accept(target - Vector2d.Right * Fixed64.FromFraction(1, 32), null);
        host.CommitFrameMotion();
        host.Velocity.Should().Be(new Vector2d(Fixed64.Half, -Fixed64.One));
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(locked));
        context.LateSimulate();

        host.SetLocomotionProfile(locked);
        Step(context, host, walk);
        host.Velocity.Should().Be(new Vector2d(Fixed64.Two, -Fixed64.Two));
        Step(context, host, new NavigationInput2D(walk.Move, false, -Vector2d.Right).WithControlledDescent());
        host.Velocity.Should().Be(new Vector2d(Fixed64.Zero, -Fixed64.FromFraction(7, 4)));
        host.Facing.Should().Be(-Vector2d.Right);
        host.SetLocomotionProfile(locked.WithoutControlledDescent());
        Step(context, host, deploy);
        host.Velocity.Should().Be(new Vector2d(Fixed64.Two, -Fixed64.FromFraction(11, 4)));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void MidFallReplayRestoresControlAndResumesOrdinarySpeedOnRelease(bool memoryPack)
    {
        using var context = Scene();
        using var restoredContext = Scene();
        var profile = new LocomotionProfile2D(Settings)
            .WithControlledDescent(Fixed64.One, (Fixed64)8).WithMove();
        using var host = new Host(profile.CreateForActor(), context);
        using var restored = new Host(profile.CreateForActor(), restoredContext);
        host.Locomotion.Forces.TerminalVelocity = Fixed64.Two;
        Step(context, host, default);
        Step(context, host, default);
        Step(context, host, default(NavigationInput2D).WithControlledDescent());
        var payload = SerializationUtility.SerializeRecord(host, memoryPack);
        for (int frame = 0; frame < 3; frame++)
        {
            restoredContext.Simulate();
            restoredContext.LateSimulate();
        }

        restored.Locomotion.Fall!.IsEnabled = false;
        SerializationUtility.PopulateRecord(restored, payload, memoryPack);
        Assert.True(restored.Locomotion.Fall.IsControlledDescending);
        Assert.True(restored.Locomotion.Fall.IsFalling);
        Assert.Equal(Fixed64.FromFraction(-3, 2), restored.Velocity.Y);
        var input = new NavigationInput2D(Vector2d.Right, false);
        Step(context, host, input);
        Step(restoredContext, restored, input);
        Assert.False(restored.Locomotion.Fall.IsControlledDescending);
        Assert.Equal(-Fixed64.Two, restored.Velocity.Y);
        Assert.Equal(host.Pose, restored.Pose);
        Assert.Equal(host.Velocity, restored.Velocity);
    }

    [Fact]
    public void ControlledDescentSlowsExistingFallAndCanReleaseAndRedeploy()
    {
        using var context = Scene();
        var profile = new LocomotionProfile2D(Settings).WithControlledDescent(Fixed64.One, (Fixed64)4);
        using var host = new Host(profile, context, pose: new NavigationPose2D(Vector2d.Forward * (Fixed64)2, Fixed64.Zero));
        var walk = new NavigationInput2D(Vector2d.Right, false);
        var deploy = walk.WithControlledDescent();

        Step(context, host, deploy);
        host.Velocity.Y.Should().Be(-Fixed64.One);
        Step(context, host, walk);
        host.Velocity.Y.Should().Be(-Fixed64.Two);
        foreach (int quarters in new[] { -7, -6, -5, -4, -4 })
        {
            Step(context, host, deploy);
            host.Velocity.Should().Be(new Vector2d(Settings.MoveSpeed, Fixed64.FromFraction(quarters, 4)));
            host.IsGrounded.Should().BeFalse();
        }

        Step(context, host, walk);
        host.Velocity.Y.Should().Be(-Fixed64.Two);
        Step(context, host, deploy);
        host.Velocity.Y.Should().Be(-Fixed64.FromFraction(7, 4));
        host.SetLocomotionProfile(profile.WithoutControlledDescent());
        Step(context, host, deploy);
        host.Velocity.Y.Should().Be(-Fixed64.FromFraction(11, 4));

        host.SetLocomotionProfile(profile);
        context.Simulate();
        host.PrepareFrameMotion(deploy);
        host.Accept(new Vector2d(host.Request.Target.Center.X, Fixed64.Zero), Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.IsGrounded.Should().BeTrue();
        Step(context, host, deploy);
        host.Velocity.Y.Should().Be(Fixed64.Zero);
        Step(context, host, new NavigationInput2D(Vector2d.Zero, true).WithControlledDescent());
        host.Velocity.Y.Should().Be((Fixed64)3);
        Step(context, host, deploy);
        host.Velocity.Y.Should().Be(Fixed64.Two);
    }

    [Fact]
    public void ControlledDescentRoundsDecelerationBeforeAddingItToFallingSpeed()
    {
        using var context = Scene();
        context.SetFrameRate(2);
        context.Forces.GravityForce = Fixed64.FromRaw(6);
        var settings = NavigationMotorSettings2D.SideView(Fixed64.Zero);
        var profile = new LocomotionProfile2D(settings).WithControlledDescent(Fixed64.MinIncrement, Fixed64.MinIncrement);
        using var host = new Host(profile, context);
        var deploy = default(NavigationInput2D).WithControlledDescent();

        Step(context, host, deploy);
        host.Pose.Center.Y.Should().Be(Fixed64.FromRaw(-2));
        Step(context, host, deploy);
        host.Pose.Center.Y.Should().Be(Fixed64.FromRaw(-4));
    }

    [Fact]
    public void ControlledDescentTuningRequiresPositiveValuesAndSideView()
    {
        using var context = Scene(NavigationMode2D.TopDown);
        var body = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var ordinary = new LocomotionProfile2D(default);
        Assert.Throws<ArgumentException>(() => ordinary.WithControlledDescent(Fixed64.Zero, Fixed64.One));
        Assert.Throws<ArgumentException>(() => ordinary.WithControlledDescent(Fixed64.One, Fixed64.Zero));
        Assert.Throws<ArgumentException>(() => ordinary.WithControlledDescent(Fixed64.One, Fixed64.One, -Fixed64.MinIncrement));
        Assert.Throws<ArgumentException>(() => ordinary.WithControlledDescent(Fixed64.One, Fixed64.One, Fixed64.One + Fixed64.MinIncrement));
        var controlled = ordinary.WithControlledDescent(Fixed64.One, Fixed64.One);
        Assert.Throws<ArgumentException>(() => new Host(controlled, context, body));
        using var host = new Host(ordinary, context, body);
        Assert.Throws<ArgumentException>(() => host.SetLocomotionProfile(controlled));
        host.Locomotion.Profile.ControlledDescentEnabled.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void ControlledDescentRoundTripsWithMatchingTuningAndReissuedInput(bool memoryPack)
    {
        using var context = Scene();
        using var restoredContext = Scene();
        var profile = new LocomotionProfile2D(Settings)
            .WithControlledDescent(Fixed64.One, (Fixed64)4, Fixed64.Quarter).WithoutJump();
        profile.ControlledDescentEnabled.Should().BeTrue();
        profile.JumpEnabled.Should().BeFalse();
        using var host = new Host(profile.CreateForActor(), context);
        var deploy = new NavigationInput2D(-Vector2d.Right, false).WithControlledDescent();
        Step(context, host, default);
        Step(context, host, default);
        Step(context, host, deploy);
        host.Velocity.Should().Be(new Vector2d(-Fixed64.One, -Fixed64.FromFraction(7, 4)));
        object record = SerializationUtility.SerializeRecord(host, memoryPack);

        using var restored = new Host(profile.WithoutControlledDescent(), restoredContext);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored, record, memoryPack));
        restored.SetLocomotionProfile(profile.WithControlledDescent(Fixed64.Two, (Fixed64)4, Fixed64.Quarter));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored, record, memoryPack));
        restored.SetLocomotionProfile(profile.WithControlledDescent(Fixed64.One, (Fixed64)4));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored, record, memoryPack));
        restored.Pose.Center.Should().Be(Vector2d.Zero);
        restored.Facing.Should().Be(Vector2d.Right);
        restored.Velocity.Should().Be(Vector2d.Zero);
        restored.SetLocomotionProfile(profile);
        SerializationUtility.PopulateRecord(restored, record, memoryPack);

        Step(context, host, deploy);
        Step(restoredContext, restored, deploy);
        restored.Pose.Should().Be(host.Pose);
        restored.Velocity.Should().Be(new Vector2d(-Fixed64.One, -Fixed64.FromFraction(3, 2)));
    }
}
