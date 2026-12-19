using System;
using FixedMathSharp;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class PlatformDepartureTests
{
    private static readonly Vector3d Shift = Vector3d.Right * Fixed64.Quarter;
    private static TrekCondition Air => new() { Medium = TraversalMedium.Gas, CeilingLevel = Fixed64.MaxValue };

    private static TrekCondition Floor(Vector3d shift = default,
        MotionTransfer mode = MotionTransfer.PermaTransfer, FixedQuaternion? rotation = null, int id = 7) => new()
    {
        Medium = TraversalMedium.Solid,
        CeilingLevel = Fixed64.MaxValue,
        GroundState = new GroundCondition
        {
            Platform = new PlatformSnapshot(id, MockMotorAgentTestFactory.CreatePlatformTransform(shift, rotation ?? FixedQuaternion.Identity)),
            SurfaceNormal = Vector3d.Up,
            MotionTransferState = mode
        }
    };

    private static NavMotor Attach(TrailblazerWorldContext world, Vector3d shift, MotionTransfer mode = MotionTransfer.PermaTransfer,
        Vector3d foot = default, FixedQuaternion? rotation = null)
    {
        world.SetFrameRate(16);
        world.Forces.GravityForce = (Fixed64)8;
        var motor = new NavMotor(world, Floor(mode: mode));
        motor.Handler.Jump!.MaxJumpCount = 2;
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = foot }, out _, out _, out _));
        motor.FinalizeTraversal(foot, foot, FixedQuaternion.Identity, Floor(shift, mode, rotation));
        world.LateSimulate();
        return motor;
    }

    private static Vector3d Step(TrailblazerWorldContext world, NavMotor motor, bool press = false)
    {
        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { IsRequestingJump = press }, out var move, out var carry, out _));
        motor.FinalizeTraversal(move + carry, default, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        return move + carry;
    }

    [Fact]
    public void ThrowingLandingObserverCannotLoseDeckAttachmentOrReplayTheLanding()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        var foot = Vector3d.Right;
        int calls = 0;
        motor.Events.OnLandedFall = () =>
        {
            calls++;
            throw new InvalidOperationException("landing");
        };

        world.Simulate();
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = foot }, out _, out _, out _));
        var failure = Assert.Throws<InvalidOperationException>(() =>
            motor.FinalizeTraversal(foot, foot, FixedQuaternion.Identity, Floor()));
        Assert.Equal("landing", failure.Message);
        Assert.False(motor.TraversalInProgress);
        motor.FinalizeTraversal(foot, foot, FixedQuaternion.Identity, Floor());
        Assert.Equal(1, calls);
        world.LateSimulate();

        world.Simulate();
        motor.SyncTraversalState(Floor(Shift));
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = foot }, out _, out var carry, out _));
        Assert.Equal(Shift, carry);
        motor.FinalizeTraversal(foot + carry, foot, FixedQuaternion.Identity, Floor(Shift));
        world.LateSimulate();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void APlatformSampleCannotOverrideAnAcceptedLiquidContact()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var pool = new TrekCondition { Medium = TraversalMedium.Liquid, SurfaceLevel = Fixed64.One };
        var motor = new NavMotor(world, pool);
        var platform = motor.Handler.Platform;
        platform.HandlePlatformChange(Floor(mode: MotionTransfer.PermaLocked).GroundState);
        platform.HandlePlatformChange(Floor(Shift, MotionTransfer.PermaLocked).GroundState);

        world.Simulate();
        Assert.True(motor.TryTraversal(default, out _, out var carry, out _));
        Assert.Equal(Vector3d.Zero, carry);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, pool);
        world.LateSimulate();
        Assert.False(platform.IsActive);
    }

    [Fact]
    public void SubmergedDeckRemainsEvidenceWithoutCarryingTheSwimmer()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var pool = Floor(mode: MotionTransfer.PermaLocked);
        pool.Medium = TraversalMedium.Liquid;
        pool.SurfaceLevel = Fixed64.One;
        var motor = new NavMotor(world, pool);
        Assert.False(motor.Handler.Platform.IsActive);
        for (int i = 1; i <= 3; i++)
        {
            world.Simulate();
            Assert.True(motor.TryTraversal(default, out _, out var carry, out var turn));
            Assert.Equal(Vector3d.Zero, carry);
            Assert.Equal(FixedQuaternion.Identity, turn);
            pool.GroundState = Floor(Shift * i, MotionTransfer.PermaLocked).GroundState;
            motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, pool);
            world.LateSimulate();
            Assert.Equal(pool.GroundState, motor.CurrentState.GroundState);
        }

        Assert.False(motor.Handler.Platform.IsActive);
        motor.SyncTraversalState(pool);
        Assert.False(motor.Handler.Platform.IsActive);
        motor.SetLocomotionProfile(LocomotionProfile.CreateCoreOnly());
        Assert.False(motor.Handler.Platform.IsActive);
    }

    [Fact]
    public void LosingContactOnTakeoffKeepsMomentumOutsideMove()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        var launch = Step(world, motor, press: true);
        Assert.Equal(Vector3d.Right * 4, motor.Handler.Platform.FramePlatformVelocity);
        Assert.Equal(Shift.X, launch.X);
        Assert.Null(motor.Handler.Platform.ActivePlatform);
        Assert.Equal(Fixed64.Zero, motor.Handler.Move.FrameVelocity.X);
        for (int i = 0; i < 4; i++)
            Assert.Equal(Shift.X, Step(world, motor).X);
    }

    [Fact]
    public void BlockedJumpRidesOnceAndCanRetryOnTheNextSample()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        world.Simulate();
        var request = new TrekRequest { IsRequestingJump = true };
        motor.TryTraversal(request, out _, out var carry, out _);
        Assert.Equal(Shift, carry);
        motor.FinalizeTraversal(carry, default, FixedQuaternion.Identity, Floor(Shift * 2), acceptedExternalDisplacement: carry);
        world.LateSimulate();
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.Equal(Vector3d.Zero, motor.Handler.Platform.FramePlatformVelocity);
        Assert.Equal(Vector3d.Zero, motor.Handler.Move.FrameVelocity);
        world.Simulate();
        request.Origin = Shift;
        motor.TryTraversal(request, out var jump, out carry, out _);
        Assert.Equal(Shift, carry);
        Assert.Equal(Fixed64.Zero, jump.X);
        motor.FinalizeTraversal(Shift + carry + jump, Shift, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        Assert.Equal(1, motor.Handler.JumpCount);
        Assert.Equal(Shift.X, Step(world, motor).X);
    }

    [Theory]
    [InlineData(MotionTransfer.None, 0)]
    [InlineData(MotionTransfer.PermaLocked, 0)]
    [InlineData(MotionTransfer.InitTransfer, 4)]
    [InlineData(MotionTransfer.PermaTransfer, 0)]
    public void OnlyInitialTransferFoldsDepartureIntoMove(MotionTransfer mode, int initial)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift, mode);
        motor.Handler.Move.MaxAirAcceleration = (Fixed64)256;
        Assert.Equal(Shift.X, Step(world, motor, true).X);
        Assert.Equal((Fixed64)initial, motor.Handler.Move.FrameVelocity.X);
        Assert.Equal(mode == MotionTransfer.PermaTransfer ? Shift.X : Fixed64.Zero, Step(world, motor).X);
    }

    [Fact]
    public void OpposingSteeringAndWallShareAcceptedTravelUntilLanding()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        Step(world, motor, true);
        var move = motor.Handler.Move;
        move.MaxAirAcceleration = (Fixed64)256;
        move.MaxSidewaysSpeed = move.MaxFastSpeed = Fixed64.Two;
        motor.Handler.Jump!.JumpControlMultiplier = Fixed64.One;
        var request = new TrekRequest { Direction = Vector3d.Left, Rate = TrekRate.Fast };
        world.Simulate();
        motor.TryTraversal(request, out var step, out var carry, out _);
        Assert.Equal(Vector3d.Zero, carry);
        Assert.Equal(Fixed64.FromFraction(1, 8), step.X);
        step.X /= 2;
        motor.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.Equal(-Fixed64.One, move.FrameVelocity.X);
        Assert.Equal(Vector3d.Right * 2, motor.Handler.Platform.FramePlatformVelocity);
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out step, out _, out _);
        Assert.Equal(Fixed64.FromFraction(1, 8), step.X);
        motor.FinalizeTraversal(new Vector3d(step.X, default, default), default, FixedQuaternion.Identity, Floor());
        world.LateSimulate();
        Assert.Equal(Vector3d.Zero, motor.Handler.Platform.FramePlatformVelocity);
        Assert.Equal(Vector3d.Zero, move.FrameVelocity);
    }

    [Fact]
    public void ClippingOneAxisAtLaunchAndBlockingTheOtherInAirStopsDrift()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift + Vector3d.Forward * Fixed64.Quarter);
        world.Simulate();
        motor.TryTraversal(new TrekRequest { IsRequestingJump = true }, out var jump, out var carry, out _);
        carry.X /= 2;
        motor.FinalizeTraversal(jump + carry, default, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        Assert.Equal(Vector3d.Forward * 4, motor.Handler.Platform.FramePlatformVelocity);
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out var step, out _, out _);
        Assert.Equal(Fixed64.Quarter, step.Z);
        step.Z = Fixed64.Zero;
        motor.FinalizeTraversal(step, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.Equal(Vector3d.Zero, motor.Handler.Platform.FramePlatformVelocity);
        Assert.Equal(Fixed64.Zero, Step(world, motor).Z);
    }

    [Fact]
    public void RotatingAnchorSurvivesAnAbortedTakeoffAndUsesTheFoot()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var rotation = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.Half);
        var foot = Vector3d.Right;
        var motor = Attach(world, default, foot: foot, rotation: rotation);
        var request = new TrekRequest { Origin = foot + Vector3d.Up, FootPosition = foot, IsRequestingJump = true };
        var platform = motor.Handler.Platform;
        Vector3d expected = platform.ActivePlatform!.Value.Transform.TransformPoint(foot) - foot;
        Assert.NotEqual(Vector3d.Zero, expected);
        world.Simulate();
        motor.TryTraversal(request, out _, out var first, out _);
        Assert.Equal(expected, first);
        Assert.Throws<InvalidOperationException>(() => platform.IsEnabled = false);
        motor.AbortTraversalFrame();
        Assert.Equal(Vector3d.Zero, platform.FramePlatformVelocity);
        motor.TryTraversal(request, out var jump, out var carry, out _);
        Assert.Equal(first, carry);
        motor.FinalizeTraversal(foot + jump + carry, foot, rotation, Air);
        world.LateSimulate();
        var air = Step(world, motor);
        air.Y = Fixed64.Zero;
        Assert.Equal(expected, air);
    }

    [Fact]
    public void ShorterStepCannotLeakRoundedTravelIntoSteering()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Vector3d.Right * Fixed64.MinIncrement);
        Step(world, motor, true);
        world.SetFrameRate(64);
        Assert.Equal(Fixed64.Zero, Step(world, motor).X);
        Assert.Equal(Fixed64.Zero, motor.Handler.Move.FrameVelocity.X);
        world.SetFrameRate(16);
        Assert.Equal(Fixed64.MinIncrement, Step(world, motor).X);
    }

    [Fact]
    public void LiftAndPushEachContributeOnlyTheirAcceptedTravel()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift + Vector3d.Up * Fixed64.Quarter);
        world.Simulate();
        motor.TryTraversal(new TrekRequest { IsRequestingJump = true }, out var jump, out var carry, out _);
        carry.Y /= 2;
        carry.Z = Fixed64.Quarter;
        motor.FinalizeTraversal(jump + carry, default, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        Assert.Equal(new Vector3d(0, 6, 4), motor.Handler.Move.FrameVelocity);
        Assert.Equal(Vector3d.Right * 4, motor.Handler.Platform.FramePlatformVelocity);
    }

    [Fact]
    public void SwappingToAStationaryCarrierCannotTransferThePreviousSpeed()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        var next = Floor(id: 8);
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out _, out var carry, out _);
        motor.FinalizeTraversal(carry, default, FixedQuaternion.Identity, next, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        world.Simulate();
        motor.TryTraversal(new TrekRequest { Origin = Shift, IsRequestingJump = true }, out var jump, out carry, out _);
        Assert.Equal(Vector3d.Zero, carry);
        motor.FinalizeTraversal(Shift + jump, Shift, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.Equal(Fixed64.Zero, Step(world, motor).X);
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void RestoringDetachedMotionNeedsNoCarrierAndRejectsIncompleteRecords(bool memoryPack)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        Step(world, motor, true);
        var payload = SerializationUtility.SerializeRecord(motor, memoryPack);
        var copy = new NavMotor(world, Air);
        SerializationUtility.PopulateRecord(copy, payload, memoryPack);
        var platform = copy.Handler.Platform;
        Assert.Null(platform.ActivePlatform);
        Assert.Equal(Vector3d.Right * 4, platform.FramePlatformVelocity);
        foreach (var malformed in new[]
        {
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Handler", "Platform"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Handler", "Platform", "FramePlatformVelocity"),
            SerializationUtility.SetPayloadValue<Vector3d?>(payload, memoryPack, Vector3d.Up, "Handler", "Platform", "FramePlatformVelocity")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(copy, malformed, memoryPack));
            Assert.Same(platform, copy.Handler.Platform);
            Assert.Equal(Vector3d.Right * 4, platform.FramePlatformVelocity);
        }

        Assert.Equal(Shift.X, Step(world, copy).X);
        copy.Handler.Platform.IsEnabled = false;
        Assert.Equal(Fixed64.Zero, Step(world, copy).X);
        Assert.Equal(Shift.X, Step(world, motor).X);
    }

    [Fact]
    public void LastGroundSnapshotCannotReattachAnAirborneRiderDuringRetuning()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        world.Simulate();
        var evidence = Air;
        evidence.GroundState = Floor(Shift).GroundState;
        motor.TryTraversal(new TrekRequest { IsRequestingJump = true }, out var jump, out var carry, out _);
        motor.FinalizeTraversal(jump + carry, default, FixedQuaternion.Identity, evidence);
        world.LateSimulate();
        motor.SetLocomotionProfile(motor.Handler.ToProfile());
        Assert.Null(motor.Handler.Platform.ActivePlatform);
        Assert.Equal(Shift.X, Step(world, motor).X);
        motor.SetLocomotionProfile(LocomotionProfile.CreateDefault());
        Assert.Equal(Fixed64.Zero, Step(world, motor).X);
    }

    [Fact]
    public void LockedRiderKeepsFollowingTheAnchorWithoutBuildingVelocity()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift, MotionTransfer.PermaLocked);
        for (int i = 0; i < 3; i++)
        {
            world.Simulate();
            var start = Shift * i;
            var contact = Air;
            contact.GroundState = Floor(Shift * (i + 2), MotionTransfer.PermaLocked).GroundState;
            motor.TryTraversal(new TrekRequest { Origin = start }, out var move, out var carry, out _);
            Assert.Equal(Shift, carry);
            Assert.Equal(Fixed64.Zero, move.X);
            motor.FinalizeTraversal(start + carry, start, FixedQuaternion.Identity, contact, acceptedExternalDisplacement: carry);
            Assert.Equal(Vector3d.Zero, motor.Handler.Move.FrameVelocity);
            Assert.Equal(Vector3d.Zero, motor.Handler.Platform.FramePlatformVelocity);
            world.LateSimulate();
            motor.SetLocomotionProfile(motor.Handler.ToProfile());
        }
    }

    [Fact]
    public void OnlyAnAcceptedSecondJumpEndsTheFirstTransfer()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        Step(world, motor, true);
        world.Simulate();
        motor.TryTraversal(new TrekRequest { IsRequestingJump = true }, out var second, out _, out _);
        second.Y = Fixed64.FromFraction(7, 32);
        motor.FinalizeTraversal(second, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.Equal(1, motor.Handler.JumpCount);
        Assert.Equal(Shift.X, Step(world, motor, true).X);
        Assert.Equal(2, motor.Handler.JumpCount);
        Assert.Equal(Fixed64.Zero, Step(world, motor).X);
    }

    [Fact]
    public void FirstCarrierRefreshPreservesTheRidersOffsetAndHeading()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Floor());
        var request = new TrekRequest
        {
            Origin = Vector3d.Right,
            Rotation = new FixedQuaternion(Fixed64.Half, Fixed64.Half, Fixed64.Half, Fixed64.Half)
        };

        world.Simulate();
        motor.SyncTraversalState(Floor(Shift));
        Assert.True(motor.TryTraversal(request, out _, out var carry, out var turn));
        Assert.Equal(Shift, carry);
        Assert.Equal(FixedQuaternion.Identity, turn);
        motor.FinalizeTraversal(request.Origin + carry, request.Origin, request.Rotation, Floor(Shift));
        world.LateSimulate();

        world.Simulate();
        request.Origin += carry;
        Assert.True(motor.TryTraversal(request, out _, out carry, out turn));
        Assert.Equal(Vector3d.Zero, carry);
        Assert.Equal(FixedQuaternion.Identity, turn);
        motor.FinalizeTraversal(request.Origin, request.Origin, request.Rotation, Floor(Shift));
        world.LateSimulate();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void AbortedFirstCarryKeepsTheOriginalAnchorUntilAcceptance(int steps)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        world.SetFrameRate(16);
        var motor = new NavMotor(world, Floor());
        var request = new TrekRequest { Origin = Vector3d.Right, IsRequestingJump = true };
        world.Simulate();
        motor.SyncTraversalState(Floor(Shift));
        Assert.True(motor.TryTraversal(request, out _, out var carry, out _));
        Assert.Equal(Shift, carry);
        motor.AbortTraversalFrame();
        world.LateSimulate();

        // The deck can advance again or return to its start before the retry.
        world.Simulate();
        var expected = Shift * steps;
        motor.SyncTraversalState(Floor(expected));
        Assert.True(motor.TryTraversal(request, out var move, out carry, out _));
        Assert.Equal(expected, carry);
        Assert.Equal(expected * 16, motor.Handler.Platform.PlatformVelocity);
        motor.FinalizeTraversal(request.Origin + move + carry, request.Origin, request.Rotation,
            Air, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        Assert.Equal(expected * 16, motor.Handler.Platform.FramePlatformVelocity);
    }

    [Fact]
    public void ReplacingTheCarrierBeforeTraversalStartsWithNoCarry()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Floor());
        var replacement = Floor(Shift, id: 8);

        world.Simulate();
        motor.SyncTraversalState(replacement);
        Assert.True(motor.TryTraversal(new TrekRequest { Origin = Vector3d.Right }, out _, out var carry, out var turn));
        Assert.Equal(Vector3d.Zero, carry);
        Assert.Equal(FixedQuaternion.Identity, turn);
        Assert.Equal(Vector3d.Zero, motor.Handler.Platform.PlatformVelocity);
        motor.FinalizeTraversal(Vector3d.Right, Vector3d.Right, FixedQuaternion.Identity, replacement);
        world.LateSimulate();
    }

    [Fact]
    public void ANewContactWithoutAPreviousPoseEstablishesTheAttachmentOnly()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Floor(Shift));
        motor.Handler.Platform.PreviousPlatform = null;
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out _, out var carry, out _);
        Assert.Equal(Vector3d.Zero, carry);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Floor(Shift));
        world.LateSimulate();
        Assert.Equal(Fixed64.Zero, Step(world, motor, true).X);
    }

    [Fact]
    public void SynchronizedSupportEndsDriftAfterWalkingOff()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        Step(world, motor);
        Assert.Equal(0, motor.Handler.JumpCount);
        Assert.Equal(Shift.X, Step(world, motor).X);
        motor.SyncTraversalState(Floor());
        Assert.Equal(Vector3d.Zero, motor.Handler.Platform.FramePlatformVelocity);
    }

    [Fact]
    public void HostPushAlongTheDeckKeepsAcceptedCarrierSpeed()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        world.Simulate();
        motor.TryTraversal(new TrekRequest { IsRequestingJump = true }, out var step, out var carry, out _);
        var external = carry + Shift / 2;
        motor.FinalizeTraversal(step + external, default, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: external);
        world.LateSimulate();
        Assert.Equal(Fixed64.Two, motor.Handler.Move.FrameVelocity.X);
        Assert.Equal(Vector3d.Right * 4, motor.Handler.Platform.FramePlatformVelocity);
    }

    [Fact]
    public void ReturningToIdentityTurnsTheRiderBackOnTakeoff()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var turn = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.Half);
        var motor = Attach(world, default, rotation: turn);
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out _, out _, out var riderRotation);
        motor.FinalizeTraversal(default, default, riderRotation, Floor());
        world.LateSimulate();
        world.Simulate();
        motor.TryTraversal(new TrekRequest { Rotation = riderRotation, IsRequestingJump = true }, out _, out _, out var delta);
        Assert.Equal(riderRotation.Inverse(), delta);
        motor.AbortTraversalFrame();
        world.LateSimulate();
    }

    [Fact]
    public void TransferCannotAddGravityOrPersistThroughWater()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        Step(world, motor, true);
        motor.Handler.Platform.FramePlatformVelocity += Vector3d.Up;
        Assert.Equal(Fixed64.Zero, motor.Handler.Platform.FramePlatformVelocity.Y);
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out var move, out _, out _);
        motor.FinalizeTraversal(move, default, FixedQuaternion.Identity, new TrekCondition { Medium = TraversalMedium.Liquid });
        world.LateSimulate();
        Assert.Equal(Vector3d.Zero, motor.Handler.Platform.FramePlatformVelocity);
        Assert.Equal(Fixed64.Zero, motor.Handler.Move.FrameVelocity.X);
    }

    [Fact]
    public void AReleasedCarrierDoesNotRetainAHoldWithoutSupport()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        motor.Handler.Platform.SetHoldPlatform(new PlatformSnapshot(1, Fixed4x4.Identity));
        Step(world, motor);
        Assert.False(motor.Handler.Platform.IsHoldingPlatform);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DescendingLiftCanCancelTravelButCannotProveARejectedJump(bool blocked)
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, -Vector3d.Up * Fixed64.Quarter);
        world.Simulate();
        motor.TryTraversal(new TrekRequest { IsRequestingJump = true }, out var jump, out var carry, out _);
        Assert.Equal(-jump, carry);
        // Both scenarios end at the original position. Only one accepted the lift motion.
        if (blocked)
            motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: Vector3d.Zero);
        else
            motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Air);
        world.LateSimulate();
        Assert.Equal(blocked ? 0 : 1, motor.Handler.JumpCount);
    }

    [Fact]
    public void ChangingDeckAfterLandingCannotReapplyTheLandingAdjustment()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = new NavMotor(world, Air);
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out _, out _, out _);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Floor());
        world.LateSimulate();
        Assert.True(motor.Handler.Platform.IsHoldingPlatform);
        Vector3d position = default;
        for (int i = 0; i < 6; i++)
        {
            var ground = Floor(Shift * i, id: 8);
            world.Simulate();
            motor.TryTraversal(new TrekRequest { Origin = position }, out var move, out var carry, out _);
            Assert.Equal(Fixed64.Zero, move.X);
            Assert.Equal(i < 2 ? Vector3d.Zero : Shift, carry);
            motor.FinalizeTraversal(position + carry, position, FixedQuaternion.Identity, ground, acceptedExternalDisplacement: carry);
            world.LateSimulate();
            position += carry;
            Assert.False(motor.Handler.Platform.IsHoldingPlatform);
            Assert.Equal(Vector3d.Zero, motor.Handler.Move.FrameVelocity);
        }
    }

    [Fact]
    public void ClippedSteeringCannotEstablishSpeedEvenWhenAllCarryWasAccepted()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift + Vector3d.Forward);
        world.Simulate();
        var request = new TrekRequest { IsRequestingJump = true, Direction = Vector3d.Right, Rate = TrekRate.Fast };
        motor.TryTraversal(request, out var step, out var carry, out _);
        Assert.True(step.X > Fixed64.Zero);
        step.X = Fixed64.Zero;
        carry.Z /= 2;
        motor.FinalizeTraversal(step + carry, default, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        Assert.Equal(Vector3d.Zero, motor.Handler.Platform.FramePlatformVelocity);
    }

    [Fact]
    public void BlockingForwardSteeringOnlyRetiresTheForwardContribution()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift + Vector3d.Forward);
        world.Simulate();
        var request = new TrekRequest { IsRequestingJump = true, Direction = Vector3d.Forward, Rate = TrekRate.Fast };
        motor.TryTraversal(request, out var step, out var carry, out _);
        Assert.True(step.Z > Fixed64.Zero);
        step.Z = Fixed64.Zero;
        motor.FinalizeTraversal(step + carry, default, FixedQuaternion.Identity, Air, acceptedExternalDisplacement: carry);
        world.LateSimulate();
        Assert.Equal(Vector3d.Right * 4, motor.Handler.Platform.FramePlatformVelocity);
        motor.SetVelocity(default);
        Assert.Equal(Fixed64.Zero, Step(world, motor).X);
    }

    [Fact]
    public void DisabledPlatformCannotReattachOnLanding()
    {
        using var world = TrailblazerWorldContext.CreateOwned();
        var motor = Attach(world, Shift);
        Step(world, motor, true);
        motor.Handler.Platform.IsEnabled = false;
        world.Simulate();
        motor.TryTraversal(new TrekRequest(), out var step, out var carry, out _);
        Assert.Equal(Fixed64.Zero, step.X);
        Assert.Equal(Vector3d.Zero, carry);
        motor.FinalizeTraversal(default, default, FixedQuaternion.Identity, Floor());
        world.LateSimulate();
        Assert.Null(motor.Handler.Platform.ActivePlatform);
        Assert.False(motor.Handler.Platform.IsHoldingPlatform);
    }

    [Fact]
    public void CarrierTurnComposesWithAnIndependentRiderHeading()
    {
        var roll = FixedQuaternion.FromAxisAngle(Vector3d.Forward, Fixed64.Quarter);
        var heading = FixedQuaternion.FromAxisAngle(Vector3d.Up, Fixed64.Half);
        var platform = new PlatformLocomotion { ActivePlatform = new PlatformSnapshot(1, Fixed4x4.Identity) };
        platform.HandlePlatformMovement(default, heading);
        var transform = MockMotorAgentTestFactory.CreatePlatformTransform(default, roll);
        platform.ActivePlatform = new PlatformSnapshot(1, transform);
        platform.GetPlatformInfluence(default, heading, out _, out var delta);
        var expected = transform.Rotation * heading;
        var actual = heading * delta;
        Assert.True((expected.X - actual.X).Abs() < Fixed64.FromRaw(32));
        Assert.True((expected.Y - actual.Y).Abs() < Fixed64.FromRaw(32));
        Assert.True((expected.Z - actual.Z).Abs() < Fixed64.FromRaw(32));
        Assert.True((expected.W - actual.W).Abs() < Fixed64.FromRaw(32));
    }
}
