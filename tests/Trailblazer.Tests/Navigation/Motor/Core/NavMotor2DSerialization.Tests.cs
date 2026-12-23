using System;
using System.Collections.Generic;
using Chronicler;
using FixedMathSharp;
using FluentAssertions;
using Trailblazer.Navigation;
using Trailblazer.Navigation.Motor;
using Trailblazer.Navigation.Turning;
using Trailblazer.Pathing;
using Xunit;

namespace Trailblazer.Tests.Navigation.Motor;

public sealed class NavMotor2DSerializationTests
{
    private static LocomotionProfile2D SideViewProfile => new LocomotionProfile2D(
        NavigationMotorSettings2D.SideView(Fixed64.One, (Fixed64)3))
        .WithControlledDescent(Fixed64.One, Fixed64.Two, Fixed64.Quarter);

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TopDownMoveSnapshotResumesAccelerationAndRejectsMalformedContinuation(bool memoryPack)
    {
        using var sourceContext = CreateContext();
        using var targetContext = CreateContext();
        var speeds = new TrekSpeeds(Fixed64.Zero, (Fixed64)3, (Fixed64)4);
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDownWithSpeeds(speeds))
            .WithMove(new MoveLocomotion2D((Fixed64)4, (Fixed64)3, Fixed64.Two, Fixed64.One));
        var initial = new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable);
        var source = new NavMotor2D(sourceContext, NavigationMode2D.TopDown, initial, profile);
        var target = new NavMotor2D(targetContext, NavigationMode2D.TopDown, initial, profile.CreateForActor());
        var forward = new TrekRequest2D(Vector2d.Forward, false);
        Step(sourceContext, source, forward, initial.Condition.SupportStatus);
        Step(targetContext, target, new TrekRequest2D(-Vector2d.Right, false), initial.Condition.SupportStatus);
        object payload = SerializationUtility.SerializeRecord(source, memoryPack);
        var before = target.Pose;
        foreach (string field in new[] { "MaxSlowSpeed", "MaxModerateSpeed", "MaxFastSpeed" })
        {
            Reject(SerializationUtility.RemovePayloadEntry(payload, memoryPack, field));
            Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.One, field));
        }
        foreach (string field in new[] { "MaxGroundAcceleration", "MaxAirAcceleration", "MaxGroundBraking", "MaxAirBraking" })
            Reject(SerializationUtility.SetPayloadValue(payload, memoryPack, (Fixed64)7, "Move", field));
        Reject(SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Move", "MaxGroundAcceleration"));
        Reject(SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Move", "MoveVelocity"));
        Reject(SerializationUtility.SetPayloadValue(payload, memoryPack,
            new Vector2d(Fixed64.MaxValue, Fixed64.MaxValue), "Move", "MoveVelocity"));

        SerializationUtility.PopulateRecord(target, payload, memoryPack);
        target.Handler.MoveVelocity.Should().Be(Vector2d.Forward);
        Step(sourceContext, source, forward, initial.Condition.SupportStatus);
        Step(targetContext, target, forward, initial.Condition.SupportStatus);
        target.Pose.Should().Be(source.Pose);
        target.Velocity.Should().Be(Vector2d.Forward * Fixed64.Two);
        Step(targetContext, target, forward.WithSpeed(TrekSpeed.Moderate), initial.Condition.SupportStatus);
        Assert.Equal(Vector2d.Forward * (Fixed64)3, target.Velocity);
        Step(targetContext, target, forward.WithSpeed(TrekSpeed.Slow), initial.Condition.SupportStatus);
        Assert.Equal(Vector2d.Zero, target.Velocity);

        void Reject(object malformed)
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, malformed, memoryPack));
            target.Pose.Should().Be(before);
            target.Velocity.Should().Be(-Vector2d.Right);
            target.Handler.MoveVelocity.Should().Be(-Vector2d.Right);
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void SideViewSnapshotReplaysJumpAndControlledDescent(bool memoryPack)
    {
        using var sourceContext = CreateContext();
        using var targetContext = CreateContext();
        var source = new NavMotor2D(sourceContext, NavigationMode2D.SideView, OnGround(default), SideViewProfile);
        var target = new NavMotor2D(targetContext, NavigationMode2D.SideView, OnGround(default), SideViewProfile);
        var input = new TrekRequest2D(-Vector2d.Right, true).WithControlledDescent();

        // The motor accepts host facing with no turn installed.
        sourceContext.Simulate();
        var jump = source.Simulate(input);
        source.LateSimulate(new NavigationMotionResult2D(jump.Target, NavigationSupportStatus.Unavailable), -Vector2d.Right);
        sourceContext.LateSimulate();
        source.Handler.JumpCount.Should().Be(1);
        source.Handler.Facing.Should().Be(-Vector2d.Right);
        source.Handler.VerticalVelocity.Should().Be(Fixed64.Two);
        var sourceTurn = new NavTurning2D(sourceContext, NavigationMode2D.SideView) { CanTurn = false };
        var targetTurn = new NavTurning2D(targetContext, NavigationMode2D.SideView);
        sourceTurn.RequestTurnDirection(source.Facing, Vector2d.Right);

        object payload = SerializationUtility.SerializeRecord(source, memoryPack);
        SerializationUtility.PopulateRecord(target, payload, memoryPack);
        target.Pose.Should().Be(source.Pose);
        target.Velocity.Should().Be(source.Velocity);
        target.Handler.JumpCount.Should().Be(1);
        target.Handler.Facing.Should().Be(-Vector2d.Right);
        targetTurn.CanTurn.Should().BeTrue();
        targetTurn.HasPendingTurn.Should().BeFalse();
        SerializationUtility.PopulateRecord(targetTurn, SerializationUtility.SerializeRecord(sourceTurn, memoryPack), memoryPack);
        targetTurn.CanTurn.Should().BeFalse();
        targetTurn.HasPendingTurn.Should().BeTrue();
        target.CurrentState.SupportStatus.Should().Be(NavigationSupportStatus.Unavailable);
        target.CurrentState.Support.Should().BeNull();

        for (int i = 0; i < 5; i++)
        {
            if (i == 1)
            {
                sourceTurn.CanTurn = true;
                targetTurn.CanTurn = true;
            }
            Advance(sourceContext, source, sourceTurn);
            Advance(targetContext, target, targetTurn);
            target.Pose.Should().Be(source.Pose);
            target.Handler.Facing.Should().Be(i == 0 ? -Vector2d.Right : Vector2d.Right);
            target.Handler.Facing.Should().Be(source.Handler.Facing);
            target.Velocity.Should().Be(source.Velocity);
            target.Handler.VerticalVelocity.Should().Be(source.Handler.VerticalVelocity);
        }

        target.Handler.JumpCount.Should().Be(1);
        target.Handler.VerticalVelocity.Should().Be(-Fixed64.One);
        target.Velocity.X.Should().Be(-Fixed64.Quarter);

        object falling = SerializationUtility.SerializeRecord(source, memoryPack);
        target.SetLocomotionProfile(SideViewProfile.WithControlledDescent(Fixed64.One, Fixed64.Two));
        Step(targetContext, target, input, NavigationSupportStatus.NoSupport);
        var before = target.Pose;
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, falling, memoryPack));
        target.Pose.Should().Be(before);
        target.Velocity.X.Should().Be(-Fixed64.One);
        target.SetLocomotionProfile(SideViewProfile);
        SerializationUtility.PopulateRecord(target, falling, memoryPack);
        Step(sourceContext, source, input, NavigationSupportStatus.NoSupport);
        Step(targetContext, target, input, NavigationSupportStatus.NoSupport);
        target.Pose.Should().Be(source.Pose);
        target.Velocity.Should().Be(new Vector2d(-Fixed64.Quarter, -Fixed64.One));

        void Advance(TrailblazerWorldContext context, NavMotor2D motor, NavTurning2D turn)
        {
            context.Simulate();
            var motion = motor.Simulate(input);
            var facing = turn.Simulate(motor.Facing);
            turn.LateSimulate(facing);
            motor.LateSimulate(new NavigationMotionResult2D(motion.Target, NavigationSupportStatus.Unavailable), facing);
            context.LateSimulate();
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void TopDownPeerSnapshotsRestorePoseAndQueueWithoutReopeningTheFixedFrame(bool memoryPack)
    {
        using var context = CreateContext();
        var profile = new LocomotionProfile2D(NavigationMotorSettings2D.TopDown(Fixed64.One));
        var initial = new NavigationMotionResult2D(default, NavigationSupportStatus.NotApplicable);
        var source = new NavMotor2D(context, NavigationMode2D.TopDown, initial, profile);
        var target = new NavMotor2D(context, NavigationMode2D.TopDown, initial, profile.CreateForActor());
        var input = new TrekRequest2D(Vector2d.Forward, false);
        var turning = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.Interpolated(Fixed64.One) };
        turning.RequestTurnDirection(Fixed64.Zero, -Vector2d.Forward);
        var sourceTurn = new NavTurning2D(context, NavigationMode2D.TopDown) { Settings = TurnSettings.AngularSpeed(Fixed64.Two) };
        sourceTurn.RequestTurnDirection(Fixed64.Zero, Vector2d.Forward);

        context.Simulate();
        var sourceStep = Prepare(source, sourceTurn, input);
        Commit(source, sourceTurn, sourceStep);
        source.Pose.RotationRadians.Should().Be(Fixed64.Half);
        sourceTurn.RequestTurnDirection(source.Pose.RotationRadians, -Vector2d.Right, (Fixed64)64);
        object payload = SerializationUtility.SerializeRecord(source, memoryPack);
        object turnRecord = SerializationUtility.SerializeRecord(sourceTurn, memoryPack);
        object invalidPose = SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.Pi, "Rotation");
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, invalidPose, memoryPack));
        turning.TargetReached.Should().BeTrue();
        turning.HasPendingTurn.Should().BeTrue();
        turning.Settings.Should().Be(TurnSettings.Interpolated(Fixed64.One));

        var targetStep = Prepare(target, turning, default);
        targetStep.RotationRadians.Should().BeLessThan(Fixed64.Zero);
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.SerializeRecord(target, memoryPack));
        Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, payload, memoryPack));
        Commit(target, turning, targetStep);
        SerializationUtility.PopulateRecord(target, payload, memoryPack);
        turning.Settings.Should().Be(TurnSettings.Interpolated(Fixed64.One));
        turning.HasPendingTurn.Should().BeFalse();
        SerializationUtility.PopulateRecord(turning, turnRecord, memoryPack);
        turning.Settings.Should().Be(sourceTurn.Settings);
        turning.TargetReached.Should().BeFalse();
        turning.HasPendingTurn.Should().BeTrue();
        target.Pose.Should().Be(source.Pose);
        target.Velocity.Should().Be(source.Velocity);
        target.CurrentState.SupportStatus.Should().Be(NavigationSupportStatus.NotApplicable);
        Assert.Throws<InvalidOperationException>(() => target.Simulate(input));
        context.LateSimulate();

        // Finish the active turn at the saved speed, then spend the buffered override once.
        foreach (var expected in new[] { Fixed64.One, Fixed64.One + Fixed64.Half, Fixed64.HalfPi, -Fixed64.Pi })
        {
            context.Simulate();
            var next = Prepare(source, sourceTurn, default);
            Prepare(target, turning, default).Should().Be(next);
            next.RotationRadians.Should().Be(expected);
            Commit(source, sourceTurn, next);
            Commit(target, turning, next);
            context.LateSimulate();
        }
        turning.TargetReached.Should().BeTrue();
        turning.HasPendingTurn.Should().BeFalse();

        static NavigationPose2D Prepare(NavMotor2D motor, NavTurning2D turn, TrekRequest2D request)
        {
            var motion = motor.Simulate(request);
            return new NavigationPose2D(motion.Target.Center, turn.Simulate(motor.Pose.RotationRadians));
        }

        static void Commit(NavMotor2D motor, NavTurning2D turn, NavigationPose2D accepted)
        {
            turn.LateSimulate(accepted.RotationRadians);
            motor.LateSimulate(new NavigationMotionResult2D(accepted, NavigationSupportStatus.NotApplicable));
        }
    }

    [Theory]
    [InlineData(false)]
#if !TRAILBLAZER_DISABLE_MEMORYPACK
    [InlineData(true)]
#endif
    public void CarrierAnchorRebindsOnlyAfterFreshHostSupportAndMalformedLoadsPreserveState(bool memoryPack)
    {
        using var context = CreateContext();
        var carrierPose = new NavigationPose2D(Vector2d.Right, Fixed64.One);
        var savedCarrier = new NavigationCarrier2D(3, 4, carrierPose, Vector2d.Forward);
        var source = new NavMotor2D(context, NavigationMode2D.SideView, OnGround(default, savedCarrier), SideViewProfile);
        var targetPose = new NavigationPose2D(Vector2d.Right * Fixed64.Two, Fixed64.Zero);
        var target = new NavMotor2D(context, NavigationMode2D.SideView, OnGround(targetPose), SideViewProfile);
        object payload = SerializationUtility.SerializeRecord(source, memoryPack);

        foreach (object malformed in new[]
        {
            SerializationUtility.SetPayloadValue(payload, memoryPack, 1, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 2, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 3, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 4, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 5, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 6, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 7, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 8, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 9, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 10, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 11, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 12, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 13, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 14, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 15, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 16, "SchemaVersion"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, 17, "SchemaVersion"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "SpeedMultiplier"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Forces"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Fall"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Move"),
            SerializationUtility.RemovePayloadEntry(payload, memoryPack, "Jump"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, Vector2d.Right, "Move", "MoveVelocity"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, Fixed64.Two, "Fall", "ControlledDescentTerminalSpeed"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, -1, "JumpCount"),
            SerializationUtility.SetPayloadValue(payload, memoryPack, -1, "CarrierId")
        })
        {
            Assert.Throws<InvalidOperationException>(() => SerializationUtility.PopulateRecord(target, malformed, memoryPack));
            target.Pose.Should().Be(targetPose);
            target.IsGrounded.Should().BeTrue();
        }

        SerializationUtility.PopulateRecord(target, payload, memoryPack);
        target.IsGrounded.Should().BeFalse();
        target.CurrentState.Support.Should().BeNull();
        var freshCarrier = new NavigationCarrier2D(3, 5, carrierPose, Vector2d.Zero);
        target.RefreshSupport(OnGround(target.Pose, freshCarrier));
        target.IsGrounded.Should().BeTrue();
        var rebound = target.CurrentState.Support!.Value.Carrier!.Value;
        rebound.Lifetime.Should().Be(freshCarrier.Lifetime);
        rebound.LocalAnchor.Should().Be(savedCarrier.LocalAnchor);
    }

    [Fact]
    public void JumpCannotBeInstalledFromInsideItsOwnLoadCallback()
    {
        using var context = CreateContext();
        var motor = new NavMotor2D(context, NavigationMode2D.SideView, OnGround(default), SideViewProfile);
        var before = motor.Handler.Jump;
        var profile = SideViewProfile.WithJump();
        var jump = profile.Jump!;
        var leaves = new Dictionary<string, object?>();
        jump.RecordData(new LeafRecord(SerializationMode.Saving, leaves));
        var load = new LeafRecord(SerializationMode.Loading, leaves,
            () => motor.SetLocomotionProfile(profile), callbackAt: "JumpHorizontalSpeed");
        Assert.Throws<InvalidOperationException>(() => jump.RecordData(load));
        Assert.Same(before, motor.Handler.Jump);
        motor.SetLocomotionProfile(profile);
        Assert.Same(jump, motor.Handler.Jump);
    }

    [Theory]
    [InlineData(SerializationMode.Saving)]
    [InlineData(SerializationMode.Loading)]
    public void RecordCallbackCannotMutateTheMotorAndGuardUnwinds(SerializationMode mode)
    {
        using var context = CreateContext();
        var source = new NavMotor2D(context, NavigationMode2D.SideView, OnGround(default), SideViewProfile);
        var accepted = new NavigationPose2D(Vector2d.Right, Fixed64.Zero);
        var target = new NavMotor2D(context, NavigationMode2D.SideView, OnGround(accepted), SideViewProfile);
        IRecordable record = target;
        var leaves = new Dictionary<string, object?>();
        ((IRecordable)source).RecordData(new LeafRecord(SerializationMode.Saving, leaves));
        var failedTransport = new InvalidOperationException("Recording callback failed.");
        var failing = new LeafRecord(mode, leaves, () =>
        {
            Assert.Throws<InvalidOperationException>(() => target.SetLocomotionProfile(SideViewProfile.WithoutJump()));
            Assert.Throws<InvalidOperationException>(target.AbortFrameMotion);
            Assert.Throws<InvalidOperationException>(() => target.Handler.Move.IsEnabled = false);
            Assert.Throws<InvalidOperationException>(() => target.RefreshSupport(new NavigationMotionResult2D(
                accepted, NavigationSupportStatus.Unavailable)));
            Assert.Throws<InvalidOperationException>(() => record.RecordData(new LeafRecord(mode, leaves)));
            throw failedTransport;
        });

        Assert.Same(failedTransport, Assert.Throws<InvalidOperationException>(() => record.RecordData(failing)));
        target.Pose.Should().Be(accepted);
        target.IsGrounded.Should().BeTrue();
        target.Handler.Profile.JumpEnabled.Should().BeTrue();
        target.SetLocomotionProfile(SideViewProfile);

        context.Simulate();
        var reentrant = new LeafRecord(mode, leaves,
            () => Assert.Throws<InvalidOperationException>(() => target.Simulate(default)));
        record.RecordData(reentrant);
        target.HasPreparedMotion.Should().BeFalse();
        target.Pose.Should().Be(mode == SerializationMode.Loading ? source.Pose : accepted);
        var request = target.Simulate(default);
        target.LateSimulate(OnGround(request.Target));
        context.LateSimulate();
    }

    [Theory]
    [InlineData(SerializationMode.Saving)]
    [InlineData(SerializationMode.Loading)]
    public void ContextResetDuringRecordingRejectsTheRecordWithoutApplyingContinuation(SerializationMode mode)
    {
        using var context = CreateContext();
        var source = new NavMotor2D(context, NavigationMode2D.SideView, OnGround(default), SideViewProfile);
        var previouslyAccepted = new NavigationPose2D(Vector2d.Right, Fixed64.Zero);
        var target = new NavMotor2D(context, NavigationMode2D.SideView, OnGround(previouslyAccepted), SideViewProfile);
        IRecordable record = target;
        var leaves = new Dictionary<string, object?>();
        ((IRecordable)source).RecordData(new LeafRecord(SerializationMode.Saving, leaves));

        var resetting = new LeafRecord(mode, leaves, context.Reset);
        Assert.Throws<InvalidOperationException>(() => record.RecordData(resetting));
        target.Pose.Should().Be(previouslyAccepted);
        target.IsGrounded.Should().BeTrue();
        target.HasPreparedMotion.Should().BeFalse();

        ((IRecordable)source).RecordData(new LeafRecord(SerializationMode.Saving, leaves));
        record.RecordData(new LeafRecord(SerializationMode.Loading, leaves));
        target.Pose.Should().Be(source.Pose);
        target.IsGrounded.Should().BeFalse();
    }

    private static TrailblazerWorldContext CreateContext()
    {
        var context = TrailblazerWorldContext.CreateOwned();
        context.SetFrameRate(4);
        context.Forces.GravityForce = (Fixed64)4;
        return context;
    }

    private static NavigationMotionResult2D OnGround(NavigationPose2D pose, NavigationCarrier2D? carrier = null) =>
        new(pose, NavigationSupportStatus.Found,
            new NavigationSupport2D(pose.Center, Vector2d.Forward, Fixed64.Zero, carrier));

    private static void Step(TrailblazerWorldContext context, NavMotor2D motor, TrekRequest2D input,
        NavigationSupportStatus supportStatus)
    {
        context.Simulate();
        var request = motor.Simulate(input);
        motor.LateSimulate(new NavigationMotionResult2D(request.Target, supportStatus));
        context.LateSimulate();
    }

    private sealed class LeafRecord(SerializationMode mode, Dictionary<string, object?> leaves, Action? callback = null, string path = "",
        string callbackAt = "CarrierAnchor")
        : IChronicler
    {
        public ChronicleContext Context => throw new NotSupportedException();
        public SerializationMode Mode => mode;

        public void LookValue<T>(ref T value, string name, T? defaultValue = default)
        {
            if (name == callbackAt)
                callback?.Invoke();
            if (Mode == SerializationMode.Saving)
                leaves[path + name] = value;
            else
                value = leaves.TryGetValue(path + name, out var saved) && saved is T result ? result : defaultValue!;
        }

        public void LookDeep<T>(ref T value, string name) where T : class, IRecordable =>
            value.RecordData(new LeafRecord(mode, leaves, callback, path + name + "."));

        public void LookDeepStruct<T>(ref T value, string name) where T : struct, IRecordable =>
            value.RecordData(new LeafRecord(mode, leaves, callback, path + name + "."));

        public void LookNullableDeep<T>(ref T? value, string name) where T : struct, IRecordable =>
            throw new NotSupportedException();

        public void LookLink<T>(ref T value, string name, string? slot = null,
            RecordLinkResolveMode resolveMode = RecordLinkResolveMode.Immediate, Action<T>? assignLoadedValue = null) =>
            throw new NotSupportedException();
    }
}
