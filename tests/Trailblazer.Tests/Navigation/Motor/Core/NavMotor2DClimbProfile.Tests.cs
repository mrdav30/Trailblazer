using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DClimbProfileTests
{
    private const TraversalCapability Capabilities = TraversalCapability.Climb | TraversalCapability.Fly;
    private static readonly NavigationMotorSettings2D Settings = NavigationMotorSettings2D.SideView((Fixed64)4, (Fixed64)4);
    private static readonly NavigationMotionResult2D Initial = new(default, NavigationSupportStatus.NoSupport);
    private static readonly TrekRequest2D Ascend = default(TrekRequest2D).WithClimb(Fixed64.One);

    private sealed class Ladder : IClimbAffordanceResolver2D
    {
        public bool TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot)
        {
            snapshot = new(ClimbAffordanceKind.Ladder, 0, 42, default, Vector2d.Forward);
            return true;
        }
    }

    [Fact]
    public void SideViewOnlyClimbUsesSpatialDefaultsAndRejectsInvalidTuning()
    {
        var module = ClimbLocomotion2D.Default;
        Assert.Equal(ClimbLocomotion.DefaultMaxClimbSpeed, module.Speeds.Fast);
        Assert.Equal(ClimbLocomotion.DefaultMaxClimbAcceleration, module.MaxClimbAcceleration);
        Assert.Equal(ClimbLocomotion.DefaultClimbStartTolerance, module.ClimbStartTolerance);
        Assert.True(module.CanClimb);
        Assert.Null(module.AttachmentId);
        Assert.Equal(default, new ClimbLocomotion2D(default, Fixed64.One).Speeds);
        Assert.Throws<ArgumentException>(() => new ClimbLocomotion2D(-Fixed64.One, Fixed64.One));
        Assert.Throws<ArgumentException>(() => new ClimbLocomotion2D(Fixed64.One, default));
        Assert.Throws<ArgumentException>(() => new ClimbLocomotion2D(Fixed64.One, Fixed64.One, -Fixed64.One));
        using var context = TrailblazerWorldContext.CreateOwned();
        Assert.Throws<ArgumentException>(() => new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable),
            new LocomotionProfile2D(default).WithClimb()));
    }

    [Fact]
    public void RetuneKeepsOnlyTheActorsOwnAttachmentUntilDisabledOrRemoved()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.Forces.GravityForce = (Fixed64)16;
        var profile = new LocomotionProfile2D(Settings).WithClimb().WithMove().WithJump().WithFall()
            .WithPlatform().WithSlide().WithWater().WithFly();
        var actor = new NavMotor2D(context, NavigationMode2D.SideView, Initial, profile, Capabilities);
        var climb = actor.Handler.Require<ClimbLocomotion2D>();
        Assert.Equal(LocomotionKind.All, actor.Handler.InstalledKinds);
        Assert.Equal(new ILocomotion[] { profile.Move, profile.Platform!, profile.Jump!, profile.Fall!,
            profile.Slide!, profile.Water!, profile.Fly!, climb }, actor.Handler.GetLocomotions());
        climb.ClimbResolver = new Ladder();
        Step(context, actor, Ascend);
        Assert.True(climb.IsClimbing);
        var fresh = profile.CreateForActor();
        var other = new NavMotor2D(context, NavigationMode2D.SideView, Initial, fresh, Capabilities);
        Assert.False(fresh.Climb!.IsClimbing);
        Assert.Null(fresh.Climb.ClimbResolver);
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(fresh.WithMove().WithClimb(climb)));
        Assert.Same(fresh.Move, other.Handler.Move);

        var replacement = new ClimbLocomotion2D(Fixed64.Two, Fixed64.One, Fixed64.Zero);
        actor.SetLocomotionProfile(profile.WithClimb(replacement));
        Assert.False(climb.IsClimbing);
        Assert.Equal(0, replacement.AttachmentId);
        Assert.Equal(42, replacement.Lifetime);
        var steep = new NavigationSupport2D(actor.Pose.Center,
            new Vector2d(Fixed64.FromFraction(12, 13), Fixed64.FromFraction(5, 13)), default);
        actor.RefreshSupport(new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.Found, steep));
        Assert.False(profile.Slide!.IsSliding);
        var passive = new ClimbLocomotion2D(Fixed64.One, Fixed64.One, canClimb: false);
        actor.SetLocomotionProfile(profile.WithClimb(passive));
        Assert.False(passive.IsClimbing);
        Assert.True(profile.Slide.IsSliding);
        actor.SetLocomotionProfile(profile);
        Step(context, actor, Ascend);
        Assert.True(climb.IsClimbing);
        replacement.IsEnabled = false;
        actor.SetLocomotionProfile(profile.WithClimb(replacement));
        Assert.False(replacement.IsClimbing);
        actor.SetLocomotionProfile(profile);
        Step(context, actor, Ascend);
        Assert.True(climb.IsClimbing);
        climb.IsEnabled = false;
        Assert.False(climb.IsClimbing);
        Assert.False(actor.Handler.Profile.CreateForActor().Climb!.IsEnabled);
        actor.SetLocomotionProfile(profile.WithoutClimb());
        Assert.False(actor.Handler.Has<ClimbLocomotion2D>());
    }

    [Fact]
    public void TransientAttachmentCannotOverrideCompetingMotionOrBodyPolicy()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.Forces.GravityForce = (Fixed64)16;
        var profile = new LocomotionProfile2D(Settings).WithMove().WithClimb().WithFly().WithWater();
        var actor = new NavMotor2D(context, NavigationMode2D.SideView, Initial, profile, Capabilities);
        var other = new NavMotor2D(context, NavigationMode2D.SideView, Initial, profile.CreateForActor(), Capabilities);
        var forbidden = new NavMotor2D(context, NavigationMode2D.SideView, Initial, profile.CreateForActor());
        actor.Handler.Climb!.ClimbResolver = new Ladder();
        Step(context, actor, Ascend);
        ILocomotion climb = profile.Climb!;
        var detached = ClimbLocomotion2D.Default;
        ((ILocomotion)detached).SyncTransientState(climb);
        climb.ClearTransientState();
        Assert.False(profile.Climb!.IsClimbing);
        climb.SyncTransientState(detached);
        Assert.True(profile.Climb.IsClimbing);
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)forbidden.Handler.Climb!).SyncTransientState(climb));
        Step(context, other, new TrekRequest2D(Vector2d.Right, false));
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)profile.Move).SyncTransientState(other.Handler.Move));
        Step(context, other, default(TrekRequest2D).WithFlight(Vector2d.Zero, true));
        Assert.True(other.Handler.Fly!.IsFlying);
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)profile.Fly!).SyncTransientState(other.Handler.Fly));
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)other.Handler.Climb!).SyncTransientState(climb));
        var pool = NavigationWaterContact2D.SideView(Fixed64.One);
        other.RefreshSupport(new NavigationMotionResult2D(other.Pose, NavigationSupportStatus.NoSupport, water: pool));
        Assert.Throws<InvalidOperationException>(() => ((ILocomotion)profile.Water!).SyncTransientState(other.Handler.Water!));
        actor.RefreshSupport(new NavigationMotionResult2D(actor.Pose, NavigationSupportStatus.NoSupport, water: pool));
        Assert.False(profile.Climb.IsClimbing);
        Assert.True(profile.Water!.IsInLiquid);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void LadderRestoreValidatesContinuationBeforeReplacingLiveState(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)16;
        var profile = new LocomotionProfile2D(Settings).WithMove().WithClimb();
        var source = new NavMotor2D(context, NavigationMode2D.SideView, Initial, profile, Capabilities);
        source.Handler.Climb!.ClimbResolver = new Ladder();
        Step(context, source, Ascend);
        var saved = SerializationUtility.SerializeRecord(source, memoryPack);
        var target = new NavMotor2D(context, NavigationMode2D.SideView, Initial, profile.CreateForActor(), Capabilities);
        var climb = target.Handler.Climb!;
        climb.IsEnabled = false;
        var binding = new Ladder();
        climb.ClimbResolver = binding;
        foreach (string field in new[] { "MaxFastSpeed", "MaxClimbAcceleration", "ClimbStartTolerance", "CanClimb",
            "ValidateActiveMantleWithHost", "ActiveClimbKind", "AttachmentId", "Lifetime", "IsMantling" })
            Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Climb", field));
        Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Climb"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, true, "Climb", "ValidateActiveMantleWithHost"));
        Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Center"));
        Reject(SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Velocity"));
        Reject(SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, false, "Climb", "IsEnabled"));
        Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, ClimbAffordanceKind.None, "Climb", "ActiveClimbKind"));
        Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, 1, "JumpCount"));
        Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, 1, "CarrierId"));
        Reject(SerializationUtility.SetPayloadValue<Fixed64?>(saved, memoryPack, Fixed64.One, "VerticalVelocity"));
        Reject(SerializationUtility.SetPayloadValue(saved, memoryPack, Vector2d.Right, "Move", "MoveVelocity"));

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        Assert.Same(climb, target.Handler.Climb);
        Assert.Same(binding, climb.ClimbResolver);
        Assert.True(climb.IsEnabled && climb.IsClimbing);
        Assert.Equal(ClimbAffordanceKind.Ladder, climb.ActiveClimbKind);
        Assert.Equal(0, climb.AttachmentId);
        Assert.Equal(42, climb.Lifetime);
        Assert.False(climb.IsMantling);
        Assert.Null(climb.MantleTargetPosition);
        Step(context, source, Ascend);
        Step(context, target, Ascend);
        Assert.Equal(source.Pose, target.Pose);
        Assert.Equal(source.Velocity, target.Velocity);
        Step(context, target, default);
        Assert.False(climb.IsClimbing);
        Assert.True(target.Handler.Fall!.IsFalling);

        void Reject(object malformed)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, malformed, memoryPack));
            Assert.False(climb.IsEnabled);
            Assert.Equal(Vector2d.Zero, target.Pose.Center);
        }
    }

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, TrekRequest2D input)
    {
        context.Simulate();
        var request = motor.Simulate(input);
        motor.LateSimulate(new NavigationMotionResult2D(request.Target, NavigationSupportStatus.NoSupport));
        context.LateSimulate();
    }
}
