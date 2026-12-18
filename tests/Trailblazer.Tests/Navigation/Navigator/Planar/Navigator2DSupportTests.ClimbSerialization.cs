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
    public void RestoredMantleRequiresFreshClearanceToTheSameExit(bool memoryPack)
    {
        using var sourceContext = Scene();
        using var targetContext = Scene();
        var body = new NavigationAgentProfile2D(Profile.Mode, Profile.Radius, Profile.AxisLength, Profile.MaxStepUp,
            Profile.MaxDropDown, Profile.MinimumSupportNormalDot, Profile.AllowedMedia, TraversalCapability.Climb);
        var profile = new LocomotionProfile2D(Settings).WithClimb();
        using var source = new Host(profile, sourceContext, body);
        using var target = new Host(profile.CreateForActor(), targetContext, body);
        var ledge = new LedgeProbe();
        source.Motor.Handler.Climb!.ClimbResolver = ledge;
        target.Motor.Handler.Climb!.ClimbResolver = ledge;
        var input = default(TrekRequest2D).WithClimb(Fixed64.One);
        Step(sourceContext, source, input);
        Step(sourceContext, source, input);
        Assert.True(source.Motor.Handler.Climb!.IsMantling);
        var saved = SerializationUtility.SerializeRecord(source, memoryPack);

        target.Sample(Ground);
        target.RefreshSupport();
        var damaged = SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Motor", "Climb", "MantleTargetPosition");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, damaged, memoryPack));
        Assert.True(target.IsGrounded);
        Assert.Equal(Vector2d.Zero, target.Pose.Center);

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        var climb = target.Motor.Handler.Climb!;
        Assert.Equal(ledge.Exit, climb.MantleTargetPosition);
        Assert.Equal(ClimbAffordanceKind.Ledge, climb.ActiveClimbKind);
        Assert.Equal(77, climb.AttachmentId);
        Assert.Equal(12, climb.Lifetime);
        Step(sourceContext, source, input);
        Step(targetContext, target, input);
        Assert.Equal(source.Pose, target.Pose);
        Assert.Equal(source.Velocity, target.Velocity);
        Assert.True(climb.IsMantling);

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        ledge.Exit = Vector2d.Right;
        Step(targetContext, target, input);
        Assert.False(climb.IsClimbing);
        Assert.Null(climb.MantleTargetPosition);
        Assert.True(target.Pose.Center.Y < source.Pose.Center.Y);
    }

    private sealed class LedgeProbe : IClimbAffordanceResolver2D
    {
        internal Vector2d Exit = new(1, 1);

        public bool TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot)
        {
            snapshot = new(ClimbAffordanceKind.Ledge, 77, 12, -Vector2d.Forward, default, mantleTargetPosition: Exit);
            return true;
        }
    }
}
