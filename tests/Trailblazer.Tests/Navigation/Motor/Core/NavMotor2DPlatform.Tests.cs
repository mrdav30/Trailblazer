using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DPlatformTests
{
    private static readonly NavigationMotorSettings2D Settings = NavigationMotorSettings2D.SideView(Fixed64.Two, (Fixed64)4, 2);
    private static readonly NavigationInput2D Launch = new(null, true);
    private static readonly Vector2d Carry = Vector2d.Right * Fixed64.Quarter;

    [Fact]
    public void PlatformBelongsToOneSideViewActorAndReplacementEndsTransfer()
    {
        using var context = CreateContext();
        var top = new NavMotor2D(context, NavigationMode2D.TopDown,
            new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable));
        Assert.False(top.Locomotion.Has<PlatformLocomotion2D>());
        Assert.Throws<ArgumentException>(() => top.SetLocomotionProfile(top.Locomotion.Profile.WithPlatform()));

        var profile = new LocomotionProfile2D(Settings).WithPlatform();
        var rider = Create(context, profile);
        Step(context, rider, Launch, Carry);
        var platform = rider.Locomotion.Require<PlatformLocomotion2D>();
        Assert.True(platform.TransferOnJump);
        Assert.Equal((Fixed64)4, platform.FramePlatformVelocity);
        var copy = profile.CreateForActor();
        var other = Create(context, copy);
        Assert.Throws<InvalidOperationException>(() => other.SetLocomotionProfile(copy.WithMove().WithPlatform(platform)));
        Assert.Same(copy.Move, other.Locomotion.Move);
        Assert.Equal(Fixed64.Zero, copy.Platform!.FramePlatformVelocity);
        ILocomotion state = copy.Platform;
        Assert.Throws<InvalidOperationException>(() => state.SyncTransientState(platform));
        Step(context, other, Launch);
        state.SyncTransientState(platform);
        Assert.Equal((Fixed64)4, copy.Platform.FramePlatformVelocity);
        state.ClearTransientState();
        Assert.Equal(Fixed64.Zero, copy.Platform.FramePlatformVelocity);
        var detached = new PlatformLocomotion2D();
        ((ILocomotion)detached).SyncTransientState(platform);
        rider.SetLocomotionProfile(profile.WithFall().WithoutJump());
        Assert.Same(platform, rider.Locomotion.Platform);
        Step(context, rider);
        Assert.Equal((Fixed64)4, rider.Velocity.X);
        rider.SetLocomotionProfile(rider.Locomotion.Profile.WithPlatform(detached));
        Assert.Equal(Fixed64.Zero, platform.FramePlatformVelocity);
        Assert.Equal(Fixed64.Zero, detached.FramePlatformVelocity);
        Step(context, rider);
        Assert.Equal(Fixed64.Zero, rider.Velocity.X);
        rider.SetLocomotionProfile(rider.Locomotion.Profile.WithPlatform(null));
        Assert.False(rider.Locomotion.Platform!.TransferOnJump);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    public void ClippedLaunchReportsWorldVelocityButOnlyRetainsAscentRelativeToCarrier(int verticalCarry)
    {
        using var context = CreateContext();
        var rider = Create(context, new LocomotionProfile2D(Settings).WithPlatform());
        var lift = Vector2d.Forward * (Fixed64)verticalCarry;
        var accepted = new NavigationPose2D(lift + Vector2d.Forward * Fixed64.FromFraction(1, 16), default);

        context.Simulate();
        var requested = rider.PrepareFrameMotion(Launch, lift).Target;
        Assert.True(requested.Center.Y > accepted.Center.Y);
        rider.CommitFrameMotion(Air(accepted));
        context.LateSimulate();

        Assert.Equal((Fixed64)(16 * verticalCarry + 1), rider.Velocity.Y);
        Assert.Equal(1, rider.Locomotion.JumpCount);
        // Gravity cancels exactly the accepted unit of relative speed on the next step.
        Step(context, rider);
        Assert.Equal(accepted.Center, rider.Pose.Center);
        Assert.Equal(Fixed64.Zero, rider.Velocity.Y);
    }

    [Fact]
    public void WalkOffAndBlockedLaunchDoNotGrantMomentumAndCarrierLiftCannotSpendAJump()
    {
        using var context = CreateContext();
        var walker = Create(context, new LocomotionProfile2D(Settings).WithPlatform());
        Step(context, walker, default, Carry);
        Assert.Equal(Carry, walker.Pose.Center);
        Step(context, walker);
        Assert.Equal(Fixed64.Zero, walker.Velocity.X);

        var rider = Create(context, new LocomotionProfile2D(Settings).WithPlatform());
        var lift = Carry + Vector2d.Forward;
        context.Simulate();
        rider.PrepareFrameMotion(Launch, lift);
        rider.CommitFrameMotion(Floor(new NavigationPose2D(lift, default)));
        context.LateSimulate();
        Assert.True(rider.Locomotion.IsGrounded);
        Assert.Equal(0, rider.Locomotion.JumpCount);
        Assert.Equal(Fixed64.Zero, rider.Locomotion.Platform!.FramePlatformVelocity);
        Step(context, rider, Launch, -lift);
        Assert.Equal(1, rider.Locomotion.JumpCount);
        Assert.Equal((Fixed64)(-4), rider.Locomotion.Platform.FramePlatformVelocity);
        Step(context, rider);
        Assert.Equal(new Vector2d(-4, 2), rider.Velocity);
    }

    [Fact]
    public void AirControlAndClippingShareAcceptedTravelWithoutFoldingTransferIntoMove()
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(Settings).WithPlatform()
            .WithMove(new MoveLocomotion2D((Fixed64)32, (Fixed64)32));
        var rider = Create(context, profile);
        Step(context, rider, Launch, Carry);
        Assert.Equal(Carry.X, rider.Pose.Center.X);
        var platform = profile.Platform!;
        context.Simulate();
        var target = rider.PrepareFrameMotion(new NavigationInput2D(-Vector2d.Right, false)).Target;
        Assert.Equal(Fixed64.FromFraction(3, 8), target.Center.X);
        var clipped = new NavigationPose2D(new Vector2d(Fixed64.FromFraction(5, 16), target.Center.Y), default);
        rider.CommitFrameMotion(Air(clipped));
        context.LateSimulate();
        Assert.Equal(Fixed64.One, rider.Velocity.X);
        Assert.Equal(-Vector2d.Right, rider.Locomotion.MoveVelocity);
        Assert.Equal(Fixed64.Two, platform.FramePlatformVelocity);
        profile.Move.IsEnabled = false;
        context.Simulate();
        var next = rider.PrepareFrameMotion(default).Target;
        Assert.Equal(clipped.Center.X + Fixed64.FromFraction(1, 8), next.Center.X);
        rider.CommitFrameMotion(Air(clipped));
        context.LateSimulate();
        Assert.Equal(Fixed64.Zero, platform.FramePlatformVelocity);
        Step(context, rider);
        Assert.Equal(Fixed64.Zero, rider.Velocity.X);
    }

    [Fact]
    public void OnlyAnAcceptedExtraImpulseEndsInheritance()
    {
        using var context = CreateContext();
        var rider = Create(context, new LocomotionProfile2D(Settings).WithPlatform().WithJump());
        var platform = rider.Locomotion.Platform!;
        Step(context, rider, Launch, Carry);
        context.Simulate();
        var target = rider.PrepareFrameMotion(Launch).Target;
        Assert.Throws<InvalidOperationException>(() => platform.IsEnabled = false);
        // Accept exactly the previous ascent after gravity, with no extra impulse.
        var continued = new Vector2d(target.Center.X, rider.Pose.Center.Y + Fixed64.FromFraction(3, 16));
        rider.CommitFrameMotion(Air(new NavigationPose2D(continued, default)));
        context.LateSimulate();
        Assert.Equal(1, rider.Locomotion.JumpCount);
        Assert.Equal((Fixed64)4, platform.FramePlatformVelocity);
        Step(context, rider, Launch);
        Assert.Equal(2, rider.Locomotion.JumpCount);
        Assert.Equal(Fixed64.Zero, platform.FramePlatformVelocity);
        Step(context, rider);
        Assert.Equal(Fixed64.Zero, rider.Velocity.X);
    }

    [Fact]
    public void AbortDisableSupportRefreshAndWorldResetRespectCommittedMomentum()
    {
        using var context = CreateContext();
        var rider = Create(context, new LocomotionProfile2D(Settings).WithPlatform());
        var platform = rider.Locomotion.Platform!;
        context.Simulate();
        rider.PrepareFrameMotion(Launch, Carry);
        rider.AbortFrameMotion();
        context.LateSimulate();
        Assert.Equal(Fixed64.Zero, platform.FramePlatformVelocity);
        Step(context, rider, Launch, Carry);
        context.Simulate();
        rider.PrepareFrameMotion(default);
        rider.AbortFrameMotion();
        context.LateSimulate();
        Assert.Equal((Fixed64)4, platform.FramePlatformVelocity);
        for (int i = 0; i < 3; i++)
            Step(context, rider);
        rider.RefreshSupport(Floor(rider.Pose));
        Assert.Equal(Fixed64.Zero, platform.FramePlatformVelocity);
        Step(context, rider, Launch, Carry);
        platform.IsEnabled = false;
        Assert.Equal(Fixed64.Zero, platform.FramePlatformVelocity);
        context.Reset();
        rider.RefreshSupport(Floor(rider.Pose));
        Step(context, rider, Launch, Carry);
        Assert.Equal(Fixed64.Zero, rider.Velocity.X);
        context.Reset();
        rider.RefreshSupport(Floor(rider.Pose));
        platform.IsEnabled = true;
        Step(context, rider, Launch, Carry);
        Assert.NotEqual(Fixed64.Zero, platform.FramePlatformVelocity);
        context.Reset();
        Step(context, rider);
        Assert.Equal(Fixed64.Zero, rider.Velocity.X);
    }

    [Fact]
    public void UnrepresentableAnchorSpeedFailsBeforeSubmission()
    {
        using var context = CreateContext();
        var rider = Create(context, new LocomotionProfile2D(Settings).WithPlatform());
        context.Simulate();
        Assert.Throws<OverflowException>(() => rider.PrepareFrameMotion(Launch, new Vector2d(Fixed64.MaxValue, default)));
        Assert.False(rider.HasPreparedMotion);
        Assert.Equal(Vector2d.Zero, rider.Pose.Center);
        Assert.Equal(Fixed64.Zero, rider.Locomotion.Platform!.FramePlatformVelocity);
        context.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void MidairReplayValidatesTheWholeDepartureBeforePublishing(bool memoryPack)
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(Settings).WithPlatform();
        var rider = Create(context, profile);
        Step(context, rider, Launch, Carry);
        object payload = SerializationUtility.SerializeRecord(rider, memoryPack);
        var other = Create(context, profile.CreateForActor());
        var platform = other.Locomotion.Platform!;
        platform.IsEnabled = false;
        foreach (var invalid in new[]
        {
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Platform"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Platform", "TransferOnJump"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Platform", "FramePlatformVelocity"),
            SerializationUtility.SetPayloadValue<bool?>(payload, memoryPack, false, "Platform", "TransferOnJump"),
            SerializationUtility.SetPayloadValue<bool?>(payload, memoryPack, false, "Platform", "IsEnabled"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 2, "JumpCount"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 7, "CarrierId")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(other, invalid, memoryPack));
            Assert.Equal(Vector2d.Zero, other.Pose.Center);
            Assert.False(platform.IsEnabled);
        }
        SerializationUtility.PopulateRecord(other, payload, memoryPack);
        Assert.Same(platform, other.Locomotion.Platform);
        Assert.True(platform.IsEnabled);
        context.SetFrameRate(8);
        Step(context, other);
        Assert.Equal(Fixed64.Quarter + Fixed64.Half, other.Pose.Center.X);
        Assert.Equal((Fixed64)4, other.Velocity.X);
    }

    [Fact]
    public void WarmLaunchFlightAndLandingAllocateNothing()
    {
        using var context = CreateContext();
        var rider = Create(context, new LocomotionProfile2D(Settings).WithPlatform());
        Action arc = () =>
        {
            Step(context, rider, Launch, Carry);
            for (int i = 0; i < 5; i++)
                Step(context, rider);
            context.Simulate();
            var landing = rider.PrepareFrameMotion(default).Target;
            rider.CommitFrameMotion(Floor(landing));
            context.LateSimulate();
        };
        for (int i = 0; i < 8; i++)
            arc();
        Assert.Equal(0, AllocationTestUtility.MeasureAllocatedBytes(arc));
        Assert.True(rider.Locomotion.IsGrounded);
        Assert.Equal(Fixed64.Zero, rider.Locomotion.Platform!.FramePlatformVelocity);
        Assert.Equal(new Vector2d(Carry.X * 63, Fixed64.Zero), rider.Pose.Center);
    }

    private static TrailblazerWorldContext CreateContext()
    {
        var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)16;
        return context;
    }

    private static NavMotor2D Create(TrailblazerWorldContext context, LocomotionProfile2D profile) =>
        new(context, NavigationMode2D.SideView, Floor(default), profile);

    private static NavigationMotionResult2D Floor(NavigationPose2D pose) =>
        new(pose, NavigationSupportStatus.Found, new NavigationSupport2D(pose.Center, Vector2d.Forward, default,
            new NavigationCarrier2D(7, 11, pose, default)));

    private static NavigationMotionResult2D Air(NavigationPose2D pose) => new(pose, NavigationSupportStatus.NoSupport);

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, NavigationInput2D input = default,
        Vector2d carry = default)
    {
        context.Simulate();
        var target = motor.PrepareFrameMotion(input, carry).Target;
        motor.CommitFrameMotion(Air(target));
        context.LateSimulate();
    }
}
