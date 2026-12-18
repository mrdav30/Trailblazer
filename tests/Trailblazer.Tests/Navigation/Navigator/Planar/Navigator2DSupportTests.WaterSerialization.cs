using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation;

public sealed partial class Navigator2DSupportTests
{
    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoredWaterRequiresFreshContactBeforeSwimControlResumes(bool memoryPack)
    {
        using var sourceContext = Scene();
        using var targetContext = Scene();
        var body = new NavigationAgentProfile2D(Profile.Mode, Profile.Radius, Profile.AxisLength, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia, TraversalCapability.Swim);
        var profile = new LocomotionProfile2D(Settings).WithWater(
            new WaterLocomotion2D(Fixed64.Two, (Fixed64)16, Fixed64.Zero, holdBreathTime: Fixed64.Quarter));
        using var source = new Host(profile, sourceContext, body);
        using var target = new Host(profile.CreateForActor(), targetContext, body);
        var input = default(TrekRequest2D).WithSwim(Vector2d.Right);
        source.Result = InPool(source.Pose);
        source.RefreshSupport();
        SwimStep(sourceContext, source);
        var saved = SerializationUtility.SerializeRecord(source, memoryPack);

        target.Sample(Ground);
        target.RefreshSupport();
        var damaged = SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Motor", "Water", "UnderwaterTimer");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, damaged, memoryPack));
        Assert.True(target.IsGrounded);
        Assert.Equal(Vector2d.Zero, target.Pose.Center);

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        Assert.Null(target.Motor.CurrentState.WaterContact);
        Assert.Null(target.Motor.CurrentState.PreviousState);
        Assert.Equal(TraversalMedium.Unknown, target.Motor.CurrentState.Medium);
        targetContext.Simulate();
        target.PrepareFrameMotion(input);
        Assert.Equal(target.Pose.Center.X, target.Request.Target.Center.X);
        Assert.True(target.Request.Target.Center.Y < target.Pose.Center.Y);
        target.Result = new NavigationMotionResult2D(target.Request.Target, NavigationSupportStatus.NoSupport);
        target.CommitFrameMotion();
        targetContext.LateSimulate();
        var water = target.Motor.Handler.Water!;
        Assert.False(water.IsSwimming);
        Assert.Equal(sourceContext.DeltaTime, water.UnderwaterTimer);

        // A host can also save while the sample is unavailable. Exposure must survive that gap.
        var suspended = SerializationUtility.SerializeRecord(target, memoryPack);
        target.Result = new NavigationMotionResult2D(target.Pose, NavigationSupportStatus.NoSupport,
            water: NavigationWaterContact2D.Dry);
        target.RefreshSupport();
        Assert.Equal(Fixed64.Zero, water.UnderwaterTimer);
        SerializationUtility.PopulateRecord(target, suspended, memoryPack);
        Assert.False(water.IsInLiquid);
        Assert.Equal(sourceContext.DeltaTime, water.UnderwaterTimer);

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        target.Result = InPool(target.Pose);
        target.RefreshSupport();
        SwimStep(sourceContext, source);
        SwimStep(targetContext, target);
        Assert.Equal(source.Motor.CurrentState.ToTrekCondition(), target.Motor.CurrentState.ToTrekCondition());
        Assert.Equal(source.Motor.CurrentState.PreviousState, target.Motor.CurrentState.PreviousState);
        Assert.True(target.Motor.CurrentState.WasSubmerged);
        Assert.Equal(source.Pose, target.Pose);
        Assert.Equal(source.Velocity, target.Velocity);
        Assert.Equal(Vector2d.Right * Fixed64.Two, water.FrameVelocity);
        Assert.Equal(Fixed64.FromFraction(1, 8), water.UnderwaterTimer);
        Assert.Equal(source.Motor.Handler.Water!.UnderwaterTimer, water.UnderwaterTimer);

        void SwimStep(TrailblazerWorldContext context, Host host)
        {
            context.Simulate();
            host.PrepareFrameMotion(input);
            host.Result = InPool(host.Request.Target);
            host.CommitFrameMotion();
            context.LateSimulate();
        }

        static NavigationMotionResult2D InPool(NavigationPose2D pose) =>
            new(pose, NavigationSupportStatus.NoSupport, water: NavigationWaterContact2D.SideView(Fixed64.One));
    }
}
