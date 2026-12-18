using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public class LocomotionForcesTests
{
    private static TrekCondition Air => new() { Medium = TraversalMedium.Gas };

    private static NavMotor2D Side(TrailblazerWorldContext context) =>
        new(context, NavigationMode2D.SideView, new NavigationMotionResult2D(default, NavigationSupportStatus.NoSupport));

    [Fact]
    public void EachWorldPublishesOneEnvironmentAcrossBothDimensions()
    {
        using var first = TrailblazerWorldContext.CreateOwned();
        using var second = TrailblazerWorldContext.CreateOwned();
        first.SetFrameRate(16);
        second.SetFrameRate(16);
        first.Forces.GravityForce = (Fixed64)16;
        first.Forces.TerminalVelocity = (Fixed64)3;
        second.Forces.GravityForce = (Fixed64)8;
        second.Forces.TerminalVelocity = null;
        var scout = (Side(first), new NavMotor(first, Air));
        var diver = (Side(first), new NavMotor(first, Air));
        var distant = (Side(second), new NavMotor(second, Air));
        diver.Item1.Locomotion.Forces.TerminalVelocity = null;
        diver.Item2.Handler.Forces.TerminalVelocity = null;
        scout.Item1.Locomotion.Fall!.IsEnabled = false;
        scout.Item2.Handler.Fall.IsEnabled = false;
        Assert.Equal(WorldForces.DefaultGravityForce, scout.Item2.Handler.Forces.GravityForce);
        for (int frame = 1; frame <= 5; frame++)
        {
            if (frame == 5)
            {
                diver.Item1.Locomotion.Forces.ClearTerminalVelocityOverride();
                diver.Item2.Handler.Forces.ClearTerminalVelocityOverride();
            }
            first.Simulate();
            second.Simulate();
            if (frame % 2 == 0)
                Step(diver, (Fixed64)frame);
            if (frame == 4)
                first.Forces.TerminalVelocity = Fixed64.Two;
            Step(distant, Fixed64.FromFraction(frame, 2));
            Step(scout, (Fixed64)(frame == 5 ? 2 : Math.Min(frame, 3)));
            if (frame % 2 != 0)
                Step(diver, (Fixed64)(frame == 5 ? 2 : frame));
            first.LateSimulate();
            second.LateSimulate();
        }

        first.Forces.GravityForce = Fixed64.Zero;
        first.Reset();
        first.Simulate();
        Assert.Equal(WorldForces.DefaultGravityForce, scout.Item2.Handler.Forces.GravityForce);
        Assert.Equal(WorldForces.DefaultTerminalVelocity, scout.Item1.Locomotion.Forces.TerminalVelocity);
        Assert.Equal((Fixed64)8, distant.Item1.Locomotion.Forces.GravityForce);
        Assert.Null(distant.Item2.Handler.Forces.TerminalVelocity);
        first.LateSimulate();
    }

    private static void Step((NavMotor2D planar, NavMotor spatial) pair, Fixed64 speed)
    {
        var target = pair.planar.PrepareFrameMotion(default).Target;
        Assert.True(pair.spatial.TryTraversal(default, out var travel, out _, out _));
        Assert.Equal(-speed / 16, travel.Y);
        Assert.Equal(travel.Y, target.Center.Y - pair.planar.Pose.Center.Y);
        pair.planar.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
        pair.spatial.FinalizeTraversal(travel, default, FixedQuaternion.Identity, Air);
    }

    [Fact]
    public void ExplicitValuesAndClearingEachOverrideAreIndependent()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var spatial = new NavMotor(world, Air);
        var planar = Side(world);
        var actors = new[] { spatial.Handler.Forces, planar.Locomotion.Forces };
        foreach (var actor in actors)
        {
            Assert.False(actor.HasGravityForceOverride);
            Assert.False(actor.HasTerminalVelocityOverride);
            actor.GravityForce = Fixed64.Zero;
            actor.TerminalVelocity = Fixed64.Zero;
        }
        spatial.SetLocomotionProfile(LocomotionProfile.CreateDefault());
        planar.SetLocomotionProfile(planar.Locomotion.Profile.WithMove());
        world.Forces.GravityForce = Fixed64.Two;
        world.Forces.TerminalVelocity = null;
        world.Simulate();
        Step((planar, spatial), Fixed64.Zero);
        world.LateSimulate();
        foreach (var actor in actors)
        {
            Assert.True(actor.HasGravityForceOverride);
            Assert.True(actor.HasTerminalVelocityOverride);
            Assert.Equal(Fixed64.Zero, actor.GravityForce);
            actor.ClearGravityForceOverride();
            Assert.Equal(Fixed64.Two, actor.GravityForce);
            Assert.Equal(Fixed64.Zero, actor.TerminalVelocity);
            actor.ClearTerminalVelocityOverride();
            Assert.Null(actor.TerminalVelocity);
            Assert.Throws<ArgumentException>(() => actor.GravityForce = -Fixed64.One);
            Assert.Throws<ArgumentException>(() => actor.TerminalVelocity = -Fixed64.One);
        }
        Assert.Throws<ArgumentException>(() => world.Forces.GravityForce = -Fixed64.One);
        Assert.Throws<ArgumentException>(() => world.Forces.TerminalVelocity = -Fixed64.One);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoreKeepsQueuedWorldValuesAndEqualButIndependentActorChoices(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.Forces.GravityForce = (Fixed64)8;
        world.Forces.TerminalVelocity = (Fixed64)3;
        world.Simulate();
        world.LateSimulate();
        world.Forces.TerminalVelocity = Fixed64.Two;
        var environment = SerializationUtility.SerializeRecord(world.Forces, memoryPack);

        using var restored = TrailblazerWorldContext.CreateOwned();
        SerializationUtility.PopulateRecord(restored.Forces, environment, memoryPack);
        Assert.Equal((Fixed64)8, restored.Forces.GravityForce);
        Assert.Equal((Fixed64)3, restored.Forces.TerminalVelocity);
        var actors = new LocomotionForces[6];
        for (int i = 0; i < 3; i++)
        {
            var source = new NavMotor(world, Air);
            var side = Side(world);
            if (i != 0)
            {
                source.Handler.Forces.GravityForce = side.Locomotion.Forces.GravityForce = (Fixed64)8;
                source.Handler.Forces.TerminalVelocity = side.Locomotion.Forces.TerminalVelocity =
                    i == 1 ? (Fixed64)3 : null;
            }
            var target = new NavMotor(restored, Air);
            var planar = Side(restored);
            target.Handler.Forces.TerminalVelocity = planar.Locomotion.Forces.TerminalVelocity = Fixed64.One;
            SerializationUtility.PopulateRecord(target, SerializationUtility.SerializeRecord(source, memoryPack), memoryPack);
            SerializationUtility.PopulateRecord(planar, SerializationUtility.SerializeRecord(side, memoryPack), memoryPack);
            actors[i] = target.Handler.Forces;
            actors[i + 3] = planar.Locomotion.Forces;
        }
        restored.Forces.GravityForce = Fixed64.One;
        restored.Simulate();
        for (int i = 0; i < actors.Length; i += 3)
        {
            Assert.Equal(Fixed64.One, actors[i].GravityForce);
            Assert.Equal(Fixed64.Two, actors[i].TerminalVelocity);
            Assert.Equal((Fixed64)8, actors[i + 1].GravityForce);
            Assert.Equal((Fixed64)3, actors[i + 1].TerminalVelocity);
            Assert.Null(actors[i + 2].TerminalVelocity);
        }
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored.Forces, environment, memoryPack));
        restored.LateSimulate();
        foreach (var key in new[] { "GravityForce", "TerminalVelocity", "Uncapped", "NextGravityForce", "NextTerminalVelocity", "NextUncapped" })
        {
            var bad = SerializationUtility.RemovePayloadEntry(environment, memoryPack, key);
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(restored.Forces, bad, memoryPack));
            Assert.Equal(Fixed64.One, restored.Forces.GravityForce);
            Assert.Equal(Fixed64.Two, restored.Forces.TerminalVelocity);
        }
        restored.Simulate();
        Assert.Equal(Fixed64.One, restored.Forces.GravityForce);
        restored.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void MissingOrContradictorySpatialForceRecordsLeaveTheActorIntact(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        motor.Handler.Forces.TerminalVelocity = Fixed64.Two;
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        motor.Handler.Forces.TerminalVelocity = null;
        motor.Handler.IsInControl = false;
        foreach (var bad in new[]
        {
            SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Handler"),
            SerializationUtility.RemovePayloadEntry(saved, memoryPack, "Handler", "Forces"),
            SerializationUtility.SetPayloadValue<bool?>(saved, memoryPack, false, "Handler", "Forces", "HasTerminalVelocityOverride"),
            SerializationUtility.SetPayloadValue(saved, memoryPack, -Fixed64.One, "Handler", "Forces", "GravityForce")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, bad, memoryPack));
            Assert.Null(motor.Handler.Forces.TerminalVelocity);
            Assert.False(motor.Handler.IsInControl);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void AClippedFallResumesAtTheAcceptedSpeedEvenAfterLoad(bool memoryPack)
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)16;
        var side = Side(context);
        var spatial = new NavMotor(context, Air);
        context.Simulate();
        var target = side.PrepareFrameMotion(default).Target;
        spatial.TryTraversal(default, out var step, out _, out _);
        Assert.Equal(-Fixed64.FromFraction(1, 16), step.Y);
        side.CommitFrameMotion(new NavigationMotionResult2D(new NavigationPose2D(target.Center * Fixed64.Half, default),
            NavigationSupportStatus.NoSupport));
        spatial.FinalizeTraversal(step * Fixed64.Half, default, FixedQuaternion.Identity, Air);
        context.LateSimulate();
        var copy = Side(context);
        var restored = new NavMotor(context, Air);
        SerializationUtility.PopulateRecord(copy, SerializationUtility.SerializeRecord(side, memoryPack), memoryPack);
        SerializationUtility.PopulateRecord(restored, SerializationUtility.SerializeRecord(spatial, memoryPack), memoryPack);
        context.Simulate();
        Step((side, spatial), Fixed64.FromFraction(3, 2));
        Step((copy, restored), Fixed64.FromFraction(3, 2));
        context.LateSimulate();
    }

    [Fact]
    public void UncappedOverflowMustNotChangeMotionOrControl()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(1);
        context.Forces.GravityForce = Fixed64.MaxValue;
        context.Forces.TerminalVelocity = null;
        var spatial = new NavMotor(context, Air);
        var planar = Side(context);
        context.Simulate();
        spatial.TryTraversal(default, out var step, out _, out _);
        var target = planar.PrepareFrameMotion(default).Target;
        Assert.Equal(-Fixed64.MaxValue, step.Y);
        Assert.Equal(step.Y, target.Center.Y);
        spatial.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
        planar.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
        var control = spatial.Handler.IsInControl;
        context.LateSimulate();
        context.Simulate();
        Assert.Throws<OverflowException>(() => spatial.TryTraversal(default, out _, out _, out _));
        Assert.False(spatial.TraversalInProgress);
        Assert.Equal(control, spatial.Handler.IsInControl);
        Assert.Equal(step, spatial.Handler.Move.FrameVelocity);
        Assert.Throws<OverflowException>(() => planar.PrepareFrameMotion(default));
        Assert.False(planar.HasPreparedMotion);
        Assert.Equal(target, planar.Pose);
        Assert.Equal(step.Y, planar.Velocity.Y);
        context.LateSimulate();
    }

    [Fact]
    public void TinyAcceptedStepsCanBuildSpeedBeforeTheyMoveTheActor()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(2);
        world.Forces.GravityForce = Fixed64.FromRaw(2);
        var pair = (Side(world), new NavMotor(world, Air));
        for (int i = 1; i <= 2; i++)
        {
            world.Simulate();
            var target = pair.Item1.PrepareFrameMotion(default).Target;
            pair.Item2.TryTraversal(default, out var travel, out _, out _);
            Assert.Equal(i == 1 ? Fixed64.Zero : -Fixed64.MinIncrement, travel.Y);
            Assert.Equal(travel.Y, target.Center.Y);
            pair.Item1.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
            pair.Item2.FinalizeTraversal(travel, default, FixedQuaternion.Identity, Air);
            Assert.Equal(-Fixed64.FromRaw(i), pair.Item2.Handler.Move.FrameVelocity.Y);
            world.LateSimulate();
        }
    }

    [Fact]
    public void PreparingMotionLocksActorEditsAndAWorldChangeWaitsForTheNextFrame()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        using var other = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        world.Forces.GravityForce = (Fixed64)16;
        var spatial = new NavMotor(world, Air);
        var side = Side(world);
        world.Simulate();
        side.Locomotion.Forces.ClearGravityForceOverride();
        spatial.Handler.Forces.ClearGravityForceOverride();
        spatial.TryTraversal(default, out var travel, out _, out _);
        world.Forces.GravityForce = (Fixed64)8;
        world.Forces.TerminalVelocity = Fixed64.Zero;
        var target = side.PrepareFrameMotion(default).Target;
        Assert.Throws<InvalidOperationException>(() => spatial.Handler.Forces.GravityForce = Fixed64.Zero);
        Assert.Throws<InvalidOperationException>(() => side.Locomotion.Forces.ClearTerminalVelocityOverride());
        Assert.Throws<InvalidOperationException>(() => spatial.BindContext(other));
        Assert.Equal((Fixed64)16, spatial.Handler.Forces.GravityForce);
        Assert.Equal(travel.Y, target.Center.Y);
        Assert.Equal(Fixed64.FromFraction(-1, 16), travel.Y);
        spatial.FinalizeTraversal(travel, default, FixedQuaternion.Identity, Air);
        side.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
        world.LateSimulate();
        world.Simulate();
        Step((side, spatial), Fixed64.Zero);
        world.LateSimulate();
        Assert.Equal((Fixed64)8, side.Locomotion.Forces.GravityForce);
    }

    [Fact]
    public void RebindingMovesInheritanceAndNewActivationDropsOldOverrides()
    {
        using var first = TrailblazerWorldContext.CreateOwned();
        using var second = TrailblazerWorldContext.CreateOwned();
        second.Forces.GravityForce = Fixed64.One;
        second.Simulate();
        second.LateSimulate();
        var motor = new NavMotor(first, Air);
        var previous = motor.Handler.Forces;
        previous.TerminalVelocity = null;
        motor.BindContext(second);
        Assert.Null(motor.Handler.Forces.TerminalVelocity);
        Assert.Equal(Fixed64.One, motor.Handler.Forces.GravityForce);
        motor.OnInitialize(Air);
        previous.GravityForce = Fixed64.Zero;
        Assert.Equal(Fixed64.One, motor.Handler.Forces.GravityForce);
        Assert.Equal(WorldForces.DefaultTerminalVelocity, motor.Handler.Forces.TerminalVelocity);
        second.Dispose();
        Assert.Throws<ObjectDisposedException>(() => motor.Handler.Forces.GravityForce);
        Assert.Throws<ObjectDisposedException>(() => motor.Handler.Forces.TerminalVelocity = null);
        Assert.Throws<ObjectDisposedException>(() => second.Forces.GravityForce = Fixed64.Zero);
    }

    [Fact]
    public void StandaloneHandlerCanBeTunedBeforeItHasAWorld()
    {
        var handler = new LocomotionHandler();
        Assert.Equal(WorldForces.DefaultGravityForce, handler.Forces.GravityForce);
        Assert.Equal(WorldForces.DefaultTerminalVelocity, handler.Forces.TerminalVelocity);
        handler.Forces.GravityForce = Fixed64.Zero;
        handler.Forces.TerminalVelocity = null;
        Assert.Null(handler.Forces.TerminalVelocity);
        Assert.Equal(Fixed64.Zero, handler.Forces.GravityForce);
    }

    [Fact]
    public void ABlockedDescentRequiresNewDownwardMotionBeforeBrakingAgain()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        world.Forces.GravityForce = (Fixed64)16;
        var spatial = new NavMotor(world, Air);
        var side = Side(world);
        var fall = spatial.Handler.Fall;
        fall.CanControlDescent = true;
        fall.ControlledDescentTerminalSpeed = Fixed64.Half;
        fall.ControlledDescentDeceleration = (Fixed64)16;
        side.SetLocomotionProfile(side.Locomotion.Profile.WithControlledDescent(Fixed64.Half, (Fixed64)16));
        world.Simulate();
        Step((side, spatial), Fixed64.One);
        world.LateSimulate();
        world.Simulate();
        side.PrepareFrameMotion(default(NavigationInput2D).WithControlledDescent());
        spatial.TryTraversal(new TrekRequest { IsRequestingControlledDescent = true }, out _, out _, out _);
        spatial.FinalizeTraversal(default, default, FixedQuaternion.Identity, Air);
        side.CommitFrameMotion(new NavigationMotionResult2D(side.Pose, NavigationSupportStatus.NoSupport));
        Assert.False(side.Locomotion.Fall!.IsControlledDescending);
        Assert.False(fall.IsControlledDescending);
        world.LateSimulate();

        foreach (var speed in new[] { Fixed64.One, Fixed64.Half })
        {
            world.Simulate();
            var target = side.PrepareFrameMotion(default(NavigationInput2D).WithControlledDescent()).Target;
            spatial.TryTraversal(new TrekRequest { IsRequestingControlledDescent = true }, out var travel, out _, out _);
            Assert.Equal(-speed / 16, travel.Y);
            Assert.Equal(travel.Y, target.Center.Y - side.Pose.Center.Y);
            spatial.FinalizeTraversal(travel, default, FixedQuaternion.Identity, Air);
            side.CommitFrameMotion(new NavigationMotionResult2D(target, NavigationSupportStatus.NoSupport));
            world.LateSimulate();
        }
    }

    [Fact]
    public void UnboundOverridesRoundTripWithoutCopyingInheritedDefaults()
    {
        var overrides = new LocomotionForces();
        Assert.Equal(WorldForces.DefaultGravityForce, overrides.GravityForce);
        Assert.Equal(WorldForces.DefaultTerminalVelocity, overrides.TerminalVelocity);
        overrides.GravityForce = Fixed64.Zero;
        overrides.TerminalVelocity = null;
        var snapshot = SerializationUtility.SerializeRecord(overrides, false);
        var destination = new LocomotionHandler().Forces;
        SerializationUtility.PopulateRecord(destination, snapshot, false);
        Assert.Equal(Fixed64.Zero, destination.GravityForce);
        Assert.Null(destination.TerminalVelocity);
        overrides.ClearGravityForceOverride();
        overrides.ClearTerminalVelocityOverride();
        Assert.False(overrides.HasGravityForceOverride);
        Assert.False(overrides.HasTerminalVelocityOverride);
    }

    [Fact]
    public void ADownwardHostPushIsWorldMotionEvenWhenItExceedsGravity()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var spatial = new NavMotor(world, Air);
        world.Simulate();
        spatial.TryTraversal(default, out var travel, out _, out _);
        spatial.FinalizeTraversal(travel + Vector3d.Down, default, FixedQuaternion.Identity, Air,
            acceptedExternalDisplacement: Vector3d.Down);
        Assert.Equal((travel.Y - Fixed64.One) * world.InvDeltaTime, spatial.Handler.Move.FrameVelocity.Y);
        world.LateSimulate();
    }

    [Fact]
    public void ControlledBrakingDoesNotRequireAnUnrepresentableOrdinaryFall()
    {
        using var context = TrailblazerWorldContext.CreateOwned();
        context.Forces.TerminalVelocity = null;
        context.SetFrameRate(1);
        context.Forces.GravityForce = (Fixed64)8;
        var spatial = new NavMotor(context, Air);
        spatial.Handler.Fall.CanControlDescent = true;
        spatial.Handler.Fall.ControlledDescentDeceleration = Fixed64.One;
        spatial.Handler.Fall.ControlledDescentTerminalSpeed = Fixed64.One;
        context.Simulate();
        spatial.TryTraversal(default, out var step, out _, out _);
        spatial.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
        context.LateSimulate();
        context.Forces.GravityForce = Fixed64.MaxValue;
        context.Simulate();
        var brake = new TrekRequest { IsRequestingControlledDescent = true };
        Assert.True(spatial.TryTraversal(brake, out step, out _, out _));
        Assert.Equal((Fixed64)(-7), step.Y);
        spatial.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
        context.LateSimulate();
    }
}
