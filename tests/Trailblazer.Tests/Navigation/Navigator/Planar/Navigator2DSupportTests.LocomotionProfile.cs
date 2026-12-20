using System;
using FixedMathSharp;
using Trailblazer.Navigation.Turning;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Fact]
    public void FailedRegistrationAndDisposalReleaseModuleOwnership()
    {
        using var context = Scene();
        var profile = new LocomotionProfile2D(Settings).WithJump();
        using (var first = new Host(context))
            Assert.Throws<InvalidOperationException>(() => new Host(profile, context));

        using (var retry = new Host(profile, context))
        {
            retry.OnRead = () => Assert.Throws<InvalidOperationException>(() => profile.Move.IsEnabled = false);
            retry.Sample(Ground);
            retry.RefreshSupport();
            Assert.True(profile.Move.IsEnabled);
        }
        using var next = new Host(profile, context);
        Assert.Same(profile.Jump, next.Motor.Handler.Jump);
    }

    [Fact]
    public void DisabledMoveLeavesCarrierTravelAndGravityIntact()
    {
        using var context = Scene();
        using var host = new Host(context);
        var carrier = new NavigationCarrier2D(7, 11, default, default);
        host.Sample(new NavigationSupport2D(default, Vector2d.Forward, Fixed64.One, carrier));
        host.RefreshSupport();
        host.CarrierPose = new NavigationPose2D(Vector2d.Right * Fixed64.Quarter, Fixed64.Zero);
        host.Motor.Handler.Move.IsEnabled = false;
        var walkLeft = new TrekRequest2D(-Vector2d.Right, false);
        Step(context, host, walkLeft);
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.Quarter);
        host.Velocity.Should().Be(Vector2d.Right * (Fixed64)4);

        host.Sample(null);
        host.RefreshSupport();
        Step(context, host, walkLeft);
        host.Velocity.Should().Be(-Vector2d.Forward);
    }

    [Fact]
    public void GradualMoveResumesFromAcceptedTangentSpeedAfterSlopeClipping()
    {
        using var context = Scene();
        using var host = new Host(new LocomotionProfile2D(Settings).WithMove(), context);
        var slope = new NavigationSupport2D(default,
            new Vector2d(Fixed64.FromFraction(-3, 5), Fixed64.FromFraction(4, 5)), Fixed64.One);
        host.Sample(slope);
        host.RefreshSupport();
        context.Simulate();
        host.PrepareFrameMotion(Vector2d.Right);
        var target = host.Request.Target.Center;
        target.X.Should().Be(Fixed64.FromFraction(1, 10));
        host.Accept(new Vector2d(target.X * Fixed64.Half, Fixed64.Quarter), slope);
        host.CommitFrameMotion();
        context.LateSimulate();
        host.Motor.Handler.MoveVelocity.Should().Be(Vector2d.Right);
        host.Velocity.Y.Should().Be((Fixed64)4);

        Step(context, host, new TrekRequest2D(Vector2d.Right, false));
        host.Motor.Handler.MoveVelocity.Should().Be(Vector2d.Right * (Fixed64)3);
        host.Velocity.Y.Should().BeGreaterThan(Fixed64.Zero);
    }

    [Fact]
    public void GradualAirSpeedIsCappedBeforeDescentControlAndClearedOnDisable()
    {
        using var context = Scene();
        var profile = new LocomotionProfile2D(Settings)
            .WithMove(new MoveLocomotion2D((Fixed64)32, (Fixed64)64, maxAirSpeed: Fixed64.Two))
            .WithControlledDescent(Fixed64.One, (Fixed64)4, Fixed64.Half).WithoutJump();
        using var host = new Host(profile, context);
        var deploy = new TrekRequest2D(Vector2d.Right, false).WithControlledDescent();
        Step(context, host, deploy);
        host.Velocity.Should().Be(new Vector2d(2, -1));
        Step(context, host, deploy);
        host.Velocity.Should().Be(new Vector2d(1, -1));
        host.SetLocomotionProfile(profile.WithoutControlledDescent());
        host.Motor.Handler.MoveVelocity.Should().Be(Vector2d.Right);
        Step(context, host, deploy);
        host.Velocity.X.Should().Be(Fixed64.Two);
        host.SetLocomotionProfile(profile.WithMove(null));
        host.Motor.Handler.MoveVelocity.Should().Be(Vector2d.Zero);
        Step(context, host, new TrekRequest2D(Vector2d.Right, false));
        host.Velocity.X.Should().Be(Settings.MoveSpeed);
    }

    [Fact]
    public void TopDownReplacementWaitsForTheWholeFixedFrame()
    {
        using var context = Scene(NavigationMode2D.TopDown);
        var body = new NavigationAgentProfile2D(NavigationMode2D.TopDown, Fixed64.Quarter,
            Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, Fixed64.Zero, TraversalMedia.Solid, TraversalCapability.None);
        var initial = NavigationMotorSettings2D.TopDown(Fixed64.One);
        var faster = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.Two));
        using var host = new Host(context, body, initial);
        var command = new TrekRequest2D(Vector2d.Right, false, Vector2d.Forward);
        using var late = context.RegisterOnLateSimulate("late-profile-replacement", 0,
            () => Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(faster)));

        context.Simulate();
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(faster));
        host.PrepareFrameMotion(command);
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(faster));
        CommitTarget();
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(faster));
        context.LateSimulate();

        var accepted = host.Pose;
        accepted.Should().Be(new NavigationPose2D(Vector2d.Right * Fixed64.FromFraction(1, 16), Fixed64.Zero));
        var cell = host.LastCommittedCell;
        Assert.Throws<ArgumentException>(() => host.SetLocomotionProfile(new LocomotionProfile2D(Settings)));
        host.Motor.Handler.Profile.Settings.Should().Be(initial);
        host.Turning.Settings = TurnSettings.AngularSpeed(Fixed64.Two);
        host.SetLocomotionProfile(faster);
        host.Pose.Should().Be(accepted);
        host.LastCommittedCell.Should().Be(cell);
        context.Simulate();
        host.PrepareFrameMotion(command);
        CommitTarget();
        context.LateSimulate();
        host.Pose.Should().Be(new NavigationPose2D(Vector2d.Right * Fixed64.FromFraction(3, 16),
            Fixed64.FromFraction(1, 8)));

        void CommitTarget()
        {
            host.Result = new NavigationMotionResult2D(host.Request.Target, NavigationSupportStatus.NotApplicable);
            host.CommitFrameMotion();
        }
    }

    [Fact]
    public void ProfileReplacementRequiresClosedContextAndNoPreparedTarget()
    {
        using var context = Scene();
        using var host = new Host(context);
        var walking = host.Motor.Handler.Profile.WithoutJump();
        context.Simulate();
        host.PrepareFrameMotion(Vector2d.Zero);
        using (context.RegisterOnLateSimulate("interrupted-late", 0, () => throw new InvalidOperationException()))
            Assert.Throws<InvalidOperationException>(context.LateSimulate);
        host.Accept(host.Request.Target.Center, null);
        host.CommitFrameMotion();
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(walking));

        // Even if the host calls the late step too early, a submitted target still owns its settings.
        context.Simulate();
        host.PrepareFrameMotion(Vector2d.Zero);
        context.LateSimulate();
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(walking));
        host.Accept(host.Request.Target.Center, null);
        host.CommitFrameMotion();
        host.SetLocomotionProfile(walking);
        host.Motor.Handler.Profile.JumpEnabled.Should().BeFalse();
    }

    [Fact]
    public void TuningReplacementKeepsTheCommittedCarrierForTheNextFrame()
    {
        using var context = Scene();
        using var host = new Host(context);
        var carrier = new NavigationSupport2D(default, Vector2d.Forward, Fixed64.One,
            new NavigationCarrier2D(7, 11, default, default));
        host.Sample(carrier);
        host.RefreshSupport();
        host.CarrierPose = new NavigationPose2D(Vector2d.Right * Fixed64.Quarter, Fixed64.Zero);
        var next = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(Fixed64.Two));

        host.SetLocomotionProfile(next);
        host.IsGrounded.Should().BeTrue();
        host.Support.Should().Be(carrier);
        Step(context, host, new TrekRequest2D(Vector2d.Right, true));
        host.Pose.Center.Should().Be(Vector2d.Right * Fixed64.FromFraction(3, 8));
    }

    [Fact]
    public void APreviousLateStepCannotCloseAFrameAdvancedByItsHook()
    {
        using var context = Scene();
        using var host = new Host(context);
        var walking = host.Motor.Handler.Profile.WithoutJump();
        context.Simulate();
        using (context.RegisterOnLateSimulate("advance-in-late", 0, context.Simulate))
            context.LateSimulate();
        Assert.Throws<InvalidOperationException>(() => host.SetLocomotionProfile(walking));
        context.Reset();
        host.SetLocomotionProfile(walking);
        host.Motor.Handler.Profile.JumpEnabled.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SwappingJumpProfilesDuringAscentPreservesSpentLaunchesAcrossRestore(bool memoryPack)
    {
        using var context = Scene();
        using var restoredContext = Scene();
        using var host = new Host(context, settings: ExtraJumpSettings);
        host.Sample(Ground);
        host.RefreshSupport();
        var jump = new TrekRequest2D(null, true);
        Step(context, host, jump);
        Step(context, host, jump);
        host.Velocity.Y.Should().Be((Fixed64)3);
        host.Sample(null);
        host.RefreshSupport();

        var reduced = new LocomotionProfile2D(NavigationMotorSettings2D.SideView(Settings.MoveSpeed, Fixed64.Two, maxJumpCount: 1));
        var restoredProfile = reduced.CreateForActor();
        host.Motor.Handler.Forces.GravityForce = (Fixed64)8;
        var accepted = host.Pose;
        host.SetLocomotionProfile(reduced.WithoutJump());
        host.Motor.Handler.Forces.GravityForce.Should().Be((Fixed64)8);
        host.Pose.Should().Be(accepted);
        host.Velocity.Y.Should().Be((Fixed64)3);
        object record = SerializationUtility.SerializeRecord(host, memoryPack);
        using var restored = new Host(restoredProfile.WithoutJump(), restoredContext, pose: accepted);
        SerializationUtility.PopulateRecord(restored, record, memoryPack);
        restored.Motor.Handler.Forces.GravityForce.Should().Be((Fixed64)8);
        Step(context, host, jump);
        Step(restoredContext, restored, jump);
        restored.Pose.Should().Be(host.Pose);
        restored.Velocity.Y.Should().Be(Fixed64.FromFraction(5, 2));

        host.SetLocomotionProfile(reduced);
        restored.SetLocomotionProfile(restoredProfile);
        Step(context, host, jump);
        Step(restoredContext, restored, jump);
        restored.Pose.Should().Be(host.Pose);
        restored.Velocity.Y.Should().Be(Fixed64.Two);

        for (int i = 0; i < 16 && !restored.IsGrounded; i++)
        {
            AdvanceToFloor(context, host);
            AdvanceToFloor(restoredContext, restored);
            restored.Pose.Should().Be(host.Pose);
            restored.Velocity.Should().Be(host.Velocity);
        }
        restored.IsGrounded.Should().BeTrue();
        Step(restoredContext, restored, jump);
        restored.Velocity.Y.Should().Be(Fixed64.FromFraction(3, 2));

        static void AdvanceToFloor(TrailblazerWorldContext context, Host actor)
        {
            context.Simulate();
            actor.PrepareFrameMotion(Vector2d.Zero);
            var target = actor.Request.Target.Center;
            bool landed = target.Y <= Fixed64.Zero;
            actor.Accept(landed ? Vector2d.Zero : target, landed ? Ground : null);
            actor.CommitFrameMotion();
            context.LateSimulate();
        }
    }

    [Fact]
    public void SideViewLocomotionProfilesKeepJumpOptionalAndStatePerActor()
    {
        using var context = Scene();
        var jumping = new LocomotionProfile2D(Settings);
        var walking = jumping.CreateForActor().WithoutJump();
        walking.WithoutJump().Settings.Should().Be(walking.Settings);
        jumping.JumpEnabled.Should().BeTrue();
        walking.JumpEnabled.Should().BeFalse();
        using var jumper = new Host(jumping, context);
        using var walker = new Host(walking, context, id: Guid.Parse("b48301f7-1501-4a50-ba3a-096ee82b4469"),
            pose: new NavigationPose2D(-Vector2d.Right, Fixed64.Zero));
        using var otherJumper = new Host(jumping.CreateForActor(), context, id: Guid.Parse("2bc6d0f1-52e3-4ff2-b3dd-9d2144ac1c85"),
            pose: new NavigationPose2D(Vector2d.Right, Fixed64.Zero));
        jumper.Motor.Handler.Should().NotBeSameAs(otherJumper.Motor.Handler);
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
        var jump = new TrekRequest2D(Vector2d.Right, true);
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
        using var source = new Host(context);
        using var restored = new Host(source.Motor.Handler.Profile.CreateForActor(), restoredContext);
        using var incompatible = new Host(source.Motor.Handler.Profile.CreateForActor().WithoutJump(), incompatibleContext);
        source.Sample(Ground);
        source.RefreshSupport();
        Step(context, source, new TrekRequest2D(-Vector2d.Right, true));
        source.Velocity.Y.Should().Be((Fixed64)3);
        object record = SerializationUtility.SerializeRecord(source, memoryPack);

        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(incompatible, record, memoryPack));
        incompatible.Pose.Center.Should().Be(Vector2d.Zero);
        incompatible.Facing.Should().Be(Vector2d.Right);
        SerializationUtility.PopulateRecord(restored, record, memoryPack);
        restored.Pose.Should().Be(source.Pose);
        restored.Facing.Should().Be(source.Facing);

        var extraJump = new TrekRequest2D(Vector2d.Zero, true);
        Step(context, source, extraJump);
        Step(restoredContext, restored, extraJump);
        restored.Pose.Should().Be(source.Pose);
        restored.Velocity.Should().Be(source.Velocity);
        restored.Velocity.Y.Should().Be(Fixed64.Two);
    }
}
