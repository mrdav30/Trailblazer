using System;
using FixedMathSharp;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class JumpLifetimeTests
{
    private static TrekCondition Air => new() { Medium = TraversalMedium.Gas };
    private static TrekCondition Floor => new()
    {
        Medium = TraversalMedium.Solid,
        GroundState = new GroundCondition { SurfaceNormal = Vector3d.Up }
    };

    private static NavMotor CreateMotor(TrailblazerWorldContext context, int maximum = 2)
    {
        context.SetFrameRate(16);
        context.Forces.GravityForce = (Fixed64)8;
        var motor = new NavMotor(context, Floor);
        var jump = motor.Handler.Jump!;
        jump.MaxJumpCount = maximum;
        jump.BaseJumpHeight = jump.ExtraJumpHeight = Fixed64.One;
        jump.CooldownTime = Fixed64.Half;
        return motor;
    }

    private static Fixed64 Step(TrailblazerWorldContext context, NavMotor motor, bool press = false,
        bool hold = false, bool land = false, bool brake = false)
    {
        context.Simulate();
        var input = new TrekRequest { IsRequestingJump = press, IsHoldingJump = hold, IsRequestingControlledDescent = brake };
        Assert.True(motor.TryTraversal(input, out var motion, out _, out _));
        motor.FinalizeTraversal(land ? default : motion, default, FixedQuaternion.Identity, land ? Floor : Air);
        context.LateSimulate();
        return motor.Handler.Move.FrameVelocity.Y;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WalkableRefreshSilentlyEndsTheFallAndAllowsAnImmediateJump(bool touchSteepRamp)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        motor.SyncTraversalState(Air);
        motor.Handler.Fall.CanControlDescent = true;
        Step(world, motor);
        Step(world, motor, brake: true);
        Assert.True(motor.IsFalling);
        Assert.True(motor.Handler.Fall.IsControlledDescending);
        motor.Events.OnStopFall = _ => Assert.Fail("A contact refresh cannot replay the landing on the next step.");
        motor.Events.OnLandedFall = () => Assert.Fail("Only a committed landing reports an impact.");
        if (touchSteepRamp)
        {
            var ramp = Floor;
            ramp.GroundState = new GroundCondition { SurfaceNormal = new Vector3d(0, 3, -4) };
            motor.SyncTraversalState(ramp);
            Assert.False(motor.IsGrounded);
            Assert.True(motor.IsFalling);
            Assert.False(motor.Handler.Fall.IsControlledDescending);
        }

        motor.SyncTraversalState(Floor);
        Assert.True(motor.IsGrounded);
        Assert.False(motor.IsFalling);
        Assert.False(motor.Handler.Fall.IsControlledDescending);
        Assert.Equal((Fixed64)4, Step(world, motor, press: true));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MissingContactNeitherRefundsNorStrandsASpentJump(bool commitGap, bool commitFloor)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world, 1);
        int stops = 0;
        motor.Events.OnStopJump = () => stops++;
        motor.Events.OnLandedFall = () => Assert.Fail("A missing sample cannot prove a fall landing.");
        Step(world, motor, press: true);
        Sample(new TrekCondition { Medium = TraversalMedium.Unknown }, commitGap);
        Assert.Equal(1, motor.Handler.JumpCount);
        Assert.Equal(0, stops);
        Sample(Floor, commitFloor);
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.Equal(commitFloor ? 1 : 0, stops);
        Assert.True(motor.Handler.IsCoolingDown);
        Assert.False(motor.Handler.IsHoldingJump);

        void Sample(TrekCondition contact, bool commit)
        {
            if (!commit)
            {
                motor.SyncTraversalState(contact);
                return;
            }

            world.Simulate();
            Assert.True(motor.TryTraversal(new TrekRequest(), out _, out _, out _));
            motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, contact);
            world.LateSimulate();
        }
    }

    [Fact]
    public void FirstKnownFloorDoesNotReportAnAirborneLanding()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, new TrekCondition { Medium = TraversalMedium.Unknown });
        motor.Events.OnLandedFall = () => Assert.Fail("An unsampled contact is not evidence of a fall.");
        Step(world, motor, land: true);
        Assert.True(motor.IsGrounded);
        Assert.Equal(0, motor.Handler.JumpCount);
    }

    [Fact]
    public void AHoldAndASecondPressProduceDistinctArcs()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Assert.Equal((Fixed64)4, Step(world, motor, press: true));
        Assert.Equal((Fixed64)4, Step(world, motor, hold: true));
        Assert.Equal(1, motor.Handler.Jump!.JumpCount);
        Assert.Equal(Fixed64.FromFraction(15, 2), Step(world, motor, press: true));
        Assert.Equal(2, motor.Handler.Jump.JumpCount);
        Assert.True(motor.Handler.IsHoldingJump);
        Assert.True(motor.Handler.IsCoolingDown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APressAtOrAfterTheApexCannotSpendTheUnusedLaunch(bool descending)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        for (int frame = 0; frame < 8; frame++)
            Step(world, motor);
        Assert.Equal(Fixed64.Zero, motor.Handler.Move.FrameVelocity.Y);
        if (descending)
            Assert.Equal(-Fixed64.Half, Step(world, motor));

        Assert.Equal(descending ? -Fixed64.One : -Fixed64.Half, Step(world, motor, press: true));
        Assert.Equal(1, motor.Handler.Jump!.JumpCount);
        Assert.True(motor.Handler.Jump.IsCoolingDown);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void InstalledJumpCannotImportAHoldWithoutItsAllowance(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var source = CreateMotor(world);
        var target = CreateMotor(world);
        Step(world, source, press: true, hold: true);
        Assert.True(source.Handler.IsHoldingJump);
        var saved = SerializationUtility.SerializeRecord(source.Handler.Jump!, memoryPack);
        Assert.Throws<InvalidOperationException>(() =>
            SerializationUtility.PopulateRecord(target.Handler.Jump!, saved, memoryPack));
        Assert.False(target.Handler.IsHoldingJump);
        Assert.Equal(0, target.Handler.JumpCount);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RemovingJumpCannotRefundALaunchAcrossRestore(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world, 1);
        Step(world, motor, press: true);
        var detached = motor.Handler.Jump!;
        detached.IsEnabled = false;
        Assert.Equal(1, detached.JumpCount);
        motor.Handler.Remove<JumpLocomotion>();
        Assert.Equal(0, detached.JumpCount);
        var saved = SerializationUtility.SerializeRecord(motor, memoryPack);
        var copy = new NavMotor(world, Air);
        SerializationUtility.PopulateRecord(copy, saved, memoryPack);
        Assert.Null(copy.Handler.Jump);
        Assert.False(copy.Handler.IsHoldingJump);
        Assert.False(copy.Handler.IsCoolingDown);
        copy.Handler.Replace(new JumpLocomotion());
        Assert.Equal(1, copy.Handler.Jump!.JumpCount);
        Assert.Equal(Fixed64.FromFraction(7, 2), Step(world, copy, press: true));
        copy.Handler.Remove<JumpLocomotion>();
        Step(world, copy, land: true);
        copy.Handler.Replace(new JumpLocomotion());
        Assert.Equal(0, copy.Handler.Jump!.JumpCount);
        Assert.Equal((Fixed64)4, Step(world, copy, press: true));
    }

    [Fact]
    public void BlockingAscentWithoutACeilingWitnessEndsTheHold()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        world.Simulate();
        var held = new TrekRequest { IsHoldingJump = true };
        motor.TryTraversal(held, out _, out _, out _);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.False(motor.Handler.Jump!.IsHoldingJump);
        Assert.Equal(-Fixed64.Half, Step(world, motor, hold: true));
    }

    [Fact]
    public void CannotDisableJumpWhileAwaitingHostResolution()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        world.Simulate();
        motor.TryTraversal(new TrekRequest { IsRequestingJump = true }, out _, out _, out _);
        Assert.Throws<InvalidOperationException>(() => motor.Handler.Jump!.IsEnabled = false);
        motor.AbortTraversalFrame();
        world.LateSimulate();
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void MalformedJumpCannotReplaceAnActiveActor(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        var jump = motor.Handler.Jump!;
        var snapshot = SerializationUtility.SerializeRecord(motor, memoryPack);
        foreach (var invalid in new[]
        {
            SerializationUtility.RemovePayloadEntry(snapshot, memoryPack, "Handler", "Jump"),
            SerializationUtility.RemovePayloadEntry(snapshot, memoryPack, "Handler", "Jump", "JumpHoldDuration"),
            SerializationUtility.SetPayloadValue(snapshot, memoryPack, -1, "Handler", "JumpCount"),
            SerializationUtility.SetPayloadValue(snapshot, memoryPack, 0, "Handler", "JumpCount"),
            SerializationUtility.SetPayloadValue(snapshot, memoryPack, Fixed64.Zero, "Handler", "Jump", "JumpHoldDuration"),
            SerializationUtility.SetPayloadValue(snapshot, memoryPack, false, "Handler", "Jump", "IsJumping"),
            SerializationUtility.SetPayloadValue(snapshot, memoryPack, 99L, "Handler", "Jump", "JumpStartTime", "WholeSeconds")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(motor, invalid, memoryPack));
            Assert.Same(jump, motor.Handler.Jump);
            Assert.Equal(1, motor.Handler.JumpCount);
            Assert.True(jump.IsHoldingJump);
            Assert.Equal((Fixed64)4, motor.Handler.Move.FrameVelocity.Y);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void ReplacingAllModulesPreservesTheFirstHoldAndRetunesTheNextLaunch(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        var launch = motor.Handler.Jump!.JumpStartTime;
        var replacement = LocomotionProfile.CreateDefault();
        replacement.Jump!.MaxJumpCount = 2;
        replacement.Jump.ExtraJumpHeight = Fixed64.Zero;
        motor.SetLocomotionProfile(replacement);
        Assert.Equal(launch, motor.Handler.Jump.JumpStartTime);
        Assert.Equal((Fixed64)4, Step(world, motor, hold: true));

        var copy = new NavMotor(world, Air);
        SerializationUtility.PopulateRecord(copy, SerializationUtility.SerializeRecord(motor, memoryPack), memoryPack);
        for (int i = 2; i <= 4; i++)
            Assert.Equal((Fixed64)4, Step(world, copy, hold: true));
        Assert.Equal(Fixed64.FromFraction(7, 2), Step(world, copy, hold: true));
        Assert.False(copy.Handler.Jump!.IsHoldingJump);
        Assert.Equal((Fixed64)7, Step(world, copy, press: true));
        Assert.False(copy.Handler.Jump.IsHoldingJump);
        Assert.Equal(2, copy.Handler.JumpCount);
        Assert.Equal(Fixed64.FromFraction(13, 2), Step(world, copy, hold: true));
        Assert.True(copy.Handler.Jump.IsCoolingDown);
        copy.Handler.Replace(new JumpLocomotion { CooldownTime = world.DeltaTime * 2 });
        Assert.Equal(world.DeltaTime, copy.Handler.Jump!.CooldownTimer);
        Step(world, copy);
        Assert.False(copy.Handler.Jump.IsCoolingDown);
        Assert.False(copy.Handler.Jump.CanJump);
    }

    [Fact]
    public void ReinstallingJumpDuringAscentKeepsOnlyTheRemainingLaunch()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        motor.Handler.Jump!.IsEnabled = false;
        Step(world, motor, hold: true);
        motor.Handler.Replace(new JumpLocomotion { MaxJumpCount = 2, CooldownTime = Fixed64.Zero });
        Assert.Equal(1, motor.Handler.JumpCount);
        Assert.False(motor.Handler.Jump!.IsHoldingJump);
        Assert.Equal((Fixed64)7, Step(world, motor, press: true));
        Assert.False(motor.Handler.Jump.IsCoolingDown);
        Assert.Equal(2, motor.Handler.JumpCount);
        motor.SyncTraversalState(Floor);
        Assert.Equal(0, motor.Handler.JumpCount);
    }

    [Fact]
    public void FirstDescentStartsCooldownWithoutFallReporting()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        motor.Handler.Fall.IsEnabled = false;
        Step(world, motor, press: true);
        for (int i = 0; i < 9; i++)
            Step(world, motor);
        Assert.False(motor.IsFalling);
        Assert.True(motor.Handler.Jump!.IsCoolingDown);
        Assert.Equal(Fixed64.Zero, motor.Handler.Jump.CooldownTimer);
    }

    [Fact]
    public void SyncingFromAnActorWithoutJumpDropsTheOldHold()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        motor.Handler.SyncTransientState(new LocomotionHandler(LocomotionProfile.CreateCoreOnly()));
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.False(motor.Handler.Jump!.IsHoldingJump);
    }

    [Fact]
    public void ReinitializationRetiresSpentLaunchesAndCooldownEvenWithTheSameProfile()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world, 1);
        Step(world, motor, press: true);
        motor.OnInitialize(Floor, motor.Handler.ToProfile());
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.False(motor.Handler.Jump!.IsHoldingJump);
        Assert.False(motor.Handler.Jump.IsCoolingDown);
        Assert.Equal((Fixed64)4, Step(world, motor, press: true));
    }

    [Fact]
    public void ADisabledReplacementAndADetachedFallKeepSpentLaunchesWithoutAHold()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        var disabled = new JumpLocomotion { IsEnabled = false };
        motor.Handler.Replace(disabled);
        Assert.False(disabled.IsHoldingJump);
        Assert.Equal(1, motor.Handler.JumpCount);
        Step(world, motor, press: true);
        Assert.True(motor.Handler.Remove<JumpLocomotion>());
        Step(world, motor);
        var snapshot = new LocomotionHandler(LocomotionProfile.CreateCoreOnly());
        snapshot.SyncTransientState(motor.Handler);
        Assert.Equal(1, snapshot.JumpCount);
        motor.Handler.Replace(new JumpLocomotion());
        motor.Handler.SyncTransientState(snapshot);
        Assert.Equal(1, motor.Handler.JumpCount);
        Assert.False(motor.Handler.Jump!.CanJump);
    }

    [Fact]
    public void SyncCopiesTheAcceptedHoldWindowRatherThanRecomputingIt()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = CreateMotor(world);
        Step(world, motor, press: true);
        var copy = new NavMotor(world, Air);
        copy.Handler.Jump!.ExtraJumpHeight = Fixed64.Zero;
        copy.Handler.SyncTransientState(motor.Handler);
        Assert.Equal((Fixed64)4, Step(world, copy, hold: true));
        Assert.Equal(1, copy.Handler.JumpCount);
    }
}
