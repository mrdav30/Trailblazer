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
        var profile = new LocomotionProfile2D(Settings)
            .WithClimb(new ClimbLocomotion2D((Fixed64)4, (Fixed64)128, validateActiveMantleWithHost: true));
        using var source = new Host(profile, sourceContext, body);
        using var target = new Host(profile.CreateForActor(), targetContext, body);
        var ledge = new LedgeProbe();
        source.Motor.Handler.Climb!.ClimbResolver = ledge;
        var input = default(TrekRequest2D).WithClimb(Fixed64.One);
        Step(sourceContext, source, input);
        Step(sourceContext, source, input);
        Assert.True(source.Motor.Handler.Climb!.IsMantling);
        Assert.Equal((2, 1), (ledge.Samples, ledge.Approvals));
        var saved = SerializationUtility.SerializeRecord(source, memoryPack);

        target.Sample(Ground);
        target.RefreshSupport();
        var damaged = SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Motor", "Climb", "MantleTargetPosition");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, damaged, memoryPack));
        Assert.True(target.IsGrounded);
        Assert.Equal(Vector2d.Zero, target.Pose.Center);

        SerializationUtility.PopulateRecord(target, saved, memoryPack);
        var climb = target.Motor.Handler.Climb!;
        Assert.True(climb.ValidateActiveMantleWithHost);
        Assert.Null(climb.ClimbResolver);
        Assert.Equal(ledge.Exit, climb.MantleTargetPosition);
        Assert.Equal(ClimbAffordanceKind.Ledge, climb.ActiveClimbKind);
        Assert.Equal(77, climb.AttachmentId);
        Assert.Equal(12, climb.Lifetime);

        // Rebind the saved actor independently. The named segment moved but its exit did not.
        ledge.Top = source.Pose.Center;
        var renewed = new LedgeProbe { Top = ledge.Top };
        climb.ClimbResolver = renewed;
        Step(sourceContext, source, input);
        Step(targetContext, target, input);
        Assert.Equal(source.Pose, target.Pose);
        Assert.Equal(source.Velocity, target.Velocity);
        Assert.True(climb.IsMantling);
        Assert.Equal((1, 1), (renewed.Samples, renewed.Approvals));

        // Even approval at the exact exit needs walkable support. Renew it again on the landing step.
        Step(targetContext, target, input);
        Step(targetContext, target, input);
        Assert.Equal(renewed.Exit, target.Pose.Center);
        Assert.True(climb.IsMantling);
        targetContext.Simulate();
        target.PrepareFrameMotion(input);
        target.Accept(renewed.Exit, Ground);
        target.CommitFrameMotion();
        targetContext.LateSimulate();
        Assert.True(target.IsGrounded);
        Assert.False(climb.IsClimbing);
        Assert.Equal((4, 4), (renewed.Samples, renewed.Approvals));

        foreach (var stale in new[] { new LedgeProbe { Lifetime = 13 }, new LedgeProbe { Exit = new(1, 1) } })
        {
            climb.ClimbResolver = stale;
            SerializationUtility.PopulateRecord(target, saved, memoryPack);
            Step(targetContext, target, input);
            Assert.Equal((1, 0), (stale.Samples, stale.Approvals));
            Assert.False(climb.IsClimbing);
            Assert.Null(climb.MantleTargetPosition);
            Assert.True(target.Pose.Center.Y < source.Pose.Center.Y);
        }
    }

    private sealed class LedgeProbe : IClimbAffordanceResolver2D, IActiveMantleValidator2D
    {
        internal Vector2d Exit = Vector2d.Right;
        internal Vector2d Top;
        internal long Lifetime = 12;
        internal int Samples;
        internal int Approvals;

        public bool TryResolveClimbAffordance(NavigationPose2D pose, out ClimbAffordanceSnapshot2D snapshot)
        {
            Samples++;
            snapshot = new(ClimbAffordanceKind.Ledge, 77, Lifetime, Top - Vector2d.Forward, Top, mantleTargetPosition: Exit);
            return true;
        }

        public bool TryValidateActiveMantle(TransitState2D currentState, ActiveMantleState2D activeMantle,
            out MantleValidationSnapshot snapshot)
        {
            Assert.Equal(Top, activeMantle.Top);
            Assert.Equal(Exit, activeMantle.MantleTargetPosition);
            Approvals++;
            snapshot = MantleValidationSnapshot.Continue;
            return true;
        }
    }
}
