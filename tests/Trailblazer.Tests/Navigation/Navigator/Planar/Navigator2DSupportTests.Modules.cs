using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

/// <content>Exercises independent installations through the normal host submission barrier.</content>
public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(NavigatorModules.All)]
    [InlineData(NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering)]
    [InlineData(NavigatorModules.Motor | NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Steering | NavigatorModules.Turning)]
    public void UprightActorsKeepSupportAndAcceptTheOwnersFacing(NavigatorModules modules)
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(context, modules: modules);
        bool steering = modules.HasFlag(NavigatorModules.Steering);
        bool motor = modules.HasFlag(NavigatorModules.Motor);
        bool turning = modules.HasFlag(NavigatorModules.Turning);
        host.Sample(Ground);
        host.RefreshSupport();
        Assert.True(host.IsGrounded);
        Assert.Equal(Ground, host.Support);
        if (steering)
            Assert.Equal(NavigationGuideStatus.Success, host.ApplySideViewGuidedTrekRequest(
                GuidedAddress(0), GuidedAddress(1), SideViewPolicy, PathAlgorithm.AStar, SideViewBudget));
        else if (!motor)
            host.HostDisplacement = _ => Vector2d.Right * Fixed64.Quarter;

        for (int i = 0; i < 64 && (steering ? !host.HasArrived : host.Pose.Center.X < Fixed64.One); i++)
        {
            context.Simulate();
            if (motor)
                host.PrepareFrameMotion(new TrekRequest2D(steering ? null : Vector2d.Right, false, turning ? -Vector2d.Right : null));
            else
                host.PrepareHostFrameMotion(Fixed64.Quarter, turning ? -Vector2d.Right : null);
            host.Accept(host.Request.Target.Center, Ground);
            if (turning)
                host.CommitFrameMotion();
            else
            {
                Assert.Throws<ArgumentException>(() => host.CommitFrameMotion(Vector2d.Forward));
                Assert.True(host.HasPreparedFrame);
                host.CommitFrameMotion(-Vector2d.Right);
            }
            context.LateSimulate();
            Assert.Equal(-Vector2d.Right, host.Facing);
            Assert.Equal(Fixed64.Zero, host.Pose.RotationRadians);
        }
        Assert.Equal(Vector2d.Right, host.Pose.Center);
        Assert.Equal(steering, host.HasArrived);
        Assert.Equal(GuidedAddress(1), host.LastCommittedCell!.Value.Address);
        Assert.Equal(NavigationSupportStatus.Found, host.SupportStatus);
    }

    [Theory]
    [InlineData(NavigatorModules.Motor)]
    [InlineData(NavigatorModules.Turning)]
    [InlineData(NavigatorModules.Steering)]
    public void ReplacementRetiresSupportAndOnlyReacquiresInstalledGuidance(NavigatorModules modules)
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new PostureHost(context, modules: modules) { AcceptReplacement = false };
        host.RefreshSupport();
        bool guided = modules.HasFlag(NavigatorModules.Steering);
        if (guided)
            Assert.Equal(NavigationGuideStatus.Success, host.ApplySideViewGuidedTrekRequest(
                GuidedAddress(0), GuidedAddress(1), SideViewPolicy, PathAlgorithm.AStar, SideViewBudget));
        var compact = Posture(Fixed64.Zero);
        Assert.Equal(NavigationProfileReplacementStatus.PhysicalFitRejected, host.TryReplaceNavigationProfile(compact));
        Assert.Equal(Profile, host.NavigationProfile);
        Assert.True(host.IsGrounded);
        Assert.Equal(guided ? NavigationGuideStatus.Success : null, host.GuidanceStatus);
        host.AcceptReplacement = true;
        Assert.Equal(NavigationProfileReplacementStatus.Applied, host.TryReplaceNavigationProfile(compact));
        Assert.Equal(host.HostCenter, host.Pose.Center);
        Assert.Null(host.Support);
        Assert.False(host.IsGrounded);
        Assert.Equal(guided ? NavigationGuideStatus.Pending : null, host.GuidanceStatus);
        if (guided)
        {
            Assert.Equal(compact, host.Steering.NavigationProfile);
            host.RefreshSupport();
            for (int i = 0; i < 64 && !host.HasArrived; i++)
            {
                context.Simulate();
                host.PrepareHostFrameMotion(Fixed64.Quarter);
                host.CommitFrameMotion();
                context.LateSimulate();
            }
            Assert.True(host.HasArrived);
        }
    }

    [Fact]
    public void ManualSwimmingAndPassiveWaterDoNotRequireSteering()
    {
        using var context = Scene();
        var body = new NavigationAgentProfile2D(Profile.Mode, Profile.Radius, Profile.AxisLength, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia, TraversalCapability.Swim);
        using var host = new Host(context, body, modules: NavigatorModules.Motor);
        host.SetLocomotionProfile(host.Motor.Handler.Profile.WithWater(new WaterLocomotion2D((Fixed64)4, (Fixed64)64, Fixed64.Zero)));
        host.Result = new NavigationMotionResult2D(host.Pose, NavigationSupportStatus.NoSupport,
            water: NavigationWaterContact2D.SideView(Fixed64.One));
        host.RefreshSupport();
        context.Simulate();
        host.PrepareFrameMotion();
        host.CommitFrameMotion();
        Assert.True(host.Motor.Handler.Water!.IsInLiquid);
        context.LateSimulate();
        context.Simulate();
        host.PrepareFrameMotion(default(TrekRequest2D).WithSwim(Vector2d.Forward));
        Assert.Equal(Vector2d.Forward * Fixed64.Quarter, host.Request.Target.Center);
        host.AbortFrameMotion();
    }

    [Fact]
    public void MotorlessProfileChangeRequiresFreshWaterEvidence()
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new PostureHost(context, modules: NavigatorModules.Steering)
            { Water = NavigationWaterContact2D.SideView(Fixed64.One) };
        host.RefreshSupport();
        Assert.True(host.Steering.AdmitsVolume(TraversalMedium.Liquid, false));
        Assert.Equal(NavigationProfileReplacementStatus.Applied, host.TryReplaceNavigationProfile(Posture(Fixed64.Zero)));
        Assert.False(host.Steering.AdmitsVolume(TraversalMedium.Liquid, false));
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void HostAimAndVelocitySurviveRestoreWhileSupportRequiresANewSample(bool memoryPack)
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new Host(context, modules: NavigatorModules.Turning);
        Assert.Throws<ArgumentException>(() => host.PrepareHostFrameMotion(default, Vector2d.Forward));
        host.PrepareHostFrameMotion(default, -Vector2d.Right);
        host.Accept(Vector2d.Right, Ground);
        host.CommitFrameMotion();
        var saved = SerializationUtility.SerializeRecord(host, memoryPack);
        var velocity = host.Velocity;
        context.Simulate();
        host.PrepareHostFrameMotion(default, Vector2d.Right);
        host.Accept(default, Ground);
        host.CommitFrameMotion();
        context.LateSimulate();
        Assert.Equal(Vector2d.Right, host.Facing);
        var invalid = SerializationUtility.SetPayloadValue(saved, memoryPack, Vector2d.Forward, "Facing");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(host, invalid, memoryPack));
        Assert.True(host.IsGrounded);
        SerializationUtility.PopulateRecord(host, saved, memoryPack);
        Assert.Equal(-Vector2d.Right, host.Facing);
        Assert.Equal(Vector2d.Right, host.Pose.Center);
        Assert.Equal(velocity, host.Velocity);
        Assert.False(host.IsGrounded);
    }

    [Fact]
    public void CollisionTurnUsesReplacedRadiusAndIgnoresMotorlessCarry()
    {
        using var context = GuidedStepScene(flat: true);
        using var host = new PostureHost(context, modules: NavigatorModules.Turning);
        var compact = new NavigationAgentProfile2D(Profile.Mode, Fixed64.FromFraction(1, 8), default, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia, Profile.Capabilities);
        var push = -Vector2d.Right * (compact.Radius / context.FrameRate * Fixed64.Half);
        host.NotifyCollision(push);
        Frame();
        Assert.False(host.Turning.HasPendingTurn);
        Assert.Equal(NavigationProfileReplacementStatus.Applied, host.TryReplaceNavigationProfile(compact));
        Frame();
        Assert.True(host.Turning.HasPendingTurn);
        Frame();
        Assert.Equal(-Vector2d.Right, host.Facing);

        using var rider = new Host(context, modules: NavigatorModules.Turning) { DetectClipping = true };
        context.Simulate();
        rider.PrepareHostFrameMotion(default, carried: true);
        rider.Accept(-Vector2d.Right, Ground);
        rider.CommitFrameMotion();
        rider.NotifyCollision();
        context.LateSimulate();
        context.Simulate();
        rider.PrepareFrameMotion();
        rider.Accept(rider.Pose.Center, Ground);
        rider.CommitFrameMotion();
        context.LateSimulate();
        Assert.False(rider.Turning.HasPendingTurn);

        void Frame()
        {
            context.Simulate();
            host.PrepareFrameMotion();
            host.CommitFrameMotion();
            context.LateSimulate();
        }
    }
}
